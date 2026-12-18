#include "backend_unity_gl.h"

#include "gl_api.h"

#ifdef _WIN32
// The game is started with -force-glcore on Windows, so it draws with OpenGL there too: the
// same hand-off, with WGL in place of GLX.
#define XR_USE_PLATFORM_WIN32
#include <unknwn.h>  // IUnknown, which openxr_platform.h names and WIN32_LEAN_AND_MEAN leaves out
#else
#include "x11_errors.h"
#include <GL/glx.h>
#include <X11/Xlib.h>
#define XR_USE_PLATFORM_XLIB
#endif
#define XR_USE_GRAPHICS_API_OPENGL
#include <openxr/openxr_platform.h>

#include <array>
#include <chrono>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <map>
#include <string>
#include <thread>

namespace bvr {

namespace {

constexpr int64_t kGlSrgb8Alpha8 = 0x8C43;
constexpr int64_t kGlRgba8 = 0x8058;


using Clock = std::chrono::steady_clock;

double msSince(Clock::time_point t) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t).count();
}


// ---- Unity's side ------------------------------------------------------------------------

// A frame the compositor drew, waiting for its render event.
struct Pending {
    int event = 0;  // a multiple of 4: + 0 the window, + 1 and + 2 the left and right eye
    uint32_t poseId = 0;
    int w = 0, h = 0;
    int eyeW = 0, eyeH = 0;  // each eye's own texture; 0: the eyes are in the window
    Layout layout;
};

// A hand-off: Unity's back buffer of one frame (rows top-down like the window), and each
// eye's texture (rows bottom-up, as GL keeps them).
struct Slot {
    GLuint tex = 0;  // made and resized on the render thread, in Unity's context
    int w = 0, h = 0;
    GLuint eyeTex[2] = {0, 0};
    int eyeW = 0, eyeH = 0;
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
    int nextEvent = 4;            // guarded: a multiple of 4
    Slot slots[kSlots];           // fences, serial, pose and layout guarded; tex and size render thread only
    int latest = -1, reading = -1;  // guarded: the newest copy; the one the frame thread uses
    uint64_t serial = 0;            // guarded
    int copied = 0, replaced = 0;   // guarded: for captureStats
    double copyMs = 0;              // guarded: for grabMs
    int copyCount = 0;              // guarded: for grabMs
    std::atomic<bool> listening{false};  // a backend takes frames; otherwise nothing is copied
    std::atomic<bool> haveContext{false};
    // Unity's GL context, as seen on its render thread. Set once, before haveContext.
#ifdef _WIN32
    HDC dc = nullptr;
    HGLRC context = nullptr;
    HWND window = nullptr;
    int pixelFormat = 0;
    // Ours, made on the render thread sharing Unity's (made from another thread while Unity's
    // is current there, sharing fails on some drivers), and made current on the frame thread.
    HGLRC shared = nullptr;
#else
    Display* display = nullptr;
    GLXContext context = nullptr;
    GLXDrawable drawable = 0;
    int fbConfigId = 0;
#endif
    GLuint fbo = 0;  // Unity's context: framebuffer objects are not shared between contexts
    bool logged = false, loggedEye = false;
    // Render thread only: the frame whose window was copied, waiting for its eyes.
    int building = -1;
    Pending buildingFrame;
};

// Never destroyed: Unity's render thread may still call in while statics are torn down.
Bridge& bridge() {
    static Bridge* b = new Bridge;
    return *b;
}

// ---- menus -------------------------------------------------------------------------------

// Besiege keeps some menus "shown" but invisible, in more ways than the mod can tell apart.
// With the game view hidden the interface is drawn over black, so a menu that is all black
// has nothing to show. Each menu is sampled on a kProbe x kProbe grid (a nearest-neighbour
// shrink on the GPU, read back a frame or two later).
constexpr int kProbe = 24;
constexpr int kProbeCells = 64;  // menus probed per frame at most
constexpr int kProbeBuffers = 3;

bool cellLooksEmpty(const uint8_t* cell, int stride) {
    int black = 0;
    for (int y = 0; y < kProbe; y++) {
        const uint8_t* p = cell + size_t(y) * size_t(stride);
        for (int x = 0; x < kProbe; x++, p += 4)
            if (p[0] <= 3 && p[1] <= 3 && p[2] <= 3) black++;
    }
    return black * 100 >= kProbe * kProbe * 98;
}

// Copies a menu's tile 1:1, offset by `offset` in the source. key 1: a raised menu (a hovered
// button, a popup) is drawn by the mod over black, and black is where it has nothing, so
// alpha becomes 0 there and 1 elsewhere. key 2 (the title's logo and buttons): alpha from
// brightness, colour kept (layers are premultiplied), so text edges fade instead of keeping a
// dark fringe; anything a third bright or more is opaque.
const char* kVertexShader = R"(#version 130
void main() {
    vec2 p = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1)) * 2.0 - 1.0;
    gl_Position = vec4(p, 0.0, 1.0);
}
)";
// The chat's background never lets more of the world through than this leaves.
constexpr float kChatOpacity = 0.93f;

