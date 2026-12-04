// Native half of the spike (see VrSpike.cs). Throwaway: not part of the mod.
//
// Render thread (GL.IssuePluginEvent): copies the game's RenderTexture into one of three
// hand-off textures and fences it. Frame thread: its own GL context shared with Unity's,
// an OpenXR session bound to that context, a frame loop at the headset's rate that copies
// the newest hand-off texture into a quad layer's swapchain.
#define XR_USE_PLATFORM_XLIB
#define XR_USE_GRAPHICS_API_OPENGL
#include <X11/Xlib.h>
#include <GL/glx.h>
#include <GL/gl.h>
#include <GL/glext.h>
#include <openxr/openxr.h>
#include <openxr/openxr_platform.h>

#include <atomic>
#include <chrono>
#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

// ---- Unity's plugin interface, declared by hand (IUnityInterface.h, IUnityGraphics.h) ----
struct UnityInterfaceGUID { unsigned long long high, low; };
struct IUnityInterface {};
struct IUnityInterfaces {
    IUnityInterface* (*GetInterface)(UnityInterfaceGUID guid);
    void (*RegisterInterface)(UnityInterfaceGUID guid, IUnityInterface* ptr);
};
struct IUnityGraphics {
    int (*GetRenderer)();
    void (*RegisterDeviceEventCallback)(void (*)(int));
    void (*UnregisterDeviceEventCallback)(void (*)(int));
};
static const UnityInterfaceGUID kGraphicsGuid = {0x7CBA0A9CA4DDB544ULL, 0x8C5AD4926EB17B11ULL};

// ---- log ----
static FILE* logFile;
static std::mutex logMutex;
static void logf(const char* fmt, ...) {
    std::lock_guard<std::mutex> l(logMutex);
    if (!logFile) {
        std::string path = std::string(getenv("HOME") ? getenv("HOME") : "/tmp") + "/.config/besiege-vr/spike.log";
        logFile = fopen(path.c_str(), "w");
        if (!logFile) logFile = stderr;
    }
    auto now = std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
    fprintf(logFile, "[%.3f] ", now);
    va_list a; va_start(a, fmt); vfprintf(logFile, fmt, a); va_end(a);
    fputc('\n', logFile); fflush(logFile);
}

// ---- GL entry points (not all exported by libGL) ----
static PFNGLCOPYIMAGESUBDATAPROC pCopyImageSubData;
static PFNGLFENCESYNCPROC pFenceSync;
static PFNGLWAITSYNCPROC pWaitSync;
static PFNGLDELETESYNCPROC pDeleteSync;
static PFNGLCREATETEXTURESPROC pCreateTextures;
static PFNGLTEXTURESTORAGE2DPROC pTextureStorage2D;
static PFNGLGETTEXTURELEVELPARAMETERIVPROC pGetTextureLevelParameteriv;
static PFNGLGETTEXTURESUBIMAGEPROC pGetTextureSubImage;
template <class T> static void load(T& f, const char* name) { f = (T)glXGetProcAddressARB((const GLubyte*)name); }
static void loadGl() {
    load(pCopyImageSubData, "glCopyImageSubData");
    load(pFenceSync, "glFenceSync");
    load(pWaitSync, "glWaitSync");
    load(pDeleteSync, "glDeleteSync");
    load(pCreateTextures, "glCreateTextures");
    load(pTextureStorage2D, "glTextureStorage2D");
    load(pGetTextureLevelParameteriv, "glGetTextureLevelParameteriv");
    load(pGetTextureSubImage, "glGetTextureSubImage");
}

// ---- shared state ----
static IUnityInterfaces* unity;
static std::atomic<bool> pluginLoadCalled{false};
static std::atomic<GLuint> gameTex{0}; static int texW, texH;
static Display* unityDpy; static GLXContext unityCtx; static GLXDrawable unityDrawable; static int fbconfigId;
static bool renderInit, handoffReady;
static GLuint handoff[3];
static GLsync written[3], read_[3];
static std::mutex slotMutex;
static int latest = -1, reading = -1;
static std::atomic<int> gameFrames{0}, headsetFrames{0}, newFrames{0};
static std::atomic<bool> stop{false};
static std::thread frameThread;
static char status[512] = "starting";
static std::mutex statusMutex;
static void setStatus(const char* fmt, ...) {
    std::lock_guard<std::mutex> l(statusMutex);
    va_list a; va_start(a, fmt); vsnprintf(status, sizeof status, fmt, a); va_end(a);
}

static void frameLoop();

