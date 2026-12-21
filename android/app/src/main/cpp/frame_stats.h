#ifndef ORBITBOX_FRAME_STATS_H
#define ORBITBOX_FRAME_STATS_H

// Frame counters and latency percentiles since the last time they were read.
// "Latency" is the time from sampling the head pose to the expected scan-out of the frame rendered
// for it. Start and end use the same phone clock; the last step (scan-out) is an estimate.

#include <algorithm>

namespace orbitbox {

class FrameStats {
public:
    struct Summary {
        int fresh, repeated;   // frames shown with new video / with the previous video frame
        float p50, p95, p99;   // ms, 0 without samples
    };

    void onFresh(float latencyMs) {
        samples_[fresh_ % kMax] = latencyMs;
        fresh_++;
    }
    void onRepeated() { repeated_++; }

    Summary take() {
        int n = std::min(fresh_, kMax);
        std::sort(samples_, samples_ + n, [](float a, float b) { return a < b; });
        auto at = [&](float p) { return n ? samples_[std::min(n - 1, (int) (p * n))] : 0.f; };
        Summary s{fresh_, repeated_, at(.50f), at(.95f), at(.99f)};
        fresh_ = repeated_ = 0;
        return s;
    }

private:
    static constexpr int kMax = 512;
    float samples_[kMax] = {};
    int fresh_ = 0, repeated_ = 0;
};

}   // namespace orbitbox

#endif   // ORBITBOX_FRAME_STATS_H
