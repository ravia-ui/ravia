#!/usr/bin/env bash
set -euo pipefail

# Build a Ravia federated Swift plugin into a dynamic .xcframework containing valid
# .framework bundles (Info.plist + @rpath install_name) for macOS, iOS, and iOS Simulator.
#
# Usage:
#   tools/build-apple-xcframework.sh <package-dir> <product-name> <output-xcframework> [--macos-only] [--bundle-id <id>] [--frameworks "AVFoundation,Vision"]

if [ $# -lt 3 ]; then
  echo "Usage: $0 <package-dir> <product-name> <output-xcframework> [--macos-only] [--bundle-id <id>] [--frameworks \"A,B\"]" >&2
  exit 2
fi

PKG_DIR="$1"
PRODUCT_NAME="$2"
OUT_XCFRAMEWORK="$3"
shift 3

MACOS_ONLY=0
BUNDLE_ID="dev.raviaui.plugin.${PRODUCT_NAME}"
EXTRA_FRAMEWORKS=""

while [ $# -gt 0 ]; do
  case "$1" in
    --macos-only)
      MACOS_ONLY=1
      shift
      ;;
    --bundle-id)
      BUNDLE_ID="$2"
      shift 2
      ;;
    --frameworks)
      EXTRA_FRAMEWORKS="$2"
      shift 2
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
  esac
done

SRC_DIR="${PKG_DIR}/Sources/${PRODUCT_NAME}"
if [ ! -d "${SRC_DIR}" ]; then
  echo "error: Swift source directory not found: ${SRC_DIR}" >&2
  exit 1
fi

SWIFT_FILES=()
while IFS= read -r -d '' file; do
  SWIFT_FILES+=("$file")
done < <(find "${SRC_DIR}" -name '*.swift' -print0 | sort -z)

if [ ${#SWIFT_FILES[@]} -eq 0 ]; then
  echo "error: no .swift files found under ${SRC_DIR}" >&2
  exit 1
fi

FRAMEWORK_ARGS=()
if [ -n "${EXTRA_FRAMEWORKS}" ]; then
  IFS=',' read -ra FW_LIST <<< "${EXTRA_FRAMEWORKS}"
  for fw in "${FW_LIST[@]}"; do
    trimmed="$(echo "${fw}" | xargs)"
    if [ -n "${trimmed}" ]; then
      FRAMEWORK_ARGS+=("-framework" "${trimmed}")
    fi
  done
fi

WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/ravia-xcfw-${PRODUCT_NAME}-XXXXXX")"
trap 'rm -rf "${WORK_DIR}"' EXIT

build_slice() {
  local slice_name="$1"
  local sdk_name="$2"
  local target_triple="$3"
  local min_os="$4"

  local sdk_path
  sdk_path="$(xcrun --sdk "${sdk_name}" --show-sdk-path)"
  local fw_dir="${WORK_DIR}/${slice_name}/${PRODUCT_NAME}.framework"
  mkdir -p "${fw_dir}"

  local out_bin="${fw_dir}/${PRODUCT_NAME}"
  local install_name="@rpath/${PRODUCT_NAME}.framework/${PRODUCT_NAME}"

  xcrun --sdk "${sdk_name}" swiftc \
    -emit-library \
    -parse-as-library \
    -O \
    -module-name "${PRODUCT_NAME}" \
    -target "${target_triple}" \
    -sdk "${sdk_path}" \
    -Xlinker -install_name -Xlinker "${install_name}" \
    ${FRAMEWORK_ARGS[@]+"${FRAMEWORK_ARGS[@]}"} \
    -o "${out_bin}" \
    "${SWIFT_FILES[@]}"

  install_name_tool -id "${install_name}" "${out_bin}"

  cat > "${fw_dir}/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key>
  <string>en</string>
  <key>CFBundleExecutable</key>
  <string>${PRODUCT_NAME}</string>
  <key>CFBundleIdentifier</key>
  <string>${BUNDLE_ID}</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>${PRODUCT_NAME}</string>
  <key>CFBundlePackageType</key>
  <string>FMWK</string>
  <key>CFBundleShortVersionString</key>
  <string>1.0.0</string>
  <key>CFBundleVersion</key>
  <string>1</string>
  <key>MinimumOSVersion</key>
  <string>${min_os}</string>
</dict>
</plist>
EOF
}

build_slice "macos-arm64" "macosx" "arm64-apple-macos13.0" "13.0"

XCFW_ARGS=("-framework" "${WORK_DIR}/macos-arm64/${PRODUCT_NAME}.framework")
if [ "${MACOS_ONLY}" -eq 0 ]; then
  build_slice "ios-arm64" "iphoneos" "arm64-apple-ios16.0" "16.0"
  build_slice "ios-arm64-simulator" "iphonesimulator" "arm64-apple-ios16.0-simulator" "16.0"
  XCFW_ARGS+=(
    "-framework" "${WORK_DIR}/ios-arm64/${PRODUCT_NAME}.framework"
    "-framework" "${WORK_DIR}/ios-arm64-simulator/${PRODUCT_NAME}.framework"
  )
fi

rm -rf "${OUT_XCFRAMEWORK}"
mkdir -p "$(dirname "${OUT_XCFRAMEWORK}")"
xcodebuild -create-xcframework "${XCFW_ARGS[@]}" -output "${OUT_XCFRAMEWORK}"
echo "Built ${OUT_XCFRAMEWORK}"
