#include "backend_gl_x11.h"

#include "stamp.h"

#define GL_GLEXT_PROTOTYPES
#include <GL/gl.h>
#include <GL/glx.h>
#include <X11/Xlib.h>

#define XR_USE_PLATFORM_XLIB
#define XR_USE_GRAPHICS_API_OPENGL
#include <openxr/openxr_platform.h>

#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <thread>

namespace bvr {

namespace {

constexpr int64_t kGlSrgb8Alpha8 = 0x8C43;
constexpr int64_t kGlRgba8 = 0x8058;
constexpr int kFirstTileSlot = 4;  // capture slots 0-3: stamp, eyes, spare, --no-xr snapshot

using Clock = std::chrono::steady_clock;

double msSince(Clock::time_point t) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t).count();
}

double secondsSince(Clock::time_point t) {
    return std::chrono::duration<double>(Clock::now() - t).count();
}

// One menu tile's pixels.
struct Tile {
    Rect rect;  // window pixels
    int stride = 0;
    std::vector<uint8_t> pixels;
};

// Besiege keeps some menus "shown" but invisible, in more ways than the mod can tell
// apart. With the game view hidden the interface is drawn over black, so a tile that is
// all black has nothing to show.
bool looksEmpty(const uint8_t* pixels, int stride, int w, int h) {
    constexpr int kGrid = 24;
    int black = 0, sampled = 0;
    for (int gy = 0; gy < kGrid; gy++) {
        for (int gx = 0; gx < kGrid; gx++) {
            const uint8_t* p = pixels + ((2 * gy + 1) * h / (2 * kGrid)) * stride + ((2 * gx + 1) * w / (2 * kGrid)) * 4;
            sampled++;
            if (p[0] <= 3 && p[1] <= 3 && p[2] <= 3) black++;
        }
    }
    return black * 100 >= sampled * 98;
}

// A raised menu (a hovered button, a popup) is drawn by the mod over black: black is where it
// has nothing, see-through; everything else opaque. In BGRA/BGRX, alpha is the fourth byte.
void keyBlack(uint8_t* pixels, int stride, int w, int h) {
    for (int y = 0; y < h; y++) {
        uint8_t* p = pixels + size_t(y) * size_t(stride);
        for (int x = 0; x < w; x++, p += 4) p[3] = (p[0] | p[1] | p[2]) > 2 ? 255 : 0;
    }
}

// A capture handed from the capture thread to the frame loop: one region (the eyes),
// or separate tiles within an area (the menus).
struct Captured {
    std::vector<uint8_t> pixels;
    std::vector<Tile> tiles;
    Rect area;
    int stride = 0;
    uint32_t id = 0;  // pose stamp, eyes only
    Layout layout;
    bool fresh = false;
    // Which PixelBuffer holds the pixels, or -1: in `pixels` (eyes) or the tiles' own (menus).
    // A menu buffer holds the whole panel area, each tile at its place, rows `stride` apart.
    int buffer = -1;
};

// A pixel buffer object mapped once and kept mapped, so the capture thread can copy pixels
// straight into it and the frame loop only starts the GPU's copy into a texture. Copying
// ~20 MB of eyes into an ordinary PBO on the frame loop took 5-6 ms of a 90 Hz frame, and a
// full-window menu (the title screen shown as a screen) ~30 MB, 30 times a second.
// No GL call is made off the frame loop's thread; only the memory is shared.
enum BufferState { kFree, kWriting, kFilled, kOnGpu, kResizing };
struct PixelBuffer {
    GLuint pbo = 0;
    uint8_t* ptr = nullptr;
    size_t size = 0;
    GLsync fence = nullptr;  // frame loop only: set while the GPU still reads it
    BufferState state = kFree;  // guarded by the backend's mutex
};
constexpr int kBuffers = 3;           // per pool
constexpr int kEyePool = 0, kMenuPool = 1;

}  // namespace

