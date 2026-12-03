// Buttons of one group composed into one texture (docs/DESIGN-BUTTONS.md): the layout of the
// slots, which slot a point of the texture is in, and where a ray meets a cylinder layer.
// Plain arithmetic, header-only, so it can be checked on its own.
#pragma once

#include "common.h"
#include "xr_math.h"

#include <algorithm>
#include <cmath>
#include <vector>

namespace bvr {

// One button in its group's texture.
struct PaneSlot {
    Rect tex;   // its place in the group texture, pixels, top-left origin
    Rect rect;  // the button in the game's full-size interface: where input goes
};

// Places boxes of the given sizes left to right in rows, a new row when the next would
// pass `maxWidth` (a row always takes at least one box), `gap` pixels between. Boxes in a
// row are centred on it vertically. Gives each box's rectangle and the size of the whole.
inline void layoutRows(const std::vector<std::pair<int, int>>& sizes, int maxWidth, int gap, std::vector<Rect>& out,
                       int& totalW, int& totalH) {
    out.assign(sizes.size(), Rect{});
    totalW = totalH = 0;
    size_t rowStart = 0;
    int x = 0, rowH = 0, y = 0;
    auto endRow = [&](size_t end) {
        for (size_t i = rowStart; i < end; i++) out[i].y = y + (rowH - sizes[i].second) / 2;
        if (end > rowStart) {
            totalH = y + rowH;
            y += rowH + gap;
        }
        rowStart = end;
        x = 0;
        rowH = 0;
    };
    for (size_t i = 0; i < sizes.size(); i++) {
        int w = std::max(sizes[i].first, 1), h = std::max(sizes[i].second, 1);
        if (x > 0 && x + w > maxWidth) endRow(i);
        out[i] = Rect{x, 0, w, h};
        x += w + gap;
        rowH = std::max(rowH, h);
        totalW = std::max(totalW, x - gap);
    }
    endRow(sizes.size());
}

// Buttons along half-circles, left to right like a rainbow, all upright: the first arc holds as
// many as fit a half-circle of `radius` pixels, the next arc (radius plus a row) the rest, and so
// on outwards. The texture is the bounding box; the space between buttons is left see-through.
inline void layoutFan(const std::vector<std::pair<int, int>>& sizes, int radius, int gap, std::vector<Rect>& out,
                      int& totalW, int& totalH) {
    out.assign(sizes.size(), Rect{});
    totalW = totalH = 0;
    if (sizes.empty()) return;
    int maxW = 1, maxH = 1;
    for (const auto& s : sizes) maxW = std::max(maxW, s.first), maxH = std::max(maxH, s.second);
    // Buttons turned along a curve take up to their diagonal, along it and across it.
    const float diag = std::sqrt(float(maxW) * maxW + float(maxH) * maxH);
    const float kPi = 3.14159265f;
    std::vector<std::vector<size_t>> arcs;
    std::vector<float> radii;
    float r = float(std::max(radius, maxW));
    size_t i = 0;
    while (i < sizes.size()) {
        // How many fit along this half-circle, each taking its width plus the gap.
        float length = kPi * r, used = 0;
        std::vector<size_t> arc;
        while (i < sizes.size() && (arc.empty() || used + diag + gap <= length)) {
            used += diag + gap;
            arc.push_back(i++);
        }
        arcs.push_back(arc);
        radii.push_back(r);
        r += diag + gap;
    }
    // Centre of every arc: the bottom middle of the texture, with room for the outermost arc.
    const float outer = radii.back();
    const float cx = outer + maxW / 2.0f, cy = outer + maxH / 2.0f;
    for (size_t a = 0; a < arcs.size(); a++) {
        const std::vector<size_t>& arc = arcs[a];
        for (size_t k = 0; k < arc.size(); k++) {
            // Left (angle pi) to right (angle 0), evenly spread, ends inset by half a step.
            float t = arc.size() == 1 ? 0.5f : (k + 0.5f) / float(arc.size());
            float angle = kPi * (1.0f - t);
            float x = cx + radii[a] * std::cos(angle), y = cy - radii[a] * std::sin(angle);
            const auto& s = sizes[arc[k]];
            out[arc[k]] = Rect{int(x - s.first / 2.0f), int(y - s.second / 2.0f), std::max(s.first, 1), std::max(s.second, 1)};
        }
    }
    totalW = int(2 * cx);
    totalH = int(cy + maxH / 2.0f) + 1;
}

// The slot holding texture pixel (px, py), or -1.
inline int slotAt(const std::vector<PaneSlot>& slots, float px, float py) {
    for (size_t i = 0; i < slots.size(); i++) {
        const Rect& r = slots[i].tex;
        if (px >= r.x && py >= r.y && px < r.x + r.w && py < r.y + r.h) return int(i);
    }
    return -1;
}

// The window pixel under texture pixel (px, py) of slot s: its offset into the tile, applied to
// the button's rectangle (tile and rectangle may differ in size; the offset scales).
inline void slotWindowPixel(const PaneSlot& s, float px, float py, int& x, int& y) {
    float fx = (px - s.tex.x) / float(std::max(s.tex.w, 1)), fy = (py - s.tex.y) / float(std::max(s.tex.h, 1));
    x = s.rect.x + int(fx * float(s.rect.w));
    y = s.rect.y + int(fy * float(s.rect.h));
    x = std::min(std::max(x, s.rect.x), s.rect.x + std::max(s.rect.w - 1, 0));
    y = std::min(std::max(y, s.rect.y), s.rect.y + std::max(s.rect.h - 1, 0));
}

// Where a ray (origin, direction, in the cylinder layer's own frame: axis +Y through the origin,
// the visible arc centred on -Z) meets the inside of the arc. XR_KHR_composition_layer_cylinder
// shows the inner face only, so the one hit that counts is where the ray leaves the circle.
// `angle`: central angle of the arc, `height`: its extent along Y. On a hit: t along the ray,
// phi the angle from -Z (positive towards +X), y the height. The arc length is radius * phi.
inline bool rayCylinder(V3 o, V3 d, float radius, float angle, float height, float& t, float& phi, float& y) {
    float a = d.x * d.x + d.z * d.z;
    if (a < 1e-8f) return false;  // along the axis
    float b = 2 * (o.x * d.x + o.z * d.z);
    float c = o.x * o.x + o.z * o.z - radius * radius;
    float disc = b * b - 4 * a * c;
    if (disc < 0) return false;
    float root = std::sqrt(disc);
    float t2 = (-b + root) / (2 * a);  // leaving the circle
    if (t2 <= 0) return false;
    V3 p = add(o, mul(d, t2));
    phi = std::atan2(p.x, -p.z);
    y = p.y;
    if (std::fabs(phi) > angle / 2 || std::fabs(y) > height / 2) return false;
    t = t2;
    return true;
}

}  // namespace bvr
