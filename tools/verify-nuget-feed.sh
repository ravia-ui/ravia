#!/usr/bin/env bash
set -euo pipefail

# Isolated local-NuGet-feed E2E verification harness for Ravia UI (zero RaviaRepoRoot).
# Scaffolds dotnet new ravia, ravia --split, ravialib, and raviaplugin against a local feed,
# verifies dotnet test (0 B GC), standalone Ravia.Cli preview, Release NativeAOT publish
# (0 trim/AOT warnings, 0 sidecar .dylib, Ravia.Diagnostics trimmed), and iOS/Android Release builds
# (0 trim warnings, 0 Ravia.Native.osx-arm64 in project.assets.json, 0 .dylib leaks).

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

DEFAULT_VERSION="$(python3 -c '
import xml.etree.ElementTree as ET, sys
root = ET.parse(sys.argv[1]).getroot()
ver = root.findtext(".//Version")
assert ver, "Missing <Version> in Directory.Build.props"
print(ver.strip())
' "${REPO_ROOT}/Directory.Build.props")"

FEED_DIR="${REPO_ROOT}/artifacts/nuget"
VERSION="${DEFAULT_VERSION}"
SKIP_MOBILE=0
SKIP_GPU_PREVIEW=0
SKIP_WEB=0
INCLUDE_THREE=0
WORKERS="${RAVIA_NUGET_VERIFY_WORKERS:-3}"

while [ $# -gt 0 ]; do
  case "$1" in
    --feed) FEED_DIR="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --skip-mobile) SKIP_MOBILE=1; shift ;;
    --skip-gpu-preview) SKIP_GPU_PREVIEW=1; shift ;;
    --skip-web) SKIP_WEB=1; shift ;;
    --include-three) INCLUDE_THREE=1; shift ;;
    --workers) WORKERS="$2"; shift 2 ;;
    --serial) WORKERS=1; shift ;;
    -h|--help)
      echo "Usage: $0 [--feed <dir>] [--version <semver>] [--skip-mobile] [--skip-gpu-preview] [--skip-web] [--include-three] [--workers N] [--serial]"
      exit 0
      ;;
    *)
      echo "error: unknown option '$1'" >&2
      exit 2
      ;;
  esac
done

FEED_ABS="$(cd "${FEED_DIR}" && pwd)"
if [ "${INCLUDE_THREE}" -eq 1 ] && [ ! -f "${FEED_ABS}/Ravia.Three.${VERSION}.nupkg" ]; then
  echo "error: missing ${FEED_ABS}/Ravia.Three.${VERSION}.nupkg — run tools/pack-nuget.sh --include-three first" >&2
  exit 1
fi
if [ ! -f "${FEED_ABS}/Ravia.App.${VERSION}.nupkg" ]; then
  echo "error: missing ${FEED_ABS}/Ravia.App.${VERSION}.nupkg — run tools/pack-nuget.sh first" >&2
  exit 1
fi
if [ ! -f "${FEED_ABS}/Ravia.Fx.${VERSION}.nupkg" ]; then
  echo "error: missing ${FEED_ABS}/Ravia.Fx.${VERSION}.nupkg — run tools/pack-nuget.sh first" >&2
  exit 1
fi
if [ "${SKIP_WEB}" -eq 0 ]; then
  for web_pkg in Ravia.Web Ravia.WebGpu Ravia.Video.Web Ravia.MapLibre.Web Ravia.Audio.Web Ravia.Camera.Web; do
    if [ ! -f "${FEED_ABS}/${web_pkg}.${VERSION}.nupkg" ]; then
      echo "error: missing ${FEED_ABS}/${web_pkg}.${VERSION}.nupkg — run tools/pack-nuget.sh first (or pass --skip-web)" >&2
      exit 1
    fi
  done
fi

STAGE_DIR="$(cd "$(mktemp -d "${TMPDIR:-/tmp}/ravia-nuget-verify-XXXXXX")" && pwd -P)"
cleanup() {
  local rc=$?
  dotnet build-server shutdown >/dev/null 2>&1 || true
  rm -rf "${STAGE_DIR}" 2>/dev/null || rm -rf "${STAGE_DIR}" 2>/dev/null || true
  exit "${rc}"
}
trap cleanup EXIT

export NUGET_PACKAGES="${STAGE_DIR}/nuget-packages"
export DOTNET_CLI_HOME="${STAGE_DIR}/dotnet-home"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export RAVIA_REPO_ROOT=""
unset RAVIA_REPO_ROOT
unset HTTP_PROXY HTTPS_PROXY http_proxy https_proxy

TEMPLATE_HIVE="${STAGE_DIR}/template-hive"
mkdir -p "${NUGET_PACKAGES}" "${TEMPLATE_HIVE}" "${DOTNET_CLI_HOME}"

cat > "${STAGE_DIR}/NuGet.Config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="ravia-local" value="${FEED_ABS}" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <config>
    <add key="globalPackagesFolder" value="${NUGET_PACKAGES}" />
  </config>
</configuration>
EOF

echo "=== 1. Installing Ravia.Templates & Ravia.Cli from local feed (v${VERSION}) ==="
dotnet new install "${FEED_ABS}/Ravia.Templates.${VERSION}.nupkg" --debug:custom-hive "${TEMPLATE_HIVE}"

CLI_TOOL_DIR="${STAGE_DIR}/cli-tools"
mkdir -p "${CLI_TOOL_DIR}"
dotnet tool install Ravia.Cli --version "${VERSION}" --tool-path "${CLI_TOOL_DIR}" --configfile "${STAGE_DIR}/NuGet.Config"

echo "=== 1b. Validating Ravia.Cli cold local tool restore & invocation (G6) ==="
LOCAL_TOOL_DIR="${STAGE_DIR}/local-tool-check"
mkdir -p "${LOCAL_TOOL_DIR}"
cp "${STAGE_DIR}/NuGet.Config" "${LOCAL_TOOL_DIR}/NuGet.Config"
(
  cd "${LOCAL_TOOL_DIR}"
  dotnet new tool-manifest
  dotnet tool install --local Ravia.Cli --version "${VERSION}" --configfile "${STAGE_DIR}/NuGet.Config"
  rm -rf "${DOTNET_CLI_HOME}/.dotnet/toolResolverCache"
  dotnet tool restore --configfile "${STAGE_DIR}/NuGet.Config"
  LOCAL_VER="$(dotnet tool run ravia -- --version)"
  echo "Verified cold local tool run: ${LOCAL_VER}"
  echo "${LOCAL_VER}" | grep -q "^ravia "
)

echo "=== 2. Validating single-project 'dotnet new ravia' in pure NuGet mode ==="
SINGLE_DIR="${STAGE_DIR}/SingleApp"
dotnet new ravia -n SingleApp --ravia-version "${VERSION}" -o "${SINGLE_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${SINGLE_DIR}/NuGet.Config"

# Must-Fail #1a: dotnet test (compiles .ravia via transitive Ravia.Compiler, resolves Ravia.Native.osx-arm64, 0 B GC)
dotnet test "${SINGLE_DIR}/SingleApp.Tests/SingleApp.Tests.csproj" -nr:false -p:NuGetAudit=false

# Must-Fail #1b: standalone Ravia.Cli check over the NuGet-mode project.
# Always verify GPU-free CPU preview ('ravia preview --renderer software') which runs identically on
# Metal Macs and GPU-less CI runners; additionally run default Metal preview unless --skip-gpu-preview is set.
if ! "${CLI_TOOL_DIR}/ravia" preview \
  --project "${SINGLE_DIR}/SingleApp/SingleApp.csproj" \
  --filter NotesPage \
  --themes light,dark \
  --renderer software \
  --fail-on-lint \
  --out "${STAGE_DIR}/single-preview-cpu-out"; then
  python3 -c '
