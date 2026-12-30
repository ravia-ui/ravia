#!/usr/bin/env python3
"""Explain which checks a change needs. Read-only and advisory: it runs nothing but Git.

Exit codes: 0 for a plan, including one that asks for full validation. 2 when no plan could
be made. 3 when files kept changing while the plan was made.
"""

import argparse
from collections import defaultdict
import json
from pathlib import Path
import posixpath
import re
import shlex
import sys

sys.dont_write_bytecode = True  # Before the sibling imports, so a preview leaves no cache.
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import choice
import graph
from graph import Edge, matches

SCHEMA_VERSION = 1
MANIFEST = "tools/validation/modules.json"
ATTEMPTS = 3
FALLBACK = "Run `make ci` and the applicable integration checks instead."
CHECK_DEFAULTS = {
    "stage": "task", "cwd": ".", "tools": [], "configuration": None, "native_mode": None,
    "features": [], "framework": None, "rid": None, "outputs": [], "depends": [], "note": None,
    "projects": [], "inputs": [], "on": "affected", "suite": False, "filtered_command": None,
    "covered_by": None, "within": None, "depends_for": {}, "projects_from": None,
    "projects_except": None, "cleanup": None, "layer": None, "owner": None, "fixtures": [],
    # The cases that load each app this suite builds. A change that reaches the suite only through those apps needs
    # no other case of it.
    "fixture_cases": {}}
# Make starts this for its own goals. Other commands that may build Rust need it in front.
RUNNER = ["python3", "-B", "tools/validation/cleanup.py"]
# The catalog fields a plan repeats for each check, so a reader needs no second file.
RESOLVED = ("stage", "cwd", "tools", "configuration", "native_mode", "features", "framework",
            "rid", "outputs", "depends", "fixtures", "note")
MODULE_DEFAULTS = {"projects": [], "except": [], "consumers": [], "checks": [], "integration": [],
                   "test_groups": [], "escalate": None, "layer": None, "owner": None, "note": None,
                   "allowed_dependencies": [], "contract_inputs": [], "private_inputs": [],
                   "private_checks": [], "sibling_edges": [], "fixtures": []}
EDGE_DEFAULTS = {"from": None, "inputs": None}
SIBLING_EDGE_DEFAULTS = {"inputs": None, "checks": []}
FIXTURE_DEFAULTS = {"build_check": None, "outputs": [], "note": None}
PACKAGE_VARIANT_DEFAULTS = {"lint_check": None, "coverage_check": None}
# focus: the closest cases, chosen when the whole suite is not needed anyway. consumer: cases of a real consumer
# that check the contract behind this code, so a private edit needs them too.
GROUP_KINDS = {"focus", "consumer", "linked"}
STAGES = {"task", "integration", "full", "prerequisite"}
LAYERS = frozenset({
    "Applications",
    "Plugins & Features",
    "Ravia UI Runtime",
    "Rendering Contracts",
    "L0-geometry",
    "Layout, Typography, Images, GPU & Software",
    "Platform Abstractions",
    "OS & Graphics Implementations",
    "Tooling & Verification",
    "Distribution & Packaging",
    "Tests & Verification",
    "Documentation",
})


class ManifestError(ValueError):
    pass


# Manifest


def fill(value, name, text):
    """Replace {name} in strings and lists of strings."""
    if isinstance(value, str):
        return value.replace("{" + name + "}", text)
    return [fill(item, name, text) for item in value] if isinstance(value, list) else value


def with_defaults(entry, defaults, required, where):
    unknown = set(entry) - set(defaults) - set(required)
    missing = set(required) - set(entry)
    if unknown or missing:
        raise ManifestError(f"{where}: unknown fields {sorted(unknown)}, missing {sorted(missing)}")
    return {**{key: list(value) if isinstance(value, list) else value
               for key, value in defaults.items()}, **entry}


def load_manifest(root):
    root = Path(root)
    try:
        data = json.loads((root / MANIFEST).read_text(encoding="utf-8"))
        return normalize(data, root)
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as exc:
        raise ManifestError(f"{MANIFEST} cannot be used: {exc}") from exc


def check_string_list(values, where, allow_empty=True):
    if not isinstance(values, list):
        raise ManifestError(f"{where} must be a list of strings")
    if not allow_empty and not values:
        raise ManifestError(f"{where} must not be empty")
    seen = set()
    for value in values:
        if not isinstance(value, str) or not value.strip():
            raise ManifestError(f"{where} contains a blank or non-string entry: {value!r}")
        if value in seen:
            raise ManifestError(f"{where} contains duplicate entry {value!r}")
        seen.add(value)


def check_layer_owner(entry, where):
    layer = entry["layer"]
    if layer is not None and (not isinstance(layer, str) or layer not in LAYERS):
        raise ManifestError(f"{where}: unknown layer {layer!r}")
    owner = entry["owner"]
    if owner is not None and (not isinstance(owner, str) or not owner.strip()):
        raise ManifestError(f"{where}: owner must be a non-empty string")


