#include <algorithm>
#include <map>
#include <fstream>
#include "steamvr.h"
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
constexpr uint32_t kTestRightStick = 1024;  // BESIEGEVR_TEST_KEYS: the right stick pressed
constexpr float kRecenterSeconds = 1.5f;  // the right stick held this long resets the camera (F1)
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

// A Besiege key (kKey* in common.h) held while `down` is true, let go once when it goes false.
// Not sent through the X server: keys there went to whichever window had the keyboard focus,
// which was often not the game's (A and B did nothing). The bit goes to the mod, which presses
// the key inside the game.
struct HeldKeys {
    uint32_t bit = 0;
    uint32_t* keys = nullptr;
    bool down = false;
    void set(Input*, bool now) {
        if (now == down) return;
        down = now;
        if (!keys || !bit) return;
        if (now) *keys |= bit;
        else *keys &= ~bit;
    }
};

// A Besiege key or a mouse button pressed for kTapFrames display frames, then let go.
struct Tap {
    uint32_t bit = 0;
    uint32_t* keys = nullptr;
    int button = 0;  // a mouse button instead of a key
    int left = 0;    // display frames until released; 0: up
    void start(Input* input) {
        if (left > 0) return;
        left = kTapFrames;
        if (button && input) input->button(button, true);
        if (keys && bit) *keys |= bit;
    }
    void step(Input* input) {
        if (left <= 0 || --left > 0) return;
        if (button && input) input->button(button, false);
        if (keys && bit) *keys &= ~bit;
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

// A menu's handle held by the trigger: "@move:Name" or "@size:Name".
struct Grab {
    std::string name;
    float t = 0;
    float lx = 0, ly = 0;
    float startDist = 0;  // a resize corner: its distance from the menu's centre when grabbed
};

// A menu's move bar, pin button or resize corner, under it: "@move:Name", "@pin:Name", "@size:Name".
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
    uint8_t bound[28] = {};
    bool boundKnown = false;
    std::chrono::steady_clock::time_point boundAsked{};

    XrActionSet set = XR_NULL_HANDLE;
    XrAction aim = XR_NULL_HANDLE, gripPose = XR_NULL_HANDLE, trigger = XR_NULL_HANDLE, squeeze = XR_NULL_HANDLE, stick = XR_NULL_HANDLE,
             simulate = XR_NULL_HANDLE, close = XR_NULL_HANDLE, rotateAction = XR_NULL_HANDLE, stickClick = XR_NULL_HANDLE;
    XrPath hand[2] = {XR_NULL_PATH, XR_NULL_PATH};
    // Each button whose two hands do different jobs is two actions, one a hand, so SteamVR's binding
    // screen writes each hand's own name by it (one action for both hands named B and Y alike). The
    // members above are the right hand's; this gives the left hand's. Shared actions map to nothing.
    std::map<XrAction, XrAction> lefts;
    std::map<XrAction, int> onlyHand;   // actions of one hand only (`makeOnly`)
    int pointing = 1;                   // the pointing hand when the actions were made (kRight unless left-handed)
    XrAction forHand(XrAction action, int h) const {
        if (h != 0) return action;   // kLeft is 0
        std::map<XrAction, XrAction>::const_iterator it = lefts.find(action);
        return it == lefts.end() ? action : it->second;
    }
    XrSpace aimSpace[2] = {XR_NULL_HANDLE, XR_NULL_HANDLE};
    XrSpace gripSpace[2] = {XR_NULL_HANDLE, XR_NULL_HANDLE};
    XrPosef head{{0, 0, 0, 1}, {0, 0, 0}};  // the latest head pose update() was given
    bool haveHead = false;

    bool triggerDown[2] = {false, false}, squeezeDown[2] = {false, false};
    Tap middleTap;            // right stick click: Besiege's middle click (centre the camera there)
    Tap resetTap;             // left stick click: F1, Besiege's camera reset
    bool leftStickWas = false, rightStickWas = false;
    bool leftHandedWas = false;
    bool handleTriggerWas[2] = {false, false};
    // The time knob (left grip off any menu): turned this far since it was taken, radians,
    // clockwise as the player sees it; the last orientation it was measured from.
    bool knob = false, knobGripWas = false;
    float knobTurn = 0;
    XrQuaternionf knobLast{0, 0, 0, 1};
    int pointingHand = -1;
    int wheelHold = 0;
    HeldKeys shiftKey;          // Besiege's Shift; no longer pressed (the left trigger held it)
    // Right stick held: a middle click at once, F1 (reset the camera) after kRecenterSeconds; the
    // mod shows a countdown dial from kRecenterShowSeconds (ControllerResult::recenterSeconds).
    std::chrono::steady_clock::time_point rightStickSince;
    bool recenterDone = false;

    // BESIEGEVR_TEST_KEYS="bits@seconds[~hold];...": holds those key bits (kKey*) for half a second
    // (or `hold` seconds) that many seconds after the controllers started, for a test without
    // controller buttons. Bit 1024 is the right stick pressed instead (kTestRightStick).
    std::chrono::steady_clock::time_point started = std::chrono::steady_clock::now();
    struct TestPress {
        uint32_t bits;
        double at, hold;
    };
    std::vector<TestPress> testPresses;
    bool testParsed = false;
    uint32_t testKeys() {
        if (!testParsed) {
            testParsed = true;
            const char* e = getenv("BESIEGEVR_TEST_KEYS");
            for (const char* q = e; q && *q;) {
                unsigned bits = 0;
                double at = 0, hold = 0.5;
                if (sscanf(q, "%u@%lf~%lf", &bits, &at, &hold) >= 2) testPresses.push_back({bits, at, hold});
                q = strchr(q, ';');
                if (q) q++;
            }
        }
        double t = std::chrono::duration<double>(std::chrono::steady_clock::now() - started).count();
        uint32_t bits = 0;
        for (const TestPress& p : testPresses)
            if (t >= p.at && t < p.at + p.hold) bits |= p.bits;
        return bits;
    }
    // BESIEGEVR_TEST_PAD="bits@seconds[~hold];...": controller inputs as held (kPad*, right << 16),
    // for a test of machine keys and the world's scale without controllers.
    std::vector<TestPress> testPads;
    bool testPadParsed = false;
    uint32_t testPad() {
        if (!testPadParsed) {
            testPadParsed = true;
            const char* e = getenv("BESIEGEVR_TEST_PAD");
            for (const char* q = e; q && *q;) {
                unsigned bits = 0;
                double at = 0, hold = 0.5;
                if (sscanf(q, "%u@%lf~%lf", &bits, &at, &hold) >= 2) testPads.push_back({bits, at, hold});
                q = strchr(q, ';');
                if (q) q++;
            }
        }
        double t = std::chrono::duration<double>(std::chrono::steady_clock::now() - started).count();
        uint32_t bits = 0;
        for (const TestPress& p : testPads)
            if (t >= p.at && t < p.at + p.hold) bits |= p.bits;
        return bits;
    }
    int lastX = -1, lastY = -1;
    // A trigger press on a menu holds the mouse to that menu until let go (see update).
    bool captureArmed = false;
    bool captured = false;
    PaneTarget capture;        // as last seen; looked up again by name each frame (docked menus move)
    float captureLx = 0, captureLy = 0;
    // Frames left to hold the world pointer one pixel off its pixel. uGUI's input module looks at
    // the pointer again only when the mouse moves, and Unity raises no motion for a move to where
    // the pointer already is: after a scene load the pointer pixel was where it had been on the
    // title, and the module kept the old scene's "over a uGUI object", for which Besiege refuses
    // every level's hover (UIMask.InsideMask) until the ray crossed a menu and came back.
    int nudge = 0;
    // ---- vibration ----
    // One output action for both hands; pulses wait here until their time (a pattern is several with
    // delays) and are played from update(). A pulse weaker than the one still playing on that hand is
    // dropped: a new one replaces the old in the runtime, and a hover's tick cut a meteor's landing short.
    XrAction vibrate = XR_NULL_HANDLE;
    using Clock = std::chrono::steady_clock;
    struct Pulse {
        int hand;
        float amplitude, seconds, hz;
        Clock::time_point at;
    };
    std::vector<Pulse> pulses;
    float playing[2] = {0, 0};
    Clock::time_point playingUntil[2];
    std::string litWas[2];       // the handle each ray was on, for a tick as it comes onto one
    bool nearDockWas[2] = {false, false};
    int recenterTicks = 0;

    void pulse(int h, float amplitude, float seconds, float hz, float delay = 0) {
        if (h < 0 || h > 1 || !(amplitude > 0) || !(seconds > 0) || pulses.size() > 64) return;
        pulses.push_back({h, std::min(amplitude, 1.0f), std::min(seconds, 1.0f), hz,
                          Clock::now() + std::chrono::microseconds(int64_t(std::max(0.0f, delay) * 1e6f))});
    }

    void stopPulses() {
        pulses.clear();
        for (int h = 0; h < 2; h++) {
            if (vibrate != XR_NULL_HANDLE && playingUntil[h] > Clock::now()) {
                XrHapticActionInfo info{XR_TYPE_HAPTIC_ACTION_INFO};
                info.action = vibrate;
                info.subactionPath = hand[h];
                xrStopHapticFeedback(session, &info);
            }
            playingUntil[h] = Clock::time_point{};
        }
    }

    void playPulses(float strength) {
        static const bool trace = getenv("BESIEGEVR_TRACE_HAPTICS") != nullptr;
        const Clock::time_point now = Clock::now();
        size_t kept = 0;
        for (size_t i = 0; i < pulses.size(); i++) {
            const Pulse p = pulses[i];
            if (p.at > now) {
                pulses[kept++] = p;
                continue;
            }
            // A few ms of grace, so a pattern's next, weaker step is not taken for an interruption.
            const bool busy = playingUntil[p.hand] > now + std::chrono::milliseconds(12);
            if (vibrate == XR_NULL_HANDLE || strength <= 0 || (busy && p.amplitude < playing[p.hand])) continue;
            XrHapticActionInfo info{XR_TYPE_HAPTIC_ACTION_INFO};
            info.action = vibrate;
            info.subactionPath = hand[p.hand];
            XrHapticVibration v{XR_TYPE_HAPTIC_VIBRATION};
            v.amplitude = std::min(1.0f, p.amplitude * strength);
            v.duration = XrDuration(double(p.seconds) * 1e9);
            v.frequency = p.hz > 0 ? p.hz : XR_FREQUENCY_UNSPECIFIED;
            XrResult r = xrApplyHapticFeedback(session, &info, reinterpret_cast<const XrHapticBaseHeader*>(&v));
            playing[p.hand] = p.amplitude;
            playingUntil[p.hand] = now + std::chrono::microseconds(int64_t(p.seconds * 1e6f));
            if (trace)
                fprintf(stderr, "[vr] haptic: hand %d amplitude %.2f %.0f ms %.0f Hz (%d)\n", p.hand, v.amplitude,
                        p.seconds * 1000, p.hz, int(r));
        }
        pulses.resize(kept);
    }

    uint32_t keys = 0;          // Besiege's keys held down (kKey*), sent to the mod
    HeldKeys simulateKey;       // the simulate action (right A): Space
    HeldKeys closeKey;          // the close action (menu button): Escape
    HeldKeys rotateKey;         // the rotate action (right B): Besiege's rotate key
    HeldKeys flipKey;           // the other hand's bottom button (left X): Besiege's reverse key (F)
    HeldKeys deleteKeys;        // right grip pointing into the world: Besiege's delete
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

    XrAction makeAction(const char* name, const char* label, XrActionType type, int only = -1) {
        XrActionCreateInfo ci{XR_TYPE_ACTION_CREATE_INFO};
        strncpy(ci.actionName, name, XR_MAX_ACTION_NAME_SIZE - 1);
        strncpy(ci.localizedActionName, label, XR_MAX_LOCALIZED_ACTION_NAME_SIZE - 1);
        ci.actionType = type;
        ci.countSubactionPaths = only < 0 ? 2 : 1;
        ci.subactionPaths = only < 0 ? hand : &hand[only];
        XrAction action = XR_NULL_HANDLE;
        if (XR_FAILED(xrCreateAction(set, &ci, &action))) fprintf(stderr, "[vr] cannot create action %s\n", name);
        return action;
    }

    // The pointing hand's action and the other hand's (see `lefts`); returns the right hand's.
    XrAction makePair(const char* pointName, const char* pointLabel, const char* otherName, const char* otherLabel, XrActionType type) {
        bool rightPoints = pointing == 1;
        XrAction right = makeAction(rightPoints ? pointName : otherName, rightPoints ? pointLabel : otherLabel, type, 1);
        XrAction left = makeAction(rightPoints ? otherName : pointName, rightPoints ? otherLabel : pointLabel, type, 0);
        lefts[right] = left;
        return right;
    }

    // An action of the pointing hand only: the other hand's button has no job, so it is not bound
    // and SteamVR's callouts leave it out.
    XrAction makeOnly(const char* name, const char* label, XrActionType type) {
        XrAction a = makeAction(name, label, type, pointing);
        onlyHand[a] = pointing;
        return a;
    }

    bool boundOn(XrAction action, int h) const {
        std::map<XrAction, int>::const_iterator it = onlyHand.find(action);
        return it == onlyHand.end() || it->second == h;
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
            if (b.left && boundOn(b.action, 0)) bindings.push_back({forHand(b.action, 0), path(std::string("/user/hand/left/") + b.left)});
            if (b.right && boundOn(b.action, 1)) bindings.push_back({b.action, path(std::string("/user/hand/right/") + b.right)});
        }
        XrInteractionProfileSuggestedBinding sb{XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING};
        sb.interactionProfile = path(profile);
        sb.countSuggestedBindings = uint32_t(bindings.size());
        sb.suggestedBindings = bindings.data();
        XrResult r = xrSuggestInteractionProfileBindings(instance, &sb);
        if (XR_FAILED(r)) fprintf(stderr, "[vr] runtime refused bindings for %s (%d)\n", profile, int(r));
    }

