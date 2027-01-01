"""Schema normalization, platform classification, and ownership helpers for `modules.json`."""

import json
from pathlib import Path
import re

import graph
from graph import matches

SCHEMA_VERSION = 1
MANIFEST = "tools/validation/modules.json"
CHECK_DEFAULTS = {
    "stage": "task", "cwd": ".", "tools": [], "configuration": None, "native_mode": None,
    "features": [], "framework": None, "rid": None, "platforms": [], "outputs": [], "depends": [], "note": None,
    "projects": [], "inputs": [], "on": "affected", "suite": False, "filtered_command": None,
    "covered_by": None, "within": None, "supersedes": [], "depends_for": {}, "projects_from": None,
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
                   "test_groups": [], "file_routes": [], "escalate": None, "layer": None, "owner": None, "note": None,
                   "allowed_dependencies": [], "contract_inputs": [], "private_inputs": [],
                   "private_checks": [], "sibling_edges": [], "fixtures": [], "suite_budget": None}
EDGE_DEFAULTS = {"from": None, "inputs": None}
SIBLING_EDGE_DEFAULTS = {"inputs": None, "checks": []}
FILE_ROUTE_DEFAULTS = {"checks": [], "quick_checks": [], "integration": [], "defer_checks": [], "platforms": [], "note": None}
# What a test suite uses, without headroom. suite_budgets.py compares it with the graph. references: the projects it
# names, by kind of edge, left out only while legacy_edges.json lists them. indirect: what those bring along.
# temporary: sample or test projects to remove. reason: why it has more direct references than the limit.
BUDGET_DEFAULTS = {"references": None, "indirect": [], "data": [], "build_triggers": [], "temporary": [], "reason": None}
FIXTURE_DEFAULTS = {"build_check": None, "outputs": [], "note": None}
PACKAGE_VARIANT_DEFAULTS = {"lint_check": None, "coverage_check": None}
# focus: the closest cases, chosen when the whole suite is not needed anyway. consumer: cases of a real consumer
# that check the contract behind this code, so a private edit needs them too.
GROUP_KINDS = {"focus", "consumer", "linked"}
STAGES = {"task", "integration", "full", "prerequisite"}
PLATFORMS = frozenset({"macos", "ios", "android", "linux", "windows", "web"})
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


def check_platforms(item):
    """Target platform tags for a check, or empty set when portable/host-generic."""
    if item.get("platforms"):
        return set(item["platforms"])
    plats = set()
    rid = (item.get("rid") or "").lower()
    fw = (item.get("framework") or "").lower()
    cid = item["id"].lower()
    if rid and rid != "host":
        for tok in re.split(r"[,\s]+", rid):
            if "ios" in tok:
                plats.add("ios")
            elif "android" in tok:
                plats.add("android")
            elif tok.startswith(("osx", "macos")):
                plats.add("macos")
            elif tok.startswith("win"):
                plats.add("windows")
            elif tok.startswith("linux"):
                plats.add("linux")
            elif "wasm" in tok or "browser" in tok:
                plats.add("web")
    for tag in ("ios", "android", "macos", "windows", "linux"):
        if f"-{tag}" in fw:
            plats.add(tag)
    if not plats:
        for prefix, tag in (("android.", "android"), ("build.android", "android"), ("aot.mobile-android", "android"),
                            ("ios.", "ios"), ("build.ios", "ios"), ("aot.mobile-ios", "ios"),
                            ("macos.", "macos"), ("test.macos", "macos"),
                            ("windows.", "windows"), ("build.windows", "windows"), ("test.windows", "windows"),
                            ("linux.", "linux"), ("build.linux", "linux"), ("test.linux", "linux")):
            if cid.startswith(prefix):
                plats.add(tag)
    return plats


def check_platform_list(values, where):
    check_string_list(values, where)
    unknown = set(values) - PLATFORMS
    if unknown:
        raise ManifestError(f"{where}: unknown platforms {sorted(unknown)}")


