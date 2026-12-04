// Reads regions of the Besiege window over X11 (XShm when available). On a
// Wayland desktop Besiege runs under XWayland, which answers the same calls.
#pragma once

#include "common.h"

#include <memory>
#include <string>

namespace bvr {

class X11Capture {
public:
    X11Capture();
    ~X11Capture();

    bool open();

    // Finds (or re-checks) the game window: WM_CLASS containing `match`, or a
    // window titled exactly `match`, case-insensitive. Cheap when already found.
    bool attach(const std::string& match);
    bool attached() const;
    uintptr_t window() const;
    int width() const;
    int height() const;

    // Copies a window region into slot `slot` (0..kSlots-1) and returns its BGRA
    // pixels, or null. `stride` is bytes per row. Valid until the next grab of that slot.
    // A slot keeps its shared memory while the region's size stays the same, so give
    // each regularly grabbed region its own.
    static constexpr int kSlots = 36;  // 4 fixed, the rest one per menu tile: past it a menu was dropped
    const uint8_t* grab(int slot, const Rect& region, int& stride);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
