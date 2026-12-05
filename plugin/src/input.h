// Mouse and keyboard into the game window, so a tracked controller can point at
// the floating panel and click as the mouse would. One implementation per platform.
#pragma once

#include <cstdint>
#include <string>

namespace bvr {

class Input {
public:
    virtual ~Input() = default;

    // False if the platform cannot inject input; controllers then only draw a cursor.
    virtual bool open() = 0;

    // Pointer to (x, y) in the window's own pixels.
    virtual void moveTo(uintptr_t window, int x, int y) = 0;
    virtual void button(int button, bool down) = 0;           // 1 left, 2 middle, 3 right
    virtual void key(const std::string& name, bool down) = 0; // X keysym names: "w", "space", "Escape", "Alt_L"
    virtual void wheel(int steps) = 0;                        // positive scrolls up

    // Where the real mouse pointer is, in the window's pixels (may be outside it).
    virtual bool pointer(uintptr_t window, int& x, int& y) = 0;

    // The game's own pixel size (Screen.width/height). A resolution lower than the screen is
    // stretched over the whole fullscreen window, so window pixels are not the game's: moveTo and
    // pointer take and give the game's pixels and scale them to the window's.
    virtual void gameSize(int w, int h) { (void)w; (void)h; }
};

}  // namespace bvr
