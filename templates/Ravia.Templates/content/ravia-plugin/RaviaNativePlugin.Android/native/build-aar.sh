#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
RAVIA_REPO="__RAVIA_REPO_ROOT__"

if [ -n "${RAVIA_REPO}" ] && [ -x "${RAVIA_REPO}/tools/build-android-aar.sh" ]; then
  exec "${RAVIA_REPO}/tools/build-android-aar.sh" "${SCRIPT_DIR}" "${1:-release}"
fi

if [ -x "${SCRIPT_DIR}/gradlew" ]; then
  (cd "${SCRIPT_DIR}" && ./gradlew assembleRelease --no-daemon)
else
  (cd "${SCRIPT_DIR}" && gradle assembleRelease --no-daemon)
fi