// Why not zero-copy: GLX_EXT_texture_from_pixmap is advertised under XWayland, but with
// NVIDIA's GLX binding the game window's pixmap fails (GLXBadPixmap, "NV-GLX missing").
// Pixels therefore come through XShm and go back up through pixel buffer objects; see
// docs/MODDING-NOTES.md for the numbers.
struct GlX11Backend::Impl {
    Display* display = nullptr;
    GLXFBConfig fbConfig = nullptr;
    GLXPbuffer pbuffer = 0;
    GLXContext context = nullptr;
    XrGraphicsBindingOpenGLXlibKHR bindingInfo{XR_TYPE_GRAPHICS_BINDING_OPENGL_XLIB_KHR};
    GLuint staging[2] = {0, 0};  // [eyes, menus]
    GLuint pbo[2] = {0, 0};
    int stagingW[2] = {0, 0}, stagingH[2] = {0, 0};
    Rect stagedArea[2];
    GLuint readFbo = 0, drawFbo = 0;

    // Capture runs on its own thread so a slow grab never costs a headset frame;
    // the frame loop only swaps buffers and uploads what is new.
    X11Capture capture;
    std::thread thread;
    std::atomic<bool> stop{false};
    std::atomic<uintptr_t> windowId{0};
    bool menus = true;
    std::mutex mutex;
    Captured sharedEyes, sharedPanel;  // guarded by mutex
    Captured workEyes, workPanel;      // frame loop only
    double grabTotal = 0;              // guarded by mutex
    int grabCount = 0;                 // guarded by mutex
    int eyesCaptured = 0, eyesReplaced = 0;  // guarded by mutex: for captureStats
    double menuGrabTotal = 0;          // guarded by mutex
    int menuGrabs = 0;                 // guarded by mutex
    PixelBuffer buffers[2][kBuffers];  // [eyes, menus]
    size_t bytesWanted[2] = {0, 0};    // guarded by mutex: what the capture needs, per pool

    ~Impl() {
        stopThread();
        if (context) {
            for (auto& pool : buffers)
                for (PixelBuffer& b : pool) releaseBuffer(b);
            glDeleteTextures(2, staging);
            glDeleteBuffers(2, pbo);
            glDeleteFramebuffers(1, &readFbo);
            glDeleteFramebuffers(1, &drawFbo);
            glXMakeContextCurrent(display, None, None, nullptr);
            glXDestroyContext(display, context);
        }
        if (pbuffer) glXDestroyPbuffer(display, pbuffer);
        if (display) XCloseDisplay(display);
    }

    void stopThread() {
        if (!thread.joinable()) return;
        stop = true;
        thread.join();
    }

