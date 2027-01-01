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
import trigger_guards
from manifest_schema import (  # noqa: F401 - re-exported for callers
    CHECK_DEFAULTS,
    EDGE_DEFAULTS,
    FILE_ROUTE_DEFAULTS,
    FIXTURE_DEFAULTS,
    GROUP_KINDS,
    LAYERS,
    MANIFEST,
    MODULE_DEFAULTS,
    PACKAGE_VARIANT_DEFAULTS,
    PLATFORMS,
    RESOLVED,
    RUNNER,
    SCHEMA_VERSION,
    SIBLING_EDGE_DEFAULTS,
    STAGES,
    ManifestError,
    allowed_skips,
    check_layer_owner,
    check_platform_list,
    check_platforms,
    check_string_list,
    covers,
    fill,
    load_manifest,
    normalize,
    owners,
    with_defaults,
)

ATTEMPTS = 3
FALLBACK = "Run `make ci` and the applicable integration checks instead."


# Selection


def baseline_status_note(baseline):
    """Unified pre-/post-activation status message shared by planner.py and runner.py."""
    verified_sha = baseline.get("verified_sha")
    if not verified_sha:
        return (
            "Advisory (pre-activation): current mandatory close-out gates remain active until W7 V3 "
            f"confirms activation and seeds {changes.VERIFIED_REF}."
        )
    if baseline.get("recorded_as_verified") and baseline.get("sha"):
        return (
            f"Tiered local/task validation active against verified baseline {baseline['sha'][:12]} "
            f"({changes.VERIFIED_REF}). Full serial integration gates still apply on main."
        )
    if baseline.get("usable") and baseline.get("sha"):
        return (
            f"Tiered local/task validation active (verified integration baseline {verified_sha[:12]}; "
            f"comparing against unverified {baseline.get('source', 'baseline')} {baseline['sha'][:12]}). "
            "Full serial integration gates still apply on main."
        )
    return (
        f"Tiered local/task validation active (verified integration baseline {verified_sha[:12]}), "
        "but the current baseline is unusable; full validation is required."
    )


def describe(chain):
    """One readable dependency path: file -> project (why) -> project (why)."""
    return " -> ".join(step["node"] if step["edge"] is None else f"{step['node']} ({step['edge']})"
                       for step in chain)


