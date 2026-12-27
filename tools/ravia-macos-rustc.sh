#!/bin/bash
# Make installs this Cargo RUSTC_WRAPPER only on Darwin. Xcode 27 can link
# proc macros with a misaligned string pool that dyld rejects (rustc E0463).
set -eu

# Cargo reads config from the invocation directory, its ancestors and Cargo home.
# Defer to the user's setup for wrappers or config includes we cannot inspect.
if [[ "$#" == 1 && "$1" == --check-config ]]; then
  check_config() {
    local config
    for config in "$1/config" "$1/config.toml"; do
      if [[ -f "$config" ]] && { [[ ! -r "$config" ]] || grep -Eq 'rustc-wrapper|RUSTC_WRAPPER|include' "$config"; }; then
        exit 0
      fi
    done
  }
  check_config "${CARGO_HOME:-$HOME/.cargo}"
  dir="$PWD"
  while true; do
    check_config "$dir/.cargo"
    [[ "$dir" == / ]] && break
    dir="${dir%/*}"
    dir="${dir:-/}"
  done
  echo default
  exit 0
fi

case " $* " in
  *" --crate-type proc-macro "*) ;;
  *) exec "$@" ;;
esac

# Finish the host dylib before Cargo can schedule a dependent crate. Do not
# scan the deps directory, where other compiler jobs may still be linking.
"$@"
dir='' crate='' suffix=''
while [[ $# -ge 2 ]]; do
  case "$1" in
    --out-dir) dir="$2" ;;
    --crate-name) crate="$2" ;;
    -C) if [[ "$2" == extra-filename=* ]]; then suffix="${2#extra-filename=}"; fi ;;
  esac
  shift
done

if [[ -n "$dir" && -n "$crate" && -n "$suffix" ]]; then
  dylib="$dir/lib$crate$suffix.dylib"
  if [[ -f "$dylib" ]]; then
    exec "${0%/*}/ravia-cargo-build.sh" --fix-macos-dylib "$dylib"
  fi
fi
