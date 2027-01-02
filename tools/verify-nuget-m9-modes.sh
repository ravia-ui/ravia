#!/usr/bin/env bash
set -euo pipefail

# M9.1E isolated native-modes, pre-restore RaviaTargets, Prebuilt zero-Rust, ManagedOnly fail-closed,
# direct decoupled Ravia.Host + Ravia.Native.<rid> consumer, and --split --desktop-heads per-os verifier.
# Invoked by tools/verify-nuget-feed.sh (and runnable standalone against a local NuGet feed).

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

STAGE_DIR=""
FEED_DIR="${REPO_ROOT}/artifacts/nuget"
VERSION=""
TEMPLATE_HIVE=""

while [ $# -gt 0 ]; do
  case "$1" in
    --stage-dir) STAGE_DIR="$2"; shift 2 ;;
    --feed) FEED_DIR="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --template-hive) TEMPLATE_HIVE="$2"; shift 2 ;;
    -h|--help)
      echo "Usage: $0 [--stage-dir <dir>] [--feed <dir>] [--version <semver>] [--template-hive <dir>]"
      exit 0
      ;;
    *) echo "error: unknown option '$1'" >&2; exit 2 ;;
  esac
done

if [ -z "${VERSION}" ]; then
  VERSION="$(python3 -c '
import xml.etree.ElementTree as ET, sys
root = ET.parse(sys.argv[1]).getroot()
ver = root.findtext(".//Version")
assert ver, "Missing <Version> in Directory.Build.props"
print(ver.strip())
' "${REPO_ROOT}/Directory.Build.props")"
fi

FEED_ABS="$(cd "${FEED_DIR}" && pwd)"

if [ -z "${STAGE_DIR}" ]; then
  STAGE_DIR="$(cd "$(mktemp -d "${TMPDIR:-/tmp}/ravia-m9-modes-XXXXXX")" && pwd -P)"
  cleanup() {
    local rc=$?
    dotnet build-server shutdown >/dev/null 2>&1 || true
    rm -rf "${STAGE_DIR}" 2>/dev/null || true
    exit "${rc}"
  }
  trap cleanup EXIT

  export NUGET_PACKAGES="${STAGE_DIR}/nuget-packages"
  export DOTNET_CLI_HOME="${STAGE_DIR}/dotnet-home"
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
  export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
  export RAVIA_REPO_ROOT=""
  unset RAVIA_REPO_ROOT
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
  dotnet new install "${FEED_ABS}/Ravia.Templates.${VERSION}.nupkg" --debug:custom-hive "${TEMPLATE_HIVE}"
elif [ -z "${TEMPLATE_HIVE}" ]; then
  echo "error: --template-hive is required when --stage-dir is provided" >&2
  exit 2
fi

DOTNET_BIN="$(command -v dotnet)"
DOTNET_DIR="$(dirname "${DOTNET_BIN}")"
NO_RUST_PATH="${DOTNET_DIR}:/usr/bin:/bin"

echo "=== M9.1E-2c. Pre-restore RaviaTargets=desktop isolation, test scoping & RAVIA_TARGETS guard ==="
M9_SINGLE="${STAGE_DIR}/M9SingleTargets"
dotnet new ravia -n M9SingleTargets --ravia-version "${VERSION}" -o "${M9_SINGLE}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${M9_SINGLE}/NuGet.Config"

PATH="${NO_RUST_PATH}" dotnet restore "${M9_SINGLE}/M9SingleTargets/M9SingleTargets.csproj" \
  -nr:false -p:NuGetAudit=false -p:RaviaTargets=desktop
PATH="${NO_RUST_PATH}" dotnet build "${M9_SINGLE}/M9SingleTargets/M9SingleTargets.csproj" \
  -nr:false --no-restore -p:NuGetAudit=false -p:RaviaTargets=desktop

