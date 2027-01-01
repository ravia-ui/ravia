#!/usr/bin/env bash
set -euo pipefail

# M16 clean-feed styling verifier (section 5c of tools/verify-nuget-feed.sh, also runnable alone).
# Packs an independently compiled control library, installs it as a package in an application with the
# Default, Glass and Compact design systems, and checks tests, NativeAOT, a misspelled target, an
# application without styles, and the packed raviastyled template.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

STAGE_DIR=""
FEED_DIR="${REPO_ROOT}/artifacts/nuget"
VERSION=""
TEMPLATE_HIVE=""
SKIP_GPU_PREVIEW=0
DEFER_GPU_SMOKE=0
GPU_SMOKE_ONLY=0

while [ $# -gt 0 ]; do
  case "$1" in
    --stage-dir) STAGE_DIR="$2"; shift 2 ;;
    --feed) FEED_DIR="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --template-hive) TEMPLATE_HIVE="$2"; shift 2 ;;
    --skip-gpu-preview) SKIP_GPU_PREVIEW=1; shift ;;
    --defer-gpu-smoke) DEFER_GPU_SMOKE=1; shift ;;
    --gpu-smoke-only) GPU_SMOKE_ONLY=1; shift ;;
    -h|--help)
      echo "Usage: $0 [--stage-dir <dir>] [--feed <dir>] [--version <semver>] [--template-hive <dir>] [--skip-gpu-preview] [--defer-gpu-smoke] [--gpu-smoke-only]"
      exit 0
      ;;
    *) echo "error: unknown option '$1'" >&2; exit 2 ;;
  esac
done

run_m16_gpu_smoke() {
  local bin="${STAGE_DIR}/pub-m16-styles/StyledConsumerApp"
  local gpu_log="${STAGE_DIR}/m16-gpu-smoke.log"
  local retry_notes="${STAGE_DIR}/m16-smoke-retries.txt"
  test -x "${bin}" || fail "missing NativeAOT binary ${bin}"
  rm -f "${retry_notes}"
  # --renderer=hardware wins over the environment variable, so a CPU fallback cannot pass here.
  RAVIA_RENDERER=software "${bin}" --renderer=hardware --warmup-shader-cache
  RAVIA_RENDERER=software python3 -B "${REPO_ROOT}/tools/validation/smoke.py" \
    --notes "${retry_notes}" -- "${bin}" --renderer=hardware --smoke-check | tee "${gpu_log}"
  grep -q "PackagedStyling=PASS" "${gpu_log}" || fail "packaged styling was not checked in the NativeAOT binary (GPU)"
  grep -qE 'Mode=(MetalWindow|HeadlessMetal)' "${gpu_log}" || fail "the GPU smoke check did not use Metal"
  ! grep -qE 'BuiltInCpu|WgpuInitialized=False' "${gpu_log}" || fail "the GPU smoke check fell back to the CPU"
}

if [ "${GPU_SMOKE_ONLY}" -eq 1 ]; then
  if [ -z "${STAGE_DIR}" ]; then
    echo "error: --stage-dir is required with --gpu-smoke-only" >&2
    exit 2
  fi
  fail() { echo "error: $*" >&2; exit 1; }
  if [ "${SKIP_GPU_PREVIEW}" -eq 0 ]; then
    run_m16_gpu_smoke
    echo "VERIFY_NUGET_M16_STYLES_PASS (CPU and GPU)"
  else
    echo "VERIFY_NUGET_M16_STYLES_PASS (CPU only, GPU skipped)"
  fi
  exit 0
fi

if [ -z "${VERSION}" ]; then
  VERSION="$(python3 -c '
import xml.etree.ElementTree as ET, sys
ver = ET.parse(sys.argv[1]).getroot().findtext(".//Version")
if not ver or not ver.strip():
    raise SystemExit("error: missing <Version> in Directory.Build.props")
print(ver.strip())
' "${REPO_ROOT}/Directory.Build.props")"
fi

if [ ! -f "${FEED_DIR}/Ravia.Compiler.${VERSION}.nupkg" ]; then
  echo "error: missing ${FEED_DIR}/Ravia.Compiler.${VERSION}.nupkg. Run 'make pack' first" >&2
  exit 1
