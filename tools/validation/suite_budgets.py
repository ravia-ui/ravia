"""Checks that every test suite uses exactly the dependencies, data and builds that `modules.json` declares for it.

A budget names each item and has no headroom. A new dependency needs a reviewed change of the budget, and a removed
one leaves it in the same change, so its place cannot be used again. The modules that a suite may reach are its
`allowed_dependencies`. While `legacy_edges.json` lists the references of the general suite, its budget leaves them out.
"""

from collections import defaultdict, deque
from pathlib import Path

import coverage
from graph import matches
import hidden_work
import integration_groups
from legacy_edges import GENERAL_SUITE, LIST, MAX_DIRECT_REFERENCES, lists_references

SHARED = ("samples/", "tests/")
# Projects that make the build of an app or a test build and copy the native engine first.
ENGINE_USERS = {f"src/{name}/{name}.csproj" for name in ("Ravia.Gpu", "Ravia.Host", "Ravia.Testing")}
# Reviewed exceptions from MAX_DIRECT_REFERENCES. Such a suite also needs a reason in its budget.
LIMITS = {"tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj": 21}
# Suites of one feature, with what they may reference besides their feature, its Apple adapter and FEATURE_BASE. Nothing
# else, whatever the budget says. Ravia.Host brings the managed wrapper Ravia.Gpu, which nothing else may bring, also not their adapter.
FEATURES = {"Audio": (), "Billing": (), "Camera": ("Ravia.Host",), "MapLibre": ("Ravia.Maps",), "Maps": (), "PushNotifications": (), "Video": (), "WebView": ("Ravia.Host",)}
FEATURE_BASE = ("Ravia", "Ravia.Bridge", "Ravia.Compiler", "Ravia.Analyzers")
BUILD_EDGES = {"crate", "build order", "build task", "tool"}


def suites(root, g):
    """Test projects, by name or by their IsTestProject setting."""
    return sorted(node for node in g.nodes if node.endswith(".csproj") and (
        node.startswith("tests/") and node.endswith(".Tests.csproj") or coverage.is_test_csproj(Path(root) / node)))


def managed_only(manifest):
    return {node for check in manifest["checks"].values()
            if check["suite"] and check["native_mode"] == "ManagedOnly" for node in check["projects"]}


def route(g, suite, target):
    """The shortest chain of references from a suite to a project."""
    queue, seen = deque([[suite]]), {suite}
    while queue:
        chain = queue.popleft()
        if chain[-1] == target:
            return " -> ".join(chain)
        for node in sorted(set(g.references.get(chain[-1], {})) - seen):
            seen.add(node)
            queue.append([*chain, node])
    return suite


def measure(g, suite, managed_only=False):
    """What the suite uses now, in the form of a budget. A ManagedOnly run builds no engine."""
    references = g.references.get(suite, {})
    by_kind = defaultdict(list)
    for target, edge in sorted(references.items()):
        by_kind[edge.kind].append(target)
    inputs = {path: edges[suite].kind for table in (g.exact, g.globs) for path, edges in table.items() if suite in edges}
    data = {path for path, kind in inputs.items() if kind.startswith("linked ") and path not in g.nodes}
    home = suite.rpartition("/")[0] + "/"
    data |= {"/".join(reader.target.split("/")[:2]) + "/**" for reader in (*g.readers, *g.other_readers)
             if reader.target.startswith(SHARED) and not (reader.target + "/").startswith(home)
             and (reader.project == suite or any(matches(glob, reader.test) for glob in inputs))}
    # References that only build are listed with their kind.
    builds = {path for path, kind in inputs.items() if kind in BUILD_EDGES and path not in g.nodes}
    if not managed_only and g.prerequisites(suite) & ENGINE_USERS:
        builds.add("native engine")
    if Path(suite).stem == hidden_work.grouped_suite():
        builds.add("builds inside tests")
    return {"references": dict(by_kind), "indirect": sorted(g.prerequisites(suite) - references.keys()),
            "data": sorted(data), "build_triggers": sorted(builds)}


