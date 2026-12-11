#include <algorithm>
#include "controllers.h"

#include "xr_math.h"

#include <cstdlib>
#include <cmath>
#include <cstdio>
#include <chrono>
#include <cstring>

namespace bvr {

namespace {

constexpr int kLeft = 0, kRight = 1;
constexpr float kPressAt = 0.7f, kReleaseAt = 0.4f;  // trigger and grip hysteresis
// A stick press is sent as a tap of this many display frames (a few game frames), whatever
// how long it is held: Besiege drops a middle-click focus held over 0.3 s (MouseOrbit's
// maxFocusTime), and a deliberate press of a stick is often longer.
constexpr int kTapFrames = 6;
// The left stick held this long toggles arrange mode instead of resetting the camera.
constexpr double kLongPressSeconds = 0.6;
constexpr int kNudgeFrames = 12;  // display frames the world pointer is held a pixel off: a few game frames
constexpr float kRayLength = 30.0f;                   // metres of ray when it meets no menu: into the world, to aim
constexpr float kStickAt = 0.6f;
constexpr float kStickDead = 0.2f;  // below this a thumbstick is at rest
constexpr float kDockRadius = 0.25f;  // a menu let go this close to the other controller docks to it

// A carried menu stands square to the ray that carries it, facing back along it: hold it up
// over your head and it faces down at you. Level with the world while it can be; held nearly
// straight up or down, its top is the controller's top instead (level is undefined there).
static XrQuaternionf carryFacing(V3 point, const XrPosef& aim) {
    V3 back = normalize(sub(of(aim.position), point));
    if (length(back) < 0.5f) return aim.orientation;
    V3 up = std::fabs(back.y) < 0.95f ? V3{0, 1, 0} : rotate(aim.orientation, {0, 1, 0});
    V3 x = normalize(cross(up, back));
    if (length(x) < 0.5f) return aim.orientation;
    return fromBasis(x, cross(back, x), back);
}

// A key or chord held while `down` is true, released once when it goes false.
struct HeldKeys {
    std::vector<std::string> keys;
    bool down = false;
    void set(Input* input, bool now) {
        if (now == down) return;
        down = now;
        if (!input) return;
        if (now)
            for (const std::string& k : keys) input->key(k, true);
        else
            for (size_t i = keys.size(); i-- > 0;) input->key(keys[i], false);
    }
};

// Keys or a mouse button pressed for kTapFrames display frames, then let go.
struct Tap {
    std::vector<std::string> keys;
    int button = 0;  // a mouse button instead of keys
    int left = 0;    // display frames until released; 0: up
    void start(Input* input) {
        if (left > 0 || !input) return;
        left = kTapFrames;
        if (button) input->button(button, true);
        for (const std::string& k : keys) input->key(k, true);
    }
    void step(Input* input) {
        if (left <= 0 || --left > 0 || !input) return;
        if (button) input->button(button, false);
        for (size_t i = keys.size(); i-- > 0;) input->key(keys[i], false);
    }
    void release(Input* input) {
        if (left <= 0) return;
        left = 1;
        step(input);
    }
};

struct Hit {
    int pane = -1;
    float t = 0;       // distance along the ray
    float lx = 0, ly = 0;  // pane-local metres, x right, y up (a cylinder: along the arc)
    int slot = -1;     // groups: the button hit
    float px = 0, py = 0;  // groups: the texture pixel hit
    V3 point{0, 0, 0};
};

// A menu held by the trigger in arrange mode.
struct Grab {
    std::string name;
    float t = 0;
    float lx = 0, ly = 0;
    float startDist = 0;  // a resize corner: its distance from the menu's centre when grabbed
};

// A menu's move bar or resize corner, shown under it while it is pointed at: "@move:Name".
bool isHandle(const PaneTarget& p) { return p.handle && !p.name.empty() && p.name[0] == '@'; }
std::string handleMenu(const std::string& name) {
    size_t colon = name.find(':');
    return colon == std::string::npos ? name : name.substr(colon + 1);
}

}  // namespace

struct Controllers::Impl {
    XrInstance instance = XR_NULL_HANDLE;
    XrSession session = XR_NULL_HANDLE;
    Input* input = nullptr;
    bool ready = false;

    XrActionSet set = XR_NULL_HANDLE;
    XrAction aim = XR_NULL_HANDLE, gripPose = XR_NULL_HANDLE, trigger = XR_NULL_HANDLE, squeeze = XR_NULL_HANDLE, stick = XR_NULL_HANDLE,
             primary = XR_NULL_HANDLE, secondary = XR_NULL_HANDLE, arrangeToggle = XR_NULL_HANDLE;
    XrPath hand[2] = {XR_NULL_PATH, XR_NULL_PATH};
    XrSpace aimSpace[2] = {XR_NULL_HANDLE, XR_NULL_HANDLE};
    XrSpace gripSpace[2] = {XR_NULL_HANDLE, XR_NULL_HANDLE};
    XrPosef head{{0, 0, 0, 1}, {0, 0, 0}};  // the latest head pose update() was given
    bool haveHead = false;