# Also verify M9SingleTargets.Tests restores & builds desktop cleanly without restoring mobile TFMs.
PATH="${NO_RUST_PATH}" dotnet restore "${M9_SINGLE}/M9SingleTargets.Tests/M9SingleTargets.Tests.csproj" \
  -nr:false -p:NuGetAudit=false -p:RaviaTargets=desktop
PATH="${NO_RUST_PATH}" dotnet build "${M9_SINGLE}/M9SingleTargets.Tests/M9SingleTargets.Tests.csproj" \
  -nr:false --no-restore -p:NuGetAudit=false -p:RaviaTargets=desktop

python3 - "${M9_SINGLE}/M9SingleTargets/obj/project.assets.json" "${M9_SINGLE}/M9SingleTargets.Tests/obj/project.assets.json" <<'PY'
import json, sys
for label, path in (("M9SingleTargets", sys.argv[1]), ("M9SingleTargets.Tests", sys.argv[2])):
    assets = json.loads(open(path, encoding="utf-8").read())
    targets = list(assets.get("targets", {}).keys())
    assert targets and all("-ios" not in t and "-android" not in t for t in targets), f"Mobile TFM leaked into {label} restore: {targets}"
    libs = list(assets.get("libraries", {}).keys())
    bad = [k for k in libs if "Ravia.Host.iOS" in k or "Ravia.Host.Android" in k or "MauiEssentials" in k]
    assert not bad, f"Mobile packages leaked into {label} restore: {bad}"
print("Verified M9.1E-2c: M9SingleTargets & M9SingleTargets.Tests restored strictly net11.0 (0 mobile TFMs/packages)")
PY

BOGUS_LOG="${STAGE_DIR}/m9-bogus-targets.log"
if PATH="${NO_RUST_PATH}" dotnet restore "${M9_SINGLE}/M9SingleTargets/M9SingleTargets.csproj" \
  -nr:false -p:NuGetAudit=false -p:RaviaTargets=bogus >"${BOGUS_LOG}" 2>&1; then
  echo "error: expected RaviaTargets=bogus to fail with RAVIA_TARGETS" >&2
  exit 1
fi
grep -q "RAVIA_TARGETS" "${BOGUS_LOG}"
echo "Verified M9.1E-2c: invalid RaviaTargets fails fast during restore with RAVIA_TARGETS"

echo "=== M9.1E-2d. Prebuilt zero-Rust NativeAOT + direct decoupled Ravia.Host/Ravia.Native.osx-arm64 consumer ==="
M9_DIRECT="${STAGE_DIR}/M9DirectDecoupled"
mkdir -p "${M9_DIRECT}"
cp "${STAGE_DIR}/NuGet.Config" "${M9_DIRECT}/NuGet.Config"
cat > "${M9_DIRECT}/M9DirectDecoupled.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <PublishAot Condition="'\$(Configuration)' == 'Release'">true</PublishAot>
    <RaviaNativeMode>Prebuilt</RaviaNativeMode>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia.Host" Version="${VERSION}" />
    <PackageReference Include="Ravia.Native.osx-arm64" Version="${VERSION}" />
  </ItemGroup>
</Project>
EOF
cat > "${M9_DIRECT}/Program.cs" <<'EOF'
using Ravia.Gpu;
Console.WriteLine("SURFACE_DESC_BYTES=" + System.Runtime.InteropServices.Marshal.SizeOf<RaviaSurfaceDesc>());
EOF

