#!/usr/bin/env bash
set -euo pipefail

# Build a Ravia federated Kotlin Android library module into an .aar artifact.
#
# Usage:
#   tools/build-android-aar.sh <gradle-module-dir> [release|debug]

if [ $# -lt 1 ]; then
  echo "Usage: $0 <gradle-module-dir> [release|debug]" >&2
  exit 2
fi

MODULE_DIR="$1"
VARIANT="${2:-release}"

if [ ! -d "${MODULE_DIR}" ]; then
  echo "error: Gradle module directory not found: ${MODULE_DIR}" >&2
  exit 1
fi

case "${VARIANT}" in
  release|Release)
    TASK="assembleRelease"
    ;;
  debug|Debug)
    TASK="assembleDebug"
    ;;
  *)
    echo "error: unsupported variant '${VARIANT}' (expected release or debug)" >&2
    exit 2
    ;;
esac

JAVA_HOME_RESOLVED="${JAVA_HOME:-}"
if [ -z "${JAVA_HOME_RESOLVED}" ] && [ -d "/Applications/Rider.app/Contents/jbr/Contents/Home" ]; then
  JAVA_HOME_RESOLVED="/Applications/Rider.app/Contents/jbr/Contents/Home"
fi

ANDROID_HOME_RESOLVED="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
if [ -z "${ANDROID_HOME_RESOLVED}" ] && [ -d "${HOME}/Library/Android/sdk" ]; then
  ANDROID_HOME_RESOLVED="${HOME}/Library/Android/sdk"
fi

GRADLE_CMD=""
if [ -x "${MODULE_DIR}/gradlew" ]; then
  GRADLE_CMD="${MODULE_DIR}/gradlew"
elif command -v gradle >/dev/null 2>&1; then
  GRADLE_CMD="$(command -v gradle)"
else
  echo "error: neither ${MODULE_DIR}/gradlew nor 'gradle' on PATH was found." >&2
  exit 1
fi

(
  cd "${MODULE_DIR}"
  if [ -n "${JAVA_HOME_RESOLVED}" ]; then
    export JAVA_HOME="${JAVA_HOME_RESOLVED}"
    export PATH="${JAVA_HOME_RESOLVED}/bin:${PATH}"
  fi
  if [ -n "${ANDROID_HOME_RESOLVED}" ]; then
    export ANDROID_HOME="${ANDROID_HOME_RESOLVED}"
    export ANDROID_SDK_ROOT="${ANDROID_HOME_RESOLVED}"
  fi
  "${GRADLE_CMD}" "${TASK}" --no-daemon
)

echo "Built Android AAR under ${MODULE_DIR}/build/outputs/aar/"
