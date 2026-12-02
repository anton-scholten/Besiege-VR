// Tracked controllers as mouse and keyboard: the aim ray on a floating menu moves
// the game's pointer, trigger and grip click, sticks and buttons press keys. Besiege
// needs no change for any of it -- the menus are its ordinary window.
//
// In arrange mode the trigger grabs a menu and moves it instead, and the primary
// button flips it between pinned in space and pinned to the view. Let go of a menu next
// to the other controller and it docks there, hovering above it.
#pragma once

#include "common.h"
#include "input.h"

#include <openxr/openxr.h>

#include <cstdint>
#include <memory>
#include <string>
#include <utility>
#include <vector>

namespace bvr {

// A menu quad as the controllers see it: pose in the space passed to update().
struct PaneTarget {
    std::string name;
    XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
    float width = 0, height = 0;  // metres
    Rect rect;                    // its pixels in the game window
};

struct ControllerResult {
    int worldHand = -1;   // 0 left, 1 right: that hand's ray is on no menu and points into the world
    bool cursor = false;  // a ray is on a menu: draw the dot at cursorPose
    XrPosef cursorPose{{0, 0, 0, 1}, {0, 0, 0}};
    std::vector<std::pair<std::string, XrPosef>> moves;  // menus dragged to a new pose
    std::vector<std::string> toggles;                    // menus whose pin to flip
    // Menus let go of this frame, and the hand they were dropped by (0 left, 1 right): docked
    // there, or -1 when dropped anywhere else (they stay in space where they were let go).
    std::vector<std::pair<std::string, int>> drops;
    // Each hand's ray, to draw: located, where it starts and points, how far it reaches
    // (to the menu it meets, or the default length).
    bool ray[2] = {false, false};
    XrPosef rayPose[2];
    float rayLength[2] = {0, 0};
};

class Controllers {
public:
    Controllers();
    ~Controllers();

    // Before the session's first frame. `input` null: point only, no clicks or keys.
    // `hpProfile`: XR_EXT_hp_mixed_reality_controller is enabled, so its profile may be suggested.
    bool init(XrInstance instance, XrSession session, Input* input, bool hpProfile = false);
    void shutdown();

    // Once per frame. `focused`: session state is FOCUSED, the only state that gets input.
    // `pointerX/Y`: the window pixel the mod aims its picking cameras through; -1 when it can't.
    void update(XrTime time, XrSpace space, const std::vector<PaneTarget>& panes, const XrPosef& head,
                uintptr_t window, bool focused, bool arrange, int pointerX, int pointerY, ControllerResult& out);

    // A hand's aim pose at another time, e.g. the time the eyes are predicted for.
    bool aim(int hand, XrTime time, XrSpace space, XrPosef& pose);
    // Where a hand holds its controller (OpenXR's grip pose), for drawing it in the game.
    bool grip(int hand, XrTime time, XrSpace space, XrPosef& pose);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
