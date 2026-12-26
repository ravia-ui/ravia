#!/usr/bin/env bash
# Verifies that phone apps are NativeAOT: no CoreCLR, no managed code, no trim or AOT warnings, crash symbols kept.
# Usage:
#   tools/aot-check-mobile.sh [--android | --ios]
#       Publishes the M10 and M2c samples for both phones (or one) and checks each package. The iPhone apps are not signed.
#   tools/aot-check-mobile.sh --verify-apk <file.apk|file.aab> --app <AssemblyName> [--symbols <lib<App>.dbg.so> [--source <file.cs>]]
#   tools/aot-check-mobile.sh --verify-app <Name.app> [--symbols <Name.app.dSYM> [--source <file.cs>]]
#       Checks one finished package. --source names a source file of the app: the symbols must have lines for it, not only for .NET.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

usage() {
  echo "error: $1" >&2
  echo "usage: $0 [--android | --ios] | --verify-apk <file> --app <name> [--symbols <file> [--source <file.cs>]] | --verify-app <dir> [--symbols <dSYM> [--source <file.cs>]]" >&2
  exit 2
}

# verify <android|ios> <package> <assembly name, android only> <symbols or empty> <source file or empty>
verify() {
  python3 -I - "$@" <<'PY'
import plistlib, re, struct, subprocess, sys, zipfile
from pathlib import Path

kind, package, app, symbols, source = sys.argv[1], Path(sys.argv[2]), *sys.argv[3:6]
CORECLR = {"libcoreclr.so", "libclrjit.so", "libassembly-store.so", "libmonosgen-2.0.so"}


def fail(text):
    sys.exit(f"FAIL {package.name}: {text}")


def elf_sections(data, name):
    """Returns the sections of a 64-bit little-endian ELF file as {name: content}."""
    if data[:6] != b"\x7fELF\x02\x01":
        fail(f"{name} is not a 64-bit ELF file")
    table, = struct.unpack_from("<Q", data, 40)
    entry_size, count, names = struct.unpack_from("<HHH", data, 58)
    entries = []
    for index in range(count):
        at = table + index * entry_size
        label, kind = struct.unpack_from("<II", data, at)
        offset, size = struct.unpack_from("<QQ", data, at + 24)
        entries.append((label, b"" if kind == 8 else data[offset:offset + size]))  # 8: no content in the file
    labels = entries[names][1]
    return {labels[label:labels.index(b"\0", label)].decode(): content for label, content in entries}


def elf_build_id(sections, name):
    note = sections.get(".note.gnu.build-id", b"")
    if len(note) <= 16:
        fail(f"{name} has no build ID")
    return note[16:]


def names_source(data):
    """True if the debug information names the app's source file or, when none is asked for, any C# file."""
    return re.search((rb"(?<![\w.-])" + re.escape(source.encode()) if source else rb"\w\.cs") + rb"\0", data)


def uuids(path):
    output = subprocess.run(["xcrun", "dwarfdump", "--uuid", path], capture_output=True, text=True).stdout
    return set(re.findall(r"UUID: ([0-9A-F-]{36})", output))


if not package.exists():
    fail(f"{package} does not exist")
if symbols and not Path(symbols).exists():
    fail(f"crash symbols {symbols} do not exist")

if kind == "android":
    with zipfile.ZipFile(package) as archive:
        names = archive.namelist()
        dirty = [n for n in names if n.rsplit("/", 1)[-1] in CORECLR or n.lower().endswith(".dll")]
        if dirty:
            fail("not NativeAOT, contains " + ", ".join(dirty[:5]))
        folders = sorted({n.rsplit("/", 1)[0] for n in names if re.search(r"(^|/)lib/[^/]+/[^/]+\.so$", n)})
        if not folders:
            fail("contains no native library")
        for folder in folders:
            for library in (f"lib{app}.so", "libravia_native.so"):
                if f"{folder}/{library}" not in names:
                    fail(f"{folder}/{library} is missing")
        if symbols:
            shipped = [f for f in folders if f.endswith("/arm64-v8a")]
            if not shipped:
                fail("contains no arm64-v8a library")
            library = f"{shipped[0]}/lib{app}.so"
            debug = elf_sections(Path(symbols).read_bytes(), symbols)
            if elf_build_id(elf_sections(archive.read(library), library), library) != elf_build_id(debug, symbols):
                fail(f"crash symbols {symbols} do not belong to {library}")
            # The runtime's own C++ code always has line tables, so look for a C# source file.
            lines = debug.get(".debug_line", b"") + debug.get(".debug_line_str", b"")
            if not debug.get(".debug_info") or not names_source(lines):
                fail(f"crash symbols {symbols} contain no source lines of {source or 'any C# file'}")
else:
    dirty = [str(p.relative_to(package)) for p in package.rglob("*")
             if p.name.lower().endswith((".dll", ".r2r.framework")) or p.name == "libcoreclr.framework"]
    if dirty:
        fail("not NativeAOT, contains " + ", ".join(sorted(dirty)[:5]))
    executable = package / plistlib.loads((package / "Info.plist").read_bytes())["CFBundleExecutable"]
    if not executable.is_file():
        fail(f"{executable.name} is missing")
    if symbols:
        shipped = uuids(executable)
        if not shipped or shipped != uuids(symbols):
            fail(f"crash symbols {symbols} do not belong to {executable.name}")
        # NativeAOT links the engine directly and may export none of it, so look in the symbols.
        files = list(Path(symbols).glob("Contents/Resources/DWARF/*"))
        # Rust's standard library has line tables of its own, so look for a C# source file.
        if not any(names_source(f.read_bytes()) for f in files):
            fail(f"crash symbols {symbols} contain no source lines of {source or 'any C# file'}")
        table = "".join(subprocess.run(["xcrun", "nm", f], capture_output=True, text=True).stdout for f in files)
        if not re.search(r" [Tt] _ravia_context_create$", table, re.MULTILINE):
            fail("the engine is missing: no _ravia_context_create in the crash symbols")

print(f"PASS {package.name}: NativeAOT" + (f", crash symbols with source lines of {source or 'C# code'}" if symbols else ""))
PY
}

