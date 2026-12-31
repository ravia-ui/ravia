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
REVIEWED = frozenset("""
    9a38e2a3f95c
    6cd59ab3e14e
    fa45df5ba7b8
    74e10b867755
    321f5a9c4e99
    265a74ddfa96
    d69a2e5c4c9a
    7a8c0768ba34
    5896db263094
    cdf438fc2348
    d400eb24e052
    bcf5394e2629
    26e3d032d8e5
    7640df94cd96
    a468bed9a955
    c7d2fae3e1a0
    8a6db082dccf
    f076ea375962
    656c634ce022
    a61fc5ee01ef
    5920f178e6ed
    571c0702192c
    f746dd1be7ed
    e74deedb1021
    8e43642fcea2
    00a70698e0e5
    049b9b749e5c
    04b66d387e1e
    88459598ca7c
    132d5a684ac9
    6252e0467a2d
    b0140ef4c85a
    3f7567ac98cd
    318f50e087a5
    7b4f4da5c3c8
    889cd7cb22ab
    d49e0c950dd4
    f8e6d5d7e79b
    996160c7f578
    0d705ebb91a7
    2cd0f2548e5f
    6efd73deaca5
    8c2e6170a7d1
    5ac885cad1e7
    177d39790615
    4e393c34cb3a
    172332c19327
    6c0b320d8dc6
    7338df4f8c21
    a9d3cb6adc06
    aaa600808730
    ad310e320188
    2fb31f0d7246
    4ba6ea168605
    33f955cc79c6
    86c676fe13f3
    719a8c66d6ca
    b8448ce0853e
    4548c328cd9c
""".split())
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