def normalize(data, root):
    if data.get("schema_version") != SCHEMA_VERSION:
        raise ManifestError(f"schema_version must be {SCHEMA_VERSION}")
    checks = {}
    for entry in data["checks"]:
        for each in entry.get("each", [None]):
            item = {key: value if each is None else fill(value, "each", each)
                    for key, value in entry.items() if key != "each"}
            item = with_defaults(item, CHECK_DEFAULTS, ("id", "command"), item.get("id", "check"))
            if item["id"] in checks or item["stage"] not in STAGES:
                raise ManifestError(f"{item['id']}: duplicate ID or unknown stage")
            check_layer_owner(item, item["id"])
            check_string_list(item["fixtures"], f"{item['id']}.fixtures")
            if not isinstance(item["fixture_cases"], dict):
                raise ManifestError(f"{item['id']}.fixture_cases must be an object")
            for fproj, fexpr in item["fixture_cases"].items():
                if not isinstance(fproj, str) or not fproj.strip() or not isinstance(fexpr, str) or not fexpr.strip():
                    raise ManifestError(
                        f"{item['id']}.fixture_cases[{fproj!r}] must map a project path to a non-empty filter")
            if item["cleanup"]:
                for name in ("command", "filtered_command"):
                    if item[name]:
                        item[name] = [*RUNNER, item["cleanup"], "--", *item[name]]
            if item["projects_from"]:
                text = (root / item["projects_from"]).read_text(encoding="utf-8")
                found = set(re.findall(graph.TOP + r"/[\w./-]+\.csproj", text))
                item["projects"] = sorted({*item["projects"], *found})
            checks[item["id"]] = item
    for item in checks.values():
        if item["projects_except"]:
            item["projects"] = sorted(set(item["projects"]) - set(checks[item["projects_except"]]["projects"]))
    modules, seen = [], set()
    for entry in data["modules"]:
        allowed_declared = "allowed_dependencies" in entry
        module = with_defaults(entry, MODULE_DEFAULTS, ("id", "inputs"), entry.get("id", "module"))
        module["allowed_dependencies_declared"] = allowed_declared
        if module["id"] in seen:
            raise ManifestError(f"{module['id']}: duplicate ID")
        seen.add(module["id"])
        check_layer_owner(module, module["id"])
        check_string_list(module["allowed_dependencies"], f"{module['id']}.allowed_dependencies")
        check_string_list(module["contract_inputs"], f"{module['id']}.contract_inputs")
        check_string_list(module["private_inputs"], f"{module['id']}.private_inputs")
        check_string_list(module["private_checks"], f"{module['id']}.private_checks")
        overlap = sorted(set(module["contract_inputs"]) & set(module["private_inputs"]))
        if overlap:
            raise ManifestError(f"{module['id']}: inputs cannot be both contract and private: {overlap}")
        check_string_list(module["fixtures"], f"{module['id']}.fixtures")
        module["consumers"] = [with_defaults(edge, EDGE_DEFAULTS, ("node", "reason"), module["id"])
                               for edge in module["consumers"]]
        module["sibling_edges"] = [
            with_defaults(edge, SIBLING_EDGE_DEFAULTS, ("target", "reason"), f"{module['id']}.sibling_edges")
            for edge in module["sibling_edges"]]
        module["test_groups"] = [
            with_defaults(group, {"note": None, "kind": "focus"}, ("id", "check", "filter", "inputs"), module["id"])
            for group in module["test_groups"]]
        if unknown := {group["kind"] for group in module["test_groups"]} - GROUP_KINDS:
            raise ManifestError(f"{module['id']}: unknown kind of test group {sorted(unknown)}")
        for group in module["test_groups"]:
            if not isinstance(group["id"], str) or not group["id"].strip():
                raise ManifestError(f"{module['id']}: test_group id must be a non-empty string")
            if not isinstance(group["check"], str) or not group["check"].strip():
                raise ManifestError(f"{module['id']}.{group['id']}: check must be a non-empty string")
            if not isinstance(group["filter"], str) or not group["filter"].strip():
                raise ManifestError(f"{module['id']}.{group['id']}: filter must be a non-empty string")
            check_string_list(group["inputs"], f"{module['id']}.{group['id']}.inputs", allow_empty=False)
        modules.append(module)
    raw_inventory = data.get("package_feature_inventory", {})
    if not isinstance(raw_inventory, dict):
        raise ManifestError("package_feature_inventory must be an object")
    package_feature_inventory = {}
    for variant, spec in raw_inventory.items():
        if not isinstance(variant, str) or not variant.strip() or not isinstance(spec, dict):
            raise ManifestError(f"package_feature_inventory.{variant!r} must be an object")
        item = with_defaults(spec, PACKAGE_VARIANT_DEFAULTS, ("manifest", "features", "enabled_packages"),
                             f"package_feature_inventory.{variant}")
        check_string_list(item["features"], f"package_feature_inventory.{variant}.features", allow_empty=False)
        check_string_list(item["enabled_packages"],
                          f"package_feature_inventory.{variant}.enabled_packages", allow_empty=False)
        for ck_field in ("lint_check", "coverage_check"):
            if item[ck_field] is not None and item[ck_field] not in checks:
                raise ManifestError(
                    f"package_feature_inventory.{variant}.{ck_field}: unknown check {item[ck_field]!r}")
        package_feature_inventory[variant] = item
    fixtures = {}
    for entry in data.get("fixtures", []):
        if not isinstance(entry, dict):
            raise ManifestError(f"fixture entry must be an object: {entry!r}")
        fixture = with_defaults(entry, FIXTURE_DEFAULTS, ("id", "owner", "inputs"),
                                entry.get("id", "fixture"))
        fid = fixture["id"]
        if not isinstance(fid, str) or not fid.strip() or fid in fixtures:
            raise ManifestError(f"{fid!r}: duplicate or blank fixture ID")
        if fixture["owner"] not in seen:
            raise ManifestError(f"fixture {fid}: unknown owner module {fixture['owner']!r}")
        check_string_list(fixture["inputs"], f"fixture {fid}.inputs", allow_empty=False)
        check_string_list(fixture["outputs"], f"fixture {fid}.outputs")
        if fixture["build_check"] is not None and fixture["build_check"] not in checks:
            raise ManifestError(f"fixture {fid}: unknown build_check {fixture['build_check']!r}")
        fixtures[fid] = fixture
    manifest = {"schema_version": SCHEMA_VERSION, "solution": data["solution"], "full": data["full"],
                "full_integration": data.get("full_integration", []),
                "templates": data.get("templates", {}), "graph": data.get("graph", {}),
                "quick_suites": data.get("quick_suites", {}),
                "allowed_skips": allowed_skips(data.get("allowed_skips", [])),
                "package_feature_inventory": package_feature_inventory,
                "fixtures": fixtures, "checks": checks, "modules": modules}
    named = [*manifest["full"], *manifest["full_integration"], *manifest["templates"].values()]
    for item in checks.values():
        named += [*item["depends"], *(name for names in item["depends_for"].values() for name in names),
                  *filter(None, (item["covered_by"], item["within"]))]
        unknown_fixtures = set(item["fixtures"]) - set(fixtures)
        if unknown_fixtures:
            raise ManifestError(f"{item['id']}: unknown fixtures {sorted(unknown_fixtures)}")
    for module in modules:
        mid = module["id"]
        named += [*module["checks"], *module["integration"], *module["private_checks"],
                  *(g["check"] for g in module["test_groups"])]
        if mid in module["allowed_dependencies"]:
            raise ManifestError(f"{mid}: allowed_dependencies cannot reference self")
        unknown_deps = set(module["allowed_dependencies"]) - seen
        if unknown_deps:
            raise ManifestError(f"{mid}: unknown allowed_dependencies {sorted(unknown_deps)}")
        unknown_fixtures = set(module["fixtures"]) - set(fixtures)
        if unknown_fixtures:
            raise ManifestError(f"{mid}: unknown fixtures {sorted(unknown_fixtures)}")
        seen_siblings = set()
        for edge in module["sibling_edges"]:
            target = edge["target"]
            if target not in seen or target == mid:
                raise ManifestError(f"{mid}.sibling_edges: invalid target module {target!r}")
            if not isinstance(edge["reason"], str) or not edge["reason"].strip():
                raise ManifestError(f"{mid}.sibling_edges: reason must be a non-empty string")
            if edge["inputs"] is not None:
                check_string_list(edge["inputs"], f"{mid}.sibling_edges[{target}].inputs", allow_empty=False)
            check_string_list(edge["checks"], f"{mid}.sibling_edges[{target}].checks")
            named += edge["checks"]
            key = (target, tuple(edge["inputs"] or ()))
            if key in seen_siblings:
                raise ManifestError(f"{mid}.sibling_edges: duplicate sibling edge to {target!r}")
            seen_siblings.add(key)
    if set(named) - set(checks):
        raise ManifestError(f"unknown checks {sorted(set(named) - set(checks))}")
    for node, name in manifest["quick_suites"].items():
        if name not in checks or not checks[name]["suite"] or not any(node in m["projects"] for m in modules):
            raise ManifestError(f"quick_suites: {node} or {name} is unknown")
    if not manifest["full"]:
        raise ManifestError("full names no check, so an escalation would select nothing")
    return manifest


