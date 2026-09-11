#include "xr_core.h"

#include "controllers.h"

#include <array>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <functional>
#include <thread>
#include <vector>

namespace bvr {

namespace {

constexpr size_t kRing = 512;
constexpr int kCursorSize = 16;
constexpr double kPi = 3.14159265358979323846;

using Clock = std::chrono::steady_clock;

double msSince(Clock::time_point t) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t).count();
}

struct Swapchain {
    XrSwapchain handle = XR_NULL_HANDLE;
    int w = 0, h = 0;
    std::vector<uint64_t> images;
    bool released = false;  // an image has been released, so the swapchain may be submitted
};

}  // namespace

struct XrHelper::Impl {
    Backend& backend;
    Input* input;
    XrOptions opt;

    XrInstance instance = XR_NULL_HANDLE;
    XrSystemId system = XR_NULL_SYSTEM_ID;
    XrSession session = XR_NULL_HANDLE;
    XrSpace local = XR_NULL_HANDLE;
    int64_t format = 0;
    XrEnvironmentBlendMode blend = XR_ENVIRONMENT_BLEND_MODE_OPAQUE;
    uint32_t recW = 0, recH = 0;
    bool sessionRunning = false;
    bool focused = false;
    bool exitRequested = false;

    Controllers controllers;
    bool haveControllers = false;

    Swapchain eyes[2], panel, cursor;
    std::array<PoseRecord, kRing> ring{};
    uint32_t nextId = 0;
    PoseRecord shown{};
    bool eyesReady = false, panelReady = false;
    Rect panelRect;

    // stats, reset every report
    Clock::time_point statsStart = Clock::now();
    int gameFrames = 0, xrFrames = 0;
    double uploadMs = 0, ageFrames = 0;
    uint64_t lastRequests = 0;

    Impl(Backend& b, Input* i) : backend(b), input(i) {}

    ~Impl() {
        backend.stopCapture();
        for (Swapchain& s : eyes) destroySwapchain(s);
        destroySwapchain(panel);
        destroySwapchain(cursor);
        controllers.shutdown();
        if (local != XR_NULL_HANDLE) xrDestroySpace(local);
        if (session != XR_NULL_HANDLE) xrDestroySession(session);
        if (instance != XR_NULL_HANDLE) xrDestroyInstance(instance);
    }

    bool check(XrResult r, const char* what) {
        if (XR_SUCCEEDED(r)) return true;
        char text[XR_MAX_RESULT_STRING_SIZE] = "";
        if (instance != XR_NULL_HANDLE) xrResultToString(instance, r, text);
        fprintf(stderr, "[helper] %s failed: %s (%d)\n", what, text, int(r));
        return false;
    }

    bool createInstance() {
        const char* extensions[] = {backend.extension()};
        XrInstanceCreateInfo ci{XR_TYPE_INSTANCE_CREATE_INFO};
        strncpy(ci.applicationInfo.applicationName, "Besiege VR helper", XR_MAX_APPLICATION_NAME_SIZE - 1);
        strncpy(ci.applicationInfo.engineName, "BesiegeVR", XR_MAX_ENGINE_NAME_SIZE - 1);
        ci.applicationInfo.applicationVersion = 1;
        ci.applicationInfo.apiVersion = XR_API_VERSION_1_0;
        ci.enabledExtensionCount = 1;
        ci.enabledExtensionNames = extensions;
        if (!check(xrCreateInstance(&ci, &instance), "xrCreateInstance")) {
            fprintf(stderr, "[helper] is an OpenXR runtime installed and active (SteamVR, Monado, WiVRn)?\n");
            return false;
        }
        XrInstanceProperties props{XR_TYPE_INSTANCE_PROPERTIES};
        if (XR_SUCCEEDED(xrGetInstanceProperties(instance, &props)))
            fprintf(stderr, "[helper] OpenXR runtime: %s %u.%u.%u\n", props.runtimeName,
                    XR_VERSION_MAJOR(props.runtimeVersion), XR_VERSION_MINOR(props.runtimeVersion),
                    XR_VERSION_PATCH(props.runtimeVersion));
        return true;
    }

