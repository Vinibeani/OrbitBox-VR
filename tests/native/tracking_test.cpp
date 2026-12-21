// Unit tests for the tracking maths of the Android client. Pure C++, no phone needed.
//   Linux/macOS: g++ -std=c++17 -I<cpp dir> tracking_test.cpp -o t && ./t
//   Anywhere:    node run-wasm.mjs   (uses the clang of the Android NDK)

#include "frame_stats.h"
#include "head_orientation_filter.h"
#include "hud_text.h"
#include "recenter_origin.h"
#include "viewer_params.h"

#ifdef __wasm__
extern "C" void report(const char *name, double actual, double expected);
#else
#include <cstdio>
static void report(const char *name, double actual, double expected) {
    printf("FAIL %s: got %g, expected %g\n", name, actual, expected);
}
#endif

using namespace orbitbox;

// Stand-in for the Cardboard SDK, with the same ownership of the buffers.
namespace {
uint8_t savedViewer[] = {1, 2, 3}, defaultViewer[] = {7, 8};
int savedSize = 0, freedSaved = 0, freedDefault = 0;
}   // namespace
extern "C" {
void CardboardQrCode_getSavedDeviceParams(uint8_t **buffer, int *size) {
    *buffer = savedSize ? savedViewer : nullptr;
    *size = savedSize;
}
void CardboardQrCode_getCardboardV1DeviceParams(uint8_t **buffer, int *size) {
    *buffer = defaultViewer;
    *size = sizeof(defaultViewer);
}
void CardboardQrCode_destroy(const uint8_t *buffer) {
    (buffer == defaultViewer ? freedDefault : freedSaved)++;
}
}

namespace {

const double PI = 3.14159265358979323846;
const double DEG = PI / 180;
int checks = 0, failures = 0;

void near(const char *name, double actual, double expected, double tol) {
    checks++;
    if (!(std::fabs(actual - expected) <= tol)) {
        failures++;
        report(name, actual, expected);
    }
}
void isTrue(const char *name, bool ok) { near(name, ok, 1, 0); }

double angleBetween(const Quatd &a, const Quatd &b) {
    Vec3d v = toRotationVector(conjugate(a) * b);
    return std::sqrt(v.x * v.x + v.y * v.y + v.z * v.z) / DEG;
}

Quatd ypr(double yaw, double pitch, double roll) {
    return rotationY(yaw * DEG) * fromRotationVector({pitch * DEG, 0, 0}) *
           fromRotationVector({0, 0, roll * DEG});
}

double headingDiff(const Quatd &q, double expectedDeg) {
    return std::fabs(std::remainder(headingOf(q) - expectedDeg * DEG, 2 * PI)) / DEG;
}

void testYawRecenter() {
    for (double yaw : {0., 90., -90., 180., -180., 179.5, -179.5, 45., 725.}) {
        for (double pitch : {0., 30., -45., 70.}) {
            for (double roll : {0., 20., -35.}) {
                RecenterOrigin o;
                Quatd raw = ypr(yaw, pitch, roll);
                isTrue("recenter accepted", o.recenter(RecenterMode::Yaw, raw, 100));
                Quatd q = o.originForPose(200) * raw;
                near("heading is zero after recenter", headingDiff(q, 0), 0, 1e-6);
                near("pitch and roll are kept", angleBetween(q, ypr(0, pitch, roll)), 0, 1e-5);
                Quatd left = o.originForPose(300) * ypr(yaw + 30, pitch, roll);
                near("turning 30 left reads as 30", headingDiff(left, 30), 0, 1e-6);
            }
        }
    }
}

void testLookingStraightDown() {
    for (double pitch : {-90., 90., -88.}) {
        RecenterOrigin o;
        Quatd raw = ypr(120, pitch, 0);
        o.recenter(RecenterMode::Yaw, raw, 1);
        // After recentering while looking at the lap, looking up must face forward.
        near("recenter looking down", headingDiff(o.originAt(2) * ypr(120, 0, 0), 0), 0, 1e-5);
    }
}

void testFullRecenter() {
    RecenterOrigin o;
    Quatd raw = ypr(77, -20, 15);
    o.recenter(RecenterMode::Full, raw, 1);
    near("full recenter gives identity", angleBetween(o.originAt(2) * raw, {}), 0, 1e-5);
}

void testRepeatedRecenter() {
    RecenterOrigin o;
    Quatd raw;
    for (int i = 1; i <= 100; i++) {
        raw = ypr(i * 37, i % 50, 0);
        o.recenter(RecenterMode::Yaw, raw, i * 1000);
    }
    near("100 recenters do not accumulate", headingDiff(o.current() * raw, 0), 0, 1e-6);
    Quatd before = o.current();
    o.recenter(RecenterMode::Yaw, raw, 200000);
    near("recentering twice is idempotent", angleBetween(before, o.current()), 0, 1e-6);
}

void testFramesInFlight() {
    RecenterOrigin o;
    Quatd raw = ypr(0, 0, 0);
    o.recenter(RecenterMode::Yaw, raw, 1000);
    Quatd old = o.originForPose(5000);
    o.recenter(RecenterMode::Yaw, ypr(90, 0, 0), 5000);   // same instant as the last pose
    near("a pose already sent keeps its origin", angleBetween(o.originAt(5000), old), 0, 1e-9);
    near("later poses use the new one", headingDiff(o.originAt(5001) * ypr(90, 0, 0), 0), 0, 1e-6);
    near("older frames keep theirs", angleBetween(o.originAt(2000), old), 0, 1e-9);
}

void testBadInput() {
    RecenterOrigin o;
    o.recenter(RecenterMode::Yaw, ypr(10, 0, 0), 1);
    Quatd before = o.current();
    isTrue("zero quaternion rejected", !o.recenter(RecenterMode::Yaw, {0, 0, 0, 0}, 2));
    double nan = std::nan("");
    isTrue("NaN rejected", !o.recenter(RecenterMode::Yaw, {nan, 0, 0, 1}, 3));
    near("origin unchanged by bad input", angleBetween(before, o.current()), 0, 1e-9);
}

void testCommands() {
    RecenterCommands c;
    isTrue("value from an earlier session ignored", !c.accept(41));
    isTrue("repeat ignored", !c.accept(41));
    isTrue("new command runs", c.accept(45));
    isTrue("resend of it ignored", !c.accept(45));
    isTrue("zero is not a command", !c.accept(0));
    c.reset();
    isTrue("after reconnecting the old command does not run", !c.accept(45));
    RecenterMode m;
    isTrue("mode decoded", RecenterCommands::mode(46, m) && m == RecenterMode::Full);
    isTrue("unknown mode rejected", !RecenterCommands::mode(47, m));
    near("operation id", RecenterCommands::operationId(46), 11, 0);
}

// Deterministic noise, uniform in [-1, 1].
double noise() {
    static uint32_t s = 12345;
    s = s * 1664525u + 1013904223u;
    return (double) (s >> 8) / (1 << 23) - 1.0;
}

const int64_t STEP = 5000000;   // 200 Hz

struct Simulation {
    HeadOrientationFilter filter;
    Quatd truth;
    int64_t t = 1000000000;