    float getFloat(XrAction action, int h) {
        XrActionStateGetInfo gi{XR_TYPE_ACTION_STATE_GET_INFO};
        gi.action = forHand(action, h);
        gi.subactionPath = hand[h];
        XrActionStateFloat state{XR_TYPE_ACTION_STATE_FLOAT};
        if (XR_FAILED(xrGetActionStateFloat(session, &gi, &state)) || !state.isActive) return 0;
        return state.currentState;
    }

    bool getBool(XrAction action, int h) {   // h -1: either hand
        if (h < 0 && lefts.count(action)) return getBool(action, 0) || getBool(action, 1);
        if (h >= 0 && !boundOn(action, h)) return false;
        XrActionStateGetInfo gi{XR_TYPE_ACTION_STATE_GET_INFO};
        gi.action = forHand(action, h);
        gi.subactionPath = h < 0 ? XR_NULL_PATH : hand[h];
        XrActionStateBoolean state{XR_TYPE_ACTION_STATE_BOOLEAN};
        if (XR_FAILED(xrGetActionStateBoolean(session, &gi, &state)) || !state.isActive) return false;
        return state.currentState;
    }

    XrVector2f getStick(int h) {
        XrActionStateGetInfo gi{XR_TYPE_ACTION_STATE_GET_INFO};
        gi.action = forHand(stick, h);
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
        stopPulses();
        for (int h = 0; h < 2; h++) {
            setButton(triggerDown[h], 1, false);
            setButton(squeezeDown[h], 3, false);
            grab[h] = Grab{};
        }
        simulateKey.set(input, false);
        closeKey.set(input, false);
        rotateKey.set(input, false);
        flipKey.set(input, false);
        shiftKey.set(input, false);
        recenterDone = true;
        deleteKeys.set(input, false);
        middleTap.release(input);
        resetTap.release(input);
        leftStickWas = rightStickWas = false;
        pointingHand = -1;
        nudge = kNudgeFrames;
    }