    bool findSystem() {
        XrSystemGetInfo gi{XR_TYPE_SYSTEM_GET_INFO};
        gi.formFactor = XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY;
        for (int attempt = 0;; attempt++) {
            XrResult r = xrGetSystem(instance, &gi, &system);
            if (XR_SUCCEEDED(r)) break;
            if (r != XR_ERROR_FORM_FACTOR_UNAVAILABLE) return check(r, "xrGetSystem");
            if (attempt == 0) fprintf(stderr, "[helper] waiting for a headset...\n");
            std::this_thread::sleep_for(std::chrono::seconds(2));
        }
        XrViewConfigurationView views[2] = {{XR_TYPE_VIEW_CONFIGURATION_VIEW}, {XR_TYPE_VIEW_CONFIGURATION_VIEW}};
        uint32_t n = 0;
        if (!check(xrEnumerateViewConfigurationViews(instance, system, XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 2,
                                                     &n, views),
                   "xrEnumerateViewConfigurationViews"))
            return false;
        recW = views[0].recommendedImageRectWidth;
        recH = views[0].recommendedImageRectHeight;

        uint32_t count = 0;
        xrEnumerateEnvironmentBlendModes(instance, system, XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 0, &count, nullptr);
        std::vector<XrEnvironmentBlendMode> modes(count);
        if (count && XR_SUCCEEDED(xrEnumerateEnvironmentBlendModes(instance, system,
                                                                   XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, count,
                                                                   &count, modes.data())))
            blend = modes[0];
        fprintf(stderr, "[helper] headset: recommended eye %ux%u\n", recW, recH);
        return true;
    }

    bool createSession() {
        XrSessionCreateInfo si{XR_TYPE_SESSION_CREATE_INFO};
        si.next = backend.binding();
        si.systemId = system;
        if (!check(xrCreateSession(instance, &si, &session), "xrCreateSession")) return false;

        XrReferenceSpaceCreateInfo rs{XR_TYPE_REFERENCE_SPACE_CREATE_INFO};
        rs.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_LOCAL;
        rs.poseInReferenceSpace.orientation.w = 1;
        if (!check(xrCreateReferenceSpace(session, &rs, &local), "xrCreateReferenceSpace")) return false;

        uint32_t count = 0;
        xrEnumerateSwapchainFormats(session, 0, &count, nullptr);
        std::vector<int64_t> offered(count);
        xrEnumerateSwapchainFormats(session, count, &count, offered.data());
        std::vector<int64_t> wanted = backend.formats();
        for (size_t i = 0; i < wanted.size() && !format; i++)
            for (int64_t f : offered)
                if (f == wanted[i]) format = f;
        if (!format) {
            fprintf(stderr, "[helper] the runtime offers no swapchain format this helper can copy into\n");
            return false;
        }
        if (format != wanted[0]) fprintf(stderr, "[helper] runtime offers no sRGB swapchain; colours may look washed out\n");
        return true;
    }

    void pollEvents() {
        XrEventDataBuffer event{XR_TYPE_EVENT_DATA_BUFFER};
        while (xrPollEvent(instance, &event) == XR_SUCCESS) {
            if (event.type == XR_TYPE_EVENT_DATA_INSTANCE_LOSS_PENDING) {
                exitRequested = true;
            } else if (event.type == XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED) {
                auto* changed = (XrEventDataSessionStateChanged*)&event;
                focused = changed->state == XR_SESSION_STATE_FOCUSED;
                switch (changed->state) {
                    case XR_SESSION_STATE_READY: {
                        XrSessionBeginInfo bi{XR_TYPE_SESSION_BEGIN_INFO};
                        bi.primaryViewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO;
                        sessionRunning = check(xrBeginSession(session, &bi), "xrBeginSession");
                        if (sessionRunning) fprintf(stderr, "[helper] session running\n");
                        break;
                    }
                    case XR_SESSION_STATE_STOPPING:
                        xrEndSession(session);
                        sessionRunning = false;
                        break;
                    case XR_SESSION_STATE_EXITING:
                    case XR_SESSION_STATE_LOSS_PENDING:
                        exitRequested = true;
                        break;
                    default:
                        break;
                }
            }
            event = XrEventDataBuffer{XR_TYPE_EVENT_DATA_BUFFER};
        }
    }