def beyond_feature(g, suite):
    """Projects that the suite of one feature references or reaches, and may not. Other suites have none."""
    feature = Path(suite).stem.removeprefix("Ravia.").removesuffix(".Tests")
    if feature not in FEATURES:
        return []
    allowed = {*FEATURE_BASE, *FEATURES[feature], f"Ravia.{feature}", f"Ravia.{feature}.Apple"}
    reached = g.prerequisites(suite)

    def through_host_alone(node):
        users = {Path(each).stem for each in (suite, *reached) if node in g.references.get(each, {})}
        return Path(node).stem == "Ravia.Gpu" and users == {"Ravia.Host"}
    return sorted(node for node in reached if Path(node).stem not in allowed and not through_host_alone(node))


def difference(name, declared, actual):
    return [*(f"{name} is not declared: {item}" for item in sorted(set(actual) - set(declared))),
            *(f"{name} is declared but no longer used: {item}" for item in sorted(set(declared) - set(actual)))]


def check_suite(suite, module, g, manifest, listed):
    """Problems of one suite. `listed`: legacy_edges.json has its references, and the comparison there checks them."""
    budget = module["suite_budget"]
    if budget is None or not module["allowed_dependencies_declared"]:
        return ["has no suite_budget and allowed_dependencies in modules.json"]
    actual, problems = measure(g, suite, suite in managed_only(manifest)), []
    for name in ("indirect", "data", "build_triggers"):
        problems += difference(name, budget[name], actual[name])
    if listed and budget["references"] is not None:
        problems.append(f"lists its references twice. Leave them out of the budget while {LIST} has them")
    if not listed:
        named = [[f"{target} ({kind})" for kind, targets in references.items() for target in targets]
                 for references in (budget["references"] or {}, actual["references"])]
        problems += difference("reference", *named)
        limit = LIMITS.get(suite, MAX_DIRECT_REFERENCES)
        if len(named[1]) > limit:
            problems.append(f"{len(named[1])} direct references are above its limit of {limit}")
        elif len(named[1]) > MAX_DIRECT_REFERENCES and not budget["reason"]:
            problems.append(f"{len(named[1])} direct references need a reason, because the limit is {MAX_DIRECT_REFERENCES}")
    problems += [f"may not depend on this project, because it tests one feature: {route(g, suite, node)}" for node in beyond_feature(g, suite)]

    declared = [glob for name in module["fixtures"] for glob in manifest["fixtures"][name]["inputs"]]
    shared = {node for node in g.prerequisites(suite)
              if node.startswith(SHARED) and not any(matches(glob, node) for glob in declared)}
    temporary = {item["target"] for item in budget["temporary"]}
    problems += [f"depends on a sample or test project that is neither a fixture nor temporary: {route(g, suite, node)}"
                 for node in sorted(shared - temporary)]
    problems += [f"temporary dependency no longer exists: {node}" for node in sorted(temporary - shared)]
    return problems


def check(root, manifest, g, reached, frozen):
    """Problems of all suites. `reached`: the modules that each module depends on."""
    problems, owner = [], {node: module for module in manifest["modules"] for node in module["projects"]}
    found = suites(root, g)
    for suite in found:
        module = owner.get(suite)
        if module is None:
            problems.append(f"Suite budget: {suite} belongs to no module")
            continue
        if len(set(module["projects"]) & set(found)) > 1:
            problems.append(f"Suite budget: {suite} shares module {module['id']} with another suite")
        issues = check_suite(suite, module, g, manifest, suite == GENERAL_SUITE and lists_references(frozen))
        issues += [f"allowed dependency is no longer used: {name}"
                   for name in sorted(set(module["allowed_dependencies"]) - reached.get(module["id"], set()))]
        problems += [f"Suite budget: {suite} {issue}" for issue in issues]
    for module in manifest["modules"]:
        if module["suite_budget"] is not None and not set(module["projects"]) & set(found):
            problems.append(f"Suite budget: module {module['id']} has a budget but no test suite")
    return problems + integration_groups.check(root, g)
