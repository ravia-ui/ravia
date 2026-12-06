#!/usr/bin/env bash
set -euo pipefail

# SHA-256-verified single-RID fetcher for pinned maplibre-native-c (v0.202612.2, BSD-2-Clause).
# Usage:
#   tools/fetch-maplibre-native.sh [rid]
# Examples:
#   tools/fetch-maplibre-native.sh              # auto-detects host RID (e.g. macos-arm64)
#   tools/fetch-maplibre-native.sh macos-arm64
#   tools/fetch-maplibre-native.sh ios-arm64
#   tools/fetch-maplibre-native.sh android-arm64

TAG="v0.202612.2"
BASE_URL="https://github.com/maplibre/maplibre-native-ffi/releases/download/${TAG}"
CACHE_ROOT="${RAVIA_MAPLIBRE_CACHE_ROOT:-${HOME}/.cache/ravia/maplibre-native-c/${TAG}}"

detect_rid() {
    local os arch
    os="$(uname -s)"
    arch="$(uname -m)"
    case "${os}:${arch}" in
        Darwin:arm64) echo "macos-arm64" ;;
        Darwin:x86_64) echo "macos-x64" ;;
        Linux:aarch64|Linux:arm64) echo "linux-gnu-arm64" ;;
        Linux:x86_64) echo "linux-gnu-x64" ;;
        MINGW*:x86_64|MSYS*:x86_64|CYGWIN*:x86_64) echo "windows-x64" ;;
        MINGW*:arm64|MSYS*:arm64|MINGW*:aarch64) echo "windows-arm64" ;;
        *)
            echo "error: unsupported host platform ${os}/${arch}; specify RID explicitly" >&2
            exit 1
            ;;
    esac
}

lookup_artifact() {
    case "$1" in
        macos-arm64)
            ARCHIVE="maplibre-native-c-macos-arm64.tar.gz"
            SHA256="4efde8e0fc5821675bd023b00d1b1feb53e48a1892ac3f1a31cfa14d6ef3bb94"
            LIB_REL="lib/libmaplibre-native-c.dylib"
            ;;
        macos-x64)
            ARCHIVE="maplibre-native-c-macos-x64.tar.gz"
            SHA256="ef5efefaf0a621237fd205ad7ed85ff39a812a559a69286b0dc4b97ae7e3eebf"
            LIB_REL="lib/libmaplibre-native-c.dylib"
            ;;
        ios-arm64)
            ARCHIVE="maplibre-native-c-ios-arm64.tar.gz"
            SHA256="fabf98d1c60648a10e73c89d3e588fea119a8f6a11c2dadcd2a2e4fc459c2a0f"
            LIB_REL="lib/libmaplibre-native-c.dylib"
            ;;
        ios-simulator-arm64)
            ARCHIVE="maplibre-native-c-ios-simulator-arm64.tar.gz"
            SHA256="00afc0a6b9a58af1ad36c508f9b684bb97374d8f77f741aca21716dd90629a27"
            LIB_REL="lib/libmaplibre-native-c.dylib"
            ;;
        android-arm64)
            ARCHIVE="maplibre-native-c-android-arm64.tar.gz"
            SHA256="7c50b4a531c3c87cba9d32c917ace85aa37d5bc885d4b3ffe5459ca4d85666d2"
            LIB_REL="lib/libmaplibre-native-c.so"
            ;;
        android-x64)
            ARCHIVE="maplibre-native-c-android-x64.tar.gz"
            SHA256="ffce0e5cfaad8034970115799b126a12ab87c6647e00955c7c901a6983da0d5b"
            LIB_REL="lib/libmaplibre-native-c.so"
            ;;
        linux-gnu-arm64)
            ARCHIVE="maplibre-native-c-linux-gnu-arm64.tar.gz"
            SHA256="322f5e5f8ca2616642f3f6d7765463c89b0d897d680b2511afe1c082a1b4d957"
            LIB_REL="lib/libmaplibre-native-c.so"
            ;;
        linux-gnu-x64)
            ARCHIVE="maplibre-native-c-linux-gnu-x64.tar.gz"
            SHA256="440bba25b96e7ab13400a0516868d4fd023c29b8b7483dba2d54dc3bd7b2e669"
            LIB_REL="lib/libmaplibre-native-c.so"
            ;;
        windows-arm64)
            ARCHIVE="maplibre-native-c-windows-arm64.tar.gz"
            SHA256="fc0ec1971966c9470b57c4bf6f153611f8596852276806a3cac91000c243540a"
            LIB_REL="lib/maplibre-native-c.dll"
            ;;
        windows-x64)
            ARCHIVE="maplibre-native-c-windows-x64.tar.gz"
            SHA256="8ece3a0cbc12d2ccc834290140bee3017f6314c3606efbb7fd6a0be46a3ad056"
            LIB_REL="lib/maplibre-native-c.dll"
            ;;
        xcframework)
            ARCHIVE="MaplibreNativeC.xcframework.zip"
            SHA256="f68260437dfd6e44bf43ac040201df00a764218c4d1c8e16142e36ccdc7378ee"
            LIB_REL="MaplibreNativeC.xcframework"
            ;;
        *)
            echo "error: unknown RID '$1'. Supported: macos-arm64, macos-x64, ios-arm64, ios-simulator-arm64, android-arm64, android-x64, linux-gnu-arm64, linux-gnu-x64, windows-arm64, windows-x64, xcframework" >&2
            exit 1
            ;;
    esac
}

