#include "backend_unity_gl.h"

#include "x11_errors.h"

#define GL_GLEXT_PROTOTYPES
#include <GL/gl.h>
#include <GL/glext.h>
#include <GL/glx.h>
#include <X11/Xlib.h>

#define XR_USE_PLATFORM_XLIB
#define XR_USE_GRAPHICS_API_OPENGL
#include <openxr/openxr_platform.h>

#include <chrono>
#include <condition_variable>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <thread>

namespace bvr {

namespace {

constexpr int64_t kGlSrgb8Alpha8 = 0x8C43;
constexpr int64_t kGlRgba8 = 0x8058;


using Clock = std::chrono::steady_clock;

double msSince(Clock::time_point t) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t).count();
}

double secondsSince(Clock::time_point t) {
    return std::chrono::duration<double>(Clock::now() - t).count();
}

// ---- Unity's side ------------------------------------------------------------------------

// A frame the compositor drew, waiting for its render event.
struct Pending {
    int event = 0;
    uint32_t poseId = 0;
    int w = 0, h = 0;
    Layout layout;
};

// A hand-off texture: Unity's back buffer of one frame, rows top-down like the window.
struct Slot {
    GLuint tex = 0;  // made and resized on the render thread, in Unity's context
    int w = 0, h = 0;
    GLsync written = nullptr;   // the render thread's copy; the frame thread waits for it
    GLsync readDone = nullptr;  // the frame thread's last use; the render thread waits for it
    uint32_t poseId = 0;
    Layout layout;
    uint64_t serial = 0;
};

constexpr int kSlots = 3;

struct Bridge {
    std::mutex mutex;
    std::deque<Pending> pending;  // guarded
    int nextEvent = 1;            // guarded
    Slot slots[kSlots];           // fences, serial, pose and layout guarded; tex and size render thread only
    int latest = -1, reading = -1;  // guarded: the newest copy; the one the frame thread uses
    uint64_t serial = 0;            // guarded
    int copied = 0, replaced = 0;   // guarded: for captureStats
    double copyMs = 0;              // guarded: for grabMs
    int copyCount = 0;              // guarded: for grabMs
    std::atomic<bool> listening{false};  // a backend takes frames; otherwise nothing is copied
    std::atomic<bool> haveContext{false};
    // Unity's GL context, as seen on its render thread. Set once, before haveContext.
    Display* display = nullptr;
    GLXContext context = nullptr;
    GLXDrawable drawable = 0;
    int fbConfigId = 0;
    GLuint fbo = 0;  // Unity's context: framebuffer objects are not shared between contexts
    bool logged = false;
};

// Never destroyed: Unity's render thread may still call in while statics are torn down.
Bridge& bridge() {
    static Bridge* b = new Bridge;
    return *b;
}

// ---- menus: the tile logic the window capture had ----------------------------------------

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
// has nothing, see-through; everything else opaque. In BGRA, alpha is the fourth byte.
void keyBlack(uint8_t* pixels, int stride, int w, int h) {
    for (int y = 0; y < h; y++) {
        uint8_t* p = pixels + size_t(y) * size_t(stride);
        for (int x = 0; x < w; x++, p += 4) p[3] = (p[0] | p[1] | p[2]) > 2 ? 255 : 0;
    }
}

// The menus' area handed from the worker to the frame loop.
struct Captured {
    std::vector<Tile> tiles;
    Rect area;
    int stride = 0;
    Layout layout;
    bool fresh = false;
    // Which PixelBuffer holds the pixels (the whole area, each tile at its place, rows
    // `stride` apart), or -1: in the tiles' own.
    int buffer = -1;
};

// A pixel buffer object mapped once and kept mapped: the worker copies tiles straight into
// it and the frame loop only starts the GPU's copy into the menus' staging texture.
enum BufferState { kFree, kWriting, kFilled, kOnGpu, kResizing };
struct PixelBuffer {
    GLuint pbo = 0;
    uint8_t* ptr = nullptr;
    size_t size = 0;
    GLsync fence = nullptr;  // frame loop only: set while the GPU still reads it
    BufferState state = kFree;  // guarded by the backend's mutex
};
constexpr int kBuffers = 3;

// A menu readback for the worker.
struct Job {
    const uint8_t* pixels = nullptr;  // the panel area, top row first
    int stride = 0;
    Layout layout;
};

}  // namespace

// ---- render thread -----------------------------------------------------------------------