const char* kFragmentShader = R"(#version 130
uniform sampler2D src;
uniform ivec2 offset;
uniform int key;
uniform float floorAlpha;
uniform ivec4 area;   // the pane's viewport: x, y, width, height
out vec4 color;
void main() {
    vec4 c = texelFetch(src, ivec2(gl_FragCoord.xy) + offset, 0);
    float m = max(c.r, max(c.g, c.b));
    // Besiege's own menus are translucent dark over the game: dark pixels let the world through,
    // bright ones (text, icons) do not. Premultiplied, so the colour stays as drawn. How much
    // of the world the dark background lets through is the player's (floorAlpha, the mod's
    // menu opacity): at 0 the background goes, darkened with its alpha so it adds no glow.
    float menu = max(floorAlpha, clamp((m - 0.08) * 6.0, 0.0, 1.0));
    // Menus of icons (the fanned bars, the level editor's objects): their backgrounds are at most
    // 0.031 bright, the blocks and objects drawn on them mostly above 0.08. Those are opaque, as
    // on the monitor; on the gentler ramp their shaded sides let the world through.
    float icons = max(floorAlpha, clamp((m - 0.04) * 25.0, 0.0, 1.0));
    if (key == 1) c.a = m > 2.5 / 255.0 ? icons : 0.0;   // black see-through (fanned bars, raised parts)
    if (key == 6) c.a = icons;               // a whole menu of icons
    if (key == 2) c.a = min(1.0, m * 3.0);  // premultiplied: over black, as drawn; edges soft
    // Soft, over a grey card of its own (Krolmar's island texts, islandText: their pictures have a translucent grey
    // background, up to 0.26 bright): what is no brighter than that goes.
    if (key == 7) {
        float a = clamp((m - 0.28) * 4.0, 0.0, 1.0);
        c.rgb *= a / max(min(1.0, m * 3.0), 1e-4);
        c.a = a;
    }
    if (key == 3) c.a = menu;                // a whole menu
    if (key == 4) c.a = m > 2.5 / 255.0 ? 1.0 : 0.0;   // hard: a 3D model's picture
    if (key == 5) c.a = m > 2.5 / 255.0 ? 1.0 : 0.0;   // tips and info: opaque, to be read over anything
    // A skin list: black is see-through only where it does not lie inside the panel, i.e. where
    // some direction has no colour within 64 pixels. Keyed black see-through as popups are, a black
    // skin showed the world through it; opaque all over, the picture's empty margins showed as a
    // black frame.
    if (key == 9) {
        c.a = 1.0;
        if (m <= 2.5 / 255.0) {
            ivec2 at = ivec2(gl_FragCoord.xy);
            ivec2 lo = area.xy, hi = area.xy + area.zw - 1;
            ivec2 dirs[4] = ivec2[4](ivec2(1, 0), ivec2(-1, 0), ivec2(0, 1), ivec2(0, -1));
            for (int d = 0; d < 4 && c.a > 0.5; d++) {
                bool hit = false;
                for (int k = 2; k <= 64 && !hit; k += 2) {
                    ivec2 q = at + dirs[d] * k;
                    if (q.x < lo.x || q.y < lo.y || q.x > hi.x || q.y > hi.y) break;
                    vec3 o = texelFetch(src, q + offset, 0).rgb;
                    hit = max(o.r, max(o.g, o.b)) > 2.5 / 255.0;
                }
                if (!hit) c.a = 0.0;
            }
        }
    }
    if (key == 8) c.a = m;                   // drawn white over black, fading: its brightness is its opacity (value ruler)
    if ((key == 1 || key == 3 || key == 6) && c.a < m) c.rgb *= c.a / m;
    color = c;
}
)";

// A world's islands: the world's name, the back arrow, the objective counts and each level's name
// (and their hovered copies). On Krolmar their pictures have a translucent grey background (up to
// 0.26 bright) that soft keying made a card, and the hovered copies' black key an opaque one: keyed
// from 0.28 (key 7). The title's own planet tips (" TOOLTIP_TT") are not.
static bool islandText(const Pane& p) {
    const std::string& n = p.lift > 0 ? p.parent : p.name;
    if (n == "Title_KingdomName" || n == "Title_BackArrow" || n == "Title_OBJECTIVES") return true;
    return n.rfind("Title_", 0) == 0 && n.size() > 9 && n.compare(n.size() - 3, 3, "_TT") == 0 &&
           n.find(" TOOLTIP") == std::string::npos;
}

// Blur behind a menu: each menu's quad as the eye saw it (its corners in normalised device
// coordinates, a triangle strip), filled from a quarter-size copy of that eye's picture, softened
// further by 13 bilinear taps. Opaque: the menu is drawn over it, translucent.
const char* kBlurVertexShader = R"(#version 130
uniform vec2 corner[4];
void main() {
    gl_Position = vec4(corner[gl_VertexID], 0.0, 1.0);
}
)";
const char* kBlurFragmentShader = R"(#version 130
uniform sampler2D small;
uniform vec2 size;     // the eye image, pixels
uniform vec2 texel;    // one texel of the small copy, in texture coordinates
out vec4 color;
void main() {
    vec2 uv = gl_FragCoord.xy / size;
    vec3 c = texture(small, uv).rgb * 0.16;
    for (int i = 0; i < 6; i++) {
        float a = float(i) * 1.0472;
        vec2 d = vec2(cos(a), sin(a));
        c += texture(small, uv + d * texel * 1.6).rgb * 0.08;
        c += texture(small, uv + vec2(d.y, -d.x) * texel * 3.4).rgb * 0.06;
    }
    color = vec4(c, 1.0);
}
)";

