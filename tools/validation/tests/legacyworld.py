"""A small repository on disk with the kinds of edges that the legacy list and the suite budgets describe."""

import json
from pathlib import Path
import sys
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from gitfixture import Repo
import graph
import inventory_audit
import legacy_edges
import planner

FIXTURES = "tests/Ravia.Three.Tests/Loaders/Fixtures"
FONT = "samples/Ravia.Samples.M4b/assets/fonts/RaviaDisplay.ttf"
READER = "native/engine/src/tests/reader.rs"
UP = "../../../../"
MANIFEST = "tools/validation/modules.json"


def project(*references, test=False, kind=""):
    items = "".join(f'<ProjectReference Include="{path}" {kind} />' for path in references)
    flag = "<PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup>" if test else ""
    return f'<Project Sdk="Microsoft.NET.Sdk">{flag}<ItemGroup>{items}</ItemGroup></Project>'


def csproj(name, top="src"):
    return f"{top}/{name}/{name}.csproj"


def suite(name, budget, dependencies=(), **fields):
    return {"id": name, "layer": "Tests & Verification", "owner": "B", "inputs": [f"tests/{name}/**"],
            "projects": [csproj(name, "tests")], "allowed_dependencies": list(dependencies),
            "suite_budget": budget, **fields}


class World:
    """Ravia.Tests and Ravia.Pure.Tests use Ravia.A, and one native test reads a font and two fixtures."""

    def __init__(self, test):
        self.repo = Repo(test)
        self.projects = []
        self.add(csproj("Ravia.A"), project())
        self.add(csproj("Ravia.B"), project())
        self.add(csproj("Ravia.Samples.M1", "samples"), project())
        self.add(csproj("Ravia.Tests", "tests"), project("../../src/Ravia.A/Ravia.A.csproj", test=True))
        self.add(csproj("Ravia.Pure.Tests", "tests"), project("../../src/Ravia.A/Ravia.A.csproj", test=True))
        self.write("native/Cargo.toml", '[workspace]\nmembers = ["engine"]\n')
        self.write("native/engine/Cargo.toml", '[package]\nname = "engine"\n')
        self.write(READER, f'const FONT: &[u8] = include_bytes!("{UP}{FONT}");\n'
                           f'const ONE: &[u8] = include_bytes!("{UP}{FIXTURES}/one.glb");\n')
        for path in (FONT, f"{FIXTURES}/one.glb", f"{FIXTURES}/two.glb", f"{FIXTURES}/three.glb"):
            self.write(path)
        self.modules = {
            "code": {"id": "code", "layer": "Ravia UI Runtime", "owner": "B", "projects": [csproj("Ravia.A")],
                     "inputs": ["src/**", "native/**", "tools/**", "*", "tests/Ravia.Three.Tests/**"]},
            "other": {"id": "other", "layer": "Ravia UI Runtime", "owner": "B", "inputs": ["other/**"],
                      "projects": [csproj("Ravia.B")]},
            "samples": {"id": "samples", "layer": "Applications", "owner": "B", "inputs": ["samples/**"],
                        "projects": [csproj("Ravia.Samples.M1", "samples")]},
            "Ravia.Tests": suite("Ravia.Tests", {}, ["code"]),
            "Ravia.Pure.Tests": suite("Ravia.Pure.Tests", {"references": {"reference": [csproj("Ravia.A")]}}, ["code"])}
        self.edges = [
            self.edge("FE-01", csproj("Ravia.Tests", "tests"), csproj("Ravia.A"), "reference"),
            self.edge("FE-06", READER, FONT, "file"),
            self.edge("FE-07", READER, f"{FIXTURES}/one.glb", "file")]
        for name, value in (("REVIEWED", set()), ("SOURCE_READS", {})):
            patch = mock.patch.object(legacy_edges, name, value)
            patch.start()
            test.addCleanup(patch.stop)
        self.review()

    def review(self):
        """Accepts exactly the listed edges, as a reviewer does with the fingerprints."""
        legacy_edges.REVIEWED.clear()
        legacy_edges.REVIEWED.update(map(legacy_edges.fingerprint, self.edges))

    @staticmethod
    def edge(name, source, target, kind, **fields):
        return {"id": name, "from": source, "to": target, "kind": kind, "owner": "A", "removal_step": "W1", **fields}

    @property
    def root(self):
        return self.repo.root

    def write(self, path, text="content\n"):
        self.repo.write(path, text)

    def add(self, path, text):
        self.write(path, text)
        self.projects = sorted({*self.projects, path})

    def load(self):
        """(manifest, tree, graph) of the files as they are now."""
        self.write("RaviaUi.slnx", "<Solution>" + "".join(f'<Project Path="{p}" />' for p in self.projects) + "</Solution>")
        self.write(legacy_edges.LIST, json.dumps({"edges": self.edges}))
        self.write(MANIFEST, json.dumps({
            "schema_version": 1, "solution": "RaviaUi.slnx", "full": ["ci"],
            "checks": [{"id": "ci", "stage": "full", "command": ["make", "ci"]}],
            "modules": list(self.modules.values())}))
        manifest, tree = planner.load_manifest(self.root), graph.work_tree(self.root)
        return manifest, tree, graph.build(tree, manifest)

    def forbidden(self, g=None):
        """What the inventory reports."""
        g = g or self.load()[2]
        return inventory_audit.detect_forbidden_edges(
            self.root, g, inventory_audit.audit_hidden_builds_and_fixtures(self.root, g))