    // Polls the window: a cheap read of the stamp row, and only when it names a new
    // pose the eyes (with the stamp, in one grab, so pixels and pose agree). Menu tiles
    // about 30 times a second, each on its own: reading back the area around them all
    // (most of a 4K window) stalls the X server and the game with it.
    void captureLoop(HttpServer* http, std::string match) {
        Clock::time_point lastAttach = Clock::now() - std::chrono::seconds(10);
        Clock::time_point lastPanel = Clock::now();
        std::string lastPacking;  // the menus' packing in the window at the last poll
        Clock::time_point packingSince = Clock::now();  // when it last changed
        std::vector<uint8_t> eyesBuffer;
        std::vector<Tile> tiles;
        uint32_t lastId = 0;
        bool warnedSize = false;

        while (!stop) {
            if (secondsSince(lastAttach) > 1.0) {
                capture.attach(match);
                windowId = capture.window();
                lastAttach = Clock::now();
            }
            Layout layout = http->layout();
            if (!layout.valid() || !capture.attached()) {
                std::this_thread::sleep_for(std::chrono::milliseconds(20));
                continue;
            }
            if ((capture.width() != layout.winW || capture.height() != layout.winH) && !warnedSize) {
                fprintf(stderr, "[helper] window is %dx%d but the mod reports %dx%d; is it the right window?\n",
                        capture.width(), capture.height(), layout.winW, layout.winH);
                warnedSize = true;
            }

            bool gotEyes = false;
            int stride = 0;
            uint32_t id = 0;
            Rect stampRect = layout.stamp();
            auto t0 = Clock::now();
            const uint8_t* stamp = capture.grab(0, stampRect, stride);
            if (stamp && decodeStamp(stamp, stampRect.w, stampRect.h, stride, stampRect.x, stampRect.y, layout, id) &&
                id != lastId) {
                Rect area = unite(unite(layout.left, layout.right), stampRect);
                const uint8_t* pixels = capture.grab(1, area, stride);
                if (pixels && decodeStamp(pixels, area.w, area.h, stride, area.x, area.y, layout, id)) {
                    const size_t bytes = size_t(stride) * size_t(area.h);
                    int buffer = claimBuffer(kEyePool, bytes);
                    if (buffer >= 0)
                        memcpy(buffers[kEyePool][buffer].ptr, pixels, bytes);
                    else
                        eyesBuffer.assign(pixels, pixels + bytes);
                    std::lock_guard<std::mutex> lock(mutex);
                    if (sharedEyes.fresh) eyesReplaced++;  // the frame loop never took the previous one
                    eyesCaptured++;
                    if (sharedEyes.fresh && sharedEyes.buffer >= 0) buffers[kEyePool][sharedEyes.buffer].state = kFree;  // never taken
                    if (buffer >= 0) buffers[kEyePool][buffer].state = kFilled;
                    else sharedEyes.pixels.swap(eyesBuffer);
                    sharedEyes.buffer = buffer;
                    sharedEyes.area = area;
                    sharedEyes.stride = stride;
                    sharedEyes.id = id;
                    sharedEyes.layout = layout;
                    sharedEyes.fresh = true;
                    grabTotal += msSince(t0);
                    grabCount++;
                    lastId = id;
                    gotEyes = true;
                }
            }

            // Menus straight after a new eye frame, when the next is still most of a game frame
            // away. On their own timer the 5 ms menu grab held up an eye frame now and then, which
            // then arrived bunched with the next and one of the two was never shown (about 10 of
            // 85 a second). Without eye frames (paused, loading) they are still taken, less often.
            const double sincePanel = secondsSince(lastPanel);
            // The mod repacks menus in the window when one appears or the scale changes, and the
            // window shows the new packing a frame or two after the layout says so. Cutting tiles
            // by the new layout from the old picture showed pieces of other menus (the block bar
            // inside the level editor's window while it was dragged): wait until the packing has
            // stayed the same for 50 ms, a few game frames.
            std::string packing;
            for (const Pane& p : layout.panes)
                packing += p.name + ':' + std::to_string(p.atlas.x) + ',' + std::to_string(p.atlas.y) + ',' +
                           std::to_string(p.atlas.w) + ',' + std::to_string(p.atlas.h) + ';';
            if (packing != lastPacking) {
                lastPacking = packing;
                packingSince = Clock::now();
            }
            const bool settled = secondsSince(packingSince) > 0.05;
            if (menus && settled && !layout.panel.empty() && ((gotEyes && sincePanel > 0.033) || sincePanel > 0.2)) {
                auto menuStart = Clock::now();
                const Rect& a = layout.panel;
                const int panelStride = a.w * 4;
                int buffer = claimBuffer(kMenuPool, size_t(panelStride) * size_t(a.h));
                uint8_t* panelBytes = buffer >= 0 ? buffers[kMenuPool][buffer].ptr : nullptr;
                tiles.resize(layout.panes.size());
                for (size_t i = 0; i < layout.panes.size(); i++) {
                    Pane& p = layout.panes[i];
                    Tile& t = tiles[i];
                    int slot = kFirstTileSlot + int(i);
                    const uint8_t* pixels = nullptr;
                    if (slot < X11Capture::kSlots && p.atlas.x >= a.x && p.atlas.y >= a.y && p.atlas.right() <= a.right() &&
                        p.atlas.bottom() <= a.bottom())
                        pixels = capture.grab(slot, p.atlas, stride);
                    // A raised part is only sent while it shows; drawn alone over black, a dark
                    // tile looks empty.
                    p.hidden = !pixels || (p.lift == 0 && looksEmpty(pixels, stride, p.atlas.w, p.atlas.h));
                    if (p.hidden) {
                        t.rect = Rect{};
                        continue;
                    }
                    t.rect = p.atlas;
                    if (panelBytes) {
                        // Into the mapped buffer at the tile's place in the panel area.
                        const size_t row = size_t(p.atlas.w) * 4;
                        uint8_t* dst = panelBytes + size_t(p.atlas.y - a.y) * size_t(panelStride) + size_t(p.atlas.x - a.x) * 4;
                        for (int y = 0; y < p.atlas.h; y++)
                            memcpy(dst + size_t(y) * size_t(panelStride), pixels + size_t(y) * size_t(stride), row);
                        t.stride = panelStride;
                        t.pixels.clear();
                        if (p.keyed) keyBlack(dst, panelStride, p.atlas.w, p.atlas.h);
                    } else {
                        t.stride = stride;
                        t.pixels.assign(pixels, pixels + size_t(stride) * size_t(p.atlas.h));
                        if (p.keyed) keyBlack(t.pixels.data(), stride, p.atlas.w, p.atlas.h);
                    }
                }
                std::lock_guard<std::mutex> lock(mutex);
                if (sharedPanel.fresh && sharedPanel.buffer >= 0) buffers[kMenuPool][sharedPanel.buffer].state = kFree;  // never taken
                if (buffer >= 0) buffers[kMenuPool][buffer].state = kFilled;
                sharedPanel.buffer = buffer;
                sharedPanel.stride = panelStride;
                sharedPanel.tiles.swap(tiles);
                sharedPanel.area = a;
                sharedPanel.layout = layout;
                sharedPanel.fresh = true;
                lastPanel = Clock::now();
                menuGrabTotal += msSince(menuStart);
                menuGrabs++;
            }

            if (!gotEyes) std::this_thread::sleep_for(std::chrono::milliseconds(2));
        }
    }