def allowed_skips(entries):
    """Tests that may be skipped, by full name. Each needs a reason that a reader can check."""
    for entry in entries:
        if set(entry) != {"test", "reason"} or not all(str(entry[key]).strip() for key in entry):
            raise ManifestError(f"allowed_skips needs a test and a reason: {entry}")
    return {entry["test"]: entry["reason"] for entry in entries}


def covers(module, path):
    return (any(matches(glob, path) for glob in module["inputs"])
            and not any(matches(glob, path) for glob in module["except"]))


def owners(manifest, path):
    return [module["id"] for module in manifest["modules"] if covers(module, path)]


# Selection


def describe(chain):
    """One readable dependency path: file -> project (why) -> project (why)."""
    return " -> ".join(step["node"] if step["edge"] is None else f"{step['node']} ({step['edge']})"
                       for step in chain)


class Composer:
    def __init__(self, snapshot, current, prior, manifest, before_tree=None, after_tree=None, file_diffs=None):
        self.snapshot, self.manifest = snapshot, manifest
        self.graph = current if prior is None or prior is current else current.merge(prior)
        self.current = current
        self.before_tree, self.after_tree = before_tree, after_tree
        self.file_diffs = dict(file_diffs or {})
        self.catalog = manifest["checks"]
        self.modules = {module["id"]: module for module in manifest["modules"]}
        self.node_module = {node: module["id"] for module in manifest["modules"]
                            for node in module["projects"]}
        self.suites = {node: item["id"] for item in self.catalog.values() if item["suite"]
                       for node in item["projects"]}
        self.escalations = []
        self.reached = set()               # changed paths that led to a check
        self.changed = defaultdict(list)   # module -> changed paths
        self.starts = {}                   # module -> node -> (path, Edge)
        self.edited = {}                   # node -> changed file in its own folder
        self.chains = {}                   # node -> shortest chain from any changed file
        self.by_module = {}                # module -> node -> chain
        self.full_chains = {}              # full consumer graph (used for deferred integration)
        self.full_by_module = {}
        self.edit_classifications = {}     # path -> {path, scope, reasons, surface_changes}
        self.private_modules = set()       # modules whose edits are all proven private
        self.selected = {}                 # (check, subject) -> {"required", "reasons", "files"}
        self.cases = defaultdict(dict)     # suite -> reader or group -> {"filter", "reasons"}
        self.whole = defaultdict(set)      # suite -> reasons to run it unfiltered
        self.loaded_only = {}              # (module, suite project) -> the apps through which alone it is reached

    def escalate(self, reason):
        if reason not in [item["reason"] for item in self.escalations]:
            self.escalations.append({"reason": reason})

    def select(self, check, reason, subject=None, required=None, files=()):
        """Add a check. Integration checks stay extras unless the change requires them now."""
        item = self.selected.setdefault((check, subject or ""),
                                        {"required": False, "reasons": set(), "files": set()})
        item["reasons"].add(reason)
        item["files"].update(files)
        if required is None:
            item["required"] |= self.catalog[check]["stage"] == "task"
        else:
            item["required"] |= bool(required)

    def compose(self):
        for problem in [*self.snapshot.baseline.problems, *self.snapshot.problems]:
            self.escalate(problem)
        for item in self.graph.unresolved:
            self.escalate(f"{item['source']} {item['detail']}")
        self.compare_manifest()
        self.read_changes()
        self.follow_consumers()
        self.select_checks()
        self.select_readers()
        self.select_formatting()
        self.settle_suites()
        self.select_builds()
        for path in self.snapshot.paths:
            if path not in self.reached and self.ownership[path] and not self.widened(path):
                self.escalate(f"{path} leads to no check")
        if self.snapshot.stale:
            self.escalate("Inputs changed while the plan was made, so it may miss a change")
        return self.report()

    def compare_manifest(self):
        """A manifest that no longer matches the projects cannot be trusted to select checks."""
        listed = {node for module in self.manifest["modules"] for node in module["projects"]}
        named = listed.union(*(item["projects"] for item in self.catalog.values()))
        for node in sorted(self.current.nodes - listed):
            self.escalate(f"{node} is missing from the projects in {MANIFEST}")
        for node in sorted(named - self.current.nodes):
            self.escalate(f"{node} is listed in {MANIFEST} but does not exist")

    def widened(self, path):
        return path in self.graph.shared or any(
            self.modules[name]["escalate"] for name in self.ownership[path])

    def _read_text_pair(self, path):
        if path in self.file_diffs:
            return self.file_diffs[path]
        if (self.before_tree is not None and self.after_tree is not None
                and path in self.before_tree.files and path in self.after_tree.files):
            try:
                before_raw = self.before_tree.read([path]).get(path)
                after_raw = self.after_tree.read([path]).get(path)
                if before_raw is not None and after_raw is not None:
                    return (before_raw.decode("utf-8-sig", errors="replace"),
                            after_raw.decode("utf-8-sig", errors="replace"))
            except OSError:
                return None, None
        return None, None

    def classify_edits(self):
        for path, found in self.ownership.items():
            if len(found) == 1:
                mod = self.modules[found[0]]
                before_text, after_text = self._read_text_pair(path)
                self.edit_classifications[path] = choice.classify_csharp_edit(path, before_text, after_text, mod)
        for mid, paths in self.changed.items():
            mod = self.modules[mid]
            if not paths or not mod["private_checks"] or mod["escalate"]:
                continue
            if any(p in self.graph.shared or p.endswith(graph.BUILD_FILES)
                   or posixpath.basename(p) == "Cargo.toml" for p in paths):
                continue
            if all(self.edit_classifications.get(p, {}).get("scope") == "private" for p in paths):
                self.private_modules.add(mid)

    def read_changes(self):
        self.ownership = {path: owners(self.manifest, path) for path in self.snapshot.paths}
        for path, found in self.ownership.items():
            if not found:
                lost = "" if path in self.graph.files else \
                    " and is gone, so its former owner and consumers are unknown"
                self.escalate(f"{path} has no owner in {MANIFEST}{lost}")
            for name in found:
                self.changed[name].append(path)
                if self.modules[name]["escalate"]:
                    self.escalate(f"{path}: {self.modules[name]['escalate']}")
            if path in self.graph.shared:
                self.escalate(f"{path}: Every project imports this build file")
            direct = self.graph.direct(path)
            for node, edge in direct.items():
                if edge.kind == "owns":
                    self.edited.setdefault(node, path)
            for name in found:
                for edge in self.modules[name]["consumers"]:
                    if edge["from"] is None and (edge["inputs"] is None or any(
                            matches(glob, path) for glob in edge["inputs"])):
                        direct.setdefault(edge["node"], Edge("declared", edge["reason"]))
            starts = self.starts.setdefault(found[0] if found else "", {})
            for node, edge in direct.items():
                starts.setdefault(node, (path, edge))
            if direct:
                self.reached.add(path)  # Every affected node is built, tested or linted below.
        self.classify_edits()

    def follow_consumers(self):
        declared = defaultdict(dict)
        for module in self.manifest["modules"]:
            for edge in module["consumers"]:
                if edge["from"]:
                    declared[edge["from"]][edge["node"]] = Edge("declared", edge["reason"])
        # One walk per changed module, so that each check keeps a reason from every module.
        for name, starts in sorted(self.starts.items()):
            full_impact = self.graph.impact(starts, declared)
            self.full_by_module[name] = full_impact
            for node, chain in full_impact.items():
                if node not in self.full_chains or len(chain) < len(self.full_chains[node]):
                    self.full_chains[node] = chain
            if name in self.private_modules:
                allowed_nodes = set(self.modules[name]["projects"])
                for ck in self.modules[name]["private_checks"]:
                    allowed_nodes.update(self.catalog[ck]["projects"])
                scoped = {node: chain for node, chain in full_impact.items() if node in allowed_nodes}
            else:
                scoped = full_impact
            self.by_module[name] = scoped
            for item in self.catalog.values():
                loaded = {app: chain for app, chain in scoped.items() if app in item["fixture_cases"]}
                for node in item["projects"] if loaded else ():
                    direct = self.graph.impact(starts, declared, skip={(app, node) for app in item["fixture_cases"]})
                    if node in scoped and node not in direct:
                        self.loaded_only[name, node] = loaded
            for node, chain in scoped.items():
                if node not in self.chains or len(chain) < len(self.chains[node]):
                    self.chains[node] = chain

    def why(self, node, full=False, but=()):
        source = self.full_by_module if full else self.by_module
        return [describe(chains[node]) for name, chains in sorted(source.items()) if node in chains and name not in but]

    def select_checks(self):
        for item in self.catalog.values():
            if item["stage"] in ("full", "prerequisite") or item["on"] == "groups":
                continue
            is_integration = item["stage"] == "integration"
            target_chains = self.full_chains if is_integration else self.chains
            for node in item["projects"]:
                hit = node in (self.edited if item["on"] == "direct" else target_chains)
                loaded = {name: apps for (name, suite), apps in self.loaded_only.items() if suite == node}
                for apps in loaded.values() if item["suite"] else ():
                    for app, chain in apps.items():
                        self.add_cases(item["id"], f"loads {Path(app).stem}", item["fixture_cases"][app], describe(chain))
                for reason in self.why(node, full=is_integration, but=loaded) if hit else ():
                    if item["suite"]:
                        self.whole[item["id"]].add(reason)
                    else:
                        self.select(item["id"], reason)
            for path in self.snapshot.paths:
                if any(matches(glob, path) for glob in item["inputs"]):
                    self.select(item["id"], path)
                    self.reached.add(path)
        for name, module in self.modules.items():
            paths = self.changed.get(name, [])
            hits = [describe(self.full_chains[node]) for node in module["projects"] if node in self.full_chains]
            is_private = name in self.private_modules
            priv_checks = set(module["private_checks"])
            for check in module["checks"] if paths else ():
                self.select(check, f"{paths[0]} belongs to {name}", required=True)
                self.reached.update(paths)
            for check in module["integration"] if paths or hits else ():
                # A module that only a private edit of another one could reach is not affected yet.
                untouched = not paths and not any(node in self.chains for node in module["projects"])
                req = False if untouched or (is_private and check not in priv_checks) else None
                self.select(check, f"{paths[0]} belongs to {name}" if paths else hits[0], required=req)
                self.reached.update(paths)
            for group in module["test_groups"]:
                if is_private and group["check"] not in priv_checks and group["kind"] not in ("consumer", "linked"):
                    continue
                found = [path for path in paths if any(matches(glob, path) for glob in group["inputs"])]
                if found:
                    flt = group.get("filter")
                    if not isinstance(flt, str) or not flt.strip():
                        raise ManifestError(
                            f"{name}.{group.get('id', '?')}: test_group filter must be a non-empty string")
                    self.add_cases(group["check"], group["id"], flt, found[0], group["note"])
            for edge in module["sibling_edges"] if paths else ():
                matched = paths if edge["inputs"] is None else [
                    path for path in paths if any(matches(glob, path) for glob in edge["inputs"])]
                if matched:
                    reason = f"{matched[0]}: sibling edge to {edge['target']} ({edge['reason']})"
                    for check in edge["checks"]:
                        if is_private and self.catalog[check]["stage"] != "integration" and check not in priv_checks:
                            continue
                        if self.catalog[check]["suite"]:
                            self.whole[check].add(reason)
                        else:
                            self.select(check, reason)
                    self.reached.update(matched)

    def add_cases(self, suite, name, terms, reason, note=None):
        entry = self.cases[suite].setdefault(name, {"filter": terms, "note": note, "reasons": set()})
        entry["reasons"].add(reason)

    def select_readers(self):
        """Tests that open a changed file, or that build a project the change reaches."""
        # A test that names only a project's folder reads or evaluates its settings, so source edits
        # further down do not concern it.
        folders = {posixpath.dirname(node): node for node, chain in sorted(self.chains.items())
                   if "#" not in node and chain[0]["node"].endswith(graph.BUILD_FILES)}
        for reader in self.graph.readers:
            found = [path for path in self.snapshot.paths
                     if path == reader.target or path.startswith(reader.target + "/")
                     and (path.endswith(graph.BUILD_FILES) or not reader.settings_only)]
            reasons = [f"{path} is read by {reader.test}" for path in found[:1]]
            built = reader.target if reader.target in self.chains else folders.get(reader.target)
            if not found and reader.starts_process and built:
                reasons = [f"{describe(self.chains[built])}, which {reader.test} may build"]
            if not reasons:
                continue
            suite = self.suites.get(reader.project)
            # Directory-level / subprocess scanners in unrelated suites (e.g., packaging/adoption
            # scanners in Ravia.Tests) defer to integration on proven-private body-only edits.
            exact_file_hit = any(path == reader.target for path in found)
            trigger_mods = ({m for p in found for m in self.ownership.get(p, ())}
                            if found else ({self.node_module[built]} if built in self.node_module else set()))
            if (suite is not None and not exact_file_hit and trigger_mods
                    and trigger_mods <= self.private_modules
                    and not any(suite in self.modules[m]["private_checks"] for m in trigger_mods)):
                continue
            self.reached.update(found)
            if suite is None:
                self.escalate(f"{reader.test} reads {reader.target} but belongs to no known suite")
            elif reader.classes:
                for name in reader.classes:
                    self.add_cases(suite, name, f"FullyQualifiedName~{name}", reasons[0])
            else:
                self.whole[suite].add(f"{reasons[0]}, whose cases cannot be named")

    def select_formatting(self):
        templates = self.manifest["templates"]
        for path in self.snapshot.paths:
            if path not in self.graph.files or any(matches(glob, path) for glob in self.graph.opaque):
                continue
            project = self.current.owner(path)
            if path.endswith(".cs") and "format" in templates and project in self.current.solution:
                self.select(templates["format"], f"C# files of {project} changed", project, files=[path])
            if path.endswith(".sh") and "shell" in templates:
                self.select(templates["shell"], "Shell scripts changed", files=[path])
                self.reached.add(path)

    def runs_container(self, check):
        """A filtered suite need not include an independently selected nested check."""
        if not check or self.catalog[check]["suite"]:
            return check in self.whole
        return self.selected.get((check, ""), {}).get("required", False)

    def settle_suites(self):
        """Choose each suite whole or filtered, and drop cases that already run in it."""
        for suite, reasons in self.whole.items():
            for reason in reasons:
                self.select(suite, reason)
        for suite, cases in self.cases.items():
            if suite not in self.whole:
                for case in cases.values():
                    for reason in case["reasons"]:
                        self.select(suite, reason)
        for check, item in self.catalog.items():
            if self.runs_container(item["within"]):
                self.selected.pop((check, ""), None)

    def built_by(self, keys):
        nodes = set()
        for check, _ in keys:
            item = self.catalog[check]
            if item["stage"] != "full" and (not item["suite"] or check in self.whole):
                for node in item["projects"]:
                    nodes |= {node} | self.graph.prerequisites(node)
        return nodes

    def select_builds(self):
        """Compile affected projects that no selected suite compiles already."""
        build = self.manifest["templates"].get("build")
        if build is None:
            return
        affected = {node for node in self.chains
                    if node in self.current.solution and node in self.current.nodes}
        suites = self.built_by([key for key in self.selected if self.catalog[key[0]]["suite"]])
        suites |= {node for _, node in self.loaded_only}  # Their cases build them.
        phones = {node for node in affected if self.only_phones(node)}
        for group, done in ((affected - phones, suites), (phones, self.built_by(self.selected))):
            left = group - done
            below = set().union(*(self.graph.prerequisites(node) for node in left)) if left else set()
            for node in sorted(left - below | {node for node in phones & group if node in self.edited}):
                required = node not in phones or node in self.edited
                for reason in self.why(node):
                    self.select(build, reason, node)
                self.selected[build, node]["required"] = required

    def only_phones(self, node):
        platforms = self.graph.platforms.get(node, ())
        return bool(platforms) and all(re.search(r"-(ios|android)", name) for name in platforms)

    # Report

    def reason_modules(self, reasons):
        """Module IDs whose changed files appear as roots of these impact reasons."""
        found = set()
        for reason in reasons:
            head = reason.split(" -> ", 1)[0].split(":", 1)[0].split(" ", 1)[0]
            if head in self.ownership:
                found.update(self.ownership[head])
        return found

    def entry(self, check, subject, item, deferred=()):
        catalog = self.catalog[check]
        cases = sorted(self.cases.get(check, {}).items())
        terms = None
        command = catalog["command"]
        if catalog["suite"] and check not in self.whole and cases:
            terms = "|".join(sorted({term for _, case in cases for term in case["filter"].split("|")}))
            command = catalog["filtered_command"] or [*command, "FILTER={filter}"]
        words = []
        for word in command:
            if word == "{files}":
                words += sorted(item["files"])
            else:
                for name, text in (("subject", subject), ("filter", terms or ""),
                                   ("base", self.snapshot.baseline.sha or "HEAD")):
                    word = fill(word, name, text)
                words.append(word)
        targets = [subject] if subject else catalog["projects"]
        builds = set(targets).union(*(self.graph.prerequisites(node) for node in targets)) \
            if catalog["suite"] or catalog["stage"] == "task" and catalog["on"] == "direct" \
            or check == self.manifest["templates"].get("build") else set()
        prereq_nodes = self.graph.build_prerequisites(targets) if targets else []
        dep_checks = sorted({*catalog["depends"], *catalog["depends_for"].get(subject, ())})
        fixtures = set(catalog["fixtures"])
        for target in targets:
            mid = self.node_module.get(target)
            if mid and mid in self.modules:
                fixtures.update(self.modules[mid]["fixtures"])
        build_prerequisites = {
            "nodes": prereq_nodes,
            "unchanged_nodes": [node for node in prereq_nodes if node not in self.chains],
            "checks": dep_checks,
            "fixtures": sorted(fixtures),
        }
        return {"check": check, "subject": subject, "command": words, "filter": terms,
                "focus": [{"group": name, "filter": case["filter"], "note": case["note"],
                           "reasons": sorted(case["reasons"])} for name, case in cases],
                "builds": sorted(builds),
                "build_prerequisites": build_prerequisites,
                "deferred_integration": sorted(deferred),
                "reasons": sorted(item["reasons"]),
                **{name: catalog[name] for name in RESOLVED}}

    def add_dependencies(self):
        """Checks that another check needs first. Prerequisites are listed on their own."""
        needed, queue = defaultdict(set), sorted(self.selected)
        while queue:
            check, subject = queue.pop(0)
            item = self.catalog[check]
            for name in [*item["depends"], *item["depends_for"].get(subject, ())]:
                source = f"{check} {subject}".strip()
                if self.catalog[name]["stage"] == "prerequisite":
                    needed[name].add(source)
                elif (name, "") not in self.selected:
                    self.select(name, f"Needed by {source}", required=self.selected[check, subject]["required"])
                    queue.append((name, ""))
        return needed

    def widen(self):
        """Full validation, plus what the change selected and the full gates do not cover."""
        reason = "Full validation, see the escalations"
        for check in [*self.manifest["full"], *self.manifest["full_integration"]]:
            self.select(check, reason)
        names = {check for check, _ in self.selected}
        for check, subject in list(self.selected):
            if self.catalog[check]["covered_by"] in names:
                del self.selected[check, subject]
        build = self.manifest["templates"].get("build")
        for (check, subject), item in self.selected.items():
            # The full gates build the solution, so only the extras remain separate obligations.
            item["required"] = check in self.manifest["full"] or (
                item["required"] and check not in self.manifest["full_integration"] and check != build)

    def report(self):
        mode = "full" if self.escalations else "affected" if self.snapshot.changes else "none"
        if mode == "full":
            self.widen()
        needed = self.add_dependencies()
        extras_by_module = defaultdict(set)
        all_extras = set()
        for (check, _), item in self.selected.items():
            if not item["required"]:
                all_extras.add(check)
                for mid in self.reason_modules(item["reasons"]):
                    extras_by_module[mid].add(check)
        entries = []
        for (check, subject), item in sorted(self.selected.items()):
            if not item["required"]:
                deferred = ()
            elif mode == "full":
                deferred = all_extras
            else:
                mods = self.reason_modules(item["reasons"])
                deferred = set().union(*(extras_by_module[mid] for mid in mods)) if mods else set()
            entries.append((self.entry(check, subject, item, deferred=deferred), item["required"]))
        chosen = {check for check, _ in self.selected}
        templates = set(self.manifest["templates"].values())
        excluded = [{"check": name, "reason": self.excuse(item, mode)}
                    for name, item in sorted(self.catalog.items())
                    if name not in chosen | templates and item["stage"] != "prerequisite"]
        notes = ["This plan is advisory. The current close-out gates still apply."]
        for mid in sorted(self.changed):
            if self.changed[mid] and self.modules[mid].get("note"):
                notes.append(f"{mid}: {self.modules[mid]['note']}")
        baseline = self.snapshot.baseline.report()
        if baseline["usable"] and not baseline["recorded_as_verified"]:
            notes.append(f"The baseline ({baseline['source']}) is not recorded as verified. Failures that "
                         "already existed there are not covered by this plan.")
        if mode == "none":
            notes.append("No changes since the baseline. This gives no new integration evidence.")
        return {
            "schema_version": SCHEMA_VERSION, "mode": mode, "stale": self.snapshot.stale,
            "baseline": self.snapshot.baseline.report(), "source": self.snapshot.fingerprint,
            "changed": [{**item, "module": (self.ownership[item["path"]] or [None])[0]}
                        for item in self.snapshot.report()],
            "edit_classifications": self.edit_classifications,
            "modules": [{"id": name, "layer": self.modules[name]["layer"],
                         "owner": self.modules[name]["owner"], "changed": sorted(paths)}
                        for name, paths in sorted(self.changed.items()) if paths],
            "affected": [{"node": node, "path": chain} for node, chain in sorted(self.chains.items())],
            "escalations": self.escalations,
            "prerequisites": [{"check": name, "command": self.catalog[name]["command"],
                               "needed_by": sorted(sources)} for name, sources in sorted(needed.items())],
            "checks": [entry for entry, required in entries if required],
            "integration_extras": [entry for entry, required in entries if not required],
            "deferred_integration": {"count": len(all_extras), "checks": sorted(all_extras)},
            "excluded": excluded, "unresolved": self.graph.unresolved, "notes": notes}

    def excuse(self, item, mode):
        if mode == "full" and item["covered_by"]:
            return f"Covered by {item['covered_by']}"
        if item["stage"] == "full":
            return "Only for full validation"
        if self.runs_container(item["within"]):
            return f"Runs within {item['within']}"
        return "No changed input reaches it"


