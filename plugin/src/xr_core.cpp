#include "xr_core.h"

#include "default_panes.h"
#include <sstream>

#include "controllers.h"
#include "group.h"
#include "steamvr.h"
#include "render_models.h"
#include "xr_math.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <functional>
#include <map>
#include <set>
#include <thread>
#include <vector>

namespace bvr {

namespace {

constexpr size_t kRing = 512;
constexpr int kCursorSize = 16;
constexpr int kSolidCursor = 0, kSolidRay = 1, kSolidBar = 3;  // squares of `solids`, left first
constexpr int kPaneBucket = 128;         // pane swapchains grow in steps, so menus that animate don't churn them
constexpr float kPi = 3.14159265f;
constexpr float kDragRadPerPixel = 0.0015f;  // mouse drag of a view-pinned menu
constexpr float kDragMetresPerPixel = 0.0015f;  // mouse drag of a space-pinned menu
constexpr float kNoticeStepIn = 0.15f;  // a notice over the mods question stands this much nearer
constexpr int kForgetFrames = 600;       // a menu's swapchain goes after this long unseen
// Rays fade out like SteamVR's: whole at the hand, nothing kRayFade metres out, and never drawn
// further. Drawn to what they met (up to 30 m) they crossed the whole view; the cursor still marks
// the menu or thing the ray is on.
constexpr float kRayFade = 3.0f;   // 0.6 m was too short for players
constexpr int kRayTexW = 4, kRayTexH = 256;   // tall and thin, as the ray is, so mips keep the fade
// Image row 0 is the quad's +Y edge, the ray's far end (measured on Monado: painted the other way, the
// ray was faint at the hand and whole at its end), so the hand is the last row.
constexpr bool rayFromTop = false;
constexpr float kLaserLength = 30.0f;      // metres of visible ray from a hand pointing into the world: where blocks go
constexpr int kGroupGap = 4;               // pixels between a group's buttons
constexpr float kMaxArcRad = 150.0f * 3.14159265f / 180.0f;  // a group's arc wraps into rows beyond this
// A menu's handles, as SteamVR draws its own windows': a thin bar under it to carry it and a
// thin L around each bottom corner to size it. Metres, the same at every menu scale; painted
// into the menu's own image (Backend::framesPanes) so they take no layers.
constexpr float kHandleGap = 0.008f;       // from the menu's edge
constexpr float kHandleLine = 0.006f;      // line thickness; the ends are round
// Each leg of the resize corner, both the same: a share of the menu's diagonal, within limits,
// and never more than half its shorter side.
float cornerLeg(float w, float h) {
    return std::min(std::max(0.02f, std::min(0.06f * std::sqrt(w * w + h * h), 0.05f)), 0.5f * std::min(w, h));
}
constexpr float kFrameSide = kHandleGap + kHandleLine + 0.002f;   // margin left and right
// Where the three handles stand on the line under a menu, metres from its left edge: the move
// bar (barX0..barX1), the pin dot's middle (dotX) and the resize corner's legs (leg, both equal).
// The bar is centred, 40 % of the width (4-20 cm), and the dot halfway between its end and the
// corner's. Where that leaves the dot no room (three line widths between bar and corner), on thin
// or small menus, the corner's legs shrink first (to two line widths), then the bar (to three), and
// then the bar moves left, into the frame's margin at most: the pin dot was left out there, and a
// thin menu could not be pinned. `tight`: shrunk, so the hit areas keep to their own stretch.
struct HandleLayout {
    float barX0, barX1, leg, dotX;
    bool dot, tight;
};
HandleLayout handleLayout(float w, float h) {
    const float line = kHandleLine, need = 3 * line;
    const float right = w + kHandleGap + line;  // the corner's outer edge
    HandleLayout l;
    float bar = std::min(std::max(w * 0.4f, 0.04f), 0.2f);
    l.leg = cornerLeg(w, h);
    l.barX0 = (w - bar) / 2;
    l.barX1 = (w + bar) / 2;
    l.tight = right - l.leg - l.barX1 < need;
    if (l.tight) {
        l.leg = std::max(std::min(l.leg, right - l.barX1 - need), std::min(l.leg, 2 * line));
        if (right - l.leg - l.barX1 < need) {
            bar = std::max(std::min(bar, (right - l.leg - need) * 2 - w), std::min(bar, need));
            l.barX0 = (w - bar) / 2;
            l.barX1 = (w + bar) / 2;
        }
        if (right - l.leg - l.barX1 < need) {
            l.barX1 = right - l.leg - need;
            l.barX0 = std::max(l.barX1 - bar, -kFrameSide + 0.001f);
            l.barX1 = std::max(l.barX1, l.barX0 + line);
        }
    }
    l.dot = right - l.leg - l.barX1 >= need - 0.0001f;
    l.dotX = (l.barX1 + right - l.leg) / 2;
    return l;
}
constexpr float kFrameBelow = kHandleGap + kHandleLine + 0.002f;  // margin below
// Premultiplied, with alpha: Besiege's dark see-through panels, and its red under the mouse.
constexpr float kHandleColor[4] = {0.02f * 0.72f, 0.022f * 0.72f, 0.027f * 0.72f, 0.72f};
// Besiege's red (as VrLinkNotice's button), opaque: 0.80/0.18/0.13 at 0.95 read as orange.
constexpr float kHandleLitColor[4] = {0.86f, 0.16f, 0.27f, 1.0f};  // pointed at or held
constexpr float kHandleReach = 0.012f;     // hit area beyond the drawn line, all round
constexpr float kStallSeconds = 0.3f;     // no new frame from the game this long: it is loading
constexpr int kSpinner = 256;              // the loading ring's picture
constexpr int kGhostW = 1024;               // the docking ghost's picture: this wide, high by the menu's shape
// A docked menu still counts in its stack this many headset frames after the game last showed
// it: menus arrive at the game's rate, below the headset's, and 3 frames made the stack (and the
// docking ghost on top of it) jump between two places.
constexpr uint64_t kStackSeenFrames = 45;
constexpr float kEyeQuadDistance = 50.0f;  // metres, when the mod sends no focus depth: rotation only

using Clock = std::chrono::steady_clock;

double msSince(Clock::time_point t) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t).count();
}

float clampf(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }

struct Swapchain {
    XrSwapchain handle = XR_NULL_HANDLE;
    int w = 0, h = 0;
    std::vector<uint64_t> images;
    bool released = false;  // an image has been released, so the swapchain may be submitted
    bool mips = false;      // created with a full mip chain
};

// Where a menu lives, remembered across runs. View-pinned: angles and distance from the
// head. Space-pinned: a pose in LOCAL. Docked to a hand: `world` is the pose relative to that
// controller's aim pose. `scale` sizes it any way.
struct PaneState {
    bool view = false;
    int hand = -1;  // 0 left, 1 right: docked to that controller
    int stack = 0;  // docked: its place in that controller's stack, 0 nearest the controller
    bool fromHand = false;  // carried off a controller: back to full size where it is let go
    float yaw = 0, pitch = 0, dist = 1;
    XrPosef world{{0, 0, 0, 1}, {0, 0, -1}};
    float scale = 1;
    float fixedScale = 1;  // not saved: a fixed window placed nearer than its reference distance shrinks by this
    float important = 1;   // not saved: the important (modal) windows are shown this much larger
    V3 facesFrom{0, 0, 0};  // not saved: where a fixed window faces, the head level where it opened
    bool hasFacesFrom = false;
};

// Where a group of buttons lives (docs/DESIGN-BUTTONS.md), remembered across runs in groups.txt.
// `world` is the pose of the middle of the group as if it were a flat menu (+Z towards the viewer):
// in LOCAL, or relative to a controller's aim pose when `hand` >= 0. An arc's cylinder is centred
// `radius` metres behind that point; `scale` sizes the buttons.
struct GroupState {
    bool arc = false;
    int hand = -1;
    float radius = 0.5f;
    float scale = 1;
    XrPosef world{{0, 0, 0, 1}, {0, 0, -1}};
};

// A group's texture, with where each button is in it.
struct GroupLive {
    Swapchain swapchain;
    int texW = 0, texH = 0;
    std::vector<PaneSlot> slots;
    // Window pixels per texture pixel: the mod shrinks every tile when the window is short of
    // room, which must change the buttons' sharpness, not their size in the headset.
    float texel = 1;
    bool ready = false;
    uint64_t lastSeen = 0;
};

struct PaneLive {
    Swapchain swapchain;
    Rect rect;           // its place in the game's full-size interface, for input and size
    Rect atlas;          // the window tile that was copied into the swapchain
    // Painted with its handles: the image is the menu plus margins, each a share of the menu's size.
    bool framed = false;
    float sideShare = 0, belowShare = 0;
    bool ready = false;
    uint64_t lastSeen = 0;
    // What the swapchain holds: copied from this drawing of the menus, at this size. The same
    // again is not copied (the mod draws its menus every other frame).
    uint32_t copiedSerial = 0;
    int copiedLit = 0;  // handles drawn lit: 1 the bar, 2 the corner
    bool copiedBack = false;  // copied as its back: darkened and blurred
    float copiedW = -1, copiedH = -1;
};

std::string paneFilePath() { return configFile("panes.txt"); }
std::string groupFilePath() { return configFile("groups.txt"); }

XrQuaternionf pitchUp(float degrees) {  // turns -Z up by `degrees`
    float a = degrees * 3.14159265f / 180.0f;
    return {std::sin(a / 2), 0, 0, std::cos(a / 2)};
}

}  // namespace

struct XrHelper::Impl {
    Backend& backend;
    Input* input;
    XrOptions opt;

    XrInstance instance = XR_NULL_HANDLE;
    XrSystemId system = XR_NULL_SYSTEM_ID;
    XrSession session = XR_NULL_HANDLE;
    XrSpace local = XR_NULL_HANDLE;
    XrSpace view = XR_NULL_HANDLE;
    int64_t format = 0;
    XrEnvironmentBlendMode blend = XR_ENVIRONMENT_BLEND_MODE_OPAQUE;
    uint32_t recW = 0, recH = 0;
    bool sessionRunning = false;
    bool focused = false;
    bool exitRequested = false;

    Controllers controllers;
    RenderModels renderModels;
    bool haveRenderModels = false;  // the runtime offers its controller models
    std::chrono::steady_clock::time_point lastModelRefresh;
    bool haveControllers = false;
    std::vector<std::string> profileExts;  // controller profile extensions enabled (Controllers::profileExtensions)
    uint32_t recenters = 0;      // LOCAL space changes the runtime announced
    bool canClick = false;

    Swapchain eyes[2];
    // The cursor and the handle colour (and the rays' colours, read for rayColor): four kCursorSize squares side by
    // side in one swapchain (side by side: where GL puts a row's origin, runtimes disagree) (kSolid*). SteamVR keeps only so many swapchains alive
    // (XR_ERROR_LIMIT_REACHED), and each of these had its own: four fewer for menus, and the
    // Paint tool's skin list, one menu too many, never showed.
    Swapchain solids;
    // The rays are not in it: SteamVR mipmaps quad layers, and a ray 3 mm wide and up to 30 m
    // long is drawn from the smallest mips, where its square of the atlas had run together with
    // the cursor's black. Into the world (long) the rays did not show; to a menu (short) they did.
    Swapchain rayColor[2];
    // Where a carried menu would dock if let go now: a light outline of it on that controller,
    // a half-ring for a fanned bar (ghostFan), a rounded rectangle for any other menu.
    Swapchain ghostSc;
    struct Ghost {
        bool show = false, fan = false;
        XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
        float w = 0, h = 0;
        int texH = 0;            // the picture painted now: its height (width kGhostW) and shape
        bool texFan = false;
    } ghost;
    uint32_t maxLayers = 0;     // the runtime's limit per frame (0: unknown)
    bool layerLimitLogged = false;
    bool previewLogged = false;  // the first frame showing a model preview's two halves
    Clock::time_point lastFrameAt = Clock::now();
    // The game's last new eyes. A level load blocks the game's frame whole (0.5 to 10 s): past
    // kStallSeconds without one, a ring spins in front of the player and the controllers send
    // nothing, since clicks queued in the frozen window landed on whatever the next scene put there.
    Clock::time_point lastEyesAt = Clock::now();
    bool eyesFrozen = false;  // `vr freeze`: no new eyes on purpose, not a stall
    Swapchain spinnerSc;
    uint64_t spinnerShownAt = 0, ghostShownAt = 0;
    static constexpr uint64_t kSpareFrames = 180;
    bool modalLogged = false;
    bool gameLoading = false;  // the mod says a scene is loading (b=1): Besiege's are asynchronous
    float handHit[2] = {0, 0}; // ra=: the same for each hand's ray on no menu
    float worldHit = 0;        // the mod's rh=: metres to what the world pointer's ray meets, 0 for nothing
    bool stalled() const {
        if (gameLoading) return true;
        return eyesReady && !eyesFrozen && std::chrono::duration<float>(Clock::now() - lastEyesAt).count() > kStallSeconds;
    }
    float frameDt = 0.011f;
    std::array<PoseRecord, kRing> ring{};
    uint32_t nextId = 0;
    PoseRecord shown{};
    bool eyesReady = false;

    // Menus
    XrPosef head{{0, 0, 0, 1}, {0, 0, 0}};
    bool headValid = false;
    XrPosef handPose[2] = {{{0, 0, 0, 1}, {0, 0, 0}}, {{0, 0, 0, 1}, {0, 0, 0}}};  // aim poses, for docked menus
    bool handValid[2] = {false, false};
    Rect screen;                   // the game's full-size interface: the window, from the last layout
    std::vector<Pane> shownPanes;  // the menus in the last captured panel, drawing order
    std::set<std::string> litHandles;            // handles a ray is on or a hand holds: drawn lighter
    std::set<std::string> handlesFor;            // menus showing their move bar and resize corner
    std::map<std::string, float> resizeBase;     // a menu's size when its corner was grabbed
    std::map<std::string, PaneLive> live;
    std::map<std::string, PaneState> states;
    std::map<std::string, GroupLive> groups;
    std::map<std::string, GroupState> groupStates;
    std::vector<std::string> shownGroups;  // groups with a button in the last captured panel
    std::string statePath, groupPath;
    bool statesDirty = false;
    Clock::time_point lastSave = Clock::now();
    uint64_t frameCount = 0;

    // stats, reset every report
    Clock::time_point statsStart = Clock::now();
    int gameFrames = 0, xrFrames = 0;
    int missedFrames = 0;     // display periods the loop let pass without a frame
    int staleFrames = 0;      // display frames that showed the last eyes again (no new game frame)
    Clock::time_point lastWake;
    double wakeMax = 0;       // longest time between xrWaitFrame returns since the last stats
    int wakeUneven = 0;       // returns more than half a period early or late
    XrTime lastDisplayTime = 0;
    double slowestMs = 0;     // longest frame-loop pass since the last report, wait excluded
    double uploadMs = 0, ageFrames = 0;
    double endFrameMs = 0, endFrameMax = 0, menusMs = 0;  // xrEndFrame (a GPU wait shows here), menu copies
    // How many display periods a pose is old when its eyes are shown, smoothed: the game's
    // pose is predicted that far ahead, so the picture matches the head when it is seen.
    double seenAge = 1.0;
    float shownFocus = 0;  // the mod's focus depth for the eyes on show, metres
    double lastExtraMs = 0;
    uint64_t lastRequests = 0;

    const std::atomic<bool>* quit = nullptr;  // init gives up waiting for a headset when set

    Impl(Backend& b, Input* i) : backend(b), input(i) {}

    ~Impl() {
        backend.stopCapture();
        if (statesDirty) saveStates();
        for (Swapchain& s : eyes) destroySwapchain(s);
        for (auto& kv : live) destroySwapchain(kv.second.swapchain);
        for (auto& kv : groups) destroySwapchain(kv.second.swapchain);
        destroySwapchain(solids);
        for (Swapchain& r : rayColor) destroySwapchain(r);
        destroySwapchain(ghostSc);
        destroySwapchain(spinnerSc);
        controllers.shutdown();
        renderModels.shutdown();  // before the instance goes: its functions live in the runtime
        if (view != XR_NULL_HANDLE) xrDestroySpace(view);
        if (local != XR_NULL_HANDLE) xrDestroySpace(local);
        if (session != XR_NULL_HANDLE) xrDestroySession(session);
        if (instance != XR_NULL_HANDLE) xrDestroyInstance(instance);
    }

    bool check(XrResult r, const char* what) {
        if (XR_SUCCEEDED(r)) return true;
        char text[XR_MAX_RESULT_STRING_SIZE] = "";
        if (instance != XR_NULL_HANDLE) xrResultToString(instance, r, text);
        fprintf(stderr, "[vr] %s failed: %s (%d)\n", what, text, int(r));
        return false;
    }

    // --- setup ----------------------------------------------------------------

    // Optional extensions the runtime offers; each adds controller bindings when present.
    static bool runtimeHas(const char* name) {
        uint32_t count = 0;
        if (XR_FAILED(xrEnumerateInstanceExtensionProperties(nullptr, 0, &count, nullptr))) return false;
        std::vector<XrExtensionProperties> props(count, XrExtensionProperties{XR_TYPE_EXTENSION_PROPERTIES});
        if (XR_FAILED(xrEnumerateInstanceExtensionProperties(nullptr, count, &count, props.data()))) return false;
        for (const auto& p : props)
            if (strcmp(p.extensionName, name) == 0) return true;
        return false;
    }

