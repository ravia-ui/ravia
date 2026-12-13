#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../../.." && pwd)"
OUT_XCFW="${SCRIPT_DIR}/build/RaviaPushNotificationsApple.xcframework"

# Pass ONLY UserNotifications and Foundation; UIKit/AppKit are autolinked per-slice via #if os(iOS)/os(macOS).
"${REPO_ROOT}/tools/build-apple-xcframework.sh" \
  "${SCRIPT_DIR}" \
  "RaviaPushNotificationsApple" \
  "${OUT_XCFW}" \
  --bundle-id "dev.raviaui.push.apple" \
  --frameworks "UserNotifications,Foundation" \
  "$@"

# Ad-hoc codesign every slice so hardened-runtime hosts can load the dylib; apps re-sign on embed.
find "${OUT_XCFW}" -name "RaviaPushNotificationsApple.framework" -type d -print0 | while IFS= read -r -d '' fw; do
  codesign --force --sign - --timestamp=none "${fw}" >/dev/null
done
echo "Codesigned ${OUT_XCFW}"