    // Capture thread: a mapped buffer big enough for `bytes`, marked as being written,
    // or -1 (the frame loop is asked to make one; the pixels go the slow way meanwhile).
    int claimBuffer(int pool, size_t bytes) {
        std::lock_guard<std::mutex> lock(mutex);
        bytesWanted[pool] = bytes;
        for (int i = 0; i < kBuffers; i++) {
            PixelBuffer& b = buffers[pool][i];
            if (b.state == kFree && b.ptr && b.size >= bytes) {
                b.state = kWriting;
                return i;
            }
        }
        return -1;
    }

    void releaseBuffer(PixelBuffer& b) {
        if (b.fence) glDeleteSync(b.fence);
        b.fence = nullptr;
        if (b.pbo) {
            glBindBuffer(GL_PIXEL_UNPACK_BUFFER, b.pbo);
            glUnmapBuffer(GL_PIXEL_UNPACK_BUFFER);
            glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
            glDeleteBuffers(1, &b.pbo);
        }
        b.pbo = 0;
        b.ptr = nullptr;
        b.size = 0;
    }

    // Frame loop: free the buffers the GPU has finished reading, and (re)make free ones
    // that are smaller than the capture now needs.
    void serviceBuffers(int pool) {
        for (PixelBuffer& b : buffers[pool]) {
            if (!b.fence) continue;
            if (glClientWaitSync(b.fence, 0, 0) == GL_TIMEOUT_EXPIRED) continue;
            glDeleteSync(b.fence);
            b.fence = nullptr;
            std::lock_guard<std::mutex> lock(mutex);
            b.state = kFree;
        }
        for (PixelBuffer& b : buffers[pool]) {
            size_t want;
            {
                std::lock_guard<std::mutex> lock(mutex);
                want = bytesWanted[pool];
                if (b.state != kFree || want == 0 || (b.ptr && b.size >= want)) continue;
                b.state = kResizing;
            }
            releaseBuffer(b);
            const GLbitfield flags = GL_MAP_WRITE_BIT | GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT;
            glGenBuffers(1, &b.pbo);
            glBindBuffer(GL_PIXEL_UNPACK_BUFFER, b.pbo);
            glBufferStorage(GL_PIXEL_UNPACK_BUFFER, GLsizeiptr(want), nullptr, flags);
            b.ptr = (uint8_t*)glMapBufferRange(GL_PIXEL_UNPACK_BUFFER, 0, GLsizeiptr(want), flags);
            glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
            if (b.ptr) b.size = want;
            else releaseBuffer(b);
            std::lock_guard<std::mutex> lock(mutex);
            b.state = kFree;
        }
    }