    void destroySwapchain(Swapchain& s) {
        if (s.handle != XR_NULL_HANDLE) xrDestroySwapchain(s.handle);
        s = Swapchain{};
    }

    bool ensureSwapchain(Swapchain& s, int w, int h) {
        if (s.handle != XR_NULL_HANDLE && s.w == w && s.h == h) return true;
        destroySwapchain(s);
        XrSwapchainCreateInfo ci{XR_TYPE_SWAPCHAIN_CREATE_INFO};
        ci.usageFlags = XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT | XR_SWAPCHAIN_USAGE_SAMPLED_BIT |
                        XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT;
        ci.format = format;
        ci.sampleCount = 1;
        ci.width = uint32_t(w);
        ci.height = uint32_t(h);
        ci.faceCount = 1;
        ci.arraySize = 1;
        ci.mipCount = 1;
        if (!check(xrCreateSwapchain(session, &ci, &s.handle), "xrCreateSwapchain")) return false;
        if (!backend.images(s.handle, s.images)) {
            fprintf(stderr, "[helper] cannot enumerate swapchain images\n");
            destroySwapchain(s);
            return false;
        }
        s.w = w;
        s.h = h;
        return true;
    }

    // Acquire the next image, let `draw` fill it, release it.
    bool fill(Swapchain& s, const std::function<void(uint64_t)>& draw) {
        uint32_t index = 0;
        XrSwapchainImageAcquireInfo ai{XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO};
        if (!check(xrAcquireSwapchainImage(s.handle, &ai, &index), "xrAcquireSwapchainImage")) return false;
        XrSwapchainImageWaitInfo wi{XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO};
        wi.timeout = XR_INFINITE_DURATION;
        if (!check(xrWaitSwapchainImage(s.handle, &wi), "xrWaitSwapchainImage")) return false;
        draw(s.images[index]);
        XrSwapchainImageReleaseInfo ri{XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO};
        if (!check(xrReleaseSwapchainImage(s.handle, &ri), "xrReleaseSwapchainImage")) return false;
        s.released = true;
        return true;
    }

    bool locate(XrTime time, PoseRecord& record) {
        XrViewLocateInfo li{XR_TYPE_VIEW_LOCATE_INFO};
        li.viewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO;
        li.displayTime = time;
        li.space = local;
        XrViewState state{XR_TYPE_VIEW_STATE};
        XrView views[2] = {{XR_TYPE_VIEW}, {XR_TYPE_VIEW}};
        uint32_t n = 0;
        if (XR_FAILED(xrLocateViews(session, &li, &state, 2, &n, views)) || n < 2) return false;
        for (int e = 0; e < 2; e++) {
            const XrPosef& p = views[e].pose;
            EyeView& v = record.eye[e];
            v.pos[0] = p.position.x, v.pos[1] = p.position.y, v.pos[2] = p.position.z;
            v.ori[0] = p.orientation.x, v.ori[1] = p.orientation.y, v.ori[2] = p.orientation.z, v.ori[3] = p.orientation.w;
            v.fov[0] = views[e].fov.angleLeft, v.fov[1] = views[e].fov.angleRight;
            v.fov[2] = views[e].fov.angleUp, v.fov[3] = views[e].fov.angleDown;
        }
        return (state.viewStateFlags & XR_VIEW_STATE_ORIENTATION_VALID_BIT) != 0;
    }