import glob, json, sys
for f in sorted(glob.glob(sys.argv[1] + "/**/*.lint.json", recursive=True)):
    data = json.load(open(f))
    if data.get("violations"):
        print(f, data["violations"])
' "${STAGE_DIR}/single-preview-cpu-out" || true
  exit 1
fi
python3 - "${STAGE_DIR}/single-preview-cpu-out/index.json" <<'PY'
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8"))
assert data.get("totalArtifacts", 0) >= 2, f"Expected >= 2 CPU preview artifacts, got {data}"
assert data.get("totalErrors", 0) == 0, f"Unexpected CPU preview errors: {data}"
assert data.get("activeBackend") == "BuiltInCpu", f"Expected BuiltInCpu preview backend, got {data.get('activeBackend')}"
assert data.get("wgpuInitialized") is False, f"Expected wgpuInitialized=false in CPU preview, got {data.get('wgpuInitialized')}"
print(f"Verified pure-NuGet CPU 'ravia preview --renderer software': {data['totalArtifacts']} artifacts, BuiltInCpu, wgpuInitialized=false")
PY

if [ "${SKIP_GPU_PREVIEW}" -eq 1 ]; then
  "${CLI_TOOL_DIR}/ravia" schema \
    --project "${SINGLE_DIR}/SingleApp/SingleApp.csproj" \
    --format json \
    --out "${STAGE_DIR}/single-schema.json"
  python3 -c 'import json, sys; data = json.load(open(sys.argv[1])); assert data, "Empty schema output"' "${STAGE_DIR}/single-schema.json"
  echo "Verified Ravia.Cli schema output (--skip-gpu-preview)"
else
  if ! "${CLI_TOOL_DIR}/ravia" preview \
    --project "${SINGLE_DIR}/SingleApp/SingleApp.csproj" \
    --filter NotesPage \
    --themes light,dark \
    --fail-on-lint \
    --out "${STAGE_DIR}/single-preview-out"; then
    python3 -c '
import glob, json, sys
for f in sorted(glob.glob(sys.argv[1] + "/**/*.lint.json", recursive=True)):
    data = json.load(open(f))
    if data.get("violations"):
        print(f, data["violations"])
' "${STAGE_DIR}/single-preview-out" || true
    exit 1
  fi
fi

# Must-Fail #2: macOS Release NativeAOT publish (0 warnings, no managed .dll, no sidecar .dylib, Ravia.Diagnostics trimmed)
PUB_MAC="${STAGE_DIR}/pub-single-macos"
dotnet publish "${SINGLE_DIR}/SingleApp/SingleApp.csproj" -f net11.0 -c Release -nr:false -p:NuGetAudit=false -o "${PUB_MAC}"
test -x "${PUB_MAC}/SingleApp"
if [ -e "${PUB_MAC}/SingleApp.dll" ]; then
  echo "error: SingleApp.dll present — Release publish did not run NativeAOT" >&2
  exit 1
fi
if find "${PUB_MAC}" -name "libravia_native.dylib" | grep -q .; then
  echo "error: sidecar libravia_native.dylib leaked into NativeAOT publish output" >&2
  exit 1
fi
if strings "${PUB_MAC}/SingleApp" | grep -q "RaviaDiagnosticsAgent"; then
  echo "error: RaviaDiagnosticsAgent was not trimmed from Release NativeAOT binary" >&2
  exit 1
fi
if grep -q '"Ravia.Fx/' "${SINGLE_DIR}/SingleApp/obj/project.assets.json"; then
  echo "error: opt-in Ravia.Fx leaked into default SingleApp project.assets.json" >&2
  exit 1
fi
if strings "${PUB_MAC}/SingleApp" | grep -q "Ravia\.Fx\."; then
  echo "error: opt-in Ravia.Fx leaked into unreferenced SingleApp NativeAOT binary" >&2
  exit 1
fi
echo "Verified SingleApp Release NativeAOT binary: 0 sidecar .dylib, RaviaDiagnosticsAgent trimmed, 0 B Ravia.Fx bloat"

echo "=== 2a. Validating packaged SingleApp.app CPU-only macOS startup (M14 E7b) ==="
PKG_MAC_OUT="${STAGE_DIR}/single-macos-bundle"
"${CLI_TOOL_DIR}/ravia" package macos \
  --project "${SINGLE_DIR}/SingleApp/SingleApp.csproj" \
  --publish-dir "${PUB_MAC}" \
  --no-sign \
  --out "${PKG_MAC_OUT}"
APP_BIN="${PKG_MAC_OUT}/SingleApp.app/Contents/MacOS/SingleApp"
test -x "${APP_BIN}"
CPU_SMOKE_LOG="${STAGE_DIR}/single-app-cpu-smoke.log"
RAVIA_RENDERER=software RAVIA_NO_ERROR_DIALOG=1 "${APP_BIN}" --smoke-check | tee "${CPU_SMOKE_LOG}"
grep -q "BuiltInCpu" "${CPU_SMOKE_LOG}"
grep -q "WgpuInitialized=False" "${CPU_SMOKE_LOG}"
echo "Verified packaged SingleApp.app launches and renders in BuiltInCpu mode with WgpuInitialized=False"

# Architecture contract check: targeting osx-x64 with arm64-only Ravia.Native.osx-arm64 must fail fast on both apps and Library/test projects.
OSX_X64_LOG="${STAGE_DIR}/osx-x64-check.log"
if dotnet msbuild "${SINGLE_DIR}/SingleApp/SingleApp.csproj" -nologo -nr:false -t:_VerifyRaviaNativeOsxArchitecture -p:TargetFramework=net11.0 -p:RuntimeIdentifier=osx-x64 -p:Configuration=Release >"${OSX_X64_LOG}" 2>&1; then
  echo "error: expected osx-x64 architecture check to fail fast on SingleApp" >&2
  exit 1
fi
grep -q "Ravia.Native.osx-arm64 supports macOS Apple Silicon (osx-arm64) only" "${OSX_X64_LOG}"
if dotnet msbuild "${SINGLE_DIR}/SingleApp.Tests/SingleApp.Tests.csproj" -nologo -nr:false -t:_VerifyRaviaNativeOsxArchitecture -p:TargetFramework=net11.0 -p:RuntimeIdentifier=osx-x64 -p:Configuration=Debug >"${OSX_X64_LOG}" 2>&1; then
  echo "error: expected osx-x64 architecture check to fail fast on Library/test project SingleApp.Tests" >&2
  exit 1
fi
grep -q "Ravia.Native.osx-arm64 supports macOS Apple Silicon (osx-arm64) only" "${OSX_X64_LOG}"
echo "Verified osx-x64 fail-fast architecture error on Ravia.Native.osx-arm64 (app + test/library)"

