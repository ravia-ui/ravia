#!/usr/bin/env bash
set -euo pipefail

# Build a federated Swift plugin's .xcframework only when it is missing or older than its inputs
# (Package.swift, Sources/**, the package's build-xcframework.sh, tools/build-apple-xcframework.sh).
# Serialized with a mkdir lock so parallel MSBuild inner builds (net11.0 + net11.0-ios) never run
# xcodebuild for the same package at the same time.
#
# Usage: tools/ensure-apple-xcframework.sh <native-dir> <xcframework-path>

if [ $# -ne 2 ]; then
  echo "Usage: $0 <native-dir> <xcframework-path>" >&2
  exit 2
fi

NATIVE_DIR="$(cd "$1" && pwd)"
XCFRAMEWORK="$2"
INFO_PLIST="${XCFRAMEWORK}/Info.plist"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SHARED_SCRIPT="${SCRIPT_DIR}/build-apple-xcframework.sh"
BUILD_SCRIPT="${NATIVE_DIR}/build-xcframework.sh"
LOCK_DIR="${NATIVE_DIR}/build/.xcframework.lock"

is_up_to_date() {
  [ -f "${INFO_PLIST}" ] || return 1
  local newer
  newer="$(find "${NATIVE_DIR}/Package.swift" "${NATIVE_DIR}/Sources" "${BUILD_SCRIPT}" "${SHARED_SCRIPT}" \
    -type f -newer "${INFO_PLIST}" -print -quit 2>/dev/null || true)"
  [ -z "${newer}" ]
}

if is_up_to_date; then
  exit 0
fi

if ! command -v xcrun >/dev/null 2>&1 || ! xcrun --find swift >/dev/null 2>&1; then
  echo "error: ${XCFRAMEWORK} is missing or stale and Xcode command-line tools are not available to build it." >&2
  echo "error: install Xcode, or pass -p:RaviaSkipAppleNativeBuild=true to build without the native framework." >&2
  exit 1
fi

mkdir -p "${NATIVE_DIR}/build"
waited=0
until mkdir "${LOCK_DIR}" 2>/dev/null; do
  # Reclaim a lock left behind by a killed build (older than 30 minutes).
  if [ -n "$(find "${LOCK_DIR}" -maxdepth 0 -mmin +30 2>/dev/null)" ]; then
    rmdir "${LOCK_DIR}" 2>/dev/null || true
    continue
  fi
  if [ "${waited}" -ge 1800 ]; then
    echo "error: timed out waiting for ${LOCK_DIR}" >&2
    exit 1
  fi
  sleep 1
  waited=$((waited + 1))
done
trap 'rmdir "${LOCK_DIR}" 2>/dev/null || true' EXIT

# Another build may have produced it while we waited for the lock.
if is_up_to_date; then
  exit 0
fi

echo "Building $(basename "${XCFRAMEWORK}") (missing or older than its Swift sources)..."
"${BUILD_SCRIPT}"
touch "${INFO_PLIST}"