    bool locateAim(int h, XrTime time, XrSpace space, XrPosef& pose) { return locate(aimSpace[h], h, time, space, pose); }

    // A controller the runtime only turns (Monado's WMR controllers: an IMU, no position)
    // gets a position from a simple arm: a shoulder below and beside the head, turned with
    // the head's heading, and a forearm along the controller. Without this it sits wherever
    // the runtime parks it -- Monado puts it 1.2 m above the tracking origin.
    // Logs why the rays are shown or not, once each time that changes (they went missing on
    // Monado's qwerty driver with nothing in the log).
    std::string raysWhy;
    void noteRays(const char* why) {
        if (raysWhy == why) return;
        raysWhy = why;
        fprintf(stderr, "[vr] rays: %s\n", why);
    }

    void armModel(int h, XrPosef& pose) const {
        V3 forward = rotate(head.orientation, {0, 0, -1});
        forward.y = 0;
        forward = length(forward) < 1e-3f ? V3{0, 0, -1} : normalize(forward);
        V3 right = cross(forward, {0, 1, 0});
        float side = h == kLeft ? -1.0f : 1.0f;
        V3 shoulder = add(add(of(head.position), mul(right, 0.2f * side)), {0, -0.5f, 0});
        pose.position = xr(add(shoulder, rotate(pose.orientation, {0, 0, -0.35f})));
    }

    // BESIEGEVR_TEST_HANDS: a hand the runtime does not locate (Monado's simulated headset has
    // none) is held still in front of the head, pointing ahead and 30 degrees down (or the
    // variable's value in degrees up), so menus
    // docked to it can be seen and screenshotted without controllers.
    bool testHand(int h, XrPosef& pose) const {
        static const char* on = getenv("BESIEGEVR_TEST_HANDS");
        if (!on || !haveHead) return false;
        static const float pitch = std::atof(on) != 0 ? float(std::atof(on)) * 3.14159265f / 180.0f : -0.524f;
        V3 forward = rotate(head.orientation, {0, 0, -1});
        forward.y = 0;
        forward = length(forward) < 1e-3f ? V3{0, 0, -1} : normalize(forward);
        V3 right = cross(forward, {0, 1, 0});
        V3 down = normalize(add(forward, {0, std::tan(pitch), 0}));
        V3 up = cross(right, down);
        pose.orientation = fromBasis(right, up, mul(down, -1.0f));
        float side = h == kLeft ? -1.0f : 1.0f;
        pose.position = xr(add(add(of(head.position), mul(right, 0.18f * side)), add(mul(forward, 0.35f), {0, -0.3f, 0})));
        return true;
    }