    bool triggerDown[2] = {false, false}, squeezeDown[2] = {false, false};
    Tap middleTap;            // right stick click: Besiege's middle click (centre the camera there)
    Tap resetTap;             // left stick click: F1, Besiege's camera reset
    bool leftStickWas = false, rightStickWas = false, longPressDone = false;
    std::chrono::steady_clock::time_point leftStickSince;
    bool primaryWas[2] = {false, false};
    bool handleTriggerWas[2] = {false, false};
    // The time knob (left grip off any menu): turned this far since it was taken, radians,
    // clockwise as the player sees it; the last orientation it was measured from.
    bool knob = false, knobGripWas = false;
    float knobTurn = 0;
    XrQuaternionf knobLast{0, 0, 0, 1};
    int pointingHand = -1;
    int lastX = -1, lastY = -1;
    // Frames left to hold the world pointer one pixel off its pixel. uGUI's input module looks at
    // the pointer again only when the mouse moves, and Unity raises no motion for a move to where
    // the pointer already is: after a scene load the pointer pixel was where it had been on the
    // title, and the module kept the old scene's "over a uGUI object", for which Besiege refuses
    // every level's hover (UIMask.InsideMask) until the ray crossed a menu and came back.
    int nudge = 0;
    HeldKeys buttonKeys[2][2];  // [hand][primary, secondary]
    HeldKeys arrangeKeys;       // left stick held: Alt+A, the mod's arrange toggle
    HeldKeys deleteKeys{{"Delete"}, false};  // right grip pointing into the world: Besiege's delete
    int wheelHold = 0;
    Grab grab[2];

    void destroy() {
        for (XrSpace& s : aimSpace) {
            if (s != XR_NULL_HANDLE) xrDestroySpace(s);
            s = XR_NULL_HANDLE;
        }
        for (XrSpace& s : gripSpace) {
            if (s != XR_NULL_HANDLE) xrDestroySpace(s);
            s = XR_NULL_HANDLE;
        }
        if (set != XR_NULL_HANDLE) xrDestroyActionSet(set);
        set = XR_NULL_HANDLE;
        ready = false;
    }

    XrPath path(const std::string& s) {
        XrPath p = XR_NULL_PATH;
        xrStringToPath(instance, s.c_str(), &p);
        return p;
    }

    XrAction makeAction(const char* name, const char* label, XrActionType type) {
        XrActionCreateInfo ci{XR_TYPE_ACTION_CREATE_INFO};
        strncpy(ci.actionName, name, XR_MAX_ACTION_NAME_SIZE - 1);
        strncpy(ci.localizedActionName, label, XR_MAX_LOCALIZED_ACTION_NAME_SIZE - 1);
        ci.actionType = type;
        ci.countSubactionPaths = 2;
        ci.subactionPaths = hand;
        XrAction action = XR_NULL_HANDLE;
        if (XR_FAILED(xrCreateAction(set, &ci, &action))) fprintf(stderr, "[vr] cannot create action %s\n", name);
        return action;
    }

    // `left`/`right` name each action's input path per hand (null: that hand lacks it).
    struct Binding {
        XrAction action;
        const char* left;
        const char* right;
    };

    // Suggestions a runtime does not know are refused one profile at a time, which is fine.
    void suggest(const char* profile, const std::vector<Binding>& list) {
        std::vector<XrActionSuggestedBinding> bindings;
        for (const Binding& b : list) {
            if (b.left) bindings.push_back({b.action, path(std::string("/user/hand/left/") + b.left)});
            if (b.right) bindings.push_back({b.action, path(std::string("/user/hand/right/") + b.right)});
        }
        XrInteractionProfileSuggestedBinding sb{XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING};
        sb.interactionProfile = path(profile);
        sb.countSuggestedBindings = uint32_t(bindings.size());
        sb.suggestedBindings = bindings.data();
        if (XR_FAILED(xrSuggestInteractionProfileBindings(instance, &sb)))
            fprintf(stderr, "[vr] runtime refused bindings for %s\n", profile);
    }

    float getFloat(XrAction action, int h) {
        XrActionStateGetInfo gi{XR_TYPE_ACTION_STATE_GET_INFO};
        gi.action = action;
        gi.subactionPath = hand[h];
        XrActionStateFloat state{XR_TYPE_ACTION_STATE_FLOAT};
        if (XR_FAILED(xrGetActionStateFloat(session, &gi, &state)) || !state.isActive) return 0;
        return state.currentState;
    }

