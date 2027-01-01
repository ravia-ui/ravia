#!/usr/bin/env bash
set -euo pipefail

# Deterministic multi-RID NuGet packager and .nupkg manifest/payload auditor for Ravia UI.
# Builds Release ravia_native binaries (osx-arm64, iOS dual-slice static XCFramework, Android arm64-v8a),
# packs the explicit 40-package suite (+2 each with --include-camera / --include-audio / --include-webview /
# --include-billing / --include-push, +5 with --include-three), and verifies every .nupkg.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

DEFAULT_VERSION="$(python3 -c '
import xml.etree.ElementTree as ET, sys
root = ET.parse(sys.argv[1]).getroot()
ver = root.findtext(".//Version")
assert ver, "Missing <Version> in Directory.Build.props"
print(ver.strip())
' "${REPO_ROOT}/Directory.Build.props")"

VERSION="${DEFAULT_VERSION}"
OUTPUT_DIR="${REPO_ROOT}/artifacts/nuget"
SKIP_RUST_BUILD=0
INCLUDE_CAMERA=0
INCLUDE_AUDIO=0
INCLUDE_WEBVIEW=0
INCLUDE_BILLING=0
INCLUDE_PUSH=0
INCLUDE_THREE=0
INCLUDE_MACOS_HOST=0

while [ $# -gt 0 ]; do
  case "$1" in
    --version) VERSION="$2"; shift 2 ;;
    --output) OUTPUT_DIR="$2"; shift 2 ;;
    --skip-rust-build) SKIP_RUST_BUILD=1; shift ;;
    --include-camera) INCLUDE_CAMERA=1; shift ;;
    --include-audio) INCLUDE_AUDIO=1; shift ;;
    --include-webview) INCLUDE_WEBVIEW=1; shift ;;
    --include-billing) INCLUDE_BILLING=1; shift ;;
    --include-push) INCLUDE_PUSH=1; shift ;;
    --include-three) INCLUDE_THREE=1; shift ;;
    --include-macos-host) INCLUDE_MACOS_HOST=1; shift ;;
    -h|--help)
      echo "Usage: $0 [--version <semver>] [--output <dir>] [--skip-rust-build] [--include-camera] [--include-audio] [--include-webview] [--include-billing] [--include-push] [--include-three] [--include-macos-host]"
      exit 0
      ;;
    *)
      echo "error: unknown option '$1'" >&2
      exit 2
      ;;
  esac
done

mkdir -p "${OUTPUT_DIR}"
OUTPUT_ABS="$(cd "${OUTPUT_DIR}" && pwd)"
unset HTTP_PROXY HTTPS_PROXY http_proxy https_proxy

# Asserts a released macOS dylib uses chained fixups and an 8-byte-aligned LC_SYMTAB.stroff (macOS 27 dyld).
verify_macos_dylib() {
  local dylib="$1"
  if [ "$(uname -s)" != "Darwin" ] || [ ! -f "${dylib}" ]; then
    return 0
  fi
  otool -l "${dylib}" | grep -q "LC_DYLD_CHAINED_FIXUPS"
  python3 -c '
import subprocess, sys
out = subprocess.check_output(["otool", "-l", sys.argv[1]], text=True)
stroffs = [int(l.split()[1]) for l in out.splitlines() if l.strip().startswith("stroff ")]
assert stroffs and all(s % 8 == 0 for s in stroffs), f"Mis-aligned LC_SYMTAB.stroff in {sys.argv[1]}: {stroffs}"
print(f"Verified {sys.argv[1]}: LC_DYLD_CHAINED_FIXUPS & 8-byte aligned stroff ({stroffs[0]})")
' "${dylib}"
}

if [ "${SKIP_RUST_BUILD}" -eq 0 ]; then
  echo "=== 1. Building Release ravia_native (osx-arm64 both) ==="
  "${REPO_ROOT}/tools/ravia-cargo-build.sh" \
    --manifest "${REPO_ROOT}/native/Cargo.toml" \
    --package ravia_native \
    --lib-name ravia_native \
    --target-os desktop \
    --profile release \
    --crate-type both
  verify_macos_dylib "${REPO_ROOT}/native/target/release/libravia_native.dylib"

  echo "=== 2. Building Release ravia_native iOS dual-slice static XCFramework ==="
  "${REPO_ROOT}/tools/build-rust-xcframework.sh" \
    --manifest "${REPO_ROOT}/native/Cargo.toml" \
    --package ravia_native \
    --lib-name ravia_native \
    --framework-name ravia_native \
    --kind static \
    --profile release \
    --output "${REPO_ROOT}/native/target/xcframework/release/ravia_native.xcframework"

  echo "=== 3. Building Release ravia_native Android arm64-v8a cdylib (API 28) ==="
  ANDROID_META="$(mktemp "${TMPDIR:-/tmp}/ravia-android-meta-XXXXXX.env")"
  THREE_ANDROID_META=""
  trap 'rm -f "${ANDROID_META}" ${THREE_ANDROID_META:+"${THREE_ANDROID_META}"}' EXIT
  "${REPO_ROOT}/tools/ravia-cargo-build.sh" \
    --manifest "${REPO_ROOT}/native/Cargo.toml" \
    --package ravia_native \
    --lib-name ravia_native \
    --target-os android \
    --profile release \
    --crate-type cdylib \
    --android-api 28 \
    --meta-out "${ANDROID_META}"

  # shellcheck disable=SC1090
  source "${ANDROID_META}"
  if [ -n "${NDK_LLVM_BIN:-}" ] && [ -x "${NDK_LLVM_BIN}/llvm-readelf" ]; then
    echo "=== 4. Verifying Android SONAME & >= 16 KB ELF LOAD alignment ==="
    "${NDK_LLVM_BIN}/llvm-readelf" -d "${CDYLIB}" | grep -q "libravia_native.so"
    python3 -c '
import subprocess, sys
out = subprocess.check_output([sys.argv[1], "-l", sys.argv[2]], text=True)
loads = [ln for ln in out.splitlines() if ln.strip().startswith("LOAD")]
assert loads, "No ELF LOAD segments found"
for ln in loads:
    align = int(ln.split()[-1], 16)
    assert align >= 0x4000, f"ELF LOAD alignment {hex(align)} < 0x4000: {ln}"
print(f"Verified {len(loads)} Android ELF LOAD segments >= 16 KB alignment")
' "${NDK_LLVM_BIN}/llvm-readelf" "${CDYLIB}"
  fi
fi

