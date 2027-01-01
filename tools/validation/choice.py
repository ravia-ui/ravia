"""Choose the few checks that `make quick` runs, and name every changed file they leave unchecked."""

import posixpath
import re

import results
from graph import matches
from surface import (  # noqa: F401 - re-exported for callers
    CS_MODIFIERS,
    CS_PREPROC_SURFACE,
    CS_SURFACE_ATTRS,
    CS_TYPE_KINDS,
    classify_csharp_edit,
    extract_csharp_surface,
    extract_rust_surface,
)

FORMATTING = ("fmt.", "text.")
# Everything else counts as code. A shell script has its own syntax check.
DOCUMENTS = (".md", ".mdx", ".txt", ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".ico", ".icns", ".sh")
CLASS = re.compile(r"^([ \t]*)((?:(?:public|internal|private|protected|sealed|abstract|static|partial|file|unsafe)"
                   r"\s+)*)class\s+(\w+)", re.M)
CASE = re.compile(r"^([ \t]*)\[(?:[^\]\n]*[\s,(])?\w*(?:Fact|Theory)\b", re.M)


def stem(node):
    return posixpath.basename(node).removesuffix(".csproj")


def label(item):
    return f"{item['check']} {item.get('subject') or ''}".strip()


def formats(item):
    return item["check"].startswith(FORMATTING)


def order(item):
    """Cheapest first: formatting, compilation, tests, then everything else."""
    if formats(item):
        return 0, 0, label(item)
    if item["check"].startswith(("build.", "rust.lint")):
        return 1, 0, label(item)
    if results.kind(item["command"]) != "exit code":
        return 2, len(item["builds"]), label(item)
    return 3, 0, label(item)


def is_code(path):
    return not (path.startswith("doc/") or path.lower().endswith(DOCUMENTS)
                or posixpath.basename(path) in ("LICENSE", "NOTICE", ".gitignore", ".gitattributes"))


def test_classes(text):
    """Classes that hold test cases, found by indentation, which formatting keeps reliable.

    None when they cannot be named, or when one is abstract and its cases run elsewhere.
    """
    classes = [(match.start(), len(match[1]), match[2], match[3]) for match in CLASS.finditer(text)]
    found = {}
    for case in CASE.finditer(text):
        around = [item for item in classes if item[0] < case.start() and item[1] < len(case[1])]
        if not around:
            return None
        found[around[-1][3]] = around[-1][2]
    if not found or any("abstract" in words for words in found.values()):
        return None
    return sorted(found)


def owner(path, nodes):
    """The deepest of these projects whose folder holds the file. A crate stands for its features."""
    inside = [node for node in nodes if "#" not in node and path.startswith(posixpath.dirname(node) + "/")]
    return max(inside, key=len, default=None)