    // Frame loop: the GPU copies rectangles of buffer `index` (rows `stride` bytes apart)
    // into staging texture `pool` at the same places; a fence says when the buffer may be
    // written again.
    void putFromBuffer(int pool, int index, const std::vector<Rect>& rects, int stride) {
        PixelBuffer& b = buffers[pool][index];
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, b.pbo);
        glBindTexture(GL_TEXTURE_2D, staging[pool]);
        glPixelStorei(GL_UNPACK_ROW_LENGTH, stride / 4);
        for (const Rect& r : rects) {
            const uintptr_t offset = uintptr_t(r.y) * uintptr_t(stride) + uintptr_t(r.x) * 4;
            glTexSubImage2D(GL_TEXTURE_2D, 0, r.x, r.y, r.w, r.h, GL_BGRA, GL_UNSIGNED_BYTE, (const void*)offset);
        }
        glPixelStorei(GL_UNPACK_ROW_LENGTH, 0);
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
        b.fence = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
        std::lock_guard<std::mutex> lock(mutex);
        b.state = kOnGpu;
    }

    bool take(Captured& shared, Captured& work) {
        std::lock_guard<std::mutex> lock(mutex);
        if (!shared.fresh) return false;
        std::swap(work, shared);
        shared.fresh = false;
        return true;
    }

    void ensureStaging(int slot, int w, int h) {
        glBindTexture(GL_TEXTURE_2D, staging[slot]);
        if (stagingW[slot] == w && stagingH[slot] == h) return;
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, w, h, 0, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        stagingW[slot] = w;
        stagingH[slot] = h;
    }

    // Pixels (top row first) into texture `slot` at (x, y), through a pixel buffer object:
    // filling it is a plain memcpy, and the texture update from it does not stall on the
    // driver the way uploading from client memory does.
    void put(int slot, int x, int y, int w, int h, const uint8_t* pixels, int stride) {
        const size_t size = size_t(stride) * size_t(h);
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, pbo[slot]);
        glBufferData(GL_PIXEL_UNPACK_BUFFER, GLsizeiptr(size), nullptr, GL_STREAM_DRAW);  // orphan the old one
        void* dst = glMapBufferRange(GL_PIXEL_UNPACK_BUFFER, 0, GLsizeiptr(size), GL_MAP_WRITE_BIT | GL_MAP_INVALIDATE_BUFFER_BIT);
        if (dst) {
            memcpy(dst, pixels, size);
            glUnmapBuffer(GL_PIXEL_UNPACK_BUFFER);
            glBindTexture(GL_TEXTURE_2D, staging[slot]);
            if (stride != w * 4) glPixelStorei(GL_UNPACK_ROW_LENGTH, stride / 4);
            glTexSubImage2D(GL_TEXTURE_2D, 0, x, y, w, h, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
            glPixelStorei(GL_UNPACK_ROW_LENGTH, 0);
        }
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
    }

    // A window rect of staging texture `slot` over the whole of a w x h texture,
    // flipped: captured rows run top-down, GL textures bottom-up. Stretching rather
    // than placing in a corner keeps the layer's imageRect the whole image, which
    // sidesteps where GL puts the image origin.
    void blit(int slot, const Rect& r, GLuint target, int w, int h) {
        const Rect& a = stagedArea[slot];
        int sx = r.x - a.x, sy = r.y - a.y;
        glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
        glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[slot], 0);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, target, 0);
        bool exact = w == r.w && h == r.h;
        glBlitFramebuffer(sx, sy, sx + r.w, sy + r.h, 0, h, w, 0, GL_COLOR_BUFFER_BIT, exact ? GL_NEAREST : GL_LINEAR);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }

    // A window rect of staging texture `slot` stretched over `dst` (top-left origin) of a
    // texture h rows high: the same flip as blit().
    void blitInto(int slot, const Rect& r, GLuint target, int h, const Rect& dst) {
        const Rect& a = stagedArea[slot];
        int sx = r.x - a.x, sy = r.y - a.y;
        glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
        glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[slot], 0);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, target, 0);
        bool exact = dst.w == r.w && dst.h == r.h;
        glBlitFramebuffer(sx, sy, sx + r.w, sy + r.h, dst.x, h - dst.y, dst.x + dst.w, h - dst.y - dst.h, GL_COLOR_BUFFER_BIT,
                          exact ? GL_NEAREST : GL_LINEAR);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }

    // A window rect of staging texture `slot` 1:1 into a texture h rows high, its top-left
    // corner at (dx, dy) counted from the top: the same flip as blit().
    void blitTile(int slot, const Rect& r, GLuint target, int h, int dx, int dy) {
        const Rect& a = stagedArea[slot];
        int sx = r.x - a.x, sy = r.y - a.y;
        glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
        glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[slot], 0);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, target, 0);
        glBlitFramebuffer(sx, sy, sx + r.w, sy + r.h, dx, h - dy, dx + r.w, h - dy - r.h, GL_COLOR_BUFFER_BIT,
                          GL_NEAREST);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }
};

