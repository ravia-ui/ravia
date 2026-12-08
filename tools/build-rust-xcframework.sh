#!/usr/bin/env bash
set -euo pipefail

# Build a valid Apple .xcframework for a Rust crate (either dynamic .framework for app crates
# to avoid libstd duplicate symbols, or static .a for ravia_native / umbrella crates).

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CARGO_BUILD="${SCRIPT_DIR}/ravia-cargo-build.sh"

MANIFEST=""
PACKAGE=""
LIB_NAME=""
FRAMEWORK_NAME=""
KIND="framework"
PROFILE="debug"
OUTPUT=""
SINGLE_SLICE=""
BUNDLE_ID=""
EXTRA_ARGS=""

while [ $# -gt 0 ]; do
  case "$1" in
    --manifest) MANIFEST="$2"; shift 2 ;;
    --package) PACKAGE="$2"; shift 2 ;;
    --lib-name) LIB_NAME="$2"; shift 2 ;;
    --framework-name) FRAMEWORK_NAME="$2"; shift 2 ;;
    --kind) KIND="$2"; shift 2 ;;
    --profile) PROFILE="$2"; shift 2 ;;
    --output) OUTPUT="$2"; shift 2 ;;
    --single-slice) SINGLE_SLICE="$2"; shift 2 ;;
    --bundle-id) BUNDLE_ID="$2"; shift 2 ;;
    --extra-args) EXTRA_ARGS="$2"; shift 2 ;;
    *)
      echo "error: unknown option '$1'" >&2
      exit 2
      ;;
  esac
done

if [ -z "${MANIFEST}" ] || [ -z "${PACKAGE}" ] || [ -z "${OUTPUT}" ]; then
  echo "Usage: $0 --manifest <Cargo.toml> --package <pkg> [--lib-name <lib>] [--framework-name <Fw>] --kind <framework|static> --profile <debug|release> --output <out.xcframework> [--single-slice ios-arm64|iossimulator-arm64] [--bundle-id <id>]" >&2
  exit 2
fi

if [ -z "${LIB_NAME}" ]; then
  LIB_NAME="${PACKAGE//-/_}"
fi
if [ -z "${FRAMEWORK_NAME}" ]; then
  FRAMEWORK_NAME="${LIB_NAME}"
fi
if [ -z "${BUNDLE_ID}" ]; then
  BUNDLE_ID="dev.raviaui.rust.${FRAMEWORK_NAME}"
fi

WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/ravia-rust-xcfw-XXXXXX")"
trap 'rm -rf "${WORK_DIR}"' EXIT

SLICES=()
if [ -n "${SINGLE_SLICE}" ]; then
  SLICES=("${SINGLE_SLICE}")
else
  SLICES=("ios-arm64" "iossimulator-arm64")
fi

XCFW_ARGS=()

for rid in "${SLICES[@]}"; do
  meta_file="${WORK_DIR}/meta-${rid}.env"
  build_cmd=(
    "${CARGO_BUILD}"
    --manifest "${MANIFEST}"
    --package "${PACKAGE}"
    --lib-name "${LIB_NAME}"
    --target-os ios
    --rid "${rid}"
    --profile "${PROFILE}"
    --meta-out "${meta_file}"
  )
  if [ "${KIND}" = "static" ]; then
    build_cmd+=(--crate-type staticlib)
  else
    build_cmd+=(--crate-type cdylib)
  fi
  if [ -n "${EXTRA_ARGS}" ]; then
    build_cmd+=(--extra-args "${EXTRA_ARGS}")
  fi
  "${build_cmd[@]}"

  # shellcheck disable=SC1090
  source "${meta_file}"

  if [ "${KIND}" = "framework" ]; then
    if [ -z "${CDYLIB:-}" ] || [ ! -f "${CDYLIB}" ]; then
      echo "error: expected iOS cdylib for ${PACKAGE} (${rid}) was not produced" >&2
      exit 1
    fi
    fw_dir="${WORK_DIR}/${rid}/${FRAMEWORK_NAME}.framework"
    mkdir -p "${fw_dir}"
    fw_bin="${fw_dir}/${FRAMEWORK_NAME}"
    cp "${CDYLIB}" "${fw_bin}"
    install_name_tool -id "@rpath/${FRAMEWORK_NAME}.framework/${FRAMEWORK_NAME}" "${fw_bin}"
    cat > "${fw_dir}/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key>
  <string>en</string>
  <key>CFBundleExecutable</key>
  <string>${FRAMEWORK_NAME}</string>
  <key>CFBundleIdentifier</key>
  <string>${BUNDLE_ID}</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>${FRAMEWORK_NAME}</string>
  <key>CFBundlePackageType</key>
  <string>FMWK</string>
  <key>CFBundleShortVersionString</key>
  <string>1.0.0</string>
  <key>CFBundleVersion</key>
  <string>1</string>
  <key>MinimumOSVersion</key>
  <string>16.0</string>
</dict>
</plist>
EOF
    codesign --force --sign - "${fw_dir}" >/dev/null
    XCFW_ARGS+=(-framework "${fw_dir}")
  elif [ "${KIND}" = "static" ]; then
    if [ -z "${STATICLIB:-}" ] || [ ! -f "${STATICLIB}" ]; then
      echo "error: expected iOS staticlib for ${PACKAGE} (${rid}) was not produced" >&2
      exit 1
    fi
    XCFW_ARGS+=(-library "${STATICLIB}")
  else
    echo "error: unsupported --kind '${KIND}' (expected framework or static)" >&2
    exit 2
  fi
done

rm -rf "${OUTPUT}"
mkdir -p "$(dirname "${OUTPUT}")"
xcodebuild -create-xcframework "${XCFW_ARGS[@]}" -output "${OUTPUT}"
echo "Built ${OUTPUT}"
