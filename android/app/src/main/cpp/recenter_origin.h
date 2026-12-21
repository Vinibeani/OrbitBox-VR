#ifndef ORBITBOX_RECENTER_ORIGIN_H
#define ORBITBOX_RECENTER_ORIGIN_H

// The one place that decides where "straight ahead" is. Everything that leaves the client (poses
// sent to SteamVR, lobby, local reprojection) goes through this class; the streamer's own
// recentering is turned off in the session the PC panel writes.
//
// Each pose is tagged with a timestamp and each recenter starts a new origin at a timestamp, so a
// video frame rendered before a recenter is still reprojected with the origin it was rendered with.
//
// Not thread safe: HeadTracking (vr_main.cpp) holds the lock.

#include "head_math.h"

namespace orbitbox {

enum class RecenterMode {
    Yaw = 1,    // seated default: only the heading changes, the horizon stays level
    Full = 2,   // heading, pitch and roll: the current pose becomes identity (reclined use)
};

class RecenterOrigin {
public:
    // raw: current world_from_head before any origin. Returns false if raw is not usable.
    bool recenter(RecenterMode mode, Quatd raw, int64_t nowNs) {
        if (!normalize(raw)) return false;
        Quatd origin = mode == RecenterMode::Full ? conjugate(raw) : rotationY(-headingOf(raw));
        // Never relabel a pose that was already handed out with the previous origin.
        int64_t since = nowNs > lastPoseNs_ ? nowNs : lastPoseNs_ + 1;
        newest_ = (newest_ + 1) % kHistory;
        if (count_ < kHistory) count_++;
        history_[newest_] = {since, origin};
        return true;
    }

    // Origin for a new pose taken at timestampNs. The timestamp is remembered.
    Quatd originForPose(int64_t timestampNs) {
        if (timestampNs > lastPoseNs_) lastPoseNs_ = timestampNs;
        return originAt(timestampNs);
    }

    // Origin that was in use at timestampNs.
    Quatd originAt(int64_t timestampNs) const {
        for (int i = 0; i < count_; i++) {
            const Entry &e = history_[(newest_ - i + kHistory) % kHistory];
            if (e.sinceNs <= timestampNs) return e.origin;
        }
        // Older than the history: the oldest origin still known is the closest answer.
        return count_ ? history_[(newest_ - count_ + 1 + kHistory) % kHistory].origin : Quatd{};
    }

    Quatd current() const { return count_ ? history_[newest_].origin : Quatd{}; }

private:
    struct Entry {
        int64_t sinceNs = 0;
        Quatd origin;
    };
    static constexpr int kHistory = 16;
    Entry history_[kHistory];
    int newest_ = -1;
    int count_ = 0;
    int64_t lastPoseNs_ = 0;
};

// Commands from the PC travel as a number that only goes up: operation id * 4 + mode. The streamer
// repeats the last one every second, and the first value seen after connecting may be from an
// earlier session, so only a change counts.
class RecenterCommands {
public:
    void reset() { seen_ = false; }

    // Returns true when value is a new command.
    bool accept(uint32_t value) {
        bool isNew = seen_ && value != last_ && value != 0;
        seen_ = true;
        last_ = value;
        return isNew;
    }

    static uint32_t operationId(uint32_t value) { return value / 4; }
    static bool mode(uint32_t value, RecenterMode &out) {
        uint32_t m = value % 4;
        if (m != 1 && m != 2) return false;
        out = static_cast<RecenterMode>(m);
        return true;
    }

private:
    bool seen_ = false;
    uint32_t last_ = 0;
};

}   // namespace orbitbox

#endif   // ORBITBOX_RECENTER_ORIGIN_H