fi
FEED_ABS="$(cd "${FEED_DIR}" && pwd -P)"

fail() {
  echo "error: $*" >&2
  exit 1
}

# Keeps the caller's package cache, proxies and repository path out of the check. The cache is never shared with the
# other sections: a package installed by them would hide a missing or wrong one here.
isolate() {
  export NUGET_PACKAGES="${STAGE_DIR}/m16-nuget-packages"
  export DOTNET_CLI_HOME="${STAGE_DIR}/dotnet-home"
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
  export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
  # MSBuild reads RaviaRepoRoot from the environment, and the template would then reference the checkout.
  unset RAVIA_REPO_ROOT RaviaRepoRoot RAVIAREPOROOT RaviaNativeMode HTTP_PROXY HTTPS_PROXY http_proxy https_proxy
  [ ! -e "${NUGET_PACKAGES}" ] || fail "the package cache ${NUGET_PACKAGES} already exists"
  mkdir -p "${NUGET_PACKAGES}" "${DOTNET_CLI_HOME}"
}

if [ -z "${STAGE_DIR}" ]; then
  STAGE_DIR="$(cd "$(mktemp -d "${TMPDIR:-/tmp}/ravia-m16-styles-XXXXXX")" && pwd -P)"
  cleanup() {
    local rc=$?
    dotnet build-server shutdown >/dev/null 2>&1 || true
    rm -rf "${STAGE_DIR}" 2>/dev/null || true
    exit "${rc}"
  }
  trap cleanup EXIT

  isolate
  TEMPLATE_HIVE="${STAGE_DIR}/template-hive"
  mkdir -p "${TEMPLATE_HIVE}"
  dotnet new install "${FEED_ABS}/Ravia.Templates.${VERSION}.nupkg" --debug:custom-hive "${TEMPLATE_HIVE}"
elif [ -z "${TEMPLATE_HIVE}" ]; then
  echo "error: --template-hive is required when --stage-dir is provided" >&2
  exit 2
else
  # NuGet.Config stores this path, so it must be absolute.
  mkdir -p "${STAGE_DIR}"
  STAGE_DIR="$(cd "${STAGE_DIR}" && pwd -P)"
  isolate
fi

ROOT="${STAGE_DIR}/M16Styles"
ACME_FEED="${STAGE_DIR}/acme-feed"
APP="${ROOT}/StyledConsumerApp"
BUILD_ARGS=(-nr:false -p:NuGetAudit=false -p:RaviaPackageVersion="${VERSION}")
mkdir -p "${ROOT}" "${ACME_FEED}"
cp -R "${REPO_ROOT}/tests/Ravia.M16.CleanFeed/." "${ROOT}/"
cp "${REPO_ROOT}/tests/Ravia.M16.FixtureLib/AcmeControls.cs" "${ROOT}/Acme.StyledControls/"

cat > "${ROOT}/NuGet.Config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="ravia-local" value="${FEED_ABS}" />
    <add key="acme-feed" value="${ACME_FEED}" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <!-- The longest pattern wins, so Ravia and Acme packages can only come from the local feeds. -->
  <packageSourceMapping>
    <packageSource key="ravia-local">
      <package pattern="Ravia" />
      <package pattern="Ravia.*" />
    </packageSource>
    <packageSource key="acme-feed">
      <package pattern="Acme.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
  <config>
    <add key="globalPackagesFolder" value="${NUGET_PACKAGES}" />
  </config>
</configuration>
EOF

# Prints the path of a generated source file below a project, or nothing.
generated() {
  find "$1/obj" -path '*generated*' -name "$2" -print -quit 2>/dev/null
}

# Fails unless every test passed and each `Name=count` ran exactly that many cases. `dotnet test` alone succeeds when a
# project has no tests. Conditions are explicit because PYTHONOPTIMIZE removes assert statements.
require_tests() {
  python3 - "$@" <<'PY'
import os, sys
import xml.etree.ElementTree as ET

path, wanted = sys.argv[1], sys.argv[2:]
if not os.path.isfile(path):
    raise SystemExit(f"error: no test results in {path}")
results = [e for e in ET.parse(path).iter() if e.tag.endswith("}UnitTestResult")]
bad = [f"{e.get('testName')}: {e.get('outcome')}" for e in results if e.get("outcome") != "Passed"]
if bad:
    raise SystemExit("error: tests failed or were skipped: " + "; ".join(bad))
for item in wanted:
    name, count = item.split("=")
    ran = sum(1 for e in results if e.get("testName").split("(")[0].endswith("." + name))
    if ran != int(count):
        raise SystemExit(f"error: {name} ran {ran} case(s), expected {count}")
print(f"Verified {len(results)} passed tests in {os.path.basename(path)}")
PY
}