namespace unitygl {

bool haveContext() { return bridge().haveContext; }

int queueFrame(uint32_t poseId, int w, int h, const Layout& layout) {
    Bridge& b = bridge();
    std::lock_guard<std::mutex> lock(b.mutex);
    Pending p;
    p.event = b.nextEvent;
    b.nextEvent = b.nextEvent >= 0x3FFFFFFF ? 1 : b.nextEvent + 1;
    p.poseId = poseId;
    p.w = w;
    p.h = h;
    p.layout = layout;
    b.pending.push_back(std::move(p));
    while (b.pending.size() > 8) b.pending.pop_front();  // events that never came (VR off mid-frame)
    return b.pending.back().event;
}

void onRenderEvent(int eventId) {
    Bridge& b = bridge();
    if (!b.haveContext) {
        GLXContext ctx = glXGetCurrentContext();
        Display* dpy = glXGetCurrentDisplay();
        if (!ctx || !dpy) return;
        glXQueryContext(dpy, ctx, GLX_FBCONFIG_ID, &b.fbConfigId);
        b.display = dpy;
        b.context = ctx;
        b.drawable = glXGetCurrentDrawable();
        fprintf(stderr, "[vr] the game's GL context: drawable 0x%lx, fbconfig 0x%x, %s\n", (unsigned long)b.drawable,
                b.fbConfigId, (const char*)glGetString(GL_RENDERER));
        b.haveContext = true;
    }
    if (eventId <= 0) return;

    Pending frame;
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        size_t i = 0;
        while (i < b.pending.size() && b.pending[i].event != eventId) i++;
        if (i == b.pending.size()) return;
        frame = std::move(b.pending[i]);
        b.pending.erase(b.pending.begin(), b.pending.begin() + long(i) + 1);
    }
    if (!b.listening || frame.w <= 0 || frame.h <= 0) return;
    const auto t0 = Clock::now();

    int w = 0;
    GLsync waitFor = nullptr;
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        while (w < kSlots && (w == b.latest || w == b.reading)) w++;
        waitFor = b.slots[w].readDone;
        b.slots[w].readDone = nullptr;
    }
    Slot& s = b.slots[w];
    if (waitFor) {
        glWaitSync(waitFor, 0, GL_TIMEOUT_IGNORED);
        glDeleteSync(waitFor);
    }

    // Unity caches GL state: everything touched here is put back as it was.
    GLint prevDraw = 0, prevRead = 0, prevTex = 0, prevUnpack = 0, prevReadBuffer = 0;
    glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &prevDraw);
    glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &prevRead);
    const GLboolean scissor = glIsEnabled(GL_SCISSOR_TEST);
    const GLboolean srgb = glIsEnabled(GL_FRAMEBUFFER_SRGB);

    if (!s.tex || s.w != frame.w || s.h != frame.h) {
        glGetIntegerv(GL_TEXTURE_BINDING_2D, &prevTex);
        glGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &prevUnpack);
        if (s.tex) glDeleteTextures(1, &s.tex);
        glGenTextures(1, &s.tex);
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
        glBindTexture(GL_TEXTURE_2D, s.tex);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, frame.w, frame.h, 0, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        glBindTexture(GL_TEXTURE_2D, GLuint(prevTex));
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, GLuint(prevUnpack));
        s.w = frame.w;
        s.h = frame.h;
    }
    if (!b.fbo) {
        glGenFramebuffers(1, &b.fbo);
    }

    // What the compositor just drew into: the window's back buffer, normally.
    glBindFramebuffer(GL_READ_FRAMEBUFFER, GLuint(prevDraw));
    if (prevDraw == 0) {
        glGetIntegerv(GL_READ_BUFFER, &prevReadBuffer);
        glReadBuffer(GL_BACK);
    }
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, b.fbo);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, s.tex, 0);
    if (scissor) glDisable(GL_SCISSOR_TEST);
    if (srgb) glDisable(GL_FRAMEBUFFER_SRGB);  // bytes as they are: the game's pixels are sRGB already
    // Flipped: GL rows count from the bottom, the window's (and the staging textures') from the top.
    glBlitFramebuffer(0, 0, frame.w, frame.h, 0, frame.h, frame.w, 0, GL_COLOR_BUFFER_BIT, GL_NEAREST);
    if (srgb) glEnable(GL_FRAMEBUFFER_SRGB);
    if (scissor) glEnable(GL_SCISSOR_TEST);
    if (prevDraw == 0) glReadBuffer(GLenum(prevReadBuffer));
    glBindFramebuffer(GL_READ_FRAMEBUFFER, GLuint(prevRead));
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, GLuint(prevDraw));
    GLsync fence = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    glFlush();  // the frame thread's context waits on the fence: it must reach the GPU

    if (!b.logged) {
        b.logged = true;
        GLenum err = glGetError();
        fprintf(stderr, "[vr] first frame handed over: %dx%d from framebuffer %d%s\n", frame.w, frame.h, prevDraw,
                err ? ", with a GL error" : "");
    }

    std::lock_guard<std::mutex> lock(b.mutex);
    if (s.written) glDeleteSync(s.written);
    s.written = fence;
    s.poseId = frame.poseId;
    s.layout = std::move(frame.layout);
    s.serial = ++b.serial;
    if (b.latest >= 0 && b.slots[b.latest].written) b.replaced++;  // the frame loop never took it
    b.latest = w;
    b.copied++;
    b.copyCount++;
    b.copyMs += msSince(t0);
}

}  // namespace unitygl