// A menu's back (seen from behind): the menu's shape only, filled with Besiege's dark menu
// background at the player's menu opacity: no icons, no text, no blur. Where the menu is
// see-through (between the fanned bars' tiles) the back is too.
const char* kBackFragmentShader = R"(#version 130
uniform sampler2D small;
uniform vec2 size;     // the menu's image, pixels
uniform vec2 texel;    // x: the back's alpha (the menu opacity)
out vec4 color;
void main() {
    float a = smoothstep(0.01, 0.06, texture(small, gl_FragCoord.xy / size).a) * texel.x;
    color = vec4(vec3(0.035, 0.035, 0.04) * a, a);
}
)";

GLuint compileShader(GLenum type, const char* source) {
    GLuint shader = glCreateShader(type);
    glShaderSource(shader, 1, &source, nullptr);
    glCompileShader(shader);
    GLint ok = 0;
    glGetShaderiv(shader, GL_COMPILE_STATUS, &ok);
    if (!ok) {
        char log[1024] = {};
        glGetShaderInfoLog(shader, sizeof log, nullptr, log);
        fprintf(stderr, "[vr] menu shader: %s\n", log);
        glDeleteShader(shader);
        return 0;
    }
    return shader;
}

}  // namespace

// ---- render thread -----------------------------------------------------------------------

namespace unitygl {

bool haveContext() { return bridge().haveContext; }

int queueFrame(uint32_t poseId, int w, int h, int eyeW, int eyeH, const Layout& layout) {
    Bridge& b = bridge();
    std::lock_guard<std::mutex> lock(b.mutex);
    Pending p;
    p.event = b.nextEvent;
    b.nextEvent = b.nextEvent >= 0x3FFFFFF0 ? 4 : b.nextEvent + 4;
    p.poseId = poseId;
    p.w = w;
    p.h = h;
    p.eyeW = eyeW;
    p.eyeH = eyeH;
    p.layout = layout;
    if (eyeW > 0 && eyeH > 0) {  // where the plugin finds them: side by side, each its own texture
        p.layout.left = Rect{0, 0, eyeW, eyeH};
        p.layout.right = Rect{eyeW, 0, eyeW, eyeH};
    }
    b.pending.push_back(std::move(p));
    while (b.pending.size() > 8) b.pending.pop_front();  // events that never came (VR off mid-frame)
    return b.pending.back().event;
}

void publish(int w, Pending& frame);
void copyEye(int eventId);

void onRenderEvent(int eventId) {
    Bridge& b = bridge();
#ifdef _WIN32
    if (!b.haveContext) {
        HGLRC ctx = wglGetCurrentContext();
        HDC dc = wglGetCurrentDC();
        if (!ctx || !dc) return;
        if (!gl::load()) {
            fprintf(stderr, "[vr] the game's OpenGL lacks what the plugin needs (start it with -force-glcore)\n");
            return;
        }
        typedef HGLRC(WINAPI * CreateContextAttribs)(HDC, HGLRC, const int*);
        CreateContextAttribs create = (CreateContextAttribs)(void*)wglGetProcAddress("wglCreateContextAttribsARB");
        const int attributes[] = {0};
        b.shared = create ? create(dc, ctx, attributes) : nullptr;
        if (!b.shared) {
            // Created alone, then shared; the new context has no objects yet, as sharing wants.
            b.shared = wglCreateContext(dc);
            if (b.shared && !wglShareLists(ctx, b.shared)) {
                wglDeleteContext(b.shared);
                b.shared = nullptr;
            }
        }
        if (!b.shared) {
            fprintf(stderr, "[vr] cannot make a GL context shared with the game's (error %lu)\n", GetLastError());
            return;
        }
        b.dc = dc;
        b.context = ctx;
        b.window = WindowFromDC(dc);
        b.pixelFormat = GetPixelFormat(dc);
        fprintf(stderr, "[vr] the game's GL context: window %p, pixel format %d, %s, %s\n", (void*)b.window,
                b.pixelFormat, (const char*)glGetString(GL_RENDERER), (const char*)glGetString(GL_VERSION));
        b.haveContext = true;
    }
#else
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
#endif
    if (eventId <= 0) return;
    if ((eventId & 3) != 0) {
        copyEye(eventId);
        return;
    }

    Pending frame;
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        size_t i = 0;
        while (i < b.pending.size() && b.pending[i].event != eventId) i++;
        if (i == b.pending.size()) return;
        frame = std::move(b.pending[i]);
        b.pending.erase(b.pending.begin(), b.pending.begin() + long(i) + 1);
    }
    b.building = -1;
    if (!b.listening || frame.w <= 0 || frame.h <= 0) return;
    const auto t0 = Clock::now();

