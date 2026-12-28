#!/usr/bin/env bash
set -euo pipefail

# Unified multi-target Cargo builder for Ravia UI (ravia_native and <RaviaRustCrate> app crates).
# Supports osx-arm64 (host desktop), ios-arm64, iossimulator-arm64, and android-arm64 without cargo-ndk.

# Aligns 64-bit Mach-O LC_SYMTAB.stroff to an 8-byte boundary when Xcode 27 ld emits a 4-byte-aligned
# string table after an odd nindirectsyms count (which macOS 27 dyld rejects with
# "mis-aligned LINKEDIT string pool"). No-op when already 8-byte aligned.
align_macos_linkedit_stroff() {
  local dylib_path="$1"
  if [ "$(uname -s)" != "Darwin" ] || [ ! -f "${dylib_path}" ]; then
    return 0
  fi
  python3 - "${dylib_path}" <<'PY'
import os, struct, subprocess, sys

path = sys.argv[1]
with open(path, "rb") as fh:
    header = fh.read(32)
if len(header) < 32:
    sys.exit(0)
magic, cputype, _, _, ncmds, _, _, _ = struct.unpack_from("<IIIIIIII", header, 0)
if magic != 0xFEEDFACF:
    sys.exit(0)

def parse_cmds(buf):
    off = 32
    symtab_pos = None
    symtab = None
    linkedit_pos = None
    linkedit = None
    has_codesig = False
    other_end = 0
    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack_from("<II", buf, off)
        if cmd == 0x2:  # LC_SYMTAB
            symtab_pos = off
            symtab = struct.unpack_from("<IIII", buf, off + 8)
            symoff, nsyms, _, _ = symtab
            other_end = max(other_end, symoff + (nsyms * 16))
        elif cmd == 0xB:  # LC_DYSYMTAB
            indirectsymoff, nindirectsyms = struct.unpack_from("<II", buf, off + 56)
            if nindirectsyms > 0:
                other_end = max(other_end, indirectsymoff + (nindirectsyms * 4))
        elif cmd == 0x19:  # LC_SEGMENT_64
            segname = buf[off + 8:off + 24].rstrip(b"\0")
            if segname == b"__LINKEDIT":
                linkedit_pos = off
                linkedit = struct.unpack_from("<QQQQ", buf, off + 24)
        elif cmd == 0x1D:  # LC_CODE_SIGNATURE
            has_codesig = True
        elif cmd in (0x26, 0x29, 0x2B, 0x2E, 0x36, 0x80000033, 0x80000034):
            doff, dsize = struct.unpack_from("<II", buf, off + 8)
            if dsize > 0:
                other_end = max(other_end, doff + dsize)
        elif cmd in (0x22, 0x80000022):  # LC_DYLD_INFO(_ONLY)
            vals = struct.unpack_from("<IIIIIIIIII", buf, off + 8)
            for i in range(0, 10, 2):
                if vals[i + 1] > 0:
                    other_end = max(other_end, vals[i] + vals[i + 1])
        off += cmdsize
    return symtab_pos, symtab, linkedit_pos, linkedit, has_codesig, other_end

raw = open(path, "rb").read()
symtab_pos, symtab, linkedit_pos, linkedit, has_codesig, other_end = parse_cmds(raw)
if symtab is None or linkedit is None:
    sys.exit(0)
_, _, stroff, strsize = symtab
if stroff % 8 == 0:
    sys.exit(0)

if has_codesig:
    subprocess.run(["codesign", "--remove-signature", path], check=True)
    raw = open(path, "rb").read()
    magic, cputype, _, _, ncmds, _, _, _ = struct.unpack_from("<IIIIIIII", raw, 0)
    symtab_pos, symtab, linkedit_pos, linkedit, has_codesig, other_end = parse_cmds(raw)
    _, _, stroff, strsize = symtab
    if stroff % 8 == 0:
        subprocess.run(["codesign", "--force", "--sign", "-", path], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        sys.exit(0)

pad = (8 - (stroff % 8)) % 8
if other_end > stroff or stroff + strsize > len(raw):
    sys.stderr.write(f"error: unexpected Mach-O LINKEDIT layout in {path} (other_end={other_end}, stroff={stroff}, strsize={strsize}, len={len(raw)})\n")
    sys.exit(1)
trailing = raw[stroff + strsize:]
if any(b != 0 for b in trailing):
    sys.stderr.write(f"error: non-zero trailing data after LC_SYMTAB string pool in {path}\n")
    sys.exit(1)

buf = bytearray(raw)
buf[stroff:stroff] = b"\x00" * pad
struct.pack_into("<I", buf, symtab_pos + 16, stroff + pad)
vmaddr, vmsize, fileoff, filesize = linkedit
new_filesize = filesize + pad
page_size = 0x4000 if cputype == 0x0100000C else 0x1000
new_vmsize = max(vmsize, ((new_filesize + page_size - 1) // page_size) * page_size)
struct.pack_into("<QQQQ", buf, linkedit_pos + 24, vmaddr, new_vmsize, fileoff, new_filesize)

orig_mode = os.stat(path).st_mode & 0o7777
tmp_path = f"{path}.align.tmp.{os.getpid()}"
with open(tmp_path, "wb") as fh:
    fh.write(buf)
os.chmod(tmp_path, orig_mode)
os.replace(tmp_path, path)
subprocess.run(["codesign", "--force", "--sign", "-", path], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
print("FIXED")
PY
}

align_macos_deps_dir() {
  local target_root="$1"
  local fixed_count=0
  if [ "$(uname -s)" != "Darwin" ] || [ ! -d "${target_root}" ]; then
    echo "0"
    return 0
  fi
  local dylib out
  for profile_dir in "${target_root}/debug/deps" "${target_root}/release/deps"; do
    if [ ! -d "${profile_dir}" ]; then
      continue
    fi
    while IFS= read -r -d '' dylib; do
      out="$(align_macos_linkedit_stroff "${dylib}" || true)"
      if [ "${out}" = "FIXED" ]; then
        fixed_count=$((fixed_count + 1))
      fi
    done < <(find "${profile_dir}" -maxdepth 1 -type f -name '*.dylib' -print0)
  done
  echo "${fixed_count}"
}

if [ "${1:-}" = "--fix-macos-dylib" ]; then
  if [ -z "${2:-}" ]; then
    echo "Usage: $0 --fix-macos-dylib <path.dylib>" >&2
    exit 2
  fi
  align_macos_linkedit_stroff "$2" >/dev/null
  exit 0
fi

if [ "${1:-}" = "--fix-macos-deps" ]; then
  if [ -z "${2:-}" ]; then
    echo "Usage: $0 --fix-macos-deps <cargo-target-dir>" >&2
    exit 2
  fi
  align_macos_deps_dir "$2" >/dev/null
  exit 0
fi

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

# Points Cargo and the C and C++ code in its dependencies at the NDK compiler. Sets NDK_LLVM_BIN.
export_android_toolchain() {
  NDK_LLVM_BIN="$(detect_ndk_llvm_bin)"
  local clang="${NDK_LLVM_BIN}/aarch64-linux-android${ANDROID_API}-clang"
  if [ ! -x "${clang}" ]; then
    echo "error: NDK clang wrapper not found: ${clang}" >&2
    exit 1
  fi
  export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER="${clang}"
  export CC_aarch64_linux_android="${clang}"
  export CXX_aarch64_linux_android="${clang}++"
  export AR_aarch64_linux_android="${NDK_LLVM_BIN}/llvm-ar"
  export RANLIB_aarch64_linux_android="${NDK_LLVM_BIN}/llvm-ranlib"
}

ANDROID_API="28"
NDK_LLVM_BIN=""

# Runs any command, such as cargo check, with the compiler that the Android builds use.
if [ "${1:-}" = "--android-env" ]; then
  shift
  if [ $# -eq 0 ]; then
    echo "Usage: $0 --android-env <command> [args...]" >&2
    exit 2
  fi
  export_android_toolchain
  exec "$@"
fi

MANIFEST=""
PACKAGE=""
LIB_NAME=""
TARGET_OS="desktop"
RID=""
PROFILE="debug"
CRATE_TYPE="cdylib"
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
CALLER_RUSTFLAGS="${RUSTFLAGS:-}"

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
    if [ "$(uname -s)" = "Darwin" ]; then
      export MACOSX_DEPLOYMENT_TARGET="${MACOSX_DEPLOYMENT_TARGET:-13.0}"
    fi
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
    export_android_toolchain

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
ERR_TMP="$(mktemp "${TMPDIR:-/tmp}/ravia-cargo-err-XXXXXX")"
trap 'rm -f "${JSON_TMP}" "${ERR_TMP}"' EXIT

cargo_attempt=1
cargo_max_attempts=5
while true; do
  : > "${JSON_TMP}"
  : > "${ERR_TMP}"
  if cargo build "${CARGO_FLAGS[@]}" --message-format=json-render-diagnostics > "${JSON_TMP}" 2> "${ERR_TMP}"; then
    break
  fi
  if [ "$(uname -s)" = "Darwin" ] && [ "${cargo_attempt}" -lt "${cargo_max_attempts}" ] \
      && grep -qE "mis-aligned LINKEDIT|LC_SYMTAB|LINKEDIT string pool|E0463|can't find crate for|proc-macro" "${ERR_TMP}" "${JSON_TMP}" 2>/dev/null; then
    fixed_dylibs="$(align_macos_deps_dir "${TARGET_DIR}" || echo 0)"
    if [ "${fixed_dylibs}" -gt 0 ]; then
      echo "[ravia-cargo-build] Aligned ${fixed_dylibs} Xcode 27 misaligned Mach-O proc-macro dylib(s) in ${TARGET_DIR}/{debug,release}/deps; retrying cargo build (${cargo_attempt}/${cargo_max_attempts})..." >&2
      cargo_attempt=$((cargo_attempt + 1))
      continue
    fi
  fi
  cat "${ERR_TMP}" >&2
  exit 1
done
if [ -s "${ERR_TMP}" ]; then
  cat "${ERR_TMP}" >&2
fi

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
  src_sig="v2:$(cksum "${CDYLIB}" | awk '{print $1 ":" $2}')"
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
      align_macos_linkedit_stroff "${tmp_stage}" >/dev/null
      codesign --force --sign - "${tmp_stage}" >/dev/null
    fi
    mv -f "${tmp_stage}" "${STAGE_CDYLIB}"
    printf '%s\n' "${src_sig}" > "${sig_file}"
  fi
elif [ "${TARGET_OS}" = "desktop" ] && [ "$(uname -s)" = "Darwin" ] && [ -n "${CDYLIB}" ] && [ -f "${CDYLIB}" ]; then
  align_macos_linkedit_stroff "${CDYLIB}" >/dev/null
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
