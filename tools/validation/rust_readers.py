"""Finds files outside a crate that its Rust and C sources, build scripts and Cargo.toml read by path.

Reads text only. A path may be one literal, or pieces that `concat!`, `join` or `push` put together. A string that is
the name of a managed project, or has it as a folder, is reported even when no path can be read, because the path may
be known only at run time. This includes labels such as `log("Ravia.A")`, so write those differently. Text with spaces
that is no existing path counts as a message.

Not found:
- paths from environment variables, from `.cargo/config.toml` or from any other file than those above
- paths in files that `include!` reads when they have another extension than SOURCES
- names with escaped letters, such as `"\\x74ests"`, or made of pieces, such as `concat!("Ravia.", "A")`
- a search below a whole top folder, except `join("tests")` and `join("samples")` in a crate without such a folder
"""

from collections import defaultdict
import os
from pathlib import Path
import posixpath
import re
import tomllib

import graph

# Managed projects, apps and suites. A crate may read other crates and neutral data below assets/.
MANAGED = ("samples/", "src/", "tests/")
MANIFEST_DIR = "CARGO_MANIFEST_DIR"
SOURCES = {".rs", ".c", ".cc", ".cpp", ".h", ".hpp", ".m", ".mm"}
LONGEST_PATH = 8  # Pieces of one path that are tried together.
TOKEN = re.compile(r'//[^\n]*|/\*|(?<!\w)[bc]?r(?P<hashes>#*)"(?P<raw>.*?)"(?P=hashes)'
                   r'|"(?P<text>(?:\\.|[^"\\])*)"|\'(?:\\[^\n\']{1,9}|\\\'|[^\\\'\n])\'', re.S)
CONTINUED_LINE = re.compile(r"\\\n\s*")
BLOCK_COMMENT = re.compile(r"/\*|\*/")
SOURCE_RELATIVE = re.compile(r"(?:\binclude(?:_bytes|_str)?!\s*[(\[{]|#\[path\s*=|#\s*include)\s*\Z")
NEXT_PUSH = re.compile(r";\s*\w+\s*\.push\(")
PLACEHOLDER = re.compile(r"\{[^{}]*\}")
SPACE = re.compile(r"\s")
PATH_PARTS = {"..", "samples", "src", "tests"}
# A macro with one rule and one argument, up to the start of its body, and the end of a path that this argument names.
MACRO = re.compile(r"\bmacro_rules!\s*(?P<name>\w+)\s*[{(\[]\s*[(\[{]\s*\$(?P<argument>\w+)\s*:\s*\w+\s*,?\s*[)\]}]\s*=>\s*(?=[{(\[])")
NAMED_BY = re.compile(r"\s*,\s*\$(\w+)\s*,?\s*\)")
ONLY_STRING = r"!\s*[(\[{]\s*(\"+)\s*,?\s*[)\]}]"


class Literal(str):
    """The value of a string, with its place in the source."""
    start = end = 0
    joined = False  # It is the argument of `.join(`.


class Source:
    """`code` is the text with quotes in place of each string and spaces in place of comments, all at the same length."""

    def __init__(self, text, nested_comments):
        code, self.literals, at = [], [], 0
        while match := TOKEN.search(text, at):
            code.append(text[at:match.start()])
            at = match.end()
            if match[0] == "/*":
                depth = 1
                while depth and (edge := BLOCK_COMMENT.search(text, at)):
                    depth = depth - 1 if edge[0] == "*/" else depth + nested_comments
                    at = edge.end()
                at = at if depth == 0 else len(text)
            elif match["raw"] is not None or match["text"] is not None:
                value = Literal(match["raw"] if match["raw"] is not None
                                else CONTINUED_LINE.sub("", match["text"]).replace("\\\\", "/"))
                value.start, value.end = match.span()
                value.joined = text.endswith(".join(", 0, value.start)
                self.literals.append(value)
            code.append(("\"" if self.literals and self.literals[-1].end == at else " ") * (at - match.start()))
        self.code = "".join(code) + text[at:]

    def groups(self):
        """Literals of one expression, or of consecutive `push` calls, as (is relative to the source file, pieces)."""
        pieces, relative, at = [], False, 0
        for value in self.literals:
            code, at = self.code[at:value.start], value.end
            if pieces and re.search(r"[;{}]", NEXT_PUSH.sub("", code)):
                yield relative, pieces
                pieces = []
            if not pieces:
                relative = SOURCE_RELATIVE.search(code) is not None
            elif SOURCE_RELATIVE.search(code):
                yield relative, pieces
                pieces, relative = [], True
            pieces.append(value)
        if pieces:
            yield relative, pieces