PATH="${NO_RUST_PATH}" dotnet build "${M9_DIRECT}/M9DirectDecoupled.csproj" -c Debug -nr:false -p:NuGetAudit=false
python3 - "${M9_DIRECT}/bin/Debug/net11.0/M9DirectDecoupled.runtimeconfig.json" <<'PY'
import json, sys
cfg = json.loads(open(sys.argv[1], encoding="utf-8").read())
props = cfg.get("runtimeOptions", {}).get("configProperties", {})
assert "Ravia.EnableSoftwareRenderer" not in props, f"Unset RaviaEnableSoftwareRenderer must not emit switch: {props}"
PY
PATH="${NO_RUST_PATH}" dotnet build "${M9_DIRECT}/M9DirectDecoupled.csproj" -c Debug -nr:false -p:NuGetAudit=false -p:RaviaEnableSoftwareRenderer=false
python3 - "${M9_DIRECT}/bin/Debug/net11.0/M9DirectDecoupled.runtimeconfig.json" <<'PY'
import json, sys
cfg = json.loads(open(sys.argv[1], encoding="utf-8").read())
props = cfg.get("runtimeOptions", {}).get("configProperties", {})
assert props.get("Ravia.EnableSoftwareRenderer") is False, f"Expected Ravia.EnableSoftwareRenderer=false, got {props}"
PY
PUB_DIRECT="${STAGE_DIR}/pub-m9-direct"
PATH="${NO_RUST_PATH}" dotnet publish "${M9_DIRECT}/M9DirectDecoupled.csproj" -c Release -r osx-arm64 -nr:false -p:NuGetAudit=false -o "${PUB_DIRECT}"
test -x "${PUB_DIRECT}/M9DirectDecoupled"
if find "${PUB_DIRECT}" -name "libravia_native.dylib" -o -name "*.stamp" | grep -q .; then
  echo "error: sidecar dylib or .stamp leaked into Prebuilt NativeAOT publish" >&2
  exit 1
fi
DIRECT_OUT="$("${PUB_DIRECT}/M9DirectDecoupled")"
echo "${DIRECT_OUT}" | grep -q "SURFACE_DESC_BYTES=40"

python3 - "${M9_DIRECT}/obj/project.assets.json" <<'PY'
import json, sys
assets = json.loads(open(sys.argv[1], encoding="utf-8").read())
libs = list(assets.get("libraries", {}).keys())
assert any(k.startswith("Ravia.Native.osx-arm64/") for k in libs), f"Missing Ravia.Native.osx-arm64 in {libs}"
forbidden = ("Ravia.App/", "Ravia.Host.Windows/", "Ravia.Host.Linux/", "Ravia.Host.iOS/", "Ravia.Host.Android/", "Ravia.Native.ios/", "Ravia.Native.android-arm64/")
leaks = [k for k in libs if k.startswith(forbidden)]
assert not leaks, f"Unexpected packages in direct decoupled consumer: {leaks}"
print("Verified M9.1E-2d: direct Ravia.Host + Ravia.Native.osx-arm64 Prebuilt consumer (0 Rust, clean project.assets.json, 0 sidecar dylibs)")
PY

echo "=== M9.1E-2e. ManagedOnly 0-dylib Release build & fail-closed publish ==="
PATH="${NO_RUST_PATH}" dotnet build "${M9_SINGLE}/M9SingleTargets/M9SingleTargets.csproj" \
  -f net11.0 -c Release -nr:false -p:NuGetAudit=false -p:RaviaTargets=desktop -p:RaviaNativeMode=ManagedOnly
if find "${M9_SINGLE}/M9SingleTargets/bin/Release/net11.0" -name "libravia_native.*" -o -name "ravia_native.*" | grep -q .; then
  echo "error: native library leaked into ManagedOnly Release build output" >&2
  exit 1
fi

MANAGED_PUB_LOG="${STAGE_DIR}/m9-managed-only-pub.log"
if PATH="${NO_RUST_PATH}" dotnet publish "${M9_SINGLE}/M9SingleTargets/M9SingleTargets.csproj" \
  -f net11.0 -c Release -nr:false -p:NuGetAudit=false -p:RaviaTargets=desktop -p:RaviaNativeMode=ManagedOnly -o "${STAGE_DIR}/pub-managed-fail" >"${MANAGED_PUB_LOG}" 2>&1; then
  echo "error: expected ManagedOnly dotnet publish to fail closed with RAVIA_NATIVE_MODE" >&2
  exit 1