// ---- render thread ----
static void initOnRenderThread() {
    renderInit = true;
    loadGl();
    unityCtx = glXGetCurrentContext();
    unityDpy = glXGetCurrentDisplay();
    unityDrawable = glXGetCurrentDrawable();
    logf("render thread: ctx %p dpy %p drawable 0x%lx GL %s | %s", (void*)unityCtx, (void*)unityDpy,
         (unsigned long)unityDrawable, (const char*)glGetString(GL_VERSION), (const char*)glGetString(GL_RENDERER));
    if (!unityCtx || !unityDpy) { setStatus("no GLX context on the render thread"); return; }
    glXQueryContext(unityDpy, unityCtx, GLX_FBCONFIG_ID, &fbconfigId);
    GLint w = 0, h = 0, fmt = 0;
    pGetTextureLevelParameteriv(gameTex, 0, GL_TEXTURE_WIDTH, &w);
    pGetTextureLevelParameteriv(gameTex, 0, GL_TEXTURE_HEIGHT, &h);
    pGetTextureLevelParameteriv(gameTex, 0, GL_TEXTURE_INTERNAL_FORMAT, &fmt);
    logf("game texture %u: %dx%d internal format 0x%x (C# said %dx%d), fbconfig id 0x%x", (unsigned)gameTex.load(), w, h, fmt,
         texW, texH, fbconfigId);
    pCreateTextures(GL_TEXTURE_2D, 3, handoff);
    for (int i = 0; i < 3; i++) pTextureStorage2D(handoff[i], 1, GL_RGBA8, texW, texH);
    glFlush();
    handoffReady = glGetError() == GL_NO_ERROR;
    logf("hand-off textures %u %u %u: %s", handoff[0], handoff[1], handoff[2], handoffReady ? "ok" : "GL error");
    if (handoffReady && !getenv("VRSPIKE_NO_XR")) frameThread = std::thread(frameLoop);
}

static void onRenderEvent(int id) {
    if (id != 1 || !gameTex) return;
    if (!renderInit) initOnRenderThread();
    if (!handoffReady) return;
    gameFrames++;
    int w;
    {
        std::lock_guard<std::mutex> l(slotMutex);
        for (w = 0; w < 3; w++) if (w != latest && w != reading) break;
    }
    if (read_[w]) { pWaitSync(read_[w], 0, GL_TIMEOUT_IGNORED); pDeleteSync(read_[w]); read_[w] = 0; }
    pCopyImageSubData(gameTex, GL_TEXTURE_2D, 0, 0, 0, 0, handoff[w], GL_TEXTURE_2D, 0, 0, 0, 0, texW, texH, 1);
    GLsync f = pFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    glFlush();
    std::lock_guard<std::mutex> l(slotMutex);
    if (written[w]) pDeleteSync(written[w]);
    written[w] = f;
    latest = w;
}

// ---- frame thread ----
#define XR(call) do { XrResult r_ = (call); if (XR_FAILED(r_)) { logf("%s failed: %d", #call, (int)r_); setStatus("%s failed: %d", #call, (int)r_); return; } } while (0)