GlX11Backend::GlX11Backend() : impl_(new Impl) {}
GlX11Backend::~GlX11Backend() = default;

const char* GlX11Backend::extension() const { return XR_KHR_OPENGL_ENABLE_EXTENSION_NAME; }

bool GlX11Backend::createDevice(XrInstance instance, XrSystemId system) {
    Impl& m = *impl_;
    // Required before a session, and extension functions come from the runtime,
    // not the loader's exports.
    XrGraphicsRequirementsOpenGLKHR req{XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_KHR};
    PFN_xrVoidFunction fn = nullptr;
    if (XR_FAILED(xrGetInstanceProcAddr(instance, "xrGetOpenGLGraphicsRequirementsKHR", &fn)) || !fn ||
        XR_FAILED(((PFN_xrGetOpenGLGraphicsRequirementsKHR)fn)(instance, system, &req))) {
        fprintf(stderr, "[helper] runtime gave no OpenGL requirements\n");
        return false;
    }

    m.display = XOpenDisplay(nullptr);
    if (!m.display) {
        fprintf(stderr, "[helper] cannot open X display for OpenGL\n");
        return false;
    }
    int attributes[] = {GLX_DRAWABLE_TYPE, GLX_PBUFFER_BIT, GLX_RENDER_TYPE, GLX_RGBA_BIT,
                        GLX_RED_SIZE, 8, GLX_GREEN_SIZE, 8, GLX_BLUE_SIZE, 8, GLX_ALPHA_SIZE, 8, None};
    int count = 0;
    GLXFBConfig* configs = glXChooseFBConfig(m.display, DefaultScreen(m.display), attributes, &count);
    if (!configs || count == 0) {
        fprintf(stderr, "[helper] no GLX framebuffer config\n");
        return false;
    }
    m.fbConfig = configs[0];
    XFree(configs);
    uint32_t visualId = 0;
    XVisualInfo* visual = glXGetVisualFromFBConfig(m.display, m.fbConfig);
    if (visual) {
        visualId = uint32_t(visual->visualid);
        XFree(visual);
    }
    int pbufferAttributes[] = {GLX_PBUFFER_WIDTH, 16, GLX_PBUFFER_HEIGHT, 16, None};
    m.pbuffer = glXCreatePbuffer(m.display, m.fbConfig, pbufferAttributes);
    m.context = glXCreateNewContext(m.display, m.fbConfig, GLX_RGBA_TYPE, nullptr, True);
    if (!m.pbuffer || !m.context || !glXMakeContextCurrent(m.display, m.pbuffer, m.pbuffer, m.context)) {
        fprintf(stderr, "[helper] cannot create an OpenGL context\n");
        return false;
    }
    fprintf(stderr, "[helper] OpenGL: %s\n", (const char*)glGetString(GL_RENDERER));

    m.bindingInfo.xDisplay = m.display;
    m.bindingInfo.visualid = visualId;
    m.bindingInfo.glxFBConfig = m.fbConfig;
    m.bindingInfo.glxDrawable = m.pbuffer;
    m.bindingInfo.glxContext = m.context;

    glGenTextures(2, m.staging);
    glGenBuffers(2, m.pbo);
    glGenFramebuffers(1, &m.readFbo);
    glGenFramebuffers(1, &m.drawFbo);
    glDisable(GL_FRAMEBUFFER_SRGB);  // copy bytes as they are: the game's pixels are already sRGB
    glPixelStorei(GL_UNPACK_ALIGNMENT, 4);
    return m.capture.open();
}

const XrBaseInStructure* GlX11Backend::binding() const {
    return (const XrBaseInStructure*)&impl_->bindingInfo;
}

std::vector<int64_t> GlX11Backend::formats() const { return {kGlSrgb8Alpha8, kGlRgba8}; }

