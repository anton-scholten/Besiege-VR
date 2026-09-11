// Tracked controllers as mouse and keyboard: the aim ray on the floating panel
// moves the game's pointer, trigger and grip click, sticks and buttons press keys.
// Besiege needs no change for any of it -- the panel is its ordinary window.
#pragma once

#include "common.h"
#include "input.h"

#include <openxr/openxr.h>

#include <cstdint>
#include <memory>

namespace bvr {

// Where the panel quad is, in the same space the controllers are located in.
struct PanelPlacement {
    XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
    float width = 0, height = 0;  // metres
    Rect rect;                    // its pixels in the game window
    bool valid = false;
};

class Controllers {
public:
    Controllers();
    ~Controllers();

    // Before the session's first frame. `input` null: point only, no clicks or keys.
    bool init(XrInstance instance, XrSession session, Input* input);
    void shutdown();

    // Once per frame. `focused`: session state is FOCUSED, the only state that gets input.
    void update(XrTime time, XrSpace space, const PanelPlacement& panel, uintptr_t window, bool focused);

    // Where to draw the cursor dot, just in front of the panel; false when there is none.
    bool cursor(XrPosef& pose) const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
