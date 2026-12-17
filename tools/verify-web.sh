#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

export MSBUILDDISABLENODEREUSE=1

SUITE="${SUITE:-all}"
case "$SUITE" in
    all|showcase|packaged) ;;
    *)
        echo "error: unknown SUITE='$SUITE'. Valid values: all, showcase, packaged" >&2
        exit 2
        ;;
esac

if [[ "$SUITE" == "all" || "$SUITE" == "showcase" ]]; then
    echo "==> [M12e.2] Building Ravia.Web.DevHost + Ravia.Samples.M7d.Web.Browser (Debug)"
    dotnet build -nr:false tools/Ravia.Web.DevHost/Ravia.Web.DevHost.csproj -c Debug
    dotnet build -nr:false samples/Ravia.Samples.M7d.Web.Browser/Ravia.Samples.M7d.Web.Browser.csproj -c Debug
fi

if [[ "$SUITE" == "all" || "$SUITE" == "packaged" ]]; then
    echo "==> [M12e.2] Building Ravia.Cli (Release)"
    dotnet build -nr:false src/Ravia.Cli/Ravia.Cli.csproj -c Release
fi

if [[ ! -d tools/web-e2e/node_modules ]]; then
    echo "==> [M12e.2] Installing tools/web-e2e playwright-core dependencies"
    pnpm --dir tools/web-e2e install --frozen-lockfile || pnpm --dir tools/web-e2e install
fi

echo "==> [M12e.2] Running live Chromium Web E2E suite (SUITE=$SUITE)"
if [[ "${RAVIA_WEB_E2E_ALLOW_HTML_ONLY:-0}" == "1" ]]; then
    node tools/web-e2e/run-web-e2e.mjs --suite "$SUITE" --out "$REPO_ROOT/artifacts/web-e2e" --allow-html-only
else
    node tools/web-e2e/run-web-e2e.mjs --suite "$SUITE" --out "$REPO_ROOT/artifacts/web-e2e"
fi
