// Small pose arithmetic for placing quads: OpenXR's right-handed spaces, -Z forward,
// a quad's front facing +Z.
#pragma once

#include <openxr/openxr.h>

#include <cmath>

namespace bvr {

struct V3 {
    float x, y, z;
};

inline V3 add(V3 a, V3 b) { return {a.x + b.x, a.y + b.y, a.z + b.z}; }
inline V3 sub(V3 a, V3 b) { return {a.x - b.x, a.y - b.y, a.z - b.z}; }
inline V3 mul(V3 a, float s) { return {a.x * s, a.y * s, a.z * s}; }
inline float dot(V3 a, V3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
inline float length(V3 a) { return std::sqrt(dot(a, a)); }
inline V3 cross(V3 a, V3 b) { return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x}; }
inline V3 of(const XrVector3f& v) { return {v.x, v.y, v.z}; }
inline XrVector3f xr(V3 v) { return {v.x, v.y, v.z}; }

inline V3 rotate(const XrQuaternionf& q, V3 v) {
    V3 u{q.x, q.y, q.z};
    V3 t = mul(cross(u, v), 2.0f);
    return add(add(v, mul(t, q.w)), cross(u, t));
}

inline XrQuaternionf conjugate(const XrQuaternionf& q) { return {-q.x, -q.y, -q.z, q.w}; }

inline XrQuaternionf multiply(const XrQuaternionf& a, const XrQuaternionf& b) {
    return {a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y, a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
            a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w, a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z};
}

// b expressed in a's frame, taken out to the frame a is in.
inline XrPosef compose(const XrPosef& a, const XrPosef& b) {
    XrPosef out;
    out.orientation = multiply(a.orientation, b.orientation);
    out.position = xr(add(of(a.position), rotate(a.orientation, of(b.position))));
    return out;
}

inline XrPosef inverse(const XrPosef& a) {
    XrPosef out;
    out.orientation = conjugate(a.orientation);
    out.position = xr(rotate(out.orientation, mul(of(a.position), -1.0f)));
    return out;
}

// Upright orientation whose front (+Z) points from `from` towards `to`.
inline XrQuaternionf facing(V3 from, V3 to) {
    V3 d = sub(to, from);
    float len = length(d);
    if (len < 1e-5f) return {0, 0, 0, 1};
    d = mul(d, 1.0f / len);
    float yaw = std::atan2(d.x, d.z);
    float pitch = std::asin(d.y < -1 ? 1.0f : d.y > 1 ? -1.0f : -d.y);
    XrQuaternionf qy{0, std::sin(yaw / 2), 0, std::cos(yaw / 2)};
    XrQuaternionf qx{std::sin(pitch / 2), 0, 0, std::cos(pitch / 2)};
    return multiply(qy, qx);
}

inline V3 normalize(V3 a) {
    float len = length(a);
    return len > 1e-6f ? mul(a, 1.0f / len) : V3{0, 0, 0};
}

// The rotation taking the unit axes to three orthonormal ones (right-handed: x = y cross z).
inline XrQuaternionf fromBasis(V3 x, V3 y, V3 z) {
    float trace = x.x + y.y + z.z;
    XrQuaternionf q;
    if (trace > 0) {
        float s = 0.5f / std::sqrt(trace + 1.0f);
        q = {(y.z - z.y) * s, (z.x - x.z) * s, (x.y - y.x) * s, 0.25f / s};
    } else if (x.x > y.y && x.x > z.z) {
        float s = 2.0f * std::sqrt(1.0f + x.x - y.y - z.z);
        q = {0.25f * s, (x.y + y.x) / s, (z.x + x.z) / s, (y.z - z.y) / s};
    } else if (y.y > z.z) {
        float s = 2.0f * std::sqrt(1.0f + y.y - x.x - z.z);
        q = {(x.y + y.x) / s, 0.25f * s, (y.z + z.y) / s, (z.x - x.z) / s};
    } else {
        float s = 2.0f * std::sqrt(1.0f + z.z - x.x - y.y);
        q = {(z.x + x.z) / s, (y.z + z.y) / s, 0.25f * s, (x.y - y.x) / s};
    }
    return q;
}

// A point `dist` ahead of a viewer, turned `yaw` right and `pitch` up (radians).
inline V3 ahead(float yaw, float pitch, float dist) {
    return {std::sin(yaw) * std::cos(pitch) * dist, std::sin(pitch) * dist, -std::cos(yaw) * std::cos(pitch) * dist};
}

}  // namespace bvr
