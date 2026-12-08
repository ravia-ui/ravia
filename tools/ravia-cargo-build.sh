#!/usr/bin/env bash
set -euo pipefail

# Unified multi-target Cargo builder for Ravia UI (ravia_native and <RaviaRustCrate> app crates).
# Supports osx-arm64 (host desktop), ios-arm64, iossimulator-arm64, and android-arm64 without cargo-ndk.

MANIFEST=""
PACKAGE=""
LIB_NAME=""
TARGET_OS="desktop"
RID=""
PROFILE="debug"
CRATE_TYPE="cdylib"
ANDROID_API="28"
EXTRA_ARGS=""
META_OUT=""
STAGE_CDYLIB=""
STAGE_STATICLIB=""

while [ $# -gt 0 ]; do
  case "$1" in
    --manifest) MANIFEST="$2"; shift 2 ;;
    --package) PACKAGE="$2"; shift 2 ;;
    --lib-name) LIB_NAME="$2"; shift 2 ;;
    --target-os) TARGET_OS="$2"; shift 2 ;;
    --rid) RID="$2"; shift 2 ;;
    --profile) PROFILE="$2"; shift 2 ;;
    --crate-type) CRATE_TYPE="$2"; shift 2 ;;
    --android-api) ANDROID_API="$2"; shift 2 ;;
    --extra-args) EXTRA_ARGS="$2"; shift 2 ;;
    --meta-out) META_OUT="$2"; shift 2 ;;
    --stage-cdylib) STAGE_CDYLIB="$2"; shift 2 ;;
    --stage-staticlib) STAGE_STATICLIB="$2"; shift 2 ;;
    *)
      echo "error: unknown option '$1'" >&2
      exit 2
      ;;
  esac
done

if [ -z "${MANIFEST}" ] || [ -z "${PACKAGE}" ]; then
  echo "Usage: $0 --manifest <Cargo.toml> --package <pkg> [--lib-name <name>] [--target-os desktop|ios|android] [--rid <rid>] [--profile debug|release] [--crate-type cdylib|staticlib|both] [--android-api 28] [--extra-args '...'] [--meta-out <file>] [--stage-cdylib <path>] [--stage-staticlib <path>]" >&2
  exit 2
fi

if [ -z "${LIB_NAME}" ]; then
  LIB_NAME="${PACKAGE//-/_}"
fi

# Strip inherited CARGO_TARGET_DIR unless RAVIA_CARGO_TARGET_DIR is explicitly set.
if [ -n "${RAVIA_CARGO_TARGET_DIR:-}" ]; then
  export CARGO_TARGET_DIR="${RAVIA_CARGO_TARGET_DIR}"
else
  unset CARGO_TARGET_DIR
fi

# Resolve workspace target_directory and exact Cargo package_id cleanly via cargo metadata.
METADATA_ENV="$(python3 -c '
import json, shlex, subprocess, sys
manifest, pkg = sys.argv[1], sys.argv[2]
out = subprocess.check_output(
    ["cargo", "metadata", "--format-version", "1", "--no-deps", "--manifest-path", manifest],
    text=True,
)
meta = json.loads(out)
pkg_id = ""
for p in meta.get("packages", []):
    if p.get("name") == pkg:
        pkg_id = p.get("id", "")
        break
if not pkg_id:
    sys.stderr.write(f"error: package {pkg!r} not found in cargo metadata for {manifest}\n")
    sys.exit(1)
target_dir = meta["target_directory"]
print(f"TARGET_DIR={shlex.quote(target_dir)}")
print(f"TARGET_PKG_ID={shlex.quote(pkg_id)}")
' "${MANIFEST}" "${PACKAGE}")"
eval "${METADATA_ENV}"

PROFILE_LOWER="$(printf '%s' "${PROFILE}" | tr '[:upper:]' '[:lower:]')"
CARGO_FLAGS=(--manifest-path "${MANIFEST}" -p "${PACKAGE}" --lib)
if [ "${PROFILE_LOWER}" = "release" ]; then
  CARGO_FLAGS+=(--release)
fi

TRIPLE=""
NDK_LLVM_BIN=""
CALLER_RUSTFLAGS="${RUSTFLAGS:-}"

detect_ndk_llvm_bin() {
  local ndk_dir="${ANDROID_NDK_HOME:-${ANDROID_NDK_ROOT:-}}"
  if [ -z "${ndk_dir}" ]; then
    local sdk_root="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
    if [ -z "${sdk_root}" ] && [ -d "${HOME}/Library/Android/sdk" ]; then
      sdk_root="${HOME}/Library/Android/sdk"
    fi
    if [ -n "${sdk_root}" ] && [ -d "${sdk_root}/ndk" ]; then
      ndk_dir="$(find "${sdk_root}/ndk" -mindepth 1 -maxdepth 1 -type d | sort -V | tail -n 1)"
    fi
  fi
  if [ -z "${ndk_dir}" ] || [ ! -d "${ndk_dir}" ]; then
    echo "error: Android NDK not found. Set ANDROID_NDK_HOME or install NDK under \$ANDROID_HOME/ndk/." >&2
    exit 1
  fi

  local prebuilt_root="${ndk_dir}/toolchains/llvm/prebuilt"
  local host_tag=""
  case "$(uname -s)" in
    Darwin)
      if [ -d "${prebuilt_root}/darwin-arm64/bin" ]; then
        host_tag="darwin-arm64"
      elif [ -d "${prebuilt_root}/darwin-x86_64/bin" ]; then
        host_tag="darwin-x86_64"
      fi
      ;;
    Linux)
      if [ -d "${prebuilt_root}/linux-x86_64/bin" ]; then
        host_tag="linux-x86_64"
      fi
      ;;
  esac
  if [ -z "${host_tag}" ]; then
    echo "error: could not locate LLVM prebuilt toolchain under ${prebuilt_root}" >&2
    exit 1
  fi
  echo "${prebuilt_root}/${host_tag}/bin"
}