def compose(snapshot, current, prior, manifest, before_tree=None, after_tree=None, file_diffs=None):
    return Composer(snapshot, current, prior, manifest, before_tree=before_tree,
                    after_tree=after_tree, file_diffs=file_diffs).compose()


def needs_prior(snapshot, tree):
    """Only a removed file or an edited build file can have lost an edge."""
    return any(path not in tree.files or path.endswith(graph.BUILD_FILES)
               or posixpath.basename(path) == "Cargo.toml" for path in snapshot.paths)


def needs_surface_diff(snapshot, manifest):
    """True when any changed C# or Rust file lies in a module's reviewed private_inputs."""
    for path in snapshot.paths:
        if not path.endswith((".cs", ".rs")):
            continue
        for mid in owners(manifest, path):
            mod = next((m for m in manifest["modules"] if m["id"] == mid), None)
            if mod and mod["private_inputs"] and any(matches(glob, path) for glob in mod["private_inputs"]):
                return True
    return False


def plan(root, base=None):
    snapshot = changes.collect(root, base)
    for _ in range(ATTEMPTS):
        manifest = load_manifest(root)
        tree = graph.work_tree(root)
        current = prior = graph.build(tree, manifest)
        prior_tree = None
        if snapshot.baseline.sha and (needs_prior(snapshot, tree) or needs_surface_diff(snapshot, manifest)):
            prior_tree = graph.commit_tree(root, snapshot.baseline.sha)
            if needs_prior(snapshot, tree):
                prior = graph.build(prior_tree, manifest)
        result = (compose(snapshot, current, prior, manifest, before_tree=prior_tree, after_tree=tree)
                  if prior_tree is not None else compose(snapshot, current, prior, manifest))
        latest = changes.collect(root, base)
        if latest.fingerprint == snapshot.fingerprint:
            return result
        snapshot = latest
    snapshot.stale = True
    return (compose(snapshot, current, prior, manifest, before_tree=prior_tree, after_tree=tree)
            if prior_tree is not None else compose(snapshot, current, prior, manifest))


