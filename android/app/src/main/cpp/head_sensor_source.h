#ifndef ORBITBOX_HEAD_SENSOR_SOURCE_H
#define ORBITBOX_HEAD_SENSOR_SOURCE_H

// Reads gyroscope and accelerometer through the NDK on its own thread and hands samples, in head
// axes for the phone in landscape (Surface.ROTATION_90), to a sink. Based on the sensor source by
// Rob Oates in PhoneVR pull request #458 (GPL-3.0).
//
// The uncalibrated gyro is preferred because the filter estimates the bias itself. Some phones list
// that sensor but never deliver events (suspected in issue #446), so after a second of silence the
// calibrated one is used instead.

#include <android/looper.h>
#include <android/sensor.h>
#include <atomic>
#include <thread>
#include <time.h>

#include "head_math.h"
#include "utils.h"

namespace orbitbox {

inline int64_t bootTimeNs() {
    timespec t = {};
    clock_gettime(CLOCK_BOOTTIME, &t);
    return (int64_t) t.tv_sec * 1000000000 + t.tv_nsec;
}

class HeadSensorSource {
public:
    struct Sink {
        virtual void onAccelerometer(const Vec3d &v) = 0;
        virtual void onGyroscope(const Vec3d &v, int64_t timestampNs) = 0;
        virtual ~Sink() = default;
    };

    enum Status { kStopped = 0, kUncalibrated = 1, kCalibrated = 2, kNoData = 3, kMissing = 4 };

    ~HeadSensorSource() { stop(); }

    void start(Sink *sink) {
        if (running_.exchange(true)) return;
        sink_ = sink;
        thread_ = std::thread([this] { run(); });
    }

    void stop() {
        if (!running_.exchange(false)) return;
        if (thread_.joinable()) thread_.join();
        status_ = kStopped;
    }

    Status status() const { return status_; }

private:
    static constexpr int kLooperId = 3;
    static constexpr int kPeriodUs = 5000;   // 200 Hz, the most Android 12+ allows without asking
    static constexpr int64_t kSilenceNs = 1000000000;

    std::thread thread_;
    std::atomic<bool> running_{false};
    std::atomic<Status> status_{kStopped};
    Sink *sink_ = nullptr;

    static Vec3d toHead(const ASensorEvent &e) { return {-e.data[1], e.data[0], e.data[2]}; }

    static void enable(ASensorEventQueue *queue, const ASensor *sensor) {
        ASensorEventQueue_enableSensor(queue, sensor);
        ASensorEventQueue_setEventRate(queue, sensor, kPeriodUs);
    }

    void run() {
        ALooper *looper = ALooper_prepare(ALOOPER_PREPARE_ALLOW_NON_CALLBACKS);
        ASensorManager *manager = ASensorManager_getInstanceForPackage("orbitbox.vr");
        const ASensor *uncalibrated =
            ASensorManager_getDefaultSensor(manager, ASENSOR_TYPE_GYROSCOPE_UNCALIBRATED);
        const ASensor *calibrated = ASensorManager_getDefaultSensor(manager, ASENSOR_TYPE_GYROSCOPE);
        const ASensor *accel = ASensorManager_getDefaultSensor(manager, ASENSOR_TYPE_ACCELEROMETER);
        const ASensor *gyro = uncalibrated ? uncalibrated : calibrated;
        ASensorEventQueue *queue =
            gyro && accel
                ? ASensorManager_createEventQueue(manager, looper, kLooperId, nullptr, nullptr)
                : nullptr;
        if (!queue) {
            error("no usable gyroscope/accelerometer");
            status_ = kMissing;
            return;
        }
        enable(queue, accel);
        enable(queue, gyro);

        int64_t lastGyroNs = bootTimeNs();
        int64_t clockOffsetNs = 0;
        bool clockChecked = false;
        while (running_) {
            ALooper_pollOnce(100, nullptr, nullptr, nullptr);
            int64_t now = bootTimeNs();
            ASensorEvent ev[32];
            ssize_t n;
            while ((n = ASensorEventQueue_getEvents(queue, ev, 32)) > 0) {
                for (ssize_t i = 0; i < n; i++) {
                    if (ev[i].type == ASENSOR_TYPE_ACCELEROMETER) {
                        sink_->onAccelerometer(toHead(ev[i]));
                        continue;
                    }
                    if (!clockChecked) {
                        // Timestamps should be CLOCK_BOOTTIME; a few phones use another clock.
                        int64_t diff = now - ev[i].timestamp;
                        if (diff > kSilenceNs || diff < -kSilenceNs) clockOffsetNs = diff;
                        clockChecked = true;
                        info("gyroscope running, uncalibrated=%d, clock offset %lld ms",
                             gyro == uncalibrated,
                             (long long) (clockOffsetNs / 1000000));
                    }
                    lastGyroNs = now;
                    status_ = gyro == uncalibrated ? kUncalibrated : kCalibrated;
                    sink_->onGyroscope(toHead(ev[i]), ev[i].timestamp + clockOffsetNs);
                }
            }
            if (now - lastGyroNs > kSilenceNs) {
                status_ = kNoData;
                lastGyroNs = now;
                if (calibrated && gyro != calibrated) {
                    error("uncalibrated gyroscope is silent, switching to the calibrated one");
                    ASensorEventQueue_disableSensor(queue, gyro);
                    gyro = calibrated;
                    clockChecked = false;
                    enable(queue, gyro);
                }
            }
        }
        ASensorEventQueue_disableSensor(queue, gyro);
        ASensorEventQueue_disableSensor(queue, accel);
        ASensorManager_destroyEventQueue(manager, queue);
    }
};

}   // namespace orbitbox

#endif   // ORBITBOX_HEAD_SENSOR_SOURCE_H