// ---- frame thread ------------------------------------------------------------------------

struct UnityGlBackend::Impl {
    const std::atomic<bool>* quit = nullptr;
    Display* display = nullptr;
    GLXFBConfig fbConfig = nullptr;
    GLXPbuffer pbuffer = 0;
    GLXContext context = nullptr;
    XrGraphicsBindingOpenGLXlibKHR bindingInfo{XR_TYPE_GRAPHICS_BINDING_OPENGL_XLIB_KHR};
    GLuint readFbo = 0, drawFbo = 0;
    uintptr_t windowId = 0;

    // [0] the eyes: the hand-off texture in use; [1] the menus: our own texture.
    GLuint staging[2] = {0, 0};
    Rect stagedArea[2];
    int menuW = 0, menuH = 0;
    uint64_t lastSerial = 0;
    bool menus = true;

    // Menus: the frame loop reads the panel area back, the worker cuts it into tiles.
    GLuint packPbo = 0;
    uint8_t* packPtr = nullptr;
    size_t packSize = 0;
    GLsync readFence = nullptr;
    Job readJob;  // what the readback in flight is for
    Clock::time_point lastPanel = Clock::now();
    std::string lastPacking;
    Clock::time_point packingSince = Clock::now();

    std::thread worker;
    std::condition_variable wake;
    bool stop = false;           // guarded by mutex
    bool haveJob = false;        // guarded by mutex
    bool workerBusy = false;     // guarded by mutex: a job is queued or being cut
    Job job;                     // guarded by mutex
    std::mutex mutex;
    Captured sharedPanel;        // guarded by mutex
    Captured workPanel;          // frame loop only
    double menuTotal = 0;        // guarded by mutex
    int menuReads = 0;           // guarded by mutex
    PixelBuffer buffers[kBuffers];
    size_t bytesWanted = 0;      // guarded by mutex

    ~Impl() {
        stopWorker();
        Bridge& b = bridge();
        b.listening = false;
        if (context) {
            // Let the render thread have the hand-off texture back once the GPU is done with it.
            GLsync done = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
            glFlush();
            {
                std::lock_guard<std::mutex> lock(b.mutex);
                if (b.reading >= 0) {
                    Slot& s = b.slots[b.reading];
                    if (s.readDone) glDeleteSync(s.readDone);
                    s.readDone = done;
                    done = nullptr;
                    b.reading = -1;
                }
            }
            if (done) glDeleteSync(done);
            if (readFence) glDeleteSync(readFence);
            for (PixelBuffer& pb : buffers) releaseBuffer(pb);
            if (packPbo) {
                glBindBuffer(GL_PIXEL_PACK_BUFFER, packPbo);
                glUnmapBuffer(GL_PIXEL_PACK_BUFFER);
                glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
                glDeleteBuffers(1, &packPbo);
            }
            glDeleteTextures(1, &staging[1]);
            glDeleteFramebuffers(1, &readFbo);
            glDeleteFramebuffers(1, &drawFbo);
            glFinish();
            glXMakeContextCurrent(display, None, None, nullptr);
            glXDestroyContext(display, context);
        }
        if (pbuffer) glXDestroyPbuffer(display, pbuffer);
        if (display) XCloseDisplay(display);
    }

    void stopWorker() {
        {
            std::lock_guard<std::mutex> lock(mutex);
            stop = true;
        }
        wake.notify_all();
        if (worker.joinable()) worker.join();
    }

