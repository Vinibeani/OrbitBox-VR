#ifndef ORBITBOX_HEAD_MATH_H
#define ORBITBOX_HEAD_MATH_H

// Frames used everywhere in the client (same as OpenXR / ALVR):
//   Head:  x = right, y = up, z = towards the wearer, forward = -z.
//   World: y = up (gravity). Identity = looking along -z.

#include <cmath>
#include <cstdint>

namespace orbitbox {

struct Vec3d {
    double x = 0, y = 0, z = 0;
};

// Rotation quaternion. Orientations are world_from_head.
struct Quatd {
    double x = 0, y = 0, z = 0, w = 1;
};

inline Quatd operator*(const Quatd &a, const Quatd &b) {
    return {a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
            a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z};
}

inline Quatd conjugate(const Quatd &q) { return {-q.x, -q.y, -q.z, q.w}; }

// Returns false (and leaves q alone) for NaN, infinite or zero quaternions.
inline bool normalize(Quatd &q) {
    double n = std::sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
    if (!(n > 1e-6) || !(n < 1e6)) return false;
    q = {q.x / n, q.y / n, q.z / n, q.w / n};
    return true;
}

inline Vec3d rotate(const Quatd &q, const Vec3d &v) {
    Quatd r = q * Quatd{v.x, v.y, v.z, 0} * conjugate(q);
    return {r.x, r.y, r.z};
}

inline Quatd rotationY(double angle) { return {0, std::sin(angle / 2), 0, std::cos(angle / 2)}; }

// Rotation by the vector v (axis * angle, rad).
inline Quatd fromRotationVector(const Vec3d &v) {
    double a = std::sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
    if (a < 1e-9) return {};
    double s = std::sin(a / 2) / a;
    return {v.x * s, v.y * s, v.z * s, std::cos(a / 2)};
}

inline Vec3d toRotationVector(Quatd q) {
    if (q.w < 0) q = {-q.x, -q.y, -q.z, -q.w};   // shortest way round
    double n = std::sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
    if (n < 1e-9) return {};
    double k = 2 * std::atan2(n, q.w) / n;
    return {q.x * k, q.y * k, q.z * k};
}

// Heading: rotation about world up, positive to the left. When the wearer looks almost straight up
// or down the gaze has no horizontal direction, so the twist of the head about "up" is used.
inline double headingOf(const Quatd &q) {
    Vec3d f = rotate(q, {0, 0, -1});
    if (std::sqrt(f.x * f.x + f.z * f.z) >= 0.2) return std::atan2(-f.x, -f.z);
    return 2 * std::atan2(q.y, q.w);
}

}   // namespace orbitbox

#endif   // ORBITBOX_HEAD_MATH_H
