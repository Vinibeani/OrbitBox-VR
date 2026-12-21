#ifndef ORBITBOX_HEAD_ORIENTATION_FILTER_H
#define ORBITBOX_HEAD_ORIENTATION_FILTER_H

// 3DoF head orientation: Mahony complementary filter plus a stillness-based gyro bias estimator.
// Derived from the filter by Rob Oates in PhoneVR pull request #458 (GPL-3.0). Changes here:
// recentering moved out (recenter_origin.h), no locking, angular velocity and drift are exposed,
// smoothing and bias correction have levels.
//
// Why the bias estimator exists: a gyro reads a small constant offset when still; integrating it
// makes the yaw turn slowly forever. Gravity corrects pitch and roll, nothing corrects yaw, so the
// offset has to be measured: while the head has been still for about half a second, the mean gyro
// reading IS the offset.
//
// Input: gyro (rad/s) and accelerometer (m/s^2, gravity included) in the head frame.
// Not thread safe: the caller holds a lock.

#include <algorithm>

#include "head_math.h"

namespace orbitbox {

class HeadOrientationFilter {
public:
    // smoothing: 0 none, 1 light, 2 strong (steadier when slow, a little behind when turning).
    // drift: 0 uncorrected gyro, 1 normal, 2 follows the bias faster and holds the view while the
    // head is still.
    void setLevels(int smoothing, int drift) {
        if (smoothing != smoothing_) smooth_ = q_;
        smoothing_ = smoothing;
        drift_ = drift;
        bias_.alpha = drift == 2 ? 0.3 : 0.1;
    }

    void onAccelerometer(const Vec3d &a) {
        accel_ = a;
        hasAccel_ = true;
    }

    // Main step: call for every gyro sample.
    void onGyroscope(const Vec3d &gyro, int64_t timestampNs) {
        double aMag =
            std::sqrt(accel_.x * accel_.x + accel_.y * accel_.y + accel_.z * accel_.z);
        if (!hasAccel_ || !(aMag > 1e-3) || !std::isfinite(gyro.x + gyro.y + gyro.z)) return;
        if (!initialised_) {
            initFromAccel(aMag);
            lastTs_ = timestampNs;
            initialised_ = true;
            return;
        }
        double dt = (double) (timestampNs - lastTs_) * 1e-9;
        if (dt <= 0.0) return;   // duplicated or reordered sample
        lastTs_ = timestampNs;
        if (dt > 0.1) return;    // pause: do not integrate across it

        bias_.push(gyro, aMag);
        rate_ = gyro;
        if (drift_ > 0)
            rate_ = {gyro.x - bias_.b[0], gyro.y - bias_.b[1], gyro.z - bias_.b[2]};
        // The estimator notices a turn only after a while, so the speed of this instant counts too.
        if (drift_ == 2 && bias_.still && speed() < kHoldBelow) rate_ = {};

        Vec3d w = rate_;
        // Accelerometer error (measured up x estimated up), weighted down while accelerating.
        double weight = std::max(0.0, 1.0 - std::fabs(aMag - kGravity) / kAccelTolerance);
        Vec3d v = rotate(conjugate(q_), {0, 1, 0});
        Vec3d n{accel_.x / aMag, accel_.y / aMag, accel_.z / aMag};
        w.x += kGain * weight * (n.y * v.z - n.z * v.y);
        w.y += kGain * weight * (n.z * v.x - n.x * v.z);
        w.z += kGain * weight * (n.x * v.y - n.y * v.x);

        q_ = q_ * fromRotationVector({w.x * dt, w.y * dt, w.z * dt});
        normalize(q_);
        if (smoothing_ > 0) follow(dt);
        updateDrift(timestampNs);
    }

    bool ready() const { return initialised_; }

    // Orientation at timestampNs, extrapolated from the last sample (100 ms at most).
    Quatd orientationAt(int64_t timestampNs) const {
        double dt = std::clamp((double) (timestampNs - lastTs_) * 1e-9, 0.0, 0.1);
        return (smoothing_ > 0 ? smooth_ : q_) *
               fromRotationVector({rate_.x * dt, rate_.y * dt, rate_.z * dt});
    }

    // Bias-corrected angular velocity in the head frame, rad/s.
    Vec3d angularVelocity() const { return rate_; }

    // Start over after a pause. Keeps the gyro bias.
    void restart() {
        initialised_ = hasAccel_ = false;
        q_ = {};
        rate_ = {};
        stillSinceNs_ = 0;
    }

    Vec3d gyroBias() const { return {bias_.b[0], bias_.b[1], bias_.b[2]}; }
    bool biasReady() const { return bias_.ready; }
    bool still() const { return bias_.still; }
    void setGyroBias(const Vec3d &b) {
        if (!(std::fabs(b.x) + std::fabs(b.y) + std::fabs(b.z) < 0.5)) return;   // also NaN
        bias_.b[0] = b.x;
        bias_.b[1] = b.y;
        bias_.b[2] = b.z;
        bias_.ready = true;
    }

    // Yaw drift in degrees per minute, measured while the phone lies still. NaN until a still
    // period of at least 10 s has been seen.
    double driftDegPerMin() const { return driftDegPerMin_; }

private:
    static constexpr double kGravity = 9.80665;
    static constexpr double kGain = 1.0;              // accelerometer -> pitch/roll, 1/s
    static constexpr double kAccelTolerance = 3.0;    // m/s^2 away from g where its weight is 0
    static constexpr double kHoldBelow = 0.02;        // rad/s, above the noise of a phone's gyro
    static constexpr double kDeg = 180.0 / 3.14159265358979323846;

    double speed() const {
        return std::sqrt(rate_.x * rate_.x + rate_.y * rate_.y + rate_.z * rate_.z);
    }