    // Worker: cuts a readback of the panel area into the menus' tiles, marks the hidden
    // ones, keys the raised ones, and copies the rest into a mapped upload buffer.
    void workerLoop() {
        std::vector<Tile> tiles;
        for (;;) {
            Job j;
            {
                std::unique_lock<std::mutex> lock(mutex);
                wake.wait(lock, [&] { return stop || haveJob; });
                if (stop) return;
                j = std::move(job);
                haveJob = false;
            }
            auto t0 = Clock::now();
            Layout& layout = j.layout;
            const Rect& a = layout.panel;
            const int stride = j.stride;
            int buffer = claimBuffer(size_t(stride) * size_t(a.h));
            uint8_t* out = buffer >= 0 ? buffers[buffer].ptr : nullptr;
            tiles.resize(layout.panes.size());
            for (size_t i = 0; i < layout.panes.size(); i++) {
                Pane& p = layout.panes[i];
                Tile& t = tiles[i];
                const bool inside = p.atlas.x >= a.x && p.atlas.y >= a.y && p.atlas.right() <= a.right() &&
                                    p.atlas.bottom() <= a.bottom() && !p.atlas.empty();
                const uint8_t* pixels =
                    inside ? j.pixels + size_t(p.atlas.y - a.y) * size_t(stride) + size_t(p.atlas.x - a.x) * 4 : nullptr;
                // A raised part is only sent while it shows; drawn alone over black, a dark
                // tile looks empty.
                p.hidden = !pixels || (p.lift == 0 && looksEmpty(pixels, stride, p.atlas.w, p.atlas.h));
                if (p.hidden) {
                    t.rect = Rect{};
                    continue;
                }
                t.rect = p.atlas;
                const size_t row = size_t(p.atlas.w) * 4;
                if (out) {
                    uint8_t* dst = out + size_t(p.atlas.y - a.y) * size_t(stride) + size_t(p.atlas.x - a.x) * 4;
                    for (int y = 0; y < p.atlas.h; y++)
                        memcpy(dst + size_t(y) * size_t(stride), pixels + size_t(y) * size_t(stride), row);
                    t.stride = stride;
                    t.pixels.clear();
                    if (p.keyed) keyBlack(dst, stride, p.atlas.w, p.atlas.h);
                } else {
                    t.stride = int(row);
                    t.pixels.resize(row * size_t(p.atlas.h));
                    for (int y = 0; y < p.atlas.h; y++)
                        memcpy(&t.pixels[size_t(y) * row], pixels + size_t(y) * size_t(stride), row);
                    if (p.keyed) keyBlack(t.pixels.data(), int(row), p.atlas.w, p.atlas.h);
                }
            }
            std::lock_guard<std::mutex> lock(mutex);
            if (sharedPanel.fresh && sharedPanel.buffer >= 0) buffers[sharedPanel.buffer].state = kFree;  // never taken
            if (buffer >= 0) buffers[buffer].state = kFilled;
            sharedPanel.buffer = buffer;
            sharedPanel.stride = stride;
            sharedPanel.tiles.swap(tiles);
            sharedPanel.area = a;
            sharedPanel.layout = std::move(layout);
            sharedPanel.fresh = true;
            menuTotal += msSince(t0);
            menuReads++;
            workerBusy = false;
        }
    }