verify_sha256() {
    local file="$1"
    local expected="$2"
    local actual
    if command -v shasum >/dev/null 2>&1; then
        actual="$(shasum -a 256 "${file}" | awk '{print $1}')"
    elif command -v sha256sum >/dev/null 2>&1; then
        actual="$(sha256sum "${file}" | awk '{print $1}')"
    else
        echo "error: neither shasum nor sha256sum is available" >&2
        exit 1
    fi
    if [[ "${actual}" != "${expected}" ]]; then
        echo "error: SHA-256 mismatch for ${file}!" >&2
        echo "  expected: ${expected}" >&2
        echo "  actual:   ${actual}" >&2
        rm -f "${file}"
        exit 1
    fi
}

RID="${1:-$(detect_rid)}"
lookup_artifact "${RID}"

DEST_DIR="${CACHE_ROOT}/${RID}"
STAMP_FILE="${DEST_DIR}/.sha256"

if [[ -f "${STAMP_FILE}" ]] && [[ "$(cat "${STAMP_FILE}")" == "${SHA256}" ]] && [[ -e "${DEST_DIR}/${LIB_REL}" ]]; then
    echo "maplibre-native-c ${TAG} (${RID}) already cached & verified at ${DEST_DIR}"
    exit 0
fi

mkdir -p "${DEST_DIR}"
TMP_ARCHIVE="${DEST_DIR}/${ARCHIVE}.tmp"
URL="${BASE_URL}/${ARCHIVE}"

echo "Downloading ${URL}..."
curl -fsSL --retry 3 --retry-delay 2 "${URL}" -o "${TMP_ARCHIVE}"
verify_sha256 "${TMP_ARCHIVE}" "${SHA256}"

echo "Extracting verified ${ARCHIVE} into ${DEST_DIR}..."
if [[ "${ARCHIVE}" == *.zip ]]; then
    unzip -q -o "${TMP_ARCHIVE}" -d "${DEST_DIR}"
else
    tar -xzf "${TMP_ARCHIVE}" -C "${DEST_DIR}"
fi
rm -f "${TMP_ARCHIVE}"

# Normalize extracted archive layout so lib/<libname> is always present directly under DEST_DIR/lib/.
if [[ "${RID}" != "xcframework" ]] && [[ ! -e "${DEST_DIR}/${LIB_REL}" ]]; then
    FOUND_LIB="$(find "${DEST_DIR}" -maxdepth 4 -name "$(basename "${LIB_REL}")" -type f -o -name "$(basename "${LIB_REL}")" -type l | head -n 1 || true)"
    if [[ -n "${FOUND_LIB}" ]]; then
        mkdir -p "${DEST_DIR}/lib"
        cp -a "${FOUND_LIB}" "${DEST_DIR}/${LIB_REL}"
    fi
fi

if [[ ! -e "${DEST_DIR}/${LIB_REL}" ]]; then
    echo "error: expected artifact ${DEST_DIR}/${LIB_REL} not found after extraction" >&2
    exit 1
fi

printf '%s\n' "${SHA256}" > "${STAMP_FILE}"
echo "Ready: ${DEST_DIR}/${LIB_REL}"