if [ "${SKIP_RUST_BUILD}" -eq 0 ] && [ "${INCLUDE_THREE}" -eq 1 ]; then
  # The three flavour (ravia_native --features three) builds into its own target dir, never over the default engine.
  THREE_TARGET="${REPO_ROOT}/native/target/three"
  echo "=== 5. Building Release three-flavour ravia_native (osx-arm64 both) ==="
  RAVIA_CARGO_TARGET_DIR="${THREE_TARGET}" "${REPO_ROOT}/tools/ravia-cargo-build.sh" \
    --manifest "${REPO_ROOT}/native/Cargo.toml" \
    --package ravia_native \
    --lib-name ravia_native \
    --target-os desktop \
    --profile release \
    --crate-type both \
    --extra-args "--features three"
  verify_macos_dylib "${THREE_TARGET}/release/libravia_native.dylib"

  echo "=== 6. Building Release three-flavour iOS dual-slice static XCFramework ==="
  RAVIA_CARGO_TARGET_DIR="${THREE_TARGET}" "${REPO_ROOT}/tools/build-rust-xcframework.sh" \
    --manifest "${REPO_ROOT}/native/Cargo.toml" \
    --package ravia_native \
    --lib-name ravia_native \
    --framework-name ravia_native \
    --kind static \
    --profile release \
    --output "${THREE_TARGET}/xcframework/release/ravia_native.xcframework" \
    --extra-args "--features three"

  echo "=== 7. Building Release three-flavour Android arm64-v8a cdylib (API 28) ==="
  THREE_ANDROID_META="$(mktemp "${TMPDIR:-/tmp}/ravia-android-three-meta-XXXXXX.env")"
  RAVIA_CARGO_TARGET_DIR="${THREE_TARGET}" "${REPO_ROOT}/tools/ravia-cargo-build.sh" \
    --manifest "${REPO_ROOT}/native/Cargo.toml" \
    --package ravia_native \
    --lib-name ravia_native \
    --target-os android \
    --profile release \
    --crate-type cdylib \
    --android-api 28 \
    --extra-args "--features three" \
    --meta-out "${THREE_ANDROID_META}"
  # shellcheck disable=SC1090
  source "${THREE_ANDROID_META}"
  rm -f "${THREE_ANDROID_META}"
  if [ -n "${NDK_LLVM_BIN:-}" ] && [ -x "${NDK_LLVM_BIN}/llvm-readelf" ]; then
    python3 -c '
import subprocess, sys
out = subprocess.check_output([sys.argv[1], "-l", sys.argv[2]], text=True)
loads = [ln for ln in out.splitlines() if ln.strip().startswith("LOAD")]
assert loads and all(int(ln.split()[-1], 16) >= 0x4000 for ln in loads), f"three-flavour ELF LOAD alignment < 16 KB in {sys.argv[2]}"
print(f"Verified {len(loads)} three-flavour Android ELF LOAD segments >= 16 KB alignment")
' "${NDK_LLVM_BIN}/llvm-readelf" "${CDYLIB}"
  fi
fi

if [ "${INCLUDE_CAMERA}" -eq 1 ]; then
  echo "=== Building opt-in Ravia.Camera native adapters (Swift XCFramework + Kotlin AAR) ==="
  if [ ! -f "${REPO_ROOT}/src/Ravia.Camera.Apple/native/build/RaviaCameraApple.xcframework/Info.plist" ]; then
    "${REPO_ROOT}/src/Ravia.Camera.Apple/native/build-xcframework.sh"
  fi
  if [ ! -f "${REPO_ROOT}/src/Ravia.Camera.Android/native/build/outputs/aar/ravia-camera-android-release.aar" ]; then
    "${REPO_ROOT}/src/Ravia.Camera.Android/native/build-aar.sh" release
  fi
fi

if [ "${INCLUDE_AUDIO}" -eq 1 ]; then
  echo "=== Building opt-in Ravia.Audio native adapter (Swift XCFramework) ==="
  if [ ! -f "${REPO_ROOT}/src/Ravia.Audio.Apple/native/build/RaviaAudioApple.xcframework/Info.plist" ]; then
    "${REPO_ROOT}/src/Ravia.Audio.Apple/native/build-xcframework.sh"
  fi
fi

if [ "${INCLUDE_WEBVIEW}" -eq 1 ]; then
  echo "=== Building opt-in Ravia.WebView native adapter (Swift XCFramework) ==="
  if [ ! -f "${REPO_ROOT}/src/Ravia.WebView.Apple/native/build/RaviaWebViewApple.xcframework/Info.plist" ]; then
    "${REPO_ROOT}/src/Ravia.WebView.Apple/native/build-xcframework.sh"
  fi
fi

if [ "${INCLUDE_BILLING}" -eq 1 ]; then
  echo "=== Building opt-in Ravia.Billing native adapters (Swift XCFramework + Kotlin AAR) ==="
  if [ ! -f "${REPO_ROOT}/src/Ravia.Billing.Apple/native/build/RaviaBillingApple.xcframework/Info.plist" ]; then
    "${REPO_ROOT}/src/Ravia.Billing.Apple/native/build-xcframework.sh"
  fi
  if [ ! -f "${REPO_ROOT}/src/Ravia.Billing.Android/native/build/outputs/aar/ravia-billing-android-release.aar" ]; then
    "${REPO_ROOT}/src/Ravia.Billing.Android/native/build-aar.sh" release
  fi
fi

if [ "${INCLUDE_PUSH}" -eq 1 ]; then
  echo "=== Building opt-in Ravia.PushNotifications native adapters (Swift XCFramework + Kotlin AAR) ==="
  if [ ! -f "${REPO_ROOT}/src/Ravia.PushNotifications.Apple/native/build/RaviaPushNotificationsApple.xcframework/Info.plist" ]; then
    "${REPO_ROOT}/src/Ravia.PushNotifications.Apple/native/build-xcframework.sh"
  fi
  if [ ! -f "${REPO_ROOT}/src/Ravia.PushNotifications.Android/native/build/outputs/aar/ravia-push-android-release.aar" ]; then
    "${REPO_ROOT}/src/Ravia.PushNotifications.Android/native/build-aar.sh" release
  fi
fi

echo "=== Building Release Ravia.A2Ui.Generators analyzer (embedded in Ravia.A2Ui) ==="
dotnet build "${REPO_ROOT}/src/Ravia.A2Ui.Generators/Ravia.A2Ui.Generators.csproj" -c Release -nr:false -p:Version="${VERSION}" -p:NuGetAudit=false

echo "=== Building Release Ravia.Sqlite.Generators analyzer (embedded in Ravia.Sqlite) ==="
dotnet build "${REPO_ROOT}/src/Ravia.Sqlite.Generators/Ravia.Sqlite.Generators.csproj" -c Release -nr:false -p:Version="${VERSION}" -p:NuGetAudit=false

echo "=== Building Release Ravia.Web.DevHost (embedded in Ravia.Web) ==="
dotnet build "${REPO_ROOT}/tools/Ravia.Web.DevHost/Ravia.Web.DevHost.csproj" -c Release -nr:false -p:Version="${VERSION}" -p:NuGetAudit=false