# Checks project.assets.json: Ravia packages have the version under test and the exact bytes of the local feed, and the
# only project reference is the one named with --project.
require_packages() {
  python3 - "${FEED_ABS}" "${ACME_FEED}" "${NUGET_PACKAGES}" "${VERSION}" "$@" <<'PY'
import base64, hashlib, json, os, sys

feed, acme_feed, cache, version, assets_path, *options = sys.argv[1:]
project = next((o.split("=", 1)[1] for o in options if o.startswith("--project=")), None)
exact = next((set(o.split("=", 1)[1].split(",")) for o in options if o.startswith("--exact=")), None)
if not os.path.isfile(assets_path):
    raise SystemExit(f"error: missing {assets_path}")
with open(assets_path, encoding="utf-8") as stream:
    libraries = json.load(stream)["libraries"]

ravia = set()
projects = set()
for key, entry in libraries.items():
    name, resolved = key.split("/")
    if entry["type"] == "project":
        projects.add(name)
        continue
    acme = name.startswith("Acme.")
    if name != "Ravia" and not name.startswith("Ravia.") and not acme:
        continue
    if not acme:
        ravia.add(name)
        if resolved != version:
            raise SystemExit(f"error: {assets_path} resolved {key}, expected {version}")
    with open(os.path.join(acme_feed if acme else feed, f"{name}.{resolved}.nupkg"), "rb") as stream:
        expected = base64.b64encode(hashlib.sha512(stream.read()).digest()).decode()
    with open(os.path.join(cache, entry["path"], f"{name}.{resolved}.nupkg.sha512".lower()), encoding="utf-8") as stream:
        if stream.read().strip() != expected:
            raise SystemExit(f"error: {key} in the cache is not the package from the local feed")
if not ravia:
    raise SystemExit(f"error: {assets_path} uses no Ravia package")
if exact is not None and ravia != exact:
    raise SystemExit(f"error: {assets_path} resolved {sorted(ravia)}, expected {sorted(exact)}")
if projects != ({project} if project else set()):
    raise SystemExit(f"error: {assets_path} has project references {sorted(projects)}, expected {project or 'none'}")
print(f"Verified {len(ravia)} Ravia packages from the local feed in {assets_path.split('/obj/')[0].rsplit('/', 1)[-1]}")
PY
}

require_app_packages() {
  require_packages "${APP}/obj/project.assets.json"
  grep -q '"Acme.StyledControls/1.0.0"' "${APP}/obj/project.assets.json" || fail "the app does not use the Acme.StyledControls package"
}

echo "=== 5c. M16 styling: pack the independent control library ==="
dotnet pack "${ROOT}/Acme.StyledControls/Acme.StyledControls.csproj" -c Release "${BUILD_ARGS[@]}" -o "${ACME_FEED}"
test -f "${ACME_FEED}/Acme.StyledControls.1.0.0.nupkg"
[ -n "$(generated "${ROOT}/Acme.StyledControls" RaviaStyleManifest.g.cs)" ] \
  || fail "the packed compiler did not generate RaviaStyleManifest.g.cs for Acme.StyledControls"

echo "=== 5c. M16 styling: package tests in Default, Glass and Compact ==="
dotnet test "${ROOT}/StyledConsumerApp.Tests/StyledConsumerApp.Tests.csproj" "${BUILD_ARGS[@]}" \
  --logger "trx;LogFileName=packaged.trx" --results-directory "${STAGE_DIR}/m16-results"
require_tests "${STAGE_DIR}/m16-results/packaged.trx" \
  'PackagedControls_FollowEachSystem_AndLocalClassChangesOnlyItsOwnProperty=3' \
  'PackagedMeterFill_FollowsAReplacedPalette_WithoutRebuildingTheLibrary=1' \
  'SwitchingSystems_KeepsFocusStateIdentityAndScheme_WithoutAllocating=2' \
  'SmokeCheck_PassesAgainstTheSamePackages=1'