static void frameLoop() {
    Display* dpy = XOpenDisplay(nullptr);
    if (!dpy) { setStatus("XOpenDisplay failed"); logf("XOpenDisplay failed"); return; }
    int n = 0;
    int want[] = {GLX_FBCONFIG_ID, fbconfigId, None};
    GLXFBConfig* cfgs = glXChooseFBConfig(dpy, DefaultScreen(dpy), want, &n);
    if (!cfgs || n < 1) { setStatus("fbconfig 0x%x not found", fbconfigId); logf("fbconfig not found"); return; }
    GLXFBConfig cfg = cfgs[0];
    XVisualInfo* vi = glXGetVisualFromFBConfig(dpy, cfg);
    GLXContext ctx = glXCreateNewContext(dpy, cfg, GLX_RGBA_TYPE, unityCtx, True);
    int pbAttr[] = {GLX_PBUFFER_WIDTH, 16, GLX_PBUFFER_HEIGHT, 16, None};
    GLXPbuffer pb = glXCreatePbuffer(dpy, cfg, pbAttr);
    bool current = ctx && glXMakeContextCurrent(dpy, pb, pb, ctx);
    logf("frame thread: own display %p, shared context %p, pbuffer 0x%lx, current %d", (void*)dpy, (void*)ctx,
         (unsigned long)pb, current);
    if (!current) { setStatus("shared context failed"); return; }

    const char* exts[] = {XR_KHR_OPENGL_ENABLE_EXTENSION_NAME};
    XrInstanceCreateInfo ici{XR_TYPE_INSTANCE_CREATE_INFO};
    strcpy(ici.applicationInfo.applicationName, "Besiege VR spike");
    ici.applicationInfo.apiVersion = XR_MAKE_VERSION(1, 0, 0);
    ici.enabledExtensionCount = 1;
    ici.enabledExtensionNames = exts;
    XrInstance inst;
    XR(xrCreateInstance(&ici, &inst));
    XrInstanceProperties ip{XR_TYPE_INSTANCE_PROPERTIES};
    xrGetInstanceProperties(inst, &ip);
    logf("OpenXR runtime: %s", ip.runtimeName);
    XrSystemGetInfo sgi{XR_TYPE_SYSTEM_GET_INFO};
    sgi.formFactor = XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY;
    XrSystemId sys;
    XR(xrGetSystem(inst, &sgi, &sys));
    PFN_xrGetOpenGLGraphicsRequirementsKHR getReq;
    XR(xrGetInstanceProcAddr(inst, "xrGetOpenGLGraphicsRequirementsKHR", (PFN_xrVoidFunction*)&getReq));
    XrGraphicsRequirementsOpenGLKHR req{XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_KHR};
    XR(getReq(inst, sys, &req));

    XrGraphicsBindingOpenGLXlibKHR bind{XR_TYPE_GRAPHICS_BINDING_OPENGL_XLIB_KHR};
    bind.xDisplay = dpy;
    bind.visualid = vi ? (uint32_t)vi->visualid : 0;
    bind.glxFBConfig = cfg;
    bind.glxDrawable = pb;
    bind.glxContext = ctx;
    XrSessionCreateInfo sci{XR_TYPE_SESSION_CREATE_INFO};
    sci.next = &bind;
    sci.systemId = sys;
    XrSession session;
    XR(xrCreateSession(inst, &sci, &session));
    logf("session created");

    XrReferenceSpaceCreateInfo rsci{XR_TYPE_REFERENCE_SPACE_CREATE_INFO};
    rsci.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_VIEW;
    rsci.poseInReferenceSpace.orientation.w = 1;
    XrSpace view;
    XR(xrCreateReferenceSpace(session, &rsci, &view));

    uint32_t nf = 0;
    xrEnumerateSwapchainFormats(session, 0, &nf, nullptr);
    std::vector<int64_t> formats(nf);
    xrEnumerateSwapchainFormats(session, nf, &nf, formats.data());
    int64_t format = 0;
    for (int64_t f : formats) if (f == GL_SRGB8_ALPHA8 || f == GL_RGBA8) { format = f; break; }
    if (!format) { setStatus("no RGBA8 swapchain format"); return; }
    XrSwapchainCreateInfo swci{XR_TYPE_SWAPCHAIN_CREATE_INFO};
    swci.usageFlags = XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT | XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT;
    swci.format = format;
    swci.sampleCount = 1;
    swci.width = texW; swci.height = texH;
    swci.faceCount = 1; swci.arraySize = 1; swci.mipCount = 1;
    XrSwapchain sc;
    XR(xrCreateSwapchain(session, &swci, &sc));
    uint32_t ni = 0;
    xrEnumerateSwapchainImages(sc, 0, &ni, nullptr);
    std::vector<XrSwapchainImageOpenGLKHR> imgs(ni, {XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_KHR});
    xrEnumerateSwapchainImages(sc, ni, &ni, (XrSwapchainImageBaseHeader*)imgs.data());
    logf("swapchain %dx%d format 0x%llx, %u images", texW, texH, (long long)format, ni);

    bool running = false;
    int lastShown = -1;
    auto t0 = std::chrono::steady_clock::now();
    while (!stop) {
        XrEventDataBuffer ev{XR_TYPE_EVENT_DATA_BUFFER};
        while (xrPollEvent(inst, &ev) == XR_SUCCESS) {
            if (ev.type == XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED) {
                auto* s = (XrEventDataSessionStateChanged*)&ev;
                logf("session state %d", (int)s->state);
                if (s->state == XR_SESSION_STATE_READY) {
                    XrSessionBeginInfo bi{XR_TYPE_SESSION_BEGIN_INFO};
                    bi.primaryViewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO;
                    if (XR_SUCCEEDED(xrBeginSession(session, &bi))) running = true;
                } else if (s->state == XR_SESSION_STATE_STOPPING) {
                    xrEndSession(session); running = false;
                } else if (s->state == XR_SESSION_STATE_EXITING || s->state == XR_SESSION_STATE_LOSS_PENDING) {
                    stop = true;
                }
            }
            ev = {XR_TYPE_EVENT_DATA_BUFFER};
        }
        if (!running) { std::this_thread::sleep_for(std::chrono::milliseconds(50)); continue; }

        XrFrameState fs{XR_TYPE_FRAME_STATE};
        XrFrameWaitInfo fwi{XR_TYPE_FRAME_WAIT_INFO};
        if (XR_FAILED(xrWaitFrame(session, &fwi, &fs))) break;
        XrFrameBeginInfo fbi{XR_TYPE_FRAME_BEGIN_INFO};
        xrBeginFrame(session, &fbi);

        int slot; GLsync fence = 0;
        {
            std::lock_guard<std::mutex> l(slotMutex);
            slot = latest;
            if (slot >= 0 && written[slot]) { reading = slot; fence = written[slot]; written[slot] = 0; }
        }
        if (fence) {
            pWaitSync(fence, 0, GL_TIMEOUT_IGNORED);
            pDeleteSync(fence);
            uint32_t idx;
            XrSwapchainImageAcquireInfo ai{XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO};
            xrAcquireSwapchainImage(sc, &ai, &idx);
            XrSwapchainImageWaitInfo wi{XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO};
            wi.timeout = XR_INFINITE_DURATION;
            xrWaitSwapchainImage(sc, &wi);
            pCopyImageSubData(handoff[slot], GL_TEXTURE_2D, 0, 0, 0, 0, imgs[idx].image, GL_TEXTURE_2D, 0, 0, 0, 0,
                              texW, texH, 1);
            GLsync done = pFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
            glFlush();
            XrSwapchainImageReleaseInfo ri{XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO};
            xrReleaseSwapchainImage(sc, &ri);
            std::lock_guard<std::mutex> l(slotMutex);
            if (read_[slot]) pDeleteSync(read_[slot]);
            read_[slot] = done;
            reading = -1;
            lastShown = slot;
            newFrames++;
        }

        XrCompositionLayerQuad quad{XR_TYPE_COMPOSITION_LAYER_QUAD};
        quad.space = view;
        quad.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
        quad.subImage.swapchain = sc;
        quad.subImage.imageRect = {{0, 0}, {texW, texH}};
        quad.pose.orientation.w = 1;
        quad.pose.position = {0, 0, -1.2f};
        quad.size = {0.8f, 0.8f};
        const XrCompositionLayerBaseHeader* layers[] = {(XrCompositionLayerBaseHeader*)&quad};
        XrFrameEndInfo fei{XR_TYPE_FRAME_END_INFO};
        fei.displayTime = fs.predictedDisplayTime;
        fei.environmentBlendMode = XR_ENVIRONMENT_BLEND_MODE_OPAQUE;
        fei.layerCount = lastShown >= 0 && fs.shouldRender ? 1 : 0;
        fei.layers = layers;
        if (XR_FAILED(xrEndFrame(session, &fei))) { logf("xrEndFrame failed"); break; }
        headsetFrames++;

        double dt = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
        if (dt >= 2.0) {
            unsigned char px[4] = {0, 0, 0, 0};
            if (lastShown >= 0)
                pGetTextureSubImage(handoff[lastShown], 0, texW / 2, texH / 2, 0, 1, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, 4, px);
            logf("centre pixel of the last image submitted: %u %u %u %u (game texture %u)", px[0], px[1], px[2], px[3],
                 (unsigned)gameTex.load());
            setStatus("%.0f headset fps, %.0f new images/s, %.0f game copies/s, period %.1f ms",
                      headsetFrames / dt, newFrames / dt, gameFrames / dt, fs.predictedDisplayPeriod / 1e6);
            logf("%s", status);
            headsetFrames = 0; newFrames = 0; gameFrames = 0;
            t0 = std::chrono::steady_clock::now();
        }
    }
    logf("frame loop ends");
    xrDestroySession(session);
    xrDestroyInstance(inst);
}