    int w = 0;
    GLsync waitFor = nullptr;
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        while (w < kSlots && (w == b.latest || w == b.reading)) w++;
        if (w == kSlots) return;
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
    if (!b.logged) {
        b.logged = true;
        GLenum err = glGetError();
        fprintf(stderr, "[vr] first frame handed over: %dx%d from framebuffer %d%s\n", frame.w, frame.h, prevDraw,
                err ? ", with a GL error" : "");
    }
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        b.copyMs += msSince(t0);
    }
    if (frame.eyeW > 0 && frame.eyeH > 0) {  // published once both eyes are copied too
        b.building = w;
        b.buildingFrame = std::move(frame);
        return;
    }
    publish(w, frame);
}

// The frame in slot `w` is complete: fence it and make it the newest.
void publish(int w, Pending& frame) {
    Bridge& b = bridge();
    Slot& s = b.slots[w];
    GLsync fence = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    glFlush();  // the frame thread's context waits on the fence: it must reach the GPU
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
}

// An eye of the frame being built: the mod made that eye's texture Unity's render target just
// before this event, so it is the framebuffer bound for drawing. Copied the same size (an
// antialiased framebuffer can only be resolved that way), so rows stay bottom-up.
void copyEye(int eventId) {
    Bridge& b = bridge();
    const int eye = (eventId & 3) - 1;
    if (eye > 1 || b.building < 0 || b.buildingFrame.event != (eventId & ~3)) return;
    const auto t0 = Clock::now();
    Pending& frame = b.buildingFrame;
    Slot& s = b.slots[b.building];
    GLint prevDraw = 0, prevRead = 0, prevTex = 0, prevUnpack = 0, prevReadBuffer = 0;
    glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &prevDraw);
    glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &prevRead);
    if (!b.loggedEye) {
        b.loggedEye = true;
        fprintf(stderr, "[vr] first eye handed over: %dx%d from framebuffer %d\n", frame.eyeW, frame.eyeH, prevDraw);
    }
    if (prevDraw == 0) {  // not the eye's texture: Unity did not bind it
        b.building = -1;
        return;
    }
    const GLboolean scissor = glIsEnabled(GL_SCISSOR_TEST);
    const GLboolean srgb = glIsEnabled(GL_FRAMEBUFFER_SRGB);
    if (!s.eyeTex[eye] || s.eyeW != frame.eyeW || s.eyeH != frame.eyeH) {
        glGetIntegerv(GL_TEXTURE_BINDING_2D, &prevTex);
        glGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &prevUnpack);
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
        for (int e = 0; e < 2; e++) {
            if (s.eyeTex[e]) glDeleteTextures(1, &s.eyeTex[e]);
            glGenTextures(1, &s.eyeTex[e]);
            glBindTexture(GL_TEXTURE_2D, s.eyeTex[e]);
            glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
            glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
            glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, frame.eyeW, frame.eyeH, 0, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        }
        glBindTexture(GL_TEXTURE_2D, GLuint(prevTex));
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, GLuint(prevUnpack));
        s.eyeW = frame.eyeW;
        s.eyeH = frame.eyeH;
    }
    glBindFramebuffer(GL_READ_FRAMEBUFFER, GLuint(prevDraw));
    glGetIntegerv(GL_READ_BUFFER, &prevReadBuffer);  // the eye framebuffer's own state
    glReadBuffer(GL_COLOR_ATTACHMENT0);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, b.fbo);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, s.eyeTex[eye], 0);
    if (scissor) glDisable(GL_SCISSOR_TEST);
    if (srgb) glDisable(GL_FRAMEBUFFER_SRGB);
    glBlitFramebuffer(0, 0, frame.eyeW, frame.eyeH, 0, 0, frame.eyeW, frame.eyeH, GL_COLOR_BUFFER_BIT, GL_NEAREST);
    if (srgb) glEnable(GL_FRAMEBUFFER_SRGB);
    if (scissor) glEnable(GL_SCISSOR_TEST);
    glReadBuffer(GLenum(prevReadBuffer));
    glBindFramebuffer(GL_READ_FRAMEBUFFER, GLuint(prevRead));
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, GLuint(prevDraw));
    {
        std::lock_guard<std::mutex> lock(b.mutex);
        b.copyMs += msSince(t0);
    }
    if (eye == 1) {
        const int w = b.building;
        b.building = -1;
        publish(w, frame);
    }
}

}  // namespace unitygl

// ---- frame thread ------------------------------------------------------------------------

struct UnityGlBackend::Impl {
    const std::atomic<bool>* quit = nullptr;
#ifdef _WIN32
    // A hidden window of the game's pixel format, for our context to be current on.
    HWND hidden = nullptr;
    HDC hiddenDc = nullptr;
    HGLRC context = nullptr;
    XrGraphicsBindingOpenGLWin32KHR bindingInfo{XR_TYPE_GRAPHICS_BINDING_OPENGL_WIN32_KHR};
#else
    Display* display = nullptr;
    GLXFBConfig fbConfig = nullptr;
    GLXPbuffer pbuffer = 0;
    GLXContext context = nullptr;
    XrGraphicsBindingOpenGLXlibKHR bindingInfo{XR_TYPE_GRAPHICS_BINDING_OPENGL_XLIB_KHR};
#endif
    GLuint readFbo = 0, drawFbo = 0;
    uintptr_t windowId = 0;

    // [0] the window: the hand-off texture in use; [1] the menus: our own texture.
    GLuint staging[2] = {0, 0};
    GLuint eyeTex[2] = {0, 0};  // the hand-off's eye textures, 0: the eyes are in the window
    Rect stagedArea[2];
    int menuW = 0, menuH = 0;
    uint64_t lastSerial = 0;
    bool menus = true;

