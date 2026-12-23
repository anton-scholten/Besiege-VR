// Tracked controllers as mouse and keyboard: the aim ray on a floating menu moves
// the game's pointer, trigger and grip click, sticks and buttons press keys. Besiege
// needs no change for any of it -- the menus are its ordinary window.
//
// In arrange mode the trigger grabs a menu and moves it instead, and the primary
// button flips it between pinned in space and pinned to the view. Let go of a menu next
// to the other controller and it docks there, hovering above it.
#pragma once

#include "common.h"
#include "group.h"
#include "input.h"

#include <openxr/openxr.h>

#include <cstdint>
#include <memory>
#include <string>
#include <utility>
#include <vector>

namespace bvr {

// A menu quad as the controllers see it: pose in the space passed to update().
//
// A group of buttons (docs/DESIGN-BUTTONS.md) is one target with `slots`: a hit on its texture
// is turned into the window pixel of the button under it, and a hit between buttons is a miss.
struct PaneTarget {
    std::string name;
    XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
    float width = 0, height = 0;  // metres
    Rect rect;                    // its pixels in the game window
    int texW = 0, texH = 0;       // groups: the texture the slots are in, pixels
    std::vector<PaneSlot> slots;  // groups: one per button
    bool handle = false;          // a group's grab bar: only grabbed, never clicked through
    bool raised = false;          // drawn in front of its parent menu, see-through where black
    bool seeThrough = false;      // black is see-through (a fanned bar)
    bool noHit = false;           // drawn only: the ray goes through to what is under it (a tip)
    bool unseen = false;          // hit only: drawn as part of something else (handles painted into their menu)
    int eyeOnly = 0;              // 1 left, 2 right: one eye's half of a stereo pair (a model preview)
    bool modal = false;           // a window that takes all input while open (the Home menu), or part of one
    bool overModal = false;       // shown and taking input over a modal window, but no modal window itself (the VR keyboard)
    bool back = false;            // seen from behind: turned round to face the head (see xr_core, seenFromBehind)
    std::string popup;            // a popup, or a part raised with one (its hovered toggle): that popup's name
};

// A point on a target's surface for texture-local metres (lx right, ly up), lifted `lift`
// metres off it towards the viewer; its pose faces out of the surface. For the cursor dot.
XrPosef paneSurfacePose(const PaneTarget& p, float lx, float ly, float lift);

struct ControllerResult {
    uint32_t keys = 0;
    uint32_t pad = 0;             // every input as held (kPad* in common.h, right hand << 16)
    // How far each analogue input is pushed, 0-255: per hand (left, right) trigger, grip, stick up,
    // down, left, right. The mod turns them into machine keys' values (analogue input).
    uint8_t analog[12] = {};
    // The pointing hand's x on the menu it is on (or holds, captured), in game pixels and not held
    // inside the window: the mouse stops at the window's edge, a value drag must not. kNoDragX: none.
    float dragX = -1e9f;
    // The right stick held for a camera reset: seconds so far (0: not held, or already done).
    float recenterSeconds = 0;    // Besiege keys held down (kKey* in common.h), pressed by the mod inside the game
    int worldHand = -1;   // 0 left, 1 right: that hand's ray is on no menu and points into the world
    bool cursor = false;  // a ray is on a menu: draw the dot at cursorPose
    XrPosef cursorPose{{0, 0, 0, 1}, {0, 0, 0}};
    std::vector<std::pair<std::string, XrPosef>> moves;  // menus dragged to a new pose
    std::vector<std::string> toggles;                    // menus whose pin button was clicked
    // Menus let go of this frame, and the hand they were dropped by (0 left, 1 right): docked
    // there, or -1 when dropped anywhere else (they stay in space where they were let go).
    std::vector<std::pair<std::string, int>> drops;
    // Menus being carried close enough to the other controller that letting go now docks them
    // there, and that controller: a ghost of the menu shows where it would go.
    std::vector<std::pair<std::string, int>> nearDocks;
    // The left thumbstick out of its rest: the player walks, x right, y forward (-1..1).
    bool walk = false;
    // The right thumbstick pushed sideways: the game's camera orbits its target, x right (-1..1).
    bool orbit = false;
    float orbitX = 0, orbitY = 0;   // y up
    // The left grip holds the time knob: turned this many degrees since it was taken, clockwise as
    // the player sees it down the controller.
    bool knob = false;
    float knobDegrees = 0;
    float walkX = 0, walkY = 0;
    // A menu's resize corner held: its size against when it was grabbed; then its release.
    std::vector<std::pair<std::string, float>> resizes;
    std::vector<std::string> resizeEnds;
    // The menu each ray is on (a handle counts as its menu): its handles show while pointed at.
    std::string hovered[2];
    int pointHand = 1;            // the hand that drives the mouse: 1 right, 0 when left-handed
    // The handle ("@move:Name", "@size:Name") each hand points at or holds: drawn lighter.
    std::string litHandle[2];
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

    // The extensions behind interaction profiles this suggests bindings for (HP, Vive Cosmos and
    // Focus 3, Pico 4, Quest Pro, Touch Plus). Enable those the runtime has, then pass them to init.
    static const std::vector<std::string>& profileExtensions();

    // Before the session's first frame. `input` null: point only, no clicks or keys.
    // `enabled`: which of profileExtensions() the instance was created with; a profile behind
    // an extension is suggested only then.
    bool init(XrInstance instance, XrSession session, Input* input, const std::vector<std::string>& enabled);
    void shutdown();

    // Besiege's key mapper waits for a key (the mod's kl=1): the stick's up and down go to it as
    // machine keys and send no mouse wheel, which the mapper took instead ("mouse scroll").
    bool keyListen = false;

    // How strong every vibration is, 0 (none) to 1: the mod's setting (hv=).
    float vibration = 1;
    // Vibrates a controller (0 left, 1 right) `delay` seconds from now: amplitude 0-1, `hz` 0 for the
    // runtime's own. Played by update(); a pulse weaker than the one playing on that hand is dropped.
    void pulse(int hand, float amplitude, float seconds, float hz, float delay);

    // Once per frame. `focused`: session state is FOCUSED, the only state that gets input.
    // `pointerX/Y`: the window pixel the mod aims its picking cameras through; -1 when it can't.
    void update(XrTime time, XrSpace space, const std::vector<PaneTarget>& panes, const XrPosef& head,
                uintptr_t window, bool focused, bool leftHanded, int pointerX, int pointerY, ControllerResult& out);

    // What each of the mod's binding rows is bound to on each hand, as the runtime says now
    // (xrEnumerateBoundSourcesForAction): out[hand * 14 + row * 2 + k], up to two inputs a row,
    // kBound* codes (common.h), 0 for none. Rows: trigger, grip, A/X, B/Y, stick, stick click,
    // menu. False until the runtime has bound a profile. Asked again every 2 s.
    bool bindings(uint8_t out[28]);

    // A hand's aim pose at another time, e.g. the time the eyes are predicted for.
    bool aim(int hand, XrTime time, XrSpace space, XrPosef& pose);
    // Where a hand holds its controller (OpenXR's grip pose), for drawing it in the game.
    bool grip(int hand, XrTime time, XrSpace space, XrPosef& pose);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
