#!/usr/bin/env bash
# Builds the harness in .work/ from a copy of the patched ALVR tree. The copy differs from the
# shipped code only where a desk test needs it: every socket stays on 127.0.0.1 (no firewall prompt,
# nothing visible on the network), network discovery is off, the client keeps its identity in a local
# file, and the ADB downloader is cut out because it needs a C compiler.
set -euo pipefail
cd "$(dirname "$0")"
src=../../android
work=$PWD/.work
mkdir -p "$work/ALVR/alvr/integration"
(cd $src && tar cf - --exclude=target --exclude=.git --exclude=openvr.zip ALVR wgpu-hal-24.0.0) | tar xf - -C "$work"
cp Cargo.toml "$work/ALVR/alvr/integration/"
cp -r src "$work/ALVR/alvr/integration/"
python - "$work/ALVR" <<'PY'
import re, sys
root = sys.argv[1] + "/"
def edit(path, *pairs):
    text = open(root + path, encoding="utf-8").read().replace("\r\n", "\n")
    for old, new in pairs:
        assert old in text, f"{path}: {old!r} not found; ALVR changed, update build.sh"
        text = text.replace(old, new)
    open(root + path, "w", encoding="utf-8", newline="\n").write(text)
edit("alvr/sockets/src/lib.rs", ("Ipv4Addr::UNSPECIFIED", "Ipv4Addr::LOCALHOST"))
edit("alvr/server_core/src/web_server.rs", ('"0.0.0.0"', '"127.0.0.1"'))
edit("alvr/server_core/src/sockets.rs",
     ("ServiceDaemon::new()?.browse(alvr_sockets::MDNS_SERVICE_TYPE)?", "flume::unbounded().1"),
     ("ServiceDaemon, ", ""))
edit("alvr/client_core/src/lib.rs", ("mod c_api;", "pub mod c_api;"))
edit("alvr/client_core/src/sockets.rs", ("(LOCAL_IP, CONTROL_PORT))?", "(LOCAL_IP, 0))?"))
edit("alvr/client_core/src/storage.rs",
     ("fn config_path() -> PathBuf {", "fn config_path() -> PathBuf {\n    return std::env::temp_dir().join(\"orbitbox-integration-client.json\");\n    #[allow(unreachable_code)]"))
edit("alvr/client_core/src/c_api.rs",
     *[(f"\n    {f}: ", f"\n    pub {f}: ") for f in ("default_view_width", "default_view_height", "refresh_rates",
       "refresh_rates_count", "foveated_encoding", "encoder_high_profile", "encoder_10_bits", "encoder_av1",
       "prefer_10bit", "prefer_full_range", "preferred_encoding_gamma", "prefer_hdr")])
edit("alvr/adb/Cargo.toml", ('ureq = "3"\nzip = "2"\n', ""))
text = open(root + "alvr/adb/src/commands.rs", encoding="utf-8").read().replace("\r\n", "\n")
text = text.replace("use zip::ZipArchive;\n", "")
text = re.sub(r"(pub fn download\([^{]*\{).*?\n\}\n", r"""\1
    let _ = (url, progress_callback, REQUEST_TIMEOUT);
    Err(anyhow!("no download in the test build"))
}
""", text, flags=re.S)
text = text.replace("ZipArchive::new(&mut reader)?.extract(layout.executables_dir.clone())?;", "let _ = (&mut reader, layout);")
open(root + "alvr/adb/src/commands.rs", "w", encoding="utf-8", newline="\n").write(text)
PY
cd "$work/ALVR"
# Rust's windows-gnu toolchain ships dlltool without the assembler it calls; the NDK's clang does.
mkdir -p "$work/bin"
cat >"$work/bin/as.rs" <<'RS'
fn main() {
    let args = std::env::args().skip(1).filter(|a| a != "--64");
    let clang = std::env::var("OBX_CLANG").unwrap();
    let status = std::process::Command::new(clang)
        .args(["--target=x86_64-w64-windows-gnu", "-c", "-x", "assembler"])
        .args(args)
        .status();
    std::process::exit(status.unwrap().code().unwrap_or(1));
}
RS
rustc -o "$work/bin/as.exe" "$work/bin/as.rs"
export OBX_CLANG="$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe"
# dlltool only looks for "as" next to itself.
cp "$(find "$(rustc --print sysroot)" -name dlltool.exe | head -1)" "$work/bin/"
export PATH="$work/bin:$PATH"
CARGO_TARGET_DIR="$work/target" cargo build --release -p orbitbox_integration