bool GlX11Backend::images(XrSwapchain swapchain, std::vector<uint64_t>& out) {
    uint32_t count = 0;
    if (XR_FAILED(xrEnumerateSwapchainImages(swapchain, 0, &count, nullptr))) return false;
    std::vector<XrSwapchainImageOpenGLKHR> images(count, XrSwapchainImageOpenGLKHR{XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_KHR});
    if (XR_FAILED(xrEnumerateSwapchainImages(swapchain, count, &count, (XrSwapchainImageBaseHeader*)images.data())))
        return false;
    out.clear();
    for (const auto& image : images) out.push_back(image.image);
    return true;
}

void GlX11Backend::startCapture(HttpServer& http, const std::string& windowMatch, bool menus) {
    impl_->menus = menus;
    impl_->stop = false;
    impl_->thread = std::thread(&Impl::captureLoop, impl_.get(), &http, windowMatch);
}

void GlX11Backend::stopCapture() { impl_->stopThread(); }

uintptr_t GlX11Backend::window() const { return impl_->windowId.load(); }

bool GlX11Backend::takeEyes(uint32_t& id, Layout& layout) {
    Impl& m = *impl_;
    m.serviceBuffers(kEyePool);
    if (!m.take(m.sharedEyes, m.workEyes)) return false;
    const Captured& c = m.workEyes;
    m.ensureStaging(0, c.area.w, c.area.h);
    if (c.buffer >= 0)
        m.putFromBuffer(kEyePool, c.buffer, {Rect{0, 0, c.area.w, c.area.h}}, c.stride);
    else
        m.put(0, 0, 0, c.area.w, c.area.h, c.pixels.data(), c.stride);
    m.stagedArea[0] = c.area;
    id = c.id;
    layout = c.layout;
    return true;
}

bool GlX11Backend::takePanel(Layout& layout) {
    Impl& m = *impl_;
    m.serviceBuffers(kMenuPool);
    if (!m.take(m.sharedPanel, m.workPanel)) return false;
    const Captured& c = m.workPanel;
    m.ensureStaging(1, c.area.w, c.area.h);
    if (c.buffer >= 0) {
        std::vector<Rect> rects;
        for (const Tile& t : c.tiles)
            if (!t.rect.empty()) rects.push_back(Rect{t.rect.x - c.area.x, t.rect.y - c.area.y, t.rect.w, t.rect.h});
        m.putFromBuffer(kMenuPool, c.buffer, rects, c.stride);
    } else {
        for (const Tile& t : c.tiles)
            if (!t.rect.empty())
                m.put(1, t.rect.x - c.area.x, t.rect.y - c.area.y, t.rect.w, t.rect.h, t.pixels.data(), t.stride);
    }
    m.stagedArea[1] = c.area;
    layout = c.layout;
    layout.panel = c.area;
    return true;
}

void GlX11Backend::copyEyes(const Rect& rect, uint64_t image) { impl_->blit(0, rect, GLuint(image), rect.w, rect.h); }

void GlX11Backend::copyPanel(const Rect& rect, uint64_t image, int imageW, int imageH) {
    impl_->blit(1, rect, GLuint(image), imageW, imageH);
}

void GlX11Backend::copyPanelTile(const Rect& rect, uint64_t image, int, int imageH, int dx, int dy) {
    impl_->blitTile(1, rect, GLuint(image), imageH, dx, dy);
}