    // Takes whatever the backend has captured since last frame into the swapchains.
    void uploadPending() {
        uint32_t id = 0;
        Layout l;
        auto t0 = Clock::now();
        if (backend.takeEyes(id, l) && ring[id % kRing].id == id) {
            bool ok = ensureSwapchain(eyes[0], l.left.w, l.left.h) && ensureSwapchain(eyes[1], l.right.w, l.right.h) &&
                      fill(eyes[0], [&](uint64_t image) { backend.copyEyes(l.left, image); }) &&
                      fill(eyes[1], [&](uint64_t image) { backend.copyEyes(l.right, image); });
            uploadMs += msSince(t0);
            if (ok) {
                shown = ring[id % kRing];
                eyesReady = true;
                gameFrames++;
                ageFrames += double(nextId - id);
            }
        }
        Rect rect;
        if (backend.takePanel(rect) && ensureSwapchain(panel, rect.w, rect.h)) {
            panelReady = fill(panel, [&](uint64_t image) { backend.copyPanel(rect, image); });
            panelRect = rect;
        }
    }

    void makeCursor() {
        if (!ensureSwapchain(cursor, kCursorSize, kCursorSize) ||
            !fill(cursor, [&](uint64_t image) { backend.paintCursor(image, kCursorSize); }))
            destroySwapchain(cursor);
    }

    void report(HttpServer& http) {
        double seconds = std::chrono::duration<double>(Clock::now() - statsStart).count();
        if (seconds < 5) return;
        uint64_t requests = http.requestCount();
        fprintf(stderr,
                "[helper] %.0f headset fps, %.0f game fps, %.0f requests/s, pose age %.1f frames, grab %.1f ms, upload %.1f ms\n",
                xrFrames / seconds, gameFrames / seconds, double(requests - lastRequests) / seconds,
                gameFrames ? ageFrames / gameFrames : 0.0, backend.grabMs(), gameFrames ? uploadMs / gameFrames : 0.0);
        statsStart = Clock::now();
        xrFrames = gameFrames = 0;
        uploadMs = ageFrames = 0;
        lastRequests = requests;
    }

    // The panel quad: fixed in LOCAL space, in front of and below the start pose,
    // top leaning away. Shared by the quad layer and the controllers' hit test.
    PanelPlacement placement() const {
        PanelPlacement p;
        p.valid = panelReady && panel.released && panel.w > 0 && panel.h > 0;
        float tilt = float(-opt.panelTilt * kPi / 180.0);
        p.pose.orientation = {std::sin(tilt / 2), 0, 0, std::cos(tilt / 2)};
        p.pose.position = {0, -opt.panelDrop, -opt.panelDistance};
        p.width = opt.panelWidth;
        p.height = panel.w > 0 ? opt.panelWidth * float(panel.h) / float(panel.w) : 0;
        p.rect = panelRect;
        return p;
    }

