// Tracked controllers as mouse and keyboard: the aim ray on a floating menu moves
// the game's pointer, trigger and grip click, sticks and buttons press keys. Besiege
// needs no change for any of it -- the menus are its ordinary window.
//
// In arrange mode the trigger grabs a menu and moves it instead, and the primary
// button flips it between pinned in space and pinned to the view.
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
    bool cursor = false;  // a ray is on a menu: draw the dot at cursorPose
    XrPosef cursorPose{{0, 0, 0, 1}, {0, 0, 0}};
    std::vector<std::pair<std::string, XrPosef>> moves;  // menus dragged to a new pose
    std::vector<std::string> toggles;                    // menus whose pin to flip
};

class Controllers {
public:
    Controllers();
    ~Controllers();

    // Before the session's first frame. `input` null: point only, no clicks or keys.
    bool init(XrInstance instance, XrSession session, Input* input);
    void shutdown();

    // Once per frame. `focused`: session state is FOCUSED, the only state that gets input.
    void update(XrTime time, XrSpace space, const std::vector<PaneTarget>& panes, const XrPosef& head,
                uintptr_t window, bool focused, bool arrange, ControllerResult& out);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