step_fx_app() {
echo "=== 2b. Validating isolated opt-in 'ravia add fx' + Ravia.Fx NativeAOT publish (M13e) ==="
FX_DIR="${STAGE_DIR}/FxApp"
dotnet new ravia -n FxApp --ravia-version "${VERSION}" -o "${FX_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${FX_DIR}/NuGet.Config"
"${CLI_TOOL_DIR}/ravia" add fx --project "${FX_DIR}/FxApp/FxApp.csproj"
cat > "${FX_DIR}/FxApp/FxSmokeCheck.cs" <<'EOF'
using Ravia;
using Ravia.Fx;

namespace FxApp;

public static class FxSmokeCheck
{
    public static RenderCapabilities Required => RaviaFx.RequiredCapabilities;
    public static FxSpec CreateDefaultAurora() => FxSpec.Aurora();
}
EOF
dotnet test "${FX_DIR}/FxApp.Tests/FxApp.Tests.csproj" -nr:false -p:NuGetAudit=false
PUB_FX_MAC="${STAGE_DIR}/pub-fx-macos"
dotnet publish "${FX_DIR}/FxApp/FxApp.csproj" -f net11.0 -c Release -nr:false -p:NuGetAudit=false -o "${PUB_FX_MAC}"
test -x "${PUB_FX_MAC}/FxApp"
if find "${PUB_FX_MAC}" -name "libravia_native.dylib" | grep -q .; then
  echo "error: sidecar libravia_native.dylib leaked into FxApp NativeAOT publish output" >&2
  exit 1
fi
echo "Verified isolated FxApp ('ravia add fx'): 0 trim/AOT warnings, 0 sidecar .dylib leaks"
}

verify_ios_exports() {
  python3 - "$1" "${NUGET_PACKAGES}/$2/${VERSION}/native/ios" <<'PY'
import plistlib, re, subprocess, sys
from pathlib import Path

project, native = map(Path, sys.argv[1:])
apps = list((project / "bin/Release/net11.0-ios").glob("*/*.app"))
assert apps, f"No iOS app under {project}"
for app in apps:
    info = plistlib.loads((app / "Info.plist").read_bytes())
    executable = app / info["CFBundleExecutable"]
    slice_name = {"iphoneos": "ios-arm64", "iphonesimulator": "ios-arm64-simulator"}[info["DTPlatformName"]]
    expected = set((native / f"{slice_name}.exports").read_text(encoding="utf-8-sig").splitlines())
    output = subprocess.check_output(["xcrun", "dyld_info", "-exports", executable], text=True)
    actual = set(re.findall(r"\s(_ravia_\w+)$", output, re.MULTILINE))
    assert "_ravia_context_create" in expected and "_ravia_three_renderer_create" in expected and expected <= actual, f"{app} missing exports: {sorted(expected - actual)}"
    print(f"Verified {app.name} retains {len(expected)} unified Ravia exports ({slice_name})")
PY
}

