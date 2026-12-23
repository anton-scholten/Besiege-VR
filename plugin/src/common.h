// Types shared by the plugin's parts. Wire format: docs/PROTOCOL.md.
#pragma once

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace bvr {

inline constexpr uint32_t kMagic = 0x31525642;  // "BVR1", little-endian
inline constexpr size_t kPayloadSize = 328;
inline constexpr uint32_t kFlagTracking = 1;
inline constexpr uint32_t kFlagPointer = 2;  // the aim pose at offset 112 points into the world
inline constexpr uint32_t kFlagLeftHand = 4;   // left controller's grip pose at offset 140
inline constexpr uint32_t kFlagRightHand = 8;  // right controller's grip pose at offset 168
inline constexpr uint32_t kFlagWalk = 16;      // the left stick at offset 196 (x, y): the player walks
inline constexpr uint32_t kFlagOrbit = 32;     // the right stick at offset 204 (x, y): the camera orbits
inline constexpr uint32_t kFlagKnob = 64;      // the left grip holds the time knob, turned (degrees) at offset 212
inline constexpr uint32_t kFlagLeftAim = 65536; // left controller's aim pose at offset 216: its ray is on no menu
inline constexpr uint32_t kFlagRightAim = 131072; // right controller's aim pose at offset 244: its ray is on no menu
inline constexpr uint32_t kFlagOnBar = 262144;  // a ray is on a fanned bar (TopBar, BottomBar) or a part raised from one
// A bound input's kind (the part of its path after /input/), for the mod's binding icons.
inline constexpr uint8_t kBoundTrigger = 1, kBoundGrip = 2, kBoundA = 3, kBoundB = 4, kBoundX = 5, kBoundY = 6,
                         kBoundStick = 7, kBoundPad = 8, kBoundMenu = 9, kBoundSystem = 10, kBoundSelect = 11, kBoundOther = 12,
                         kBoundDpadUp = 13, kBoundDpadDown = 14, kBoundDpadLeft = 15, kBoundDpadRight = 16, kBoundView = 17;
inline constexpr uint32_t kFlagBindings = 1048576; // bytes 288-315 hold the actions' bound inputs (kBound*)
inline constexpr uint32_t kFlagOnSkins = 524288; // the pointing ray is on the block bar's open skin list (or a part raised with it)
inline constexpr uint32_t kFlagOnKeyboard = 2097152; // the pointing ray is on the VR keyboard (or its raised key)
// Besiege's keys the controllers hold down, at offset 272. The mod presses them inside the game
// (the loader's patched Input.GetKey): keys sent through the X server went to whichever window had
// the keyboard focus.
inline constexpr uint32_t kKeySimulate = 1;     // Space
inline constexpr uint32_t kKeyEscape = 2;       // Escape
inline constexpr uint32_t kKeyDelete = 4;       // Delete: removes what the mouse is on
inline constexpr uint32_t kKeyResetCamera = 8;  // F1
// 16 was the arrange-mode toggle (arrange mode is gone); not to be reused.
inline constexpr uint32_t kKeyShift = 32;       // Left Shift: add to a selection
inline constexpr uint32_t kKeyRotate = 64;      // Besiege's rotate key (R): the block or object to place
inline constexpr uint32_t kKeyFlip = 128;       // Besiege's reverse key (F): flips the block under the pointer

// Every controller input as it is, at offset 280: the left hand in bits 0-15, the right in 16-31
// (the hands as held, not swapped by left-handed mode). The mod maps them onto machine keys and
// reads the other hand's X and Y for the world's scale.
inline constexpr uint32_t kPadTrigger = 1, kPadGrip = 2, kPadBottom = 4 /* A, X */, kPadTop = 8 /* B, Y */,
                          kPadStickClick = 16, kPadMenu = 32, kPadStickUp = 64, kPadStickDown = 128,
                          kPadStickLeft = 256, kPadStickRight = 512;

// Window pixels, top-left origin.
struct Rect {
    int x = 0, y = 0, w = 0, h = 0;
    bool empty() const { return w <= 0 || h <= 0; }
    int right() const { return x + w; }
    int bottom() const { return y + h; }
    bool contains(int px, int py) const { return px >= x && py >= y && px < right() && py < bottom(); }
    bool operator==(const Rect& o) const { return x == o.x && y == o.y && w == o.w && h == o.h; }
};

inline Rect unite(const Rect& a, const Rect& b) {
    if (a.empty()) return b;
    if (b.empty()) return a;
    int x = a.x < b.x ? a.x : b.x, y = a.y < b.y ? a.y : b.y;
    int r = a.right() > b.right() ? a.right() : b.right();
    int btm = a.bottom() > b.bottom() ? a.bottom() : b.bottom();
    return Rect{x, y, r - x, btm - y};
}

// One of Besiege's menus, as the mod found it inside the panel.
struct Pane {
    std::string name;
    Rect rect;                // in the game's full-size interface: where input goes
    Rect atlas;               // its tile in the window: what to capture (== rect from an older mod)
    bool viewPinned = false;  // the mod's default: bars along the top or bottom edge
    bool hidden = false;      // set by the capture: nothing of its own is drawn (see backend)
    std::string group;        // a button of this group (docs/DESIGN-BUTTONS.md); empty: a whole menu
    int order = 0;            // its place in the group
    int lift = 0;             // raised over its parent menu: 1 a hovered button, 2 a popup or tip
    std::string parent;       // the menu it is raised over
    bool softKey = false;     // keyed, alpha from brightness (title text): sent as ",lift,parent,1"
    bool linearKey = false;   // keyed, alpha is the brightness (the value ruler): flag 8
    bool big = false;         // a popup grown twice kPopupScale (the Paint tool's skin list): flag 32
    bool solid = false;       // keyed only in its corners, opaque elsewhere (skin lists): flag 16
    bool keyed = false;       // drawn over black, black see-through (sent with ",lift,parent")
    int eyeOnly = 0;          // 1 left, 2 right: shown to that eye only (",lift,parent,2|4": a model's stereo half)
    float anchorX = -1, anchorY = -1;  // a popup: the edge of the button that opened it, facing it (",flags,ax,ay")
};

// A whole menu shown translucent, as Besiege draws its menus over the game; not the game's whole
// window (screen mode), nor a panel the mod did not split into menus.
// Windows that open one at a time and close again (the title's mods, achievements and options;
// the Home menu, the big options, load and save, and "delete the level?" in a level): no handles, placed afresh in front of the
// player each time they open, and never taken for empty by their pixels (sparse text on black
// sampled as all black, and the title's options never showed).
inline bool fixedWindow(const std::string& name) {
    return name == "Mod_List" || name == "Title_OptionsMenu" || name == "OptionsMenu" ||
           name == "JournalCanvas_Achievement_UI_List" || name == "Canvas_Achievement_UI_List" || name == "Title_BesiegeVRWindow" || name == "RETURN_TO_MENU" ||
           name == "Title_RETURN_TO_MENU" || name == "Credits" || name == "DestroyConfirm" || name == "BesiegeVRLink_Notice" ||
           name == "FileBrowserView" || name == "CLEAR_LEVEL_WARNING" || name == "LevelTitle" || name == "LEVEL_SETTINGS" ||
           name == "Title_TB_Announce_Window" ||   // the title's one-time store announcement
           name == "SKIN_PACK_WINDOW" ||   // a skin pack's settings, over the skins' file browser
           name == "WinScreen" ||   // the win screen's panel: appears in front, then stays
           name == "Canvas_MultiverseMenu" ||   // the multiverse scene's whole menu: host, join, browse
           name == "Canvas_Mod_Mismatch_Screen" ||   // "the server uses different mods!", over it
           name == "Multiverse_Notice" ||   // "connecting...", "connection timed out!" there
           name == "Canvas_ServerManagementMenu";   // the multiplayer host's players and server settings
}

inline bool translucentMenu(const Pane& p) {
    return !p.keyed && !p.softKey && p.lift == 0 && p.name != "GameView" && p.name != "Panel" && p.name != "VRTimeKnob";
}

// Where the mod put each part of the VR frame in its window; sent with every request.
struct Layout {
    int winW = 0, winH = 0;
    Rect left, right, panel;
    std::vector<Pane> panes;  // in drawing order, last on top
    bool leftHanded = false;  // the mod's left-handed setting: the hands' roles swapped
    bool keyListen = false;   // Besiege's key mapper waits for a key (kl=1): the stick sends no wheel
    int pointerX = -1, pointerY = -1;  // where the mouse goes to point into the world (-1: mod can't)
    float focus = 0;                   // metres to what the eyes mostly show (0: not sent)
    bool loading = false;              // b=1: the game is loading a scene (spinner, no clicks)
    float handHit[2] = {0, 0};         // ra=L,R: the same along each hand's aim ray (kFlag*Aim), 0 for nothing
    float worldHit = 0;                // rh=: metres along the world pointer's ray to what it hits (0: nothing)
    float vibration = 1;               // hv=: the controllers' vibration strength, 0-1
    float menuOpacity = 0.72f;         // o=: the least alpha of a menu's background (0 none, 1 opaque)
    bool menuBlur = false;             // mb=1: the world behind translucent menus is blurred in the eyes
    uint32_t uiSerial = 0;             // how often the mod has drawn its menus; same: same pictures

    bool valid() const { return winW > 0 && winH > 0 && !left.empty() && !right.empty(); }
};

// Something the player did to a menu in arrange mode, reported once.
struct PaneEvent {
    enum Kind { Drag, TogglePin, Reset };
    Kind kind = Drag;
    std::string name;
    int dx = 0, dy = 0;  // window pixels, Drag only
};

// A vibration the mod asked for (bvr_haptic).
struct HapticPulse {
    int hand = 0;   // 0 left, 1 right
    float amplitude = 0, seconds = 0, hz = 0, delay = 0;
};

// One eye as OpenXR reports it: pose in the LOCAL space, field of view as
// half-angles in radians (left, right, up, down).
struct EyeView {
    float pos[3] = {0, 0, 0};
    float ori[4] = {0, 0, 0, 1};
    float fov[4] = {-0.785f, 0.785f, 0.785f, -0.785f};
};

struct PoseRecord {
    uint32_t id = 0;
    EyeView eye[2];
};

// A pose as sent on the wire: position x y z, orientation x y z w.
struct WirePose {
    float pos[3] = {0, 0, 0};
    float ori[4] = {0, 0, 0, 1};
};

}  // namespace bvr
