#!/usr/bin/env python3
"""Private consumer group completeness checks (Condition 7 / Auditor Minor 3).

Extracted from `boundaries.py` ahead of DX3 W5 so each validation module stays well below the
1,000-line ceiling while `boundaries.py` preserves its existing re-exported API.
"""

from pathlib import Path
import re
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import choice
import graph
import planner

# The runtime route runs all that Ravia.Tests had before DX3 W2, and Ravia.Controls.Tests. The other consumer classes in
# Ravia.Three.Tests, Ravia.Web.Tests, Ravia.Integration.Tests, Ravia.Host.MacOS.Tests,
# Ravia.Sqlite.Tests, Ravia.Maps.Tests, and Ravia.MapLibre.Tests remain deferred to full CI.
PRIVATE_CONSUMER_LEFT_TO_INTEGRATION = {
    "src/Ravia/**": "Every suite uses the runtime, so private runtime affected runs do not replace full CI",
}
PRIVATE_CONSUMER_NAMES_ONLY = frozenset({"test.compiler", "test.language-server"})
PRIVATE_CONSUMER_OTHER_MEANING = frozenset({"test.three MixerTests"})  # An animation clip named "Switch".
_CS_TYPE = re.compile(r"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(\w+)")
_CS_WORD = re.compile(r"(?<![\w./])[A-Za-z_]\w*")


def _filter_term_matches_class(term, class_name):
    """True when one dotnet --filter term explicitly matches `class_name` (rejects empty/non-~ wildcards)."""
    if "~" in term:
        key, _, value = term.partition("~")
        if key != "FullyQualifiedName" or not value:
            return False
        token = value.split(".")[0]
        return bool(token) and token in class_name
    if "=" in term:
        key, _, value = term.partition("=")
        if key != "FullyQualifiedName" or not value:
            return False
        return value == class_name or value.endswith("." + class_name)
    return False


class PrivateConsumerIndex:
    """Scans C# source and test files once to verify private routes account for every consumer class."""

    def __init__(self, tree):
        self.tree = tree
        self.words, self.named, self.types, self.helpers, self.texts = {}, {}, {}, {}, {}
        files = sorted(
            path for path in tree.files if path.startswith(("src/", "tests/")) and path.endswith(".cs")
        )
        for path, raw in tree.read(files).items():
            full = raw.decode("utf-8-sig")
            if path.startswith("src/"):
                self.texts[path] = full
            text = re.sub(r"//.*", "", full)
            self.types[path] = set(_CS_TYPE.findall(text))
            if path.startswith("tests/"):
                self.words[path] = set(_CS_WORD.findall(text))
                self.named[path] = choice.test_classes(text) or []
                types = [*_CS_TYPE.finditer(text)]
                for one, end in zip(types, [*(other.start() for other in types[1:]), len(text)]):
                    if one[1] not in self.named[path] and "private" not in text[text.rfind("\n", 0, one.start()):one.start()]:
                        self.helpers.setdefault(one[1], []).append((path, set(_CS_WORD.findall(text[one.end():end]))))

    def users(self, path, suite, manifest):
        """Test classes of `suite` that name a type declared in `path` (directly or via one helper)."""
        home = manifest["checks"][suite]["projects"][0].rpartition("/")[0] + "/"
        files = [file for file in self.words if file.startswith((home, "tests/Shared/"))]
        tests = {name for file in files for name in self.named[file]}
        src_types = self.types.get(path, set())
        if not src_types:
            return set()
        helpers = {
            name for name, places in self.helpers.items()
            if len(places) == 1 and places[0][0] in files and places[0][1] & src_types
        }
        found = set()
        for file in files:
            if self.words[file] & src_types:
                helper = self.types[file] - tests
                found.update(self.named[file] or [
                    name for other in files if self.words[other] & helper for name in self.named[other]
                ])
            elif self.words[file] & helpers:
                found.update(self.named[file])
        return found

    def missed(self, path, manifest, g):
        """Set of '<suite> <TestClass>' consumers missed by a private edit of `path`."""
        text = self.texts[path]
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="boundaries-check", source="fixture")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        snap.add(path, "unstaged: modified")
        plan = planner.compose(snap, g, g, manifest, file_diffs={path: (text, text + "\n// Disposable edit.\n")})
        if plan["edit_classifications"].get(path, {}).get("scope") != "private":
            return set()
        ran = {item["check"]: item["filter"] for item in plan["checks"]}
        owner = g.owner(path)
        if owner is None:
            return set()
        reached = g.impact({owner: (path, planner.Edge("owns", ""))}, {})
        return {
            f"{suite} {name}"
            for suite, item in manifest["checks"].items()
            if item["suite"] and suite not in PRIVATE_CONSUMER_NAMES_ONLY and set(item["projects"]) & reached.keys()
            for name in self.users(path, suite, manifest)
            if suite not in ran or (ran[suite] and not any(
                _filter_term_matches_class(term, name) for term in ran[suite].split("|")
            ))
        } - PRIVATE_CONSUMER_OTHER_MEANING

    def private_cs_routes(self, manifest):
        """All C# files with a narrow private route in `manifest`."""
        for module in manifest["modules"]:
            for path in sorted(self.tree.files) if module["private_checks"] else ():
                if path.endswith(".cs") and path in self.texts \
                        and any(graph.matches(glob, path) for glob in module["private_inputs"]) \
                        and not any(graph.matches(glob, path) for glob in module["contract_inputs"]):
                    yield path


def check_private_consumers(manifest, tree, g, index=None):
    """Enforce that every private C# route accounts for all downstream consumer test classes (Condition 7)."""
    index = PrivateConsumerIndex(tree) if index is None else index
    problems = []
    checked = 0
    for path in index.private_cs_routes(manifest):
        if any(graph.matches(glob, path) for glob in PRIVATE_CONSUMER_LEFT_TO_INTEGRATION):
            continue
        checked += 1
        missed = sorted(index.missed(path, manifest, g))
        if missed:
            problems.append(
                f"Private route for {path} misses consumer test class(es): {', '.join(missed)}"
            )
    return problems, checked