    // Menus: each new frame's tiles are copied on the GPU into staging[1] (the panel area,
    // rows top-down like the frame), the same frame the eyes come from, so tiles and layout
    // always match. Whether a menu really shows comes from the probes, by name.
    GLuint keyProgram = 0;
    GLint offsetAt = -1, keyAt = -1, floorAt = -1, areaAt = -1;
    GLuint blurProgram = 0;
    GLint cornerAt = -1, sizeAt = -1, texelAt = -1;
    GLuint halfTex[2] = {0, 0}, quarterTex[2] = {0, 0};
    int blurW[2] = {0, 0}, blurH[2] = {0, 0};
    bool panelFresh = false;
    Layout panelLayout;
    GLuint probeTex = 0;
    struct Probe {
        GLuint pbo = 0;
        uint8_t* ptr = nullptr;
        GLsync fence = nullptr;
        std::vector<std::string> names;
    };
    Probe probes[kProbeBuffers];
    int probeNext = 0;
    std::map<std::string, bool> looksEmpty;  // by menu name, from the last probe of it
    double cutMs = 0;
    int cuts = 0;

    ~Impl() {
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
            for (Probe& p : probes) {
                if (p.fence) glDeleteSync(p.fence);
                if (p.pbo) {
                    glBindBuffer(GL_PIXEL_PACK_BUFFER, p.pbo);
                    glUnmapBuffer(GL_PIXEL_PACK_BUFFER);
                    glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
                    glDeleteBuffers(1, &p.pbo);
                }
            }
            if (keyProgram) glDeleteProgram(keyProgram);
            if (blurProgram) glDeleteProgram(blurProgram);
            if (backProgram) glDeleteProgram(backProgram);
            glDeleteTextures(3, backTex);
            glDeleteTextures(2, halfTex);
            glDeleteTextures(2, quarterTex);
            glDeleteTextures(1, &probeTex);
            glDeleteTextures(1, &staging[1]);
            glDeleteFramebuffers(1, &readFbo);
            glDeleteFramebuffers(1, &drawFbo);
            glFinish();
#ifdef _WIN32
            wglMakeCurrent(nullptr, nullptr);
            // The context stays: it was made on the render thread for the game's context, and the
            // next session makes it current again.
        }
        if (hiddenDc) ReleaseDC(hidden, hiddenDc);
        if (hidden) DestroyWindow(hidden);
#else
            glXMakeContextCurrent(display, None, None, nullptr);
            glXDestroyContext(display, context);
        }
        if (pbuffer) glXDestroyPbuffer(display, pbuffer);
        if (display) XCloseDisplay(display);