// ---- exports ----
extern "C" {
void UnityPluginLoad(IUnityInterfaces* u) {
    // Calling GetInterface with the IUnityGraphics GUID crashed 5.4.0f3 (layout of its
    // IUnityInterfaces differs from today's header); not needed: the GL context is read on
    // the render thread.
    unity = u;
    pluginLoadCalled = true;
    void** p = (void**)u;
    logf("UnityPluginLoad: interfaces %p [%p %p %p %p]", (void*)u, p[0], p[1], p[2], p[3]);
}
void UnityPluginUnload() { logf("UnityPluginUnload"); }
int vrspike_version() {
    logf("vrspike_version called; UnityPluginLoad was %scalled", pluginLoadCalled ? "" : "NOT ");
    return 1;
}
void* vrspike_render_event_func() { return (void*)&onRenderEvent; }
void vrspike_set_texture(void* tex, int w, int h) {
    gameTex = (GLuint)(uintptr_t)tex; texW = w; texH = h;
    logf("set_texture %u %dx%d", (unsigned)gameTex.load(), w, h);
}
const char* vrspike_status() {
    static char copy[512];
    std::lock_guard<std::mutex> l(statusMutex);
    memcpy(copy, status, sizeof copy);
    return copy;
}
void vrspike_shutdown() {
    stop = true;
    if (frameThread.joinable()) frameThread.join();
    logf("shutdown");
}
}