class Composer:
    def __init__(self, snapshot, current, prior, manifest, before_tree=None, after_tree=None, file_diffs=None):
        self.snapshot, self.manifest = snapshot, manifest
        self.graph = current if prior is None or prior is current else current.merge(prior)
        self.current = current
        self.prior = prior
        self.before_tree, self.after_tree = before_tree, after_tree
        self.file_diffs = dict(file_diffs or {})
        self.additive_manifest = None
        self.added_consumer_nodes = set()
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
        self.module_platforms = {}         # private module -> allowed platform set (or None = all)
        self.module_deferred = {}          # private module -> checks deferred by all matched file_routes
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
        if path == MANIFEST and self.additive_manifest is not None:
            return False
        return path in self.graph.shared or any(
            self.modules[name]["escalate"] for name in self.ownership[path])

    def _read_text_pair(self, path):
        if path in self.file_diffs:
            return self.file_diffs[path]
        if self.before_tree is not None and self.after_tree is not None:
            try:
                before_raw = (self.before_tree.read([path]).get(path)
                              if path in self.before_tree.files else None)
                after_raw = (self.after_tree.read([path]).get(path)
                             if path in self.after_tree.files else None)
                return (
                    before_raw.decode("utf-8-sig", errors="replace") if before_raw is not None else None,
                    after_raw.decode("utf-8-sig", errors="replace") if after_raw is not None else None,
                )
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
                routes = mod.get("file_routes", ())
                per_path_plats = []
                per_path_defer = []
                for p in paths:
                    matched = [r for r in routes if any(matches(glob, p) for glob in r["inputs"])]
                    plats = set().union(*(r["platforms"] for r in matched if r["platforms"])) if matched else set()
                    per_path_plats.append(plats if plats else None)
                    defers = set().union(*(r["defer_checks"] for r in matched if r["defer_checks"])) if matched else set()
                    per_path_defer.append(defers)
                self.module_platforms[mid] = (
                    set().union(*per_path_plats) if per_path_plats and all(p is not None for p in per_path_plats) else None
                )
                self.module_deferred[mid] = set.intersection(*per_path_defer) if per_path_defer else set()

    def platform_allows(self, check, modules):
        """False when `check` is restricted to platforms disjoint from all private platform-scoped `modules`."""
        c_plats = check_platforms(self.catalog[check])
        if not c_plats or not modules:
            return True
        active = set()
        for mid in modules:
            if mid not in self.private_modules or self.module_platforms.get(mid) is None:
                return True
            active |= self.module_platforms[mid]
        return bool(c_plats & active)

    def _has_narrow_within_group(self, mid, container):
        """True when every changed file of private module `mid` matches an active test_group `within` `container`."""
        paths = self.changed.get(mid, ())
        if not paths:
            return False
        priv_checks = set(self.modules[mid]["private_checks"])
        groups = [
            group for group in self.modules[mid].get("test_groups", ())
            if self.catalog[group["check"]].get("within") == container
            and (group["check"] in priv_checks or group["kind"] in ("consumer", "linked"))
            and self.platform_allows(group["check"], {mid})
        ]
        return bool(groups) and all(
            any(matches(glob, p) for group in groups for glob in group["inputs"])
            for p in paths
        )

    def is_deferred_by_routes(self, check, modules):
        """True when every reaching module is proven-private and defers `check` via file_routes or a narrow `within` group."""
        return bool(modules) and all(
            mid in self.private_modules and (
                check in self.module_deferred.get(mid, ())
                or (check in self.modules[mid]["integration"]
                    and check not in self.modules[mid]["private_checks"]
                    and self._has_narrow_within_group(mid, check))
            )
            for mid in modules
        )

    def read_changes(self):
        self.ownership = {path: owners(self.manifest, path) for path in self.snapshot.paths}
        if MANIFEST in self.snapshot.paths:
            before_m, after_m = self._read_text_pair(MANIFEST)
            self.additive_manifest = trigger_guards.classify_manifest_diff(
                before_m, after_m, self.manifest, self.current.nodes
            )
        for path, found in self.ownership.items():
            if not found:
                lost = "" if path in self.graph.files else \
                    " and is gone, so its former owner and consumers are unknown"
                self.escalate(f"{path} has no owner in {MANIFEST}{lost}")
            for name in found:
                self.changed[name].append(path)
                if self.modules[name]["escalate"]:
                    if path == MANIFEST and self.additive_manifest is not None:
                        self.reached.add(path)
                    else:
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
            if path == MANIFEST and self.additive_manifest is not None:
                for mid, edge in self.additive_manifest["added_consumers"]:
                    self.added_consumer_nodes.add(edge["node"])
                    direct.setdefault(
                        edge["node"],
                        Edge("declared", f"added consumer on {mid}: {edge['reason']}"),
                    )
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
                allowed_nodes = {node for node in self.modules[name]["projects"] if "#" not in node}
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
            source = self.full_by_module if is_integration else self.by_module
            for node in item["projects"]:
                hit = (node in self.edited or node in self.added_consumer_nodes) \
                    if item["on"] == "direct" else node in target_chains
                loaded = {name: apps for (name, suite), apps in self.loaded_only.items() if suite == node}
                for apps in loaded.values() if item["suite"] else ():
                    for app, chain in apps.items():
                        self.add_cases(item["id"], f"loads {Path(app).stem}", item["fixture_cases"][app], describe(chain))
                if not hit:
                    continue
                reaching = [m for m, chains in sorted(source.items()) if node in chains and m not in loaded]
                allowed_mods = [m for m in reaching if self.platform_allows(item["id"], {m})]
                if not allowed_mods:
                    continue
                deferred_only = not is_integration and self.is_deferred_by_routes(item["id"], allowed_mods)
                for m in allowed_mods:
                    reason = describe(source[m][node])
                    if deferred_only:
                        if not item["suite"]:
                            self.select(item["id"], reason, required=False)
                    elif item["suite"]:
                        self.whole[item["id"]].add(reason)
                    else:
                        self.select(item["id"], reason)
            for path in self.snapshot.paths:
                if any(matches(glob, path) for glob in item["inputs"]):
                    if self.platform_allows(item["id"], set(self.ownership.get(path, ()))):
                        self.select(item["id"], path)
                    self.reached.add(path)
        for name, module in self.modules.items():
            paths = self.changed.get(name, [])
            hits = [describe(self.full_chains[node]) for node in module["projects"] if node in self.full_chains]
            is_private = name in self.private_modules
            priv_checks = set(module["private_checks"])
            reaching_mods = ({name} if paths else {
                m for m, chains in self.full_by_module.items()
                if any(node in chains for node in module["projects"])
            })
            for check in module["checks"] if paths else ():
                if self.platform_allows(check, {name}):
                    self.select(check, f"{paths[0]} belongs to {name}", required=True)
                self.reached.update(paths)
            for check in module["integration"] if paths or hits else ():
                if not self.platform_allows(check, reaching_mods):
                    continue
                # A module that only a private edit of another one could reach is not affected yet.
                untouched = not paths and not any(node in self.chains for node in module["projects"])
                req = False if untouched or (is_private and check not in priv_checks) else None
                self.select(check, f"{paths[0]} belongs to {name}" if paths else hits[0], required=req)
                self.reached.update(paths)
            if is_private and paths:
                for route in module.get("file_routes", ()):
                    matched = [path for path in paths if any(matches(glob, path) for glob in route["inputs"])]
                    if not matched:
                        continue
                    reason = f"{matched[0]}: file route {route['id']}" + (f" ({route['note']})" if route["note"] else "")
                    for check in route["checks"]:
                        if self.catalog[check]["suite"]:
                            self.whole[check].add(reason)
                        else:
                            self.select(check, reason, required=True)
                    for check in route["integration"]:
                        if self.platform_allows(check, {name}):
                            self.select(check, reason, required=False)
                    self.reached.update(matched)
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
                        if not self.platform_allows(check, {name}):
                            continue
                        if self.catalog[check]["suite"]:
                            self.whole[check].add(reason)
                        else:
                            self.select(check, reason)
                    self.reached.update(matched)
        self.select_additive_manifest()
        self.select_test_source_selftests()

    def select_additive_manifest(self):
        if self.additive_manifest is None:
            return
        self.select("validation.selftest", f"{MANIFEST}: additive manifest edit", required=True)
        self.select("validation.boundaries", f"{MANIFEST}: additive manifest edit", required=True)
        for mid, ck in self.additive_manifest["added_checks"]:
            reason = f"{MANIFEST}: added check {ck} on {mid}"
            if self.catalog[ck]["suite"]:
                self.whole[ck].add(reason)
            else:
                self.select(ck, reason, required=True)
        for mid, ck in self.additive_manifest["added_integration"]:
            self.select(ck, f"{MANIFEST}: added integration check {ck} on {mid}", required=None)
        for mid, edge in self.additive_manifest["added_consumers"]:
            target_mod = self.node_module.get(edge["node"])
            if target_mod and target_mod in self.modules:
                reason = f"{MANIFEST}: added consumer {edge['node']} on {mid}"
                for ck in self.modules[target_mod]["checks"]:
                    if self.catalog[ck]["suite"]:
                        self.whole[ck].add(reason)
                    else:
                        self.select(ck, reason, required=True)

    def select_test_source_selftests(self):
        if "validation.selftest" not in self.catalog or "validation.test-sources" not in self.catalog:
            return
        for path in self.snapshot.paths:
            if not (path.startswith("tests/") and path.endswith(".cs")):
                continue
            before_text, after_text = self._read_text_pair(path)
            reason = trigger_guards.test_source_needs_full_selftest(
                path, before_text, after_text, self.prior, self.current
            )
            if reason:
                self.select("validation.selftest", f"{path}: {reason}", required=True)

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
            # scanners in Ravia.Tools.Tests) defer to integration on proven-private body-only edits.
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
        baseline = self.snapshot.baseline.report()
        notes = [baseline_status_note(baseline)]
        for mid in sorted(self.changed):
            if self.changed[mid] and self.modules[mid].get("note"):
                notes.append(f"{mid}: {self.modules[mid]['note']}")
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
    """Only a removed file, an edited build file, or an edited C# test file can have lost an edge."""
    return any(path not in tree.files or path.endswith(graph.BUILD_FILES)
               or posixpath.basename(path) == "Cargo.toml"
               or (path.startswith("tests/") and path.endswith(".cs"))
               for path in snapshot.paths)


def needs_prior_manifest(snapshot):
    """True when `tools/validation/modules.json` changed and must be diffed against the base commit."""
    return MANIFEST in snapshot.paths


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
        if snapshot.baseline.sha and (
                needs_prior(snapshot, tree) or needs_surface_diff(snapshot, manifest)
                or needs_prior_manifest(snapshot)):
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