# Text


def clean(text):
    return text if text.isprintable() else ascii(text)[1:-1]


def render_check(item):
    settings = [f"{label} {value}" for label, value in (
        ("configuration", item["configuration"]), ("framework", item["framework"]), ("RID", item["rid"]),
        ("native", item["native_mode"]), ("features", ", ".join(item["features"]))) if value]
    lines = [f"  {item['check']}" + (f"  [{item['subject']}]" if item["subject"] else ""),
             f"    run: {shlex.join(item['command'])}"]
    if item["cwd"] != ".":
        lines.append(f"    in: {item['cwd']}")
    if settings:
        lines.append(f"    settings: {'; '.join(settings)}")
    lines += [f"    why: {reason}" for reason in item["reasons"]]
    prereqs = item.get("build_prerequisites", {})
    if prereqs.get("unchanged_nodes"):
        lines.append(f"    build-only prerequisites (not impacted): {len(prereqs['unchanged_nodes'])}")
    if item.get("deferred_integration"):
        lines.append("    deferred integration: " + ", ".join(item["deferred_integration"]))
    if item["filter"]:
        lines.append("    only these cases, not the whole suite")
    elif item["focus"]:
        lines.append("    most relevant cases: " + ", ".join(case["group"] for case in item["focus"]))
    if item["note"]:
        lines.append(f"    note: {item['note']}")
    return lines


