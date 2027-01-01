"""Compares the forbidden edges that the repository still has with the reviewed list in `legacy_edges.json`.

Every entry names one exact edge. Counts never matter: an edge that is not in the list fails, and so does an entry
that no longer matches an edge. The inventory and the boundary check both use this comparison. An empty list
therefore means that no such edge may exist.

The list may only shrink. REVIEWED holds the fingerprint of every entry, so an edge that arrives together with its own
entry still fails. A removal deletes the entry and its fingerprint, so the edge cannot come back with its old entry.
"""

from collections import Counter
import hashlib
import json
from pathlib import Path
import posixpath

from rust_readers import MANAGED

LIST = "tools/validation/legacy_edges.json"
REVIEWED_IN = "tools/validation/legacy_edges.py"
GENERAL_SUITE = "tests/Ravia.Tests/Ravia.Tests.csproj"
MAX_DIRECT_REFERENCES = 20
SUITE, FONT, FIXTURE = "FE-01", "FE-06", "FE-07"
TARGETS = {FONT: "samples/Ravia.Samples.M4b/", FIXTURE: "tests/Ravia.Three.Tests/"}
MEANING = {SUITE: "reference of the general test suite", FONT: "native test reads a sample asset",
           FIXTURE: "native test reads a managed test fixture",
           "FE-NEW-ASSET": "native crate reads a file of a managed project"}
# Reads of managed source projects that are not debt: (reader, target) -> reason.
SOURCE_READS = {
    ("native/ravia_native/src/tests_m5a.rs", "src/Ravia.Testing/Assets/RaviaGoldenSans-Regular.ttf"):
        "The engine test shapes text with the font that Ravia.Testing ships for golden images, so both use the same bytes",
}
REVIEWED = frozenset()
FIELDS = {"id", "from", "to", "kind", "owner", "removal_step"}


class LegacyListError(ValueError):
    """The list is missing or unreadable, so no edge can be accepted."""


def load(root):
    try:
        data = json.loads((Path(root) / LIST).read_text(encoding="utf-8"))
        entries = data["edges"]
    except (OSError, ValueError, KeyError, TypeError) as exc:
        raise LegacyListError(f"{LIST} cannot be used: {exc!r}") from exc
    if not isinstance(entries, list):
        raise LegacyListError(f"{LIST}: edges must be a list")
    return entries


def key(edge):
    return edge["id"], edge["from"], edge["to"], edge["kind"], tuple(edge.get("members", ()))


def fingerprint(edge):
    return hashlib.sha256(json.dumps(key(edge)).encode()).hexdigest()[:12]


def defect(entry):
    """Why an entry of the list is not one exact edge, or None."""
    if not isinstance(entry, dict) or set(entry) - {"members"} != FIELDS:
        return f"needs exactly the fields {sorted(FIELDS)}, and members for a folder"
    if not all(isinstance(entry[name], str) and entry[name].strip() for name in FIELDS):
        return "has a blank or non-text field"
    if entry["id"] not in (SUITE, *TARGETS):
        return "has an unknown id"
    for name in ("from", "to"):
        if entry[name] != posixpath.normpath(entry[name]) or entry[name].startswith(("/", "..")) or "\\" in entry[name]:
            return f"has a path that is not normalized: {entry[name]}"
    if entry["id"] in TARGETS and not entry["to"].startswith(TARGETS[entry["id"]]):
        return f"must point into {TARGETS[entry['id']]}"
    members = entry.get("members")
    if (entry["kind"] == "directory") != (members is not None):
        return "must list members exactly when it reads a folder"
    if members is not None and (not isinstance(members, list) or not members
                                or not all(isinstance(name, str) and name for name in members)
                                or members != sorted(set(members))):
        return "must list its members sorted and once each"
    return None


def declared(item):
    return (item["reader"], item["target"]) in SOURCE_READS


def unused_source_reads(assets):
    used = {(item["reader"], item["target"]) for item in assets}
    return [{"id": "FE-NEW-ASSET", "from": reader, "to": target, "kind": "file", "origin": [], "owner": "Unassigned",
             "removal_step": "Immediate", "status": "stale", "detail": "is declared in SOURCE_READS but no longer read"}
            for reader, target in sorted(SOURCE_READS.keys() - used)]