    bool getBool(XrAction action, int h) {
        XrActionStateGetInfo gi{XR_TYPE_ACTION_STATE_GET_INFO};
        gi.action = action;
        gi.subactionPath = hand[h];
        XrActionStateBoolean state{XR_TYPE_ACTION_STATE_BOOLEAN};
        if (XR_FAILED(xrGetActionStateBoolean(session, &gi, &state)) || !state.isActive) return false;
        return state.currentState;
    }

    XrVector2f getStick(int h) {
        XrActionStateGetInfo gi{XR_TYPE_ACTION_STATE_GET_INFO};
        gi.action = stick;
        gi.subactionPath = hand[h];
        XrActionStateVector2f state{XR_TYPE_ACTION_STATE_VECTOR2F};
        if (XR_FAILED(xrGetActionStateVector2f(session, &gi, &state)) || !state.isActive) return {0, 0};
        return state.currentState;
    }

    void setButton(bool& down, int button, bool now) {
        if (down == now) return;
        down = now;
        if (input) input->button(button, now);
    }

    void releaseAll() {
        for (int h = 0; h < 2; h++) {
            setButton(triggerDown[h], 1, false);
            setButton(squeezeDown[h], 3, false);
            for (HeldKeys& k : buttonKeys[h]) k.set(input, false);
            grab[h] = Grab{};
        }
        arrangeKeys.set(input, false);
        deleteKeys.set(input, false);
        middleTap.release(input);
        resetTap.release(input);
        leftStickWas = rightStickWas = longPressDone = false;
        pointingHand = -1;
        nudge = kNudgeFrames;
    }

    bool barHeld(int h) const { return !grab[h].name.empty() && grab[h].name[0] == '#'; }

    bool locateAim(int h, XrTime time, XrSpace space, XrPosef& pose) { return locate(aimSpace[h], h, time, space, pose); }

    // A controller the runtime only turns (Monado's WMR controllers: an IMU, no position)
    // gets a position from a simple arm: a shoulder below and beside the head, turned with
    // the head's heading, and a forearm along the controller. Without this it sits wherever
    // the runtime parks it -- Monado puts it 1.2 m above the tracking origin.
    void armModel(int h, XrPosef& pose) const {
        V3 forward = rotate(head.orientation, {0, 0, -1});
        forward.y = 0;
        forward = length(forward) < 1e-3f ? V3{0, 0, -1} : normalize(forward);
        V3 right = cross(forward, {0, 1, 0});
        float side = h == kLeft ? -1.0f : 1.0f;
        V3 shoulder = add(add(of(head.position), mul(right, 0.2f * side)), {0, -0.5f, 0});
        pose.position = xr(add(shoulder, rotate(pose.orientation, {0, 0, -0.35f})));
    }

    bool locate(XrSpace actionSpace, int h, XrTime time, XrSpace space, XrPosef& pose) {
        if (actionSpace == XR_NULL_HANDLE) return false;
        XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
        if (XR_FAILED(xrLocateSpace(actionSpace, space, time, &loc))) return false;
        if (!(loc.locationFlags & XR_SPACE_LOCATION_ORIENTATION_VALID_BIT)) return false;
        pose = loc.pose;
        if (loc.locationFlags & XR_SPACE_LOCATION_POSITION_TRACKED_BIT) return true;
        if (!haveHead) return (loc.locationFlags & XR_SPACE_LOCATION_POSITION_VALID_BIT) != 0;
        armModel(h, pose);
        return true;
    }

