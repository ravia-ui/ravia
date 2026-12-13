#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../../.." && pwd)"
OUT_XCFW="${SCRIPT_DIR}/build/RaviaCameraApple.xcframework"

"${REPO_ROOT}/tools/build-apple-xcframework.sh" \
  "${SCRIPT_DIR}" \
  "RaviaCameraApple" \
  "${OUT_XCFW}" \
  --bundle-id "dev.raviaui.camera.apple" \
  --frameworks "AVFoundation,CoreFoundation,CoreMedia,CoreVideo,IOSurface,QuartzCore,Vision" \
  "$@"

# Ad-hoc codesign every slice so hardened-runtime hosts can load the dylib; apps re-sign on embed.
find "${OUT_XCFW}" -name "RaviaCameraApple.framework" -type d -print0 | while IFS= read -r -d '' fw; do
  codesign --force --sign - --timestamp=none "${fw}" >/dev/null
done
echo "Codesigned ${OUT_XCFW}"