    void initFromAccel(double aMag) {
        double ux = accel_.x / aMag, uy = accel_.y / aMag, uz = accel_.z / aMag;
        // Shortest rotation taking the measured "up" (head frame) onto world +y.
        q_ = 1.0 + uy < 1e-6 ? Quatd{1, 0, 0, 0} : Quatd{-uz, 0, ux, 1.0 + uy};
        normalize(q_);
        smooth_ = q_;
    }

    // Low-pass whose cutoff rises with the speed of the head: trembling is slow and small, and a
    // real turn must not lag.
    void follow(double dt) {
        double cutoffHz = smoothing_ == 1 ? 5 + 20 * speed() : 1.5 + 10 * speed();
        double part = 1 - std::exp(-2 * 3.14159265358979323846 * cutoffHz * dt);
        Vec3d step = toRotationVector(conjugate(smooth_) * q_);
        smooth_ = smooth_ * fromRotationVector({step.x * part, step.y * part, step.z * part});
        normalize(smooth_);
    }

    void updateDrift(int64_t ts) {
        if (!bias_.still) {
            stillSinceNs_ = 0;
            return;
        }
        double yaw = headingOf(q_);
        if (stillSinceNs_ == 0) {
            stillSinceNs_ = ts;
            stillYaw_ = yaw;
            return;
        }
        double seconds = (double) (ts - stillSinceNs_) * 1e-9;
        if (seconds >= 10.0) {
            double d = std::remainder(yaw - stillYaw_, 2 * 3.14159265358979323846);
            driftDegPerMin_ = d * kDeg * 60.0 / seconds;
        }
    }

    // Works on the raw gyro. O(1) per sample: ring buffer with running sums.
    struct BiasEstimator {
        double b[3] = {0, 0, 0};   // rad/s
        bool ready = false;
        bool still = false;
        double alpha = 0.1;   // how much of each still period counts

        void push(const Vec3d &gyro, double aMag) {
            double s[4] = {gyro.x, gyro.y, gyro.z, aMag};
            for (int i = 0; i < 4; i++) {
                double old = count == kWindow ? buf[i][idx] : 0.0;
                sum[i] += s[i] - old;
                sumSq[i] += s[i] * s[i] - old * old;
                buf[i][idx] = s[i];
            }
            if (count < kWindow) count++;
            if (++idx == kWindow) {
                idx = 0;
                for (int i = 0; i < 4; i++) {   // stop rounding errors from piling up
                    sum[i] = sumSq[i] = 0;
                    for (double v : buf[i]) {
                        sum[i] += v;
                        sumSq[i] += v * v;
                    }
                }
            }
            sinceUsed++;
            if (count < kWindow || ++sinceEval < kWindow / 4) return;
            sinceEval = 0;
            evaluate();
        }

    private:
        static constexpr int kWindow = 100;          // ~0.5 s at 200 Hz
        static constexpr int kRebaseEvaluations = 40;   // ~5 s
        static constexpr double kStillGyroStd = 0.6 / kDeg;
        static constexpr double kStillAccelStd = 0.12;       // m/s^2
        static constexpr double kStillAccelMeanTol = 0.4;    // m/s^2
        static constexpr double kFirstMeanMax = 5.0 / kDeg;
        static constexpr double kLaterMeanMax = 1.5 / kDeg;

        double buf[4][kWindow] = {};
        double sum[4] = {}, sumSq[4] = {};
        int idx = 0, count = 0, sinceEval = 0, sinceUsed = 0, streak = 0;

        void evaluate() {
            double mean[4], var[4];
            for (int i = 0; i < 4; i++) {
                mean[i] = sum[i] / kWindow;
                var[i] = sumSq[i] / kWindow - mean[i] * mean[i];
            }
            still = std::fabs(mean[3] - kGravity) <= kStillAccelMeanTol &&
                    var[3] <= kStillAccelStd * kStillAccelStd;
            bool meanOk = true;
            for (int i = 0; i < 3; i++) {
                still = still && var[i] <= kStillGyroStd * kStillGyroStd;
                if (std::fabs(mean[i] - (ready ? b[i] : 0.0)) >
                    (ready ? kLaterMeanMax : kFirstMeanMax))
                    meanOk = false;
            }
            // A slow steady turn looks "still" too; only trust it as bias after ~5 s of it.
            if (!meanOk) still = false;
            bool steady = still || (!meanOk && var[0] <= kStillGyroStd * kStillGyroStd &&
                                    var[1] <= kStillGyroStd * kStillGyroStd &&
                                    var[2] <= kStillGyroStd * kStillGyroStd &&
                                    var[3] <= kStillAccelStd * kStillAccelStd);
            if (!steady) {
                streak = 0;
                return;
            }
            bool rebase = false;
            if (!meanOk) {
                if (++streak < kRebaseEvaluations) return;
                rebase = true;
            }
            if (ready && !rebase && sinceUsed < kWindow) return;   // do not reuse samples
            double part = !ready || rebase ? 1.0 : alpha;
            for (int i = 0; i < 3; i++) b[i] += part * (mean[i] - b[i]);
            ready = true;
            sinceUsed = 0;
            streak = 0;
        }
    };

    BiasEstimator bias_;
    Quatd q_, smooth_;
    int smoothing_ = 0, drift_ = 1;
    Vec3d accel_, rate_;
    int64_t lastTs_ = 0;
    bool hasAccel_ = false, initialised_ = false;
    int64_t stillSinceNs_ = 0;
    double stillYaw_ = 0;
    double driftDegPerMin_ = std::nan("");
};

}   // namespace orbitbox

#endif   // ORBITBOX_HEAD_ORIENTATION_FILTER_H