require_packages "${ROOT}/Acme.StyledControls/obj/project.assets.json" --exact=Ravia,Ravia.Bridge,Ravia.Compiler
require_app_packages
require_packages "${ROOT}/StyledConsumerApp.Tests/obj/project.assets.json" --project=StyledConsumerApp

for file in RaviaStyleProviders.g.cs RaviaStyleSelectors.g.cs RaviaThemeTokens.g.cs; do
  [ -n "$(generated "${APP}" "${file}")" ] || fail "the styled app did not generate ${file}"
done
STYLED_VIEW="$(generated "${APP}" 'MainView*.g.cs')"
[ -n "${STYLED_VIEW}" ] && grep -q 'ComponentStyleContext' "${STYLED_VIEW}" \
  || fail "the styled MainView does not resolve component styles"

echo "=== 5c. M16 styling: a misspelled packaged target must not build ==="
MISSING="${ROOT}/MissingTarget"
mkdir -p "${MISSING}"
cp -R "${APP}/." "${MISSING}/"
rm -rf "${MISSING}/bin" "${MISSING}/obj"
sed -i.bak 's#^Acme/Meter {#Acme/Missing {#' "${MISSING}/Styles/Compact.ravia.css"
rm -f "${MISSING}/Styles/Compact.ravia.css.bak"
grep -q '^Acme/Missing {' "${MISSING}/Styles/Compact.ravia.css" || fail "the misspelled target was not written"
MISSING_LOG="${STAGE_DIR}/m16-missing-target.log"
if dotnet build "${MISSING}/StyledConsumerApp.csproj" "${BUILD_ARGS[@]}" > "${MISSING_LOG}" 2>&1; then
  fail "the unknown target Acme/Missing compiled"
fi
if ! grep -q 'error RAV094' "${MISSING_LOG}" || ! grep -q 'Acme/Missing' "${MISSING_LOG}"; then
  tail -40 "${MISSING_LOG}" >&2
  fail "the unknown target Acme/Missing did not report RAV094"
fi
echo "Verified Acme/Missing fails with RAV094"

echo "=== 5c. M16 styling: an app without styles generates no styling code ==="
PLAIN="${ROOT}/PlainApp"
mkdir -p "${PLAIN}"
sed 's/<PackageReference Include="Acme.StyledControls"[^>]*>//' "${APP}/StyledConsumerApp.csproj" > "${PLAIN}/PlainApp.csproj"
cat > "${PLAIN}/App.cs" <<'EOF'
using Ravia;

namespace PlainApp;

public static class App
{
    public static void Configure(RaviaAppBuilder builder) =>
        builder.UseWindowTitle("PlainApp").UseInitialSize(640f, 480f).UseRoot<PlainView>();
}
EOF
cat > "${PLAIN}/PlainView.ravia" <<'EOF'
@namespace PlainApp

<Col Class="w-full h-full p-6 gap-3 bg-app">
    <Text Class="text-primary">Plain</Text>
    <Button Class="px-5">Save</Button>
</Col>
EOF
dotnet build "${PLAIN}/PlainApp.csproj" "${BUILD_ARGS[@]}"
require_packages "${PLAIN}/obj/project.assets.json"
for file in RaviaStyleManifest.g.cs RaviaStyleProviders.g.cs RaviaStyleSelectors.g.cs RaviaWebDesignSystemCss.g.cs RaviaThemeTokens.g.cs; do
  [ -z "$(generated "${PLAIN}" "${file}")" ] || fail "the app without styles generated ${file}"
done
PLAIN_VIEW="$(generated "${PLAIN}" 'PlainView*.g.cs')"
[ -n "${PLAIN_VIEW}" ] || fail "no generated PlainView source was found, so the no-style check proves nothing"
if grep -qE 'GetComponentStyle|ComponentStyleContext' "${PLAIN_VIEW}"; then
  fail "the app without styles resolves component styles in ${PLAIN_VIEW}"
fi
echo "Verified the app without styles has no generated styling code"