def render(result):
    base = result["baseline"]
    lines = [f"Affected-check plan (schema {result['schema_version']})",
             f"Mode: {result['mode']}" + (" (stale)" if result["stale"] else ""),
             f"Baseline: {base['sha'] or 'none'} ({base['source']})",
             f"HEAD: {base['head'] or 'none'} on {base['branch'] or 'no branch'}",
             f"Source: {result['source']}"]

    def section(title, rows):
        if rows:
            lines.extend(["", f"{title} ({len(rows)})"])
            for row in rows:
                lines.extend(row if isinstance(row, list) else [f"  {row}"])

    section("Why this needs full validation", [item["reason"] for item in result["escalations"]])
    section("Changed", [f"{item['path']}  [{item['module'] or 'no owner'}]  {', '.join(item['states'])}"
                        + (f"  <-> {', '.join(item['related'])}" if item["related"] else "")
                        for item in result["changed"]])
    section("Affected projects", [describe(item["path"]) for item in result["affected"]])
    section("Build first", [f"{item['check']}: {shlex.join(item['command'])}"
                            for item in result["prerequisites"]])
    section("Task checks", [render_check(item) for item in result["checks"]])
    section("Integration extras, still owed after the task checks",
            [render_check(item) for item in result["integration_extras"]])
    section("Unresolved", [f"{item['source']} {item['detail']}" for item in result["unresolved"]])
    excuses = defaultdict(list)
    for item in result["excluded"]:
        excuses[item["reason"]].append(item["check"])
    section("Excluded", [f"{reason}: {', '.join(names)}" for reason, names in sorted(excuses.items())])
    section("Notes", result["notes"])
    return "\n".join(clean(line) for line in lines) + "\n"


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--base", help="commit to compare with, instead of the default baseline")
    parser.add_argument("--json", action="store_true", help="print the plan as JSON")
    args = parser.parse_args(argv)
    try:
        result = plan(args.root, args.base)
    except (ManifestError, changes.GitError, OSError) as exc:
        print(clean(f"No plan: {exc}. {FALLBACK}"), file=sys.stderr)
        return 2
    text = json.dumps(result, indent=2) + "\n" if args.json else render(result)
    print(text, end="")
    return 3 if result["stale"] else 0


if __name__ == "__main__":
    sys.exit(main())