echo "=== Cleaning output directory ${OUTPUT_ABS} ==="
rm -f "${OUTPUT_ABS}"/*.nupkg "${OUTPUT_ABS}"/*.snupkg

# Explicit 40-package default manifest (never dotnet pack RaviaUi.slnx, avoiding samples).
PROJECTS=(
  "src/Ravia.Bridge/Ravia.Bridge.csproj"
  "src/Ravia/Ravia.csproj"
  "src/Ravia.Navigation/Ravia.Navigation.csproj"
  "src/Ravia.Controls/Ravia.Controls.csproj"
  "src/Ravia.Fx/Ravia.Fx.csproj"
  "src/Ravia.Compiler/Ravia.Compiler.csproj"
  "src/Ravia.Gpu/Ravia.Gpu.csproj"
  "src/Ravia.Host/Ravia.Host.csproj"
  "src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj"
  "src/Ravia.Native.osx-arm64/Ravia.Native.osx-arm64.csproj"
  "src/Ravia.Native.ios/Ravia.Native.ios.csproj"
  "src/Ravia.Native.android-arm64/Ravia.Native.android-arm64.csproj"
  "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"
  "src/Ravia.Host.Android/Ravia.Host.Android.csproj"
  "src/Ravia.Bridge.MauiEssentials/Ravia.Bridge.MauiEssentials.csproj"
  "src/Ravia.Testing/Ravia.Testing.csproj"
  "src/Ravia.Diagnostics/Ravia.Diagnostics.csproj"
  "src/Ravia.App/Ravia.App.csproj"
  "src/Ravia.Video/Ravia.Video.csproj"
  "src/Ravia.Video.Apple/Ravia.Video.Apple.csproj"
  "src/Ravia.Maps/Ravia.Maps.csproj"
  "src/Ravia.MapLibre/Ravia.MapLibre.csproj"
  "src/Ravia.A2Ui/Ravia.A2Ui.csproj"
  "src/Ravia.A2Ui.Video/Ravia.A2Ui.Video.csproj"
  "src/Ravia.RichText/Ravia.RichText.csproj"
  "src/Ravia.Sqlite/Ravia.Sqlite.csproj"
  "src/Ravia.Rust/Ravia.Rust.csproj"
  "src/Ravia.Camera/Ravia.Camera.csproj"
  "src/Ravia.Audio/Ravia.Audio.csproj"
  "src/Ravia.WebView/Ravia.WebView.csproj"
  "src/Ravia.Billing/Ravia.Billing.csproj"
  "src/Ravia.PushNotifications/Ravia.PushNotifications.csproj"
  "src/Ravia.Web/Ravia.Web.csproj"
  "src/Ravia.WebGpu/Ravia.WebGpu.csproj"
  "src/Ravia.Video.Web/Ravia.Video.Web.csproj"
  "src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj"
  "src/Ravia.Audio.Web/Ravia.Audio.Web.csproj"
  "src/Ravia.Camera.Web/Ravia.Camera.Web.csproj"
  "templates/Ravia.Templates/Ravia.Templates.csproj"
  "src/Ravia.Cli/Ravia.Cli.csproj"
)

echo "=== Packing ${#PROJECTS[@]} default Ravia UI packages (v${VERSION}) ==="
for proj in "${PROJECTS[@]}"; do
  echo "  -> dotnet pack ${proj}"
  dotnet pack "${REPO_ROOT}/${proj}" \
    -c Release \
    -nr:false \
    -p:Version="${VERSION}" \
    -p:RaviaPackNuGet=true \
    -p:RaviaPackProject="${proj}" \
    -p:NuGetAudit=false \
    -o "${OUTPUT_ABS}"
done

if [ "${INCLUDE_CAMERA}" -eq 1 ]; then
  CAMERA_PROJECTS=(
    "src/Ravia.Camera.Apple/Ravia.Camera.Apple.csproj"
    "src/Ravia.Camera.Android/Ravia.Camera.Android.csproj"
  )
  echo "=== Packing ${#CAMERA_PROJECTS[@]} opt-in Camera native packages (v${VERSION}) ==="
  for proj in "${CAMERA_PROJECTS[@]}"; do
    echo "  -> dotnet pack ${proj}"
    dotnet pack "${REPO_ROOT}/${proj}" \
      -c Release \
      -nr:false \
      -p:Version="${VERSION}" \
      -p:RaviaPackNuGet=true \
      -p:RaviaPackProject="${proj}" \
      -p:RaviaPackCameraNative=true \
      -p:NuGetAudit=false \
      -o "${OUTPUT_ABS}"
  done
fi

pack_opt_in() {
  local label="$1" prop="$2"; shift 2
  echo "=== Packing $# opt-in ${label} native packages (v${VERSION}) ==="
  for proj in "$@"; do
    echo "  -> dotnet pack ${proj}"
    dotnet pack "${REPO_ROOT}/${proj}" \
      -c Release \
      -nr:false \
      -p:Version="${VERSION}" \
      -p:RaviaPackNuGet=true \
      -p:RaviaPackProject="${proj}" \
      -p:"${prop}"=true \
      -p:NuGetAudit=false \
      -o "${OUTPUT_ABS}"
  done
}

if [ "${INCLUDE_AUDIO}" -eq 1 ]; then
  pack_opt_in Audio RaviaPackAudioNative \
    "src/Ravia.Audio.Apple/Ravia.Audio.Apple.csproj" \
    "src/Ravia.Audio.Android/Ravia.Audio.Android.csproj"
fi

if [ "${INCLUDE_WEBVIEW}" -eq 1 ]; then
  pack_opt_in WebView RaviaPackWebViewNative \
    "src/Ravia.WebView.Apple/Ravia.WebView.Apple.csproj" \
    "src/Ravia.WebView.Android/Ravia.WebView.Android.csproj"
fi

if [ "${INCLUDE_BILLING}" -eq 1 ]; then
  pack_opt_in Billing RaviaPackBillingNative \
    "src/Ravia.Billing.Apple/Ravia.Billing.Apple.csproj" \
    "src/Ravia.Billing.Android/Ravia.Billing.Android.csproj"
fi

if [ "${INCLUDE_PUSH}" -eq 1 ]; then
  pack_opt_in PushNotifications RaviaPackPushNotificationsNative \
    "src/Ravia.PushNotifications.Apple/Ravia.PushNotifications.Apple.csproj" \
    "src/Ravia.PushNotifications.Android/Ravia.PushNotifications.Android.csproj"
fi

if [ "${INCLUDE_THREE}" -eq 1 ]; then
  THREE_PROJECTS=(
    "src/Ravia.Native.Three.osx-arm64/Ravia.Native.Three.osx-arm64.csproj"
    "src/Ravia.Native.Three.ios/Ravia.Native.Three.ios.csproj"
    "src/Ravia.Native.Three.android-arm64/Ravia.Native.Three.android-arm64.csproj"
    "src/Ravia.Three/Ravia.Three.csproj"
    "src/Ravia.Three.Addons/Ravia.Three.Addons.csproj"
  )
  echo "=== Packing ${#THREE_PROJECTS[@]} opt-in Ravia.Three packages (v${VERSION}) ==="
  for proj in "${THREE_PROJECTS[@]}"; do
    echo "  -> dotnet pack ${proj}"
    dotnet pack "${REPO_ROOT}/${proj}" \
      -c Release \
      -nr:false \
      -p:Version="${VERSION}" \
      -p:RaviaPackNuGet=true \
      -p:RaviaPackProject="${proj}" \
      -p:NuGetAudit=false \
      -o "${OUTPUT_ABS}"
  done
fi

# Note: --include-macos-host is accepted for backward compatibility; Ravia.Host.MacOS is in the default 40-package suite.

if [ -z "${NDK_LLVM_BIN:-}" ]; then
  for _sdk_candidate in "${ANDROID_NDK_HOME:-}" "${ANDROID_NDK_ROOT:-}" "${ANDROID_HOME:-}" "${ANDROID_SDK_ROOT:-}" "${HOME}/Library/Android/sdk" "${HOME}/Android/Sdk"; do
    [ -n "${_sdk_candidate}" ] || continue
    if [ -x "${_sdk_candidate}/toolchains/llvm/prebuilt/darwin-x86_64/bin/llvm-nm" ]; then
      NDK_LLVM_BIN="${_sdk_candidate}/toolchains/llvm/prebuilt/darwin-x86_64/bin"
      break
    fi
    if [ -d "${_sdk_candidate}/ndk" ]; then
      _ndk_bin="$(find "${_sdk_candidate}/ndk" -maxdepth 7 -name llvm-nm 2>/dev/null | sort -r | head -n 1 || true)"
      if [ -n "${_ndk_bin}" ] && [ -x "${_ndk_bin}" ]; then
        NDK_LLVM_BIN="$(dirname "${_ndk_bin}")"
        break
      fi
    fi
  done
fi

echo "=== Auditing generated .nupkg manifests and native payloads ==="
python3 - "${OUTPUT_ABS}" "${VERSION}" "${INCLUDE_CAMERA}" "${INCLUDE_AUDIO}" "${INCLUDE_WEBVIEW}" "${INCLUDE_BILLING}" "${INCLUDE_PUSH}" "${INCLUDE_THREE}" "${NDK_LLVM_BIN:-}" "${INCLUDE_MACOS_HOST}" "${REPO_ROOT}" <<'PY'
import hashlib
import json
import platform
import re
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

out_dir = Path(sys.argv[1])
version = sys.argv[2]
include_camera = sys.argv[3] == "1"
include_audio = sys.argv[4] == "1"
include_webview = sys.argv[5] == "1"
include_billing = sys.argv[6] == "1"
include_push = sys.argv[7] == "1"
include_three = sys.argv[8] == "1"
ndk_llvm_bin = sys.argv[9]
include_macos_host = sys.argv[10] == "1"
repo_root = Path(sys.argv[11])

expected_ids = {
    "Ravia.Bridge",
    "Ravia",
    "Ravia.Navigation",
    "Ravia.Controls",
    "Ravia.Fx",
    "Ravia.Compiler",
    "Ravia.Gpu",
    "Ravia.Host",
    "Ravia.Host.MacOS",
    "Ravia.Host.iOS",
    "Ravia.Host.Android",
    "Ravia.Bridge.MauiEssentials",
    "Ravia.Native.osx-arm64",
    "Ravia.Native.ios",
    "Ravia.Native.android-arm64",
    "Ravia.App",
    "Ravia.Testing",
    "Ravia.Diagnostics",
    "Ravia.Video",
    "Ravia.Video.Apple",
    "Ravia.Maps",
    "Ravia.MapLibre",
    "Ravia.A2Ui",
    "Ravia.A2Ui.Video",
    "Ravia.RichText",
    "Ravia.Sqlite",
    "Ravia.Rust",
    "Ravia.Camera",
    "Ravia.Audio",
    "Ravia.WebView",
    "Ravia.Billing",
    "Ravia.PushNotifications",
    "Ravia.Web",
    "Ravia.WebGpu",
    "Ravia.Video.Web",
    "Ravia.MapLibre.Web",
    "Ravia.Audio.Web",
    "Ravia.Camera.Web",
    "Ravia.Templates",
    "Ravia.Cli",
}
if include_camera:
    expected_ids.update({"Ravia.Camera.Apple", "Ravia.Camera.Android"})
if include_audio:
    expected_ids.update({"Ravia.Audio.Apple", "Ravia.Audio.Android"})
if include_webview:
    expected_ids.update({"Ravia.WebView.Apple", "Ravia.WebView.Android"})
if include_billing:
    expected_ids.update({"Ravia.Billing.Apple", "Ravia.Billing.Android"})
if include_push:
    expected_ids.update({"Ravia.PushNotifications.Apple", "Ravia.PushNotifications.Android"})
if include_three:
    expected_ids.update({
        "Ravia.Three",
        "Ravia.Three.Addons",
        "Ravia.Native.Three.osx-arm64",
        "Ravia.Native.Three.ios",
        "Ravia.Native.Three.android-arm64",
    })

expected_files = {f"{pid}.{version}.nupkg" for pid in expected_ids}
actual_files = {p.name for p in out_dir.glob("*.nupkg")}
missing = sorted(expected_files - actual_files)
extra = sorted(actual_files - expected_files)
assert not missing and not extra, f"Package set mismatch! missing={missing} extra={extra}"

snupkg_suffix = f".{version}.snupkg"
for snupkg_path in sorted(out_dir.glob("*.snupkg")):
    name = snupkg_path.name
    assert name.endswith(snupkg_suffix), f"Unexpected symbol package version/name: {name}"
    pkg_id = name[:-len(snupkg_suffix)]
    assert pkg_id in expected_ids, f"Unexpected symbol package ID not in manifest: {name}"

def load_pkg(pkg_id: str):
    path = out_dir / f"{pkg_id}.{version}.nupkg"
    with zipfile.ZipFile(path, "r") as zf:
        names = zf.namelist()
        nuspecs = [n for n in names if n.endswith(".nuspec") and "/" not in n]
        assert len(nuspecs) == 1, f"{pkg_id}: expected 1 root nuspec, got {nuspecs}"
        root = ET.fromstring(zf.read(nuspecs[0]))
    return names, root

def get_dep_groups(root):
    ns = {"n": root.tag.split("}")[0].strip("{")} if "}" in root.tag else {}
    prefix = "n:" if ns else ""
    groups = {}
    for grp in root.findall(f".//{prefix}dependencies/{prefix}group", ns):
        tfm = grp.attrib.get("targetFramework", "")
        assert tfm not in groups, f"Duplicate dependency group: {tfm}"
        deps = {}
        for dep in grp.findall(f"{prefix}dependency", ns):
            assert dep.attrib["id"] not in deps, f"Duplicate dependency: {dep.attrib['id']} in {tfm}"
            deps[dep.attrib["id"]] = dict(dep.attrib)
        groups[tfm] = deps
    return groups

# 1. Ravia.Native.* payloads
osx_names, _ = load_pkg("Ravia.Native.osx-arm64")
assert "runtimes/osx-arm64/native/libravia_native.dylib" in osx_names, osx_names
assert "native/osx-arm64/libravia_native.a" in osx_names, osx_names
assert "buildTransitive/Ravia.Native.osx-arm64.targets" in osx_names, osx_names

def verify_ios_exports(pkg_id):
    """Match the exact names used by strip to each packaged engine, including the selected flavour."""
    import subprocess
    import tempfile

    with zipfile.ZipFile(out_dir / f"{pkg_id}.{version}.nupkg") as package, tempfile.TemporaryDirectory() as tmp:
        for slice_name in ("ios-arm64", "ios-arm64-simulator"):
            archive = package.extract(f"native/ios/ravia_native.xcframework/{slice_name}/libravia_native.a", tmp)
            symbols = subprocess.check_output(["xcrun", "nm", "--no-llvm-bc", "-gmU", archive], text=True)
            defined = [line for line in symbols.splitlines() if " external " in line and " private external " not in line]
            expected = sorted({name for name in (line.split()[-1] for line in defined) if name.startswith("_ravia_")})
            hidden = {name for name in (line.split()[-1] for line in symbols.splitlines() if " private external " in line) if name.startswith("_ravia_")}
            allowed = {f"_ravia_basisu_{name}" for name in ("init", "state_bytes", "transcode")} if pkg_id == "Ravia.Native.Three.ios" else set()
            assert hidden == allowed, f"{pkg_id} {slice_name}: unexpected hidden symbols {sorted(hidden ^ allowed)}"
            actual = package.read(f"native/ios/{slice_name}.exports").decode("utf-8-sig").splitlines()
            assert actual == expected, f"{pkg_id} export manifest mismatch for {slice_name}"
            assert "_ravia_context_create" in actual, f"{pkg_id} missing context constructor for {slice_name}"
            assert ("_ravia_three_renderer_create" in actual) == (pkg_id == "Ravia.Native.Three.ios"), pkg_id

verify_ios_exports("Ravia.Native.ios")
if include_three:
    verify_ios_exports("Ravia.Native.Three.ios")

ios_names, _ = load_pkg("Ravia.Native.ios")
assert "native/ios/ravia_native.xcframework/Info.plist" in ios_names, ios_names
assert "native/ios/ravia_native.xcframework/ios-arm64/libravia_native.a" in ios_names, ios_names
assert "native/ios/ravia_native.xcframework/ios-arm64-simulator/libravia_native.a" in ios_names, ios_names
assert "buildTransitive/Ravia.Native.ios.targets" in ios_names, ios_names

and_names, _ = load_pkg("Ravia.Native.android-arm64")
assert "native/android/arm64-v8a/libravia_native.so" in and_names, and_names
assert "buildTransitive/Ravia.Native.android-arm64.targets" in and_names, and_names

# 2. Ravia.Host.iOS & Ravia.Host.Android: zero embedded libravia_native + exact Ravia.Native.* deps
ios_host_names, ios_host_spec = load_pkg("Ravia.Host.iOS")
assert not any("libravia_native" in n for n in ios_host_names), f"Duplicate native lib in Ravia.Host.iOS: {ios_host_names}"
ios_host_groups = get_dep_groups(ios_host_spec)
assert any("Ravia.Native.ios" in deps for deps in ios_host_groups.values()), f"Missing Ravia.Native.ios dep: {ios_host_groups}"

and_host_names, and_host_spec = load_pkg("Ravia.Host.Android")
assert not any("libravia_native" in n or n.lower().endswith((".aar", ".so")) for n in and_host_names), f"Duplicate native lib in Ravia.Host.Android: {and_host_names}"
and_host_groups = get_dep_groups(and_host_spec)
assert any("Ravia.Native.android-arm64" in deps for deps in and_host_groups.values()), f"Missing Ravia.Native.android-arm64 dep: {and_host_groups}"

# The installed .NET 11 Android workload supplies the platform version.
assert len(and_host_groups) == 1, and_host_groups
and_host_tfm, and_host_deps = next(iter(and_host_groups.items()))
assert re.fullmatch(r"net11\.0-android(?:[0-9]+(?:\.[0-9]+)?)?", and_host_tfm), and_host_tfm
assert set(and_host_deps) == {
    "Ravia", "Ravia.Bridge", "Ravia.Gpu", "Ravia.Host", "Ravia.Native.android-arm64", "Ravia.Video"
}, and_host_groups
for assembly in ("Ravia.Host.Android", "Ravia.Host.Android.Core", "Ravia.Video.Android"):
    for extension in ("dll", "xml"):
        asset = f"lib/{and_host_tfm}/{assembly}.{extension}"
        assert and_host_names.count(asset) == 1, f"Expected one Android host asset: {asset}"

# 3. Ravia.Testing: TFM-scoped Ravia.Native.osx-arm64 on net11.0 ONLY
test_names, test_spec = load_pkg("Ravia.Testing")
assert "lib/net11.0/Ravia.Testing.dll" in test_names, test_names
assert "lib/net11.0/Ravia.Testing.xml" in test_names, test_names
assert "buildTransitive/Ravia.Testing.targets" in test_names, test_names
test_groups = get_dep_groups(test_spec)
assert "Ravia.Native.osx-arm64" in test_groups.get("net11.0", {}), f"Ravia.Testing net11.0 missing Ravia.Native.osx-arm64: {test_groups}"
assert "Ravia.Native.osx-arm64" not in test_groups.get("net11.0-ios16.0", {}), f"Ravia.Testing ios leaked macOS native: {test_groups}"
assert "Ravia.Native.osx-arm64" not in test_groups.get("net11.0-android28.0", {}), f"Ravia.Testing android leaked macOS native: {test_groups}"

# 4. Ravia.App & Ravia.Gpu: pure managed IL Ravia.Gpu + 3 TFM groups & Ravia.App.Native.{props,targets} in Ravia.App
gpu_names, _ = load_pkg("Ravia.Gpu")
bad_gpu_entries = [n for n in gpu_names if "libravia_native" in n or "ravia_native." in n or n.endswith((".dylib", ".so", ".a", ".lib", ".targets"))]
assert not bad_gpu_entries, f"Ravia.Gpu must remain pure managed IL with zero native/Cargo assets: {bad_gpu_entries}"

app_names, app_spec = load_pkg("Ravia.App")
assert "buildTransitive/Ravia.App.props" in app_names
assert "buildTransitive/Ravia.App.Native.props" in app_names
assert "buildTransitive/Ravia.App.targets" in app_names
assert "buildTransitive/Ravia.App.Native.targets" in app_names
assert "build/Ravia.App.Native.props" in app_names
assert "build/Ravia.App.Native.targets" in app_names
app_groups = get_dep_groups(app_spec)
for tfm in ("net11.0", "net11.0-ios16.0", "net11.0-android28.0"):
    assert tfm in app_groups, f"Ravia.App missing TFM group {tfm}: {app_groups.keys()}"
    comp = app_groups[tfm].get("Ravia.Compiler")
    assert comp is not None, f"Ravia.App {tfm} missing Ravia.Compiler"
    inc = set(comp.get("include", "").split(","))
    assert {"Analyzers", "Build", "BuildTransitive"}.issubset(inc), f"Ravia.App {tfm} Ravia.Compiler include={comp}"
assert "Ravia.Native.osx-arm64" not in app_groups["net11.0"], f"Ravia.App net11.0 must stay strictly portable (no macOS native dep): {app_groups['net11.0']}"
assert "Ravia.Native.osx-arm64" not in app_groups["net11.0-ios16.0"]
assert "Ravia.Native.osx-arm64" not in app_groups["net11.0-android28.0"]

# 4b. Ravia.Host.MacOS: managed AppKit host + head-only buildTransitive targets, 0 native dylibs/archives
macos_host_names, macos_host_spec = load_pkg("Ravia.Host.MacOS")
bad_macos_host = [n for n in macos_host_names if n.endswith((".dylib", ".so", ".a", ".lib", ".aar")) or ".xcframework/" in n]
assert not bad_macos_host, f"Ravia.Host.MacOS must not bundle native binaries: {bad_macos_host}"
for required in (
    "lib/net11.0/Ravia.Host.MacOS.dll",
    "lib/net11.0/Ravia.Host.MacOS.xml",
    "build/Ravia.Host.MacOS.targets",
    "buildTransitive/Ravia.Host.MacOS.targets",
):
    assert required in macos_host_names, f"Ravia.Host.MacOS missing {required}"
macos_host_groups = get_dep_groups(macos_host_spec)
assert any("Ravia.Host" in deps for deps in macos_host_groups.values()), f"Ravia.Host.MacOS missing Ravia.Host dep: {macos_host_groups}"
for deps in macos_host_groups.values():
    assert not any(d.startswith("Ravia.Native.") for d in deps), f"Ravia.Host.MacOS must not depend directly on Ravia.Native.*: {deps}"

# 5. Ravia.MapLibre, Ravia.A2Ui, Ravia.Cli single-copy dylib
ml_names, _ = load_pkg("Ravia.MapLibre")
assert "buildTransitive/Ravia.MapLibre.targets" in ml_names, ml_names

a2ui_names, _ = load_pkg("Ravia.A2Ui")
assert "analyzers/dotnet/cs/Ravia.A2Ui.Generators.dll" in a2ui_names, a2ui_names

sqlite_names, _ = load_pkg("Ravia.Sqlite")
assert "analyzers/dotnet/cs/Ravia.Sqlite.Generators.dll" in sqlite_names, sqlite_names
assert "buildTransitive/Ravia.Sqlite.targets" in sqlite_names, sqlite_names

cli_names, _ = load_pkg("Ravia.Cli")
cli_dylibs = [n for n in cli_names if n.endswith("libravia_native.dylib")]
assert cli_dylibs == ["tools/net11.0/any/runtimes/osx-arm64/native/libravia_native.dylib"], f"Expected single-copy CLI dylib, got {cli_dylibs}"

# 6. M12 Production Web packages (Ravia.Web, Ravia.WebGpu, and 4 opt-in .Web adapters)
def assert_no_native_binaries(pkg_id: str, names):
    bad = [n for n in names if n.endswith((".dylib", ".so", ".a", ".aar")) or ".xcframework/" in n]
    assert not bad, f"{pkg_id} must not bundle native desktop/mobile binaries: {bad}"

web_names, web_spec = load_pkg("Ravia.Web")
assert_no_native_binaries("Ravia.Web", web_names)
for required in (
    "lib/net11.0/Ravia.Web.dll",
    "lib/net11.0/Ravia.Web.xml",
    "build/Ravia.Web.props",
    "build/Ravia.Web.targets",
    "buildTransitive/Ravia.Web.props",
    "buildTransitive/Ravia.Web.targets",
    "staticwebassets/ravia-web.js",
    "staticwebassets/ravia-web-parity.js",
    "staticwebassets/ravia-web-canvas2d.js",
    "staticwebassets/ravia-web.css",
    "staticwebassets/ravia-bridges.js",
    "tools/devhost/Ravia.Web.DevHost.dll",
    "tools/devhost/Ravia.Web.DevHost.runtimeconfig.json",
    "tools/devhost/Ravia.Web.DevHost.deps.json",
):
    assert required in web_names, f"Ravia.Web missing {required}"
for deps in get_dep_groups(web_spec).values():
    assert "Ravia.Web.DevHost" not in deps, f"Ravia.Web must not expose Ravia.Web.DevHost as a NuGet dependency: {deps}"

webgpu_names, webgpu_spec = load_pkg("Ravia.WebGpu")
assert_no_native_binaries("Ravia.WebGpu", webgpu_names)
for required in (
    "lib/net11.0/Ravia.WebGpu.dll",
    "lib/net11.0/Ravia.WebGpu.xml",
    "build/Ravia.WebGpu.targets",
    "buildTransitive/Ravia.WebGpu.targets",
    "staticwebassets/ravia-webgpu.js",
    "staticwebassets/ravia-webgpu-canvas2d.js",
    "staticwebassets/ravia-webgpu-fx.js",
    "staticwebassets/ravia-webgpu-input.js",
    "staticwebassets/ravia-webgpu-ime.js",
    "staticwebassets/ravia-webgpu-lifecycle.js",
    "staticwebassets/ravia-webgpu-raster.js",
    "staticwebassets/ravia-webgpu-viewport.js",
    "staticwebassets/ravia-primitives.wgsl",
    "staticwebassets/ravia-blur-kawase.wgsl",
    "staticwebassets/ravia-fx-core.wgsl",
    "staticwebassets/ravia-fx-procedural.wgsl",
    "staticwebassets/ravia-light-sdf.wgsl",
):
    assert required in webgpu_names, f"Ravia.WebGpu missing {required}"
webgpu_groups = get_dep_groups(webgpu_spec)
assert any("Ravia.Web" in deps for deps in webgpu_groups.values()), f"Ravia.WebGpu missing Ravia.Web dep: {webgpu_groups}"

# 7. M13 pure-C# opt-in Ravia.Fx package (zero native binaries, zero Ravia.Native.*/Ravia.Web* deps)
fx_names, fx_spec = load_pkg("Ravia.Fx")
assert_no_native_binaries("Ravia.Fx", fx_names)
for required in ("lib/net11.0/Ravia.Fx.dll", "lib/net11.0/Ravia.Fx.xml"):
    assert required in fx_names, f"Ravia.Fx missing {required}"