#endif
    }

    void makeBlurGl() {
        GLuint vs = compileShader(GL_VERTEX_SHADER, kBlurVertexShader);
        GLuint fs = compileShader(GL_FRAGMENT_SHADER, kBlurFragmentShader);
        if (!vs || !fs) return;
        blurProgram = glCreateProgram();
        glAttachShader(blurProgram, vs);
        glAttachShader(blurProgram, fs);
        glBindFragDataLocation(blurProgram, 0, "color");
        glLinkProgram(blurProgram);
        glDeleteShader(vs);
        glDeleteShader(fs);
        GLint ok = 0;
        glGetProgramiv(blurProgram, GL_LINK_STATUS, &ok);
        if (!ok) {
            fprintf(stderr, "[vr] blur shader did not link\n");
            glDeleteProgram(blurProgram);
            blurProgram = 0;
            return;
        }
        glUseProgram(blurProgram);
        glUniform1i(glGetUniformLocation(blurProgram, "small"), 0);
        cornerAt = glGetUniformLocation(blurProgram, "corner");
        sizeAt = glGetUniformLocation(blurProgram, "size");
        texelAt = glGetUniformLocation(blurProgram, "texel");
        glUseProgram(0);
    }

    GLuint backProgram = 0;
    GLint backSizeAt = -1, backTexelAt = -1, backCornerAt = -1;
    GLuint backTex[3] = {0, 0, 0};  // [0]: a copy of the menu's image to read its shape from
    int backW = 0, backH = 0;
    float backAlpha = 0.85f;

    void makeBackGl() {
        GLuint vs = compileShader(GL_VERTEX_SHADER, kBlurVertexShader);
        GLuint fs = compileShader(GL_FRAGMENT_SHADER, kBackFragmentShader);
        if (!vs || !fs) return;
        backProgram = glCreateProgram();
        glAttachShader(backProgram, vs);
        glAttachShader(backProgram, fs);
        glBindFragDataLocation(backProgram, 0, "color");
        glLinkProgram(backProgram);
        glDeleteShader(vs);
        glDeleteShader(fs);
        GLint ok = 0;
        glGetProgramiv(backProgram, GL_LINK_STATUS, &ok);
        if (!ok) {
            fprintf(stderr, "[vr] back shader did not link\n");
            glDeleteProgram(backProgram);
            backProgram = 0;
            return;
        }
        glUseProgram(backProgram);
        glUniform1i(glGetUniformLocation(backProgram, "small"), 0);
        backCornerAt = glGetUniformLocation(backProgram, "corner");
        backSizeAt = glGetUniformLocation(backProgram, "size");
        backTexelAt = glGetUniformLocation(backProgram, "texel");
        glUseProgram(0);
    }

    void backSide(GLuint image, int w, int h) {
        if (!backProgram || w < 8 || h < 8) return;
        auto shrink = [&](GLuint from, int fw, int fh, GLuint to, int tw, int th) {
            glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
            glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, from, 0);
            glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
            glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, to, 0);
            glBlitFramebuffer(0, 0, fw, fh, 0, 0, tw, th, GL_COLOR_BUFFER_BIT, GL_LINEAR);
        };
        glDisable(GL_SCISSOR_TEST);
        if (backW != w || backH != h) {
            sizeTexture(backTex[0], w, h);
            backW = w;
            backH = h;
        }
        shrink(image, w, h, backTex[0], w, h);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, image, 0);
        glViewport(0, 0, w, h);
        glDisable(GL_BLEND);
        glDisable(GL_DEPTH_TEST);
        glDisable(GL_CULL_FACE);
        glActiveTexture(GL_TEXTURE0);
        glBindTexture(GL_TEXTURE_2D, backTex[0]);
        glUseProgram(backProgram);
        static const float whole[8] = {-1, -1, 1, -1, -1, 1, 1, 1};
        glUniform2fv(backCornerAt, 4, whole);
        glUniform2f(backSizeAt, float(w), float(h));
        glUniform2f(backTexelAt, backAlpha, 0.0f);
        glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);
        glUseProgram(0);
        glBindTexture(GL_TEXTURE_2D, 0);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }

    static void sizeTexture(GLuint& tex, int w, int h) {
        if (!tex) glGenTextures(1, &tex);
        glBindTexture(GL_TEXTURE_2D, tex);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, w, h, 0, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        glBindTexture(GL_TEXTURE_2D, 0);
    }

    void blurBehind(int eye, GLuint image, int w, int h, const std::vector<std::array<float, 8>>& quads) {
        if (!blurProgram || !eyeTex[eye] || quads.empty() || w < 8 || h < 8) return;
        if (blurW[eye] != w || blurH[eye] != h) {
            sizeTexture(halfTex[eye], w / 2, h / 2);
            sizeTexture(quarterTex[eye], w / 4, h / 4);
            blurW[eye] = w;
            blurH[eye] = h;
        }
        // Down to a quarter in two linear halvings: a box blur of four pixels, cheaply.
        auto shrink = [&](GLuint from, int fw, int fh, GLuint to, int tw, int th) {
            glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
            glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, from, 0);
            glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
            glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, to, 0);
            glBlitFramebuffer(0, 0, fw, fh, 0, 0, tw, th, GL_COLOR_BUFFER_BIT, GL_LINEAR);
        };
        shrink(eyeTex[eye], w, h, halfTex[eye], w / 2, h / 2);
        shrink(halfTex[eye], w / 2, h / 2, quarterTex[eye], w / 4, h / 4);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, image, 0);
        glViewport(0, 0, w, h);
        glDisable(GL_BLEND);
        glDisable(GL_DEPTH_TEST);
        glDisable(GL_SCISSOR_TEST);
        glDisable(GL_CULL_FACE);
        glActiveTexture(GL_TEXTURE0);
        glBindTexture(GL_TEXTURE_2D, quarterTex[eye]);
        glUseProgram(blurProgram);
        glUniform2f(sizeAt, float(w), float(h));
        glUniform2f(texelAt, 4.0f / float(w), 4.0f / float(h));
        for (const auto& q : quads) {
            glUniform2fv(cornerAt, 4, q.data());
            glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);
        }
        glUseProgram(0);
        glBindTexture(GL_TEXTURE_2D, 0);
        glBindFramebuffer(GL_FRAMEBUFFER, 0);
    }

    bool makeMenuGl() {
        GLuint vs = compileShader(GL_VERTEX_SHADER, kVertexShader);
        GLuint fs = compileShader(GL_FRAGMENT_SHADER, kFragmentShader);
        if (!vs || !fs) return false;
        keyProgram = glCreateProgram();
        glAttachShader(keyProgram, vs);
        glAttachShader(keyProgram, fs);
        glBindFragDataLocation(keyProgram, 0, "color");
        glLinkProgram(keyProgram);
        glDeleteShader(vs);
        glDeleteShader(fs);
        GLint ok = 0;
        glGetProgramiv(keyProgram, GL_LINK_STATUS, &ok);
        if (!ok) {
            fprintf(stderr, "[vr] menu shader did not link\n");
            glDeleteProgram(keyProgram);
            keyProgram = 0;
            return false;
        }
        makeBlurGl();
        makeBackGl();
        glUseProgram(keyProgram);
        glUniform1i(glGetUniformLocation(keyProgram, "src"), 0);
        offsetAt = glGetUniformLocation(keyProgram, "offset");
        keyAt = glGetUniformLocation(keyProgram, "key");
        floorAt = glGetUniformLocation(keyProgram, "floorAlpha");
        areaAt = glGetUniformLocation(keyProgram, "area");
        glUseProgram(0);

        glGenTextures(1, &probeTex);
        glBindTexture(GL_TEXTURE_2D, probeTex);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, kProbe * kProbeCells, kProbe, 0, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
        glBindTexture(GL_TEXTURE_2D, 0);
        const size_t bytes = size_t(kProbe) * kProbeCells * kProbe * 4;
        const GLbitfield flags = GL_MAP_READ_BIT | GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT;
        for (Probe& p : probes) {
            glGenBuffers(1, &p.pbo);
            glBindBuffer(GL_PIXEL_PACK_BUFFER, p.pbo);
            glBufferStorage(GL_PIXEL_PACK_BUFFER, GLsizeiptr(bytes), nullptr, flags | GL_CLIENT_STORAGE_BIT);
            p.ptr = (uint8_t*)glMapBufferRange(GL_PIXEL_PACK_BUFFER, 0, GLsizeiptr(bytes), flags);
        }
        glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
        return true;
    }

    // Probes whose readback has landed: which menus looked all black.
    void readProbes() {
        for (Probe& p : probes) {
            if (!p.fence || glClientWaitSync(p.fence, 0, 0) == GL_TIMEOUT_EXPIRED) continue;
            glDeleteSync(p.fence);
            p.fence = nullptr;
            const int stride = kProbe * kProbeCells * 4;
            for (size_t i = 0; i < p.names.size(); i++)
                looksEmpty[p.names[i]] = p.ptr && cellLooksEmpty(p.ptr + i * kProbe * 4, stride);
        }
    }

    // The frame just taken (staging[0], w x h): copy every menu's tile into staging[1], and
    // shrink the unraised ones into the probe texture for reading back.
    void cutMenus(const Layout& layout, int w, int h) {
        panelFresh = false;
        readProbes();
        const Rect& a = layout.panel;
        if (!menus || !keyProgram || a.empty() || a.x < 0 || a.y < 0 || a.right() > w || a.bottom() > h) return;
        auto t0 = Clock::now();
        ensureMenuStaging(a.w, a.h);
        glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawFbo);
        glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[1], 0);
        glDisable(GL_BLEND);
        glDisable(GL_DEPTH_TEST);
        glDisable(GL_SCISSOR_TEST);
        glDisable(GL_CULL_FACE);
        glActiveTexture(GL_TEXTURE0);
        glBindTexture(GL_TEXTURE_2D, staging[0]);
        glUseProgram(keyProgram);
        glUniform2i(offsetAt, a.x, a.y);
        glUniform1f(floorAt, layout.menuOpacity);
        backAlpha = std::max(0.5f, std::min(1.0f, layout.menuOpacity));
        panelLayout = layout;
        for (Pane& p : panelLayout.panes) {
            const Rect& r = p.atlas;
            const bool inside = !r.empty() && r.x >= a.x && r.y >= a.y && r.right() <= a.right() && r.bottom() <= a.bottom();
            p.hidden = !inside;
            if (!inside) continue;
            glViewport(r.x - a.x, r.y - a.y, r.w, r.h);
            // The time knob's dial (VRTimeKnob) is a disc of the fanned bars' tile on black: keyed as they are.
            glUniform4i(areaAt, r.x - a.x, r.y - a.y, r.w, r.h);
            glUniform1i(keyAt, p.linearKey ? 8 : p.solid ? 9 : (p.softKey || p.keyed) && islandText(p) ? 7 : p.softKey ? 2 : p.eyeOnly ? 4 : (p.keyed && (p.lift == 3 || p.lift == 2)) ? 5 : p.keyed || p.name == "VRTimeKnob" ? 1
                                   : translucentMenu(p) ? (p.name == "Snap_left" ? 6 : 3) : 0);
            // The multiplayer chat's lines are Besiege's greys (server lines, "GLOBAL" at 60 %): over
            // its panel at the menu opacity, the bright sky blurred through it left them hard to read.
            const bool darker = p.lift == 0 && p.name == "Canvas_ChatView";
            if (darker) glUniform1f(floorAt, std::max(layout.menuOpacity, kChatOpacity));
            glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);
            if (darker) glUniform1f(floorAt, layout.menuOpacity);
        }
        glUseProgram(0);
        glBindTexture(GL_TEXTURE_2D, 0);

        // The probes: unraised menus only (a raised part is only sent while it shows, and
        // drawn alone over black, a dark one would look empty).
        Probe& probe = probes[probeNext];
        if (!probe.fence && probe.ptr) {
            probe.names.clear();
            glBindFramebuffer(GL_READ_FRAMEBUFFER, readFbo);
            glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, staging[0], 0);
            glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, probeTex, 0);
            for (const Pane& p : panelLayout.panes) {
                if (p.hidden || p.lift > 0 || int(probe.names.size()) >= kProbeCells) continue;
                const int x = int(probe.names.size()) * kProbe;
                const Rect& r = p.atlas;
                glBlitFramebuffer(r.x, r.y, r.right(), r.bottom(), x, 0, x + kProbe, kProbe, GL_COLOR_BUFFER_BIT, GL_NEAREST);
                probe.names.push_back(p.name);
            }
            if (!probe.names.empty()) {
                glBindFramebuffer(GL_READ_FRAMEBUFFER, drawFbo);
                glBindBuffer(GL_PIXEL_PACK_BUFFER, probe.pbo);
                glPixelStorei(GL_PACK_ALIGNMENT, 4);
                glPixelStorei(GL_PACK_ROW_LENGTH, 0);
                glReadPixels(0, 0, kProbe * kProbeCells, kProbe, GL_BGRA, GL_UNSIGNED_BYTE, nullptr);
                glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
                probe.fence = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
                probeNext = (probeNext + 1) % kProbeBuffers;
            }
        }
        glBindFramebuffer(GL_FRAMEBUFFER, 0);

        // A menu not probed yet is held back: Besiege's invisible ones must not flash up.
        for (Pane& p : panelLayout.panes) {
            if (p.hidden || p.lift > 0) continue;
            auto known = looksEmpty.find(p.name);
            p.hidden = (!fixedWindow(p.name) || p.name == "LevelTitle") && (known == looksEmpty.end() || known->second);
        }
        stagedArea[1] = a;
        panelFresh = true;
        cutMs += msSince(t0);
        cuts++;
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

