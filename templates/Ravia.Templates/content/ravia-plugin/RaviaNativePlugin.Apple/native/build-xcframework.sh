#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
OUT_XCFW="${SCRIPT_DIR}/build/PluginIdentApple.xcframework"
RAVIA_REPO="__RAVIA_REPO_ROOT__"

if [ -n "${RAVIA_REPO}" ] && [ -x "${RAVIA_REPO}/tools/build-apple-xcframework.sh" ]; then
  exec "${RAVIA_REPO}/tools/build-apple-xcframework.sh" "${SCRIPT_DIR}" "PluginIdentApple" "${OUT_XCFW}" "$@"
fi

echo "Building macOS-only framework bundle directly via swiftc..."
WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/ravia-plugin-fw-XXXXXX")"
trap 'rm -rf "${WORK_DIR}"' EXIT
FW_DIR="${WORK_DIR}/PluginIdentApple.framework"
mkdir -p "${FW_DIR}"
SDK_PATH="$(xcrun --sdk macosx --show-sdk-path)"
xcrun --sdk macosx swiftc -emit-library -parse-as-library -O \
  -module-name PluginIdentApple \
  -target arm64-apple-macos13.0 \
  -sdk "${SDK_PATH}" \
  -Xlinker -install_name -Xlinker "@rpath/PluginIdentApple.framework/PluginIdentApple" \
  -o "${FW_DIR}/PluginIdentApple" \
  "${SCRIPT_DIR}/Sources/PluginIdentApple/Bridge.swift"
rm -rf "${OUT_XCFW}"
mkdir -p "$(dirname "${OUT_XCFW}")"
xcodebuild -create-xcframework -framework "${FW_DIR}" -output "${OUT_XCFW}"