fi
grep -q "RAVIA_NATIVE_MODE" "${MANAGED_PUB_LOG}"
echo "Verified M9.1E-2e: ManagedOnly Release build stages 0 native libs; dotnet publish fails closed with RAVIA_NATIVE_MODE"

echo "=== M9.1E-4c. Split --desktop-heads per-os isolation & RAVIA_DESKTOP_HOST mismatch guard ==="
M9_PER_OS="${STAGE_DIR}/SplitPerOs"
dotnet new ravia -n SplitPerOs --split --desktop-heads per-os --desktop-only --ravia-version "${VERSION}" -o "${M9_PER_OS}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${STAGE_DIR}/NuGet.Config" "${M9_PER_OS}/NuGet.Config"

# Aggregate .slnx restore succeeds cleanly on macOS (for IDE load).
PATH="${NO_RUST_PATH}" dotnet restore "${M9_PER_OS}/SplitPerOs.slnx" -nr:false -p:NuGetAudit=false

# Selected MacOS head publishes NativeAOT cleanly with zero Rust on PATH.
PUB_PER_OS="${STAGE_DIR}/pub-split-per-os-macos"
PATH="${NO_RUST_PATH}" dotnet publish "${M9_PER_OS}/SplitPerOs.MacOS/SplitPerOs.MacOS.csproj" \
  -c Release -r osx-arm64 -nr:false -p:NuGetAudit=false -o "${PUB_PER_OS}"
test -x "${PUB_PER_OS}/SplitPerOs.MacOS"
if find "${PUB_PER_OS}" -name "libravia_native.dylib" -o -name "*.stamp" | grep -q .; then
  echo "error: sidecar dylib or .stamp leaked into SplitPerOs.MacOS NativeAOT publish" >&2
  exit 1
fi
if strings "${PUB_PER_OS}/SplitPerOs.MacOS" | grep -F "RaviaDiagnosticsAgent" >/dev/null; then
  echo "error: RaviaDiagnosticsAgent was not trimmed from SplitPerOs.MacOS Release NativeAOT binary" >&2
  exit 1
fi
echo "Verified M9.1E-4c: SplitPerOs.MacOS NativeAOT publish has 0 sidecar dylibs, 0 .stamp files, and trimmed RaviaDiagnosticsAgent"

# Shared portable library must never restore Ravia.App or Ravia.Native.*
python3 - "${M9_PER_OS}/SplitPerOs.Shared/obj/project.assets.json" <<'PY'
import json, sys
assets = json.loads(open(sys.argv[1], encoding="utf-8").read())
libs = list(assets.get("libraries", {}).keys())
bad = [k for k in libs if k.startswith(("Ravia.App/", "Ravia.Native.", "Ravia.Host."))]
assert not bad, f"SplitPerOs.Shared leaked host/native packages: {bad}"
print("Verified M9.1E-4c: SplitPerOs.Shared project.assets.json strictly portable")
PY

# Incompatible RID on MacOS head fails fast with RAVIA_DESKTOP_HOST.
MISMATCH_LOG="${STAGE_DIR}/m9-rid-mismatch.log"
if PATH="${NO_RUST_PATH}" dotnet build "${M9_PER_OS}/SplitPerOs.MacOS/SplitPerOs.MacOS.csproj" \
  -r win-arm64 -nr:false -p:NuGetAudit=false >"${MISMATCH_LOG}" 2>&1; then
  echo "error: expected SplitPerOs.MacOS -r win-arm64 to fail fast with RAVIA_DESKTOP_HOST" >&2
  exit 1
fi
if ! grep -q "RAVIA_DESKTOP_HOST" "${MISMATCH_LOG}"; then
  echo "error: expected RAVIA_DESKTOP_HOST in mismatch build log:" >&2
  cat "${MISMATCH_LOG}" >&2
  exit 1
fi
echo "Verified M9.1E-4c: SplitPerOs.MacOS -r win-arm64 fails fast with RAVIA_DESKTOP_HOST"

echo "VERIFY_NUGET_M9_MODES_PASS"
