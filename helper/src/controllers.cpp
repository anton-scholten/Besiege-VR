#include "controllers.h"

#include <cmath>
#include <cstdio>
#include <cstring>
#include <string>
#include <utility>
#include <vector>

namespace bvr {

namespace {

constexpr int kLeft = 0, kRight = 1;
constexpr float kPressAt = 0.7f, kReleaseAt = 0.4f;  // trigger and grip hysteresis
constexpr float kStickAt = 0.6f;

struct V3 {
    float x, y, z;
};
V3 add(V3 a, V3 b) { return {a.x + b.x, a.y + b.y, a.z + b.z}; }
V3 sub(V3 a, V3 b) { return {a.x - b.x, a.y - b.y, a.z - b.z}; }
V3 mul(V3 a, float s) { return {a.x * s, a.y * s, a.z * s}; }
float dot(V3 a, V3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
V3 cross(V3 a, V3 b) { return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x}; }
V3 of(const XrVector3f& v) { return {v.x, v.y, v.z}; }

V3 rotate(const XrQuaternionf& q, V3 v) {
    V3 u{q.x, q.y, q.z};
    V3 t = mul(cross(u, v), 2.0f);
    return add(add(v, mul(t, q.w)), cross(u, t));
}

XrQuaternionf conjugate(const XrQuaternionf& q) { return {-q.x, -q.y, -q.z, q.w}; }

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

}  // namespace

struct Controllers::Impl {
    XrInstance instance = XR_NULL_HANDLE;
    XrSession session = XR_NULL_HANDLE;
    Input* input = nullptr;
    bool ready = false;

    XrActionSet set = XR_NULL_HANDLE;
    XrAction aim = XR_NULL_HANDLE, trigger = XR_NULL_HANDLE, squeeze = XR_NULL_HANDLE, stick = XR_NULL_HANDLE,
             primary = XR_NULL_HANDLE, secondary = XR_NULL_HANDLE;
    XrPath hand[2] = {XR_NULL_PATH, XR_NULL_PATH};
    XrSpace aimSpace[2] = {XR_NULL_HANDLE, XR_NULL_HANDLE};

    bool triggerDown[2] = {false, false}, squeezeDown[2] = {false, false};
    int pointingHand = -1;
    int lastX = -1, lastY = -1;
    HeldKeys moveKeys[4];       // left stick: w a s d
    HeldKeys buttonKeys[2][2];  // [hand][primary, secondary]
    int wheelHold = 0;

    XrPosef cursorPose{{0, 0, 0, 1}, {0, 0, 0}};
    bool cursorVisible = false;

    void destroy() {
        for (XrSpace& s : aimSpace) {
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
        if (XR_FAILED(xrCreateAction(set, &ci, &action))) fprintf(stderr, "[helper] cannot create action %s\n", name);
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
            fprintf(stderr, "[helper] runtime refused bindings for %s\n", profile);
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
        }
        for (HeldKeys& k : moveKeys) k.set(input, false);
        cursorVisible = false;
        pointingHand = -1;
    }

