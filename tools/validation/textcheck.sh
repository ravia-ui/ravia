#!/usr/bin/env bash
# Text checks that a plan can name as one command.
#   textcheck.sh whitespace <base>   Whitespace errors since the base, also in files Git does not track yet
#   textcheck.sh syntax <file>...    Bash syntax of every file. `bash -n a b` reads only the first
set -euo pipefail

mode="$1"
shift
case "$mode" in
  whitespace)
    # `git diff` skips untracked files. Name them in a copy of the index, never in the real one.
    index="$(mktemp)"
    trap 'rm -f "$index" "$index.lock"' EXIT
    cp "$(git rev-parse --git-path index)" "$index"
    GIT_INDEX_FILE="$index" git add --intent-to-add -- .
    # A plan also counts source files that only this clone's own exclude list hides.
    git ls-files -z --others --exclude-per-directory=.gitignore -- \
      src native tools samples templates learn solutions assets doc tests |
      GIT_INDEX_FILE="$index" xargs -0 git add --intent-to-add --force --
    GIT_INDEX_FILE="$index" git diff --check "$1"
    ;;
  syntax)
    status=0
    for file in "$@"; do bash -n "$file" || status=1; done
    exit "$status"
    ;;
  *)
    echo "usage: $0 whitespace <base> | syntax <file>..." >&2
    exit 2
    ;;
esac
