"""Every test suite declares exactly what it depends on, reads and builds."""

import unittest
import unittest.mock

from legacyworld import World, csproj, project, suite
import legacy_edges
import manifest_schema
import suite_budgets

PURE = csproj("Ravia.Pure.Tests", "tests")
SAMPLE = csproj("Ravia.Samples.M1", "samples")
A, B = (f"../../src/{name}/{name}.csproj" for name in ("Ravia.A", "Ravia.B"))
USES_A = {"reference": [csproj("Ravia.A")]}


class BudgetTests(unittest.TestCase):
    def setUp(self):
        self.world = World(self)

    def problems(self, reached=None):
        manifest, _, g = self.world.load()
        reached = reached or {module["id"]: set(module["allowed_dependencies"]) for module in manifest["modules"]}
        return suite_budgets.check(self.world.root, manifest, g, reached, self.world.edges)

    def assertProblem(self, *parts, **options):
        found = self.problems(**options)
        self.assertTrue(any(all(part in problem for part in parts) for problem in found), found)

    def budget(self, **fields):
        self.world.modules["Ravia.Pure.Tests"]["suite_budget"] = {"references": USES_A, **fields}

    def test_declared_suites_pass(self):
        self.assertEqual([], self.problems())

    def test_new_suite_without_budget_fails_whatever_its_folder(self):
        self.world.add(csproj("Ravia.New.Tests", "tests"), project(A))
        self.world.modules["new"] = suite("Ravia.New.Tests", None, id="new")
        self.assertProblem("Ravia.New.Tests", "has no suite_budget")
        self.world.modules["new"] = suite("Ravia.New.Tests", {"references": USES_A}, ["code"], id="new")
        self.assertEqual([], self.problems())
        self.world.add(csproj("Ravia.Checks"), project(A, test=True))
        self.assertProblem("Ravia.Checks", "belongs to no module")

    def test_added_removed_and_swapped_references_fail_in_a_small_suite(self):
        added = f"reference is not declared: {csproj('Ravia.B')} (reference)"
        removed = f"reference is declared but no longer used: {csproj('Ravia.A')} (reference)"
        for references, expected in (((A, B), [added]), ((), [removed]), ((B,), [added, removed])):
            with self.subTest(references=references):
                self.world.write(PURE, project(*references, test=True))
                self.assertEqual([f"Suite budget: {PURE} {problem}" for problem in expected], self.problems())
        self.world.write(PURE, project(A, test=True, kind='OutputItemType="Analyzer"'))
        self.assertProblem(PURE, f"reference is not declared: {csproj('Ravia.A')} (analyzer)")

    def test_indirect_projects_are_exact(self):
        self.world.add(csproj("Ravia.C"), project())
        self.world.write(csproj("Ravia.A"), project("../Ravia.B/Ravia.B.csproj"))
        self.assertProblem(PURE, f"indirect is not declared: {csproj('Ravia.B')}")
        self.budget(indirect=[csproj("Ravia.B")])
        self.world.modules["Ravia.Tests"]["suite_budget"] = {"indirect": [csproj("Ravia.B")]}
        self.assertEqual([], self.problems())
        self.world.write(csproj("Ravia.A"), project("../Ravia.C/Ravia.C.csproj"))
        self.assertProblem(PURE, f"indirect is not declared: {csproj('Ravia.C')}")
        self.assertProblem(PURE, f"indirect is declared but no longer used: {csproj('Ravia.B')}")

    def test_general_suite_moves_from_the_legacy_list_to_its_budget_and_away(self):
        general, budget = csproj("Ravia.Tests", "tests"), self.world.modules["Ravia.Tests"]
        budget["suite_budget"] = {"references": USES_A}
        self.assertProblem(general, "lists its references twice")
        self.world.edges = self.world.edges[1:]
        self.assertEqual([], self.problems())
        budget["suite_budget"] = {}
        self.assertProblem(general, f"reference is not declared: {csproj('Ravia.A')} (reference)")
        (self.world.root / general).unlink()
        self.world.projects.remove(general)
        budget["projects"] = []
        self.assertProblem("module Ravia.Tests has a budget but no test suite")
        del self.world.modules["Ravia.Tests"]
        self.assertEqual([], self.problems())
        self.world.review()
        self.assertEqual([], [edge for edge in self.world.forbidden() if edge["status"] != "existing"])

    def test_suite_above_the_limit_needs_a_reason(self):
        names = [f"Ravia.C{number}" for number in range(legacy_edges.MAX_DIRECT_REFERENCES + 1)]
        for name in names:
            self.world.add(csproj(name), project())
        self.world.write(PURE, project(*(f"../../{csproj(name)}" for name in names), test=True))
        references = {"reference": [csproj(name) for name in names]}
        self.budget(references=references)
        self.assertProblem(PURE, "21 direct references are above its limit of 20")
        self.budget(references=references, reason="A reason alone does not raise the limit")
        self.assertProblem(PURE, "21 direct references are above its limit of 20")
        with unittest.mock.patch.dict(suite_budgets.LIMITS, {PURE: 21}):
            self.assertEqual([], self.problems())
            self.budget(references=references)
            self.assertProblem(PURE, "21 direct references need a reason, because the limit is 20")
        with unittest.mock.patch.dict(suite_budgets.LIMITS, {PURE: 20}):
            self.assertProblem(PURE, "21 direct references are above its limit of 20")

    def test_a_feature_suite_has_only_its_feature_whatever_its_budget_says(self):
        name, host, gpu = "Ravia.Camera.Tests", csproj("Ravia.Host"), csproj("Ravia.Gpu")
        suite_path = csproj(name, "tests")
        for other in ("Ravia.Gpu", "Ravia.Controls", "Ravia.Testing", "Ravia.Audio", "Ravia.Camera.Android"):
            self.world.add(csproj(other), project())
        self.world.add(host, project(f"../../{gpu}"))

        def problems(*references):
            """The budget always says exactly what the project file says."""
            self.world.add(suite_path, project(*(f"../../{path}" for path in references), test=True))
            indirect = [gpu] if host in references and gpu not in references else []
            budget = {"references": {"reference": sorted(references)}, "indirect": indirect, "build_triggers": ["native engine"]}
            self.world.modules["camera"] = suite(name, budget, ["code"], id="camera")
            return [problem for problem in self.problems() if suite_path in problem]
        self.assertEqual([], problems(host))
        for other in ("Ravia.Gpu", "Ravia.Controls", "Ravia.Testing", "Ravia.Audio", "Ravia.Camera.Android"):
            with self.subTest(other):
                found = problems(host, csproj(other))
                self.assertEqual(1, len(found), found)
                self.assertIn(f"{suite_path} -> {csproj(other)}", found[0])

    def test_only_the_host_may_bring_the_wrapper_to_a_feature_suite(self):
        """Another way to it changes neither the budget nor the modules that the suite reaches."""
        name, host, gpu, apple = "Ravia.Camera.Tests", csproj("Ravia.Host"), csproj("Ravia.Gpu"), csproj("Ravia.Camera.Apple")
        suite_path = csproj(name, "tests")
        self.world.add(gpu, project())
        self.world.add(host, project(f"../../{gpu}"))
        self.world.add(suite_path, project(f"../../{host}", f"../../{apple}", test=True))
        budget = {"references": {"reference": sorted([host, apple])}, "indirect": [gpu], "build_triggers": ["native engine"]}
        self.world.modules["camera"] = suite(name, budget, ["code"], id="camera")
        for references, count in (((), 0), ((f"../../{gpu}",), 1)):
            self.world.add(apple, project(*references))
            found = [problem for problem in self.problems() if suite_path in problem]
            self.assertEqual(count, len(found), found)

    def test_sample_reached_directly_or_through_a_helper_must_be_temporary(self):
        self.world.write(csproj("Ravia.A"), project("../../" + SAMPLE))
        self.budget(indirect=[SAMPLE])
        self.assertProblem("neither a fixture nor temporary", f"{PURE} -> {csproj('Ravia.A')} -> {SAMPLE}")
        entry = {"target": SAMPLE, "owner": "A", "removal_step": "W1"}
        self.budget(indirect=[SAMPLE], temporary=[entry])
        self.assertEqual([], [problem for problem in self.problems() if PURE in problem])
        self.world.write(csproj("Ravia.A"), project())
        self.assertProblem(PURE, f"temporary dependency no longer exists: {SAMPLE}")

    def test_unused_module_permission_fails(self):
        self.assertProblem(PURE, "allowed dependency is no longer used: code", reached={"Ravia.Tests": {"code"}})

    def test_data_and_build_triggers_are_exact(self):
        self.world.write("assets/one.bin")
        link = '<ItemGroup><Content Include="../../assets/one.bin" /></ItemGroup></Project>'
        self.world.write(PURE, project(A, test=True).replace("</Project>", link))
        self.assertProblem(PURE, "data is not declared: assets/one.bin")
        self.budget(data=["assets/one.bin"])
        self.assertEqual([], self.problems())
        self.world.write(PURE, project(A, test=True, kind='ReferenceOutputAssembly="false"'))
        self.assertProblem(PURE, "data is declared but no longer used: assets/one.bin")
        self.assertProblem(PURE, f"reference is not declared: {csproj('Ravia.A')} (build order)")

    def test_sample_opened_by_path_is_data(self):
        self.world.write("samples/Ravia.Samples.M1/Page.ravia")
        self.world.write("tests/Ravia.Pure.Tests/PageTests.cs",
                         'class PageTests { [Fact] void One() => Read("samples/Ravia.Samples.M1/Page.ravia"); }')
        self.assertProblem(PURE, "data is not declared: samples/Ravia.Samples.M1/**")

    def test_reads_of_a_linked_helper_belong_to_every_suite_that_links_it(self):
        self.world.modules["samples"]["inputs"].append("tests/Shared/**")
        self.world.write("samples/Ravia.Samples.M1/Page.ravia")
        self.world.write("tests/Shared/Pages.cs", 'class Pages { string One() => Read("samples/Ravia.Samples.M1/Page.ravia"); }')
        self.assertEqual([], self.problems())
        for name, link in (("Ravia.Pure.Tests", "Pages.cs"), ("Ravia.Tests", "**/*.cs")):
            compile_item = f'<ItemGroup><Compile Include="../Shared/{link}" /></ItemGroup></Project>'
            self.world.write(csproj(name, "tests"), project(A, test=True).replace("</Project>", compile_item))
            self.assertProblem(csproj(name, "tests"), "data is not declared: samples/Ravia.Samples.M1/**")

    def test_malformed_budgets_are_rejected(self):
        entry = {"target": SAMPLE, "owner": "A", "removal_step": "W1"}
        for budget in ([], {"direct": 1}, {"data": ["a", "a"]}, {"indirect": "a"}, {"references": ["a"]},
                       {"references": {"reference": []}}, {"reason": " "}, {"temporary": [{**entry, "owner": ""}]},
                       {"temporary": [entry, entry]}):
            with self.subTest(budget=budget), self.assertRaises(manifest_schema.ManifestError):
                manifest_schema.suite_budget(budget, "m.suite_budget")


if __name__ == "__main__":
    unittest.main()
