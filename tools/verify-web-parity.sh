#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

SCENARIO="${SCENARIO:-}"
VALID_SCENARIOS="layout-flex-grid typography-icons-media clip-effects-theme scroll-virtualize nav-input-overlays controls-rich visual-fx-glass-light m15-authoring-canvas m16-global-styling"

if [[ -n "$SCENARIO" ]]; then
    valid=0
    for s in $VALID_SCENARIOS; do
        if [[ "$s" == "$SCENARIO" ]]; then
            valid=1
            break
        fi
    done
    if [[ "$valid" -eq 0 ]]; then
        echo "error: unknown SCENARIO='$SCENARIO'. Valid values: $VALID_SCENARIOS" >&2
        exit 2
    fi
fi

echo "==> [M12p Tier 1] Headless WebGpuFlexLayout <-> taffy differential layout checks"
TIER1_FILTER="Category=WebParity"
if [[ -n "$SCENARIO" ]]; then
    TIER1_FILTER="Category=WebParity&Scenario=$SCENARIO"
fi
if [[ "$SCENARIO" == "m16-global-styling" ]]; then
    dotnet test -nr:false tests/Ravia.Samples.M16.Web.Tests/Ravia.Samples.M16.Web.Tests.csproj --filter "$TIER1_FILTER"
elif [[ -z "$SCENARIO" ]]; then
    dotnet test -nr:false tests/Ravia.Tests/Ravia.Tests.csproj --filter "$TIER1_FILTER"
    dotnet test -nr:false tests/Ravia.Samples.M16.Web.Tests/Ravia.Samples.M16.Web.Tests.csproj --filter "$TIER1_FILTER"
else
    dotnet test -nr:false tests/Ravia.Tests/Ravia.Tests.csproj --filter "$TIER1_FILTER"
fi

echo "==> [M12p Tier 2] Building Ravia.Web.DevHost + Ravia.Samples.M7d.Web.Browser (Debug)"
dotnet build -nr:false tools/Ravia.Web.DevHost/Ravia.Web.DevHost.csproj -c Debug
dotnet build -nr:false samples/Ravia.Samples.M7d.Web.Browser/Ravia.Samples.M7d.Web.Browser.csproj -c Debug

if [[ ! -d tools/web-e2e/node_modules ]]; then
    echo "==> [M12p Tier 2] Installing tools/web-e2e playwright-core dependencies"
    pnpm --dir tools/web-e2e install --frozen-lockfile || pnpm --dir tools/web-e2e install
fi

echo "==> [M12p Tier 2] Running live Chromium HTML <-> WebGPU side-by-side parity suite"
if [[ -n "$SCENARIO" ]]; then
    node tools/web-e2e/run-web-parity.mjs --scenario "$SCENARIO" --out "$REPO_ROOT/artifacts/web-parity"
else
    node tools/web-e2e/run-web-parity.mjs --out "$REPO_ROOT/artifacts/web-parity"
fi
