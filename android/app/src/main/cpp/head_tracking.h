#ifndef ORBITBOX_HEAD_TRACKING_H
#define ORBITBOX_HEAD_TRACKING_H

// Thread-safe front of head tracking: sensors -> filter (or Cardboard's tracker) -> origin.

#include <mutex>

#include "cardboard.h"
#include "head_orientation_filter.h"
#include "head_sensor_source.h"
#include "recenter_origin.h"

namespace orbitbox {

class HeadTracking : HeadSensorSource::Sink {
public:
    struct Diagnostics {
        Quatd raw, corrected;
        Vec3d biasDps;
        bool still, biasReady;
        double driftDegPerMin;
        int sensorStatus;
        uint32_t gyroSamples, recenters;
    };

    ~HeadTracking() override { stop(); }

    void create() { cardboard_ = CardboardHeadTracker_create(); }

    void destroy() {
        stop();
        std::lock_guard<std::mutex> lock(mutex_);
        if (cardboard_) CardboardHeadTracker_destroy(cardboard_);
        cardboard_ = nullptr;
    }

    // Only one tracker runs at a time. The heading is arbitrary after a pause, so the first pose
    // becomes "straight ahead".
    void start(bool useCardboard) {
        stop();
        {
            std::lock_guard<std::mutex> lock(mutex_);
            useCardboard_ = useCardboard;
            centerOnFirstPose_ = true;
            filter_.restart();
        }
        if (useCardboard) {
            CardboardHeadTracker_resume(cardboard_);
        } else {
            sensors_.start(this);
        }
        running_ = true;
    }

    void stop() {
        if (!running_) return;
        running_ = false;
        if (useCardboard_) {
            CardboardHeadTracker_pause(cardboard_);
        } else {
            sensors_.stop();
        }
    }

    void setFilterLevels(int smoothing, int drift) {
        std::lock_guard<std::mutex> lock(mutex_);
        filter_.setLevels(smoothing, drift);
    }

    // Android's reverse landscape: same phone, turned 180 degrees about the viewing axis.
    void setReverseLandscape(bool reverse) {
        std::lock_guard<std::mutex> lock(mutex_);
        reverse_ = reverse;
    }

    // Pose at timestampNs with the world-frame angular velocity ALVR uses for its prediction.
    bool sample(int64_t timestampNs, Quatd &orientation, Vec3d &angularVelocity) {
        std::lock_guard<std::mutex> lock(mutex_);
        Quatd raw, next;
        if (!rawAt(timestampNs, raw) || !rawAt(timestampNs + 10000000, next)) return false;
        centerIfNeeded(raw, timestampNs);
        Quatd origin = origin_.originForPose(timestampNs);
        orientation = origin * raw;
        normalize(orientation);
        Vec3d step = toRotationVector((origin * next) * conjugate(orientation));
        angularVelocity = {step.x * 100, step.y * 100, step.z * 100};
        return true;
    }

    // Where the head will be at displayNs, in the origin that was active at frameNs.
    Quatd forDisplay(int64_t frameNs, int64_t displayNs) {
        std::lock_guard<std::mutex> lock(mutex_);
        Quatd raw;
        if (!rawAt(displayNs, raw)) return {};
        centerIfNeeded(raw, frameNs);
        Quatd q = origin_.originAt(frameNs) * raw;
        normalize(q);
        return q;
    }

    bool recenter(RecenterMode mode) {
        std::lock_guard<std::mutex> lock(mutex_);
        int64_t now = bootTimeNs();
        Quatd raw;
        if (!rawAt(now, raw) || !origin_.recenter(mode, raw, now)) return false;
        centerOnFirstPose_ = false;
        recenters_++;
        return true;
    }

    // Only worth keeping for the uncalibrated sensor: Android corrects the other one itself.
    Vec3d gyroBias() {
        std::lock_guard<std::mutex> lock(mutex_);
        bool own = sensors_.status() == HeadSensorSource::kUncalibrated;
        return own && filter_.biasReady() ? filter_.gyroBias() : Vec3d{};
    }
    void setGyroBias(const Vec3d &bias) {
        std::lock_guard<std::mutex> lock(mutex_);
        filter_.setGyroBias(bias);
    }

    Diagnostics diagnostics() {
        std::lock_guard<std::mutex> lock(mutex_);
        Diagnostics d = {};
        if (!rawAt(bootTimeNs(), d.raw)) d.raw = {};
        d.corrected = origin_.current() * d.raw;
        constexpr double kDeg = 57.29577951308232;
        Vec3d b = filter_.gyroBias();
        d.biasDps = {b.x * kDeg, b.y * kDeg, b.z * kDeg};
        d.still = filter_.still();
        d.biasReady = filter_.biasReady();
        d.driftDegPerMin = filter_.driftDegPerMin();
        d.sensorStatus = useCardboard_ ? -1 : sensors_.status();
        d.gyroSamples = gyroSamples_;
        d.recenters = recenters_;
        return d;
    }

private:
    void onAccelerometer(const Vec3d &v) override {
        std::lock_guard<std::mutex> lock(mutex_);
        filter_.onAccelerometer(v);
    }
    void onGyroscope(const Vec3d &v, int64_t timestampNs) override {
        std::lock_guard<std::mutex> lock(mutex_);
        filter_.onGyroscope(v, timestampNs);
        gyroSamples_++;
    }

    void centerIfNeeded(const Quatd &raw, int64_t ns) {
        if (centerOnFirstPose_) centerOnFirstPose_ = !origin_.recenter(RecenterMode::Yaw, raw, ns);
    }

    bool rawAt(int64_t timestampNs, Quatd &out) {
        if (useCardboard_) {
            if (!cardboard_) return false;
            float p[3], q[4];
            CardboardHeadTracker_getPose(
                cardboard_, timestampNs, reverse_ ? kLandscapeRight : kLandscapeLeft, p, q);
            out = conjugate({q[0], q[1], q[2], q[3]});   // Cardboard returns head_from_world
            return normalize(out);
        }
        if (!filter_.ready()) return false;
        out = filter_.orientationAt(timestampNs);
        if (reverse_) out = out * Quatd{0, 0, 1, 0};
        return normalize(out);
    }

    std::mutex mutex_;
    HeadOrientationFilter filter_;
    RecenterOrigin origin_;
    HeadSensorSource sensors_;
    CardboardHeadTracker *cardboard_ = nullptr;
    bool useCardboard_ = false, reverse_ = false, running_ = false, centerOnFirstPose_ = true;
    uint32_t gyroSamples_ = 0, recenters_ = 0;
};

}   // namespace orbitbox

#endif   // ORBITBOX_HEAD_TRACKING_H