def lists_references(frozen):
    """Whether the list still has references of the general suite, and so stands in for the references in its budget."""
    return any(isinstance(entry, dict) and entry.get("id") == SUITE for entry in frozen)


def observe(g, assets, frozen):
    """The forbidden edges of the repository. `assets` comes from `rust_readers.scan`."""
    references = g.references.get(GENERAL_SUITE, {})
    edges = [{"id": SUITE, "from": GENERAL_SUITE, "to": target, "kind": edge.kind, "origin": [edge.via]}
             for target, edge in sorted(references.items())] \
        if lists_references(frozen) or len(references) > MAX_DIRECT_REFERENCES else []
    for item in assets:
        if (item["target"] + "/").startswith(MANAGED) and (item["problems"] or not declared(item)):
            name = next((name for name, top in TARGETS.items() if (item["target"] + "/").startswith(top)), "FE-NEW-ASSET")
            edges.append({"id": name, "from": item["reader"], "to": item["target"], "kind": item["input_kind"],
                          **({"members": item["members"]} if item["input_kind"] == "directory" else {}),
                          "origin": item["literals"], "problems": item["problems"]})
    return edges


def compare(observed, frozen):
    """Every edge and entry with a status. Only `existing` is acceptable."""
    result, accepted = [], {}

    def add(edge, status, detail=None):
        result.append({"owner": "Unassigned", "removal_step": "Immediate", "origin": [], **edge,
                       "status": status, "detail": detail})
    for entry in frozen:
        problem = defect(entry)
        if problem:
            shown = entry if isinstance(entry, dict) else {}
            add({name: str(shown.get(name, "?")) for name in ("id", "from", "to", "kind")}, "malformed", problem)
        elif key(entry) in accepted:
            add(entry, "duplicate", "is listed more than once")
        elif fingerprint(entry) not in REVIEWED:
            add(entry, "unreviewed", f"is not among the REVIEWED edges in {REVIEWED_IN}, and the list may only shrink")
        else:
            accepted[key(entry)] = entry
    seen = Counter(key(edge) for edge in observed)
    for edge in observed:
        entry = accepted.get(key(edge))
        problems = list(edge.get("problems", ()))
        if seen[key(edge)] > 1:
            problems.append("was found more than once")
        edge = {name: value for name, value in edge.items() if name != "problems"}
        if entry:
            edge = {**edge, "owner": entry["owner"], "removal_step": entry["removal_step"]}
        if problems:
            add(edge, "invalid", "; ".join(problems))
        else:
            add(edge, "existing" if entry else "new")
    for found, entry in accepted.items():
        if found not in seen:
            add(entry, "stale", f"no longer matches an edge, so delete it from {LIST} "
                                f"and {fingerprint(entry)} from REVIEWED in {REVIEWED_IN}")
    for mark in sorted(REVIEWED - set(map(fingerprint, accepted.values()))):
        add({"id": "REVIEWED", "from": REVIEWED_IN, "to": mark, "kind": "fingerprint"}, "leftover",
            f"matches no usable entry of {LIST}. If the entry was removed, delete {mark} from REVIEWED too")
    return result


def describe(edge):
    """One line for a report."""
    members = f" [{', '.join(edge['members'])}]" if edge.get("members") else ""
    origin = f", from {' and '.join(edge['origin'])}" if edge["origin"] else ""
    detail = f": {edge['detail']}" if edge["detail"] else ""
    kind = ", ".join(filter(None, (edge["kind"], MEANING.get(edge["id"]))))
    title = {"new": "New forbidden edge", "invalid": "Unreadable forbidden edge", "stale": "Stale legacy entry",
             "unreviewed": "Unreviewed legacy entry", "duplicate": "Duplicate legacy entry", "malformed": "Malformed legacy entry",
             "leftover": "Leftover legacy fingerprint"}[edge["status"]]
    return (f"{title} {edge['id']} ({kind}{origin}): "
            f"{edge['from']} -> {edge['to']}{members}{detail}")


def debt(edges):
    """(groups, exact edges) still accepted. All references of the general suite are one group."""
    existing = [edge for edge in edges if edge["status"] == "existing"]
    return len({SUITE if edge["id"] == SUITE else key(edge) for edge in existing}), len(existing)