    void run(double seconds, const Vec3d &rate, const Vec3d &bias) {
        for (int i = 0; i < seconds * 200; i++) {
            t += STEP;
            truth = truth * fromRotationVector({rate.x * .005, rate.y * .005, rate.z * .005});
            Vec3d up = rotate(conjugate(truth), {0, 9.80665, 0});
            filter.onAccelerometer(
                {up.x + noise() * .05, up.y + noise() * .05, up.z + noise() * .05});
            filter.onGyroscope({rate.x + bias.x + noise() * .003,
                                rate.y + bias.y + noise() * .003,
                                rate.z + bias.z + noise() * .003},
                               t);
        }
    }
    double yaw() { return headingOf(filter.orientationAt(t)) / DEG; }
};

void testFilter() {
    Vec3d bias{0.8 * DEG, -1.2 * DEG, 0.5 * DEG};
    Simulation s;
    s.run(3, {}, bias);
    isTrue("bias found at rest", s.filter.biasReady());
    near("bias y", s.filter.gyroBias().y / DEG, -1.2, 0.05);

    double before = s.yaw();
    s.run(60, {}, bias);
    near("simulated yaw drift in 1 min at rest (deg)", s.yaw() - before, 0, 0.5);
    near("drift metric (deg/min)", s.filter.driftDegPerMin(), 0, 0.5);

    before = s.yaw();
    s.run(3, {0, 30 * DEG, 0}, bias);
    near("a 90 degree turn is not learned as bias", s.yaw() - before, 90, 1);

    s.run(2, {-20 * DEG, 0, 0}, bias);
    near("pitch follows", rotate(s.filter.orientationAt(s.t), {0, 0, -1}).y, std::sin(-40 * DEG), .03);

    Vec3d warm{0.8 * DEG, 1.0 * DEG, 0.5 * DEG};   // bias jumps by more than the normal tolerance
    s.run(10, {}, warm);
    near("bias follows a temperature jump", s.filter.gyroBias().y / DEG, 1.0, 0.1);
}

void testFilterRobustness() {
    Simulation s;
    s.run(1, {}, {});
    Quatd before = s.filter.orientationAt(s.t);
    double nan = std::nan("");
    s.filter.onGyroscope({nan, 0, 0}, s.t + STEP);
    s.filter.onGyroscope({50, 50, 50}, s.t - STEP);              // out of order
    s.filter.onGyroscope({50, 50, 50}, s.t + 10000000000LL);     // after a 10 s gap
    near("bad samples are ignored", angleBetween(before, s.filter.orientationAt(s.t)), 0, 1e-6);

    // Extrapolation is limited to 100 ms even if sensors stop.
    Simulation m;
    m.run(1, {}, {});
    m.run(1, {0, 100 * DEG, 0}, {});
    double yaw = m.yaw();
    double ahead = headingOf(m.filter.orientationAt(m.t + 5000000000LL)) / DEG;
    near("prediction capped at 100 ms", ahead - yaw, 10, 0.5);
}

// Hand tremor (6 Hz, 0.3 degrees) on a still head, then a fast turn.
void testFilterLevels() {
    double shake[3], lag[3];
    for (int level = 0; level < 3; level++) {
        Simulation s;
        s.filter.setLevels(level, 1);
        s.run(2, {}, {});
        double low = 1e9, high = -1e9;
        for (int i = 0; i < 200; i++) {
            double rate = 0.3 * DEG * 2 * 3.14159265 * 6 * std::cos(2 * 3.14159265 * 6 * i * 0.005);
            s.run(0.005, {0, rate, 0}, {});
            low = std::min(low, s.yaw());
            high = std::max(high, s.yaw());
        }
        shake[level] = high - low;
        double before = s.yaw();
        s.run(0.5, {0, 180 * DEG, 0}, {});
        lag[level] = 90 - (s.yaw() - before);
        s.run(1, {}, {});
        near("no smoothing level loses part of a turn", s.yaw() - before, 90, 0.8);
    }
    isTrue("light smoothing reduces trembling", shake[1] < 0.8 * shake[0]);
    isTrue("strong smoothing reduces it more", shake[2] < 0.5 * shake[0]);
    near("off adds no lag (deg at 180 deg/s)", lag[0], 0, 0.5);
    isTrue("light lag below 1 degree", lag[1] < 1);
    isTrue("strong lag below 2 degrees", lag[2] < 2);

    Vec3d bias{0, 1.0 * DEG, 0};
    double drift[3];
    for (int level = 0; level < 3; level++) {
        Simulation s;
        s.filter.setLevels(0, level);
        s.run(5, {}, bias);
        double before = s.yaw();
        s.run(30, {}, bias);
        drift[level] = std::fabs(s.yaw() - before);
    }
    near("uncorrected gyro drifts with its bias", drift[0], 30, 2);
    near("normal correction", drift[1], 0, 0.3);
    near("strong correction holds the view still", drift[2], 0, 0.02);

    Simulation s;
    s.filter.setLevels(0, 2);
    s.run(5, {}, bias);
    double before = s.yaw();
    s.run(3, {0, 30 * DEG, 0}, bias);
    near("strong correction does not hold a turn back", s.yaw() - before, 90, 1);
}

void testStats() {
    FrameStats f;
    for (int i = 100; i >= 1; i--) f.onFresh((float) i);
    f.onRepeated();
    FrameStats::Summary s = f.take();
    near("fresh", s.fresh, 100, 0);
    near("repeated", s.repeated, 1, 0);
    near("p50", s.p50, 51, 0);
    near("p95", s.p95, 96, 0);
    near("p99", s.p99, 100, 0);
    near("empty window", f.take().p99, 0, 0);
}

// The app crashed the second time it drew without a viewer saved: the SDK's own buffer was freed.
void testViewerOwnership() {
    const uint8_t *seen = nullptr;
    int seenSize = 0;
    auto use = [&](const uint8_t *bytes, int size) { seen = bytes, seenSize = size; };
    savedSize = 0;
    for (int i = 0; i < 2; i++) withSavedViewer(use);
    isTrue("no viewer saved: default used", seen == defaultViewer && seenSize == 2);
    near("the SDK's default is never freed", freedDefault, 0, 0);
    savedSize = 3;
    withSavedViewer(use);
    isTrue("saved viewer used", seen == savedViewer && seenSize == 3);
    near("saved viewer freed once", freedSaved, 1, 0);
}

void testHudText() {
    near("searching", hudState("ALVR v1\n\nSearching for streamer...\nOpen ALVR"), kSearching, 0);
    near("restart", hudState("The streamer is restarting\nPlease wait..."), kRestarting, 0);
    near("error wins", hudState("Connection error:\nConnection timeout"), kHudError, 0);
    near("unknown text", hudState("something new"), kHudError, 0);
}

int runAll() {
    testHudText();
    testYawRecenter();
    testLookingStraightDown();
    testFullRecenter();
    testRepeatedRecenter();
    testFramesInFlight();
    testBadInput();
    testCommands();
    testFilter();
    testFilterRobustness();
    testFilterLevels();
    testStats();
    testViewerOwnership();
    return failures;
}

}   // namespace

#ifdef __wasm__
extern "C" __attribute__((export_name("run"))) int run() { return runAll(); }
extern "C" __attribute__((export_name("checks"))) int checkCount() { return checks; }
#else
int main() {
    int f = runAll();
    printf("%d checks, %d failures\n", checks, f);
    return f != 0;
}
#endif