    bool locate(XrSpace actionSpace, int h, XrTime time, XrSpace space, XrPosef& pose) {
        if (actionSpace == XR_NULL_HANDLE) return testHand(h, pose);
        XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
        if (XR_FAILED(xrLocateSpace(actionSpace, space, time, &loc))) return testHand(h, pose);
        if (!(loc.locationFlags & XR_SPACE_LOCATION_ORIENTATION_VALID_BIT)) return testHand(h, pose);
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

    // SteamVR's binding screen and its "show bindings on controller" write the action *names* by each
    // input, not the localized names (measured, SteamVR 2.19), so the names are short and say what
    // the control does. OpenXR allows only a-z, 0-9, '-', '_' and '.' in them: no spaces or capitals.
    // Where the hands' jobs differ each hand has an action of its own, named for its job: which hand
    // points is read from the mod's settings.txt here (left-handed mode set during a headset session
    // swaps the jobs at once, the names at the next one). `makeOnly` makes an action for one hand
    // alone (no suggestion for the other, so SteamVR draws nothing there); none uses it now. Renaming one drops it from every binding players saved in SteamVR. No two
    // labels may be alike: the runtime refuses the action (XR_ERROR_LOCALIZED_NAME_DUPLICATED) and
    // every profile that names it.
    m.aim = m.makeAction("pointer", "Pointer (ray)", XR_ACTION_TYPE_POSE_INPUT);
    m.gripPose = m.makeAction("hand", "Hand pose (swords, controller model)", XR_ACTION_TYPE_POSE_INPUT);
    m.lefts.clear();
    m.onlyHand.clear();
    {
        m.pointing = 1;
        std::ifstream f(configFile("settings.txt"));
        std::string line;
        while (std::getline(f, line))
            if (line.compare(0, 11, "leftHanded=") == 0) m.pointing = line.compare(11, 4, "true") == 0 ? 0 : 1;
        if (m.pointing == 0) fprintf(stderr, "[vr] left-handed: the left hand points\n");
    }
    m.trigger = m.makePair("click", "Click, drag, box select, god tool; carry menus by their handles",
                           "grab-menu", "Carry menus by their handles", XR_ACTION_TYPE_FLOAT_INPUT);
    m.squeeze = m.makePair("delete", "Right click on menus, delete in the world",
                           "timescale", "Time scale knob (turn the wrist)", XR_ACTION_TYPE_FLOAT_INPUT);
    m.stick = m.makePair("turn-rise", "Turn, and up and down; with the other hand's Y held: size and zoom",
                         "walk", "Walk", XR_ACTION_TYPE_VECTOR2F_INPUT);
    // The other hand's A/X and stick click have no job of their own: named as what they are for, a
    // machine key (VrPad), so players see them free to map.
    m.simulate = m.makePair("simulation", "Start / stop the simulation (Space)",
                            "machine-key-x", "Flip the block under the pointer (F), or a machine key (X)", XR_ACTION_TYPE_BOOLEAN_INPUT);
    m.rotateAction = m.makePair("rotate-object", "Rotate the block to place (R)",
                                "hold-size-zoom", "Hold: the other stick sizes the world and zooms", XR_ACTION_TYPE_BOOLEAN_INPUT);
    m.close = m.makeAction("menu", "Close / back, pause menu (Escape)", XR_ACTION_TYPE_BOOLEAN_INPUT);
    m.stickClick = m.makePair("focus-recenter", "Follow what you point at; hold 1.5 s: recenter",
                              "machine-key-stick", "Free: a machine key (stick click)", XR_ACTION_TYPE_BOOLEAN_INPUT);

    m.vibrate = m.makeAction("vibration", "Vibration", XR_ACTION_TYPE_VIBRATION_OUTPUT);

    // Every profile below has this output on both hands.
    const char* haptic = "output/haptic";
    const char* aimPose = "input/aim/pose";
    const char* gripPose = "input/grip/pose";
    m.suggest("/interaction_profiles/khr/simple_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose}, {m.vibrate, haptic, haptic},
               {m.trigger, "input/select/click", "input/select/click"},
               {m.close, "input/menu/click", "input/menu/click"}});
    m.suggest("/interaction_profiles/valve/index_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose}, {m.vibrate, haptic, haptic},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/value", "input/squeeze/value"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.simulate, "input/a/click", "input/a/click"},
               {m.close, "input/b/click", "input/b/click"},   // Index has no menu button
               {m.stickClick, "input/thumbstick/click", "input/thumbstick/click"}});
    // Controllers with X/Y on the left and A/B on the right, a thumbstick, trigger and grip: the
    // same layout, under each maker's profile. `squeeze` is value or click, as the grip reports.
    // A profile behind an extension the instance lacks is left out. SteamVR remaps whatever the
    // player holds onto one of these, and its binding screen can change any of it.
    auto has = [&](const char* ext) { return ext == nullptr || std::find(enabled.begin(), enabled.end(), ext) != enabled.end(); };
    // Close is the menu button (both hands on the HP Reverb G2's, the left elsewhere: the right one's
    // place is the runtime's system button); B is free.
    auto abxy = [&](const char* profile, const char* ext, const char* squeeze, bool rightMenu) {
        if (!has(ext)) return;
        m.suggest(profile, {{m.aim, aimPose, aimPose},
                            {m.gripPose, gripPose, gripPose}, {m.vibrate, haptic, haptic},
                            {m.trigger, "input/trigger/value", "input/trigger/value"},
                            {m.squeeze, squeeze, squeeze},
                            {m.stick, "input/thumbstick", "input/thumbstick"},
                            {m.simulate, "input/x/click", "input/a/click"},
                            {m.rotateAction, "input/y/click", "input/b/click"},
                            {m.close, "input/menu/click", rightMenu ? "input/menu/click" : nullptr},
                            {m.stickClick, "input/thumbstick/click", "input/thumbstick/click"}});
    };
    abxy("/interaction_profiles/oculus/touch_controller", nullptr, "input/squeeze/value", false);
    abxy("/interaction_profiles/hp/mixed_reality_controller", "XR_EXT_hp_mixed_reality_controller", "input/squeeze/value", true);
    abxy("/interaction_profiles/htc/vive_cosmos_controller", "XR_HTC_vive_cosmos_controller_interaction", "input/squeeze/click", false);
    abxy("/interaction_profiles/htc/vive_focus3_controller", "XR_HTC_vive_focus3_controller_interaction", "input/squeeze/value", false);
    abxy("/interaction_profiles/bytedance/pico4_controller", "XR_BD_controller_interaction", "input/squeeze/value", false);
    abxy("/interaction_profiles/facebook/touch_controller_pro", "XR_FB_touch_controller_pro", "input/squeeze/value", false);
    abxy("/interaction_profiles/meta/touch_controller_plus", "XR_META_touch_controller_plus", "input/squeeze/value", false);
    // Steam Frame: the left hand has a d-pad where the others have X and Y, and a view button; the
    // right hand has A, B, X, Y and the menu button. Close is menu and view; simulate is A, and
    // the d-pad's bottom on the left (A's place).
    if (has("XR_VALVE_frame_controller_interaction"))
        m.suggest("/interaction_profiles/valve/frame_controller_valve",
                  {{m.aim, aimPose, aimPose},
                   {m.gripPose, gripPose, gripPose}, {m.vibrate, haptic, haptic},
                   {m.trigger, "input/trigger/value", "input/trigger/value"},
                   {m.squeeze, "input/squeeze/value", "input/squeeze/value"},
                   {m.stick, "input/thumbstick", "input/thumbstick"},
                   {m.simulate, "input/dpad_down/click", "input/a/click"},
                   {m.rotateAction, "input/dpad_up/click", "input/b/click"},
                   {m.close, "input/view/click", "input/menu/click"},
                   {m.stickClick, "input/thumbstick/click", "input/thumbstick/click"}});
    m.suggest("/interaction_profiles/htc/vive_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose}, {m.vibrate, haptic, haptic},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/click", "input/squeeze/click"},
               {m.stick, "input/trackpad", "input/trackpad"},
               {m.close, "input/menu/click", "input/menu/click"},
               {m.stickClick, "input/trackpad/click", "input/trackpad/click"}});
    m.suggest("/interaction_profiles/microsoft/motion_controller",
              {{m.aim, aimPose, aimPose},
               {m.gripPose, gripPose, gripPose}, {m.vibrate, haptic, haptic},
               {m.trigger, "input/trigger/value", "input/trigger/value"},
               {m.squeeze, "input/squeeze/click", "input/squeeze/click"},
               {m.stick, "input/thumbstick", "input/thumbstick"},
               {m.simulate, "input/trackpad/click", "input/trackpad/click"},   // no face buttons
               {m.close, "input/menu/click", "input/menu/click"},
               {m.stickClick, "input/thumbstick/click", "input/thumbstick/click"}});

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

    // Left stick walks (the mod, ControllerResult::walk); buttons: right A = simulate, menu = close,
    // right stick sideways = orbit the camera, right stick
    // click = middle click, held = reset the camera. Left-handed mode swaps the hands' roles.
    // Keys go to the mod as bits (ControllerResult::keys), not to the X server.
    m.shiftKey.bit = kKeyShift;
    m.simulateKey.bit = kKeySimulate;
    m.closeKey.bit = kKeyEscape;
    m.rotateKey.bit = kKeyRotate;
    m.flipKey.bit = kKeyFlip;
    m.deleteKeys.bit = kKeyDelete;
    m.resetTap.bit = kKeyResetCamera;
    m.middleTap.button = 2;
    m.shiftKey.keys = m.simulateKey.keys = m.closeKey.keys = m.rotateKey.keys = m.flipKey.keys = m.deleteKeys.keys = m.resetTap.keys = &m.keys;

    m.ready = true;
    return true;
}

