#!/usr/bin/env bash
set -euo pipefail

# Orchestrate csbindgen and/or uniffi-bindgen-cs code generation and post-processing into
# a project-private intermediate directory ($(IntermediateOutputPath)ravia-rust/).

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CARGO_BUILD="${SCRIPT_DIR}/ravia-cargo-build.sh"
POSTPROCESS="${SCRIPT_DIR}/postprocess_rust_bindings.py"
UNIFFI_PINNED_TAG="v0.12.1+v0.32.2"

MANIFEST=""
PACKAGE=""
LIB_NAME=""
FRAMEWORK_NAME=""
BINDGEN="dual"
PROFILE="debug"
DEST_DIR=""
UNIFFI_CONFIG=""
CSBINDGEN_RAW_FILE="NativeMethods.cs"
EXTRA_ARGS=""

while [ $# -gt 0 ]; do
  case "$1" in
    --manifest) MANIFEST="$2"; shift 2 ;;
    --package) PACKAGE="$2"; shift 2 ;;
    --lib-name) LIB_NAME="$2"; shift 2 ;;
    --framework-name) FRAMEWORK_NAME="$2"; shift 2 ;;
    --bindgen) BINDGEN="$2"; shift 2 ;;
    --profile) PROFILE="$2"; shift 2 ;;
    --out-dir) DEST_DIR="$2"; shift 2 ;;
    --uniffi-config) UNIFFI_CONFIG="$2"; shift 2 ;;
    --csbindgen-raw-file) CSBINDGEN_RAW_FILE="$2"; shift 2 ;;
    --extra-args) EXTRA_ARGS="$2"; shift 2 ;;
    *)
      echo "error: unknown option '$1'" >&2
      exit 2
      ;;
  esac
done

if [ -z "${MANIFEST}" ] || [ -z "${PACKAGE}" ] || [ -z "${DEST_DIR}" ]; then
  echo "Usage: $0 --manifest <Cargo.toml> --package <pkg> --out-dir <dir> [--lib-name <lib>] [--framework-name <Fw>] [--bindgen none|csbindgen|uniffi|dual] [--profile debug|release] [--uniffi-config <uniffi.toml>] [--csbindgen-raw-file NativeMethods.cs]" >&2
  exit 2
fi

if [ -z "${LIB_NAME}" ]; then
  LIB_NAME="${PACKAGE//-/_}"
fi

if [ "${BINDGEN}" = "none" ]; then
  exit 0
fi

mkdir -p "${DEST_DIR}"
META_FILE="${DEST_DIR}/.${LIB_NAME}.cargo-meta.env"

build_cmd=(
  "${CARGO_BUILD}"
  --manifest "${MANIFEST}"
  --package "${PACKAGE}"
  --lib-name "${LIB_NAME}"
  --target-os desktop
  --profile "${PROFILE}"
  --crate-type both
  --meta-out "${META_FILE}"
)
if [ -n "${EXTRA_ARGS}" ]; then
  build_cmd+=(--extra-args "${EXTRA_ARGS}")
fi
"${build_cmd[@]}"

OUT_DIR=""
CDYLIB=""
STATICLIB=""
# shellcheck disable=SC1090
source "${META_FILE}"

if [ "${BINDGEN}" = "csbindgen" ] || [ "${BINDGEN}" = "dual" ]; then
  RAW_CS="${OUT_DIR}/${CSBINDGEN_RAW_FILE}"
  if [ ! -f "${RAW_CS}" ]; then
    echo "error: csbindgen output '${RAW_CS}' not found. Ensure build.rs writes ${CSBINDGEN_RAW_FILE} into OUT_DIR." >&2
    exit 1
  fi
  python3 "${POSTPROCESS}" \
    --mode csbindgen \
    --input "${RAW_CS}" \
    --output "${DEST_DIR}/${LIB_NAME}.Csbindgen.g.cs" \
    --library-name "${LIB_NAME}" \
    --framework-name "${FRAMEWORK_NAME}"
fi

resolve_uniffi_bindgen_cs() {
  if [ -n "${RAVIA_UNIFFI_BINDGEN_CS:-}" ] && [ -x "${RAVIA_UNIFFI_BINDGEN_CS}" ]; then
    echo "${RAVIA_UNIFFI_BINDGEN_CS}"
    return 0
  fi
  local tools_root="${RAVIA_TOOLS_DIR:-${HOME}/.ravia/tools}"
  local pinned="${tools_root}/uniffi-bindgen-cs/${UNIFFI_PINNED_TAG}/bin/uniffi-bindgen-cs"
  if [ -x "${pinned}" ]; then
    echo "${pinned}"
    return 0
  fi
  if command -v uniffi-bindgen-cs >/dev/null 2>&1; then
    command -v uniffi-bindgen-cs
    return 0
  fi
  return 1
}

if [ "${BINDGEN}" = "uniffi" ] || [ "${BINDGEN}" = "dual" ]; then
  UNIFFI_BIN="$(resolve_uniffi_bindgen_cs || true)"
  if [ -z "${UNIFFI_BIN}" ]; then
    echo "error: uniffi-bindgen-cs (${UNIFFI_PINNED_TAG}) is not installed. Run: make install-rust-tools (or tools/install-uniffi-bindgen-cs.sh)" >&2
    exit 1
  fi
  if [ -z "${CDYLIB:-}" ] || [ ! -f "${CDYLIB}" ]; then
    echo "error: host cdylib for ${PACKAGE} was not produced; UniFFI --library mode requires crate-type = [\"cdylib\", ...]" >&2
    exit 1
  fi

  UNIFFI_TMP="${DEST_DIR}/._uniffi_${LIB_NAME}_tmp"
  rm -rf "${UNIFFI_TMP}"
  mkdir -p "${UNIFFI_TMP}"

  uniffi_cmd=("${UNIFFI_BIN}" --library "${CDYLIB}" --no-format --out-dir "${UNIFFI_TMP}")
  if [ -n "${UNIFFI_CONFIG}" ] && [ -f "${UNIFFI_CONFIG}" ]; then
    uniffi_cmd+=(--config "${UNIFFI_CONFIG}")
  fi
  (
    cd "$(dirname "${MANIFEST}")"
    "${uniffi_cmd[@]}"
  )

  CS_FILES=()
  while IFS= read -r -d '' f; do
    CS_FILES+=("$f")
  done < <(find "${UNIFFI_TMP}" -maxdepth 1 -name '*.cs' -print0 | sort -z)

  if [ ${#CS_FILES[@]} -eq 0 ]; then
    echo "error: uniffi-bindgen-cs emitted no .cs files for ${CDYLIB}" >&2
    exit 1
  fi

  if [ ${#CS_FILES[@]} -eq 1 ]; then
    python3 "${POSTPROCESS}" \
      --mode uniffi \
      --input "${CS_FILES[0]}" \
      --output "${DEST_DIR}/${LIB_NAME}.Uniffi.g.cs" \
      --library-name "${LIB_NAME}" \
      --framework-name "${FRAMEWORK_NAME}"
  else
    for raw_cs in "${CS_FILES[@]}"; do
      base="$(basename "${raw_cs}" .cs)"
      python3 "${POSTPROCESS}" \
        --mode uniffi \
        --input "${raw_cs}" \
        --output "${DEST_DIR}/${LIB_NAME}.${base}.Uniffi.g.cs" \
        --library-name "${LIB_NAME}" \
        --framework-name "${FRAMEWORK_NAME}" \
        --init-suffix "${base}_Uniffi"
    done
  fi

  rm -rf "${UNIFFI_TMP}"
fi
