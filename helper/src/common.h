// Types shared by the helper's parts. Wire format: docs/PROTOCOL.md.
#pragma once

#include <cstddef>
#include <cstdint>

namespace bvr {

inline constexpr uint32_t kMagic = 0x31525642;  // "BVR1", little-endian
inline constexpr size_t kPayloadSize = 112;
inline constexpr uint32_t kFlagTracking = 1;

// Window pixels, top-left origin.
struct Rect {
    int x = 0, y = 0, w = 0, h = 0;
    bool empty() const { return w <= 0 || h <= 0; }
    int right() const { return x + w; }
    int bottom() const { return y + h; }
};

inline Rect unite(const Rect& a, const Rect& b) {
    if (a.empty()) return b;
    if (b.empty()) return a;
    int x = a.x < b.x ? a.x : b.x, y = a.y < b.y ? a.y : b.y;
    int r = a.right() > b.right() ? a.right() : b.right();
    int btm = a.bottom() > b.bottom() ? a.bottom() : b.bottom();
    return Rect{x, y, r - x, btm - y};
}

// Where the mod put each part of the VR frame in its window; sent with every request.
struct Layout {
    int winW = 0, winH = 0;
    Rect left, right, panel;
    int stampX = 0, stampY = 0, cell = 8, bits = 64;

    bool valid() const { return winW > 0 && winH > 0 && !left.empty() && !right.empty() && cell > 0 && bits == 64; }
    Rect stamp() const { return Rect{stampX, stampY, cell * bits, cell}; }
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

}  // namespace bvr