fx_groups = get_dep_groups(fx_spec)
assert any("Ravia" in deps for deps in fx_groups.values()), f"Ravia.Fx missing Ravia dep: {fx_groups}"
for deps in fx_groups.values():
    bad_deps = [d for d in deps if d.startswith(("Ravia.Native.", "Ravia.Web"))]
    assert not bad_deps, f"Ravia.Fx must not depend on native or web host packages: {bad_deps}"

web_adapter_assets = {
    "Ravia.Video.Web": ("staticwebassets/ravia-web-video.js",),
    "Ravia.MapLibre.Web": ("staticwebassets/ravia-web-maplibre.js", "staticwebassets/ravia-web-maplibre-overlays.js"),
    "Ravia.Audio.Web": ("staticwebassets/ravia-web-audio.js", "staticwebassets/ravia-web-audio-worklet.js"),
    "Ravia.Camera.Web": ("staticwebassets/ravia-web-camera.js",),
}
for pkg_id, expected_assets in web_adapter_assets.items():
    pkg_names, pkg_spec = load_pkg(pkg_id)
    assert_no_native_binaries(pkg_id, pkg_names)
    for required in (
        f"lib/net11.0/{pkg_id}.dll",
        f"lib/net11.0/{pkg_id}.xml",
        f"build/{pkg_id}.targets",
        f"buildTransitive/{pkg_id}.targets",
        *expected_assets,
    ):
        assert required in pkg_names, f"{pkg_id} missing {required}"
    pkg_groups = get_dep_groups(pkg_spec)
    assert any("Ravia.Web" in deps for deps in pkg_groups.values()), f"{pkg_id} missing Ravia.Web dep: {pkg_groups}"