echo "=== 5c. M16 styling: NativeAOT publish, CPU and GPU smoke checks ==="
PUB="${STAGE_DIR}/pub-m16-styles"
PUB_LOG="${STAGE_DIR}/m16-publish.log"
dotnet publish "${APP}/StyledConsumerApp.csproj" -c Release "${BUILD_ARGS[@]}" -o "${PUB}" 2>&1 | tee "${PUB_LOG}"
# Every .NET warning has a code. Apple's linker and dsymutil print harmless notes without one.
if grep -qE 'warning [A-Z][A-Z_]*[0-9]+' "${PUB_LOG}"; then
  fail "NativeAOT publish reported warnings"
fi
# Release restores again and could resolve other packages than the Debug tests did.
require_app_packages
grep -q '"net11.0/osx-arm64"' "${APP}/obj/project.assets.json" || [ "$(uname)" != Darwin ] || fail "the checked restore is not the published one"
BIN="${PUB}/StyledConsumerApp"
test -x "${BIN}" || fail "missing NativeAOT binary ${BIN}"
[ -z "$(find "${PUB}" -name '*.dll' -print -quit)" ] || fail "managed .dll files in the NativeAOT output"
[ -z "$(find "${PUB}" -name 'libravia_native.*' -print -quit)" ] || fail "libravia_native was not linked into the binary"
STRINGS="${STAGE_DIR}/m16-strings.txt"
strings "${BIN}" > "${STRINGS}"
! grep -Fq "RaviaDiagnosticsAgent" "${STRINGS}" || fail "RaviaDiagnosticsAgent was not trimmed"
! grep -Fq "Ravia.Fx." "${STRINGS}" || fail "opt-in Ravia.Fx is present in the binary"

CPU_LOG="${STAGE_DIR}/m16-cpu-smoke.log"
RAVIA_RENDERER=software RAVIA_NO_ERROR_DIALOG=1 "${BIN}" --smoke-check | tee "${CPU_LOG}"
grep -q "PackagedStyling=PASS" "${CPU_LOG}" || fail "packaged styling was not checked in the NativeAOT binary (CPU)"
grep -q "BuiltInCpu" "${CPU_LOG}" || fail "the CPU smoke check did not use the CPU renderer"
grep -q "WgpuInitialized=False" "${CPU_LOG}" || fail "the CPU smoke check initialized wgpu"

if [ "${SKIP_GPU_PREVIEW}" -eq 0 ] && [ "${DEFER_GPU_SMOKE}" -eq 0 ]; then
  run_m16_gpu_smoke
fi

echo "=== 5c. M16 styling: packed raviastyled template ==="
TEMPLATE_DIR="${STAGE_DIR}/M16StyledTemplate"
dotnet new raviastyled -n M16StyledTemplate --desktop-only --ravia-version "${VERSION}" -o "${TEMPLATE_DIR}" --debug:custom-hive "${TEMPLATE_HIVE}"
cp "${ROOT}/NuGet.Config" "${TEMPLATE_DIR}/NuGet.Config"
dotnet test "${TEMPLATE_DIR}/M16StyledTemplate.slnx" -nr:false -p:NuGetAudit=false \
  --logger "trx;LogFileName=template.trx" --results-directory "${STAGE_DIR}/m16-template-results"
require_tests "${STAGE_DIR}/m16-template-results/template.trx" \
  'GeneratedTokens_MatchCanonicalThreeSystemValues=1' \
  'LiveDesignSystemSwitching_PreservesPx5AndCustomThemeSlotsWithZeroGc=1'
require_packages "${TEMPLATE_DIR}/M16StyledTemplate/obj/project.assets.json"
require_packages "${TEMPLATE_DIR}/M16StyledTemplate.Tests/obj/project.assets.json" --project=M16StyledTemplate

if [ "${SKIP_GPU_PREVIEW}" -eq 0 ] && [ "${DEFER_GPU_SMOKE}" -eq 0 ]; then
  echo "VERIFY_NUGET_M16_STYLES_PASS (CPU and GPU)"
elif [ "${DEFER_GPU_SMOKE}" -eq 1 ]; then
  echo "VERIFY_NUGET_M16_STYLES_CPU_PASS (GPU deferred to quiet phase)"
else
  echo "VERIFY_NUGET_M16_STYLES_PASS (CPU only, GPU skipped)"
fi