def allowed_skips(entries):
    """Tests that may be skipped, by full name. Each needs a reason that a reader can check."""
    for entry in entries:
        if set(entry) != {"test", "reason"} or not all(str(entry[key]).strip() for key in entry):
            raise ManifestError(f"allowed_skips needs a test and a reason: {entry}")
    return {entry["test"]: entry["reason"] for entry in entries}


def suite_budget(entry, where):
    if entry is None:
        return None
    if not isinstance(entry, dict):
        raise ManifestError(f"{where} must be an object")
    budget = with_defaults(entry, BUDGET_DEFAULTS, (), where)
    for name in ("indirect", "data", "build_triggers"):
        check_string_list(budget[name], f"{where}.{name}")
    if budget["reason"] is not None and not str(budget["reason"]).strip():
        raise ManifestError(f"{where}.reason must not be blank")
    if budget["references"] is not None:
        if not isinstance(budget["references"], dict):
            raise ManifestError(f"{where}.references must list targets by kind of edge")
        for kind, targets in budget["references"].items():
            check_string_list(targets, f"{where}.references.{kind}", allow_empty=False)
    for item in budget["temporary"]:
        if set(item) != {"target", "owner", "removal_step"} or not all(str(text).strip() for text in item.values()):
            raise ManifestError(f"{where}.temporary needs a target, an owner and a removal_step: {item}")
    check_string_list([item["target"] for item in budget["temporary"]], f"{where}.temporary")
    return budget


def covering_chain(catalog, check_id):
    """Return transitive `covered_by` ancestors for `check_id` from nearest to outermost (cycle-safe)."""
    chain, seen = [], {check_id}
    cur = check_id
    while True:
        spec = catalog.get(cur)
        cov = spec.get("covered_by") if isinstance(spec, dict) else None
        if not cov or cov in seen:
            break
        chain.append(cov)
        seen.add(cov)
        cur = cov
    return chain