static uint8_t boundKind(const std::string& path) {
    const size_t at = path.find("/input/");
    if (at == std::string::npos) return kBoundOther;
    std::string c = path.substr(at + 7);
    c = c.substr(0, c.find('/'));
    if (c == "trigger") return kBoundTrigger;
    if (c == "squeeze" || c == "grip") return kBoundGrip;   // SteamVR names the G2's grip "grip"
    if (c == "a") return kBoundA;
    if (c == "b") return kBoundB;
    if (c == "x") return kBoundX;
    if (c == "y") return kBoundY;
    if (c == "thumbstick" || c == "joystick") return kBoundStick;
    if (c == "trackpad") return kBoundPad;
    if (c == "menu" || c == "application_menu" || c == "back") return kBoundMenu;
    if (c == "view") return kBoundView;
    if (c == "dpad_up") return kBoundDpadUp;
    if (c == "dpad_down") return kBoundDpadDown;
    if (c == "dpad_left") return kBoundDpadLeft;
    if (c == "dpad_right") return kBoundDpadRight;
    if (c == "system" || c == "home") return kBoundSystem;
    if (c == "select") return kBoundSelect;
    return kBoundOther;
}

bool Controllers::bindings(uint8_t out[28]) {
    Impl& m = *impl_;
    if (!m.ready) return false;
    const auto now = std::chrono::steady_clock::now();
    if (m.boundAsked.time_since_epoch().count() != 0 && now - m.boundAsked < std::chrono::seconds(2)) {
        memcpy(out, m.bound, 28);
        return m.boundKnown;
    }
    m.boundAsked = now;
    const XrAction rows[7] = {m.trigger, m.squeeze, m.simulate, m.rotateAction, m.stick, m.stickClick, m.close};
    const char* prefix[2] = {"/user/hand/left/", "/user/hand/right/"};
    uint8_t got[28] = {};
    bool any = false;
    std::string pathLog;   // every bound input's path, logged with a change
    for (int h = 0; h < 2; h++)
        for (int r = 0; r < 7; r++) {
            XrAction a = m.forHand(rows[r], h);
            if (a == XR_NULL_HANDLE) continue;
            XrBoundSourcesForActionEnumerateInfo info{XR_TYPE_BOUND_SOURCES_FOR_ACTION_ENUMERATE_INFO};
            info.action = a;
            XrPath paths[8];
            uint32_t n = 0;
            if (XR_FAILED(xrEnumerateBoundSourcesForAction(m.session, &info, 8, &n, paths))) continue;
            int k = 0;
            for (uint32_t i = 0; i < n && k < 2; i++) {
                char name[XR_MAX_PATH_LENGTH] = {};
                uint32_t len = 0;
                if (XR_FAILED(xrPathToString(m.instance, paths[i], sizeof name, &len, name))) continue;
                std::string p = name;
                if (p.compare(0, strlen(prefix[h]), prefix[h]) != 0) continue;
                pathLog += " " + std::to_string(h) + ":" + std::to_string(r) + "=" + p.substr(strlen(prefix[h]));
                const uint8_t kind = boundKind(p);
                if (k == 1 && got[h * 14 + r * 2] == kind) continue;  // click and touch of one button
                got[h * 14 + r * 2 + k++] = kind;
                any = true;
            }
        }
    if (any && memcmp(got, m.bound, 28) != 0) {
        std::string line;
        for (int i = 0; i < 28; i++) line += std::to_string(got[i]) + (i % 2 ? (i % 14 == 13 ? " | " : " ") : ",");
        fprintf(stderr, "[vr] bound inputs (trigger grip bottom top stick click menu; left | right): %s\n", line.c_str());
        fprintf(stderr, "[vr] bound input paths (hand:row):%s\n", pathLog.c_str());
    }
    if (any) {
        memcpy(m.bound, got, 28);
        m.boundKnown = true;
    }
    memcpy(out, m.bound, 28);
    return m.boundKnown;
}