# verify_android_native_aot <project folder> <assembly name>
verify_android_native_aot() {
  local package
  for package in "$1"/bin/Release/net11.0-android/*-Signed.apk; do
    "${REPO_ROOT}/tools/aot-check-mobile.sh" --verify-apk "${package}" --app "$2"
  done
}

step_single_mobile() {
if [ "${SKIP_MOBILE}" -eq 0 ]; then
  echo "=== 3. Validating SingleApp iOS & Android Release builds (Must-Fail #3) ==="
  dotnet build "${SINGLE_DIR}/SingleApp/SingleApp.csproj" -f net11.0-ios -c Release -nr:false -p:NuGetAudit=false
  verify_ios_exports "${SINGLE_DIR}/SingleApp" ravia.native.ios
  dotnet build "${SINGLE_DIR}/SingleApp/SingleApp.csproj" -f net11.0-android -c Release -nr:false -p:NuGetAudit=false

  python3 - "${SINGLE_DIR}/SingleApp" <<'PY'
import json, sys, zipfile
from pathlib import Path

proj_dir = Path(sys.argv[1])
assets = json.loads((proj_dir / "obj" / "project.assets.json").read_text(encoding="utf-8"))
targets = assets.get("targets", {})
ios_targets = [k for k in targets if "-ios" in k]
and_targets = [k for k in targets if "-android" in k]
assert ios_targets, f"No iOS targets in project.assets.json: {list(targets)}"
assert and_targets, f"No Android targets in project.assets.json: {list(targets)}"

for t in ios_targets:
    assert any(pkg.startswith("Ravia.Native.ios/") for pkg in targets[t]), f"iOS target {t} missing Ravia.Native.ios"
for t in and_targets:
    libraries = targets[t]
    required = {"Ravia.Host.Android", "Ravia.Native.android-arm64", "Ravia.Video"}
    support = {"Ravia.Host.Android.Core", "Ravia.Video.Android"}
    package_ids = {pkg.split("/")[0] for pkg in libraries}
    assert required <= package_ids and not support & package_ids, f"Unexpected Android packages in {t}: {package_ids}"
    host, = (value for pkg, value in libraries.items() if pkg.startswith("Ravia.Host.Android/"))
    for kind in ("compile", "runtime"):
        assemblies = {Path(p).stem for p in host[kind] if p.endswith(".dll")}
        assert assemblies == support | {"Ravia.Host.Android"}, f"Wrong Android {kind} assets in {t}: {assemblies}"

for t in ios_targets + and_targets:
    leaks = [pkg for pkg in targets[t] if pkg.startswith("Ravia.Native.osx-arm64/")]
    assert not leaks, f"Mobile target {t} unexpectedly restored Ravia.Native.osx-arm64: {leaks}"

for sub in ("bin/Release/net11.0-ios", "bin/Release/net11.0-android"):
    d = proj_dir / sub
    assert d.exists(), f"Missing mobile build output {d}"
    dylibs = list(d.rglob("libravia_native.dylib"))
    assert not dylibs, f"macOS dylib leaked into {d}: {dylibs}"

android_bin = proj_dir / "bin" / "Release" / "net11.0-android"
archives = list(android_bin.glob("*.apk")) + list(android_bin.glob("*.aab"))
assert archives, f"Expected .apk or .aab in {android_bin}"
found_so = False
for arc in archives:
    with zipfile.ZipFile(arc, "r") as zf:
        names = zf.namelist()
        assert not any("libravia_native.dylib" in n for n in names), f"macOS dylib leaked into {arc.name}"
        if any(n.endswith("lib/arm64-v8a/libravia_native.so") for n in names):
            found_so = True
assert found_so, f"Expected lib/arm64-v8a/libravia_native.so inside Android archive(s): {[a.name for a in archives]}"
print("Verified SingleApp iOS & Android Release: 0 Ravia.Native.osx-arm64 in assets, 0 .dylib leaks, arm64-v8a libravia_native.so packaged in archive")
PY
  verify_android_native_aot "${SINGLE_DIR}/SingleApp" SingleApp
  # `dotnet build` never uses NativeAOT for iPhone, so publish once for a device. Keep this after verify_ios_exports:
  # that check reads every .app below bin, and a NativeAOT app does not need to export the engine.
  # The CoreCLR build before it proves that publishing removes the files that build leaves in the same .app folder.
  IPHONE_ARGS=(-f net11.0-ios -c Release -r ios-arm64 -nr:false -p:NuGetAudit=false -p:EnableCodeSigning=false -p:_RequireCodeSigning=false)
  dotnet build "${SINGLE_DIR}/SingleApp/SingleApp.csproj" "${IPHONE_ARGS[@]}"
  dotnet publish "${SINGLE_DIR}/SingleApp/SingleApp.csproj" "${IPHONE_ARGS[@]}" -p:BuildIpa=false -p:TrimmerSingleWarn=false
  SINGLE_IPHONE="${SINGLE_DIR}/SingleApp/bin/Release/net11.0-ios/ios-arm64/SingleApp.app"
  "${REPO_ROOT}/tools/aot-check-mobile.sh" --verify-app "${SINGLE_IPHONE}" --symbols "${SINGLE_IPHONE}.dSYM" --source App.cs
  # A CoreCLR build must still work on what publishing left in obj.
  dotnet build "${SINGLE_DIR}/SingleApp/SingleApp.csproj" "${IPHONE_ARGS[@]}"
fi
}

step_split_app() {
echo "=== 4. Validating '--split' app template in pure NuGet mode ==="
SPLIT_DIR="${STAGE_DIR}/SplitApp"
dotnet new ravia -n SplitApp --split --ravia-version "${VERSION}" -o "${SPLIT_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${SPLIT_DIR}/NuGet.Config"
dotnet test "${SPLIT_DIR}/SplitApp.Tests/SplitApp.Tests.csproj" -nr:false -p:NuGetAudit=false
dotnet publish "${SPLIT_DIR}/SplitApp.Desktop/SplitApp.Desktop.csproj" -c Release -nr:false -p:NuGetAudit=false -o "${STAGE_DIR}/pub-split-macos"
test -x "${STAGE_DIR}/pub-split-macos/SplitApp.Desktop"
if [ "${SKIP_MOBILE}" -eq 0 ]; then
  dotnet build "${SPLIT_DIR}/SplitApp.iOS/SplitApp.iOS.csproj" -c Release -nr:false -p:NuGetAudit=false
  verify_ios_exports "${SPLIT_DIR}/SplitApp.iOS" ravia.native.ios
  dotnet build "${SPLIT_DIR}/SplitApp.Android/SplitApp.Android.csproj" -c Release -nr:false -p:NuGetAudit=false
  python3 - "${SPLIT_DIR}/SplitApp.iOS" "${SPLIT_DIR}/SplitApp.Android" <<'PY'
import json, sys
from pathlib import Path
for p in map(Path, sys.argv[1:]):
    assets = json.loads((p / "obj" / "project.assets.json").read_text(encoding="utf-8"))
    for t, pkgs in assets.get("targets", {}).items():
        leaks = [k for k in pkgs if k.startswith("Ravia.Native.osx-arm64/")]
        assert not leaks, f"{p.name} ({t}) unexpectedly restored Ravia.Native.osx-arm64: {leaks}"
    dylibs = list((p / "bin").rglob("libravia_native.dylib"))
    assert not dylibs, f"macOS dylib leaked into {p.name}: {dylibs}"
print("Verified SplitApp iOS & Android Release: 0 Ravia.Native.osx-arm64 in assets, 0 .dylib leaks")
PY
  verify_android_native_aot "${SPLIT_DIR}/SplitApp.Android" SplitApp.Android
fi
}

step_web_apps() {
if [ "${SKIP_WEB}" -eq 0 ]; then
  echo "=== 4b. Validating pure NuGet-mode '--web' & '--split --web' + opt-in .Web adapters (M12e.2) ==="
  # Post-M9.1 Fork 1A: Ravia.App no longer depends directly on Ravia.Native.osx-arm64 or Ravia.Host.MacOS
  # on net11.0 (Ravia.Testing still carries a net11.0 Ravia.Native.osx-arm64 dep via Ravia.Diagnostics
  # until G4/H4 decouples Ravia.Testing.nuspec, and any desktop native refs are trimmed from dist/).
  WEB_SINGLE_DIR="${STAGE_DIR}/WebSingleApp"
  dotnet new ravia -n WebSingleApp --web --web-renderer both --ravia-version "${VERSION}" -o "${WEB_SINGLE_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
  cp "${STAGE_DIR}/NuGet.Config" "${WEB_SINGLE_DIR}/NuGet.Config"

  WEB_SINGLE_PROJ="${WEB_SINGLE_DIR}/WebSingleApp.Web/WebSingleApp.Web.csproj"
  dotnet build "${WEB_SINGLE_PROJ}" -c Release -nr:false -p:NuGetAudit=false

  python3 - "${WEB_SINGLE_DIR}/WebSingleApp.Web/obj/project.assets.json" <<'PY'
import json, sys
from pathlib import Path
assets = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
leaks = [k for k in assets.get("libraries", {}) if k.startswith("Ravia.Host.MacOS/")]
assert not leaks, f"WebSingleApp.Web unexpectedly restored desktop host packages: {leaks}"
print("Verified WebSingleApp.Web obj/project.assets.json: 0 Ravia.Host.MacOS leaks")
PY

  WEB_RUN_ARGS="$(dotnet msbuild "${WEB_SINGLE_PROJ}" -nologo -nr:false -p:Configuration=Release -t:ComputeRunArguments -getProperty:RunArguments)"
  python3 - "${WEB_RUN_ARGS}" "${NUGET_PACKAGES}" "${VERSION}" <<'PY'
import os, sys
run_args, nuget_root, ver = sys.argv[1], os.path.realpath(sys.argv[2]).lower(), sys.argv[3].lower()
normalized = run_args.replace("\\", "/").lower()
assert "tools/devhost/ravia.web.devhost.dll" in normalized, f"ComputeRunArguments missing packaged Ravia.Web.DevHost.dll: {run_args}"
assert f"ravia.web/{ver}/tools/devhost/ravia.web.devhost.dll" in normalized or nuget_root.replace("\\", "/") in normalized, (
    f"ComputeRunArguments did not resolve DevHost from local NuGet cache: {run_args}"
)
print("Verified NuGet-mode ComputeRunArguments resolves packaged Ravia.Web.DevHost.dll")
PY

  WEB_SINGLE_DIST="${STAGE_DIR}/web-single-dist"
  NuGetAudit=false "${CLI_TOOL_DIR}/ravia" package web \
    --project "${WEB_SINGLE_PROJ}" \
    --output "${WEB_SINGLE_DIST}" \
    --pwa \
    --host-preset cloudflare \
    --coop-coep \
    --json > "${STAGE_DIR}/web-single-package.json"

  python3 - "${WEB_SINGLE_DIST}" "${STAGE_DIR}/web-single-package.json" <<'PY'
import json, sys
from pathlib import Path

dist = Path(sys.argv[1])
report = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
assert report.get("exitCode") == 0, report
assert report.get("pwaEnabled") is True, report
assert report.get("coopCoepEnabled") is True, report

for rel in (
    "index.html",
    "_framework/dotnet.js",
    "_content/Ravia.Web/ravia-web.js",
    "_content/Ravia.Web/ravia-web.css",
    "_content/Ravia.Web/ravia-bridges.js",
    "_content/Ravia.WebGpu/ravia-webgpu.js",
    "_content/Ravia.WebGpu/ravia-webgpu-fx.js",
    "_content/Ravia.WebGpu/ravia-webgpu-raster.js",
    "_content/Ravia.WebGpu/ravia-webgpu-viewport.js",
    "_content/Ravia.WebGpu/ravia-primitives.wgsl",
    "_content/Ravia.WebGpu/ravia-blur-kawase.wgsl",
    "_content/Ravia.WebGpu/ravia-fx-core.wgsl",
    "_content/Ravia.WebGpu/ravia-fx-procedural.wgsl",
    "_content/Ravia.WebGpu/ravia-light-sdf.wgsl",
    "manifest.webmanifest",
    "sw.js",
    "_headers",
    "_redirects",
    "ravia-web-manifest.json",
):
    assert (dist / rel).is_file(), f"WebSingleApp dist missing {rel}"

assert list(dist.rglob("*.br")), "Expected Brotli (.br) precompressed sidecars in WebSingleApp dist"
assert list(dist.rglob("*.gz")), "Expected Gzip (.gz) precompressed sidecars in WebSingleApp dist"
leaks = [p.name for p in dist.rglob("*") if p.is_file() and (p.name.startswith("libravia_native") or p.name.endswith((".dylib", ".a", ".so")))]
assert not leaks, f"Native binary leaked into WebSingleApp dist: {leaks}"
print(f"Verified NuGet-mode WebSingleApp dist ({report['assetCount']} assets, 0 native leaks)")
PY

  # Add all 4 opt-in .Web media/map adapter packages from the local feed and verify static web asset publishing.
  python3 - "${WEB_SINGLE_PROJ}" "${VERSION}" <<'PY'
import sys
from pathlib import Path
proj = Path(sys.argv[1])
ver = sys.argv[2]
text = proj.read_text(encoding="utf-8")
refs = (
    '  <ItemGroup>\n'
    f'    <PackageReference Include="Ravia.Video.Web" Version="{ver}" />\n'
    f'    <PackageReference Include="Ravia.MapLibre.Web" Version="{ver}" />\n'
    f'    <PackageReference Include="Ravia.Audio.Web" Version="{ver}" />\n'
    f'    <PackageReference Include="Ravia.Camera.Web" Version="{ver}" />\n'
    '  </ItemGroup>\n'
    '</Project>\n'
)
assert "</Project>" in text, proj
proj.write_text(text.replace("</Project>", refs, 1), encoding="utf-8")
PY

  WEB_ADAPTERS_DIST="${STAGE_DIR}/web-adapters-dist"
  NuGetAudit=false "${CLI_TOOL_DIR}/ravia" package web \
    --project "${WEB_SINGLE_PROJ}" \
    --output "${WEB_ADAPTERS_DIST}" \
    --json > "${STAGE_DIR}/web-adapters-package.json"

  python3 - "${WEB_ADAPTERS_DIST}" <<'PY'
import sys
from pathlib import Path

dist = Path(sys.argv[1])
for rel in (
    "_content/Ravia.Video.Web/ravia-web-video.js",
    "_content/Ravia.MapLibre.Web/ravia-web-maplibre.js",
    "_content/Ravia.MapLibre.Web/ravia-web-maplibre-overlays.js",
    "_content/Ravia.Audio.Web/ravia-web-audio.js",
    "_content/Ravia.Audio.Web/ravia-web-audio-worklet.js",
    "_content/Ravia.Camera.Web/ravia-web-camera.js",
):
    assert (dist / rel).is_file(), f"Opt-in Web adapter dist missing {rel}"
leaks = [p.name for p in dist.rglob("*") if p.is_file() and (p.name.startswith(("libravia_native", "libmaplibre")) or p.name.endswith((".dylib", ".a", ".so")))]
assert not leaks, f"Native binary leaked into opt-in Web adapters dist: {leaks}"
print("Verified all 4 opt-in Ravia.{Video,MapLibre,Audio,Camera}.Web static web assets published with 0 native leaks")
PY

  WEB_SPLIT_DIR="${STAGE_DIR}/WebSplitApp"
  dotnet new ravia -n WebSplitApp --split --web --web-renderer html --ravia-version "${VERSION}" -o "${WEB_SPLIT_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
  cp "${STAGE_DIR}/NuGet.Config" "${WEB_SPLIT_DIR}/NuGet.Config"

  WEB_SPLIT_DIST="${STAGE_DIR}/web-split-dist"
  NuGetAudit=false "${CLI_TOOL_DIR}/ravia" package web \
    --project "${WEB_SPLIT_DIR}/WebSplitApp.Web/WebSplitApp.Web.csproj" \
    --output "${WEB_SPLIT_DIST}" \
    --json > "${STAGE_DIR}/web-split-package.json"

  python3 - "${WEB_SPLIT_DIST}" <<'PY'
import sys
from pathlib import Path

dist = Path(sys.argv[1])
for rel in (
    "index.html",
    "_framework/dotnet.js",
    "_content/Ravia.Web/ravia-web.js",
    "_content/WebSplitApp.Shared/Assets/app-icon.svg",
):
    assert (dist / rel).is_file(), f"WebSplitApp dist missing {rel}"
leaks = [p.name for p in dist.rglob("*") if p.is_file() and (p.name.startswith("libravia_native") or p.name.endswith((".dylib", ".a", ".so")))]
assert not leaks, f"Native binary leaked into WebSplitApp dist: {leaks}"
print("Verified NuGet-mode WebSplitApp dist (including _content/WebSplitApp.Shared/Assets/app-icon.svg, 0 native leaks)")
PY
fi
}

step_m15_m16_libs() {
echo "=== 5. Validating 'dotnet new ravialib' in pure NuGet mode (Must-Fail #4a) ==="
LIB_DIR="${STAGE_DIR}/SampleDesignSystem"
dotnet new ravialib -n SampleDesignSystem --package-id Acme.SampleDesignSystem --ravia-version "${VERSION}" -o "${LIB_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${LIB_DIR}/NuGet.Config"
dotnet test "${LIB_DIR}/SampleDesignSystem.slnx" -nr:false -p:NuGetAudit=false
dotnet pack "${LIB_DIR}/SampleDesignSystem/SampleDesignSystem.csproj" -c Release -nr:false -p:NuGetAudit=false -o "${STAGE_DIR}/lib-pkg"

M15_EXT_ARGS=(--stage-dir "${STAGE_DIR}" --version "${VERSION}" --defer-gpu-smoke)
if [ "${SKIP_GPU_PREVIEW}" -eq 1 ]; then
  M15_EXT_ARGS+=(--skip-gpu-preview)
fi
bash "${SCRIPT_DIR}/verify-nuget-m15-external.sh" "${M15_EXT_ARGS[@]}"
bash "${SCRIPT_DIR}/verify-nuget-m16-styles.sh" "${M15_EXT_ARGS[@]}" --feed "${FEED_ABS}" --template-hive "${TEMPLATE_HIVE}"
}

step_plugin_and_transitive() {
SPLIT_DIR="${STAGE_DIR}/SplitApp"
echo "=== 6. Validating 'dotnet new raviaplugin' in pure NuGet mode (Must-Fail #4b) ==="
PLUGIN_DIR="${STAGE_DIR}/SamplePlugin"
dotnet new raviaplugin -n SamplePlugin --package-id Acme.SamplePlugin --ravia-version "${VERSION}" -o "${PLUGIN_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${PLUGIN_DIR}/NuGet.Config"
dotnet test "${PLUGIN_DIR}/SamplePlugin.Tests/SamplePlugin.Tests.csproj" -nr:false -p:NuGetAudit=false

echo "=== 7. Validating transitive class-library native packaging (G2 macOS rpath + G7 Android/iOS) ==="
TRANS_DIR="${STAGE_DIR}/TransitiveNativeCheck"
mkdir -p "${TRANS_DIR}/tiny_rust_lib/src" "${TRANS_DIR}/BridgeLib" "${TRANS_DIR}/DesktopApp" "${TRANS_DIR}/MiddleIosLib"
cp "${STAGE_DIR}/NuGet.Config" "${TRANS_DIR}/NuGet.Config"

cat > "${TRANS_DIR}/tiny_rust_lib/Cargo.toml" <<'EOF'
[package]
name = "tiny_rust_lib"
version = "0.1.0"
edition = "2021"

[lib]
crate-type = ["cdylib", "staticlib"]
EOF

cat > "${TRANS_DIR}/tiny_rust_lib/src/lib.rs" <<'EOF'
#[no_mangle]
pub extern "C" fn tiny_add(a: i32, b: i32) -> i32 {
    a + b
}
EOF

BRIDGE_TFMS="net11.0"
if [ "${SKIP_MOBILE}" -eq 0 ]; then
  BRIDGE_TFMS="net11.0;net11.0-ios;net11.0-android"
fi

cat > "${TRANS_DIR}/BridgeLib/BridgeLib.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>${BRIDGE_TFMS}</TargetFrameworks>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <IsAotCompatible>true</IsAotCompatible>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <SupportedOSPlatformVersion Condition="'\$(TargetFramework)' == 'net11.0-ios'">16.0</SupportedOSPlatformVersion>
    <SupportedOSPlatformVersion Condition="'\$(TargetFramework)' == 'net11.0-android'">28.0</SupportedOSPlatformVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia.Rust" Version="${VERSION}" />
    <RaviaRustCrate Include="../tiny_rust_lib/Cargo.toml"
                    Package="tiny_rust_lib"
                    LibName="tiny_rust_lib"
                    Bindgen="none"
                    LinkMode="dynamic" />
  </ItemGroup>
</Project>
EOF

cat > "${TRANS_DIR}/BridgeLib/TinyBridge.cs" <<'EOF'
using System.Runtime.InteropServices;
using Ravia.Rust;

namespace BridgeLib;

public static partial class TinyBridge
{
    static TinyBridge()
    {
        RustNativeLibraryResolver.Register(typeof(TinyBridge).Assembly, "tiny_rust_lib");
    }

    [LibraryImport("tiny_rust_lib", EntryPoint = "tiny_add")]
    private static partial int TinyAddNative(int a, int b);

    public static int Add(int a, int b) => TinyAddNative(a, b);
}
EOF

cat > "${TRANS_DIR}/DesktopApp/DesktopApp.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <PublishAot>true</PublishAot>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia.App" Version="${VERSION}" />
    <PackageReference Include="Ravia.Host.MacOS" Version="${VERSION}" Condition="\$([MSBuild]::IsOSPlatform('OSX'))" />
    <PackageReference Include="Ravia.Native.osx-arm64" Version="${VERSION}" Condition="\$([MSBuild]::IsOSPlatform('OSX'))" />
    <ProjectReference Include="../BridgeLib/BridgeLib.csproj" />
  </ItemGroup>
</Project>
EOF

cat > "${TRANS_DIR}/DesktopApp/Program.cs" <<'EOF'
Console.WriteLine("TINY_ADD=" + BridgeLib.TinyBridge.Add(20, 22));
EOF

PUB_TRANS_MAC="${STAGE_DIR}/pub-transitive-macos"
dotnet publish "${TRANS_DIR}/DesktopApp/DesktopApp.csproj" -f net11.0 -c Release -nr:false -p:NuGetAudit=false -o "${PUB_TRANS_MAC}"
test -x "${PUB_TRANS_MAC}/DesktopApp"
otool -l "${PUB_TRANS_MAC}/DesktopApp" | grep -A 2 "LC_RPATH" | grep -q "@executable_path"
if [ "$(uname -s)" = "Darwin" ]; then
  otool -l "${PUB_TRANS_MAC}/libtiny_rust_lib.dylib" | grep -q "LC_DYLD_CHAINED_FIXUPS"
  python3 -c '
import subprocess, sys
out = subprocess.check_output(["otool", "-l", sys.argv[1]], text=True)
stroffs = [int(l.split()[1]) for l in out.splitlines() if l.strip().startswith("stroff ")]
assert stroffs and all(s % 8 == 0 for s in stroffs), f"Mis-aligned LC_SYMTAB.stroff in {sys.argv[1]}: {stroffs}"
' "${PUB_TRANS_MAC}/libtiny_rust_lib.dylib"
fi
TRANS_OUT="$("${PUB_TRANS_MAC}/DesktopApp")"
echo "Verified transitive macOS NativeAOT Rust FFI: ${TRANS_OUT}"
echo "${TRANS_OUT}" | grep -q "TINY_ADD=42"

if [ "${SKIP_MOBILE}" -eq 0 ]; then
  cat > "${TRANS_DIR}/MiddleIosLib/MiddleIosLib.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0-ios</TargetFramework>
    <SupportedOSPlatformVersion>16.0</SupportedOSPlatformVersion>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <IsAotCompatible>true</IsAotCompatible>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia.Compiler" Version="${VERSION}" PrivateAssets="all" />
    <ProjectReference Include="../BridgeLib/BridgeLib.csproj" />
  </ItemGroup>
</Project>
EOF
  cat > "${TRANS_DIR}/MiddleIosLib/KeepRef.cs" <<'EOF'
namespace MiddleIosLib;
public static class KeepRef
{
    public static int Call(int a, int b) => BridgeLib.TinyBridge.Add(a, b);
}
EOF

  # Wire multi-TFM BridgeLib + SamplePlugin.Android into SplitApp.Android (verifies <EmbeddedNativeLibrary> + 0 XA4301)
  python3 - "${SPLIT_DIR}/SplitApp.Android/SplitApp.Android.csproj" "${TRANS_DIR}/BridgeLib/BridgeLib.csproj" "${PLUGIN_DIR}/SamplePlugin.Android/SamplePlugin.Android.csproj" <<'PY'
import sys
from pathlib import Path
proj = Path(sys.argv[1])
text = proj.read_text(encoding="utf-8")
add = (
    f'  <ItemGroup>\n'
    f'    <ProjectReference Include="{sys.argv[2]}" />\n'
    f'    <ProjectReference Include="{sys.argv[3]}" />\n'
    f'  </ItemGroup>\n'
    f'</Project>\n'
)
proj.write_text(text.replace("</Project>", add, 1), encoding="utf-8")
PY
  dotnet build "${SPLIT_DIR}/SplitApp.Android/SplitApp.Android.csproj" -c Release -nr:false -p:NuGetAudit=false

  # Wire 2-hop MiddleIosLib -> multi-TFM BridgeLib into SplitApp.iOS (verifies transitive .xcframework propagation)
  python3 - "${SPLIT_DIR}/SplitApp.iOS/SplitApp.iOS.csproj" "${TRANS_DIR}/MiddleIosLib/MiddleIosLib.csproj" <<'PY'
import sys
from pathlib import Path
proj = Path(sys.argv[1])
text = proj.read_text(encoding="utf-8")
add = (
    f'  <ItemGroup>\n'
    f'    <ProjectReference Include="{sys.argv[2]}" />\n'
    f'  </ItemGroup>\n'
    f'</Project>\n'
)
proj.write_text(text.replace("</Project>", add, 1), encoding="utf-8")
PY
  dotnet build "${SPLIT_DIR}/SplitApp.iOS/SplitApp.iOS.csproj" -c Release -nr:false -p:NuGetAudit=false

  python3 - "${SPLIT_DIR}/SplitApp.Android" "${SPLIT_DIR}/SplitApp.iOS" <<'PY'
import sys, zipfile
from pathlib import Path

and_bin = Path(sys.argv[1]) / "bin" / "Release" / "net11.0-android"
archives = list(and_bin.glob("*.apk")) + list(and_bin.glob("*.aab"))
assert archives, f"Expected .apk or .aab in {and_bin}"
found_ravia = False
found_tiny = False
for arc in archives:
    with zipfile.ZipFile(arc, "r") as zf:
        names = zf.namelist()
        if any(n.endswith("lib/arm64-v8a/libravia_native.so") for n in names):
            found_ravia = True
        if any(n.endswith("lib/arm64-v8a/libtiny_rust_lib.so") for n in names):
            found_tiny = True
assert found_ravia, f"Missing libravia_native.so in {and_bin}"
assert found_tiny, f"Missing transitive Rust library libtiny_rust_lib.so in {and_bin}"

ios_bin = Path(sys.argv[2]) / "bin" / "Release" / "net11.0-ios"
fw_matches = list(ios_bin.rglob("tiny_rust_lib.framework"))
assert fw_matches, f"Missing transitive iOS tiny_rust_lib.framework in {ios_bin}"
print(f"Verified G7 mobile transitive native packaging: Android APK has libravia_native.so + libtiny_rust_lib.so (0 XA4301); iOS has {fw_matches[0]}")
PY
fi
}

step_three_app() {
if [ "${INCLUDE_THREE}" -eq 1 ]; then
  echo "=== 8. Validating opt-in Ravia.Three (unified Ravia.Native.*), legacy shim upgrade & mixed-payload guard ==="
  THREE_DIR="${STAGE_DIR}/ThreeApp"
  dotnet new ravia -n ThreeApp --ravia-version "${VERSION}" -o "${THREE_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
  cp "${STAGE_DIR}/NuGet.Config" "${THREE_DIR}/NuGet.Config"
  python3 - "${THREE_DIR}/ThreeApp/ThreeApp.csproj" "${VERSION}" <<'PY'
import sys
from pathlib import Path
proj = Path(sys.argv[1])
text = proj.read_text(encoding="utf-8")
ref = f'  <ItemGroup>\n    <PackageReference Include="Ravia.Three" Version="{sys.argv[2]}" />\n  </ItemGroup>\n</Project>'
assert text.rstrip().endswith("</Project>"), proj
proj.write_text(text.rstrip()[: -len("</Project>")] + ref + "\n", encoding="utf-8")
PY

  # 8a: Clean 3D restore & JIT build — uses unified base Ravia.Native.osx-arm64 (zero Ravia.Native.Three.* in assets).
  dotnet build "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -f net11.0 -nr:false -p:NuGetAudit=false
  python3 - "${THREE_DIR}/ThreeApp" <<'PY'
import json, subprocess, sys
from pathlib import Path
proj_dir = Path(sys.argv[1])
assets = json.loads((proj_dir / "obj" / "project.assets.json").read_text(encoding="utf-8"))
libs = set(assets.get("libraries", {}).keys())
assert any(k.startswith("Ravia.Native.osx-arm64/") for k in libs), f"Missing unified base Ravia.Native.osx-arm64: {sorted(libs)}"
assert not any(k.startswith("Ravia.Native.Three.") for k in libs), f"Clean Ravia.Three app should not pull legacy Ravia.Native.Three.*: {sorted(libs)}"
dylibs = sorted((proj_dir / "bin/Debug/net11.0").rglob("libravia_native.dylib"))
assert len(dylibs) == 1, f"Expected exactly one libravia_native.dylib, got {dylibs}"
syms = subprocess.run(["nm", "-gU", str(dylibs[0])], capture_output=True, text=True, check=True).stdout
assert "ravia_three_renderer_create" in syms and "ravia_software_create" in syms, f"{dylibs[0]} lacks unified Three/software exports"
print(f"Verified 8a: clean 3D restore uses unified Ravia.Native.osx-arm64 ({dylibs[0].name})")
PY

  # 8b: NativeAOT — links only unified Ravia.Native.osx-arm64/libravia_native.a, no sidecar dylib.
  PUB_THREE="${STAGE_DIR}/pub-three-macos"
  dotnet publish "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -f net11.0 -c Release -nr:false -p:NuGetAudit=false -o "${PUB_THREE}"
  test -x "${PUB_THREE}/ThreeApp"
  if find "${PUB_THREE}" -name "libravia_native.dylib" | grep -q .; then
    echo "error: sidecar libravia_native.dylib leaked into the Ravia.Three NativeAOT publish output" >&2
    exit 1
  fi
  dotnet msbuild "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -nologo -nr:false -p:TargetFramework=net11.0 -p:Configuration=Release -p:PublishAot=true -getItem:NativeLibrary >"${STAGE_DIR}/three-native-items.json"
  python3 - "${STAGE_DIR}/three-native-items.json" <<'PY'
import json, sys
libs = [i["Identity"] for i in json.load(open(sys.argv[1]))["Items"].get("NativeLibrary", []) if i["Identity"].endswith("libravia_native.a")]
assert len(libs) == 1 and "ravia.native.osx-arm64" in libs[0].lower() and "ravia.native.three." not in libs[0].lower(), f"Expected unified base static lib, got {libs}"
print("Verified 8b: NativeAOT links only unified Ravia.Native.osx-arm64/libravia_native.a")
PY

  if [ "${SKIP_MOBILE}" -eq 0 ]; then
    # 8c/8d: iOS & Android with Ravia.Three resolve unified base Ravia.Native.{ios,android-arm64}.
    dotnet build "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -f net11.0-ios -c Release -nr:false -p:NuGetAudit=false
    verify_ios_exports "${THREE_DIR}/ThreeApp" ravia.native.ios
    dotnet build "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -f net11.0-android -c Release -nr:false -p:NuGetAudit=false
    dotnet msbuild "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -nologo -nr:false -p:TargetFramework=net11.0-ios -p:Configuration=Release -getItem:NativeReference >"${STAGE_DIR}/three-ios-items.json"
    NDK_NM="$(find "${ANDROID_NDK_HOME:-${HOME}/Library/Android/sdk/ndk}" -name llvm-nm -type f 2>/dev/null | head -n 1 || true)"
    python3 - "${THREE_DIR}/ThreeApp" "${STAGE_DIR}/three-ios-items.json" "${NDK_NM}" <<'PY'
import json, subprocess, sys, tempfile, zipfile
from pathlib import Path
proj_dir, ios_items, ndk_nm = Path(sys.argv[1]), sys.argv[2], sys.argv[3]
assets = json.loads((proj_dir / "obj" / "project.assets.json").read_text(encoding="utf-8"))["targets"]
for key, want in (("-ios", "Ravia.Native.ios/"), ("-android", "Ravia.Native.android-arm64/")):
    for t in (k for k in assets if key in k):
        assert any(p.startswith(want) for p in assets[t]), f"{t} missing {want}"
        assert not any(p.startswith("Ravia.Native.Three.") for p in assets[t]), f"{t} unexpectedly pulled legacy Ravia.Native.Three.*"
refs = [i["Identity"] for i in json.load(open(ios_items))["Items"].get("NativeReference", []) if i["Identity"].endswith("libravia_native.a")]
assert len(refs) == 1 and "ravia.native.ios" in refs[0].lower() and "ravia.native.three." not in refs[0].lower(), f"Expected unified base iOS slice, got {refs}"
and_bin = proj_dir / "bin" / "Release" / "net11.0-android"
apks = list(and_bin.glob("*.apk")) + list(and_bin.glob("*.aab"))
assert apks, f"Missing Android .apk/.aab in {and_bin}"
with zipfile.ZipFile(apks[0]) as zf:
    sos = [n for n in zf.namelist() if n.endswith("lib/arm64-v8a/libravia_native.so")]
    assert len(sos) == 1, f"Expected exactly one libravia_native.so in {apks[0].name}, got {sos}"
    if ndk_nm:
        with tempfile.TemporaryDirectory() as tmp:
            so = zf.extract(sos[0], tmp)
            syms = subprocess.run([ndk_nm, "-gD", so], capture_output=True, text=True, check=True).stdout
            assert "ravia_three_renderer_create" in syms and "ravia_software_create" in syms, "APK libravia_native.so lacks unified exports"
print("Verified 8c/8d: iOS & Android link unified Ravia.Native.{ios,android-arm64} with Three + software exports")
PY
  fi

  # 8e: Direct legacy Ravia.Native.Three.osx-arm64 compat shim + legacy RaviaNativeFlavor=three restores unified base and publishes NativeAOT.
  LEGACY_SHIM_DIR="${STAGE_DIR}/LegacyThreeShimApp"
  mkdir -p "${LEGACY_SHIM_DIR}"
  cp "${STAGE_DIR}/NuGet.Config" "${LEGACY_SHIM_DIR}/NuGet.Config"
  cat > "${LEGACY_SHIM_DIR}/LegacyThreeShimApp.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <RaviaNativeFlavor>three</RaviaNativeFlavor><PublishAot Condition="'\$(Configuration)' == 'Release'">true</PublishAot>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia.Host" Version="${VERSION}" />
    <PackageReference Include="Ravia.Three" Version="${VERSION}" />
    <PackageReference Include="Ravia.Native.Three.osx-arm64" Version="${VERSION}" />
  </ItemGroup>
</Project>
EOF
  printf 'using Ravia.Gpu;\nConsole.WriteLine("SHIM_CAPS_SW=" + RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled);\n' > "${LEGACY_SHIM_DIR}/Program.cs"
  dotnet build "${LEGACY_SHIM_DIR}/LegacyThreeShimApp.csproj" -c Debug -nr:false -p:NuGetAudit=false
  PUB_SHIM="${STAGE_DIR}/pub-legacy-shim"
  dotnet publish "${LEGACY_SHIM_DIR}/LegacyThreeShimApp.csproj" -c Release -r osx-arm64 -nr:false -p:NuGetAudit=false -o "${PUB_SHIM}"
  test -x "${PUB_SHIM}/LegacyThreeShimApp"
  "${PUB_SHIM}/LegacyThreeShimApp" | grep -q "SHIM_CAPS_SW=True"
  ! find "${PUB_SHIM}" -name "libravia_native.dylib" | grep -q . || { echo "error: sidecar dylib leaked into LegacyThreeShimApp" >&2; exit 1; }
  echo "Verified 8e: direct legacy Ravia.Native.Three.osx-arm64 compat shim + RaviaNativeFlavor=three restores unified base and runs NativeAOT"

  # 8f: Verify mixed-payload guard condition via _RaviaNativeThreeOsxPropsImported=true (property-level simulation; no automated test uses a pre-W5 payload-bearing Ravia.Native.Three.osx-arm64 package).
  MIXED_LOG="${STAGE_DIR}/mixed-legacy-three.log"
  if dotnet msbuild "${THREE_DIR}/ThreeApp/ThreeApp.csproj" -nologo -nr:false -t:_VerifyNoLegacyNativeThreeOsxPayload -p:TargetFramework=net11.0 -p:_RaviaNativeThreeOsxPropsImported=true >"${MIXED_LOG}" 2>&1; then
    echo "error: expected mixed legacy Ravia.Native.Three.osx-arm64 payload guard to fail with RAVIA_NATIVE_PACKAGE" >&2
    exit 1
  fi
  grep -q "RAVIA_NATIVE_PACKAGE" "${MIXED_LOG}"
  echo "Verified 8f: mixed legacy payload guard (_RaviaNativeThreeOsxPropsImported simulation) fails closed with RAVIA_NATIVE_PACKAGE"
fi
}

step_m9_modes() {
echo "=== 9. Validating M9.1E isolated native modes, pre-restore RaviaTargets, and per-OS split heads ==="
bash "${SCRIPT_DIR}/verify-nuget-m9-modes.sh" \
  --stage-dir "${STAGE_DIR}" \
  --feed "${FEED_ABS}" \
  --version "${VERSION}" \
  --template-hive "${TEMPLATE_HIVE}"
}

track_split_plugin_transitive() {
  step_split_app
  step_plugin_and_transitive
}

track_fx_and_web() {
  step_fx_app
  step_web_apps
}

PHASE_B_TRACKS=(track_split_plugin_transitive)
if [ "${SKIP_MOBILE}" -eq 0 ]; then
  PHASE_B_TRACKS+=(step_single_mobile)
fi
PHASE_B_TRACKS+=(step_m15_m16_libs)
if [ "${INCLUDE_THREE}" -eq 1 ]; then
  PHASE_B_TRACKS+=(step_three_app)
fi
PHASE_B_TRACKS+=(step_m9_modes track_fx_and_web)

if [ "${WORKERS}" -le 1 ]; then
  for trk in "${PHASE_B_TRACKS[@]}"; do
    "${trk}"
  done
else
  echo "=== Phase B: Running ${#PHASE_B_TRACKS[@]} isolated NuGet verification tracks across ${WORKERS} workers ==="
  TRACK_PIDS=()
  TRACK_NAMES=()
  TRACK_FAIL=0
  reap_finished() {
    local next_pids=() next_names=() i pid name rc
    for i in "${!TRACK_PIDS[@]}"; do
      pid="${TRACK_PIDS[$i]}"
      name="${TRACK_NAMES[$i]}"
      if kill -0 "${pid}" 2>/dev/null; then
        next_pids+=("${pid}")
        next_names+=("${name}")
      else
        rc=0
        wait "${pid}" || rc=$?
        if [ "${rc}" -ne 0 ]; then
          echo "error: track ${name} failed (exit ${rc})" >&2
          TRACK_FAIL=1
        fi
      fi
    done
    TRACK_PIDS=("${next_pids[@]+"${next_pids[@]}"}")
    TRACK_NAMES=("${next_names[@]+"${next_names[@]}"}")
  }
  for trk in "${PHASE_B_TRACKS[@]}"; do
    while [ "${#TRACK_PIDS[@]}" -ge "${WORKERS}" ]; do
      sleep 0.25
      reap_finished
    done
    mkdir -p "${STAGE_DIR}/dotnet-home-${trk}"
    (
      export DOTNET_CLI_HOME="${STAGE_DIR}/dotnet-home-${trk}"
      "${trk}"
    ) > "${STAGE_DIR}/track-${trk}.log" 2>&1 &
    TRACK_PIDS+=("$!")
    TRACK_NAMES+=("${trk}")
  done
  while [ "${#TRACK_PIDS[@]}" -gt 0 ]; do
    sleep 0.25
    reap_finished
  done
  for trk in "${PHASE_B_TRACKS[@]}"; do
    echo "=== [track:${trk}] ==="
    cat "${STAGE_DIR}/track-${trk}.log"
  done
  if [ "${TRACK_FAIL}" -ne 0 ]; then
    echo "error: one or more parallel NuGet verification tracks failed" >&2
    exit 1
  fi
fi

# Phase C: strictly serial quiet-GPU smoke checks (zero concurrent builds or compilers).
if [ "${SKIP_GPU_PREVIEW}" -eq 0 ]; then
  echo "=== Phase C: Quiet-GPU smoke checks (M15 external + M16 styles, via smoke.py) ==="
  bash "${SCRIPT_DIR}/verify-nuget-m15-external.sh" --stage-dir "${STAGE_DIR}" --version "${VERSION}" --gpu-smoke-only
  bash "${SCRIPT_DIR}/verify-nuget-m16-styles.sh" --stage-dir "${STAGE_DIR}" --feed "${FEED_ABS}" --version "${VERSION}" --template-hive "${TEMPLATE_HIVE}" --gpu-smoke-only
fi

echo "VERIFY_NUGET_FEED_PASS"