    bool createInstance() {
        // The HP Reverb G2's controllers bind through their own profile only (Monado has no
        // fallback to the Microsoft one), and that profile is behind an extension.
        std::vector<const char*> extensions = {backend.extension()};
        // Controllers whose profile is behind an extension (the G2's: Monado has no fallback to the
        // Microsoft one; Vive Cosmos, Focus 3, Pico 4, Quest Pro): each the runtime offers.
        profileExts.clear();
        for (const std::string& e : Controllers::profileExtensions())
            if (runtimeHas(e.c_str())) profileExts.push_back(e);
        for (const std::string& e : profileExts) extensions.push_back(e.c_str());
        if (opt.verbose)
            for (const std::string& e : profileExts) fprintf(stderr, "[vr] controller profile extension %s\n", e.c_str());
        // The runtime's own controller models (SteamVR has them), all or none.
        size_t modelExtCount = 0;
        const char* const* modelExts = RenderModels::extensions(modelExtCount);
        haveRenderModels = opt.runtimeModels;
        for (size_t i = 0; i < modelExtCount; i++) haveRenderModels = haveRenderModels && runtimeHas(modelExts[i]);
        if (haveRenderModels) extensions.insert(extensions.end(), modelExts, modelExts + modelExtCount);
        XrInstanceCreateInfo ci{XR_TYPE_INSTANCE_CREATE_INFO};
        // The separate helper's name, kept: SteamVR keys its bindings and settings by it.
        strncpy(ci.applicationInfo.applicationName, "Besiege VR helper", XR_MAX_APPLICATION_NAME_SIZE - 1);
        strncpy(ci.applicationInfo.engineName, "BesiegeVR", XR_MAX_ENGINE_NAME_SIZE - 1);
        ci.applicationInfo.applicationVersion = 1;
        ci.applicationInfo.apiVersion = XR_API_VERSION_1_0;
        ci.enabledExtensionCount = uint32_t(extensions.size());
        ci.enabledExtensionNames = extensions.data();
        if (!check(xrCreateInstance(&ci, &instance), "xrCreateInstance")) {
            fprintf(stderr, "[vr] is an OpenXR runtime installed and active (SteamVR, Monado, WiVRn)?\n");
            return false;
        }
        XrInstanceProperties props{XR_TYPE_INSTANCE_PROPERTIES};
        if (XR_SUCCEEDED(xrGetInstanceProperties(instance, &props)))
            fprintf(stderr, "[vr] OpenXR runtime: %s %u.%u.%u\n", props.runtimeName,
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
            if (attempt == 0) fprintf(stderr, "[vr] waiting for a headset...\n");
            for (int i = 0; i < 20; i++) {
                if (quit && *quit) return false;
                std::this_thread::sleep_for(std::chrono::milliseconds(100));
            }
        }
        XrSystemProperties sp{XR_TYPE_SYSTEM_PROPERTIES};
        if (XR_SUCCEEDED(xrGetSystemProperties(instance, system, &sp))) {
            maxLayers = sp.graphicsProperties.maxLayerCount;
            fprintf(stderr, "[vr] runtime allows %u composition layers per frame\n", maxLayers);
        }
        XrViewConfigurationView views[2] = {{XR_TYPE_VIEW_CONFIGURATION_VIEW}, {XR_TYPE_VIEW_CONFIGURATION_VIEW}};
        uint32_t n = 0;
        if (!check(xrEnumerateViewConfigurationViews(instance, system, XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 2,
                                                     &n, views),
                   "xrEnumerateViewConfigurationViews"))
            return false;
        recW = views[0].recommendedImageRectWidth;
        recH = views[0].recommendedImageRectHeight;
        // eye-size= (measuring): another headset's load on this runtime. Past the runtime's
        // maximum too: Monado's simulated headset allows 1280 x 1440 but takes larger swapchains.
        if (opt.eyeWidth > 0 && opt.eyeHeight > 0) {
            recW = uint32_t(opt.eyeWidth);
            recH = uint32_t(opt.eyeHeight);
        }

        uint32_t count = 0;
        xrEnumerateEnvironmentBlendModes(instance, system, XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 0, &count, nullptr);
        std::vector<XrEnvironmentBlendMode> modes(count);
        if (count && XR_SUCCEEDED(xrEnumerateEnvironmentBlendModes(instance, system,
                                                                   XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, count,
                                                                   &count, modes.data())))
            blend = modes[0];
        // Passthrough needs a see-through blend mode (2 additive, 3 alpha blend); SteamVR with an
        // opaque headset offers 1 (opaque) only, and shows its own camera view (Room View) instead.
        std::string modeList;
        for (uint32_t i = 0; i < count; i++) modeList += (i ? "," : "") + std::to_string((int)modes[i]);
        fprintf(stderr, "[vr] headset: recommended eye %ux%u, blend modes %s\n", recW, recH, modeList.c_str());
        return true;
    }

    bool createSpace(XrReferenceSpaceType type, XrSpace& space) {
        XrReferenceSpaceCreateInfo rs{XR_TYPE_REFERENCE_SPACE_CREATE_INFO};
        rs.referenceSpaceType = type;
        rs.poseInReferenceSpace.orientation.w = 1;
        return check(xrCreateReferenceSpace(session, &rs, &space), "xrCreateReferenceSpace");
    }