class Choice:
    def __init__(self, plan, manifest, root):
        self.plan, self.manifest, self.root = plan, manifest, root
        self.catalog = manifest["checks"]
        self.items = plan["checks"]
        self.suites = {item["check"]: item for item in self.items if self.catalog[item["check"]]["suite"]}
        self.homes = {node: name for name in self.suites for node in self.catalog[name]["projects"]}
        self.direct = [item["node"] for item in plan["affected"] if len(item["path"]) == 2]
        self.paths = [item["path"] for item in plan["changed"]]
        self.modules = {item["path"]: item["module"] for item in plan["changed"] if item.get("module")}
        self.groups = {group["id"]: group for module in manifest["modules"] for group in module["test_groups"]}
        self.file_routes = [route for module in manifest["modules"] for route in module.get("file_routes", ())]
        self.chosen = {label(item): item for item in self.items if formats(item)}
        self.terms, self.whole, self.why, self.unchecked = {}, {}, [], []
        self.edited = set()  # Suites with changed cases of their own.

    def concerning(self, path):
        """Planned checks whose reasons name this file.

        A reason names one file for its whole module, so files without a project share theirs. The
        reason of a file that a project owns says only that this project is built.
        """
        named = {path, *(other for other, module in self.modules.items() if module == self.modules.get(path)
                         and owner(other, [*self.direct, *self.homes]) is None)}
        return [item for item in self.items
                if any(reason.split(" -> ", 1)[0].split(":", 1)[0].split(" ", 1)[0] in named
                       for reason in item["reasons"])]

    def compiled(self, node):
        return [item for item in self.items if node in item["builds"]]

    def closest(self, node):
        """The check that tests this project most directly.

        Ravia.Tests comes late, as it builds the most. For non-sample products, sample suites come after library
        suites, and a suite that builds and starts apps comes last.
        """
        runs = [item for item in self.items if results.kind(item["command"]) != "exit code"
                and node in [*item["builds"], *self.catalog[item["check"]]["projects"]]]
        preferred = self.manifest["quick_suites"].get(node)
        is_sample_node = node.startswith("samples/")
        return min(runs, default=None, key=lambda item: (
            item["check"] != preferred,
            stem(node) + ".Tests" not in map(stem, self.catalog[item["check"]]["projects"]),
            bool(self.catalog[item["check"]].get("fixture_cases")),
            not is_sample_node and any(
                p.startswith("tests/Ravia.Samples.") for p in self.catalog[item["check"]]["projects"]
            ),
            len(item["builds"]),
            item["check"]))

    def take(self, item, reason):
        """A complete suite, or the check as the plan has it."""
        if item["check"] in self.suites:
            self.whole.setdefault(item["check"], reason)
        else:
            self.chosen[label(item)] = item
            self.why.append(f"{label(item)}: {reason}")

    def run(self):
        products = {}
        for path in self.paths:
            home_node = owner(path, self.homes)
            home = self.homes.get(home_node) if home_node and not home_node.endswith("/Cargo.toml") else None
            node = owner(path, self.direct)
            if home:
                self.changed_test(path, home)
            elif node:
                products.setdefault(node, []).append(path)
            else:
                self.other(path)
        for node, paths in products.items():
            self.product(node, paths)
        for name, reason in self.whole.items():
            self.chosen[name] = self.suites[name]
            self.why.append(f"{name}: {reason}")
        for name in self.terms.keys() - self.whole.keys():
            self.chosen[name] = self.filtered(name)
        return self

    def filtered(self, name):
        template = self.catalog[name]["filtered_command"] or [*self.catalog[name]["command"], "FILTER={filter}"]
        text = "|".join(sorted(self.terms[name]))
        return {**self.suites[name], "command": [word.replace("{filter}", text) for word in template], "filter": text}

    def changed_test(self, path, home):
        file = self.root / path
        names = test_classes(file.read_text(encoding="utf-8", errors="replace")) \
            if path.endswith(".cs") and file.is_file() else None
        if names:
            self.edited.add(home)
            self.terms.setdefault(home, set()).update(f"FullyQualifiedName~{name}" for name in names)
            self.why.append(f"{home}: the cases in {path}")
        else:
            self.whole[home] = f"{path} has no test cases that can be named"

    def product(self, node, paths):
        classifications = self.plan.get("edit_classifications", {})
        by_check = {item["check"]: item for item in self.items}
        matched_routes = [
            route for route in self.file_routes
            if route.get("quick_checks")
            and any(matches(glob, p) for glob in route["inputs"] for p in paths)
        ]
        route_covered = set()
        for route in matched_routes:
            selected_route = False
            for ck in route["quick_checks"]:
                target = self.suites.get(ck) or by_check.get(ck)
                if target is not None:
                    self.take(target, f"file route {route['id']} quick check for {node}")
                    selected_route = True
            if selected_route:
                for p in paths:
                    if any(matches(glob, p) for glob in route["inputs"]):
                        route_covered.add(p)
        widened_paths = [p for p in paths if classifications.get(p, {}).get("scope") in ("public_surface", "contract")]
        if widened_paths:
            closest = self.closest(node)
            if closest is not None:
                self.take(closest, f"the closest tests to {node} (public surface or contract changed in {widened_paths[0]})")
                return
        remaining_paths = [p for p in paths if p not in route_covered]
        if not remaining_paths:
            return
        focus = [(name, case) for name, item in self.suites.items() for case in item["focus"]
                 if case["group"] in self.groups and self.groups[case["group"]].get("kind") != "consumer"
                 and any(matches(glob, path) for glob in self.groups[case["group"]]["inputs"] for path in remaining_paths)]
        for name, case in focus:
            self.terms.setdefault(name, set()).update(case["filter"].split("|"))
            self.why.append(f"{name}: the {case['group']} cases, the closest to {node}")
        inputs = [glob for _, case in focus for glob in self.groups[case["group"]]["inputs"]]
        if all(any(matches(glob, path) for glob in inputs) for path in remaining_paths):
            return
        closest = self.closest(node)
        if closest is None:
            for path in remaining_paths:
                self.other(path, node)
        elif closest["check"] in self.edited:
            # Only the closest suite counts. Ravia.Tests builds nearly everything, so its cases prove little.
            self.why.append(f"{closest['check']}: {node} only through the changed cases")
        else:
            self.take(closest, f"the closest tests to {node}")

    def other(self, path, node=None):
        """No suite builds this file, but tests may read it, link it or build it themselves."""
        planned = [item for item in self.concerning(path) if not formats(item)]
        tests = [item for item in planned if results.kind(item["command"]) != "exit code"]
        if tests:
            best = min(tests, key=order)
            if best["filter"] and best["check"] in self.suites:
                self.terms.setdefault(best["check"], set()).update(best["filter"].split("|"))
                self.why.append(f"{best['check']}: the cases that use {path}")
            else:
                self.take(best, f"its tests use {path}")
        elif node and self.compiled(node):
            self.take(self.compiled(node)[0], f"no test covers {node}, so it is only compiled")
        elif planned or is_code(path):
            self.unchecked.append(path)


def quick(plan, manifest, root):
    return Choice(plan, manifest, root).run()


def _covers_code(item, path):
    """Whether a planned check actually compiles or tests `path` (not just formatting or static test-file scans)."""
    if formats(item):
        return False
    if item["check"].startswith("validation.") and not path.startswith("tools/validation/"):
        return False
    return True


def uncompiled(plan, manifest, root):
    """Changed code that even the complete plan neither compiles nor tests."""
    choice = Choice(plan, manifest, root)
    return [path for path in choice.paths if is_code(path) and (root / path).exists()
            and not any(_covers_code(item, path) for item in choice.concerning(path))
            and not any(node and (choice.compiled(node) or choice.closest(node))
                        for node in [owner(path, choice.direct)])]