# 8. M9c.1 / M9c.2 first-party plugin metadata & Ravia.Video.Apple pure-IL audit
app_names, _ = load_pkg("Ravia.App")
for required in ("buildTransitive/Ravia.App.Plugins.targets", "build/Ravia.App.Plugins.targets"):
    assert required in app_names, f"Ravia.App missing {required}"

vid_apple_names, vid_apple_spec = load_pkg("Ravia.Video.Apple")
assert_no_native_binaries("Ravia.Video.Apple", vid_apple_names)
for required in ("lib/net11.0/Ravia.Video.Apple.dll", "lib/net11.0/Ravia.Video.Apple.xml"):
    assert required in vid_apple_names, f"Ravia.Video.Apple missing {required}"
vid_apple_groups = get_dep_groups(vid_apple_spec)
assert any("Ravia.Video" in deps for deps in vid_apple_groups.values()), f"Ravia.Video.Apple missing Ravia.Video dep: {vid_apple_groups}"

for plugin_pkg in ("Ravia.Video", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView"):
    pkg_path = out_dir / f"{plugin_pkg}.{version}.nupkg"
    with zipfile.ZipFile(pkg_path) as zf:
        assert "ravia/ravia.plugin.json" in zf.namelist(), f"{plugin_pkg} missing ravia/ravia.plugin.json"
        manifest = json.loads(zf.read("ravia/ravia.plugin.json").decode("utf-8"))
        assert manifest.get("schemaVersion") == 1, f"{plugin_pkg} invalid schemaVersion: {manifest}"
        assert manifest.get("id") == plugin_pkg, f"{plugin_pkg} manifest id mismatch: {manifest}"
        assert manifest.get("version") == version, f"{plugin_pkg} manifest version {manifest.get('version')} != --version {version}"
        for os_key, plat in (manifest.get("platforms") or {}).items():
            assert plat.get("version") == version, f"{plugin_pkg} platforms.{os_key}.version {plat.get('version')} != --version {version}"

def verify_xcframework(plugin):
    """Every framework file is in the package once, unchanged and under its own path, also without a file extension."""
    folder = f"native/build/Ravia{plugin}Apple.xcframework"
    source = repo_root / f"src/Ravia.{plugin}.Apple" / folder
    files = {path.relative_to(source).as_posix(): path for path in source.rglob("*") if path.is_file() and path.name != ".DS_Store"}
    assert files, f"Ravia.{plugin}.Apple: {source} is empty"
    with zipfile.ZipFile(out_dir / f"Ravia.{plugin}.Apple.{version}.nupkg") as package:
        actual = sorted(name for name in package.namelist() if name.startswith(f"{folder}/"))
        assert actual == sorted(f"{folder}/{name}" for name in files), f"Ravia.{plugin}.Apple: wrong framework files {actual}"
        changed = [name for name, path in files.items() if package.read(f"{folder}/{name}") != path.read_bytes()]
        assert not changed, f"Ravia.{plugin}.Apple: changed content {changed}"

def verify_android_adapter(pkg_id: str, portable_id: str, allow_androidx: bool = False):
    """Optional Android adapters depend on published Ravia.Host.Android and never leak Core, Video, or .so files."""
    names, spec = load_pkg(pkg_id)
    assert not any("libravia_native" in n or n.lower().endswith(".so") for n in names), f"Native lib leaked into {pkg_id}: {names}"
    groups = get_dep_groups(spec)
    assert len(groups) == 1, f"{pkg_id}: expected 1 Android dependency group, got {groups}"
    tfm, deps = next(iter(groups.items()))
    assert re.fullmatch(r"net11\.0-android(?:[0-9]+(?:\.[0-9]+)?)?", tfm), f"{pkg_id}: unexpected TFM {tfm}"
    assert deps.get("Ravia.Host.Android", {}).get("version") == version, f"{pkg_id}: missing Ravia.Host.Android {version} dep: {deps}"
    assert deps.get("Ravia.Host.Android", {}).get("exclude") == "Build,Analyzers", f"{pkg_id}: unexpected Ravia.Host.Android exclude: {deps}"
    assert {portable_id, "Ravia", "Ravia.Bridge"}.issubset(deps), f"{pkg_id}: missing core/portable deps: {deps}"
    leaked = set(deps).intersection({"Ravia.Host.Android.Core", "Ravia.Video", "Ravia.Video.Android"})
    assert not leaked, f"{pkg_id}: leaked private/video dependencies: {sorted(leaked)}"
    if not allow_androidx:
        assert not any(d.startswith("Xamarin.AndroidX") for d in deps), f"{pkg_id} must not depend on AndroidX: {deps}"
    for ext in ("dll", "xml"):
        assert names.count(f"lib/{tfm}/{pkg_id}.{ext}") == 1, f"{pkg_id}: missing lib/{tfm}/{pkg_id}.{ext}"
    return names, groups

if include_camera:
    cam_apple_names, _ = load_pkg("Ravia.Camera.Apple")
    verify_xcframework("Camera")
    assert "buildTransitive/Ravia.Camera.Apple.targets" in cam_apple_names, cam_apple_names
    assert "native/build/RaviaCameraApple.xcframework/Info.plist" in cam_apple_names, cam_apple_names
    cam_android_names, _ = verify_android_adapter("Ravia.Camera.Android", "Ravia.Camera")
    assert "buildTransitive/Ravia.Camera.Android.targets" in cam_android_names, cam_android_names
    assert "native/build/outputs/aar/ravia-camera-android-release.aar" in cam_android_names, cam_android_names

if include_audio:
    aud_apple_names, _ = load_pkg("Ravia.Audio.Apple")
    verify_xcframework("Audio")
    assert "buildTransitive/Ravia.Audio.Apple.targets" in aud_apple_names, aud_apple_names
    assert "native/build/RaviaAudioApple.xcframework/Info.plist" in aud_apple_names, aud_apple_names
    verify_android_adapter("Ravia.Audio.Android", "Ravia.Audio")

if include_webview:
    wv_apple_names, _ = load_pkg("Ravia.WebView.Apple")
    verify_xcframework("WebView")
    assert "buildTransitive/Ravia.WebView.Apple.targets" in wv_apple_names, wv_apple_names
    assert "native/build/RaviaWebViewApple.xcframework/Info.plist" in wv_apple_names, wv_apple_names
    _, wv_groups = verify_android_adapter("Ravia.WebView.Android", "Ravia.WebView", allow_androidx=True)
    assert any(deps.get("Xamarin.AndroidX.WebKit", {}).get("version", "").startswith("1.18.0") for deps in wv_groups.values()), f"Ravia.WebView.Android missing Xamarin.AndroidX.WebKit 1.18.0 dep: {wv_groups}"

if include_billing:
    bill_apple_names, _ = load_pkg("Ravia.Billing.Apple")
    verify_xcframework("Billing")
    assert "buildTransitive/Ravia.Billing.Apple.targets" in bill_apple_names, bill_apple_names
    assert "native/build/RaviaBillingApple.xcframework/Info.plist" in bill_apple_names, bill_apple_names
    bill_android_names, _ = verify_android_adapter("Ravia.Billing.Android", "Ravia.Billing")
    assert "buildTransitive/Ravia.Billing.Android.targets" in bill_android_names, bill_android_names
    assert "native/build/outputs/aar/ravia-billing-android-release.aar" in bill_android_names, bill_android_names

if include_push:
    push_apple_names, _ = load_pkg("Ravia.PushNotifications.Apple")
    verify_xcframework("PushNotifications")
    assert "buildTransitive/Ravia.PushNotifications.Apple.targets" in push_apple_names, push_apple_names
    assert "native/build/RaviaPushNotificationsApple.xcframework/Info.plist" in push_apple_names, push_apple_names
    push_android_names, _ = verify_android_adapter("Ravia.PushNotifications.Android", "Ravia.PushNotifications")
    assert "buildTransitive/Ravia.PushNotifications.Android.targets" in push_android_names, push_android_names
    assert "native/build/outputs/aar/ravia-push-android-release.aar" in push_android_names, push_android_names

# SW4 M14 software-renderer symbol audit (always runs on base desktop & mobile native packages):
# 1. Exported C-ABI stub ravia_software_create must exist on all targets (NativeAOT <DirectPInvoke> parity).
# 2. Full-table demangled/mangled ravia_software:: symbols must exist (> 0) on desktop osx-arm64
#    and be completely omitted (0) on mobile iOS (both slices) and Android arm64-v8a.
import shutil as _sw4_shutil
import subprocess as _sw4_subprocess
import tempfile as _sw4_tempfile

def _audit_sw4_symbols(pkg_id: str, member: str, expect_software_impl: bool) -> None:
    with zipfile.ZipFile(out_dir / f"{pkg_id}.{version}.nupkg") as zf, _sw4_tempfile.TemporaryDirectory() as tmp:
        path = Path(zf.extract(member, tmp))
        is_so = member.endswith(".so")
        nm = (f"{ndk_llvm_bin}/llvm-nm" if ndk_llvm_bin else _sw4_shutil.which("llvm-nm")) if is_so else _sw4_shutil.which("nm")
        assert nm and Path(nm).exists(), f"Missing nm/llvm-nm tool required for SW4 symbol audit of {pkg_id}:{member} (checked: {nm!r})"
        exported = _sw4_subprocess.run([nm, "-gD" if is_so else "-g", str(path)], capture_output=True, text=True, check=False).stdout
        assert "ravia_software_create" in exported, f"{pkg_id}:{member} missing exported ravia_software_create C-ABI symbol"
        full_syms = _sw4_subprocess.run([nm, str(path)], capture_output=True, text=True, check=False).stdout
        assert len(full_syms.splitlines()) > 100, f"{pkg_id}:{member} symbol table unexpectedly empty/stripped; cannot audit SW4"
        sw_matches = [
            ln
            for ln in full_syms.splitlines()
            if (
                "14ravia_software" in ln
                or "ravia_software::" in ln
                or "12ravia_native8software" in ln
                or "ravia_native::software::" in ln
            )
        ]
        if expect_software_impl:
            assert len(sw_matches) > 0, f"{pkg_id}:{member} missing desktop software:: implementation symbols (SW4)"
        else:
            assert len(sw_matches) == 0, f"{pkg_id}:{member} unexpectedly contains {len(sw_matches)} software:: symbols (SW4 mobile omission violated)"

for _pkg_id, _member, _expect_impl in (
    ("Ravia.Native.osx-arm64", "runtimes/osx-arm64/native/libravia_native.dylib", True),
    ("Ravia.Native.osx-arm64", "native/osx-arm64/libravia_native.a", True),
    ("Ravia.Native.ios", "native/ios/ravia_native.xcframework/ios-arm64/libravia_native.a", False),
    ("Ravia.Native.ios", "native/ios/ravia_native.xcframework/ios-arm64-simulator/libravia_native.a", False),
    ("Ravia.Native.android-arm64", "native/android/arm64-v8a/libravia_native.so", False),
):
    _audit_sw4_symbols(_pkg_id, _member, _expect_impl)
print("Verified SW4 native symbols: desktop osx-arm64 includes software::; iOS (2 slices) & Android omit software:: while exporting ravia_software_create stubs")

if include_three:
    import shutil
    import subprocess
    import tempfile

    def exports_three(pkg_id: str, member: str) -> bool:
        """Whether a packaged native binary defines ravia_three_renderer_create."""
        with zipfile.ZipFile(out_dir / f"{pkg_id}.{version}.nupkg") as zf, tempfile.TemporaryDirectory() as tmp:
            path = Path(zf.extract(member, tmp))
            nm = shutil.which("nm") if not member.endswith(".so") else (f"{ndk_llvm_bin}/llvm-nm" if ndk_llvm_bin else shutil.which("llvm-nm"))
            if not nm:
                return None
            syms = subprocess.run([nm, "-gD" if member.endswith(".so") else "-g", str(path)], capture_output=True, text=True, check=False).stdout
            return "ravia_three_renderer_create" in syms

    payloads = {
        "osx-arm64": ["runtimes/osx-arm64/native/libravia_native.dylib", "native/osx-arm64/libravia_native.a"],
        "ios": [
            "native/ios/ravia_native.xcframework/ios-arm64/libravia_native.a",
            "native/ios/ravia_native.xcframework/ios-arm64-simulator/libravia_native.a",
        ],
        "android-arm64": ["native/android/arm64-v8a/libravia_native.so"],
    }
    for rid, members in payloads.items():
        three_names, _ = load_pkg(f"Ravia.Native.Three.{rid}")
        for props in (f"buildTransitive/Ravia.Native.Three.{rid}.props", f"build/Ravia.Native.Three.{rid}.props"):
            assert props in three_names, f"Ravia.Native.Three.{rid} missing {props}"
        for member in members:
            assert member in three_names, f"Ravia.Native.Three.{rid} missing {member}"
            three_has = exports_three(f"Ravia.Native.Three.{rid}", member)
            base_has = exports_three(f"Ravia.Native.{rid}", member)
            if three_has is None:
                print(f"WARNING: skipped the three-flavour symbol check for {member}: no nm tool (set ANDROID_NDK_HOME for llvm-nm)", file=sys.stderr)
                continue
            assert three_has, f"Ravia.Native.Three.{rid}:{member} lacks ravia_three_renderer_create"
            assert not base_has, f"Ravia.Native.{rid}:{member} unexpectedly exports ravia_three_renderer_create"

    three_lib_names, three_spec = load_pkg("Ravia.Three")
    for tfm in ("net11.0", "net11.0-ios16.0", "net11.0-android28.0"):
        assert f"lib/{tfm}/Ravia.Three.dll" in three_lib_names, f"Ravia.Three missing lib/{tfm}"
    three_groups = get_dep_groups(three_spec)
    expected_native = {
        "net11.0": "Ravia.Native.Three.osx-arm64",
        "net11.0-ios16.0": "Ravia.Native.Three.ios",
        "net11.0-android28.0": "Ravia.Native.Three.android-arm64",
    }
    for tfm, native_id in expected_native.items():
        deps = three_groups.get(tfm, {})
        natives = sorted(d for d in deps if d.startswith("Ravia.Native."))
        assert natives == [native_id], f"Ravia.Three {tfm} native deps {natives} != [{native_id}]"
    addons_names, _ = load_pkg("Ravia.Three.Addons")
    for targets in ("buildTransitive/Ravia.Three.Addons.targets", "build/Ravia.Three.Addons.targets"):
        assert targets in addons_names, f"Ravia.Three.Addons missing {targets}"
    for pkg_id in ("Ravia.Three", "Ravia.Three.Addons"):
        tool = [n for n in load_pkg(pkg_id)[0] if "ravia-model" in n or n.endswith((".mjs", ".cjs", ".js", ".wasm"))]
        assert not tool, f"{pkg_id} must not contain the model optimizer: {tool}"
    assert not (out_dir / f"Ravia.Three.{version}.snupkg").exists(), "Ravia.Three packs from a nuspec and must not emit a .snupkg"

def _run_tool_version(cmd):
    try:
        out = subprocess.check_output(cmd, cwd=repo_root, text=True, stderr=subprocess.STDOUT).strip()
        return out.splitlines()[0] if out else "unknown"
    except Exception:
        return "unavailable"

sys_name = platform.system().lower()
mach = platform.machine().lower()
rid_os = {"darwin": "osx", "windows": "win", "linux": "linux"}.get(sys_name, sys_name)
rid_arch = {"arm64": "arm64", "aarch64": "arm64", "x86_64": "x64", "amd64": "x64"}.get(mach, mach)
packages_manifest = {}
for nupkg in sorted(out_dir.glob("*.nupkg")):
    data = nupkg.read_bytes()
    packages_manifest[nupkg.name] = {
        "sha256": hashlib.sha256(data).hexdigest(),
        "bytes": len(data),
    }

build_manifest = {
    "schemaVersion": 1,
    "gitRevision": _run_tool_version(["git", "rev-parse", "HEAD"]),
    "hostOs": platform.system(),
    "hostCpu": platform.machine(),
    "rid": f"{rid_os}-{rid_arch}",
    "dotnetSdkVersion": _run_tool_version(["dotnet", "--version"]),
    "rustcVersion": _run_tool_version(["rustc", "--version"]),
    "abiVersion": 1,
    "rendererFeatures": {
        "software": True,
        "three": include_three,
    },
    "version": version,
    "packageCount": len(packages_manifest),
    "packages": packages_manifest,
}
(out_dir / "build-manifest.json").write_text(json.dumps(build_manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
print(f"PACK_NUGET_AUDIT_PASS ({len(expected_files)} packages verified at v{version}; build-manifest.json written)")
PY