    // Worker: a mapped buffer big enough for `bytes`, marked as being written, or -1 (the
    // frame loop is asked to make one; the tiles go the slow way meanwhile).
    int claimBuffer(size_t bytes) {
        std::lock_guard<std::mutex> lock(mutex);
        bytesWanted = bytes;
        for (int i = 0; i < kBuffers; i++) {
            PixelBuffer& b = buffers[i];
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
    // that are smaller than the menus now need.
    void serviceBuffers() {
        for (PixelBuffer& b : buffers) {
            if (!b.fence) continue;
            if (glClientWaitSync(b.fence, 0, 0) == GL_TIMEOUT_EXPIRED) continue;
            glDeleteSync(b.fence);
            b.fence = nullptr;
            std::lock_guard<std::mutex> lock(mutex);
            b.state = kFree;
        }
        for (PixelBuffer& b : buffers) {
            size_t want;
            {
                std::lock_guard<std::mutex> lock(mutex);
                want = bytesWanted;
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

    // Frame loop: the readback in flight has landed; give it to the worker.
    void serviceReadback() {
        if (!readFence || glClientWaitSync(readFence, 0, 0) == GL_TIMEOUT_EXPIRED) return;
        glDeleteSync(readFence);
        readFence = nullptr;
        {
            std::lock_guard<std::mutex> lock(mutex);
            job = std::move(readJob);
            haveJob = true;
        }
        wake.notify_one();
    }

    // Frame loop, right after new eyes were taken: read the menus' area of the same frame
    // back, about 30 times a second, once the packing has settled.
    void startReadback(const Layout& layout, int texW, int texH) {
        // The mod repacks menus in the window when one appears or the scale changes. Cutting
        // tiles by the new layout from a picture packed the old way showed pieces of other
        // menus: wait until the packing has stayed the same for 50 ms, a few game frames.
        std::string packing;
        for (const Pane& p : layout.panes)
            packing += p.name + ':' + std::to_string(p.atlas.x) + ',' + std::to_string(p.atlas.y) + ',' +
                       std::to_string(p.atlas.w) + ',' + std::to_string(p.atlas.h) + ';';
        if (packing != lastPacking) {
            lastPacking = packing;
            packingSince = Clock::now();
        }
        const Rect& a = layout.panel;
        if (!menus || readFence || secondsSince(packingSince) <= 0.05 || secondsSince(lastPanel) <= 0.033 || a.empty() ||
            a.x < 0 || a.y < 0 || a.right() > texW || a.bottom() > texH)
            return;
        {
            std::lock_guard<std::mutex> lock(mutex);
            if (workerBusy) return;  // it still reads the pack buffer
            workerBusy = true;
        }
        const size_t bytes = size_t(a.w) * 4 * size_t(a.h);
        if (packSize < bytes) {
            if (packPbo) {
                glBindBuffer(GL_PIXEL_PACK_BUFFER, packPbo);
                glUnmapBuffer(GL_PIXEL_PACK_BUFFER);
                glDeleteBuffers(1, &packPbo);
            }
            // Read by the CPU: client storage, so it is cached system memory.
            const GLbitfield flags = GL_MAP_READ_BIT | GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT;
            glGenBuffers(1, &packPbo);
            glBindBuffer(GL_PIXEL_PACK_BUFFER, packPbo);
            glBufferStorage(GL_PIXEL_PACK_BUFFER, GLsizeiptr(bytes), nullptr, flags | GL_CLIENT_STORAGE_BIT);
            packPtr = (uint8_t*)glMapBufferRange(GL_PIXEL_PACK_BUFFER, 0, GLsizeiptr(bytes), flags);
            packSize = packPtr ? bytes : 0;
            if (!packPtr) {
                glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
                std::lock_guard<std::mutex> lock(mutex);
                workerBusy = false;
                return;
            }
        }
        glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
        glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[0], 0);
        glBindBuffer(GL_PIXEL_PACK_BUFFER, packPbo);
        glPixelStorei(GL_PACK_ALIGNMENT, 4);
        glPixelStorei(GL_PACK_ROW_LENGTH, 0);
        // The hand-off texture's rows run top-down, so texture row y is window row y.
        glReadPixels(a.x, a.y, a.w, a.h, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
        glBindFramebuffer(GL_READ_FRAMEBUFFER, 0);
        readFence = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
        glFlush();
        readJob.pixels = packPtr;
        readJob.stride = a.w * 4;
        readJob.layout = layout;
        lastPanel = Clock::now();
    }

    // Frame loop: the GPU copies rectangles of buffer `index` (rows `stride` bytes apart)
    // into the menus' staging texture at the same places; a fence says when the buffer may
    // be written again.
    void putFromBuffer(int index, const std::vector<Rect>& rects, int stride) {
        PixelBuffer& b = buffers[index];
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, b.pbo);
        glBindTexture(GL_TEXTURE_2D, staging[1]);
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

    // Pixels from client memory (top row first) into the menus' staging texture.
    void put(int x, int y, int w, int h, const uint8_t* pixels, int stride) {
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
        glBindTexture(GL_TEXTURE_2D, staging[1]);
        glPixelStorei(GL_UNPACK_ROW_LENGTH, stride / 4);
        glTexSubImage2D(GL_TEXTURE_2D, 0, x, y, w, h, GL_BGRA, GL_UNSIGNED_BYTE, pixels);
        glPixelStorei(GL_UNPACK_ROW_LENGTH, 0);
    }

    void ensureMenuStaging(int w, int h) {
        glBindTexture(GL_TEXTURE_2D, staging[1]);
        if (menuW == w && menuH == h) return;
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, w, h, 0, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        menuW = w;
        menuH = h;
    }

    void bindBlit(int slot, GLuint target) {
        glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
        glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[slot], 0);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, target, 0);
    }

    // A window rect of staging texture `slot` over the whole of a w x h texture, flipped:
    // staged rows run top-down, GL textures bottom-up. Stretching rather than placing in a
    // corner keeps the layer's imageRect the whole image, which sidesteps where GL puts the
    // image origin.
    void blit(int slot, const Rect& r, GLuint target, int w, int h) {
        const Rect& a = stagedArea[slot];
        int sx = r.x - a.x, sy = r.y - a.y;
        bindBlit(slot, target);
        bool exact = w == r.w && h == r.h;
        glBlitFramebuffer(sx, sy, sx + r.w, sy + r.h, 0, h, w, 0, GL_COLOR_BUFFER_BIT, exact ? GL_NEAREST : GL_LINEAR);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }

    // A window rect of staging texture `slot` stretched over `dst` (top-left origin) of a
    // texture h rows high: the same flip as blit().
    void blitInto(int slot, const Rect& r, GLuint target, int h, const Rect& dst) {
        const Rect& a = stagedArea[slot];
        int sx = r.x - a.x, sy = r.y - a.y;
        bindBlit(slot, target);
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
        bindBlit(slot, target);
        glBlitFramebuffer(sx, sy, sx + r.w, sy + r.h, dx, h - dy, dx + r.w, h - dy - r.h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }

    void target(GLuint image) {
        glBindFramebuffer(GL_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, image, 0);
    }
};

UnityGlBackend::UnityGlBackend(const std::atomic<bool>* quit) : impl_(new Impl) { impl_->quit = quit; }
UnityGlBackend::~UnityGlBackend() = default;

const char* UnityGlBackend::extension() const { return XR_KHR_OPENGL_ENABLE_EXTENSION_NAME; }

bool UnityGlBackend::createDevice(XrInstance instance, XrSystemId system) {
    Impl& m = *impl_;
    XrGraphicsRequirementsOpenGLKHR req{XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_KHR};
    PFN_xrVoidFunction fn = nullptr;
    if (XR_FAILED(xrGetInstanceProcAddr(instance, "xrGetOpenGLGraphicsRequirementsKHR", &fn)) || !fn ||
        XR_FAILED(((PFN_xrGetOpenGLGraphicsRequirementsKHR)fn)(instance, system, &req))) {
        fprintf(stderr, "[vr] runtime gave no OpenGL requirements\n");
        return false;
    }

    // The mod sends a render event every frame until the game's context has been seen.
    Bridge& b = bridge();
    if (!b.haveContext) fprintf(stderr, "[vr] waiting for the game's GL context\n");
    while (!b.haveContext) {
        if (m.quit && *m.quit) return false;
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
    }

    // Our own connection: Xlib calls from this thread never meet Unity's on its display.
    m.display = XOpenDisplay(nullptr);
    if (!m.display) {
        fprintf(stderr, "[vr] cannot open the X display\n");
        return false;
    }
    int want[] = {GLX_FBCONFIG_ID, b.fbConfigId, None};
    int count = 0;
    GLXFBConfig* configs = glXChooseFBConfig(m.display, DefaultScreen(m.display), want, &count);
    if (!configs || count == 0) {
        fprintf(stderr, "[vr] the game's GLX config 0x%x not found\n", b.fbConfigId);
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
    {
        XErrorScope errors(m.display);
        m.pbuffer = glXCreatePbuffer(m.display, m.fbConfig, pbufferAttributes);
        // Shares the game's textures and sync objects.
        m.context = glXCreateNewContext(m.display, m.fbConfig, GLX_RGBA_TYPE, b.context, True);
        if (errors.failed()) fprintf(stderr, "[vr] X error making the shared GL context\n");
    }
    if (!m.pbuffer || !m.context || !glXMakeContextCurrent(m.display, m.pbuffer, m.pbuffer, m.context)) {
        fprintf(stderr, "[vr] cannot make a GL context shared with the game's\n");
        return false;
    }
    fprintf(stderr, "[vr] OpenGL: %s, shared with the game's context\n", (const char*)glGetString(GL_RENDERER));


    // The game window, for input: the drawable Unity renders to.
    {
        XErrorScope errors(m.display);
        XWindowAttributes wa;
        bool ok = XGetWindowAttributes(m.display, Window(b.drawable), &wa) != 0;
        if (!errors.failed() && ok) {
            m.windowId = uintptr_t(b.drawable);
            fprintf(stderr, "[vr] game window 0x%lx, %dx%d\n", (unsigned long)b.drawable, wa.width, wa.height);
        } else {
            fprintf(stderr, "[vr] the game's drawable 0x%lx is not a window: controllers cannot click\n",
                    (unsigned long)b.drawable);
        }
    }

    m.bindingInfo.xDisplay = m.display;
    m.bindingInfo.visualid = visualId;
    m.bindingInfo.glxFBConfig = m.fbConfig;
    m.bindingInfo.glxDrawable = m.pbuffer;
    m.bindingInfo.glxContext = m.context;

    glGenTextures(1, &m.staging[1]);
    glGenFramebuffers(1, &m.readFbo);
    glGenFramebuffers(1, &m.drawFbo);
    glDisable(GL_FRAMEBUFFER_SRGB);  // copy bytes as they are: the game's pixels are already sRGB
    glPixelStorei(GL_UNPACK_ALIGNMENT, 4);
    return true;
}

const XrBaseInStructure* UnityGlBackend::binding() const {
    return (const XrBaseInStructure*)&impl_->bindingInfo;
}

std::vector<int64_t> UnityGlBackend::formats() const { return {kGlSrgb8Alpha8, kGlRgba8}; }

bool UnityGlBackend::images(XrSwapchain swapchain, std::vector<uint64_t>& out) {
    uint32_t count = 0;
    if (XR_FAILED(xrEnumerateSwapchainImages(swapchain, 0, &count, nullptr))) return false;
    std::vector<XrSwapchainImageOpenGLKHR> images(count, XrSwapchainImageOpenGLKHR{XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_KHR});
    if (XR_FAILED(xrEnumerateSwapchainImages(swapchain, count, &count, (XrSwapchainImageBaseHeader*)images.data())))
        return false;
    out.clear();
    for (const auto& image : images) out.push_back(image.image);
    return true;
}

void UnityGlBackend::startCapture(HttpServer&, const std::string&, bool menus) {
    Impl& m = *impl_;
    m.menus = menus;
    {
        std::lock_guard<std::mutex> lock(m.mutex);
        m.stop = false;
    }
    if (!m.worker.joinable()) m.worker = std::thread(&Impl::workerLoop, &m);
    bridge().listening = true;
}

void UnityGlBackend::stopCapture() {
    bridge().listening = false;
    impl_->stopWorker();
}

uintptr_t UnityGlBackend::window() const { return impl_->windowId; }

bool UnityGlBackend::takeEyes(uint32_t& id, Layout& layout) {
    Impl& m = *impl_;
    Bridge& b = bridge();
    m.serviceReadback();
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        if (b.latest < 0 || b.slots[b.latest].serial == m.lastSerial) return false;
    }
    // Covers every use of the hand-off texture taken last time: once it has passed, the
    // render thread may write into that one again.
    GLsync done = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    glFlush();
    GLsync written = nullptr;
    int w = 0, h = 0;
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        const int s = b.latest;
        Slot& slot = b.slots[s];
        if (b.reading >= 0) {
            Slot& prev = b.slots[b.reading];
            if (prev.readDone) glDeleteSync(prev.readDone);
            prev.readDone = done;
            done = nullptr;
        }
        b.reading = s;
        written = slot.written;
        slot.written = nullptr;
        m.lastSerial = slot.serial;
        m.staging[0] = slot.tex;
        w = slot.w;
        h = slot.h;
        id = slot.poseId;
        layout = slot.layout;
    }
    if (done) glDeleteSync(done);
    if (written) {
        glWaitSync(written, 0, GL_TIMEOUT_IGNORED);  // on the GPU: this thread does not wait
        glDeleteSync(written);
    }
    m.stagedArea[0] = Rect{0, 0, w, h};
    m.startReadback(layout, w, h);
    return true;
}

bool UnityGlBackend::takePanel(Layout& layout) {
    Impl& m = *impl_;
    m.serviceReadback();
    m.serviceBuffers();
    {
        std::lock_guard<std::mutex> lock(m.mutex);
        if (!m.sharedPanel.fresh) return false;
        std::swap(m.workPanel, m.sharedPanel);
        m.sharedPanel.fresh = false;
    }
    const Captured& c = m.workPanel;
    m.ensureMenuStaging(c.area.w, c.area.h);
    if (c.buffer >= 0) {
        std::vector<Rect> rects;
        for (const Tile& t : c.tiles)
            if (!t.rect.empty()) rects.push_back(Rect{t.rect.x - c.area.x, t.rect.y - c.area.y, t.rect.w, t.rect.h});
        m.putFromBuffer(c.buffer, rects, c.stride);
    } else {
        for (const Tile& t : c.tiles)
            if (!t.rect.empty()) m.put(t.rect.x - c.area.x, t.rect.y - c.area.y, t.rect.w, t.rect.h, t.pixels.data(), t.stride);
    }
    m.stagedArea[1] = c.area;
    layout = c.layout;
    layout.panel = c.area;
    return true;
}

void UnityGlBackend::copyEyes(const Rect& rect, uint64_t image) { impl_->blit(0, rect, GLuint(image), rect.w, rect.h); }

void UnityGlBackend::copyPanel(const Rect& rect, uint64_t image, int imageW, int imageH) {
    impl_->blit(1, rect, GLuint(image), imageW, imageH);
}

void UnityGlBackend::copyPanelTile(const Rect& rect, uint64_t image, int, int imageH, int dx, int dy) {
    impl_->blitTile(1, rect, GLuint(image), imageH, dx, dy);
}

void UnityGlBackend::copyPanelInto(const Rect& rect, uint64_t image, int, int imageH, const Rect& dst) {
    impl_->blitInto(1, rect, GLuint(image), imageH, dst);
}

void UnityGlBackend::clearImageClear(uint64_t image, int, int) {
    impl_->target(GLuint(image));
    glDisable(GL_SCISSOR_TEST);
    glClearColor(0, 0, 0, 0);
    glClear(GL_COLOR_BUFFER_BIT);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::clearImage(uint64_t image, int, int) {
    impl_->target(GLuint(image));
    glDisable(GL_SCISSOR_TEST);
    glClearColor(0, 0, 0, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::opaqueRect(uint64_t image, int, int imageH, const Rect& r) {
    impl_->target(GLuint(image));
    glEnable(GL_SCISSOR_TEST);
    glScissor(r.x, imageH - r.y - r.h, r.w, r.h);  // GL rows count from the bottom
    glColorMask(GL_FALSE, GL_FALSE, GL_FALSE, GL_TRUE);
    glClearColor(0, 0, 0, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glColorMask(GL_TRUE, GL_TRUE, GL_TRUE, GL_TRUE);
    glDisable(GL_SCISSOR_TEST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::fillRect(uint64_t image, int, int imageH, const Rect& r, float red, float green, float blue, float alpha) {
    if (r.w <= 0 || r.h <= 0) return;
    impl_->target(GLuint(image));
    glEnable(GL_SCISSOR_TEST);
    glScissor(r.x, imageH - r.y - r.h, r.w, r.h);
    glClearColor(red, green, blue, alpha);
    glClear(GL_COLOR_BUFFER_BIT);
    glDisable(GL_SCISSOR_TEST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::generateMips(uint64_t image) {
    glBindTexture(GL_TEXTURE_2D, GLuint(image));
    glGenerateMipmap(GL_TEXTURE_2D);
    glBindTexture(GL_TEXTURE_2D, 0);
}

bool UnityGlBackend::fillsWholeImage() const { return true; }

void UnityGlBackend::paintCursor(uint64_t image, int size) {
    // A dark ring with a bright centre reads on both light and dark UI.
    impl_->target(GLuint(image));
    glDisable(GL_SCISSOR_TEST);
    glClearColor(0.05f, 0.05f, 0.05f, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glEnable(GL_SCISSOR_TEST);
    glScissor(4, 4, size - 8, size - 8);
    glClearColor(1, 1, 1, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glDisable(GL_SCISSOR_TEST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::paintColor(uint64_t image, int, uint8_t r, uint8_t g, uint8_t b) {
    impl_->target(GLuint(image));
    glDisable(GL_SCISSOR_TEST);
    glClearColor(r / 255.0f, g / 255.0f, b / 255.0f, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::paintPixels(uint64_t image, int w, int h, const uint8_t* rgba) {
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

std::string UnityGlBackend::captureStats() {
    Bridge& b = bridge();
    int copied, replaced;
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        copied = b.copied;
        replaced = b.replaced;
        b.copied = b.replaced = 0;
    }
    std::lock_guard<std::mutex> lock(impl_->mutex);
    char text[160];
    snprintf(text, sizeof text, ", handed over %d (%d replaced unshown), menus cut in %.1f ms", copied, replaced,
             impl_->menuReads ? impl_->menuTotal / impl_->menuReads : 0.0);
    impl_->menuReads = 0;
    impl_->menuTotal = 0;
    return text;
}

double UnityGlBackend::grabMs() {
    Bridge& b = bridge();
    std::lock_guard<std::mutex> lock(b.mutex);
    // The render thread's time for the hand-over, mean per frame.
    double mean = b.copyCount ? b.copyMs / b.copyCount : 0.0;
    b.copyMs = 0;
    b.copyCount = 0;
    return mean;
}

}  // namespace bvr