#ifdef _WIN32
    {
        WNDCLASSA wc{};
        wc.lpfnWndProc = DefWindowProcA;
        wc.hInstance = GetModuleHandleA(nullptr);
        wc.lpszClassName = "BesiegeVRContext";
        RegisterClassA(&wc);  // fails harmlessly when already registered by an earlier session
        m.hidden = CreateWindowA("BesiegeVRContext", "BesiegeVR", WS_POPUP, 0, 0, 16, 16, nullptr, nullptr,
                                 wc.hInstance, nullptr);
        m.hiddenDc = m.hidden ? GetDC(m.hidden) : nullptr;
        PIXELFORMATDESCRIPTOR pfd{};
        if (!m.hiddenDc || !DescribePixelFormat(b.dc, b.pixelFormat, sizeof pfd, &pfd) ||
            !SetPixelFormat(m.hiddenDc, b.pixelFormat, &pfd)) {
            fprintf(stderr, "[vr] cannot give a window the game's pixel format (error %lu)\n", GetLastError());
            return false;
        }
        m.context = b.shared;
        if (!wglMakeCurrent(m.hiddenDc, m.context)) {
            fprintf(stderr, "[vr] cannot make the shared GL context current (error %lu)\n", GetLastError());
            m.context = nullptr;
            return false;
        }
    }
    fprintf(stderr, "[vr] OpenGL: %s, shared with the game's context\n", (const char*)glGetString(GL_RENDERER));
    m.windowId = uintptr_t(b.window);
    {
        RECT r{};
        GetClientRect(b.window, &r);
        fprintf(stderr, "[vr] game window %p, %ldx%ld\n", (void*)b.window, r.right - r.left, r.bottom - r.top);
    }
    m.bindingInfo.hDC = m.hiddenDc;
    m.bindingInfo.hGLRC = m.context;