def strings_in(value):
    if isinstance(value, str):
        yield value
    for child in value.values() if isinstance(value, dict) else value if isinstance(value, list) else ():
        yield from strings_in(child)


class Files:
    """Repository paths, found also when a literal differs in letter case, which only some systems accept."""

    def __init__(self, root, files):
        folders = {parent for path in files for parent in graph.parents(path)}
        self.files, self.known = files, {path.lower(): path for path in (*folders, *files)}
        self.projects = {path.split("/")[1].lower(): path for path in folders
                         if path.startswith(MANAGED) and path.count("/") == 1 and "." in path}
        # Links to files of managed projects. Git lists only the link, not what a linked folder holds.
        links = {path.lower(): link_target(root, root / path) for path in files if os.path.islink(root / path)}
        self.links = {path: target for path, target in links.items() if (target + "/").startswith(MANAGED)}

    def real(self, path):
        """The managed file behind a link, or the path itself."""
        for link in (path, *graph.parents(path)) if self.links else ():
            if link.lower() in self.links:
                return self.links[link.lower()] + path[len(link):]
        return path

    def find(self, path):
        return self.known.get(path.lower())

    def kind(self, path):
        return "file" if path in self.files else "directory" if self.find(path) else "missing"


def link_target(root, link):
    return os.path.relpath(link.resolve(), root.resolve()).replace(os.sep, "/")


def clean(text):
    """The path in a literal: without a `cargo:...=` prefix, and only the known part around a format placeholder."""
    head, *rest = PLACEHOLDER.split(text.replace("\\", "/").rsplit("=", 1)[-1])
    if rest:
        head = head.rpartition("/")[0] if head.strip("/") else rest[0]
    return head.strip("/")


def resolve(text, reader, crate, base, files):
    """(target, problem) of one path, or None when it stays inside the crate or names nothing known."""
    home = posixpath.dirname(crate)
    text = clean(text)
    if not text or "\n" in text:
        return None
    folders = {"source": [posixpath.dirname(reader)], "crate": [home]}.get(base, [posixpath.dirname(reader), home])
    wanted = list(dict.fromkeys(files.real(posixpath.normpath(posixpath.join(folder, text))) for folder in folders))
    found = [path for path in wanted if files.find(path)]
    if not found and base != "source" and text.lower().startswith(MANAGED):  # Below a root found with parent().
        wanted.append(files.real(posixpath.normpath(text)))
        found = [wanted[-1]] if files.find(wanted[-1]) else []
    outside = [path for path in found if not (path + "/").startswith(home + "/")]
    if len(found) > 1 and any(files.find(path).startswith(MANAGED) for path in outside):
        return files.find(outside[0]), f"is ambiguous: {' or '.join(found)}"
    if outside:
        target = files.find(outside[0])
        return target, None if target == outside[0] else "differs from the real path in letter case"
    if not found and not SPACE.search(text):  # A message may mention a path.
        gone = [path for path in wanted if path.startswith(MANAGED) and (".." in text or "/Ravia." in path)]
        if gone:
            return gone[0], "does not exist"
    return None