    // Where the hand's aim ray meets the panel, in panel-local metres (x right, y up).
    bool hitPanel(int h, XrTime time, XrSpace space, const PanelPlacement& panel, float& lx, float& ly, V3& point) {
        XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
        if (XR_FAILED(xrLocateSpace(aimSpace[h], space, time, &loc))) return false;
        const XrSpaceLocationFlags need = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
        if ((loc.locationFlags & need) != need) return false;
        V3 origin = of(loc.pose.position);
        V3 dir = rotate(loc.pose.orientation, {0, 0, -1});
        V3 centre = of(panel.pose.position);
        V3 normal = rotate(panel.pose.orientation, {0, 0, 1});
        float facing = dot(dir, normal);
        if (facing > -1e-4f) return false;  // pointing away, or edge-on
        float t = dot(sub(centre, origin), normal) / facing;
        if (t <= 0) return false;
        point = add(origin, mul(dir, t));
        V3 local = rotate(conjugate(panel.pose.orientation), sub(point, centre));
        lx = local.x;
        ly = local.y;
        return std::fabs(lx) <= panel.width / 2 && std::fabs(ly) <= panel.height / 2;
    }
};

Controllers::Controllers() : impl_(new Impl) {}
Controllers::~Controllers() = default;

void Controllers::shutdown() { impl_->destroy(); }

bool Controllers::init(XrInstance instance, XrSession session, Input* input) {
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
    m.trigger = m.makeAction("click", "Left click", XR_ACTION_TYPE_FLOAT_INPUT);
    m.squeeze = m.makeAction("right_click", "Right click", XR_ACTION_TYPE_FLOAT_INPUT);
    m.stick = m.makeAction("move", "Move camera", XR_ACTION_TYPE_VECTOR2F_INPUT);
    m.primary = m.makeAction("primary", "Primary button", XR_ACTION_TYPE_BOOLEAN_INPUT);
    m.secondary = m.makeAction("secondary", "Secondary button", XR_ACTION_TYPE_BOOLEAN_INPUT);

    const char* aimPose = "input/aim/pose";
    m.suggest("/interaction_profiles/khr/simple_controller",
              {{m.aim, aimPose, aimPose},
               {m.trigger, "input/select/click", "input/select/click"},
               {m.secondary, "input/menu/click", "input/menu/click"}});
    m.suggest("/interaction_profiles/valve/index_controller",
              {{m.aim, aimPose, aimPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/value", "input/squeeze/value"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.primary, "input/a/click", "input/a/click"},
               {m.secondary, "input/b/click", "input/b/click"}});
    m.suggest("/interaction_profiles/oculus/touch_controller",
              {{m.aim, aimPose, aimPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/value", "input/squeeze/value"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.primary, "input/x/click", "input/a/click"},
               {m.secondary, "input/y/click", "input/b/click"}});
    m.suggest("/interaction_profiles/htc/vive_controller",
              {{m.aim, aimPose, aimPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/click", "input/squeeze/click"},
               {m.stick, "input/trackpad", "input/trackpad"},
               {m.secondary, "input/menu/click", "input/menu/click"}});
    m.suggest("/interaction_profiles/microsoft/motion_controller",
              {{m.aim, aimPose, aimPose},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/click", "input/squeeze/click"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.secondary, "input/menu/click", "input/menu/click"}});

    for (int h = 0; h < 2; h++) {
        XrActionSpaceCreateInfo ci{XR_TYPE_ACTION_SPACE_CREATE_INFO};
        ci.action = m.aim;
        ci.subactionPath = m.hand[h];
        ci.poseInActionSpace.orientation.w = 1;
        xrCreateActionSpace(session, &ci, &m.aimSpace[h]);
    }
    XrSessionActionSetsAttachInfo ai{XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO};
    ai.countActionSets = 1;
    ai.actionSets = &m.set;
    if (XR_FAILED(xrAttachSessionActionSets(session, &ai))) {
        fprintf(stderr, "[helper] cannot attach controller actions\n");
        m.destroy();
        return false;
    }

    // Left stick walks the camera; buttons: right A = simulate, right B = close,
    // left X = recentre, left Y = follow/table.
    const char* move[4] = {"w", "a", "s", "d"};
    for (int i = 0; i < 4; i++) m.moveKeys[i].keys = {move[i]};
    m.buttonKeys[kRight][0].keys = {"space"};
    m.buttonKeys[kRight][1].keys = {"Escape"};
    m.buttonKeys[kLeft][0].keys = {"Alt_L", "r"};
    m.buttonKeys[kLeft][1].keys = {"Alt_L", "m"};

    m.ready = true;
    return true;
}

void Controllers::update(XrTime time, XrSpace space, const PanelPlacement& panel, uintptr_t window, bool focused) {
    Impl& m = *impl_;
    if (!m.ready) return;
    if (!focused || !window) {
        m.releaseAll();
        return;
    }
    XrActiveActionSet active{m.set, XR_NULL_PATH};
    XrActionsSyncInfo sync{XR_TYPE_ACTIONS_SYNC_INFO};
    sync.countActiveActionSets = 1;
    sync.activeActionSets = &active;
    if (XR_FAILED(xrSyncActions(m.session, &sync))) return;

    // Pointer: the right hand when it is on the panel, else the left.
    int pointing = -1;
    float lx = 0, ly = 0;
    V3 point{0, 0, 0};
    if (panel.valid) {
        for (int h : {kRight, kLeft}) {
            if (m.hitPanel(h, time, space, panel, lx, ly, point)) {
                pointing = h;
                break;
            }
        }
    }
    if (pointing != m.pointingHand) {
        // Buttons held by a hand that left the panel must not stay held.
        for (int h = 0; h < 2; h++) {
            if (h == pointing) continue;
            m.setButton(m.triggerDown[h], 1, false);
            m.setButton(m.squeezeDown[h], 3, false);
        }
        m.pointingHand = pointing;
    }

    m.cursorVisible = pointing >= 0;
    if (pointing >= 0) {
        int x = panel.rect.x + int((lx / panel.width + 0.5f) * float(panel.rect.w));
        int y = panel.rect.y + int((0.5f - ly / panel.height) * float(panel.rect.h));
        if (m.input && (x != m.lastX || y != m.lastY)) {
            m.input->moveTo(window, x, y);
            m.lastX = x;
            m.lastY = y;
        }
        V3 normal = rotate(panel.pose.orientation, {0, 0, 1});
        V3 p = add(point, mul(normal, 0.004f));
        m.cursorPose.orientation = panel.pose.orientation;
        m.cursorPose.position = {p.x, p.y, p.z};

        float t = m.getFloat(m.trigger, pointing);
        if (t > kPressAt) m.setButton(m.triggerDown[pointing], 1, true);
        else if (t < kReleaseAt) m.setButton(m.triggerDown[pointing], 1, false);
        float g = m.getFloat(m.squeeze, pointing);
        if (g > kPressAt) m.setButton(m.squeezeDown[pointing], 3, true);
        else if (g < kReleaseAt) m.setButton(m.squeezeDown[pointing], 3, false);
    }

    XrVector2f left = m.getStick(kLeft);
    m.moveKeys[0].set(m.input, left.y > kStickAt);
    m.moveKeys[1].set(m.input, left.x < -kStickAt);
    m.moveKeys[2].set(m.input, left.y < -kStickAt);
    m.moveKeys[3].set(m.input, left.x > kStickAt);

    // Right stick up/down zooms, a notch every few frames while held.
    XrVector2f right = m.getStick(kRight);
    if (std::fabs(right.y) > kStickAt) {
        if (m.input && m.wheelHold % 6 == 0) m.input->wheel(right.y > 0 ? 1 : -1);
        m.wheelHold++;
    } else {
        m.wheelHold = 0;
    }

    for (int h = 0; h < 2; h++) {
        m.buttonKeys[h][0].set(m.input, m.getBool(m.primary, h));
        m.buttonKeys[h][1].set(m.input, m.getBool(m.secondary, h));
    }
}

bool Controllers::cursor(XrPosef& pose) const {
    if (!impl_->ready || !impl_->cursorVisible) return false;
    pose = impl_->cursorPose;
    return true;
}

}  // namespace bvr