    void submit(const XrFrameState& frame) {
        std::vector<XrCompositionLayerBaseHeader*> layers;
        XrCompositionLayerProjectionView views[2] = {{XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW},
                                                     {XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW}};
        XrCompositionLayerProjection projection{XR_TYPE_COMPOSITION_LAYER_PROJECTION};
        XrCompositionLayerQuad quad{XR_TYPE_COMPOSITION_LAYER_QUAD};
        XrCompositionLayerQuad dot{XR_TYPE_COMPOSITION_LAYER_QUAD};

        if (frame.shouldRender && eyesReady && eyes[0].released && eyes[1].released) {
            for (int e = 0; e < 2; e++) {
                const EyeView& v = shown.eye[e];
                views[e].pose.position = {v.pos[0], v.pos[1], v.pos[2]};
                views[e].pose.orientation = {v.ori[0], v.ori[1], v.ori[2], v.ori[3]};
                views[e].fov = {v.fov[0], v.fov[1], v.fov[2], v.fov[3]};
                views[e].subImage.swapchain = eyes[e].handle;
                views[e].subImage.imageRect = {{0, 0}, {eyes[e].w, eyes[e].h}};
            }
            projection.space = local;
            projection.viewCount = 2;
            projection.views = views;
            layers.push_back((XrCompositionLayerBaseHeader*)&projection);
        }

        PanelPlacement place = placement();
        if (frame.shouldRender && place.valid) {
            quad.space = local;
            quad.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
            quad.subImage.swapchain = panel.handle;
            quad.subImage.imageRect = {{0, 0}, {panel.w, panel.h}};
            quad.pose = place.pose;
            quad.size = {place.width, place.height};
            layers.push_back((XrCompositionLayerBaseHeader*)&quad);

            XrPosef cursorPose;
            if (haveControllers && cursor.released && controllers.cursor(cursorPose)) {
                dot.space = local;
                dot.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                dot.subImage.swapchain = cursor.handle;
                dot.subImage.imageRect = {{0, 0}, {kCursorSize, kCursorSize}};
                dot.pose = cursorPose;
                dot.size = {0.012f, 0.012f};
                layers.push_back((XrCompositionLayerBaseHeader*)&dot);
            }
        }

        XrFrameEndInfo end{XR_TYPE_FRAME_END_INFO};
        end.displayTime = frame.predictedDisplayTime;
        end.environmentBlendMode = blend;
        end.layerCount = uint32_t(layers.size());
        end.layers = layers.data();
        check(xrEndFrame(session, &end), "xrEndFrame");
    }
};

XrHelper::XrHelper(Backend& backend, Input* input) : impl_(new Impl(backend, input)) {}
XrHelper::~XrHelper() = default;

bool XrHelper::init(const XrOptions& options) {
    Impl& m = *impl_;
    m.opt = options;
    if (!m.createInstance() || !m.findSystem()) return false;
    if (!m.backend.createDevice(m.instance, m.system)) return false;
    if (!m.createSession()) return false;
    if (options.controllers) {
        bool canClick = m.input && m.input->open();
        m.haveControllers = m.controllers.init(m.instance, m.session, canClick ? m.input : nullptr);
        if (m.haveControllers) m.makeCursor();
        fprintf(stderr, "[helper] controllers %s\n",
                !m.haveControllers ? "unavailable" : canClick ? "drive the mouse on the panel" : "point, but cannot click");
    }
    return true;
}

void XrHelper::run(HttpServer& http, const std::atomic<bool>& quit) {
    Impl& m = *impl_;
    m.backend.startCapture(http, m.opt.windowMatch);

    while (!quit && !m.exitRequested) {
        m.pollEvents();
        if (!m.sessionRunning) {
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
            continue;
        }

        XrFrameWaitInfo wait{XR_TYPE_FRAME_WAIT_INFO};
        XrFrameState frame{XR_TYPE_FRAME_STATE};
        if (!m.check(xrWaitFrame(m.session, &wait, &frame), "xrWaitFrame")) break;
        XrFrameBeginInfo begin{XR_TYPE_FRAME_BEGIN_INFO};
        if (!m.check(xrBeginFrame(m.session, &begin), "xrBeginFrame")) break;

        // The game shows this pose roughly one of its frames from now; the
        // stamped pose is what gets submitted, and reprojection covers the rest.
        XrTime extra = m.opt.latencyMs >= 0 ? XrTime(m.opt.latencyMs) * 1000000 : frame.predictedDisplayPeriod;
        PoseRecord record;
        record.id = ++m.nextId;
        bool tracking = m.locate(frame.predictedDisplayTime + extra, record);
        m.ring[record.id % kRing] = record;
        float hz = frame.predictedDisplayPeriod > 0 ? 1e9f / float(frame.predictedDisplayPeriod) : 0;
        http.publish(record, tracking, m.recW, m.recH, hz);

        if (frame.shouldRender) m.uploadPending();
        if (m.haveControllers)
            m.controllers.update(frame.predictedDisplayTime, m.local, m.placement(), m.backend.window(), m.focused);
        m.submit(frame);
        m.xrFrames++;
        if (m.opt.verbose) m.report(http);
    }

    m.backend.stopCapture();
}

}  // namespace bvr