def read_group(relative, pieces, reader, crate, files):
    """(target, problem, path, last piece) of every path outside the crate that these pieces make."""
    base = "source" if relative else None
    at = 0
    while at < len(pieces):
        if pieces[at] == MANIFEST_DIR:
            base, at = "crate", at + 1
            continue
        hits, longest = None, min(len(pieces), at + LONGEST_PATH)
        named = {part.lower() for piece in pieces[at:longest] for part in re.split(r"[/\\]", piece)}
        if named & PATH_PARTS or named & files.projects.keys():
            for end in range(longest, at, -1):
                text = "/".join(piece.strip("/") for piece in pieces[at:end])
                hit = resolve(text, reader, crate, base, files)
                if hit and (end == at + 1 or (hit[0] + "/").startswith(MANAGED) and hit[1] != "does not exist"):
                    hits = (*hit, text, pieces[end - 1]), end
                    break
        if hits:
            yield hits[0]
            at = hits[1]
            continue
        own = files.projects.keys() & set(re.split(r"[/\\]", pieces[at].lower()))
        if own and not SPACE.search(pieces[at]):
            yield files.projects[min(own)], "is named, but its path is only known at run time", pieces[at], pieces[at]
        elif pieces[at] in ("samples", "tests") and pieces[at].joined \
                and not files.find(posixpath.join(posixpath.dirname(crate), pieces[at])):
            yield str(pieces[at]), None, pieces[at], pieces[at]  # A search below it reads managed files.
        at += 1


def scan(root, g):
    """One record per reader and target. `members`: the files of a folder that the reader names, and `*` for others."""
    root = Path(root)
    files, found, sources = Files(root, g.files), defaultdict(list), {}
    crates = {posixpath.dirname(node) for node in g.nodes if node.endswith("/Cargo.toml")}
    for path in sorted({path for folder in {"native", *crates} for path in (root / folder).glob("**/*")}):
        rel = path.relative_to(root).as_posix()
        if "/target/" in rel or path.suffix not in (*SOURCES, ".toml") and not path.is_symlink():
            continue
        crate = g.owner(rel)
        if crate is None or not crate.endswith("/Cargo.toml"):
            continue
        if path.is_symlink():
            target = link_target(root, path)
            if (target + "/").startswith(MANAGED):
                found[rel, crate, target].append((None, "symbolic link", None))
        elif path.is_dir():
            continue
        elif path.suffix in SOURCES:
            source = sources[rel] = Source(path.read_text(encoding="utf-8", errors="replace"), path.suffix == ".rs")
            for relative, pieces in source.groups():
                for target, *use in read_group(relative, pieces, rel, crate, files):
                    found[rel, crate, target].append(use)
        elif rel == crate:
            for text in strings_in(tomllib.loads(path.read_text(encoding="utf-8"))):
                for target, *use in read_group(True, [Literal(text)], rel, crate, files):
                    if (target + "/").startswith(MANAGED):  # The graph follows dependencies between crates.
                        found[rel, crate, target].append(use)
    return [{"reader": reader, "crate": crate, "target": target, "input_kind": files.kind(target),
             "members": sorted({name for *_, piece in uses for name in members(target, piece, sources.get(reader), sources, files)})
             if files.kind(target) == "directory" else [],
             "literals": sorted({text for _, text, _ in uses}),
             "problems": sorted({problem for problem, *_ in uses if problem})}
            for (reader, crate, target), uses in sorted(found.items())]


def members(folder, piece, source, sources, files):
    """The files that one use of a folder names. `*` stands for names that cannot be read.

    They can be read only when the folder and one argument of a macro form the path, and each use of the macro gives a
    string. Other files may use the macro too, unless they define their own.
    """
    macro = None
    if source is not None and not PLACEHOLDER.search(piece):
        macro = next((match for match in MACRO.finditer(source.code, 0, piece.start)
                      if holds(source.code, match.end(), piece.start)), None)
        named = NAMED_BY.match(source.code, piece.end)
    if not macro or not named or named[1] != macro["argument"]:
        return {"*"}
    found, use = set(), re.compile(rf"\b{macro['name']}\s*(?:{ONLY_STRING}|!)")
    for other in sources.values():
        if other is not source and re.search(rf"\bmacro_rules!\s*{macro['name']}\b", other.code):
            continue
        strings = {value.start: value.strip("/") for value in other.literals}
        found |= {strings.get(match.start(1)) for match in use.finditer(other.code)}
    return {name if name and f"{folder}/{name}" in files.files else "*" for name in found}


def holds(code, start, at):
    """Whether the brackets that open at `start` are still open at `at`."""
    depth = 0
    for match in re.finditer(r"[(\[{]|[)\]}]", code[start:at]):
        depth += 1 if match[0] in "([{" else -1
        if depth == 0:
            return False
    return depth > 0