    // The nearest menu the ray meets.
    static Hit hitTest(const XrPosef& aimPose, const std::vector<PaneTarget>& panes) {
        Hit best;
        V3 origin = of(aimPose.position);
        V3 dir = rotate(aimPose.orientation, {0, 0, -1});
        for (size_t i = 0; i < panes.size(); i++) {
            const PaneTarget& p = panes[i];
            if (p.noHit) continue;
            float t = 0, lx = 0, ly = 0;
            {
                V3 centre = of(p.pose.position);
                V3 normal = rotate(p.pose.orientation, {0, 0, 1});
                float facingRay = dot(dir, normal);
                if (facingRay > -1e-4f) continue;  // from behind, or edge-on
                t = dot(sub(centre, origin), normal) / facingRay;
                if (t <= 0) continue;
                V3 local = rotate(conjugate(p.pose.orientation), sub(add(origin, mul(dir, t)), centre));
                if (std::fabs(local.x) > p.width / 2 || std::fabs(local.y) > p.height / 2) continue;
                lx = local.x;
                ly = local.y;
            }
            if (t <= 0 || (best.pane >= 0 && t >= best.t)) continue;
            int slot = -1;
            float px = 0, py = 0;
            if (!p.slots.empty()) {  // a group: only a button counts, not the gap between
                px = (lx / p.width + 0.5f) * float(p.texW);
                py = (0.5f - ly / p.height) * float(p.texH);
                slot = slotAt(p.slots, px, py);
                if (slot < 0) continue;
            }
            best.pane = int(i);
            best.t = t;
            best.lx = lx;
            best.ly = ly;
            best.slot = slot;
            best.px = px;
            best.py = py;
            best.point = add(origin, mul(dir, t));
        }
        return best;
    }
};

XrPosef paneSurfacePose(const PaneTarget& p, float lx, float ly, float lift) {
    XrPosef out = p.pose;
    out.position = xr(add(of(p.pose.position), rotate(p.pose.orientation, {lx, ly, lift})));
    return out;
}

Controllers::Controllers() : impl_(new Impl) {}
Controllers::~Controllers() = default;

void Controllers::shutdown() { impl_->destroy(); }

const std::vector<std::string>& Controllers::profileExtensions() {
    static const std::vector<std::string> list = {
        "XR_EXT_hp_mixed_reality_controller", "XR_HTC_vive_cosmos_controller_interaction",
        "XR_HTC_vive_focus3_controller_interaction", "XR_BD_controller_interaction",
        "XR_FB_touch_controller_pro", "XR_META_touch_controller_plus"};
    return list;
}

bool Controllers::init(XrInstance instance, XrSession session, Input* input, const std::vector<std::string>& enabled) {
    Impl& m = *impl_;
    m.instance = instance;
    m.session = session;
    m.input = input;

    XrActionSetCreateInfo si{XR_TYPE_ACTION_SET_CREATE_INFO};
    strncpy(si.actionSetName, "besiege", XR_MAX_ACTION_SET_NAME_SIZE - 1);
    strncpy(si.localizedActionSetName, "Besiege", XR_MAX_LOCALIZED_ACTION_SET_NAME_SIZE - 1);
    if (XR_FAILED(xrCreateActionSet(instance, &si, &m.set))) return false;
    m.hand[kLeft] = m.path("/user/hand/left");
    m.hand[kRight] = m.path("/user/hand/right");

    m.aim = m.makeAction("aim", "Point", XR_ACTION_TYPE_POSE_INPUT);
    m.gripPose = m.makeAction("grip", "Hold", XR_ACTION_TYPE_POSE_INPUT);
    m.trigger = m.makeAction("click", "Left click / grab menu", XR_ACTION_TYPE_FLOAT_INPUT);
    m.squeeze = m.makeAction("right_click", "Right click", XR_ACTION_TYPE_FLOAT_INPUT);
    m.stick = m.makeAction("move", "Move camera", XR_ACTION_TYPE_VECTOR2F_INPUT);
    m.primary = m.makeAction("primary", "Primary button / pin menu", XR_ACTION_TYPE_BOOLEAN_INPUT);
    m.secondary = m.makeAction("secondary", "Secondary button", XR_ACTION_TYPE_BOOLEAN_INPUT);
    // Stick clicks. Left: Besiege's camera reset, held: arrange menus; right: a middle click
    // (centre the camera on what it points at). The action keeps its old name, "arrange", so
    // bindings players saved in SteamVR still find it.
    m.arrangeToggle = m.makeAction("arrange", "Stick click (left: reset camera, hold: arrange menus; right: centre camera)", XR_ACTION_TYPE_BOOLEAN_INPUT);

    const char* aimPose = "input/aim/pose";
    const char* gripPose = "input/grip/pose";
    m.suggest("/interaction_profiles/khr/simple_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose},
               {m.trigger, "input/select/click", "input/select/click"},
               {m.secondary, "input/menu/click", "input/menu/click"}});
    m.suggest("/interaction_profiles/valve/index_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/value", "input/squeeze/value"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.primary, "input/a/click", "input/a/click"},
               {m.secondary, "input/b/click", "input/b/click"},
               {m.arrangeToggle, "input/thumbstick/click", "input/thumbstick/click"}});
    // Controllers with X/Y on the left and A/B on the right, a thumbstick, trigger and grip: the
    // same layout, under each maker's profile. `squeeze` is value or click, as the grip reports.
    // A profile behind an extension the instance lacks is left out. SteamVR remaps whatever the
    // player holds onto one of these, and its binding screen can change any of it.
    auto has = [&](const char* ext) { return ext == nullptr || std::find(enabled.begin(), enabled.end(), ext) != enabled.end(); };
    auto abxy = [&](const char* profile, const char* ext, const char* squeeze) {
        if (!has(ext)) return;
        m.suggest(profile, {{m.aim, aimPose, aimPose},
                            {m.gripPose, gripPose, gripPose},
                            {m.trigger, "input/trigger/value", "input/trigger/value"},
                            {m.squeeze, squeeze, squeeze},
                            {m.stick, "input/thumbstick", "input/thumbstick"},
                            {m.primary, "input/x/click", "input/a/click"},
                            {m.secondary, "input/y/click", "input/b/click"},
                            {m.arrangeToggle, "input/thumbstick/click", "input/thumbstick/click"}});
    };
    abxy("/interaction_profiles/oculus/touch_controller", nullptr, "input/squeeze/value");
    abxy("/interaction_profiles/hp/mixed_reality_controller", "XR_EXT_hp_mixed_reality_controller", "input/squeeze/value");
    abxy("/interaction_profiles/htc/vive_cosmos_controller", "XR_HTC_vive_cosmos_controller_interaction", "input/squeeze/click");
    abxy("/interaction_profiles/htc/vive_focus3_controller", "XR_HTC_vive_focus3_controller_interaction", "input/squeeze/value");
    abxy("/interaction_profiles/bytedance/pico4_controller", "XR_BD_controller_interaction", "input/squeeze/value");
    abxy("/interaction_profiles/facebook/touch_controller_pro", "XR_FB_touch_controller_pro", "input/squeeze/value");
    abxy("/interaction_profiles/meta/touch_controller_plus", "XR_META_touch_controller_plus", "input/squeeze/value");
    m.suggest("/interaction_profiles/htc/vive_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/click", "input/squeeze/click"},
               {m.stick, "input/trackpad", "input/trackpad"},
               {m.secondary, "input/menu/click", "input/menu/click"},
               {m.arrangeToggle, "input/trackpad/click", "input/trackpad/click"}});
    m.suggest("/interaction_profiles/microsoft/motion_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/click", "input/squeeze/click"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.secondary, "input/menu/click", "input/menu/click"},
               {m.arrangeToggle, "input/thumbstick/click", "input/thumbstick/click"}});

    for (int h = 0; h < 2; h++) {
        XrActionSpaceCreateInfo ci{XR_TYPE_ACTION_SPACE_CREATE_INFO};
        ci.action = m.aim;
        ci.subactionPath = m.hand[h];
        ci.poseInActionSpace.orientation.w = 1;
        xrCreateActionSpace(session, &ci, &m.aimSpace[h]);
        ci.action = m.gripPose;
        xrCreateActionSpace(session, &ci, &m.gripSpace[h]);
    }
    XrSessionActionSetsAttachInfo ai{XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO};
    ai.countActionSets = 1;
    ai.actionSets = &m.set;
    if (XR_FAILED(xrAttachSessionActionSets(session, &ai))) {
        fprintf(stderr, "[vr] cannot attach controller actions\n");
        m.destroy();
        return false;
    }

    // Left stick walks (the mod, ControllerResult::walk); buttons: right A = simulate, right B = close,
    // left X = recentre, left Y = follow/table, left stick click = reset the camera (F1), held =
    // arrange menus, right stick sideways = orbit the camera, right stick click = middle click.
    m.buttonKeys[kRight][0].keys = {"space"};
    m.buttonKeys[kRight][1].keys = {"Escape"};
    m.buttonKeys[kLeft][0].keys = {"Alt_L", "r"};
    m.buttonKeys[kLeft][1].keys = {"Alt_L", "m"};
    m.arrangeKeys.keys = {"Alt_L", "a"};
    m.resetTap.keys = {"F1"};
    m.middleTap.button = 2;

    m.ready = true;
    return true;
}