def superseding_checks(catalog, check_id):
    """Return transitive check IDs that declare `supersedes` covering `check_id` (cycle-safe)."""
    direct = {}
    for cid, spec in catalog.items():
        if not isinstance(spec, dict):
            continue
        for sub in spec.get("supersedes") or ():
            direct.setdefault(sub, []).append(cid)
    found, queue = [], list(direct.get(check_id, ()))
    seen = {check_id}
    while queue:
        nxt = queue.pop(0)
        if nxt in seen:
            continue
        seen.add(nxt)
        found.append(nxt)
        queue.extend(direct.get(nxt, ()))
    return found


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
            check_platform_list(item["platforms"], f"{item['id']}.platforms")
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
        module["suite_budget"] = suite_budget(module["suite_budget"], f"{module['id']}.suite_budget")
        module["consumers"] = [with_defaults(edge, EDGE_DEFAULTS, ("node", "reason"), module["id"])
                               for edge in module["consumers"]]
        for edge in module["consumers"]:
            if not isinstance(edge["node"], str) or not edge["node"].strip():
                raise ManifestError(f"{module['id']}.consumers: node must be a non-empty string")
            if not isinstance(edge["reason"], str) or not edge["reason"].strip():
                raise ManifestError(f"{module['id']}.consumers: reason must be a non-empty string")
            if edge["from"] is not None and (not isinstance(edge["from"], str) or not edge["from"].strip()):
                raise ManifestError(f"{module['id']}.consumers: from must be a non-empty string")
            if edge["inputs"] is not None:
                check_string_list(edge["inputs"], f"{module['id']}.consumers.inputs", allow_empty=False)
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
        module["file_routes"] = [
            with_defaults(route, FILE_ROUTE_DEFAULTS, ("id", "inputs"), f"{module['id']}.file_routes")
            for route in module["file_routes"]]
        seen_routes = set()
        for route in module["file_routes"]:
            rid = route["id"]
            if not isinstance(rid, str) or not rid.strip() or rid in seen_routes:
                raise ManifestError(f"{module['id']}.file_routes: duplicate or blank id {rid!r}")
            seen_routes.add(rid)
            check_string_list(route["inputs"], f"{module['id']}.{rid}.inputs", allow_empty=False)
            for field_name in ("checks", "quick_checks", "integration", "defer_checks"):
                check_string_list(route[field_name], f"{module['id']}.{rid}.{field_name}")
            check_platform_list(route["platforms"], f"{module['id']}.{rid}.platforms")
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
    raw_graph = data.get("graph", {})
    if not isinstance(raw_graph, dict):
        raise ManifestError("graph must be an object")
    raw_cond_imports = raw_graph.get("conditional_imports", {})
    if not isinstance(raw_cond_imports, dict):
        raise ManifestError("graph.conditional_imports must be an object")
    cond_imports = {}
    for target, spec in raw_cond_imports.items():
        if not isinstance(target, str) or not target.strip() or not isinstance(spec, dict):
            raise ManifestError(f"graph.conditional_imports[{target!r}] must be an object")
        entry = with_defaults(spec, {}, ("from", "condition", "importers", "reason"),
                              f"graph.conditional_imports[{target}]")
        for field_name in ("from", "condition", "reason"):
            if not isinstance(entry[field_name], str) or not entry[field_name].strip():
                raise ManifestError(
                    f"graph.conditional_imports[{target}].{field_name} must be a non-empty string")
        check_string_list(entry["importers"], f"graph.conditional_imports[{target}].importers",
                          allow_empty=False)
        cond_imports[target] = entry
    graph_cfg = {**raw_graph, "conditional_imports": cond_imports}
    manifest = {"schema_version": SCHEMA_VERSION, "solution": data["solution"], "full": data["full"],
                "full_integration": data.get("full_integration", []),
                "templates": data.get("templates", {}), "graph": graph_cfg,
                "quick_suites": data.get("quick_suites", {}),
                "allowed_skips": allowed_skips(data.get("allowed_skips", [])),
                "package_feature_inventory": package_feature_inventory,
                "fixtures": fixtures, "checks": checks, "modules": modules}
    named = [*manifest["full"], *manifest["full_integration"], *manifest["templates"].values()]
    for item in checks.values():
        check_string_list(item["supersedes"], f"{item['id']}.supersedes")
        if item["id"] in item["supersedes"]:
            raise ManifestError(f"{item['id']}: supersedes cannot reference self")
        named += [*item["depends"], *item["supersedes"],
                  *(name for names in item["depends_for"].values() for name in names),
                  *filter(None, (item["covered_by"], item["within"]))]
        if item["covered_by"]:
            cur, seen_cov = item["id"], {item["id"]}
            while cur in checks and checks[cur]["covered_by"]:
                nxt = checks[cur]["covered_by"]
                if nxt in seen_cov:
                    raise ManifestError(f"{item['id']}: covered_by cycle through {nxt}")
                seen_cov.add(nxt)
                cur = nxt
        if item["supersedes"]:
            stack = list(item["supersedes"])
            seen_sup = {item["id"]}
            while stack:
                nxt = stack.pop()
                if nxt == item["id"]:
                    raise ManifestError(f"{item['id']}: supersedes cycle")
                if nxt in seen_sup or nxt not in checks:
                    continue
                seen_sup.add(nxt)
                stack.extend(checks[nxt]["supersedes"])
        unknown_fixtures = set(item["fixtures"]) - set(fixtures)
        if unknown_fixtures:
            raise ManifestError(f"{item['id']}: unknown fixtures {sorted(unknown_fixtures)}")
    for module in modules:
        mid = module["id"]
        named += [*module["checks"], *module["integration"], *module["private_checks"],
                  *(g["check"] for g in module["test_groups"]),
                  *(ck for r in module["file_routes"]
                    for fn in ("checks", "quick_checks", "integration", "defer_checks") for ck in r[fn])]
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


def covers(module, path):
    return (any(matches(glob, path) for glob in module["inputs"])
            and not any(matches(glob, path) for glob in module["except"]))


def owners(manifest, path):
    return [module["id"] for module in manifest["modules"] if covers(module, path)]