void GlX11Backend::clearImageClear(uint64_t image, int, int) {
    glBindFramebuffer(GL_FRAMEBUFFER, impl_->drawFbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glDisable(GL_SCISSOR_TEST);
    glClearColor(0, 0, 0, 0);
    glClear(GL_COLOR_BUFFER_BIT);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void GlX11Backend::opaqueRect(uint64_t image, int, int imageH, const Rect& r) {
    glBindFramebuffer(GL_FRAMEBUFFER, impl_->drawFbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glEnable(GL_SCISSOR_TEST);
    glScissor(r.x, imageH - r.y - r.h, r.w, r.h);  // GL rows count from the bottom
    glColorMask(GL_FALSE, GL_FALSE, GL_FALSE, GL_TRUE);
    glClearColor(0, 0, 0, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glColorMask(GL_TRUE, GL_TRUE, GL_TRUE, GL_TRUE);
    glDisable(GL_SCISSOR_TEST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void GlX11Backend::copyPanelInto(const Rect& rect, uint64_t image, int, int imageH, const Rect& dst) {
    impl_->blitInto(1, rect, GLuint(image), imageH, dst);
}

void GlX11Backend::fillRect(uint64_t image, int, int imageH, const Rect& r, float red, float green, float blue, float alpha) {
    if (r.w <= 0 || r.h <= 0) return;
    glBindFramebuffer(GL_FRAMEBUFFER, impl_->drawFbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glEnable(GL_SCISSOR_TEST);
    glScissor(r.x, imageH - r.y - r.h, r.w, r.h);  // GL rows count from the bottom
    glClearColor(red, green, blue, alpha);
    glClear(GL_COLOR_BUFFER_BIT);
    glDisable(GL_SCISSOR_TEST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void GlX11Backend::clearImage(uint64_t image, int, int) {
    glBindFramebuffer(GL_FRAMEBUFFER, impl_->drawFbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glDisable(GL_SCISSOR_TEST);
    glClearColor(0, 0, 0, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void GlX11Backend::generateMips(uint64_t image) {
    glBindTexture(GL_TEXTURE_2D, GLuint(image));
    glGenerateMipmap(GL_TEXTURE_2D);
    glBindTexture(GL_TEXTURE_2D, 0);
}

bool GlX11Backend::fillsWholeImage() const { return true; }

void GlX11Backend::paintCursor(uint64_t image, int size) {
    // A dark ring with a bright centre reads on both light and dark UI.
    GLuint fbo = 0;
    glGenFramebuffers(1, &fbo);
    glBindFramebuffer(GL_FRAMEBUFFER, fbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glDisable(GL_SCISSOR_TEST);
    glClearColor(0.05f, 0.05f, 0.05f, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glEnable(GL_SCISSOR_TEST);
    glScissor(4, 4, size - 8, size - 8);
    glClearColor(1, 1, 1, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glDisable(GL_SCISSOR_TEST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
    glDeleteFramebuffers(1, &fbo);
}

void GlX11Backend::paintColor(uint64_t image, int, uint8_t r, uint8_t g, uint8_t b) {
    GLuint fbo = 0;
    glGenFramebuffers(1, &fbo);
    glBindFramebuffer(GL_FRAMEBUFFER, fbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glDisable(GL_SCISSOR_TEST);
    glClearColor(r / 255.0f, g / 255.0f, b / 255.0f, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
    glDeleteFramebuffers(1, &fbo);
}

void GlX11Backend::paintPixels(uint64_t image, int w, int h, const uint8_t* rgba) {
    // GL images have their first row at the bottom.
    std::vector<uint8_t> rows(size_t(w) * size_t(h) * 4);
    for (int y = 0; y < h; y++)
        memcpy(&rows[size_t(h - 1 - y) * size_t(w) * 4], rgba + size_t(y) * size_t(w) * 4, size_t(w) * 4);
    glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
    glPixelStorei(GL_UNPACK_ROW_LENGTH, 0);
    glPixelStorei(GL_UNPACK_ALIGNMENT, 4);
    glBindTexture(GL_TEXTURE_2D, GLuint(image));
    glTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, w, h, GL_RGBA, GL_UNSIGNED_BYTE, rows.data());
    glBindTexture(GL_TEXTURE_2D, 0);
}

std::string GlX11Backend::captureStats() {
    std::lock_guard<std::mutex> lock(impl_->mutex);
    char text[160];
    snprintf(text, sizeof text, ", captured %d (%d replaced unshown), menu grab %.1f ms", impl_->eyesCaptured,
             impl_->eyesReplaced, impl_->menuGrabs ? impl_->menuGrabTotal / impl_->menuGrabs : 0.0);
    impl_->eyesCaptured = impl_->eyesReplaced = impl_->menuGrabs = 0;
    impl_->menuGrabTotal = 0;
    return text;
}

double GlX11Backend::grabMs() {
    std::lock_guard<std::mutex> lock(impl_->mutex);
    double mean = impl_->grabCount ? impl_->grabTotal / impl_->grabCount : 0.0;
    impl_->grabTotal = 0;
    impl_->grabCount = 0;
    return mean;
}

}  // namespace bvr