ensure_rust_target() {
  local triple="$1"
  if ! rustup target list --installed | grep -qx "${triple}"; then
    echo "error: Rust target '${triple}' is not installed. Run: rustup target add ${triple}" >&2
    exit 1
  fi
}

case "${TARGET_OS}" in
  desktop)
    TRIPLE=""
    ;;
  ios)
    if [ "${RID}" = "ios-arm64" ]; then
      TRIPLE="aarch64-apple-ios"
    else
      TRIPLE="aarch64-apple-ios-sim"
    fi
    ensure_rust_target "${TRIPLE}"
    export IPHONEOS_DEPLOYMENT_TARGET="${IPHONEOS_DEPLOYMENT_TARGET:-16.0}"
    CARGO_FLAGS+=(--target "${TRIPLE}")
    ;;
  android)
    TRIPLE="aarch64-linux-android"
    ensure_rust_target "${TRIPLE}"
    NDK_LLVM_BIN="$(detect_ndk_llvm_bin)"
    CLANG_BIN="${NDK_LLVM_BIN}/aarch64-linux-android${ANDROID_API}-clang"
    CLANGXX_BIN="${NDK_LLVM_BIN}/aarch64-linux-android${ANDROID_API}-clang++"
    if [ ! -x "${CLANG_BIN}" ]; then
      echo "error: NDK clang wrapper not found: ${CLANG_BIN}" >&2
      exit 1
    fi
    export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER="${CLANG_BIN}"
    export CC_aarch64_linux_android="${CLANG_BIN}"
    export CXX_aarch64_linux_android="${CLANGXX_BIN}"
    export AR_aarch64_linux_android="${NDK_LLVM_BIN}/llvm-ar"
    export RANLIB_aarch64_linux_android="${NDK_LLVM_BIN}/llvm-ranlib"

    ANDROID_EXTRA_FLAGS="-C link-arg=-Wl,-soname,lib${LIB_NAME}.so -C link-arg=-Wl,-z,max-page-size=16384"
    MERGED_FLAGS="${CARGO_TARGET_AARCH64_LINUX_ANDROID_RUSTFLAGS:-}"
    if [ -n "${CALLER_RUSTFLAGS}" ]; then
      MERGED_FLAGS="${CALLER_RUSTFLAGS} ${MERGED_FLAGS}"
    fi
    unset RUSTFLAGS
    export CARGO_TARGET_AARCH64_LINUX_ANDROID_RUSTFLAGS="${MERGED_FLAGS} ${ANDROID_EXTRA_FLAGS}"
    CARGO_FLAGS+=(--target "${TRIPLE}")
    ;;
  *)
    echo "error: unsupported --target-os '${TARGET_OS}' (expected desktop, ios, or android)" >&2
    exit 2
    ;;
esac

if [ -n "${EXTRA_ARGS}" ]; then
  while IFS= read -r -d '' extra_arg; do
    CARGO_FLAGS+=("${extra_arg}")
  done < <(python3 -c 'import shlex, sys; sys.stdout.write("\0".join(shlex.split(sys.argv[1])) + ("\0" if shlex.split(sys.argv[1]) else ""))' "${EXTRA_ARGS}")
fi

JSON_TMP="$(mktemp "${TMPDIR:-/tmp}/ravia-cargo-json-XXXXXX")"
trap 'rm -f "${JSON_TMP}"' EXIT

cargo build "${CARGO_FLAGS[@]}" --message-format=json-render-diagnostics > "${JSON_TMP}"

PARSED_ENV="$(python3 -c '
import json, shlex, sys
target_pkg_id = sys.argv[1]
json_path = sys.argv[2]
cdylib = ""
staticlib = ""
out_dir = ""
with open(json_path, "r", encoding="utf-8") as fh:
    for line in fh:
        line = line.strip()
        if not line.startswith("{"):
            continue
        msg = json.loads(line)
        if msg.get("package_id") != target_pkg_id:
            continue
        reason = msg.get("reason")
        if reason == "build-script-executed":
            out_dir = msg.get("out_dir", "") or out_dir
        elif reason == "compiler-artifact":
            target = msg.get("target", {})
            kinds = target.get("kind", [])
            if not any(k in ("cdylib", "staticlib", "lib") for k in kinds):
                continue
            for fn in msg.get("filenames", []):
                if fn.endswith((".dylib", ".so", ".dll")):
                    cdylib = fn
                elif fn.endswith((".a", ".lib")):
                    staticlib = fn
