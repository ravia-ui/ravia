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

while [ $# -gt 0 ]; do
  case "$1" in
    --feed) FEED_DIR="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --skip-mobile) SKIP_MOBILE=1; shift ;;
    --skip-gpu-preview) SKIP_GPU_PREVIEW=1; shift ;;
    -h|--help)
      echo "Usage: $0 [--feed <dir>] [--version <semver>] [--skip-mobile] [--skip-gpu-preview]"
      exit 0
      ;;
    *)
      echo "error: unknown option '$1'" >&2
      exit 2
      ;;
  esac
done

FEED_ABS="$(cd "${FEED_DIR}" && pwd)"
if [ ! -f "${FEED_ABS}/Ravia.App.${VERSION}.nupkg" ]; then
  echo "error: missing ${FEED_ABS}/Ravia.App.${VERSION}.nupkg — run tools/pack-nuget.sh first" >&2
  exit 1
fi

STAGE_DIR="$(cd "$(mktemp -d "${TMPDIR:-/tmp}/ravia-nuget-verify-XXXXXX")" && pwd -P)"
trap 'rm -rf "${STAGE_DIR}"' EXIT

export NUGET_PACKAGES="${STAGE_DIR}/nuget-packages"
export RAVIA_REPO_ROOT=""
unset RAVIA_REPO_ROOT
unset HTTP_PROXY HTTPS_PROXY http_proxy https_proxy

TEMPLATE_HIVE="${STAGE_DIR}/template-hive"
mkdir -p "${NUGET_PACKAGES}" "${TEMPLATE_HIVE}"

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

echo "=== 2. Validating single-project 'dotnet new ravia' in pure NuGet mode ==="
SINGLE_DIR="${STAGE_DIR}/SingleApp"
dotnet new ravia -n SingleApp --ravia-version "${VERSION}" -o "${SINGLE_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${SINGLE_DIR}/NuGet.Config"

# Must-Fail #1a: dotnet test (compiles .ravia via transitive Ravia.Compiler, resolves Ravia.Native.osx-arm64, 0 B GC)
dotnet test "${SINGLE_DIR}/SingleApp.Tests/SingleApp.Tests.csproj" -nr:false -p:NuGetAudit=false

# Must-Fail #1b: standalone Ravia.Cli check over the NuGet-mode project.
# GitHub-hosted macOS VMs lack Metal GPU passthrough, so --skip-gpu-preview verifies
# Ravia.Cli execution via 'ravia schema' while local runs execute full Metal 'ravia preview'.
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
echo "Verified SingleApp Release NativeAOT binary: 0 sidecar .dylib, RaviaDiagnosticsAgent trimmed"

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

if [ "${SKIP_MOBILE}" -eq 0 ]; then
  echo "=== 3. Validating SingleApp iOS & Android Release builds (Must-Fail #3) ==="
  dotnet build "${SINGLE_DIR}/SingleApp/SingleApp.csproj" -f net11.0-ios -c Release -nr:false -p:NuGetAudit=false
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
    assert any(pkg.startswith("Ravia.Native.android-arm64/") for pkg in targets[t]), f"Android target {t} missing Ravia.Native.android-arm64"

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
fi

echo "=== 4. Validating '--split' app template in pure NuGet mode ==="
SPLIT_DIR="${STAGE_DIR}/SplitApp"
dotnet new ravia -n SplitApp --split --ravia-version "${VERSION}" -o "${SPLIT_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${SPLIT_DIR}/NuGet.Config"
dotnet test "${SPLIT_DIR}/SplitApp.Tests/SplitApp.Tests.csproj" -nr:false -p:NuGetAudit=false
dotnet publish "${SPLIT_DIR}/SplitApp.Desktop/SplitApp.Desktop.csproj" -c Release -nr:false -p:NuGetAudit=false -o "${STAGE_DIR}/pub-split-macos"
test -x "${STAGE_DIR}/pub-split-macos/SplitApp.Desktop"
if [ "${SKIP_MOBILE}" -eq 0 ]; then
  dotnet build "${SPLIT_DIR}/SplitApp.iOS/SplitApp.iOS.csproj" -c Release -nr:false -p:NuGetAudit=false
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
fi

echo "=== 5. Validating 'dotnet new ravialib' in pure NuGet mode (Must-Fail #4a) ==="
LIB_DIR="${STAGE_DIR}/SampleDesignSystem"
dotnet new ravialib -n SampleDesignSystem --package-id Acme.SampleDesignSystem --ravia-version "${VERSION}" -o "${LIB_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${LIB_DIR}/NuGet.Config"
dotnet test "${LIB_DIR}/SampleDesignSystem.slnx" -nr:false -p:NuGetAudit=false
dotnet pack "${LIB_DIR}/SampleDesignSystem/SampleDesignSystem.csproj" -c Release -nr:false -p:NuGetAudit=false -o "${STAGE_DIR}/lib-pkg"

echo "=== 6. Validating 'dotnet new raviaplugin' in pure NuGet mode (Must-Fail #4b) ==="
PLUGIN_DIR="${STAGE_DIR}/SamplePlugin"
dotnet new raviaplugin -n SamplePlugin --package-id Acme.SamplePlugin --ravia-version "${VERSION}" -o "${PLUGIN_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${PLUGIN_DIR}/NuGet.Config"
dotnet test "${PLUGIN_DIR}/SamplePlugin.Tests/SamplePlugin.Tests.csproj" -nr:false -p:NuGetAudit=false

echo "VERIFY_NUGET_FEED_PASS"
