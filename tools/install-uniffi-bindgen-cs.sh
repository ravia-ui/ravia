#!/usr/bin/env bash
set -euo pipefail

# Install the pinned uniffi-bindgen-cs CLI used by Ravia.Rust's UniFFI lane.
#
# Usage:
#   tools/install-uniffi-bindgen-cs.sh [--force]

UNIFFI_BINDGEN_CS_TAG="v0.12.1+v0.32.2"
UNIFFI_BINDGEN_CS_REPO="https://github.com/NordSecurity/uniffi-bindgen-cs"
TOOLS_ROOT="${RAVIA_TOOLS_DIR:-${HOME}/.ravia/tools}"
INSTALL_ROOT="${TOOLS_ROOT}/uniffi-bindgen-cs/${UNIFFI_BINDGEN_CS_TAG}"
BIN_PATH="${INSTALL_ROOT}/bin/uniffi-bindgen-cs"
STAMP_PATH="${INSTALL_ROOT}/.version"

FORCE=0
while [ $# -gt 0 ]; do
  case "$1" in
    --force)
      FORCE=1
      shift
      ;;
    --print-path)
      echo "${BIN_PATH}"
      exit 0
      ;;
    *)
      echo "Usage: $0 [--force] [--print-path]" >&2
      exit 2
      ;;
  esac
done

if [ "${FORCE}" -eq 0 ] && [ -x "${BIN_PATH}" ] && [ -f "${STAMP_PATH}" ]; then
  if [ "$(cat "${STAMP_PATH}")" = "${UNIFFI_BINDGEN_CS_TAG}" ]; then
    echo "uniffi-bindgen-cs ${UNIFFI_BINDGEN_CS_TAG} already installed at ${BIN_PATH}"
    exit 0
  fi
fi

mkdir -p "${INSTALL_ROOT}"
echo "Installing uniffi-bindgen-cs ${UNIFFI_BINDGEN_CS_TAG} into ${INSTALL_ROOT}..."

env -u CARGO_TARGET_DIR cargo install \
  --locked \
  --force \
  --root "${INSTALL_ROOT}" \
  --git "${UNIFFI_BINDGEN_CS_REPO}" \
  --tag "${UNIFFI_BINDGEN_CS_TAG}" \
  uniffi-bindgen-cs

if [ ! -x "${BIN_PATH}" ]; then
  echo "error: expected installed binary at ${BIN_PATH}" >&2
  exit 1
fi

printf '%s\n' "${UNIFFI_BINDGEN_CS_TAG}" > "${STAMP_PATH}"
echo "Installed ${BIN_PATH} (${UNIFFI_BINDGEN_CS_TAG})"