print(f"CDYLIB={shlex.quote(cdylib)}")
print(f"STATICLIB={shlex.quote(staticlib)}")
print(f"OUT_DIR={shlex.quote(out_dir)}")
' "${TARGET_PKG_ID}" "${JSON_TMP}")"

eval "${PARSED_ENV}"

# Fallback resolution if artifact was cached or custom crate-type omitted one output.
ARTIFACT_DIR="${TARGET_DIR}"
if [ -n "${TRIPLE}" ]; then
  ARTIFACT_DIR="${ARTIFACT_DIR}/${TRIPLE}"
fi
ARTIFACT_DIR="${ARTIFACT_DIR}/${PROFILE_LOWER}"

if [ -z "${CDYLIB}" ]; then
  case "${TARGET_OS}" in
    desktop)
      case "$(uname -s)" in
        Darwin) candidate="${ARTIFACT_DIR}/lib${LIB_NAME}.dylib" ;;
        Linux) candidate="${ARTIFACT_DIR}/lib${LIB_NAME}.so" ;;
        *) candidate="${ARTIFACT_DIR}/${LIB_NAME}.dll" ;;
      esac
      ;;
    ios) candidate="${ARTIFACT_DIR}/lib${LIB_NAME}.dylib" ;;
    android) candidate="${ARTIFACT_DIR}/lib${LIB_NAME}.so" ;;
  esac
  if [ -f "${candidate}" ]; then
    CDYLIB="${candidate}"
  fi
fi

if [ -z "${STATICLIB}" ]; then
  if [ -f "${ARTIFACT_DIR}/lib${LIB_NAME}.a" ]; then
    STATICLIB="${ARTIFACT_DIR}/lib${LIB_NAME}.a"
  elif [ -f "${ARTIFACT_DIR}/${LIB_NAME}.lib" ]; then
    STATICLIB="${ARTIFACT_DIR}/${LIB_NAME}.lib"
  fi
fi

# Stage into project-private paths without mutating Cargo's shared target/ artifacts in-place.
# Normalizes macOS @rpath install_name and ad-hoc signs the private staged copy only when source changed.
if [ -n "${STAGE_CDYLIB}" ]; then
  if [ -z "${CDYLIB}" ] || [ ! -f "${CDYLIB}" ]; then
    echo "error: expected cdylib artifact for package '${PACKAGE}' was not produced (verify crate-type includes 'cdylib')" >&2
    exit 1
  fi
  mkdir -p "$(dirname "${STAGE_CDYLIB}")"
  src_sig="$(cksum "${CDYLIB}" | awk '{print $1 ":" $2}')"
  sig_file="${STAGE_CDYLIB}.src.sig"
  prev_sig=""
  if [ -f "${sig_file}" ]; then
    prev_sig="$(cat "${sig_file}")"
  fi
  if [ ! -f "${STAGE_CDYLIB}" ] || [ "${src_sig}" != "${prev_sig}" ]; then
    tmp_stage="${STAGE_CDYLIB}.tmp.$$"
    cp "${CDYLIB}" "${tmp_stage}"
    if [ "${TARGET_OS}" = "desktop" ] && [ "$(uname -s)" = "Darwin" ]; then
      install_name_tool -id "@rpath/lib${LIB_NAME}.dylib" "${tmp_stage}"
      codesign --force --sign - "${tmp_stage}" >/dev/null
    fi
    mv -f "${tmp_stage}" "${STAGE_CDYLIB}"
    printf '%s\n' "${src_sig}" > "${sig_file}"
  fi
fi

if [ -n "${STAGE_STATICLIB}" ]; then
  if [ -z "${STATICLIB}" ] || [ ! -f "${STATICLIB}" ]; then
    echo "error: expected staticlib artifact for package '${PACKAGE}' was not produced (verify crate-type includes 'staticlib')" >&2
    exit 1
  fi
  mkdir -p "$(dirname "${STAGE_STATICLIB}")"
  if [ ! -f "${STAGE_STATICLIB}" ] || ! cmp -s "${STATICLIB}" "${STAGE_STATICLIB}"; then
    tmp_stage="${STAGE_STATICLIB}.tmp.$$"
    cp "${STATICLIB}" "${tmp_stage}"
    mv -f "${tmp_stage}" "${STAGE_STATICLIB}"
  fi
fi

if [ -n "${META_OUT}" ]; then
  mkdir -p "$(dirname "${META_OUT}")"
  {
    printf 'TARGET_DIR=%q\n' "${TARGET_DIR}"
    printf 'CDYLIB=%q\n' "${CDYLIB}"
    printf 'STATICLIB=%q\n' "${STATICLIB}"
    printf 'OUT_DIR=%q\n' "${OUT_DIR}"
    printf 'TRIPLE=%q\n' "${TRIPLE}"
    printf 'NDK_LLVM_BIN=%q\n' "${NDK_LLVM_BIN}"
  } > "${META_OUT}"
fi