    bool createSession() {
        XrSessionCreateInfo si{XR_TYPE_SESSION_CREATE_INFO};
        si.next = backend.binding();
        si.systemId = system;
        if (!check(xrCreateSession(instance, &si, &session), "xrCreateSession")) return false;
        if (!createSpace(XR_REFERENCE_SPACE_TYPE_LOCAL, local) || !createSpace(XR_REFERENCE_SPACE_TYPE_VIEW, view))
            return false;

        uint32_t count = 0;
        xrEnumerateSwapchainFormats(session, 0, &count, nullptr);
        std::vector<int64_t> offered(count);
        xrEnumerateSwapchainFormats(session, count, &count, offered.data());
        std::vector<int64_t> wanted = backend.formats();
        for (size_t i = 0; i < wanted.size() && !format; i++)
            for (int64_t f : offered)
                if (f == wanted[i]) format = f;
        if (!format) {
            fprintf(stderr, "[vr] the runtime offers no swapchain format the plugin can copy into\n");
            return false;
        }
        if (format != wanted[0]) fprintf(stderr, "[vr] runtime offers no sRGB swapchain; colours may look washed out\n");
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
                if (opt.verbose) fprintf(stderr, "[vr] session state %d\n", int(changed->state));
                switch (changed->state) {
                    case XR_SESSION_STATE_READY: {
                        XrSessionBeginInfo bi{XR_TYPE_SESSION_BEGIN_INFO};
                        bi.primaryViewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO;
                        sessionRunning = check(xrBeginSession(session, &bi), "xrBeginSession");
                        if (sessionRunning) fprintf(stderr, "[vr] session running\n");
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
            if (event.type == XR_TYPE_EVENT_DATA_INTERACTION_PROFILE_CHANGED) logProfiles();
            if (event.type == XR_TYPE_EVENT_DATA_REFERENCE_SPACE_CHANGE_PENDING) {
                // The player recentred in the runtime (SteamVR's dashboard): the mod recentres too.
                auto* change = (XrEventDataReferenceSpaceChangePending*)&event;
                if (change->referenceSpaceType == XR_REFERENCE_SPACE_TYPE_LOCAL) {
                    recenters++;
                    fprintf(stderr, "[vr] the runtime recentred\n");
                }
            }
            if (event.type == XR_TYPE_EVENT_DATA_INTERACTION_RENDER_MODELS_CHANGED_EXT && haveRenderModels)
                refreshModels();
            event = XrEventDataBuffer{XR_TYPE_EVENT_DATA_BUFFER};
        }
    }

    void refreshModels() {
        renderModels.refresh();
        lastModelRefresh = std::chrono::steady_clock::now();
    }

    // Which controller profile the runtime bound for each hand: the first thing to check
    // when a controller is on but nothing follows it.
    void logProfiles() {
        const char* hands[2] = {"/user/hand/left", "/user/hand/right"};
        for (const char* h : hands) {
            XrPath path = XR_NULL_PATH;
            xrStringToPath(instance, h, &path);
            XrInteractionProfileState state{XR_TYPE_INTERACTION_PROFILE_STATE};
            if (XR_FAILED(xrGetCurrentInteractionProfile(session, path, &state))) continue;
            char name[XR_MAX_PATH_LENGTH] = "none";
            uint32_t n = 0;
            if (state.interactionProfile != XR_NULL_PATH)
                xrPathToString(instance, state.interactionProfile, sizeof name, &n, name);
            fprintf(stderr, "[vr] %s: %s\n", h + 11, name);
        }
    }

    // --- swapchains -----------------------------------------------------------

    // BESIEGEVR_TEST_SWAPCHAINS=<n>: refuse a swapchain past n as SteamVR does past its limit
    // (XR_ERROR_LIMIT_REACHED), for a test on a runtime without one.
    const int testSwapchainLimit = std::getenv("BESIEGEVR_TEST_SWAPCHAINS") ? std::atoi(std::getenv("BESIEGEVR_TEST_SWAPCHAINS")) : 0;
    int swapchainCount = 0;
    int limitLoggedAt = -1;

    XrResult createSwapchain(const XrSwapchainCreateInfo& ci, XrSwapchain* handle) {
        if (testSwapchainLimit > 0 && swapchainCount >= testSwapchainLimit) return XR_ERROR_LIMIT_REACHED;
        XrResult r = xrCreateSwapchain(session, &ci, handle);
        if (XR_SUCCEEDED(r)) swapchainCount++;
        return r;
    }

    void destroySwapchain(Swapchain& s) {
        if (s.handle != XR_NULL_HANDLE) {
            xrDestroySwapchain(s.handle);
            swapchainCount--;
        }
        s = Swapchain{};
    }

    // `mips`: a full mip chain, for menus shown smaller than they are drawn.
    bool ensureSwapchain(Swapchain& s, int w, int h, bool mips = false) {
        if (s.handle != XR_NULL_HANDLE && s.w == w && s.h == h && s.mips == mips) return true;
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
        uint32_t levels = 1;
        if (mips)
            for (int m = std::max(w, h); m > 1; m >>= 1) levels++;
        ci.mipCount = levels;
        // SteamVR takes only so many swapchains: past them it refuses (XR_ERROR_LIMIT_REACHED), and
        // every raised part (a tip, the hovered tile, a model's halves) is a menu of its own. Unseen
        // menus kept theirs for kForgetFrames, so a block's tip and model showed only once an old
        // one had been forgotten, five seconds or more after the hover began. Then the swapchain of
        // the menu unseen the longest goes, and the creation is tried again.
        XrResult made;
        while ((made = createSwapchain(ci, &s.handle)) == XR_ERROR_LIMIT_REACHED && freeUnseenSwapchain(&s)) {
        }
        if (made == XR_ERROR_LIMIT_REACHED && swapchainCount != limitLoggedAt) {
            // How many the runtime keeps is not documented (SteamVR): the count it refused at.
            limitLoggedAt = swapchainCount;
            std::string shown;
            for (const auto& kv : live)
                if (kv.second.swapchain.handle != XR_NULL_HANDLE) shown += " " + kv.first;
            fprintf(stderr, "[vr] the runtime refused a %dx%d swapchain with %d alive; menus holding one:%s\n", w, h, swapchainCount, shown.c_str());
        }
        if (!check(made, "xrCreateSwapchain")) return false;
        s.mips = mips;
        if (!backend.images(s.handle, s.images)) {
            fprintf(stderr, "[vr] cannot enumerate swapchain images\n");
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

    // One square of `solids`: its rectangle, a pixel in from its edges so no neighbour bleeds in.
    static XrRect2Di solidRect(int slot) {
        return {{slot * kCursorSize + 1, 1}, {kCursorSize - 2, kCursorSize - 2}};
    }

    void makeCursor() {
        // Left to right: the cursor (a dark ring round a bright one reads on both light and
        // dark UI), the left hand's ray (blue), the right's (orange), handles drawn as quads.
        // The same colours as the mod's stand-in controllers, so which hand points is plain.
        const int W = kCursorSize * 4, H = kCursorSize;
        const uint8_t colors[4][3] = {{0, 0, 0}, {64, 140, 255}, {255, 115, 50}, {255, 200, 60}};
        std::vector<uint8_t> px(size_t(W) * H * 4, 255);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++) {
                int slot = x / kCursorSize, sx = x % kCursorSize;
                uint8_t* p = &px[(size_t(y) * W + x) * 4];
                if (slot == kSolidCursor) {
                    // A ring, clear inside (premultiplied: clear is all zero). Filled, the cursor
                    // hid what it was on: the Paint list's thin page arrows showed as a white square. Thin rings
                    // round a clear middle 9 mm across, so a small icon fits inside it.
                    float dx = sx + 0.5f - kCursorSize * 0.5f, dy = y + 0.5f - H * 0.5f;
                    float r = std::sqrt(dx * dx + dy * dy);
                    uint8_t v = r < 5.4f ? 0 : r < 6.2f ? 255 : r < 7.0f ? 13 : 0;
                    uint8_t a = (r < 5.4f || r >= 7.0f) ? 0 : 255;
                    p[0] = p[1] = p[2] = v;
                    p[3] = a;
                } else {
                    for (int c = 0; c < 3; c++) p[c] = colors[slot][c];
                }
            }
        if (!ensureSwapchain(solids, W, H) || !fill(solids, [&](uint64_t image) { backend.paintPixels(image, W, H, px.data()); }))
            destroySwapchain(solids);
        // Each ray its own colour, fading along its length (the last row at the hand: kRayFade metres
        // in kRayTexH rows), premultiplied. Its own swapchain, tall and thin as the ray: in a square of
        // the atlas SteamVR's small mips ran the ray together with the cursor's black.
        for (int h = 0; h < 2; h++) {
            std::vector<uint8_t> ray(size_t(kRayTexW) * kRayTexH * 4, 0);
            for (int y = 0; y < kRayTexH; y++) {
                float t = (y + 0.5f) / kRayTexH;
                float a = std::pow(t, 1.6f);
                for (int x = 0; x < kRayTexW; x++) {
                    uint8_t* q = &ray[(size_t(y) * kRayTexW + size_t(x)) * 4];
                    for (int c = 0; c < 3; c++) q[c] = uint8_t(colors[kSolidRay + h][c] * a + 0.5f);
                    q[3] = uint8_t(255 * a + 0.5f);
                }
            }
            if (!ensureSwapchain(rayColor[h], kRayTexW, kRayTexH) ||
                !fill(rayColor[h], [&](uint64_t image) { backend.paintPixels(image, kRayTexW, kRayTexH, ray.data()); }))
                destroySwapchain(rayColor[h]);
        }
    }

    bool paintSpinner() {
        if (spinnerSc.handle != XR_NULL_HANDLE) return spinnerSc.released;
        std::vector<uint8_t> px(size_t(kSpinner) * kSpinner * 4, 0);
        const float c = kSpinner / 2.0f, outer = c - 2, inner = outer * 0.72f;
        for (int y = 0; y < kSpinner; y++)
            for (int x = 0; x < kSpinner; x++) {
                float dx = x + 0.5f - c, dy = y + 0.5f - c, r = std::sqrt(dx * dx + dy * dy);
                float cover = std::min(std::max(std::min(outer - r, r - inner) + 0.5f, 0.0f), 1.0f);
                float turn = (std::atan2(dy, dx) + 3.14159265f) / 6.2831853f;  // 0..1 round the ring
                float a = cover * (turn < 0.25f ? 0.0f : 0.15f + 0.85f * (turn - 0.25f) / 0.75f);
                uint8_t v = uint8_t(std::lround(255 * a));
                uint8_t* p = &px[(size_t(y) * kSpinner + x) * 4];
                p[0] = p[1] = p[2] = p[3] = v;
            }
        if (!ensureSwapchain(spinnerSc, kSpinner, kSpinner, true) || !fill(spinnerSc, [&](uint64_t image) {
                backend.paintPixels(image, kSpinner, kSpinner, px.data());
                backend.generateMips(image);
            })) {
            destroySwapchain(spinnerSc);
            return false;
        }
        return true;
    }

    // The ghost's picture in the shape of the menu it stands for, so its corners stay round:
    // painted again only when the shape changes (each carry, not each frame).
    bool paintGhost(bool fan, float aspect) {
        int h = int(std::lround(kGhostW / std::max(aspect, 0.25f)));
        h = std::max(64, std::min(4096, (h + 7) / 8 * 8));
        if (ghostSc.handle != XR_NULL_HANDLE && ghost.texH == h && ghost.texFan == fan) return true;
        std::vector<uint8_t> px = ghostPicture(fan, kGhostW, h);
        ghost.texH = 0;
        if (!ensureSwapchain(ghostSc, kGhostW, h, true) || !fill(ghostSc, [&](uint64_t image) {
                backend.paintPixels(image, kGhostW, h, px.data());
                backend.generateMips(image);
            })) {
            destroySwapchain(ghostSc);
            return false;
        }
        ghost.texH = h;
        ghost.texFan = fan;
        return true;
    }

    // White, see-through, with a firmer edge: a half-ring opening downwards like a docked fan,
    // or a rectangle with rounded corners. Premultiplied alpha, top row first.
    static std::vector<uint8_t> ghostPicture(bool fan, int W, int H) {
        std::vector<uint8_t> px(size_t(W) * H * 4, 0);
        // Sizes in pixels of a picture kGhostW wide; every edge antialiased (a pixel's coverage).
        const float k = W / 256.0f;
        const float edge = 4.0f * k, fillA = 0.22f, edgeA = 0.85f;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++) {
                float fx = x + 0.5f, fy = y + 0.5f;
                float inside;  // distance inside the shape's border, negative outside
                if (fan) {
                    float cx = W / 2.0f, cy = float(H);
                    float r = std::sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy));
                    const float outer = std::min(W / 2.0f, float(H)) - 1, inner = outer * 0.45f;
                    inside = std::min(outer - r, r - inner);
                    inside = std::min(inside, cy - 1 - fy);  // flat ends along the bottom
                } else {
                    const float rad = 18.0f * k, m = 1.0f;
                    float qx = std::max(std::max(m + rad - fx, fx - (W - m - rad)), 0.0f);
                    float qy = std::max(std::max(m + rad - fy, fy - (H - m - rad)), 0.0f);
                    float corner = rad - std::sqrt(qx * qx + qy * qy);
                    float sides = std::min(std::min(fx - m, W - m - fx), std::min(fy - m, H - m - fy));
                    inside = (qx > 0 && qy > 0) ? corner : sides;
                }
                float cover = std::min(std::max(inside + 0.5f, 0.0f), 1.0f);
                if (cover <= 0) continue;
                float toFill = std::min(std::max(inside - edge + 0.5f, 0.0f), 1.0f);
                float a = cover * (edgeA + (fillA - edgeA) * toFill);
                uint8_t v = uint8_t(std::lround(255 * a));
                uint8_t* p = &px[(size_t(y) * W + x) * 4];
                p[0] = p[1] = p[2] = p[3] = v;
            }
        return px;
    }

    // Where a menu `w` x `h` metres at full size would stand if docked to `hand` now: on top of
    // the menus already docked there, as dock() and restack() place it.
    void placeGhost(const std::string& name, int hand) {
        float mpp = metresPerPixel();
        const float tilt = -35.0f * kPi / 180.0f;
        XrQuaternionf o = {std::sin(tilt / 2), 0, 0, std::cos(tilt / 2)};
        V3 up = rotate(o, {0, 1, 0});
        float w = 0, h = 0, below = 0;
        bool fan = false;
        if (!name.empty() && name[0] == '#') {
            auto g = groupStates.find(name.substr(1));
            auto gl = groups.find(name.substr(1));
            if (g == groupStates.end() || gl == groups.end()) return;
            w = gl->second.texW * mpp * gl->second.texel;
            h = gl->second.texH * mpp * gl->second.texel;
            fan = g->second.arc;
            float s = fan ? g->second.scale : std::min(1.0f, std::min(0.28f / std::max(w, 0.01f), 0.22f / std::max(h, 0.01f)));
            w *= s;
            h *= s;
            below = fan ? 0.02f : 0.05f;
        } else {
            auto l = live.find(name);
            if (l == live.end()) return;
            w = std::max(l->second.rect.w * mpp, 0.01f);
            h = std::max(l->second.rect.h * mpp, 0.01f);
            float s = std::min(1.0f, std::min(0.28f / w, 0.22f / h));
            w *= s;
            h *= s;
            fan = name == "TopBar" || name == "BottomBar";
            below = 0.05f;
            for (const auto& kv : states)  // on top of what is docked there already
                if (kv.first != name && kv.second.hand == hand && live.count(kv.first) &&
                    frameCount - live.at(kv.first).lastSeen < kStackSeenFrames)
                    below += live.at(kv.first).rect.h * mpp * kv.second.scale + 0.02f + kFrameBelow;
        }
        XrPosef rel;
        rel.orientation = o;
        rel.position = xr(add(V3{0, 0, 0.03f}, mul(up, below + h / 2)));
        ghost.pose = compose(handPose[hand], rel);
        ghost.w = w;
        ghost.h = h;
        ghost.fan = fan;
        ghost.show = paintGhost(fan, w / std::max(h, 0.001f));
    }

    // --- tracking -------------------------------------------------------------

    bool locate(XrTime time, PoseRecord& record) {
        XrViewLocateInfo li{XR_TYPE_VIEW_LOCATE_INFO};
        li.viewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO;
        li.displayTime = time;
        li.space = local;
        XrViewState state{XR_TYPE_VIEW_STATE};
        XrView views[2] = {{XR_TYPE_VIEW}, {XR_TYPE_VIEW}};
        uint32_t n = 0;
        if (XR_FAILED(xrLocateViews(session, &li, &state, 2, &n, views)) || n < 2) return false;
        if (opt.testSway) {
            // A head turning 20 degrees each way every 4 s, from the display time: with a still
            // simulated head, a world that stays put shows the eyes submitted at the pose they
            // were rendered with; a jump shows a mismatch.
            const double t = double(time) * 1e-9;
            const float yaw = float(0.35 * std::sin(t * 2.0 * 3.14159265 / 4.0));
            const XrQuaternionf turn{0.0f, std::sin(yaw / 2), 0.0f, std::cos(yaw / 2)};
            const V3 mid = mul(add(V3{views[0].pose.position.x, views[0].pose.position.y, views[0].pose.position.z},
                                   V3{views[1].pose.position.x, views[1].pose.position.y, views[1].pose.position.z}), 0.5f);
            for (int e = 0; e < 2; e++) {
                XrPosef& p = views[e].pose;
                V3 rel = add(V3{p.position.x, p.position.y, p.position.z}, mul(mid, -1.0f));
                XrPosef turned = compose(XrPosef{turn, xr(V3{0, 0, 0})}, XrPosef{p.orientation, xr(rel)});
                p.orientation = turned.orientation;
                p.position = xr(add(mid, V3{turned.position.x, turned.position.y, turned.position.z}));
            }
        }
        for (int e = 0; e < 2; e++) {
            const XrPosef& p = views[e].pose;
            EyeView& v = record.eye[e];
            v.pos[0] = p.position.x, v.pos[1] = p.position.y, v.pos[2] = p.position.z;
            v.ori[0] = p.orientation.x, v.ori[1] = p.orientation.y, v.ori[2] = p.orientation.z, v.ori[3] = p.orientation.w;
            v.fov[0] = views[e].fov.angleLeft, v.fov[1] = views[e].fov.angleRight;
            v.fov[2] = views[e].fov.angleUp, v.fov[3] = views[e].fov.angleDown;
            if (opt.eyeQuads) {
                // Centred: the game renders exactly this, and the eye quad is fitted to it, so it
                // may be larger than the display's off-centre view. The level's fog effects assume
                // a centred view; with the G2's off-centre eyes they slid sideways in opposite
                // directions per eye, and with the head tilted hid the mountains in one eye.
                float h = std::max(-v.fov[0], v.fov[1]), u = std::max(v.fov[2], -v.fov[3]);
                v.fov[0] = -h, v.fov[1] = h, v.fov[2] = u, v.fov[3] = -u;
            }
        }
        return (state.viewStateFlags & XR_VIEW_STATE_ORIENTATION_VALID_BIT) != 0;
    }

    void locateHead(XrTime time) {
        XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
        if (XR_SUCCEEDED(xrLocateSpace(view, local, time, &loc)) &&
            (loc.locationFlags & XR_SPACE_LOCATION_ORIENTATION_VALID_BIT)) {
            head = loc.pose;
            headValid = true;
        }
    }

    // --- menus ----------------------------------------------------------------

    float metresPerPixel() const {
        // The whole interface, at scale 1, is 1.4 metres wide: about the field of view a
        // monitor fills at arm's length.
        return 1.4f * opt.panelWidth / float(std::max(screen.w, 1));
    }

    static XrPosef viewPose(const PaneState& s) {
        V3 p = ahead(s.yaw, s.pitch, s.dist);
        XrPosef pose;
        pose.position = xr(p);
        pose.orientation = facing(p, {0, 0, 0});
        return pose;
    }

    // The head is on the menu's back side. A quad layer is drawn from its front only (Monado;
    // SteamVR showed nothing from behind either); such a menu is turned round (half a turn about its own up) to face the head, which
    // costs no layer. Its picture then reads the right way round and the ray maps onto it as
    // drawn; menus show a darkened blur of themselves there (backSide), the title's text and logos
    // and the 3D models stay as they are. Never for view-pinned menus, always in front.
    bool seenFromBehind(const XrPosef& pose) const {
        if (!headValid) return false;
        V3 n = rotate(pose.orientation, {0, 0, 1});
        return dot(sub(of(head.position), of(pose.position)), n) < 0 || testBacks();
    }
    static XrPosef turnedRound(XrPosef pose) {
        if (testBacks()) return pose;
        pose.orientation = multiply(pose.orientation, XrQuaternionf{0, 1, 0, 0});
        return pose;
    }
    // Test: every menu shows its back, facing the way it does (runtimes draw only a quad's front).
    static bool testBacks() {
        static const bool on = getenv("BESIEGEVR_TEST_BACKS") != nullptr;
        return on;
    }
    // A menu that gets the dark back when seen from behind: not the title's see-through text, not
    // a model's picture.
    static bool darkBack(const Pane& p) { return p.lift == 0 && !p.softKey && p.eyeOnly == 0; }

    // The menu's pose in LOCAL, whichever way it is pinned.
    XrPosef localPose(const PaneState& s) const {
        if (s.hand >= 0) return compose(handPose[s.hand], s.world);
        return s.view ? compose(head, viewPose(s)) : s.world;
    }

    // Docked to a hand: shrunk to a palm-sized screen, its lower edge a few centimetres above
    // the controller, facing back at the player and tilted up towards the eyes. In the
    // controller's aim frame: -Z where it points, +Y up.
    void dock(PaneState& s, int hand, const PaneLive& pane) {
        float mpp = metresPerPixel();
        float w = std::max(pane.rect.w * mpp, 0.01f), h = std::max(pane.rect.h * mpp, 0.01f);
        s.scale = std::min(1.0f, std::min(0.28f / w, 0.22f / h));
        const float tilt = -35.0f * kPi / 180.0f;
        s.world.orientation = {std::sin(tilt / 2), 0, 0, std::cos(tilt / 2)};
        V3 up = rotate(s.world.orientation, {0, 1, 0});
        s.world.position = xr(add(V3{0, 0.05f, 0.03f}, mul(up, h * s.scale / 2)));
        int top = -1;
        for (const auto& kv : states)
            if (&kv.second != &s && kv.second.hand == hand) top = std::max(top, kv.second.stack);
        s.stack = top + 1;
        s.hand = hand;
        s.view = false;
        statesDirty = true;
    }

    // Taken off a hand: stays where it is in the room, at full size again.
    void undock(PaneState& s) {
        if (s.hand < 0) return;
        XrPosef w = localPose(s);
        w.orientation = facing(of(w.position), of(head.position));
        s.world = w;
        s.hand = -1;
        s.fromHand = true;
        statesDirty = true;
    }

    static void setViewFrom(PaneState& s, V3 p) {
        float d = std::max(length(p), 0.2f);
        s.dist = d;
        s.yaw = std::atan2(p.x, -p.z);
        s.pitch = std::asin(clampf(p.y / d, -1.0f, 1.0f));
    }

    static bool inFront(const std::string& name) {
        // The pause menu is the HUD child RETURN_TO_MENU; the mapper is BlockMapper, measured alone;
        // Snap_left is the level editor's window.
        return name == "Settings" || name == "Snap_left" || name == "OptionsMenu" || name == "RETURN_TO_MENU" || name == "PAUSE" ||
               name == "Pause" || name == "PauseMenu" || name.rfind("BlockMapper", 0) == 0 || name == "KeyMapper" ||
               name == "MAPPER" || name == "Mapper" || name == "JournalCanvas_Achievement_UI_List" || name == "Canvas_Achievement_UI_List";
    }

    // Of those, the ones in a level that dim the rest of the view and take every click while open.
    // The "important" windows (VrPanes.IsModal): alone in the headset while open, fixed straight
    // ahead, the world darkened behind them.
    static constexpr float kImportantScale = 2.0f;  // the important windows, twice the mod list's size
    // The islands' back arrow is a lone 81-pixel arrow, hard to find in the headset: three times
    // the size. Not saved, like `important`, so a player's own scale stays theirs.
    static constexpr float kBackArrowScale = 1.5f;
    // An important window is made larger only as far as it stays within about 70 degrees across
    // (kImportantMaxWidth times its distance): the file browser is the whole screen wide, and twice
    // that ran out of the view on both sides. `widthPixels`: the menu's width in the window.
    static constexpr float kImportantMaxWidth = 1.4f;
    float sizeFactor(const std::string& name, const PaneState& s, float widthPixels) const {
        float base = s.scale * s.fixedScale * (name == "Title_BackArrow" ? kBackArrowScale : 1.0f);
        float important = s.important;
        if (important > 1 && headValid && s.hand < 0 && !s.view && widthPixels > 0) {
            V3 d = sub(of(s.world.position), of(head.position));
            float dist = std::sqrt(dot(d, d));
            float width = widthPixels * metresPerPixel() * base;
            if (width > 0) important = std::max(1.0f, std::min(important, kImportantMaxWidth * dist / width));
        }
        return base * important;
    }
    static bool modalWindow(const std::string& name) {
        return name == "RETURN_TO_MENU" || name == "OptionsMenu" || name == "Title_OptionsMenu" || name == "DestroyConfirm" ||
               name == "BesiegeVRLink_Notice" || name == "FileBrowserView" || name == "CLEAR_LEVEL_WARNING" ||
               name == "JournalCanvas_Achievement_UI_List" || name == "Canvas_Achievement_UI_List" || name == "Mod_List" ||
               name == "LEVEL_SETTINGS" || name == "Title_TB_Announce_Window" || name == "SKIN_PACK_WINDOW" ||
               name == "Canvas_MultiverseMenu" || name == "Canvas_Mod_Mismatch_Screen" || name == "Multiverse_Notice" ||
               name == "Canvas_ServerManagementMenu";
    }

    // A fixed window opening: on the title towards the logo but at head height, in a level
    // straight ahead, a little below the eyes; facing the head.
    void placeFixed(const std::string& name, PaneState& s) {
        V3 h = of(head.position);
        V3 forward = rotate(head.orientation, {0, 0, -1});
        float yaw = std::atan2(forward.x, -forward.z);
        float dist = opt.panelDistance, pitch = -8.0f * kPi / 180.0f;
        float shrink = 1;
        bool square = false;  // on the title: ahead of the head, facing it level
        auto logo = states.find("Title_TITLE_BIT");
        auto logoLive = live.find("Title_TITLE_BIT");
        if (logo != states.end() && logoLive != live.end() && frameCount - logoLive->second.lastSeen < 120 && logo->second.hand < 0) {
            const XrPosef lp = logo->second.view ? compose(head, viewPose(logo->second)) : logo->second.world;
            V3 d = sub(of(lp.position), h);
            float flat = std::sqrt(d.x * d.x + d.z * d.z);
            if (flat > 0.2f) {
                // Towards the logo and the planet under it, at eye height, upright and facing the
                // head level, at the distance and size the same windows have in a level (the
                // achievements from the Home menu): the mod moves the planets back while one is open
                // (VrRig, titlePush), so they stand in front. Under the logo they stood above the
                // view and the mod list leant back; straight ahead of the head, they opened wherever
                // the head happened to look rather than over the planet.
                yaw = std::atan2(d.x, -d.z);
                pitch = 0;
                square = true;
            }
        }
        // Outside the title, the important windows stand where the play space faces (as the
        // logo does on the title), not wherever the head happened to look.
        // The level's name and description as a level opens (LevelTitle) likewise, at the horizon.
        if (!square && (modalWindow(name) || name == "LevelTitle")) {
            yaw = 0;
            pitch = 0;
            h = {0, h.y, 0};  // from the play space's middle, not where the head stood
        }
        // One important window opened over another (achievements from the Home menu): nearer, so
        // the two do not stand in the same place.
        if (modalWindow(name))
            for (const auto& lv : live)
                if (lv.first != name && modalWindow(lv.first) && frameCount - lv.second.lastSeen < 5)
                    dist = std::max(0.35f, dist - 0.15f);
        // The multiverse screen's notices ("connecting...", "connection timed out!"): in the middle
        // of the view, wherever the head looks, as they come and go in seconds.
        if (name == "Multiverse_Notice") {
            h = of(head.position);
            yaw = std::atan2(forward.x, -forward.z);
            pitch = std::asin(clampf(forward.y, -1.0f, 1.0f));
            square = false;
        }
        // A notice over the mods question ("You will need to restart the game...", after a mod is
        // disabled there): on the question, facing as it does, 15 cm nearer the head. In the middle
        // of the view it stood wherever the head looked, mostly in the question's own place, and the
        // two quads crossed each other.
        auto question = states.find("Canvas_Mod_Mismatch_Screen");
        auto questionLive = live.find("Canvas_Mod_Mismatch_Screen");
        if (name == "Multiverse_Notice" && question != states.end() && questionLive != live.end() &&
            frameCount - questionLive->second.lastSeen < 5 && question->second.hand < 0 && !question->second.view) {
            const V3 q = of(question->second.world.position);
            V3 toHead = sub(of(head.position), q);
            toHead.y = 0;
            const float flat = std::sqrt(toHead.x * toHead.x + toHead.z * toHead.z);
            const V3 pos = flat > 0.01f ? add(q, {toHead.x * kNoticeStepIn / flat, 0, toHead.z * kNoticeStepIn / flat}) : q;
            s.view = false;
            s.hand = -1;
            s.fixedScale = shrink;
            s.important = kImportantScale;
            s.world.position = xr(pos);
            s.world.orientation = question->second.world.orientation;
            s.facesFrom = question->second.facesFrom;
            s.hasFacesFrom = question->second.hasFacesFrom;
            auto mods = states.find("Mod_List");
            if (mods != states.end()) s.scale = mods->second.scale;
            fprintf(stderr, "[vr] fixed window %s placed on the mods question, %.2f m nearer\n", name.c_str(), kNoticeStepIn);
            return;
        }
        // The win screen's panel: in the middle of the view, at the flags' distance.
        if (name == "WinScreen" && !square) {
            pitch = 0;
            dist = kWinPanelDistance;
        }
        V3 pos = add(h, ahead(yaw, pitch, dist));
        s.view = false;
        s.hand = -1;
        s.fixedScale = shrink;
        s.important = modalWindow(name) ? kImportantScale : 1.0f;
        s.world.position = xr(pos);
        s.world.orientation = square ? facing(pos, {h.x, pos.y, h.z}) : facing(pos, h);
        s.facesFrom = {h.x, pos.y, h.z};
        s.hasFacesFrom = true;
        fprintf(stderr, "[vr] fixed window %s placed at %.2f,%.2f,%.2f from head %.2f,%.2f,%.2f yaw %.1f%s\n", name.c_str(), pos.x, pos.y,
                pos.z, h.x, h.y, h.z, yaw * 180 / kPi, square ? " (title: towards the logo, eye height)" : "");
        auto mods = states.find("Mod_List");
        if (name != "Mod_List" && name != "Credits" && mods != states.end()) s.scale = mods->second.scale;
    }

    // A world's islands (LevelSelect*): its name stands where the title's logo stands, at the
    // logo's scale but low, a little above the horizon (kIslandNameRise over the play space's eye
    // height), and the island under the pointer has its name and objectives (Besiege's
    // "<LEVEL> TT") just below that; the back arrow stands left of the name, the counts right. Placed every frame:
    // they have no handles. They face the play space's origin (the pane loop turns them).
    static constexpr float kIslandNameRise = 0.10f;
    void placeByLogo(const Pane& p, PaneState& s) {
        if (p.name == "Title_AlignTopLeft") {
            placeTitleBack(s);
            return;
        }
        if (p.name == "Title_DLC_WISHLIST" || p.name == "Title_AlignBottomRight") {
            placeTitleBanner(p, s);
            return;
        }
        const bool name = p.name == "Title_KingdomName";
        const bool back = p.name == "Title_BackArrow";
        const bool counts = p.name == "Title_OBJECTIVES";   // conquered / built / achieved, right of the name
        const bool tip = p.name.size() > 9 && p.name.compare(0, 6, "Title_") == 0 && p.name.compare(p.name.size() - 3, 3, "_TT") == 0;
        if (!name && !tip && !back && !counts) return;
        auto logo = states.find("Title_TITLE_BIT");
        if (logo == states.end() || logo->second.view || logo->second.hand >= 0) return;
        auto kingdom = live.find("Title_KingdomName");
        const bool islands = kingdom != live.end() && frameCount - kingdom->second.lastSeen < 30;
        if ((back || counts) && !islands) return;   // the title's own back arrow keeps its place
        s.view = false;
        s.hand = -1;
        s.scale = logo->second.scale;
        s.world = logo->second.world;
        if (islands) {
            V3 at = of(s.world.position);
            at.y = kIslandNameRise;
            s.world.position = xr(at);
            s.world.orientation = facing(at, {0, 0, 0});
        }
        if (name) return;
        const float mpp = metresPerPixel() * s.scale;
        if (back) {
            // Left of the name, at its middle; the arrow is drawn kBackArrowScale times larger.
            const float aside = kingdom->second.rect.w * mpp / 2 + p.rect.w * mpp * kBackArrowScale / 2 + 0.06f;
            s.world.position = xr(add(of(s.world.position), rotate(s.world.orientation, {-aside, 0, 0})));
            return;
        }
        if (counts) {
            const float aside = kingdom->second.rect.w * mpp / 2 + p.rect.w * mpp / 2 + 0.06f;
            s.world.position = xr(add(of(s.world.position), rotate(s.world.orientation, {aside, 0, 0})));
            return;
        }
        // Below the isle's name on a world's islands; on the title (an island or planet under
        // the pointer, VrPanes) below the whole logo, credits and all.
        auto logoLive = live.find("Title_TITLE_BIT");
        const float above = islands ? kingdom->second.rect.h * mpp
                            : logoLive != live.end() ? logoLive->second.rect.h * mpp : 0.1f;
        const float down = above / 2 + p.rect.h * mpp / 2 + 0.02f;
        s.world.position = xr(sub(of(s.world.position), rotate(s.world.orientation, {0, down, 0})));
    }

    // The title's back button (in the sandboxes and expansions) stands where MODS stands, the
    // left end of the corner buttons (Title_AlignTopRight), mirrored to the left across the
    // vertical plane through the play space's origin and the logo's facing. It faces the origin
    // like them (the pane loop turns it), which mirrors their tilt.
    void placeTitleBack(PaneState& s) {
        auto right = states.find("Title_AlignTopRight");
        auto rl = live.find("Title_AlignTopRight");
        if (right == states.end() || rl == live.end() || right->second.view || right->second.hand >= 0) return;
        const float w = rl->second.rect.w * metresPerPixel() * sizeFactor(right->first, right->second, rl->second.rect.w);
        const V3 mods = add(of(right->second.world.position), rotate(right->second.world.orientation, {-w / 2 + 0.05f, 0, 0}));
        V3 r = {1, 0, 0};
        auto logo = states.find("Title_TITLE_BIT");
        if (logo != states.end() && !logo->second.view && logo->second.hand < 0) r = rotate(logo->second.world.orientation, {1, 0, 0});
        r.y = 0;
        if (length(r) < 1e-3f) r = {1, 0, 0};
        r = normalize(r);
        const V3 at = sub(mods, mul(r, 2 * dot(mods, r)));
        s.view = false;
        s.hand = -1;
        s.world.position = xr(at);
        s.world.orientation = facing(at, {0, 0, 0});
    }

    // The store banner (Besiege's bottom left corner) and "Join our community" with its Discord
    // logo (bottom right) stand low under the planet, left and right of a point straight ahead
    // of the play space (kCommunityPitch below the eye, kCommunityDistance out), mirror images:
    // each centre the same way out from it, each facing the origin, so turned alike. The gap
    // between them is 2 x kBannerGap. Placed every frame (no handles); the pane loop turns them.
    static constexpr float kBannerGap = 0.26f, kBannerScale = 1.6f;  // half the gap between them (0.06 and 0.16 crowded the middle)
    float bannerEyeY = 0;
    uint64_t bannerPlacedFrame = 0;
    static constexpr float kCommunityPitch = -40.0f * kPi / 180.0f, kCommunityDistance = 1.2f;
    void placeTitleBanner(const Pane& p, PaneState& s) {
        const bool banner = p.name == "Title_DLC_WISHLIST";
        s.view = false;
        s.hand = -1;
        if (banner) s.scale = kBannerScale;
        const float mpp = metresPerPixel();
        // At the eye height the head had when the title came up, kept while it shows: taken every
        // frame, both rose and fell with the head (and the right stick's rise), while the logo and
        // the corner menus stand still.
        if (frameCount - bannerPlacedFrame > 30) bannerEyeY = head.position.y;
        bannerPlacedFrame = frameCount;
        V3 centre = ahead(0, kCommunityPitch, kCommunityDistance);
        centre.y += bannerEyeY;
        const XrQuaternionf o = facing(centre, {0, 0, 0});
        // Half of each one's width, the other's from its pane and state when it is shown.
        float bw = 0, jw = 0;
        auto bl = live.find("Title_DLC_WISHLIST");
        if (banner) bw = p.rect.w * mpp * s.scale;
        else if (bl != live.end() && frameCount - bl->second.lastSeen < 30) bw = bl->second.rect.w * mpp * kBannerScale;
        auto join = states.find("Title_AlignBottomRight");
        auto jl = live.find("Title_AlignBottomRight");
        if (!banner) jw = p.rect.w * mpp * sizeFactor(p.name, s, p.rect.w);
        else if (join != states.end() && jl != live.end() && frameCount - jl->second.lastSeen < 30)
            jw = jl->second.rect.w * mpp * sizeFactor(join->first, join->second, jl->second.rect.w);
        // Alone, each stands in the middle.
        const float d = bw > 0 && jw > 0 ? std::max(bw, jw) / 2 + kBannerGap : 0;
        const V3 at = add(centre, rotate(o, {banner ? -d : d, 0, 0}));
        s.world.position = xr(at);
        s.world.orientation = facing(at, {0, 0, 0});
    }

    // Docked menus stand on their controller one above another, by `stack`, each by its size:
    // placed afresh every frame, so a resized or newly docked one moves the others along.
    void restack() {
        const float tilt = -35.0f * kPi / 180.0f;
        XrQuaternionf o = {std::sin(tilt / 2), 0, 0, std::cos(tilt / 2)};
        V3 up = rotate(o, {0, 1, 0});
        float mpp = metresPerPixel();
        for (int hand = 0; hand < 2; hand++) {
            std::vector<std::pair<int, std::string>> order;
            for (const auto& kv : states)
                if (kv.second.hand == hand && live.count(kv.first) && frameCount - live.at(kv.first).lastSeen < kStackSeenFrames)
                    order.push_back({kv.second.stack, kv.first});
            std::sort(order.begin(), order.end());
            float y = 0;
            for (const auto& e : order) {
                PaneState& s = states[e.second];
                float h = live.at(e.second).rect.h * mpp * s.scale;
                s.world.orientation = o;
                s.world.position = xr(add(V3{0, 0.05f, 0.03f}, mul(up, y + h / 2)));
                y += h + 0.02f + kFrameBelow;  // the next one clear of this one's handles
            }
        }
    }

    // First sighting: bars keep their place in your view as they had on screen; popups
    // appear in space where you are looking, at the same offset.
    PaneState defaultState(const Pane& p) const {
        PaneState s;
        s.view = p.viewPinned;
        if (inFront(p.name)) {
            // A window to read and click (settings, the pause menu, the block mapper): straight
            // ahead, a little below eye level, in space.
            V3 forward = rotate(head.orientation, {0, 0, -1});
            float headYaw = std::atan2(forward.x, -forward.z);
            V3 pos = add(of(head.position), ahead(headYaw, -12.0f * kPi / 180.0f, opt.panelDistance));
            s.view = false;
            s.world.position = xr(pos);
            s.world.orientation = facing(pos, of(head.position));
            return s;
        }
        if (p.name == "Title_AlignTopLeft") {
            // The title's back button (from the sandboxes and expansions): left of the middle,
            // a little up, large; in its corner it was far out at the edge of the view.
            V3 forward = rotate(head.orientation, {0, 0, -1});
            float headYaw = std::atan2(forward.x, -forward.z);
            V3 pos = add(of(head.position), ahead(headYaw - 23.0f * kPi / 180.0f, 13.0f * kPi / 180.0f, 0.98f));
            s.view = false;
            s.world.position = xr(pos);
            s.world.orientation = facing(pos, of(head.position));
            s.scale = 2.0f;
            return s;
        }
        if (p.name == "Title_AlignBottomRight") {
            // The title's "Join our community": low and centred, under the planet, tilted up.
            V3 forward = rotate(head.orientation, {0, 0, -1});
            float headYaw = std::atan2(forward.x, -forward.z);
            V3 pos = add(of(head.position), ahead(headYaw, -40.0f * kPi / 180.0f, 1.2f));
            s.view = false;
            s.world.position = xr(pos);
            s.world.orientation = facing(pos, of(head.position));
            s.scale = 2.3f;
            return s;
        }
        float fx = (float(p.rect.x - screen.x) + p.rect.w * 0.5f) / float(std::max(screen.w, 1)) - 0.5f;
        float fy = 0.5f - (float(p.rect.y - screen.y) + p.rect.h * 0.5f) / float(std::max(screen.h, 1));
        s.yaw = fx * 70.0f * kPi / 180.0f;
        s.pitch = fy * 45.0f * kPi / 180.0f;
        s.dist = opt.panelDistance;
        if (!s.view) {
            V3 forward = rotate(head.orientation, {0, 0, -1});
            float headYaw = std::atan2(forward.x, -forward.z);
            V3 pos = add(of(head.position), ahead(headYaw + s.yaw, s.pitch - 10.0f * kPi / 180.0f, s.dist));
            s.world.position = xr(pos);
            s.world.orientation = facing(pos, of(head.position));
        }
        return s;
    }

    // --- groups of buttons ----------------------------------------------------

    XrPosef groupPose(const GroupState& g) const { return g.hand >= 0 ? compose(handPose[g.hand], g.world) : g.world; }

    // Upright, facing the head (turned about the vertical only).
    XrQuaternionf facingHeadLevel(V3 from) const { return facing(from, {head.position.x, from.y, head.position.z}); }

    // Docked: a fan stands on the controller, its half-circles opening upwards, tilted back
    // towards the eyes; a flat group hovers above it like a menu, shrunk to palm size.
    void dockGroup(GroupState& g, int hand, float widthAt1, float heightAt1) {
        g.hand = hand;
        if (g.arc) {
            g.world.orientation = pitchUp(-35.0f);
            V3 up = rotate(g.world.orientation, {0, 1, 0});
            g.world.position = xr(add(V3{0, 0.02f, 0.03f}, mul(up, heightAt1 * g.scale / 2)));
        } else {
            g.scale = std::min(1.0f, std::min(0.28f / std::max(widthAt1, 0.01f), 0.22f / std::max(heightAt1, 0.01f)));
            g.world.orientation = pitchUp(-35.0f);
            V3 up = rotate(g.world.orientation, {0, 1, 0});
            g.world.position = xr(add(V3{0, 0.05f, 0.03f}, mul(up, heightAt1 * g.scale / 2)));
        }
        statesDirty = true;
    }

    // Taken off a controller: stays where it is in the room.
    void undockGroup(GroupState& g) {
        if (g.hand < 0) return;
        XrPosef w = groupPose(g);
        w.orientation = facing(of(w.position), of(head.position));
        g.world = w;
        g.hand = -1;
        if (!g.arc) g.scale = 1;
        statesDirty = true;
    }

    // First sighting of a group. TopBar: an arc on the left controller. BottomBar: an arc round the
    // player at waist height, in front. Anything else: a flat panel in space where you look.
    GroupState defaultGroup(const std::string& name) const {
        GroupState g;
        V3 forward = rotate(head.orientation, {0, 0, -1});
        float headYaw = std::atan2(forward.x, -forward.z);
        if (name == "TopBar") {
            g.arc = true;
            g.radius = 0.15f;
            g.hand = 0;
            g.world.orientation = pitchUp(30.0f);
            g.world.position = xr(rotate(g.world.orientation, {0, 0, -g.radius}));
        } else if (name == "BottomBar") {
            // A fan in front at waist height, tilted to face the eyes.
            g.arc = true;
            g.radius = 0.6f;
            V3 middle = add(add(of(head.position), {0, -0.45f, 0}), ahead(headYaw, 0, 0.5f));
            g.world.position = xr(middle);
            g.world.orientation = facing(middle, of(head.position));
        } else {
            V3 pos = add(of(head.position), ahead(headYaw, -10.0f * kPi / 180.0f, opt.panelDistance));
            g.world.position = xr(pos);
            g.world.orientation = facing(pos, of(head.position));
        }
        return g;
    }

    // How wide a group's texture may grow before its buttons wrap into another row.
    int groupMaxWidth(const GroupState& g, float texel) const {
        float k = metresPerPixel() * g.scale * texel;
        float metres = g.arc ? kMaxArcRad * g.radius : metresPerPixel() * float(std::max(screen.w, 1));
        return std::max(int(metres / std::max(k, 1e-6f)), 1);
    }

    // The pin button: a menu in space or on a controller goes onto the view where it is; one on
    // the view goes back into space where it is.
    void toggle(PaneState& s) {
        if (s.hand >= 0) {
            undock(s);
            s.scale = 1;
            s.view = false;
        }
        if (s.view) {
            XrPosef w = compose(head, viewPose(s));
            w.orientation = facing(of(w.position), of(head.position));
            s.world = w;
            s.view = false;
        } else {
            setViewFrom(s, of(compose(inverse(head), s.world).position));
            s.view = true;
        }
        statesDirty = true;
    }

    // The mod's events: only "reset every menu to its default place" (the VR MOD options tab).
    void applyEvents(const std::vector<PaneEvent>& events) {
        for (const PaneEvent& e : events) {
            if (e.kind != PaneEvent::Reset) continue;
            states.clear();
            groupStates.clear();
            statesDirty = true;
            saveStates();
            fprintf(stderr, "[vr] menus reset to their default places\n");
        }
    }

    // One line of panes.txt (or of kDefaultPanes); false if it is none. The second field: 0 space,
    // 1 view, 2 left controller, 3 right controller; past those, higher in that controller's stack.
    static bool parseState(const char* line, std::string& name, PaneState& s) {
        char n[128];
        int anchor = 0;
        if (sscanf(line, "%127s %d %f %f %f %f %f %f %f %f %f %f %f", n, &anchor, &s.yaw, &s.pitch, &s.dist,
                   &s.world.position.x, &s.world.position.y, &s.world.position.z, &s.world.orientation.x,
                   &s.world.orientation.y, &s.world.orientation.z, &s.world.orientation.w, &s.scale) != 13)
            return false;
        name = n;
        s.view = anchor == 1;
        s.hand = anchor >= 2 ? (anchor - 2) % 2 : -1;
        s.stack = anchor >= 2 ? (anchor - 2) / 2 : 0;
        return true;
    }

    void loadStates() {
        // The defaults first (default_panes.h), for menus not yet placed.
        std::istringstream in(kDefaultPanes);
        for (std::string line; std::getline(in, line);) {
            std::string name;
            PaneState s;
            if (parseState(line.c_str(), name, s)) defaultStates[name] = s;
        }
        statePath = paneFilePath();
        FILE* f = fopen(statePath.c_str(), "r");
        if (!f) return;
        char line[512];
        int revision = 1;
        while (fgets(line, sizeof line, f)) {
            std::string name;
            PaneState s;
            if (sscanf(line, "revision %d", &revision) == 1) continue;
            if (parseState(line, name, s)) states[name] = s;
        }
        fclose(f);
        if (revision < kDefaultsRevision) {
            for (const RevisedDefault& revised : kRevisedDefaults)
                if (revised.revision > revision && states.erase(revised.name))
                    fprintf(stderr, "[vr] %s goes to its new default place\n", revised.name);
            statesDirty = true;
        }
        fprintf(stderr, "[vr] %zu menu places from %s\n", states.size(), statePath.c_str());
    }
    std::map<std::string, PaneState> defaultStates;

    // groups.txt, one group a line: name arc(0 flat, 1 arc) hand(-1 none, 0 left, 1 right) radius scale
    // then the pose of its middle, position and orientation (x y z, x y z w): in LOCAL, or relative
    // to the hand's aim pose when docked. Separate from panes.txt, which older helpers read.
    void loadGroups() {
        groupPath = groupFilePath();
        FILE* f = fopen(groupPath.c_str(), "r");
        if (!f) return;
        char name[128];
        int arc = 0, hand = -1;
        GroupState g;
        while (fscanf(f, "%127s %d %d %f %f %f %f %f %f %f %f %f", name, &arc, &hand, &g.radius, &g.scale,
                      &g.world.position.x, &g.world.position.y, &g.world.position.z, &g.world.orientation.x,
                      &g.world.orientation.y, &g.world.orientation.z, &g.world.orientation.w) == 12) {
            g.arc = arc != 0;
            g.hand = hand == 0 || hand == 1 ? hand : -1;
            g.radius = clampf(g.radius, 0.08f, 2.0f);
            g.scale = clampf(g.scale, 0.3f, 3.0f);
            groupStates[name] = g;
        }
        fclose(f);
        fprintf(stderr, "[vr] %zu button group places from %s\n", groupStates.size(), groupPath.c_str());
    }

    void saveGroups() {
        FILE* f = fopen(groupPath.c_str(), "w");
        if (!f) return;
        for (const auto& kv : groupStates) {
            const GroupState& g = kv.second;
            fprintf(f, "%s %d %d %.4f %.4f %.5f %.5f %.5f %.6f %.6f %.6f %.6f\n", kv.first.c_str(), g.arc ? 1 : 0, g.hand,
                    g.radius, g.scale, g.world.position.x, g.world.position.y, g.world.position.z, g.world.orientation.x,
                    g.world.orientation.y, g.world.orientation.z, g.world.orientation.w);
        }
        fclose(f);
    }

    void saveStates() {
        FILE* f = fopen(statePath.c_str(), "w");
        if (!f) return;
        fprintf(f, "revision %d\n", kDefaultsRevision);
        for (const auto& kv : states) {
            const PaneState& s = kv.second;
            int anchor = s.hand >= 0 ? 2 + s.hand + 2 * s.stack : s.view ? 1 : 0;
            fprintf(f, "%s %d %.5f %.5f %.5f %.5f %.5f %.5f %.6f %.6f %.6f %.6f %.4f\n", kv.first.c_str(), anchor,
                    s.yaw, s.pitch, s.dist, s.world.position.x, s.world.position.y, s.world.position.z,
                    s.world.orientation.x, s.world.orientation.y, s.world.orientation.z, s.world.orientation.w, s.scale);
        }
        fclose(f);
        saveGroups();
        statesDirty = false;
        lastSave = Clock::now();
    }

    // --- per frame ------------------------------------------------------------

    // The translucent menus as `view` saw them, for blurring what is behind them in that eye's
    // picture (`menuBlur`, the VR MOD tab): each quad's corners in normalised device
    // coordinates, bottom left, bottom right, top left, top right. Placed as they are now; the
    // eyes were rendered a few frames ago, and the blur's soft edge hides the difference.
    std::vector<std::array<float, 8>> blurQuads(const EyeView& view) const {
        std::vector<std::array<float, 8>> out;
        std::set<std::string> translucent;
        for (const Pane& p : shownPanes)
            if (translucentMenu(p) && !roundedMenu(p.name)) translucent.insert(p.name);
        std::vector<PaneTarget> all = targets();
        bool modalUp = false;
        for (const PaneTarget& t : all) modalUp = modalUp || (t.modal && !t.raised && !t.overModal);
        XrPosef eye;
        eye.position = {view.pos[0], view.pos[1], view.pos[2]};
        eye.orientation = {view.ori[0], view.ori[1], view.ori[2], view.ori[3]};
        const XrPosef toEye = inverse(eye);
        const float l = std::tan(view.fov[0]), r = std::tan(view.fov[1]), u = std::tan(view.fov[2]), d = std::tan(view.fov[3]);
        for (const PaneTarget& t : all) {
            if (t.raised || t.handle || t.eyeOnly || !translucent.count(t.name)) continue;
            if (modalUp && !t.modal) continue;  // hidden behind the modal window
            const float cx[4] = {-1, 1, -1, 1}, cy[4] = {-1, -1, 1, 1};
            std::array<float, 8> q{};
            bool front = true;
            for (int i = 0; i < 4 && front; i++) {
                V3 w = add(of(t.pose.position), rotate(t.pose.orientation, {cx[i] * t.width / 2, cy[i] * t.height / 2, 0}));
                V3 v = add(of(toEye.position), rotate(toEye.orientation, w));
                if (v.z > -0.05f) front = false;
                q[2 * i] = (2 * (v.x / -v.z) - (r + l)) / (r - l);
                q[2 * i + 1] = (2 * (v.y / -v.z) - (u + d)) / (u - d);
            }
            if (front) out.push_back(q);
        }
        return out;
    }

    // Takes whatever the backend has captured since last frame into the swapchains.
    // `takeNewEyes` false: keep the eyes on show (reprojection test), menus still update.
    void uploadPending(bool takeNewEyes) {
        eyesFrozen = !takeNewEyes;
        uint32_t id = 0;
        Layout l;
        auto t0 = Clock::now();
        bool took = false;
        if (takeNewEyes && backend.takeEyes(id, l) && ring[id % kRing].id == id) {
            std::vector<std::array<float, 8>> blur[2];
            if (l.menuBlur)
                for (int e = 0; e < 2; e++) blur[e] = blurQuads(ring[id % kRing].eye[e]);
            bool ok = ensureSwapchain(eyes[0], l.left.w, l.left.h) && ensureSwapchain(eyes[1], l.right.w, l.right.h) &&
                      fill(eyes[0], [&](uint64_t image) {
                          backend.copyEyes(l.left, image);
                          backend.blurBehind(0, image, l.left.w, l.left.h, blur[0]);
                      }) &&
                      fill(eyes[1], [&](uint64_t image) {
                          backend.copyEyes(l.right, image);
                          backend.blurBehind(1, image, l.right.w, l.right.h, blur[1]);
                      });
            uploadMs += msSince(t0);
            if (ok) {
                lastEyesAt = Clock::now();
                shown = ring[id % kRing];
                shownFocus = l.focus;
                eyesReady = true;
                took = true;
                gameFrames++;
                ageFrames += double(nextId - id);
                seenAge += (double(nextId - id) - seenAge) * 0.05;
            }
        }
        // A display frame with no new eyes shows the last ones again: with the head moving, the
        // world stands still for a frame and then jumps (the stutter). Counted for the stats.
        if (takeNewEyes && eyesReady && !took) staleFrames++;

        Layout panelLayout;
        if (!backend.takePanel(panelLayout)) return;
        auto menusStart = Clock::now();
        struct AddTime {
            double& to;
            Clock::time_point from;
            ~AddTime() { to += msSince(from); }
        } addTime{menusMs, menusStart};
        screen = Rect{0, 0, panelLayout.winW, panelLayout.winH};
        bool reported = !panelLayout.panes.empty();
        shownPanes.clear();
        for (const Pane& p : panelLayout.panes)
            if (!p.hidden) shownPanes.push_back(p);
        if (!reported && !panelLayout.panel.empty()) {  // a mod that reports no menus: the whole panel is one
            Pane whole;
            whole.name = "Panel";
            whole.rect = whole.atlas = panelLayout.panel;
            screen = panelLayout.panel;
            shownPanes.push_back(whole);
        }
        composeGroups();
        for (const Pane& p : shownPanes) {
            if (!p.group.empty()) continue;  // a button: composed into its group
            PaneLive& pane = live[p.name];
            Swapchain& sc = pane.swapchain;
            if (sc.handle == XR_NULL_HANDLE || sc.w < p.atlas.w || sc.h < p.atlas.h) {
                int w = (p.atlas.w + kPaneBucket - 1) / kPaneBucket * kPaneBucket;
                int h = (p.atlas.h + kPaneBucket - 1) / kPaneBucket * kPaneBucket;
                pane.ready = false;
                if (!ensureSwapchain(sc, w, h, true)) continue;
            }
            // A menu with a place of its own gets its handles painted around it.
            auto st = states.find(p.name);
            const bool framed = backend.framesPanes() && p.lift == 0 && !p.softKey && !fixedWindow(p.name) && !viewFixed(p.name) && !handLabels(p.name) && st != states.end() &&
                                p.rect.w > 0 && p.rect.h > 0;
            // A fixed window that was closed (unseen for a while) opens in front again.
            if (p.lift == 0 && fixedWindow(p.name) && headValid && st != states.end() && frameCount - pane.lastSeen > 30) {
                placeFixed(p.name, st->second);
                statesDirty = true;
            } else if (p.lift == 0 && fixedWindow(p.name) && headValid && st != states.end() && st->second.fixedScale < 1 &&
                       shownFocus > 0.2f) {
                // The scene came nearer than the open window (the title's expansions swing in):
                // it moves in front again, never back out.
                V3 d = sub(of(st->second.world.position), of(head.position));
                if (std::max(0.35f, 0.65f * shownFocus) < 0.85f * std::sqrt(d.x * d.x + d.z * d.z)) {
                    placeFixed(p.name, st->second);
                    statesDirty = true;
                }
            }
            if (p.lift == 0 && st != states.end()) placeByLogo(p, st->second);
            // The title's menus and the fixed windows face the play space's origin (where a
            // recentre puts the player), not wherever the head was when they were first placed:
            // the logo, placed facing a head turned 7 degrees, stood turned for good.
            // Fixed windows turn about the vertical only, upright: the mod list, raised to the
            // logo's height and facing the origin below it, leant back as if hung from the ceiling.
            if (p.lift == 0 && st != states.end() && !st->second.view && st->second.hand < 0 &&
                (fixedWindow(p.name) || p.name.compare(0, 6, "Title_") == 0)) {
                const V3 at = of(st->second.world.position);
                // A fixed window keeps facing the head where it opened: turned to the play space's
                // origin, one opened ahead of a head standing off it stood turned.
                if (fixedWindow(p.name) && st->second.hasFacesFrom) st->second.world.orientation = facing(at, st->second.facesFrom);
                else st->second.world.orientation = facing(at, {0, fixedWindow(p.name) ? at.y : 0, 0});
            }
            float tw = 0, th = 0;
            const int lit = (litHandles.count("@move:" + p.name) ? 1 : 0) | (litHandles.count("@size:" + p.name) ? 2 : 0) |
                            (litHandles.count("@pin:" + p.name) || (st != states.end() && st->second.view) ? 4 : 0);
            if (framed) {
                const float mpp = metresPerPixel() * st->second.scale;
                tw = p.rect.w * mpp;
                th = p.rect.h * mpp;
            }
            const bool back = darkBack(p) && !handLabels(p.name) && st != states.end() && !st->second.view &&
                              (st->second.hand < 0 || handValid[st->second.hand]) && seenFromBehind(localPose(st->second));
            const bool same = pane.ready && p.lift == 0 && panelLayout.uiSerial != 0 &&
                              pane.copiedSerial == panelLayout.uiSerial && pane.atlas == p.atlas && pane.rect == p.rect &&
                              pane.framed == framed && pane.copiedW == tw && pane.copiedH == th &&
                              pane.copiedLit == lit && pane.copiedBack == back;
            if (same) {
                pane.lastSeen = frameCount;
                continue;
            }
            pane.copiedSerial = panelLayout.uiSerial;
            pane.copiedW = tw;
            pane.copiedH = th;
            pane.copiedLit = lit;
            pane.copiedBack = back;
            pane.ready = fill(sc, [&](uint64_t image) {
                if (!framed) {
                    backend.copyPanel(p.atlas, image, sc.w, sc.h);
                    if (roundedMenu(p.name)) roundCorners(image, sc.w, sc.h);
                } else
                    paintFramed(p, image, sc.w, sc.h, tw, th, lit);
                if (back) backend.backSide(image, sc.w, sc.h);
                backend.generateMips(image);
            });
            pane.framed = framed;
            pane.sideShare = framed ? kFrameSide / tw : 0;
            pane.belowShare = framed ? kFrameBelow / th : 0;
            keepContentStill(p.name, pane.rect, p.rect);
            pane.rect = p.rect;
            pane.atlas = p.atlas;
            pane.lastSeen = frameCount;
            if (p.lift > 0) continue;  // raised: placed by its parent menu, nothing of its own to keep
            if (headValid && states.find(p.name) == states.end()) {
                auto d = defaultStates.find(p.name);
                if (d != defaultStates.end() && !fixedWindow(p.name)) {
                    states[p.name] = d->second;
                    continue;
                }
                PaneState s = defaultState(p);
                if (fixedWindow(p.name)) placeFixed(p.name, s);
                // The toolbars, fanned in the game (VrFanUi), stand on the controllers: the
                // tools on the left, the blocks on the right.
                // The tools above the blocks, both on the left controller: the right one points.
                if (p.name == "TopBar") {
                    dock(s, 0, pane);
                    s.stack = 1;
                } else if (p.name == "BottomBar") {
                    dock(s, 0, pane);
                    s.stack = 0;
                }
                states[p.name] = s;
            }
        }
    }

    // Each group's buttons, from the panel just taken, into the group's one swapchain: laid out
    // in order in rows, 1:1, with a gap. The texture is exactly as big as the layout (the layer
    // shows all of it, on any backend).
    void composeGroups() {
        std::map<std::string, std::vector<const Pane*>> byGroup;
        for (const Pane& p : shownPanes)
            if (!p.group.empty()) byGroup[p.group].push_back(&p);
        shownGroups.clear();
        for (auto& kv : byGroup) {
            std::vector<const Pane*>& buttons = kv.second;
            std::stable_sort(buttons.begin(), buttons.end(), [](const Pane* a, const Pane* b) {
                return a->order != b->order ? a->order < b->order : a->name < b->name;
            });
            auto known = groupStates.find(kv.first);
            GroupState fresh;
            if (known == groupStates.end()) fresh = defaultGroup(kv.first);
            const GroupState& g = known != groupStates.end() ? known->second : fresh;

            std::vector<std::pair<int, int>> sizes;
            float rectW = 0, tileW = 0;
            for (const Pane* b : buttons) {
                sizes.push_back({b->atlas.w, b->atlas.h});
                rectW += float(b->rect.w);
                tileW += float(b->atlas.w);
            }
            const float texel = tileW > 0 ? std::max(rectW / tileW, 1.0f) : 1.0f;
            std::vector<Rect> cells;
            int texW = 0, texH = 0;
            if (g.arc) {
                // The innermost half-circle's radius follows the group's radius (thumbstick up and
                // down while holding its bar): 6 cm for the top bar's 0.15, 24 cm for the block bar.
                const float k = metresPerPixel() * g.scale * texel;
                layoutFan(sizes, int(0.4f * g.radius / std::max(k, 1e-6f)), kGroupGap, cells, texW, texH);
            } else {
                layoutRows(sizes, groupMaxWidth(g, texel), kGroupGap, cells, texW, texH);
            }
            if (texW < 1 || texH < 1) continue;

            GroupLive& gl = groups[kv.first];
            Swapchain& sc = gl.swapchain;
            if (sc.handle == XR_NULL_HANDLE || sc.w != texW || sc.h != texH) {
                gl.ready = false;
                if (!ensureSwapchain(sc, texW, texH, true)) continue;
            }
            gl.ready = fill(sc, [&](uint64_t image) {
                if (g.arc) backend.clearImageClear(image, texW, texH);
                else backend.clearImage(image, texW, texH);
                for (size_t i = 0; i < buttons.size(); i++) {
                    backend.copyPanelTile(buttons[i]->atlas, image, texW, texH, cells[i].x, cells[i].y);
                    if (g.arc) backend.opaqueRect(image, texW, texH, cells[i]);
                }
                backend.generateMips(image);
            });
            gl.slots.clear();
            for (size_t i = 0; i < buttons.size(); i++) gl.slots.push_back(PaneSlot{cells[i], buttons[i]->rect});
            gl.texW = texW;
            gl.texel = texel;
            gl.texH = texH;
            gl.lastSeen = frameCount;
            shownGroups.push_back(kv.first);
            if (headValid && known == groupStates.end()) {
                // Docked defaults are placed by their size, known only now.
                if (fresh.hand >= 0) dockGroup(fresh, fresh.hand, texW * metresPerPixel() * texel, texH * metresPerPixel() * texel);
                groupStates[kv.first] = fresh;
                fprintf(stderr, "[vr] group %s: %zu buttons, %dx%d, %s%s\n", kv.first.c_str(), buttons.size(), texW, texH,
                        fresh.arc ? "an arc" : "a flat panel", fresh.hand >= 0 ? " on the left controller" : "");
            }
        }
    }

    // A menu's rectangle grows and shrinks with what it shows (a tooltip under the top bar).
    // The quad is centred on the rectangle, so the menu itself jumped by half the growth: move
    // the quad by the centre's shift instead, so what was on show stays where it was.
    void keepContentStill(const std::string& name, const Rect& was, const Rect& now) {
        if (was.empty() || (was.x == now.x && was.y == now.y && was.w == now.w && was.h == now.h)) return;
        auto it = states.find(name);
        if (it == states.end()) return;
        PaneState& s = it->second;
        float k = metresPerPixel() * sizeFactor(name, s, now.w);
        float dx = ((now.x + now.w * 0.5f) - (was.x + was.w * 0.5f)) * k;
        float dy = -((now.y + now.h * 0.5f) - (was.y + was.h * 0.5f)) * k;  // window rows run down
        if (s.hand >= 0) {
            s.world.position = xr(add(of(s.world.position), rotate(s.world.orientation, {dx, dy, 0})));
            return;
        }
        XrPosef pose = localPose(s);
        pose.position = xr(add(of(pose.position), rotate(pose.orientation, {dx, dy, 0})));
        if (s.view) setViewFrom(s, of(compose(inverse(head), pose).position));
        else s.world.position = pose.position;
        statesDirty = true;
    }

    // A level's opening name and description (LevelTitle) has no background of its own: the
    // translucent floor every menu gets is its card, so it gets round corners like the fanned
    // tiles' (16 of 64), and no blur behind it, which would show a square corner.
    static bool roundedMenu(const std::string& name) { return name == "LevelTitle" || name == "WinScreen" || handLabels(name); }

    // The controllers' bindings (VRBindings_L, VRBindings_R, the mod's VrBindings; "Title_" before
    // them on the title): beside each controller on its outer side, facing the head, upright, at a
    // fixed size. No handles, no clicks.
    static bool keyboardPane(const std::string& name) { return name == "VRKeyboard" || name == "Title_VRKeyboard"; }
    static bool handLabels(const std::string& name) {
        const size_t n = name.size();
        return n >= 12 && name.compare(n - 12, 11, "VRBindings_") == 0 && (name[n - 1] == 'L' || name[n - 1] == 'R');
    }
    static constexpr float kLabelMpp = 0.0003f;    // metres a pixel of the mod's panel
    static constexpr float kLabelGap = 0.06f;      // metres from the controller to the panel's inner edge
    XrPosef handLabelPose(int h, float width) const {
        const V3 at = add(of(handPose[h].position), rotate(handPose[h].orientation, {0, 0, 0.04f}));
        const V3 eye = of(head.position);
        XrPosef pose;
        pose.orientation = facing(at, eye);
        const V3 right = rotate(pose.orientation, {1, 0, 0});
        const float out = (kLabelGap + width * 0.5f) * (h == 0 ? -1.0f : 1.0f);
        pose.position = xr(add(at, mul(right, out)));
        return pose;
    }

    // The time knob's dial (VRTimeKnob, the mod's): shown while the left grip turns it, in the
    // middle of the view a little below the line of sight, fixed to the head. No handles, no clicks.
    static bool knobDial(const std::string& name) { return name == "VRTimeKnob"; }
    static constexpr float kDialPitch = -0.26f;   // radians below straight ahead (15 degrees)
    static constexpr float kDialDistance = 0.6f;  // metres
    // Besiege's win screen is split by the mod in three: the trumpets and flags (WinFlagL, WinFlagR)
    // held at the left and right edges of the view, and the rest (WinScreen: the congratulation,
    // the results, "Main menu" and "Next zone") as one smaller panel. The panel is a fixedWindow:
    // it opens in the middle of the view and then stays where it is in space.
    static bool winScreen(const std::string& name) { return name == "WinScreen"; }
    static bool winFlag(const std::string& name) { return name == "WinFlagL" || name == "WinFlagR"; }
    static constexpr float kWinDistance = 1.2f;   // metres: the flags
    static constexpr float kWinPanelDistance = 0.75f;  // the panel, once placed
    static constexpr float kWinWidth = 0.9f;      // the panel: metres across at most
    static constexpr float kWinHeight = 0.6f;     // metres high at most
    // The flags stand so that their outer ends reach this far left and right of ahead: the edge of
    // the headset's display (the G2's is about 50 degrees; some margin).
    static constexpr float kFlagEdge = 46.0f * kPi / 180.0f;
    mutable std::unordered_map<std::string, float> flagYaw;  // each flag's centre yaw, from its size (set where the targets are sized)
    static constexpr float kFlagWidth = 1.0f;     // a flag group: metres across at most
    static constexpr float kFlagHeight = 1.6f;    // metres high at most
    // Besiege's "intersection" warning (a block placed into another): put by the game at the
    // pointer, it is held where the time dial shows, as a notice to read; no handles, no clicks.
    static bool intersectWarning(const std::string& name) { return name == "INTERSECT_WARNING"; }
    // Menus held in the view by name: the dial, the intersection warning and the win screen's
    // flags. No handles, never in space.
    static bool viewFixed(const std::string& name) { return knobDial(name) || intersectWarning(name) || winFlag(name); }
    PaneState viewFixedState(const std::string& name, PaneState s) const {
        s.view = true;
        s.hand = -1;
        auto fy = flagYaw.find(name);
        const float yaw = fy != flagYaw.end() ? fy->second : kFlagEdge - 0.4f;
        s.yaw = name == "WinFlagL" ? -yaw : name == "WinFlagR" ? yaw : 0.0f;
        const bool dialPlace = knobDial(name) || intersectWarning(name);
        s.pitch = dialPlace ? kDialPitch : 0.0f;
        s.dist = dialPlace ? kDialDistance : kWinDistance;
        return s;
    }

    static bool infoOnly(const std::string& name) {
        const bool tip = name.size() > 9 && name.compare(0, 6, "Title_") == 0 && name.compare(name.size() - 3, 3, "_TT") == 0;
        return tip || name == "Title_KingdomName" || name == "LevelTitle";
    }

    // The image's corners cleared to see-through, rows of scissored clears outside a circle.
    void roundCorners(uint64_t image, int w, int h) {
        const float r = std::max(6.0f, std::min(w, h) * 0.25f * 0.5f);
        const int n = int(std::ceil(r));
        for (int i = 0; i < n; i++) {
            const float d = r - (i + 0.5f);
            const int cut = int(std::lround(r - std::sqrt(std::max(0.0f, r * r - d * d))));
            if (cut <= 0) continue;
            for (int row : {i, h - 1 - i}) {
                backend.fillRect(image, w, h, Rect{0, row, cut, 1}, 0, 0, 0, 0);
                backend.fillRect(image, w, h, Rect{w - cut, row, cut, 1}, 0, 0, 0, 0);
            }
        }
    }

    // The menu stretched over the image less its margins, the margins see-through, the handles
    // in them. Image pixels per metre from the whole: menu tw x th metres plus the margins.
    void paintFramed(const Pane& p, uint64_t image, int w, int h, float tw, float th, int lit) {
        const float kx = float(w) / (tw + 2 * kFrameSide), ky = float(h) / (th + kFrameBelow);
        const int mx = int(std::lround(kFrameSide * kx)), mb = int(std::lround(kFrameBelow * ky));
        const Rect content{mx, 0, std::max(1, w - 2 * mx), std::max(1, h - mb)};
        backend.clearImageClear(image, w, h);
        backend.copyPanelInto(p.atlas, image, w, h, content);
        // Keyed and translucent menus carry their alpha from the cut (the player's menu
        // opacity); forced opaque here, the level editor's window ignored that setting.
        if (!p.keyed && !translucentMenu(p)) backend.opaqueRect(image, w, h, content);
        // A capsule: a line with round ends, as rows (or columns) of scissored clears, each as
        // long as the circle of the end allows at that row.
        auto capsule = [&](float x0, float y0, float x1, float y1, bool lit) {  // metres from the top-left
            const float* c = lit ? kHandleLitColor : kHandleColor;
            int ax = int(std::lround(x0 * kx)), ay = int(std::lround(y0 * ky));
            int bx = int(std::lround(x1 * kx)), by = int(std::lround(y1 * ky));
            const int lw = std::max(1, bx - ax), lh = std::max(1, by - ay);
            const bool across = lw >= lh;
            const int thick = across ? lh : lw, len = across ? lw : lh;
            const float r = thick * 0.5f;
            for (int i = 0; i < thick; i++) {
                const float d = (i + 0.5f) - r;
                const int cut = int(std::lround(r - std::sqrt(std::max(0.0f, r * r - d * d))));
                const int n = len - 2 * cut;
                if (n <= 0) continue;
                Rect run = across ? Rect{ax + cut, ay + i, n, 1} : Rect{ax + i, ay + cut, 1, n};
                backend.fillRect(image, w, h, run, c[0], c[1], c[2], c[3]);
            }
        };
        const float left = kFrameSide, right = kFrameSide + tw;
        const float line0 = th + kHandleGap, line1 = line0 + kHandleLine;
        const HandleLayout hl = handleLayout(tw, th);
        capsule(left + hl.barX0, line0, left + hl.barX1, line1, (lit & 1) != 0);
        const float leg = hl.leg, up = leg;
        const float outR = right + kHandleGap;
        capsule(outR, line1 - up, outR + kHandleLine, line1, (lit & 2) != 0);              // up the side
        capsule(outR + kHandleLine - leg, line0, outR + kHandleLine, line1, (lit & 2) != 0);  // along the bottom
        if (hl.dot) {   // a dot, red while pointed at or the menu is pinned to the view
            const float cx = left + hl.dotX;
            capsule(cx - kHandleLine / 2, line0, cx + kHandleLine / 2, line1, (lit & 4) != 0);
        }
    }

    // The swapchain of the menu or button group unseen the longest (not shown in the last few
    // frames, never `keep`), destroyed and forgotten; false when there is none.
    bool freeUnseenSwapchain(const Swapchain* keep) {
        constexpr uint64_t kRecent = 3;
        std::string pane, group;
        uint64_t oldest = frameCount > kRecent ? frameCount - kRecent : 0;
        for (const auto& kv : live)
            if (kv.second.lastSeen < oldest && kv.second.swapchain.handle != XR_NULL_HANDLE && &kv.second.swapchain != keep) {
                oldest = kv.second.lastSeen;
                pane = kv.first;
            }
        for (const auto& kv : groups)
            if (kv.second.lastSeen < oldest && kv.second.swapchain.handle != XR_NULL_HANDLE && &kv.second.swapchain != keep) {
                oldest = kv.second.lastSeen;
                group = kv.first;
                pane.clear();
            }
        if (!group.empty()) {
            destroySwapchain(groups.at(group).swapchain);
            groups.erase(group);
        } else if (!pane.empty()) {
            destroySwapchain(live.at(pane).swapchain);
            live.erase(pane);
        } else {
            return false;
        }
        if (!swapchainLimitLogged) {
            swapchainLimitLogged = true;
            fprintf(stderr, "[vr] the runtime takes no more swapchains: freeing those of menus unseen the longest\n");
        }
        return true;
    }
    bool swapchainLimitLogged = false;

    void forgetOldPanes() {
        for (auto it = live.begin(); it != live.end();) {
            if (frameCount - it->second.lastSeen > kForgetFrames) {
                destroySwapchain(it->second.swapchain);
                it = live.erase(it);
            } else {
                ++it;
            }
        }
        for (auto it = groups.begin(); it != groups.end();) {
            if (frameCount - it->second.lastSeen > kForgetFrames) {
                destroySwapchain(it->second.swapchain);
                it = groups.erase(it);
            } else {
                ++it;
            }
        }
    }

    // The settings fold-out stands over the level editor's window or whatever else it overlaps
    // (as seen from the head), never behind it: layers are drawn in order with no depth, and the
    // ray takes the nearest, so a menu nearer the head hid it (or, at equal depth, drew over it).
    // Returns the distance from the head it is to stand at, or 0 when it need not move.
    static constexpr float kStepIn = 0.03f;
    mutable bool settingsStepLogged = false;
    float settingsDistance(const std::string& name, const PaneState& own, float ownW, float ownH, float mpp) const {
        if (name != "Settings" || !headValid || own.view || own.hand >= 0) return 0;
        V3 h = of(head.position);
        V3 c = sub(of(localPose(own).position), h);
        float d = length(c);
        if (d < 0.05f) return 0;
        float yaw = std::atan2(c.x, -c.z), pitch = std::asin(clampf(c.y / d, -1.0f, 1.0f));
        float hw = std::atan2(ownW / 2, d), hh = std::atan2(ownH / 2, d);
        float want = d;
        for (const Pane& p : shownPanes) {
            if (p.name == name || p.lift > 0 || handLabels(p.name)) continue;
            auto st = states.find(p.name);
            auto l = live.find(p.name);
            if (st == states.end() || l == live.end() || !l->second.ready || st->second.view || st->second.hand >= 0) continue;
            if (frameCount - l->second.lastSeen > kStackSeenFrames) continue;
            V3 o = sub(of(localPose(st->second).position), h);
            float od = length(o);
            if (od < 0.05f) continue;
            float w = l->second.rect.w * mpp * sizeFactor(p.name, st->second, l->second.rect.w);
            float ht = l->second.rect.h * mpp * sizeFactor(p.name, st->second, l->second.rect.w);
            float oyaw = std::atan2(o.x, -o.z), opitch = std::asin(clampf(o.y / od, -1.0f, 1.0f));
            if (std::fabs(oyaw - yaw) < hw + std::atan2(w / 2, od) && std::fabs(opitch - pitch) < hh + std::atan2(ht / 2, od))
                want = std::min(want, od - kStepIn);
        }
        return want < d ? std::max(want, 0.2f) : 0;
    }

    // The menus on show this frame, placed, for controllers and layers.
    static constexpr float kMinMenuScale = 0.25f;  // the resize corner's least, of Besiege's own size
    static constexpr float kPopupScale = 1.6f;  // popups on the bars, shown larger (targets())

    std::vector<PaneTarget> targets() const {
        std::vector<PaneTarget> out;
        float mpp = metresPerPixel();
        for (const Pane& p : shownPanes) {
            auto l = live.find(p.name);
            if (p.lift > 0) {
                // In front of its parent menu, by the same offset as on screen, a little off its
                // surface towards the viewer: a hovered button 0.75 cm, a popup 1.5 cm, a tip 2 cm (in
                // front of the hovered button and its icon, which hid the tip of a block card's
                // arrow on the G2), the 3D model 3 cm.
                if (l == live.end() || !l->second.ready || !l->second.swapchain.released) continue;
                const PaneTarget* parent = nullptr;
                for (const PaneTarget& o : out)
                    if (o.name == p.parent && !o.raised) parent = &o;
                if (!parent || parent->rect.w <= 0 || parent->rect.h <= 0) continue;
                // Over a menu seen from behind only its 3D model stays (its picture is drawn for
                // the quad it is shown on, which faces the head); hovered buttons and tips go.
                if (parent->back && parent->noHit && p.lift != 4) continue;
                float k = parent->width / float(parent->rect.w);
                const Rect& r = l->second.rect;
                float cx = r.x + r.w * 0.5f, cy = r.y + r.h * 0.5f, grow = 1;
                // Popups (a tool's options, symmetry, the skins panel) are shown kPopupScale times
                // their size, grown from the edge of the tool that opened them (sent by the mod; the
                // middle of the popup's bottom edge without one), so a popup stays on its tool and
                // grows away from it: at their size on the bar their toggles were hard to hit.
                // Grown from its own bottom edge, symmetry's stood off its tool: its rectangle takes
                // in a square behind the tool, hidden. Parts raised wholly inside one and much
                // smaller (its hovered toggle, its tips) go with it; nothing else does (hovered tools
                // whose middle fell in a popup's rectangle moved and grew).
                const float pmx = parent->rect.x + parent->rect.w * 0.5f, pmy = parent->rect.y + parent->rect.h * 0.5f;
                std::string withPopup;
                for (const Pane& q : shownPanes) {
                    if (q.lift != 2 || q.parent != p.parent) continue;
                    auto ql = live.find(q.name);
                    if (ql == live.end()) continue;
                    const Rect& qr = ql->second.rect;
                    if (qr.w <= 0 || qr.h <= 0) continue;
                    const bool self = q.name == p.name;
                    // A tip sent with the popup's own anchor is the popup's (a fold-out's toggles'
                    // tips, beside the panel and not inside it): it goes with it wherever it is.
                    const bool sameAnchor = p.lift == 3 && p.anchorX >= 0 && p.anchorX == q.anchorX && p.anchorY == q.anchorY;
                    if (!self && !sameAnchor &&
                        (p.lift == 2 || r.x < qr.x || r.y < qr.y || r.x + r.w > qr.x + qr.w || r.y + r.h > qr.y + qr.h ||
                         float(r.w) * r.h > 0.5f * float(qr.w) * qr.h))
                        continue;
                    const bool anchored = q.anchorX >= 0 && q.anchorY >= 0;
                    const float ax = anchored ? q.anchorX : qr.x + qr.w * 0.5f, ay = anchored ? q.anchorY : float(qr.y + qr.h);
                    // The Paint tool's skin list (flag 32) twice as large again: its skins and page
                    // buttons were small to aim at.
                    const float S = q.big ? 2 * kPopupScale : kPopupScale;
                    cx = ax + (cx - ax) * S;
                    cy = ay + (cy - ay) * S;
                    grow = S;
                    // Over (or under) its tool: centred on it across. Besiege put symmetry's options
                    // off to one side of the tool, and grown they stood further off.
                    const float qcx = qr.x + qr.w * 0.5f;
                    if (anchored && ax > qr.x + 2 && ax < qr.x + qr.w - 2) cx += ax - (ax + (qcx - ax) * S);
                    withPopup = q.name;
                    break;
                }
                float lx = (cx - pmx) * k;
                float ly = -(cy - pmy) * k;
                if (std::getenv("BESIEGEVR_TEST_SKINS") && p.lift == 2) {
                    static double nextLog = 0;
                    double now = double(frameCount) / 60.0;
                    if (now > nextLog) {
                        nextLog = now + 2;
                        fprintf(stderr, "[vr] popup %s rect %d,%d %dx%d anchor %.0f,%.0f centre %.0f,%.0f grow %.2f k %.5f parent %d,%d %dx%d\n",
                                p.name.c_str(), r.x, r.y, r.w, r.h, p.anchorX, p.anchorY, cx, cy, grow, k,
                                parent->rect.x, parent->rect.y, parent->rect.w, parent->rect.h);
                    }
                }
                static const bool tracePopup = std::getenv("BESIEGEVR_TRACE_POPUP") != nullptr;
                if (tracePopup && p.lift == 2) {
                    static std::map<std::string, std::string> lastPopup;
                    char line[400];
                    snprintf(line, sizeof line, "rect %d,%d %dx%d anchor %.0f,%.0f centre %.0f,%.0f grow %.2f parent %d,%d %dx%d w %.3f",
                             r.x, r.y, r.w, r.h, p.anchorX, p.anchorY, cx, cy, grow, parent->rect.x, parent->rect.y,
                             parent->rect.w, parent->rect.h, parent->width);
                    if (lastPopup[p.name] != line) {
                        lastPopup[p.name] = line;
                        fprintf(stderr, "[vr] popup %s now %s\n", p.name.c_str(), line);
                    }
                }
                PaneTarget t;
                t.name = p.name;
                t.raised = true;
                t.popup = withPopup;
                // 1: the button under the mouse, its click area reaching up to it; 3: a tip, drawn
                // only (over other buttons, it would move the mouse onto them); 2: a popup; 4: the
                // hovered item's 3D model, one eye's half each, drawn only, 3 cm out.
                t.noHit = p.lift >= 3;
                t.eyeOnly = p.eyeOnly;
                t.pose = paneSurfacePose(*parent, lx, ly, p.lift == 4 ? 0.03f : p.lift == 3 ? 0.02f : p.lift == 2 ? 0.015f : 0.0075f);
                t.width = r.w * k * grow;
                t.height = r.h * k * grow;
                t.rect = r;
                t.modal = parent->modal;
                t.overModal = parent->overModal;
                out.push_back(t);
                continue;
            }
            auto s = states.find(p.name);
            if (l == live.end() || !l->second.ready || !l->second.swapchain.released || s == states.end()) continue;
            if (s->second.hand >= 0 && !handValid[s->second.hand]) continue;  // that controller is not tracked
            PaneTarget t;
            t.name = p.name;
            t.pose = localPose(s->second);
            if (!s->second.view && seenFromBehind(t.pose)) {
                t.pose = turnedRound(t.pose);
                t.back = true;
                t.noHit = darkBack(p);  // its back is no menu to click
            }
            // Texts to read, not click, that stand in front of the world: a world's name and the
            // hovered level's name (low over the islands since they stand at the horizon), and a
            // level's opening title. Hit, they took the ray off the island under them: the level's
            // hover dropped, its name went, came back, and no level could be clicked.
            if (infoOnly(p.name)) t.noHit = true;
            if (viewFixed(p.name)) {
                // Pinned to the view (the dial straight ahead and a little low, so the turning wrist
                // need not be watched); submitted in VIEW space, it holds still against the head.
                if (winFlag(p.name) && l->second.rect.w > 0 && l->second.rect.h > 0) {
                    // Its width as it will be sized below; its middle is turned in from the edge by
                    // half of that, seen from the head.
                    float w = l->second.rect.w * mpp * sizeFactor(l->first, s->second, l->second.rect.w);
                    float h = l->second.rect.h * mpp * sizeFactor(l->first, s->second, l->second.rect.w);
                    const float k = std::min(kFlagWidth / w, kFlagHeight / h);
                    w *= k;
                    flagYaw[p.name] = std::max(0.0f, kFlagEdge - std::atan(w * 0.5f / kWinDistance));
                }
                t.pose = localPose(viewFixedState(p.name, s->second));
                t.back = false;
                t.noHit = knobDial(p.name) || intersectWarning(p.name);
            }
            t.width = l->second.rect.w * mpp * sizeFactor(l->first, s->second, l->second.rect.w);
            t.height = l->second.rect.h * mpp * sizeFactor(l->first, s->second, l->second.rect.w);
            t.rect = l->second.rect;
            if (handLabels(p.name)) {
                const int h = p.name.back() == 'L' ? 0 : 1;
                if (!handValid[h]) continue;   // that controller is not tracked
                t.width = l->second.rect.w * kLabelMpp;
                t.height = l->second.rect.h * kLabelMpp;
                t.pose = handLabelPose(h, t.width);
                static int logged = 0;
                if (logged < 4 && getenv("BESIEGEVR_TRACE_LABELS")) {
                    logged++;
                    fprintf(stderr, "[vr] labels %d: head %.2f %.2f %.2f hand %.2f %.2f %.2f panel %.2f %.2f %.2f w %.2f\n", h,
                            head.position.x, head.position.y, head.position.z, handPose[h].position.x, handPose[h].position.y,
                            handPose[h].position.z, t.pose.position.x, t.pose.position.y, t.pose.position.z, t.width);
                }
                t.back = false;
                t.noHit = true;
            }
            {
                float nd = settingsDistance(p.name, s->second, t.width, t.height, mpp);
                if (nd > 0 && !t.back) {
                    if (!settingsStepLogged) {
                        settingsStepLogged = true;
                        fprintf(stderr, "[vr] Settings fold-out stepped in front of an overlapping menu: %.2f m from the head\n", nd);
                    }
                    V3 h = of(head.position);
                    V3 c = sub(of(t.pose.position), h);
                    t.pose.position = xr(add(h, mul(c, nd / length(c))));
                }
            }
            if ((winScreen(p.name) || winFlag(p.name)) && t.width > 0 && t.height > 0) {
                const bool flag = winFlag(p.name);
                const float k = std::min((flag ? kFlagWidth : kWinWidth) / t.width, (flag ? kFlagHeight : kWinHeight) / t.height);
                t.width *= k;
                t.height *= k;
                t.noHit = flag;   // trumpets and flags: to look at
            }
            // The dial is cut out by its own key (5) but is no translucent menu (no blur behind):
            // submitted without alpha it was a black square round the disc.
            t.seeThrough = p.keyed || translucentMenu(p) || knobDial(p.name);
            t.modal = modalWindow(p.name);
            // The VR keyboard types into the important window: shown and taking the controllers with
            // it, but it opens no modal state of its own.
            if (keyboardPane(p.name)) t.modal = t.overModal = true;
            out.push_back(t);
            if (fixedWindow(p.name) || t.back || viewFixed(p.name) || handLabels(p.name)) continue;  // no handles (none on a back either)
            const bool framed = l->second.framed;
            // The title's logo and corner menus (see-through text) keep their place: handles
            // there sat on the text.
            if (!p.softKey && (framed || handlesFor.count(p.name))) {
                // Like SteamVR's own windows: a bar under it to carry it, a corner to size it.
                // Painted into the menu (framed): only hit here, a little larger than drawn.
                // Otherwise (a backend that cannot paint them) drawn as quads, while pointed at.
                PaneTarget bar;
                bar.name = "@move:" + p.name;
                bar.handle = true;
                bar.unseen = framed;
                if (framed) {
                    // Hit from the menu's edge down to a reach beyond the drawn line, and a reach
                    // past each end; the corner as its two arms, so it takes none of the menu.
                    const float hw = t.width / 2, hh = t.height / 2, outer = kHandleGap + kHandleLine + kHandleReach;
                    auto add = [&](PaneTarget r, float x0, float y0, float x1, float y1) {  // y up from the centre
                        r.width = x1 - x0;
                        r.height = y1 - y0;
                        r.pose = paneSurfacePose(t, (x0 + x1) / 2, (y0 + y1) / 2, 0.002f);
                        out.push_back(r);
                    };
                    // Shrunk to fit the pin dot (handleLayout), each is hit only up to halfway to
                    // the next, or the bar's and the corner's reach covered the dot.
                    const HandleLayout hl = handleLayout(t.width, t.height);
                    const float leg = hl.leg, up = leg;
                    const float rightEdge = hw + kHandleGap + kHandleLine;
                    const float gapR = (rightEdge - leg) - (hl.barX1 - hw);   // bar end to corner, metres
                    const float inner = hl.tight ? std::min(kHandleReach, gapR / 4) : kHandleReach;
                    add(bar, hl.barX0 - hw - kHandleReach, -hh - outer, hl.barX1 - hw + inner, -hh);
                    PaneTarget corner = bar;
                    corner.name = "@size:" + p.name;
                    add(corner, hw, -hh - outer, rightEdge + kHandleReach, -hh - kHandleGap - kHandleLine + up + kHandleReach);
                    add(corner, rightEdge - leg - inner, -hh - outer, hw, -hh);
                    // The pin dot, halfway between the bar's end and the corner's, hit up to
                    // halfway to either (with a reach round it when there is room).
                    if (hl.dot) {
                        PaneTarget pin = bar;
                        pin.name = "@pin:" + p.name;
                        const float mid = hl.dotX - hw;   // from the menu's centre
                        const float half = std::min(kHandleLine / 2 + kHandleReach, hl.tight ? gapR / 2 - inner : gapR / 2);
                        add(pin, mid - half, -hh - outer, mid + half, -hh);
                    }
                } else {
                    bar.width = std::min(t.width * 0.5f, 0.25f);
                    bar.height = 0.012f;
                    bar.pose = paneSurfacePose(t, 0, -t.height / 2 - 0.025f, 0.002f);
                    out.push_back(bar);
                    PaneTarget corner;
                    corner.name = "@size:" + p.name;
                    corner.handle = true;
                    corner.width = corner.height = 0.025f;
                    corner.pose = paneSurfacePose(t, t.width / 2 + 0.015f, -t.height / 2 - 0.015f, 0.002f);
                    out.push_back(corner);
                }
            }
        }
        for (const std::string& name : shownGroups) {
            auto l = groups.find(name);
            auto s = groupStates.find(name);
            if (l == groups.end() || !l->second.ready || !l->second.swapchain.released || s == groupStates.end()) continue;
            const GroupState& g = s->second;
            if (g.hand >= 0 && !handValid[g.hand]) continue;
            const GroupLive& gl = l->second;
            float k = mpp * g.scale * gl.texel;
            PaneTarget t;
            t.name = name;
            t.width = gl.texW * k;
            t.height = gl.texH * k;
            t.texW = gl.texW;
            t.texH = gl.texH;
            t.slots = gl.slots;
            // Fans are flat panels with a see-through background (layoutFan); cylinder layers bent
            // the toolbar around the player like a bracelet, and were removed.
            XrPosef middle = groupPose(g);
            t.pose = middle;
            out.push_back(t);
        }
        return out;
    }

    // Where the real mouse is on a menu, when no controller is pointing.
    bool mouseCursor(const std::vector<PaneTarget>& panes, XrPosef& pose) {
        int x = 0, y = 0;
        if (!input || !canClick || !input->pointer(backend.window(), x, y)) return false;
        for (size_t i = panes.size(); i-- > 0;) {
            const PaneTarget& p = panes[i];
            if (!p.slots.empty()) {  // a group: the button the pointer is on, in the texture
                for (const PaneSlot& sl : p.slots) {
                    if (!sl.rect.contains(x, y)) continue;
                    float px = sl.tex.x + (x - sl.rect.x) * float(sl.tex.w) / float(std::max(sl.rect.w, 1));
                    float py = sl.tex.y + (y - sl.rect.y) * float(sl.tex.h) / float(std::max(sl.rect.h, 1));
                    pose = paneSurfacePose(p, (px / p.texW - 0.5f) * p.width, (0.5f - py / p.texH) * p.height, 0.004f);
                    return true;
                }
                continue;
            }
            if (p.handle || !p.rect.contains(x, y)) continue;
            float lx = ((x - p.rect.x) / float(p.rect.w) - 0.5f) * p.width;
            float ly = (0.5f - (y - p.rect.y) / float(p.rect.h)) * p.height;
            V3 at = add(of(p.pose.position), rotate(p.pose.orientation, {lx, ly, 0.004f}));
            pose.orientation = p.pose.orientation;
            pose.position = xr(at);
            return true;
        }
        return false;
    }

    void report(Link& http) {
        double seconds = std::chrono::duration<double>(Clock::now() - statsStart).count();
        if (seconds < 5) return;
        uint64_t requests = http.requestCount();
        static bool profilesLogged = false;
        if (!profilesLogged) logProfiles();
        profilesLogged = true;
        fprintf(stderr,
                "[vr] %.0f headset fps, %d missed, %d repeated eyes, waits uneven %d (longest %.1f ms), slowest pass %.1f ms (xrEndFrame %.1f ms, at most %.1f), %.0f game fps, %.0f requests/s, pose age %.1f frames (predicted %.0f ms ahead), grab %.1f ms, upload %.1f ms, menus %.1f ms, %zu menus, %zu groups, %d swapchains%s%s\n",
                xrFrames / seconds, missedFrames, staleFrames, wakeUneven, wakeMax, slowestMs, xrFrames ? endFrameMs / xrFrames : 0.0, endFrameMax, gameFrames / seconds, double(requests - lastRequests) / seconds,
                gameFrames ? ageFrames / gameFrames : 0.0, lastExtraMs, backend.grabMs(), gameFrames ? uploadMs / gameFrames : 0.0,
                gameFrames ? menusMs / gameFrames : 0.0, shownPanes.size(), shownGroups.size(), swapchainCount, "", backend.captureStats().c_str());
        statsStart = Clock::now();
        xrFrames = gameFrames = missedFrames = staleFrames = wakeUneven = 0;
        wakeMax = 0;
        slowestMs = 0;
        uploadMs = ageFrames = 0;
        endFrameMs = endFrameMax = menusMs = 0;
        lastRequests = requests;
    }

    struct Ray {
        bool show = false;
        XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
        float length = 0;
    };

    void submit(const XrFrameState& frame, const std::vector<PaneTarget>& panes, bool drawCursor, const XrPosef& cursorPose,
                const Ray rays[2]) {
        // Every layer with how much it matters, in drawing order. Over the runtime's limit the
        // least important go: ordinary menus first (longest unseen first), then rays, grab bars,
        // button groups, the cursor and last the eyes.
        struct Entry {
            XrCompositionLayerBaseHeader* layer;
            int rank;
            uint64_t seen;
        };
        constexpr int kRankPane = 0, kRankRay = 1, kRankBar = 2, kRankGroup = 3, kRankCursor = 4, kRankEyes = 5;
        std::vector<Entry> layers;
        XrCompositionLayerProjectionView views[2] = {{XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW},
                                                     {XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW}};
        XrCompositionLayerProjection projection{XR_TYPE_COMPOSITION_LAYER_PROJECTION};
        std::vector<XrCompositionLayerQuad> quads;
        quads.reserve(panes.size() + 8);  // layers point into these: they must never reallocate
        auto addQuad = [&](const XrCompositionLayerQuad& q, int rank, uint64_t seen) {
            quads.push_back(q);
            layers.push_back({(XrCompositionLayerBaseHeader*)&quads.back(), rank, seen});
        };

        if (frame.shouldRender && eyesReady && eyes[0].released && eyes[1].released && opt.eyeQuads) {
            // Each eye's picture on a quad kEyeQuadDistance metres out, filling exactly the
            // frustum it was rendered with. Unchanged head: the same image as a projection
            // layer. Turned head: the runtime draws the quad where it is in the room, which is
            // rotational reprojection done by the compositor's own layer placement, every frame.
            // At the depth of what the eyes mostly show (the mod's focus), so head movement
            // between render and display shifts that content correctly, not only rotation.
            const float dist = opt.eyeQuadsAtFocus && shownFocus > 0 ? clampf(shownFocus, 0.3f, kEyeQuadDistance) : kEyeQuadDistance;
            for (int e = 0; e < 2; e++) {
                const EyeView& v = shown.eye[e];
                XrQuaternionf ori{v.ori[0], v.ori[1], v.ori[2], v.ori[3]};
                float l = std::tan(v.fov[0]), r = std::tan(v.fov[1]), u = std::tan(v.fov[2]), d = std::tan(v.fov[3]);
                V3 centre{dist * (l + r) / 2, dist * (u + d) / 2, -dist};
                XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                q.space = local;
                q.eyeVisibility = e == 0 ? XR_EYE_VISIBILITY_LEFT : XR_EYE_VISIBILITY_RIGHT;
                q.subImage.swapchain = eyes[e].handle;
                q.subImage.imageRect = {{0, 0}, {eyes[e].w, eyes[e].h}};
                q.pose.orientation = ori;
                q.pose.position = xr(add(V3{v.pos[0], v.pos[1], v.pos[2]}, rotate(ori, centre)));
                q.size = {dist * (r - l), dist * (u - d)};
                addQuad(q, kRankEyes, 0);
            }
        } else if (frame.shouldRender && eyesReady && eyes[0].released && eyes[1].released) {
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
            layers.push_back({(XrCompositionLayerBaseHeader*)&projection, kRankEyes, 0});
        }

        if (frame.shouldRender) {
            // Space-pinned menus and button groups, then view-pinned menus over them, each in the
            // game's order; grab bars on top.
            // A modal window open (the Home menu): everything else, then the window and its raised
            // parts on top. The world behind it is darkened by the mod, in the eyes' pictures: a
            // veil quad here was not drawn by Monado past about the view's own angle.
            bool modalUp = false;
            for (const PaneTarget& t : panes) modalUp = modalUp || (t.modal && !t.raised && !t.overModal);
            // Only the modal window and its raised parts while one is open: the other menus
            // cannot be used then, and showed through it.
            for (int stage = modalUp ? 1 : 0; stage < (modalUp ? 2 : 1); stage++) {
            // The settings fold-out is drawn after the other menus, over whatever it overlaps. Every
            // other menu keeps the game's order: sorting them by distance from the head disagreed
            // with the ray (nearest along the ray) for the bars docked to a hand.
            std::vector<size_t> drawOrder;
            // Last: the settings fold-out, the multiverse notice, and the VR keyboard with its raised
            // key, which stands nearer than an important window it types into (quads have no depth:
            // drawn before it, the mod list covered its top rows).
            auto last = [&](const PaneTarget& t) {
                return t.name == "Settings" || t.name == "Multiverse_Notice" || t.overModal;
            };
            for (size_t i = 0; i < panes.size(); i++)
                if (!last(panes[i])) drawOrder.push_back(i);
            for (size_t i = 0; i < panes.size(); i++)
                if (last(panes[i])) drawOrder.push_back(i);
            for (int pass = 0; pass < 2; pass++) {
                for (size_t oi = 0; oi < drawOrder.size(); oi++) {
                    const PaneTarget& t = panes[drawOrder[oi]];
                    if (t.handle) continue;
                    // The controllers' bindings stay beside them over a modal window too.
                    if (modalUp && t.modal != (stage == 1) && !handLabels(t.name)) continue;
                    if (t.raised) {  // over its parent, after both passes
                        if (pass == 0) continue;
                        const PaneLive& pane = live.at(t.name);
                        XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                        q.eyeVisibility = t.eyeOnly == 1   ? XR_EYE_VISIBILITY_LEFT
                                          : t.eyeOnly == 2 ? XR_EYE_VISIBILITY_RIGHT
                                                           : XR_EYE_VISIBILITY_BOTH;
                        q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                        q.subImage.swapchain = pane.swapchain.handle;
                        q.subImage.imageRect = backend.fillsWholeImage()
                                                   ? XrRect2Di{{0, 0}, {pane.swapchain.w, pane.swapchain.h}}
                                                   : XrRect2Di{{0, 0}, {pane.atlas.w, pane.atlas.h}};
                        q.space = local;
                        q.pose = t.pose;
                        q.size = {t.width, t.height};
                        addQuad(q, kRankPane, pane.lastSeen);
                        continue;
                    }
                    if (!t.slots.empty()) {  // a group of buttons: one layer
                        if (pass == 1) continue;
                        const GroupLive& gl = groups.at(t.name);
                        XrRect2Di whole{{0, 0}, {gl.swapchain.w, gl.swapchain.h}};
                        {
                            XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                            q.space = local;
                            q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                            q.subImage.swapchain = gl.swapchain.handle;
                            q.subImage.imageRect = whole;
                            q.pose = t.pose;
                            q.size = {t.width, t.height};
                            auto st = groupStates.find(t.name);
                            if (st != groupStates.end() && st->second.arc)  // a fan: see-through between buttons
                                q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                            addQuad(q, kRankGroup, gl.lastSeen);
                        }
                        continue;
                    }
                    PaneState s = viewFixed(t.name) ? viewFixedState(t.name, states.at(t.name)) : states.at(t.name);
                    if (handLabels(t.name)) s.view = false;   // beside a controller: placed by targets()
                    if (s.view != (pass == 1)) continue;
                    const PaneLive& pane = live.at(t.name);
                    XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                    q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                    q.subImage.swapchain = pane.swapchain.handle;
                    q.subImage.imageRect = backend.fillsWholeImage()
                                               ? XrRect2Di{{0, 0}, {pane.swapchain.w, pane.swapchain.h}}
                                               : XrRect2Di{{0, 0}, {pane.atlas.w, pane.atlas.h}};
                    // View-pinned menus are submitted in VIEW space, so the runtime keeps
                    // them locked to the head without a frame of lag.
                    q.space = s.view ? view : local;
                    q.pose = s.view ? viewPose(s) : (t.back || t.name == "Settings" || handLabels(t.name)) ? t.pose : localPose(s);
                    q.size = {t.width, t.height};
                    if (t.seeThrough) q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                    if (pane.framed) {
                        // The image is the menu and its handles' margins: larger, and its centre lower.
                        q.size = {t.width * (1 + 2 * pane.sideShare), t.height * (1 + pane.belowShare)};
                        q.pose.position = xr(add(of(q.pose.position), rotate(q.pose.orientation, {0, -t.height * pane.belowShare / 2, 0})));
                        q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                    }
                    addQuad(q, kRankPane, pane.lastSeen);
                }
            }
            }
            for (const PaneTarget& t : panes) {
                if (!t.handle || t.unseen || !solids.released) continue;
                if (modalUp && !t.modal) continue;
                XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                q.space = local;
                q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                q.subImage.swapchain = solids.handle;
                q.subImage.imageRect = solidRect(kSolidBar);
                q.pose = t.pose;
                q.size = {t.width, t.height};
                addQuad(q, kRankBar, 0);
            }
            for (int h = 0; h < 2; h++) {
                if (!rays[h].show || !rayColor[h].released) continue;
                XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                q.space = local;
                q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                q.subImage.swapchain = rayColor[h].handle;
                // The part of the fade as long as the ray: a ray ending on a menu nearer than kRayFade
                // ends part-way through it.
                int rows = std::max(1, std::min(kRayTexH, int(std::lround(kRayTexH * rays[h].length / kRayFade))));
                q.subImage.imageRect = rayFromTop ? XrRect2Di{{0, 0}, {kRayTexW, rows}}
                                                  : XrRect2Di{{0, kRayTexH - rows}, {kRayTexW, rows}};
                q.pose = rays[h].pose;
                q.size = {0.003f, rays[h].length};
                addQuad(q, kRankRay, 0);
            }
            Swapchain& gs = ghostSc;
            if (ghost.show && gs.released) {
                XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                q.space = local;
                q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                q.subImage.swapchain = gs.handle;
                q.subImage.imageRect = {{0, 0}, {kGhostW, int32_t(ghost.texH)}};
                q.pose = ghost.pose;
                q.size = {ghost.w, ghost.h};
                addQuad(q, kRankCursor, 0);
            }
            if (drawCursor && solids.released) {
                XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
                q.space = local;
                q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
                q.subImage.swapchain = solids.handle;
                q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
                q.subImage.imageRect = solidRect(kSolidCursor);
                q.pose = cursorPose;
                q.size = {0.012f, 0.012f};
                addQuad(q, kRankCursor, 0);
            }
        }

        // Loading: a ring a metre ahead, on the head, turning once a second.
        if (stalled() && paintSpinner()) {
            float a = -std::fmod(std::chrono::duration<float>(Clock::now().time_since_epoch()).count(), 1.0f) * 6.2831853f;
            XrCompositionLayerQuad q{XR_TYPE_COMPOSITION_LAYER_QUAD};
            q.space = view;
            q.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
            q.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
            q.subImage.swapchain = spinnerSc.handle;
            q.subImage.imageRect = {{0, 0}, {kSpinner, kSpinner}};
            q.pose.orientation = {0, 0, std::sin(a / 2), std::cos(a / 2)};
            q.pose.position = {0, 0, -1.0f};
            q.size = {0.09f, 0.09f};
            addQuad(q, kRankEyes, 0);
            spinnerShownAt = frameCount;
        }
        // The spinner's and the ghost's swapchains go when unused for a while (two seconds or
        // so): the runtime's swapchains are few (`solids`), and both are quick to paint again.
        if (ghost.show) ghostShownAt = frameCount;
        if (spinnerSc.handle != XR_NULL_HANDLE && frameCount - spinnerShownAt > kSpareFrames) destroySwapchain(spinnerSc);
        if (ghostSc.handle != XR_NULL_HANDLE && frameCount - ghostShownAt > kSpareFrames) {
            destroySwapchain(ghostSc);
            ghost.texH = 0;
        }

        // More layers than the runtime takes would fail the whole frame: drop the least important.
        const size_t limit = maxLayers > 0 ? maxLayers : 16;
        if (layers.size() > limit) {
            size_t wanted = layers.size();
            while (layers.size() > limit) {
                size_t drop = 0;
                for (size_t i = 1; i < layers.size(); i++)
                    if (layers[i].rank < layers[drop].rank || (layers[i].rank == layers[drop].rank && layers[i].seen < layers[drop].seen))
                        drop = i;
                layers.erase(layers.begin() + long(drop));
            }
            if (!layerLimitLogged) {
                layerLimitLogged = true;
                fprintf(stderr, "[vr] %zu layers wanted but the runtime takes %zu: dropping menus unseen the longest first\n",
                        wanted, limit);
            }
        }
        std::vector<XrCompositionLayerBaseHeader*> submitted;
        for (const Entry& e : layers) submitted.push_back(e.layer);

        XrFrameEndInfo end{XR_TYPE_FRAME_END_INFO};
        end.displayTime = frame.predictedDisplayTime;
        end.environmentBlendMode = blend;
        if (!previewLogged) {
            int halves = 0;
            for (const Entry& e : layers)
                if (e.layer->type == XR_TYPE_COMPOSITION_LAYER_QUAD) {
                    XrEyeVisibility v = ((const XrCompositionLayerQuad*)e.layer)->eyeVisibility;
                    if (v != XR_EYE_VISIBILITY_BOTH) halves++;
                }
            if (halves > 2) {  // the eyes' own two, and a model's
                previewLogged = true;
                fprintf(stderr, "[vr] model preview submitted: %d one-eye quads (eyes and model halves) among %zu layers\n",
                        halves, layers.size());
            }
        }
        end.layerCount = uint32_t(submitted.size());
        end.layers = submitted.data();
        auto endStart = Clock::now();
        check(xrEndFrame(session, &end), "xrEndFrame");
        const double endMs = msSince(endStart);
        endFrameMs += endMs;
        endFrameMax = std::max(endFrameMax, endMs);
    }

    // `eyeTime`: when the pose just predicted for the game will be seen; the world pointer
    // is located for the same moment, so the ray matches the picture it picks in.
    void frame(Link& http, const XrFrameState& frame, const PoseRecord& record, bool tracking, XrTime eyeTime) {
        frameCount++;
        {
            auto now = Clock::now();
            frameDt = clampf(std::chrono::duration<float>(now - lastFrameAt).count(), 0.001f, 0.05f);
            lastFrameAt = now;
        }
        locateHead(frame.predictedDisplayTime);
        // (New eyes and menus were taken before xrWaitFrame: see run().)
        forgetOldPanes();

        Layout latest = http.layout();
        if (input && latest.valid()) input->gameSize(latest.winW, latest.winH);
        gameLoading = latest.loading;
        worldHit = latest.worldHit;
        handHit[0] = latest.handHit[0];
        handHit[1] = latest.handHit[1];
        applyEvents(http.takeEvents());

        // Where each controller is, for menus docked to one: at the moment the frame is shown.
        for (int h = 0; h < 2; h++)
            handValid[h] = haveControllers && controllers.aim(h, frame.predictedDisplayTime, local, handPose[h]);

        restack();
        std::vector<PaneTarget> panes = targets();
        ControllerResult result;
        // A modal window open: the controllers see only it, and nothing points into the world.
        std::vector<PaneTarget> modal;
        for (const PaneTarget& t : panes)
            if (t.modal) modal.push_back(t);
        bool modalUp = false;
        for (const PaneTarget& t : modal) modalUp = modalUp || (!t.raised && !t.overModal);
        if (modalUp != modalLogged) {
            modalLogged = modalUp;
            fprintf(stderr, "[vr] modal window %s\n", modalUp ? "open: the rest dimmed, input to it only" : "closed");
        }
        controllers.keyListen = latest.keyListen;
        controllers.vibration = latest.vibration;
        for (const HapticPulse& p : http.takePulses()) controllers.pulse(p.hand, p.amplitude, p.seconds, p.hz, p.delay);
        if (haveControllers)
            controllers.update(frame.predictedDisplayTime, local, modalUp ? modal : panes, head, backend.window(),
                               focused && !stalled(), latest.leftHanded, modalUp ? -1 : latest.pointerX, latest.pointerY, result);

        // The pose for the game, with the world pointer when there is one.
        WirePose aimWire;
        bool pointing = false;
        XrPosef aimPose;
        if (result.worldHand >= 0 && controllers.aim(result.worldHand, eyeTime, local, aimPose)) {
            pointing = true;
        } else if (opt.testPointer && latest.pointerX >= 0 && !result.cursor) {
            XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
            if (XR_SUCCEEDED(xrLocateSpace(view, local, eyeTime, &loc)) &&
                (loc.locationFlags & XR_SPACE_LOCATION_ORIENTATION_VALID_BIT)) {
                aimPose = loc.pose;
                pointing = true;
                int x = 0, y = 0;
                if (input && canClick && (!input->pointer(backend.window(), x, y) || x != latest.pointerX || y != latest.pointerY))
                    input->moveTo(backend.window(), latest.pointerX, latest.pointerY);
            }
        }
        if (pointing) {
            aimWire.pos[0] = aimPose.position.x, aimWire.pos[1] = aimPose.position.y, aimWire.pos[2] = aimPose.position.z;
            aimWire.ori[0] = aimPose.orientation.x, aimWire.ori[1] = aimPose.orientation.y;
            aimWire.ori[2] = aimPose.orientation.z, aimWire.ori[3] = aimPose.orientation.w;
        }
        // Both controllers, for the game to draw where the hands are, at the eyes' moment.
        WirePose handWire[2];
        const WirePose* hands[2] = {nullptr, nullptr};
        for (int h = 0; h < 2 && haveControllers; h++) {
            XrPosef g;
            if (!controllers.grip(h, eyeTime, local, g)) continue;
            handWire[h].pos[0] = g.position.x, handWire[h].pos[1] = g.position.y, handWire[h].pos[2] = g.position.z;
            handWire[h].ori[0] = g.orientation.x, handWire[h].ori[1] = g.orientation.y;
            handWire[h].ori[2] = g.orientation.z, handWire[h].ori[3] = g.orientation.w;
            hands[h] = &handWire[h];
        }
        // Each hand whose ray is on no menu: its aim, so the mod can say where that ray meets the
        // world (ra=); the world pointer's own hand comes as rh= as well.
        WirePose aimHandWire[2];
        const WirePose* aimHands[2] = {nullptr, nullptr};
        for (int h = 0; h < 2 && haveControllers; h++) {
            XrPosef a;
            if (!result.ray[h] || result.rayLength[h] < kLaserLength || !controllers.aim(h, eyeTime, local, a)) continue;
            aimHandWire[h].pos[0] = a.position.x, aimHandWire[h].pos[1] = a.position.y, aimHandWire[h].pos[2] = a.position.z;
            aimHandWire[h].ori[0] = a.orientation.x, aimHandWire[h].ori[1] = a.orientation.y;
            aimHandWire[h].ori[2] = a.orientation.z, aimHandWire[h].ori[3] = a.orientation.w;
            aimHands[h] = &aimHandWire[h];
        }
        float hz = frame.predictedDisplayPeriod > 0 ? 1e9f / float(frame.predictedDisplayPeriod) : 0;
        const float walk[2] = {result.walkX, result.walkY};
        // A ray on a fanned bar: the bars lie under windows in the game window (the win screen over
        // the tools while simulating), and the mouse's pixel alone does not say which the ray is on.
        uint32_t barFlags = 0;
        for (int h = 0; h < 2; h++) {
            const std::string& n = result.hovered[h];
            if (n == "TopBar" || n == "BottomBar" || n.rfind("UpTopBar", 0) == 0 || n.rfind("UpBottomBar", 0) == 0) barFlags |= kFlagOnBar;
        }
        // The block bar's open skin list lies over the tools (the info button) in the game window,
        // and its skins took a click the ray put on a tool: the mod sends them away, and closes the
        // list on a click, unless the pointing ray is on the list itself.
        {
            const std::string& n = result.hovered[result.pointHand];
            for (const PaneTarget& t : panes)
                if (!n.empty() && t.name == n && (t.name == "UpBottomBar_skins" || t.popup == "UpBottomBar_skins")) barFlags |= kFlagOnSkins;
        }
        // The VR keyboard shares game pixels with what lies under it (an important window's top, the
        // fanned bars): the mod takes the mouse for the keyboard only while the ray is on it.
        {
            const std::string& n = result.hovered[result.pointHand];
            if (keyboardPane(n) || n.rfind("UpVRKeyboard", 0) == 0 || n.rfind("UpTitle_VRKeyboard", 0) == 0) barFlags |= kFlagOnKeyboard;
        }
        const float orbit[2] = {result.orbitX, result.orbitY};
        uint8_t bound[28];
        http.publish(record, tracking, recW, recH, hz, pointing ? &aimWire : nullptr, hands, recenters,
                     result.walk ? walk : nullptr, result.orbit ? orbit : nullptr, result.knob ? &result.knobDegrees : nullptr, aimHands, barFlags, result.keys, result.recenterSeconds, result.pad, result.dragX,
                     haveControllers && controllers.bindings(bound) ? bound : nullptr, result.analog);
        {
            // The model preview's quad (both halves share it): the mod renders each eye through it.
            const PaneTarget* model = nullptr;
            for (const PaneTarget& t : panes)
                if (t.eyeOnly == 1) model = &t;
            http.publishPreview(model != nullptr, model ? model->pose : XrPosef{{0, 0, 0, 1}, {0, 0, 0}},
                                model ? model->width : 0, model ? model->height : 0);
        }

        // The runtime's controller models, posed for the same moment as the eyes. Models can
        // appear late (controllers switched on, profiles bound after the first sync), so look
        // again every few seconds while a hand has none.
        if (haveRenderModels) {
            ModelFrame models[2];
            renderModels.locate(eyeTime, local, models);
            if ((!models[0].version || !models[1].version) &&
                std::chrono::steady_clock::now() - lastModelRefresh > std::chrono::seconds(3))
                refreshModels();
            http.publishModels(models);
        }
        for (const auto& move : result.moves) {
            auto it = states.find(move.first);
            if (it == states.end()) continue;
            undock(it->second);  // taken off its controller as soon as it is carried
            if (it->second.view) setViewFrom(it->second, of(compose(inverse(head), move.second).position));
            else it->second.world = move.second;
            statesDirty = true;
        }
        for (const auto& resize : result.resizes) {
            auto it = states.find(resize.first);
            if (it == states.end()) continue;
            auto base = resizeBase.find(resize.first);
            if (base == resizeBase.end()) base = resizeBase.insert({resize.first, it->second.scale}).first;
            // Never under a quarter of the size Besiege draws it at (scale 1): at a tenth a menu
            // was too small to read or to find its handles again. One smaller already (docked,
            // shrunk) does not jump up when taken by its corner.
            it->second.scale = clampf(base->second * resize.second, std::min(kMinMenuScale, base->second), 4.0f);
            statesDirty = true;
        }
        for (const std::string& name : result.resizeEnds) resizeBase.erase(name);
        // Handles show under the menus a ray is on, and the one a hand holds.
        handlesFor.clear();
        litHandles.clear();
        for (int h = 0; h < 2; h++)
            if (!result.litHandle[h].empty()) litHandles.insert(result.litHandle[h]);
        for (int h = 0; h < 2; h++)
            if (!result.hovered[h].empty()) handlesFor.insert(result.hovered[h]);
        for (const auto& move : result.moves) handlesFor.insert(move.first);
        ghost.show = false;
        for (const auto& near : result.nearDocks)
            if (handValid[near.second]) placeGhost(near.first, near.second);
        for (const auto& drop : result.drops) {
            auto it = states.find(drop.first);
            auto l = live.find(drop.first);
            if (it == states.end() || l == live.end()) continue;
            if (drop.second >= 0) {
                dock(it->second, drop.second, l->second);
                fprintf(stderr, "[vr] %s docked to the %s controller\n", drop.first.c_str(),
                        drop.second == 0 ? "left" : "right");
            } else if (it->second.fromHand && !it->second.view && it->second.scale != 1) {
                it->second.scale = 1;  // was on a controller: full size again where it was left
                statesDirty = true;
            }
            it->second.fromHand = false;
            saveStates();
        }
        for (const std::string& name : result.toggles) {
            auto it = states.find(name);
            if (it == states.end()) continue;
            toggle(it->second);
            saveStates();
            fprintf(stderr, "[vr] %s pinned to %s\n", name.c_str(), it->second.view ? "the view" : "space");
        }
        if (!result.moves.empty() || !result.toggles.empty() || !result.drops.empty() || !result.resizes.empty()) {
            restack();
            panes = targets();
        }
        if (!result.resizeEnds.empty()) saveStates();

        // No request for a second: the game is closed, loading or paused. Show nothing
        // rather than a frozen last picture of it.
        bool gameAlive = http.secondsSinceRequest() < 1.0;
        if (!gameAlive) {
            eyesReady = false;
            panes.clear();
        }

        XrPosef cursorPose = result.cursorPose;
        bool drawCursor = gameAlive && (result.cursor || mouseCursor(panes, cursorPose));

        // Each hand's ray, in its own colour: a thin strip from the controller to the menu it
        // meets (or a metre into the world), turned about its own length to face the head.
        Ray rays[2];
        for (int h = 0; h < 2 && gameAlive; h++) {
            if (!result.ray[h]) continue;
            const XrPosef& handPose = result.rayPose[h];
            float len = std::max(0.02f, std::min(result.rayLength[h], kLaserLength));
            len = std::min(len, kRayFade);
            // Into the world, the ray ends on what the game's picking meets (the mod's raycast
            // along the same ray, a game frame old): a block, a level object, a planet.
            if (h == result.worldHand && worldHit > 0) len = std::max(0.02f, std::min(len, worldHit));
            // The other hand's ray, on no menu, ends on what it meets too (ra=).
            else if (result.rayLength[h] >= kLaserLength && handHit[h] > 0) len = std::max(0.02f, std::min(len, handHit[h]));
            V3 along = rotate(handPose.orientation, {0, 0, -1});
            V3 origin = of(handPose.position);
            V3 toHead = sub(of(head.position), origin);
            V3 facingHead = normalize(sub(toHead, mul(along, dot(toHead, along))));
            if (length(facingHead) < 0.5f) facingHead = normalize(cross(along, {1, 0, 0}));
            V3 across = cross(along, facingHead);
            rays[h].pose.orientation = fromBasis(across, along, facingHead);
            rays[h].pose.position = xr(add(origin, mul(along, len / 2)));
            rays[h].length = len;
            rays[h].show = true;
        }
        submit(frame, panes, drawCursor, cursorPose, rays);

        if (statesDirty && std::chrono::duration<double>(Clock::now() - lastSave).count() > 2.0) saveStates();
    }
};

