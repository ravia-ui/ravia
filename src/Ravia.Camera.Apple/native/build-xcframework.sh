#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../../.." && pwd)"
OUT_XCFW="${SCRIPT_DIR}/build/RaviaCameraApple.xcframework"

exec "${REPO_ROOT}/tools/build-apple-xcframework.sh" \
  "${SCRIPT_DIR}" \
  "RaviaCameraApple" \
  "${OUT_XCFW}" \
  --bundle-id "dev.raviaui.camera.apple" \
  --frameworks "AVFoundation,CoreFoundation,CoreVideo,IOSurface,QuartzCore,Vision" \
  "$@"