#else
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
#endif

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

void UnityGlBackend::startCapture(Link&, const std::string&, bool menus) {
    Impl& m = *impl_;
    m.menus = menus && (m.keyProgram || m.makeMenuGl());
    if (menus && !m.menus) fprintf(stderr, "[vr] menus off: no shader for them\n");
    bridge().listening = true;
}

void UnityGlBackend::stopCapture() { bridge().listening = false; }

uintptr_t UnityGlBackend::window() const { return impl_->windowId; }

bool UnityGlBackend::takeEyes(uint32_t& id, Layout& layout) {
    Impl& m = *impl_;
    Bridge& b = bridge();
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
        m.eyeTex[0] = slot.eyeW > 0 ? slot.eyeTex[0] : 0;
        m.eyeTex[1] = slot.eyeW > 0 ? slot.eyeTex[1] : 0;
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
    m.cutMenus(layout, w, h);
    return true;
}

bool UnityGlBackend::takePanel(Layout& layout) {
    Impl& m = *impl_;
    if (!m.panelFresh) return false;
    m.panelFresh = false;
    layout = m.panelLayout;
    return true;
}

void UnityGlBackend::copyEyes(const Rect& rect, uint64_t image) {
    Impl& m = *impl_;
    const int eye = rect.x > 0 ? 1 : 0;  // the eyes are side by side, left at 0
    if (!m.eyeTex[eye]) {
        m.blit(0, rect, GLuint(image), rect.w, rect.h);
        return;
    }
    // Both bottom-up: a straight copy.
    glBindFramebuffer(GL_READ_FRAMEBUFFER, m.readFbo);
    glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, m.eyeTex[eye], 0);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, m.drawFbo);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, GLuint(image), 0);
    glBlitFramebuffer(0, 0, rect.w, rect.h, 0, 0, rect.w, rect.h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
}

void UnityGlBackend::backSide(uint64_t image, int w, int h) { impl_->backSide(GLuint(image), w, h); }

void UnityGlBackend::blurBehind(int eye, uint64_t image, int w, int h, const std::vector<std::array<float, 8>>& quads) {
    impl_->blurBehind(eye, GLuint(image), w, h, quads);
}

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
    char text[160];
    snprintf(text, sizeof text, ", handed over %d (%d replaced unshown), menus cut in %.2f ms", copied, replaced,
             impl_->cuts ? impl_->cutMs / impl_->cuts : 0.0);
    impl_->cuts = 0;
    impl_->cutMs = 0;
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
