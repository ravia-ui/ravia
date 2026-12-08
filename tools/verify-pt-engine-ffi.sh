#!/usr/bin/env bash
set -euo pipefail

# Opt-in verification harness that stages samples/Ravia.Samples.M6b.PtEngineSmoke into a
# temporary directory (keeping git status 100% clean), binds real pt-engine (incl. bundled
# rusqlite C code), publishes a macOS Release NativeAOT executable, runs it, and cross-builds
# iOS (device + simulator .xcframework) and Android (arm64-v8a .so with 16 KB page alignment).

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PT_ENGINE_PATH="${HOME}/work/perfecttimeline/code/rust/pt-app/pt-engine"
SKIP_MOBILE=0

while [ $# -gt 0 ]; do
  case "$1" in
    --pt-engine-path) PT_ENGINE_PATH="$2"; shift 2 ;;
    --skip-mobile) SKIP_MOBILE=1; shift ;;
    *)
      echo "Usage: $0 [--pt-engine-path <dir>] [--skip-mobile]" >&2
      exit 2
      ;;
  esac
done

if [ ! -f "${PT_ENGINE_PATH}/Cargo.toml" ]; then
  echo "error: pt-engine Cargo.toml not found at ${PT_ENGINE_PATH}" >&2
  exit 1
fi

PT_ENGINE_ABS="$(cd "${PT_ENGINE_PATH}" && pwd)"
STAGE_DIR="$(mktemp -d "${TMPDIR:-/tmp}/ravia-pt-engine-smoke-XXXXXX")"
trap 'rm -rf "${STAGE_DIR}"' EXIT

cp -R "${REPO_ROOT}/samples/Ravia.Samples.M6b.PtEngineSmoke/." "${STAGE_DIR}/"

python3 -c '
from pathlib import Path
import sys
stage, pt_path, repo_root = Path(sys.argv[1]), sys.argv[2], sys.argv[3]
cargo_in = (stage / "rust" / "Cargo.toml.in").read_text(encoding="utf-8")
(stage / "rust" / "Cargo.toml").write_text(cargo_in.replace("@PT_ENGINE_PATH@", pt_path), encoding="utf-8")
(stage / "rust" / "Cargo.toml.in").unlink()

csproj_in = (stage / "Ravia.Samples.M6b.PtEngineSmoke.csproj.in").read_text(encoding="utf-8")
(stage / "Ravia.Samples.M6b.PtEngineSmoke.csproj").write_text(
    csproj_in.replace("@RAVIA_REPO_ROOT@", repo_root), encoding="utf-8"
)
(stage / "Ravia.Samples.M6b.PtEngineSmoke.csproj.in").unlink()
' "${STAGE_DIR}" "${PT_ENGINE_ABS}" "${REPO_ROOT}"

echo "=== 1. Publishing real pt-engine Release NativeAOT executable ==="
env -u HTTP_PROXY -u HTTPS_PROXY -u http_proxy -u https_proxy \
  dotnet publish "${STAGE_DIR}/Ravia.Samples.M6b.PtEngineSmoke.csproj" \
    -c Release -nr:false -p:NuGetAudit=false \
    --source https://api.nuget.org/v3/index.json \
    -o "${STAGE_DIR}/pub"

echo "=== 2. Running published NativeAOT pt-engine smoke binary ==="
"${STAGE_DIR}/pub/Ravia.Samples.M6b.PtEngineSmoke"

if [ "${SKIP_MOBILE}" -eq 0 ]; then
  echo "=== 3. Building dual-slice iOS dynamic .xcframework (ios-arm64 + ios-arm64-sim) ==="
  "${REPO_ROOT}/tools/build-rust-xcframework.sh" \
    --manifest "${STAGE_DIR}/rust/Cargo.toml" \
    --package pt_engine_smoke \
    --lib-name pt_engine_smoke \
    --framework-name PtEngineSmoke \
    --kind framework \
    --profile release \
    --output "${STAGE_DIR}/PtEngineSmoke.xcframework"

  echo "=== 4. Building Android arm64-v8a .so (bundled rusqlite + NDK LLVM clang) ==="
  ANDROID_META="${STAGE_DIR}/android.meta.env"
  "${REPO_ROOT}/tools/ravia-cargo-build.sh" \
    --manifest "${STAGE_DIR}/rust/Cargo.toml" \
    --package pt_engine_smoke \
    --lib-name pt_engine_smoke \
    --target-os android \
    --profile release \
    --crate-type cdylib \
    --android-api 28 \
    --meta-out "${ANDROID_META}"

  # shellcheck disable=SC1090
  source "${ANDROID_META}"
  if [ ! -f "${CDYLIB}" ]; then
    echo "error: expected Android cdylib ${CDYLIB} missing" >&2
    exit 1
  fi

  READELF="${NDK_LLVM_BIN}/llvm-readelf"
  if [ -x "${READELF}" ]; then
    echo "=== 5. Verifying Android SONAME & 16 KB LOAD alignment via llvm-readelf ==="
    "${READELF}" -d "${CDYLIB}" | grep -q "libpt_engine_smoke.so"
    python3 -c '
import subprocess, sys
out = subprocess.check_output([sys.argv[1], "-l", sys.argv[2]], text=True)
loads = [ln for ln in out.splitlines() if ln.strip().startswith("LOAD")]
assert loads, "No ELF LOAD segments found"
for ln in loads:
    align = int(ln.split()[-1], 16)
    assert align >= 0x4000, f"ELF LOAD alignment {hex(align)} < 0x4000: {ln}"
print(f"Verified {len(loads)} ELF LOAD segments >= 16 KB alignment")
' "${READELF}" "${CDYLIB}"
  fi
fi

echo "VERIFY_PT_ENGINE_FFI_PASS"