bool Controllers::aim(int hand, XrTime time, XrSpace space, XrPosef& pose) {
    return impl_->ready && hand >= 0 && hand < 2 && impl_->locateAim(hand, time, space, pose);
}

bool Controllers::grip(int hand, XrTime time, XrSpace space, XrPosef& pose) {
    return impl_->ready && hand >= 0 && hand < 2 && impl_->locate(impl_->gripSpace[hand], hand, time, space, pose);
}

void Controllers::pulse(int hand, float amplitude, float seconds, float hz, float delay) {
    impl_->pulse(hand, amplitude, seconds, hz, delay);
}

void Controllers::update(XrTime time, XrSpace space, const std::vector<PaneTarget>& panes, const XrPosef& head,
                         uintptr_t window, bool focused, bool leftHanded, int pointerX, int pointerY,
                         ControllerResult& out) {
    Impl& m = *impl_;
    // The pointing hand (mouse, delete, simulate, orbit) and the other one (time knob,
    // walk). Left-handed mode swaps them; stick directions stay as they are.
    const int kRight = leftHanded ? 0 : 1, kLeft = 1 - kRight;
    out.pointHand = kRight;
    if (leftHanded != m.leftHandedWas) {
        m.leftHandedWas = leftHanded;
        m.releaseAll();
    }
    if (!m.ready) return;
    m.head = head;
    m.haveHead = true;
    if (!focused || !window) {
        m.noteRays(focused ? "no game window" : "not focused or the game stalled");
        m.releaseAll();
        return;
    }
    XrActiveActionSet active{m.set, XR_NULL_PATH};
    XrActionsSyncInfo sync{XR_TYPE_ACTIONS_SYNC_INFO};
    sync.countActiveActionSets = 1;
    sync.activeActionSets = &active;
    XrResult synced = xrSyncActions(m.session, &sync);
    if (XR_FAILED(synced)) {
        m.noteRays("xrSyncActions failed");
        out.keys = m.keys;
        return;
    }

    XrPosef aimPose[2] = {{{0, 0, 0, 1}, {0, 0, 0}}, {{0, 0, 0, 1}, {0, 0, 0}}};
    bool located[2];
    Hit hit[2];
    for (int h = 0; h < 2; h++) {
        located[h] = m.locateAim(h, time, space, aimPose[h]);
        if (located[h]) hit[h] = Impl::hitTest(aimPose[h], panes);
        out.ray[h] = located[h];
        if (h == 1) {
            char why[96];
            snprintf(why, sizeof why, "%s%s%s", located[0] ? "" : "left aim not located ",
                     located[1] ? "" : "right aim not located ", synced == XR_SESSION_NOT_FOCUSED ? "(actions unfocused)" : "");
            m.noteRays(why[0] ? why : "shown");
        }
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
        if (!m.knob && pressed && !m.knobGripWas && m.grab[kLeft].name.empty()) {
            m.knob = true;
            m.knobTurn = 0;
            m.knobLast = aimPose[kLeft].orientation;
            m.pulse(kLeft, 0.35f, 0.02f, 160);   // taken; its detents are the mod's
        } else if (m.knob && (g < kReleaseAt || !located[kLeft])) {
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

    // A menu's handles: the bar under it carries it (let go next to the other controller and it
    // docks there), the corner resizes it, the dot between them pins it to the view or to space. A hand holding one, or
    // pointing at one, does not drive the mouse.
    {
        for (int h = 0; h < 2; h++) {
            Grab& g = m.grab[h];
            float trig = located[h] ? m.getFloat(m.trigger, h) : 0.0f;
            bool onHandle = hit[h].pane >= 0 && isHandle(panes[size_t(hit[h].pane)]);
            bool pressed = trig > kPressAt;
            if (g.name.empty() && pressed && !m.handleTriggerWas[h] && onHandle &&
                panes[size_t(hit[h].pane)].name.compare(0, 5, "@pin:") == 0) {
                out.toggles.push_back(handleMenu(panes[size_t(hit[h].pane)].name));   // a click, not a grab
                m.pulse(h, 0.5f, 0.02f, 200);
            } else if (g.name.empty() && pressed && !m.handleTriggerWas[h] && onHandle) {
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
                    m.pulse(h, 0.5f, 0.03f, 120);
                    g.startDist = std::max(std::sqrt(local.x * local.x + local.y * local.y), 0.01f);
                }
            }
            m.handleTriggerWas[h] = pressed;
            if (onHandle) out.litHandle[h] = panes[size_t(hit[h].pane)].name;
            if (!g.name.empty() && g.name[0] == '@') out.litHandle[h] = g.name;
            if (g.name.empty() && !out.litHandle[h].empty() && out.litHandle[h] != m.litWas[h]) m.pulse(h, 0.2f, 0.012f, 200);
            m.litWas[h] = out.litHandle[h];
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
                    if (dock >= 0) {   // onto the other controller: a clunk in both hands
                        m.pulse(h, 0.6f, 0.04f, 90);
                        m.pulse(dock, 0.8f, 0.05f, 90);
                    } else {
                        m.pulse(h, 0.3f, 0.02f, 120);
                    }
                } else {
                    out.resizeEnds.push_back(menu);
                    m.pulse(h, 0.3f, 0.02f, 120);
                }
                g = Grab{};
                m.nearDockWas[h] = false;
            } else if (moving) {
                XrPosef pose;
                pose.orientation = carryFacing(point, aimPose[h]);
                pose.position = xr(sub(point, rotate(pose.orientation, {g.lx, g.ly, 0})));
                out.moves.push_back({menu, pose});
                XrPosef otherGrip;
                const bool nearDock = grip(1 - h, time, space, otherGrip) && length(sub(point, of(otherGrip.position))) < kDockRadius;
                if (nearDock) out.nearDocks.push_back({menu, 1 - h});
                if (nearDock && !m.nearDockWas[h]) {   // letting go docks it now
                    m.pulse(h, 0.3f, 0.02f, 160);
                    m.pulse(1 - h, 0.3f, 0.02f, 160);
                }
                m.nearDockWas[h] = nearDock;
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

    // Only the right hand drives the mouse, on a menu or into the world, through the pixel the mod
    // aims its picking cameras through. The left trigger presses nothing and the left grip is the time knob,
    // so the left ray only points (and carries menus by their handles); on the left hand's docked
    // bars it had taken the mouse from a right ray in the world.
    // A press on a menu holds the mouse to that menu, on its plane past its edges, until the
    // trigger is let go: dragging a value or a slider off the menu went on in the world, the
    // mouse jumped to the world pointer's pixel (the value to its end) and the mod's box
    // selection started behind the menu. Not on groups' buttons or handles.
    std::vector<PaneTarget> capturedList;
    {
        float t = located[kRight] ? m.getFloat(m.trigger, kRight) : 0.0f;
        if (t < kReleaseAt || !located[kRight]) {
            m.captureArmed = false;
            m.captured = false;
        } else if (t > kPressAt && !m.captureArmed) {
            m.captureArmed = true;
            const Hit& h0 = hit[kRight];
            if (h0.pane >= 0 && h0.slot < 0 && m.grab[kRight].name.empty()) {
                m.captured = true;
                m.capture = panes[size_t(h0.pane)];
                m.captureLx = h0.lx;
                m.captureLy = h0.ly;
            }
        }
        if (m.captured) {
            int idx = -1;
            for (size_t i = 0; i < panes.size(); i++)
                if (panes[i].name == m.capture.name) idx = int(i);
            if (idx >= 0) m.capture = panes[size_t(idx)];
            if (hit[kRight].pane < 0 || hit[kRight].pane != idx) {
                V3 origin = of(aimPose[kRight].position);
                V3 dir = rotate(aimPose[kRight].orientation, {0, 0, -1});
                V3 centre = of(m.capture.pose.position);
                V3 normal = rotate(m.capture.pose.orientation, {0, 0, 1});
                float facing = dot(dir, normal);
                if (facing < -1e-3f) {
                    float tt = dot(sub(centre, origin), normal) / facing;
                    if (tt > 0) {
                        V3 local = rotate(conjugate(m.capture.pose.orientation), sub(add(origin, mul(dir, tt)), centre));
                        m.captureLx = std::max(-2.5f * m.capture.width, std::min(2.5f * m.capture.width, local.x));
                        m.captureLy = std::max(-2.5f * m.capture.height, std::min(2.5f * m.capture.height, local.y));
                    }
                }
                Hit c;
                c.pane = 0;
                c.t = hit[kRight].pane >= 0 ? hit[kRight].t : 1.0f;
                c.lx = m.captureLx;
                c.ly = m.captureLy;
                hit[kRight] = c;
                capturedList.push_back(m.capture);
            } else {
                m.captureLx = hit[kRight].lx;
                m.captureLy = hit[kRight].ly;
            }
        }
    }
    const std::vector<PaneTarget>& hitPanes = capturedList.empty() ? panes : capturedList;
    int onMenu = hit[kRight].pane >= 0 ? kRight : -1;
    int world = -1;
    bool holding[2] = {!m.grab[0].name.empty() && m.grab[0].name[0] == '@', !m.grab[1].name.empty() && m.grab[1].name[0] == '@'};
    if (onMenu < 0 && pointerX >= 0 && located[kRight] && !holding[kRight]) world = kRight;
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
        const PaneTarget& p = hitPanes[size_t(ht.pane)];
        if (ht.slot >= 0) {
            slotWindowPixel(p.slots[size_t(ht.slot)], ht.px, ht.py, x, y);
        } else {
            out.dragX = float(p.rect.x) + (ht.lx / p.width + 0.5f) * float(p.rect.w);
            x = std::max(0, p.rect.x + int((ht.lx / p.width + 0.5f) * float(p.rect.w)));
            y = std::max(0, p.rect.y + int((0.5f - ht.ly / p.height) * float(p.rect.h)));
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
        {
            // A press goes where the ray is, whatever moved the pointer since: the mouse moved by
            // hand (on Monado's qwerty driver it is in Monado's own window) left it off the game,
            // and the click landed there.
            auto warpForPress = [&](bool down) {
                if (!down && m.input) m.input->moveTo(window, x, y);
            };
            float t = m.getFloat(m.trigger, driving);
            if (t > kPressAt) {
                warpForPress(m.triggerDown[driving]);
                m.setButton(m.triggerDown[driving], 1, true);
            }
            else if (t < kReleaseAt) m.setButton(m.triggerDown[driving], 1, false);
            float g = m.getFloat(m.squeeze, driving);
            if (world == kRight) {
                // The right grip on the world deletes what the ray is on (Besiege's Delete key on
                // hover; held, it goes on deleting, as the key does). Elsewhere it is a right click.
                m.setButton(m.squeezeDown[driving], 3, false);
                deleting = m.deleteKeys.down ? g > kReleaseAt : g > kPressAt;
            } else if (g > kPressAt) {
                warpForPress(m.squeezeDown[driving]);
                m.setButton(m.squeezeDown[driving], 3, true);
            } else if (g < kReleaseAt) {
                m.setButton(m.squeezeDown[driving], 3, false);
            }
        }
    }
    m.deleteKeys.set(m.input, deleting);
    // The other hand's trigger presses nothing: it held Shift (add to a selection), which players
    // did not need, the box selection from the pointing trigger being enough. It still carries
    // menus by their handles. shiftKey stays, released, for releaseAll.

    XrVector2f left = m.getStick(kLeft);
    // The mod walks the player where the head faces (Besiege's own WASD goes where the game
    // camera looks, pitch and all).
    if (std::sqrt(left.x * left.x + left.y * left.y) > kStickDead) {
        out.walk = true;
        out.walkX = left.x;
        out.walkY = left.y;
    }

    // The right stick orbits the camera (the mod turns Besiege's MouseOrbit: sideways round,
    // up and down over what it orbits); its click is a middle click where the ray points, which
    // in Besiege centres the camera on the block or object under it. Both axes go to the mod as
    // they are: on the title they turn the planet and its worlds. With a ray on a menu, up and down
    // also sends the mouse wheel there, to scroll its list; the mod holds Besiege's camera zoom
    // off meanwhile (VrRig.HoldZoom), or the camera zoomed as well and moved unlike off the menu.
    XrVector2f right = m.getStick(kRight);
    if ((std::fabs(right.x) > kStickDead || std::fabs(right.y) > kStickDead)) {
        out.orbit = true;
        out.orbitX = right.x;
        out.orbitY = right.y;
    }
    const bool rightStick = m.getBool(m.stickClick, kRight) || (m.testKeys() & kTestRightStick) != 0;
    if (rightStick && !m.rightStickWas) {
        m.middleTap.start(m.input);
        m.rightStickSince = std::chrono::steady_clock::now();
        m.recenterDone = false;
        m.recenterTicks = 0;
        m.pulse(kRight, 0.4f, 0.02f, 160);
    }
    if (rightStick && !m.recenterDone) {
        float held = float(std::chrono::duration<double>(std::chrono::steady_clock::now() - m.rightStickSince).count());
        if (held >= kRecenterSeconds) {
            m.recenterDone = true;
            m.resetTap.start(m.input);
            m.pulse(kRight, 0.8f, 0.08f, 120);
        } else {
            // The countdown is felt as well: a tick every quarter second, each stronger.
            const int ticks = held < 0.5f ? 0 : int((held - 0.25f) / 0.25f);
            if (ticks > m.recenterTicks) {
                m.recenterTicks = ticks;
                m.pulse(kRight, 0.15f + 0.08f * float(ticks), 0.015f, 180);
            }
            out.recenterSeconds = held;
        }
    }
    m.rightStickWas = rightStick;
    m.middleTap.step(m.input);
    if (std::fabs(right.y) > kStickAt && onMenu >= 0 && !keyListen) {
        if (m.input && m.wheelHold % 6 == 0) m.input->wheel(right.y > 0 ? 1 : -1);
        m.wheelHold++;
    } else {
        m.wheelHold = 0;
    }

    m.simulateKey.set(m.input, m.getBool(m.simulate, kRight));
    // Only the other hand's menu button is Escape: the pointing hand's shows the mod's keyboard
    // (VrKeyboard reads it from the pad bits below).
    m.closeKey.set(m.input, m.getBool(m.close, kLeft));
    m.rotateKey.set(m.input, m.getBool(m.rotateAction, kRight));
    m.flipKey.set(m.input, m.getBool(m.simulate, kLeft));
    // The walking hand's stick click does nothing: holding the pointing hand's stick resets the camera.
    m.resetTap.step(m.input);
    out.keys = m.keys | (m.testKeys() & ~kTestRightStick);
    // Every input of each hand as held, for the mod's machine keys and world scale.
    for (int h = 0; h < 2; h++) {
        uint32_t b = 0;
        if (m.getFloat(m.trigger, h) > 0.5f) b |= kPadTrigger;
        if (m.getFloat(m.squeeze, h) > 0.5f) b |= kPadGrip;
        if (m.getBool(m.simulate, h)) b |= kPadBottom;
        if (m.getBool(m.rotateAction, h)) b |= kPadTop;
        if (m.getBool(m.stickClick, h)) b |= kPadStickClick;
        if (m.getBool(m.close, h)) b |= kPadMenu;
        XrVector2f s = m.getStick(h);
        if (s.y > 0.6f) b |= kPadStickUp;
        if (s.y < -0.6f) b |= kPadStickDown;
        if (s.x < -0.6f) b |= kPadStickLeft;
        if (s.x > 0.6f) b |= kPadStickRight;
        out.pad |= b << (16 * h);
        const float amount[6] = {m.getFloat(m.trigger, h), m.getFloat(m.squeeze, h), s.y, -s.y, -s.x, s.x};
        for (int k = 0; k < 6; k++)
            out.analog[h * 6 + k] = uint8_t(std::lround(std::min(1.0f, std::max(0.0f, amount[k])) * 255.0f));
    }
    out.pad |= m.testPad();
    m.playPulses(vibration);
}

}  // namespace bvr