bool Controllers::aim(int hand, XrTime time, XrSpace space, XrPosef& pose) {
    return impl_->ready && hand >= 0 && hand < 2 && impl_->locateAim(hand, time, space, pose);
}

bool Controllers::grip(int hand, XrTime time, XrSpace space, XrPosef& pose) {
    return impl_->ready && hand >= 0 && hand < 2 && impl_->locate(impl_->gripSpace[hand], hand, time, space, pose);
}

void Controllers::update(XrTime time, XrSpace space, const std::vector<PaneTarget>& panes, const XrPosef& head,
                         uintptr_t window, bool focused, bool arrange, int pointerX, int pointerY,
                         ControllerResult& out) {
    Impl& m = *impl_;
    if (!m.ready) return;
    m.head = head;
    m.haveHead = true;
    if (!focused || !window) {
        m.releaseAll();
        return;
    }
    XrActiveActionSet active{m.set, XR_NULL_PATH};
    XrActionsSyncInfo sync{XR_TYPE_ACTIONS_SYNC_INFO};
    sync.countActiveActionSets = 1;
    sync.activeActionSets = &active;
    if (XR_FAILED(xrSyncActions(m.session, &sync))) return;

    XrPosef aimPose[2] = {{{0, 0, 0, 1}, {0, 0, 0}}, {{0, 0, 0, 1}, {0, 0, 0}}};
    bool located[2];
    Hit hit[2];
    for (int h = 0; h < 2; h++) {
        located[h] = m.locateAim(h, time, space, aimPose[h]);
        if (located[h]) hit[h] = Impl::hitTest(aimPose[h], panes);
        out.ray[h] = located[h];
        out.rayPose[h] = aimPose[h];
        out.rayLength[h] = located[h] && hit[h].pane >= 0 ? hit[h].t : kRayLength;
        if (hit[h].pane >= 0) out.hovered[h] = handleMenu(panes[size_t(hit[h].pane)].name);
    }

    // The time knob: the left grip pressed while the left ray is on no menu takes it, and the
    // wrist's roll about the controller's pointing axis turns it, as a knob would (the mod turns
    // Besiege's time scale). While held the left ray clicks nothing.
    {
        float g = located[kLeft] ? m.getFloat(m.squeeze, kLeft) : 0.0f;
        bool pressed = g > kPressAt;
        if (!m.knob && !arrange && pressed && !m.knobGripWas && hit[kLeft].pane < 0 && m.grab[kLeft].name.empty()) {
            m.knob = true;
            m.knobTurn = 0;
            m.knobLast = aimPose[kLeft].orientation;
        } else if (m.knob && (g < kReleaseAt || !located[kLeft] || arrange)) {
            m.knob = false;
        }
        m.knobGripWas = pressed;
        if (m.knob) {
            // Roll about the aim's -Z, the pointing axis: positive is clockwise seen from behind.
            XrQuaternionf d = multiply(conjugate(m.knobLast), aimPose[kLeft].orientation);
            float a = -2.0f * std::atan2(d.z, d.w);
            if (a > 3.14159265f) a -= 6.2831853f;
            if (a < -3.14159265f) a += 6.2831853f;
            m.knobTurn += a;
            m.knobLast = aimPose[kLeft].orientation;
            hit[kLeft] = Hit{};
            out.hovered[kLeft].clear();
            out.rayLength[kLeft] = kRayLength;
            out.knob = true;
            out.knobDegrees = m.knobTurn * 57.2957795f;
        }
    }

    // Outside arrange mode, a menu's handles: the bar under it carries it (let go next to the
    // other controller and it docks there), the corner resizes it. A hand holding one, or
    // pointing at one, does not drive the mouse.
    if (!arrange) {
        for (int h = 0; h < 2; h++) {
            Grab& g = m.grab[h];
            float trig = located[h] ? m.getFloat(m.trigger, h) : 0.0f;
            bool onHandle = hit[h].pane >= 0 && isHandle(panes[size_t(hit[h].pane)]);
            bool pressed = trig > kPressAt;
            if (g.name.empty() && pressed && !m.handleTriggerWas[h] && onHandle) {
                const PaneTarget& handle = panes[size_t(hit[h].pane)];
                std::string menu = handleMenu(handle.name);
                for (const PaneTarget& p : panes) {
                    if (p.name != menu) continue;
                    V3 point = add(of(aimPose[h].position), mul(rotate(aimPose[h].orientation, {0, 0, -1}), hit[h].t));
                    V3 local = rotate(conjugate(p.pose.orientation), sub(point, of(p.pose.position)));
                    g.name = handle.name;
                    g.t = hit[h].t;
                    g.lx = local.x;
                    g.ly = local.y;
                    g.startDist = std::max(std::sqrt(local.x * local.x + local.y * local.y), 0.01f);
                }
            }
            m.handleTriggerWas[h] = pressed;
            if (onHandle) out.litHandle[h] = panes[size_t(hit[h].pane)].name;
            if (!g.name.empty() && g.name[0] == '@') out.litHandle[h] = g.name;
            if (g.name.empty() || g.name[0] != '@') continue;
            std::string menu = handleMenu(g.name);
            bool moving = g.name.compare(0, 6, "@move:") == 0;
            V3 origin = of(aimPose[h].position);
            V3 dir = rotate(aimPose[h].orientation, {0, 0, -1});
            V3 point = add(origin, mul(dir, g.t));
            if (trig < kReleaseAt || !located[h]) {
                if (moving) {
                    int other = 1 - h, dock = -1;
                    XrPosef otherGrip;
                    if (grip(other, time, space, otherGrip) && length(sub(point, of(otherGrip.position))) < kDockRadius) dock = other;
                    out.drops.push_back({menu, dock});
                } else {
                    out.resizeEnds.push_back(menu);
                }
                g = Grab{};
            } else if (moving) {
                XrPosef pose;
                pose.orientation = carryFacing(point, aimPose[h]);
                pose.position = xr(sub(point, rotate(pose.orientation, {g.lx, g.ly, 0})));
                out.moves.push_back({menu, pose});
                XrPosef otherGrip;
                if (grip(1 - h, time, space, otherGrip) && length(sub(point, of(otherGrip.position))) < kDockRadius)
                    out.nearDocks.push_back({menu, 1 - h});
            } else {
                for (const PaneTarget& p : panes) {
                    if (p.name != menu) continue;
                    V3 local = rotate(conjugate(p.pose.orientation), sub(point, of(p.pose.position)));
                    out.resizes.push_back({menu, std::sqrt(local.x * local.x + local.y * local.y) / g.startDist});
                }
            }
            hit[h].pane = -1;  // holding a handle: this hand is not a mouse
        }
        for (int h = 0; h < 2; h++)
            if (hit[h].pane >= 0 && isHandle(panes[size_t(hit[h].pane)])) hit[h].pane = -1;
    }

    if (arrange) {
        // Grab with the trigger, carry at the grabbed distance, facing the head;
        // the primary button flips the pin of the menu pointed at.
        for (int h = 0; h < 2; h++) {
            m.setButton(m.triggerDown[h], 1, false);
            m.setButton(m.squeezeDown[h], 3, false);
            for (HeldKeys& k : m.buttonKeys[h]) k.set(m.input, false);
            if (!located[h]) continue;

            float t = m.getFloat(m.trigger, h);
            Grab& g = m.grab[h];
            bool grabbable = hit[h].pane >= 0 && (panes[size_t(hit[h].pane)].slots.empty() || panes[size_t(hit[h].pane)].handle);
            if (g.name.empty() && t > kPressAt && grabbable) {
                g.name = panes[size_t(hit[h].pane)].name;
                g.t = hit[h].t;
                g.lx = hit[h].lx;
                g.ly = hit[h].ly;
            } else if (!g.name.empty() && t < kReleaseAt) {
                // Let go: next to the other controller it docks there, anywhere else it stays.
                V3 origin = of(aimPose[h].position);
                V3 dir = rotate(aimPose[h].orientation, {0, 0, -1});
                V3 point = add(origin, mul(dir, g.t));
                XrQuaternionf face = carryFacing(point, aimPose[h]);
                V3 centre = sub(point, rotate(face, {g.lx, g.ly, 0}));
                int other = 1 - h, dock = -1;
                XrPosef otherGrip;
                if (grip(other, time, space, otherGrip) && length(sub(centre, of(otherGrip.position))) < kDockRadius)
                    dock = other;
                out.drops.push_back({g.name, dock});
                g = Grab{};
            }
            if (!g.name.empty()) {
                V3 origin = of(aimPose[h].position);
                V3 dir = rotate(aimPose[h].orientation, {0, 0, -1});
                V3 point = add(origin, mul(dir, g.t));
                XrPosef pose;
                pose.orientation = carryFacing(point, aimPose[h]);
                pose.position = xr(sub(point, rotate(pose.orientation, {g.lx, g.ly, 0})));
                out.moves.push_back({g.name, pose});
                XrPosef otherGrip;
                if (grip(1 - h, time, space, otherGrip) && length(sub(of(pose.position), of(otherGrip.position))) < kDockRadius)
                    out.nearDocks.push_back({g.name, 1 - h});
                if (m.barHeld(h)) {  // a group's grab bar: the thumbstick sizes the group
                    XrVector2f st = m.getStick(h);
                    out.adjusts.push_back({g.name, std::fabs(st.x) > kStickDead ? st.x : 0, std::fabs(st.y) > kStickDead ? st.y : 0});
                }
            }

            bool pressed = m.getBool(m.primary, h);
            if (pressed && !m.primaryWas[h] && hit[h].pane >= 0) out.toggles.push_back(panes[size_t(hit[h].pane)].name);
            m.primaryWas[h] = pressed;
        }
    } else {
        for (int h = 0; h < 2; h++) {
            if (m.grab[h].name.empty() || m.grab[h].name[0] != '@') m.grab[h] = Grab{};
            m.primaryWas[h] = false;
        }
    }

    // The hand that drives the mouse: the right one on a menu, else the left one on a
    // menu, else -- outside arrange mode -- the right (or left) hand pointing into the
    // world, through the pixel the mod aims its picking cameras through.
    int onMenu = hit[kRight].pane >= 0 ? kRight : hit[kLeft].pane >= 0 ? kLeft : -1;
    int world = -1;
    bool holding[2] = {!m.grab[0].name.empty() && m.grab[0].name[0] == '@', !m.grab[1].name.empty() && m.grab[1].name[0] == '@'};
    if (onMenu < 0 && !arrange && pointerX >= 0)
        world = located[kRight] && !holding[kRight] ? kRight : located[kLeft] && !holding[kLeft] ? kLeft : -1;
    int driving = onMenu >= 0 ? onMenu : world;
    if (driving != m.pointingHand) {
        for (int h = 0; h < 2; h++) {  // buttons held by a hand that stopped driving must not stay held
            if (h == driving) continue;
            m.setButton(m.triggerDown[h], 1, false);
            m.setButton(m.squeezeDown[h], 3, false);
        }
        m.pointingHand = driving;
        m.nudge = kNudgeFrames;
    }

    bool deleting = false;
    int x = -1, y = -1;
    if (onMenu >= 0) {
        const Hit& ht = hit[onMenu];
        const PaneTarget& p = panes[size_t(ht.pane)];
        if (ht.slot >= 0) {
            slotWindowPixel(p.slots[size_t(ht.slot)], ht.px, ht.py, x, y);
        } else {
            x = p.rect.x + int((ht.lx / p.width + 0.5f) * float(p.rect.w));
            y = p.rect.y + int((0.5f - ht.ly / p.height) * float(p.rect.h));
        }
        out.cursor = true;
        out.cursorPose = paneSurfacePose(p, ht.lx, ht.ly, 0.004f);
    } else if (world >= 0) {
        x = pointerX;
        y = pointerY;
        out.worldHand = world;
        if (m.nudge > 1) x += 1;   // off by a pixel for a few frames, then back (see nudge)
    }
    if (m.nudge > 0 && driving >= 0) m.nudge--;
    if (driving >= 0) {
        if (m.input && (x != m.lastX || y != m.lastY)) {
            m.input->moveTo(window, x, y);
            m.lastX = x;
            m.lastY = y;
        }
        if (!arrange) {
            float t = m.getFloat(m.trigger, driving);
            if (t > kPressAt) m.setButton(m.triggerDown[driving], 1, true);
            else if (t < kReleaseAt) m.setButton(m.triggerDown[driving], 1, false);
            float g = m.getFloat(m.squeeze, driving);
            if (driving == kLeft && m.knob) {
                m.setButton(m.squeezeDown[driving], 3, false);   // the grip turns the time knob
            } else if (driving == kRight && world == kRight) {
                // The right grip on the world deletes what the ray is on (Besiege's Delete key on
                // hover; held, it goes on deleting, as the key does). Elsewhere it is a right click.
                m.setButton(m.squeezeDown[driving], 3, false);
                deleting = m.deleteKeys.down ? g > kReleaseAt : g > kPressAt;
            } else if (g > kPressAt) {
                m.setButton(m.squeezeDown[driving], 3, true);
            } else if (g < kReleaseAt) {
                m.setButton(m.squeezeDown[driving], 3, false);
            }
        }
    }
    m.deleteKeys.set(m.input, deleting);

    XrVector2f left = m.getStick(kLeft);
    bool holdingBar = m.barHeld(kLeft);  // the stick then sizes a group, it does not walk
    // The mod walks the player where the head faces (Besiege's own WASD goes where the game
    // camera looks, pitch and all).
    if (!holdingBar && std::sqrt(left.x * left.x + left.y * left.y) > kStickDead) {
        out.walk = true;
        out.walkX = left.x;
        out.walkY = left.y;
    }

    // The right stick orbits the camera (the mod turns Besiege's MouseOrbit: sideways round,
    // up and down over what it orbits); its click is a middle click where the ray points, which
    // in Besiege centres the camera on the block or object under it. Both axes go to the mod as
    // they are: on the title they turn the planet and its worlds. Up and down is the mouse wheel
    // only with a ray on a menu, to scroll its list; in the world the wheel zoomed the camera.
    XrVector2f right = m.getStick(kRight);
    if (!m.barHeld(kRight) && (std::fabs(right.x) > kStickDead || std::fabs(right.y) > kStickDead)) {
        out.orbit = true;
        out.orbitX = right.x;
        out.orbitY = right.y;
    }
    const bool rightStick = m.getBool(m.arrangeToggle, kRight);
    if (!arrange && rightStick && !m.rightStickWas) m.middleTap.start(m.input);
    m.rightStickWas = rightStick;
    m.middleTap.step(m.input);
    if (std::fabs(right.y) > kStickAt && !m.barHeld(kRight) && onMenu >= 0) {
        if (m.input && m.wheelHold % 6 == 0) m.input->wheel(right.y > 0 ? 1 : -1);
        m.wheelHold++;
    } else {
        m.wheelHold = 0;
    }

    if (!arrange) {
        for (int h = 0; h < 2; h++) {
            m.buttonKeys[h][0].set(m.input, m.getBool(m.primary, h));
            m.buttonKeys[h][1].set(m.input, m.getBool(m.secondary, h));
        }
    }
    // Left stick: a tap resets Besiege's camera when let go; held kLongPressSeconds it toggles
    // arrange mode at once (Alt+A, held until the stick is let go), so it can be left again.
    const bool leftStick = m.getBool(m.arrangeToggle, kLeft);
    const auto now = std::chrono::steady_clock::now();
    if (leftStick && !m.leftStickWas) {
        m.leftStickSince = now;
        m.longPressDone = arrange;  // in arrange mode any press leaves it, as it always did
        if (arrange) m.arrangeKeys.set(m.input, true);
    }
    if (leftStick && !m.longPressDone && std::chrono::duration<double>(now - m.leftStickSince).count() >= kLongPressSeconds) {
        m.longPressDone = true;
        m.arrangeKeys.set(m.input, true);
    }
    if (!leftStick && m.leftStickWas) {
        if (m.longPressDone) m.arrangeKeys.set(m.input, false);
        else m.resetTap.start(m.input);
        m.longPressDone = false;
    }
    m.leftStickWas = leftStick;
    m.resetTap.step(m.input);
}

}  // namespace bvr