# publish <csproj> <arguments...>: publishes from clean output and fails on every trim or AOT warning.
publish() {
  local project="$1" dir log
  shift
  dir="$(dirname "${project}")"
  # Switching between CoreCLR and NativeAOT leaves a mix in obj that breaks the app.
  rm -rf "${dir:?}/bin/Release" "${dir:?}/obj/Release"
  log="${LOG_DIR}/$(basename "${project}" .csproj).log"
  echo "=== $(basename "${project}" .csproj): dotnet publish $* ==="
  if ! dotnet publish "${project}" -c Release -p:TrimmerSingleWarn=false "$@" > "${log}" 2>&1; then
    tail -40 "${log}"
    echo "FAIL $(basename "${project}" .csproj): publish failed" >&2
    exit 1
  fi
  if grep -aE "\bIL[23][0-9]{3}\b" "${log}"; then
    echo "FAIL $(basename "${project}" .csproj): trim or AOT warnings" >&2
    exit 1
  fi
}

check_android() {
  local name="$1" dir="${REPO_ROOT}/samples/$1" packages
  # No -r: the projects themselves must limit the package to the ABI that has an engine.
  publish "${dir}/${name}.csproj" -p:RaviaBuildAndroidNativeRust=true
  packages="$(find "${dir}/bin/Release/net11.0-android/publish" -name '*-Signed.apk' -o -name '*-Signed.aab')"
  [ -n "${packages}" ] || { echo "FAIL ${name}: no package was produced" >&2; exit 1; }
  while IFS= read -r package; do
    verify android "${package}" "${name}" "${dir}/bin/Release/net11.0-android/android-arm64/native/lib${name}.dbg.so" MainActivity.cs
  done <<< "${packages}"
}

check_ios() {
  local name="$1" dir="${REPO_ROOT}/samples/$1" out
  publish "${dir}/${name}.csproj" -r ios-arm64 -p:EnableCodeSigning=false -p:_RequireCodeSigning=false -p:BuildIpa=false
  out="${dir}/bin/Release/net11.0-ios/ios-arm64"
  verify ios "${out}/${name}.app" "" "${out}/${name}.app.dSYM" AppDelegate.cs
}

RUN_ANDROID=1 RUN_IOS=1 KIND="" PACKAGE="" APP="" SYMBOLS="" SOURCE=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --android) RUN_IOS=0; shift ;;
    --ios) RUN_ANDROID=0; shift ;;
    --verify-apk | --verify-app | --app | --symbols | --source)
      [ -n "${2:-}" ] || usage "$1 needs a value"
      case "$1" in
        --verify-apk) KIND=android PACKAGE="$2" ;;
        --verify-app) KIND=ios PACKAGE="$2" ;;
        --app) APP="$2" ;;
        --symbols) SYMBOLS="$2" ;;
        --source) SOURCE="$2" ;;
      esac
      shift 2 ;;
    *) usage "unknown argument '$1'" ;;
  esac
done

if [ -n "${KIND}" ]; then
  [ "${KIND}" = ios ] || [ -n "${APP}" ] || usage "--verify-apk needs --app <AssemblyName>"
  [ -z "${SOURCE}" ] || [ -n "${SYMBOLS}" ] || usage "--source needs --symbols"
  verify "${KIND}" "${PACKAGE}" "${APP}" "${SYMBOLS}" "${SOURCE}"
  exit 0
fi
[ "$((RUN_ANDROID + RUN_IOS))" -gt 0 ] || usage "--android and --ios exclude each other"
[ "${RUN_IOS}" -eq 0 ] || [ "$(uname -s)" = "Darwin" ] || usage "iPhone apps can only be built on a Mac; use --android"

LOG_DIR="$(mktemp -d "${TMPDIR:-/tmp}/ravia-aot-mobile.XXXXXX")"
trap 'rm -rf "${LOG_DIR:?}"' EXIT
if [ "${RUN_ANDROID}" -eq 1 ]; then
  check_android Ravia.Samples.M10.Android
  check_android Ravia.Samples.M2c.Android
fi
if [ "${RUN_IOS}" -eq 1 ]; then
  check_ios Ravia.Samples.M10.iOS
  check_ios Ravia.Samples.M2c.iOS
fi
