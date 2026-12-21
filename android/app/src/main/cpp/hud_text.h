#ifndef ORBITBOX_HUD_TEXT_H
#define ORBITBOX_HUD_TEXT_H

// ALVR reports the state of the connection as English text for its own programs. This finds out which
// state it is, so that the viewer can show OrbitBox VR's text in the user's language.

#include <string_view>

namespace orbitbox {

// Order of R.array.hud_texts.
enum HudState {
    kSearching,
    kNoNetwork,
    kConnecting,
    kStarting,
    kRestarting,
    kDisconnected,
    kHudError
};

inline HudState hudState(std::string_view message) {
    struct Sign {
        std::string_view text;
        HudState state;
    };
    constexpr Sign signs[] = {
        {"Connection error", kHudError},
        {"Searching for", kSearching},
        {"Trying to connect", kSearching},
        {"Network error", kNoNetwork},
        {"Successful connection", kConnecting},
        {"will begin soon", kStarting},
        {"is restarting", kRestarting},
        {"has disconnected", kDisconnected},
        {"Connection timeout", kDisconnected},
    };
    for (const Sign &s : signs)
        if (message.find(s.text) != std::string_view::npos) return s.state;
    return kHudError;
}

}   // namespace orbitbox

#endif   // ORBITBOX_HUD_TEXT_H