XrHelper::XrHelper(Backend& backend, Input* input) : impl_(new Impl(backend, input)) {}
XrHelper::~XrHelper() = default;

bool XrHelper::init(const XrOptions& options, const std::atomic<bool>* quit) {
    Impl& m = *impl_;
    m.opt = options;
    m.quit = quit;
    if (!m.createInstance() || !m.findSystem()) return false;
    if (!m.backend.createDevice(m.instance, m.system)) return false;
    if (!m.createSession()) return false;
    m.loadStates();
    m.loadGroups();
    m.canClick = options.controllers && m.input && m.input->open();
    if (options.controllers) {
        m.haveControllers = m.controllers.init(m.instance, m.session, m.canClick ? m.input : nullptr, m.profileExts);
        fprintf(stderr, "[vr] controllers %s\n",
                !m.haveControllers ? "unavailable" : m.canClick ? "drive the mouse on the menus" : "point, but cannot click");
    }
    if (m.haveRenderModels) {
        m.haveRenderModels = m.renderModels.init(m.instance, m.session);
        if (m.haveRenderModels) {
            m.refreshModels();
            fprintf(stderr, "[vr] the runtime provides controller models\n");
        }
    }
    m.makeCursor();
    return true;
}

void XrHelper::run(Link& http, const std::atomic<bool>& quit) {
    Impl& m = *impl_;
    m.backend.startCapture(http, m.opt.windowMatch, m.opt.menus);
    if (m.haveRenderModels) http.setModelSource([&m](int hand) { return m.renderModels.asset(hand); });

    // Leaving (the game quit, or a signal): ask the runtime to end the session and keep the
    // frame loop going until it reaches STOPPING and xrEndSession is called. Destroying a
    // running session outright crashed Steam's web helper, which draws SteamVR's library,
    // every time Besiege quit.
    bool askedToExit = false;
    auto askedAt = Clock::now();
    while (!m.exitRequested) {
        if (quit) {
            if (!m.sessionRunning) break;
            if (!askedToExit) {
                askedToExit = true;
                askedAt = Clock::now();
                if (XR_FAILED(xrRequestExitSession(m.session))) break;
                fprintf(stderr, "[vr] ending the headset session\n");
            } else if (Clock::now() - askedAt > std::chrono::seconds(2)) {
                fprintf(stderr, "[vr] the runtime did not end the session in 2 s\n");
                break;
            }
        }
        m.pollEvents();
        if (!m.sessionRunning) {
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
            continue;
        }

        // Copy whatever the game sent since last frame before waiting for the runtime, not
        // after: everything between xrWaitFrame and xrEndFrame delays the submit, and a frame
        // submitted late is shown a refresh later but placed for the planned moment, so the
        // eye quads wobbled on fast head turns. Swapchain work may happen outside a frame.
        m.uploadPending(!http.freezeEyes);

        XrFrameWaitInfo wait{XR_TYPE_FRAME_WAIT_INFO};
        XrFrameState frame{XR_TYPE_FRAME_STATE};
        if (!m.check(xrWaitFrame(m.session, &wait, &frame), "xrWaitFrame")) break;
        {
            // How evenly the runtime lets the loop go.
            auto woke = Clock::now();
            if (m.lastWake.time_since_epoch().count() && frame.predictedDisplayPeriod > 0) {
                double ms = std::chrono::duration<double, std::milli>(woke - m.lastWake).count();
                double period = double(frame.predictedDisplayPeriod) / 1e6;
                m.wakeMax = std::max(m.wakeMax, ms);
                if (ms > period * 1.5 || ms < period * 0.5) m.wakeUneven++;
            }
            m.lastWake = woke;
        }
        XrFrameBeginInfo begin{XR_TYPE_FRAME_BEGIN_INFO};
        if (!m.check(xrBeginFrame(m.session, &begin), "xrBeginFrame")) break;
        auto passStart = Clock::now();
        // A display time more than one period after the last one: frames went by unsubmitted.
        if (m.lastDisplayTime && frame.predictedDisplayPeriod > 0) {
            XrTime gap = frame.predictedDisplayTime - m.lastDisplayTime;
            if (gap > frame.predictedDisplayPeriod * 3 / 2)
                m.missedFrames += int((gap + frame.predictedDisplayPeriod / 2) / frame.predictedDisplayPeriod) - 1;
        }
        m.lastDisplayTime = frame.predictedDisplayTime;

        // The game shows this pose roughly one of its frames from now; the
        // stamped pose is what gets submitted, and reprojection covers the rest.
        // Predicted for when the picture will be in the headset, not the next display: eyes
        // reach it some frames after the pose is taken (game render, window, capture), and a
        // pose that old shows as lag wherever the runtime does not reproject it. Clamped: a
        // longer guess overshoots when the head stops.
        XrTime extra = m.opt.latencyMs >= 0    ? XrTime(m.opt.latencyMs) * 1000000
                       : m.opt.latencyMs == -2 ? XrTime(std::min(std::max(m.seenAge, 1.0), 8.0) * double(frame.predictedDisplayPeriod))
                                               : frame.predictedDisplayPeriod;
        m.lastExtraMs = double(extra) / 1e6;
        PoseRecord record;
        record.id = ++m.nextId;
        bool tracking = m.locate(frame.predictedDisplayTime + extra, record);
        m.ring[record.id % kRing] = record;
        m.frame(http, frame, record, tracking, frame.predictedDisplayTime + extra);
        m.xrFrames++;
        m.slowestMs = std::max(m.slowestMs, std::chrono::duration<double, std::milli>(Clock::now() - passStart).count());
        if (m.opt.verbose) m.report(http);
    }

    m.backend.stopCapture();
}

}  // namespace bvr
