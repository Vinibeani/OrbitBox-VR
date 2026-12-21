#!/usr/bin/env bash
# Builds the two native dependencies of the Android app from pinned sources:
#   build/alvr_client_core/  ALVR client (submodule ALVR + patches/alvr-*.patch)
#   cardboard/               Cardboard SDK (nift4 fork)
# Needs: JDK 17, Rust with target aarch64-linux-android, cargo-ndk 3.5, cbindgen 0.29, curl, patch,
# and ANDROID_HOME / ANDROID_NDK_HOME (NDK 26.1.10909125). Run it once before ./gradlew.
set -euo pipefail
cd "$(dirname "$0")"

ALVR_COMMIT=a9f6542fa507a841f40ab4f3fcb531427cd02550 # v20.14.1
CARDBOARD_COMMIT=13bc289daaf89e77fea76c616a15d85e7b2e91aa
WGPU_HAL=wgpu-hal-24.0.0
WGPU_HAL_SHA256=5a782e5056b060b0b4010881d1decddd059e44f2ecd01e2db2971b48ad3627e5

JSON_COMMIT=ee32bfc1c263900d5c31cf8a8c5429048719e42a

# A copy uploaded without git has these two folders empty: fetch them at the pinned commits.
fetch() {
    if [ -n "$(ls -A "$1" 2>/dev/null)" ]; then return; fi
    rm -rf "$1"
    git init -q "$1"
    git -C "$1" fetch -q --depth 1 "$2" "$3"
    git -C "$1" checkout -q FETCH_HEAD
}
fetch ALVR https://github.com/alvr-org/ALVR.git "$ALVR_COMMIT"
fetch third_party/json https://github.com/nlohmann/json.git "$JSON_COMMIT"

if [ "$(git -C ALVR rev-parse HEAD)" != "$ALVR_COMMIT" ]; then
    echo "ALVR is not at v20.14.1; run: git submodule update --init" >&2
    exit 1
fi
git -C ALVR submodule update --init --depth 1 openvr

tmp=$(mktemp -d)
if [ ! -d "$WGPU_HAL" ]; then
    curl -fsSL "https://static.crates.io/crates/wgpu-hal/$WGPU_HAL.crate" -o "$tmp/wgpu-hal.crate"
    echo "$WGPU_HAL_SHA256  $tmp/wgpu-hal.crate" | sha256sum -c -
    tar xzf "$tmp/wgpu-hal.crate" -C "$tmp"
    patch --binary -p1 -d "$tmp/$WGPU_HAL" <"patches/$WGPU_HAL.patch"
    mv "$tmp/$WGPU_HAL" .
fi

# Apply once; a second run finds the patch in place.
if ! git -C ALVR apply --reverse --check ../patches/alvr-20.14.1.patch 2>/dev/null; then
    git -C ALVR apply ../patches/alvr-20.14.1.patch
fi

out=$PWD/build/alvr_client_core
mkdir -p "$out"
(
    cd ALVR
    cargo ndk --no-strip -t arm64-v8a -p 26 -o "$out" \
        build --locked --release -p alvr_client_core --no-default-features
    cd alvr/client_core
    cbindgen --output "$out/alvr_client_core.h"
)

if [ ! -f cardboard/cardboard-sdk.aar ]; then
    git init -q "$tmp/cardboard"
    git -C "$tmp/cardboard" fetch -q --depth 1 https://github.com/nift4/cardboard.git "$CARDBOARD_COMMIT"
    git -C "$tmp/cardboard" checkout -q FETCH_HEAD
    (cd "$tmp/cardboard" && sh ./gradlew sdk:assembleRelease)
    mkdir -p cardboard
    cp "$tmp/cardboard/sdk/build/outputs/aar/sdk-release.aar" cardboard/cardboard-sdk.aar
    cp "$tmp/cardboard/sdk/include/cardboard.h" cardboard/cardboard.h
fi
echo "Dependencies ready. Next: ./gradlew :app:assembleRelease"
