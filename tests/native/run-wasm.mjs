// Compiles tracking_test.cpp to WebAssembly with the NDK's clang and runs it in Node, so the native
// tests work on a PC without a host C++ compiler. Needs ANDROID_NDK_HOME and Rust.
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, readdirSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const prebuilt = join(process.env.ANDROID_NDK_HOME, "toolchains/llvm/prebuilt");
const llvm = join(prebuilt, readdirSync(prebuilt)[0]);
const include = join(llvm, "sysroot/usr/include");
const out = join(mkdtempSync(join(tmpdir(), "obx-")), "tracking.wasm");

execFileSync(join(llvm, "bin/clang++"), [
  "--target=wasm32", "-std=c++17", "-O2", "-nostdlib", "-nostdinc++", "-fno-exceptions",
  // Bionic headers with the 32-bit x86 flavour: same data model as wasm32.
  "-D__ANDROID__", "-D__ANDROID_API__=26", "-D__i386__", "-D_LIBCPP_HAS_THREAD_API_PTHREAD", "-fno-threadsafe-statics",
  "-isystem", join(include, "c++/v1"), "-isystem", include,
  "-isystem", join(include, "i686-linux-android"),
  "-I", join(here, "../../android/app/src/main/cpp"),
  join(here, "tracking_test.cpp"),
  "-c", "-o", out + ".o",
], { stdio: "inherit" });
execFileSync(rustLld(), [
  "-flavor", "wasm", "--no-entry", "--allow-undefined", out + ".o", "-o", out,
], { stdio: "inherit" });

// The NDK's lld has no WebAssembly flavour installed; the one that ships with Rust does.
function rustLld() {
  const sysroot = execFileSync("rustc", ["--print", "sysroot"], { encoding: "utf8" }).trim();
  const host = /host: (.*)/.exec(execFileSync("rustc", ["-vV"], { encoding: "utf8" }))[1].trim();
  return join(sysroot, "lib/rustlib", host, "bin/rust-lld");
}

let memory;
const text = (p) => {
  const bytes = new Uint8Array(memory.buffer, p);
  return new TextDecoder().decode(bytes.subarray(0, bytes.indexOf(0)));
};
const env = {
  report: (name, actual, expected) => console.log(`FAIL ${text(name)}: got ${actual}, expected ${expected}`),
  sin: Math.sin, cos: Math.cos, exp: Math.exp, atan2: Math.atan2,
  remainder: (a, b) => { const q = a / b; let n = Math.round(q); if (Math.abs(q % 1) === 0.5) n = 2 * Math.round(q / 2); return a - n * b; },
  nan: () => NaN,
  memchr: (p, c, n) => { const i = new Uint8Array(memory.buffer, p, n).indexOf(c & 255); return i < 0 ? 0 : p + i; },
  memcmp: (a, b, n) => {
    const m = new Uint8Array(memory.buffer);
    for (let i = 0; i < n; i++) if (m[a + i] !== m[b + i]) return m[a + i] - m[b + i];
    return 0;
  },
  memset: (p, v, n) => (new Uint8Array(memory.buffer).fill(v, p, p + n), p),
  memcpy: (d, s, n) => (new Uint8Array(memory.buffer).copyWithin(d, s, s + n), d),
  memmove: (d, s, n) => (new Uint8Array(memory.buffer).copyWithin(d, s, s + n), d),
};
const { instance } = await WebAssembly.instantiate(readFileSync(out), { env });
memory = instance.exports.memory;
const failures = instance.exports.run();
console.log(`${instance.exports.checks()} checks, ${failures} failures`);
process.exit(failures ? 1 : 0);
