"""The exact list of forbidden edges, against real source files and injected records."""

import contextlib
import io
import unittest

from legacyworld import FIXTURES, FONT, READER, UP, World, csproj, project
import boundaries
import inventory
import legacy_edges
import suite_budgets

SUITE = csproj("Ravia.Tests", "tests")
ONE, TWO = f"{FIXTURES}/one.glb", f"{FIXTURES}/two.glb"


class LegacyWorldTests(unittest.TestCase):
    def setUp(self):
        self.world = World(self)

    def found(self):
        """{(status, id, target)} of everything that is not accepted. The boundary check must report the same."""
        manifest, tree, g = self.world.load()
        edges = [edge for edge in self.world.forbidden(g) if edge["status"] != "existing"]
        problems, _ = boundaries.check_forbidden_dependencies(self.world.root, manifest, tree, g)
        reported = [problem for problem in problems if " forbidden edge " in problem or "legacy entry " in problem
                    or "legacy fingerprint " in problem]
        self.assertEqual(sorted(legacy_edges.describe(edge) for edge in edges), sorted(reported))
        return {(edge["status"], edge["id"], edge["to"]) for edge in edges}

    def reads(self, *lines, path=READER):
        self.world.write(path, "\n".join((
            f'const FONT: &[u8] = include_bytes!("{UP}{FONT}");', f'const ONE: &[u8] = include_bytes!("{UP}{ONE}");', *lines)))


class ListTests(LegacyWorldTests):
    REVIEWED_AT_IMPORT = frozenset(legacy_edges.REVIEWED)

    def test_the_listed_edges_pass(self):
        self.assertEqual(set(), self.found())
        self.assertEqual((3, 3), legacy_edges.debt(self.world.forbidden()))

    def test_added_reference_and_reader_fail(self):
        self.world.write(SUITE, project("../../src/Ravia.A/Ravia.A.csproj", "../../src/Ravia.B/Ravia.B.csproj", test=True))
        self.reads(f'const TWO: &[u8] = include_bytes!("{UP}{TWO}");')
        self.assertEqual({("new", "FE-01", csproj("Ravia.B")), ("new", "FE-07", TWO)}, self.found())

    def test_replacement_at_the_same_count_fails_for_both_edges(self):
        self.world.write(SUITE, project("../../src/Ravia.B/Ravia.B.csproj", test=True))
        self.world.write(READER, f'const A: &[u8] = include_bytes!("{UP}{FONT}"); const B: &[u8] = include_bytes!("{UP}{TWO}");')
        self.assertEqual({("new", "FE-01", csproj("Ravia.B")), ("stale", "FE-01", csproj("Ravia.A")),
                          ("new", "FE-07", TWO), ("stale", "FE-07", ONE)}, self.found())

    def test_another_kind_of_reference_is_another_edge(self):
        self.world.write(SUITE, project("../../src/Ravia.A/Ravia.A.csproj", test=True, kind='OutputItemType="Analyzer"'))
        self.assertEqual({("new", "FE-01", csproj("Ravia.A")), ("stale", "FE-01", csproj("Ravia.A"))}, self.found())

    def test_another_reader_of_the_same_file_is_another_edge(self):
        self.world.write("native/engine/src/tests/moved.rs", (self.world.root / READER).read_text())
        (self.world.root / READER).unlink()
        self.assertEqual({(status, name, target) for status in ("new", "stale")
                          for name, target in (("FE-06", FONT), ("FE-07", ONE))}, self.found())

    def test_removed_edge_must_leave_the_list(self):
        self.world.write(READER, f'const A: &[u8] = include_bytes!("{UP}{FONT}");')
        self.assertEqual({("stale", "FE-07", ONE)}, self.found())
        entry = self.world.edges.pop()
        self.assertEqual({("leftover", "REVIEWED", legacy_edges.fingerprint(entry))}, self.found())
        self.world.review()
        self.assertEqual(set(), self.found())
        self.reads()
        self.world.edges.append(entry)
        self.assertEqual({("unreviewed", "FE-07", ONE), ("new", "FE-07", ONE)}, self.found())

    def test_duplicate_and_malformed_entries_fail(self):
        self.world.edges.append(dict(self.world.edges[2], owner="Someone else"))
        self.assertEqual({("duplicate", "FE-07", ONE)}, self.found())
        for change in ({"to": f"{FIXTURES}/./one.glb"}, {"to": "samples/Other/one.glb"}, {"id": "FE-99"}, {"owner": " "},
                       {"members": ["one.glb"]}, {"kind": "directory"}, {"note": "extra"}):
            with self.subTest(change=change):
                self.world.edges[3] = {**self.world.edges[2], **change}
                self.assertEqual(["malformed"], [status for status, *_ in self.found()])

    def test_missing_or_unreadable_list_is_an_error(self):
        manifest, tree, g = self.world.load()
        for text in (None, "{", "[]", '{"edges": {}}'):
            with self.subTest(text=text):
                target = self.world.root / legacy_edges.LIST
                target.unlink() if text is None else target.write_text(text)
                with self.assertRaises(legacy_edges.LegacyListError):
                    boundaries.check_forbidden_dependencies(self.world.root, manifest, tree, g)
                self.assertEqual(2, boundaries.main(["--check", "--root", str(self.world.root)]))
                target.write_text("{}")

    def test_read_or_reference_that_arrives_with_its_entry_fails(self):
        self.reads(f'const TWO: &[u8] = include_bytes!("{UP}{TWO}");')
        self.world.edges.append(self.world.edge("FE-07", READER, TWO, "file"))
        self.assertEqual({("unreviewed", "FE-07", TWO), ("new", "FE-07", TWO)}, self.found())
        self.world.edges.pop(2)
        legacy_edges.REVIEWED.remove(legacy_edges.fingerprint(self.world.edge("FE-07", READER, ONE, "file")))
        self.world.write(READER, f'const A: &[u8] = include_bytes!("{UP}{FONT}"); const B: &[u8] = include_bytes!("{UP}{TWO}");')
        self.assertEqual({("unreviewed", "FE-07", TWO), ("new", "FE-07", TWO)}, self.found())
        self.world.review()
        self.assertEqual(set(), self.found())
        self.world.write(SUITE, project("../../src/Ravia.B/Ravia.B.csproj", test=True))
        old = legacy_edges.fingerprint(self.world.edges[0])
        self.world.edges[0]["to"] = csproj("Ravia.B")
        self.assertEqual({("unreviewed", "FE-01", csproj("Ravia.B")), ("new", "FE-01", csproj("Ravia.B")),
                          ("leftover", "REVIEWED", old)}, self.found())

    def test_empty_list_accepts_nothing_and_a_small_general_suite_passes(self):
        self.world.edges = []
        self.world.review()
        self.assertEqual({("new", "FE-06", FONT), ("new", "FE-07", ONE)}, self.found())
        self.world.write(READER, "// The fixtures moved.\n")
        self.assertEqual(set(), self.found())

    def test_general_suite_above_the_limit_needs_every_reference_listed(self):
        names = [f"Ravia.C{number}" for number in range(legacy_edges.MAX_DIRECT_REFERENCES + 1)]
        for name in names:
            self.world.add(csproj(name), project())
        self.world.write(SUITE, project(*(f"../../{csproj(name)}" for name in names), test=True))
        self.world.edges = self.world.edges[1:]
        self.world.review()
        self.assertEqual({("new", "FE-01", csproj(name)) for name in names}, self.found())
        self.world.write(SUITE, project(*(f"../../{csproj(name)}" for name in names[1:]), test=True))
        self.assertEqual(set(), self.found())

    def test_zero_debt_rejects_the_twenty_first_and_a_swapped_reference(self):
        """With an empty list, the budget pins the first 20 references and nothing excuses one more."""
        self.assertEqual([], legacy_edges.load(boundaries.ROOT))
        self.assertEqual(frozenset(), type(self).REVIEWED_AT_IMPORT)
        self.world.edges = []
        self.world.write(READER, "// The fixtures moved.\n")
        names = [f"Ravia.C{number}" for number in range(legacy_edges.MAX_DIRECT_REFERENCES + 1)]
        for name in names:
            self.world.add(csproj(name), project())
        self.world.review()

        def problems(used):
            self.world.write(SUITE, project(*(f"../../{csproj(name)}" for name in used), test=True))
            manifest, _, g = self.world.load()
            reached = {module["id"]: set(module["allowed_dependencies"]) for module in manifest["modules"]}
            return [text for text in suite_budgets.check(self.world.root, manifest, g, reached, self.world.edges)
                    if SUITE in text]
        self.world.modules["Ravia.Tests"]["suite_budget"] = {"references": {"reference": [csproj(name) for name in names[:-1]]}}
        self.assertEqual([], problems(names[:-1]))
        self.assertEqual(set(), self.found())
        # A swap keeps the count at 20, so only the budget can see it.
        self.assertEqual([f"Suite budget: {SUITE} reference is not declared: {csproj(names[-1])} (reference)",
                          f"Suite budget: {SUITE} reference is declared but no longer used: {csproj(names[0])} (reference)"],
                         problems(names[1:]))
        # One more reference fails in both checks, and declaring it does not help.
        self.assertTrue(problems(names))
        self.assertEqual({("new", "FE-01", csproj(name)) for name in names}, self.found())
        self.world.modules["Ravia.Tests"]["suite_budget"]["references"]["reference"].append(csproj(names[-1]))
        self.world.write(SUITE, project(*(f"../../{csproj(name)}" for name in names), test=True))
        self.assertEqual({("new", "FE-01", csproj(name)) for name in names}, self.found())

    def test_injected_duplicate_observation_fails(self):
        entry = self.world.edges[2]
        self.world.edges = [entry]
        self.world.review()
        self.assertEqual(["invalid", "invalid"], [edge["status"] for edge in legacy_edges.compare([entry, entry], [entry])])


class CommandTests(LegacyWorldTests):
    """Both commands print each problem and fail."""

    def assertBothPrint(self, *parts, code=1):
        self.world.load()
        self.assertPrinted(parts, code)

    def assertPrinted(self, parts, code):
        root = str(self.world.root)
        for command, args in ((boundaries.main, ["--check", "--root", root]),
                              (inventory.main, ["snapshot", "--root", root, "--out", root + "/artifacts/i.json"])):
            with self.subTest(command=command.__module__):
                output = io.StringIO()
                with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
                    self.assertEqual(code, command(args), output.getvalue())
                self.assertTrue(any(all(part in line for part in parts) for line in output.getvalue().splitlines()), output.getvalue())

    def test_unreadable_targets_name_the_reader_and_the_literal(self):
        self.reads(f'fn a() {{ read("../../{FIXTURES}/gone.glb"); }}')
        self.assertBothPrint("(missing,", READER, f"../../{FIXTURES}/gone.glb", "does not exist")
        self.reads(f'fn a() {{ read("../../{FIXTURES}/TWO.glb"); }}')
        self.assertBothPrint(READER, f"../../{FIXTURES}/TWO.glb", "letter case")

    def test_wrong_entries_and_lists_are_printed(self):
        entry = self.world.edges[2]
        self.world.edges.append(entry)
        self.assertBothPrint("Duplicate legacy entry", ONE)
        self.world.edges[3] = {**entry, "to": f"{FIXTURES}/./one.glb"}
        self.assertBothPrint("Malformed legacy entry", f"{FIXTURES}/./one.glb")
        self.world.edges.pop()
        self.world.write(READER, f'const A: &[u8] = include_bytes!("{UP}{FONT}");')
        self.assertBothPrint("Stale legacy entry", ONE, f"delete it from {legacy_edges.LIST}", legacy_edges.fingerprint(entry))
        self.world.edges.pop()
        self.assertBothPrint("Leftover legacy fingerprint", legacy_edges.fingerprint(entry), "delete")
        self.world.write(legacy_edges.LIST, "{")
        self.assertPrinted(("ERROR", legacy_edges.LIST, "cannot be used"), 2)

    def test_reference_in_another_letter_case_and_budget_problems_fail(self):
        self.world.write(SUITE, project("../../src/Ravia.a/Ravia.A.csproj", test=True))
        self.assertBothPrint("Unresolved graph edge", SUITE, "src/Ravia.a/Ravia.A.csproj")
        self.world.write(SUITE, project("../../src/Ravia.A/Ravia.A.csproj", test=True))
        self.world.modules["Ravia.Pure.Tests"]["suite_budget"] = None
        self.assertBothPrint("Suite budget", "Ravia.Pure.Tests", "has no suite_budget")


class ReaderTests(LegacyWorldTests):
    def assertReads(self, expected, *lines, **options):
        self.reads(*lines, **options)
        self.assertEqual(expected, self.found())

    def test_paths_in_pieces_are_followed(self):
        for line in (
                f'fn a() {{ read(concat!(env!("CARGO_MANIFEST_DIR"), "/../../{FIXTURES}/", "two.glb")); }}',
                f'fn a() {{ read(Path::new(env!("CARGO_MANIFEST_DIR")).join("..").join("..").join("{TWO}")); }}',
                'fn a() { read(root.parent().unwrap().parent().unwrap().join("tests").join("Ravia.Three.Tests")'
                '.join("Loaders/Fixtures").join("two.glb")); }',
                'fn a() { p.push("tests"); p.push("Ravia.Three.Tests"); p.push("Loaders"); p.push("Fixtures"); p.push("two.glb"); }',
                f'fn a() {{ read(format!("{{root}}/{TWO}")); }}',
                f'const PATH: &str = "../../{TWO}";',
                'const A: &[u8] = include_bytes!("../../../../tests/\\\n    Ravia.Three.Tests/Loaders/Fixtures/two.glb");',
                f'const ROOT: &str = "../../"; fn a() {{ read(Path::new(ROOT).join("{TWO}")); }}',
                f'fn a() {{ println!("cargo:rustc-env=MODEL={{}}/../../{TWO}", home); }}',
                f'fn a() {{ read(r#"../../{TWO}"#); }}',
                f'fn a() {{ println!("cargo:rustc-env=MODEL=../../{TWO}"); }}'):
            with self.subTest(line=line):
                self.assertReads({("new", "FE-07", TWO)}, line)

    def test_build_scripts_manifests_and_links_are_readers(self):
        self.world.write("native/engine/build.rs", f'fn main() {{ copy("../../{TWO}"); }}')
        self.assertEqual({("new", "FE-07", TWO)}, self.found())
        (self.world.root / "native/engine/build.rs").unlink()
        self.world.write("native/engine/Cargo.toml", '[package]\nname = "engine"\n[[test]]\nname = "t"\n'
                                                     'path = "../../tests/Ravia.Three.Tests/case.rs"\n')
        self.world.write("tests/Ravia.Three.Tests/case.rs")
        self.assertEqual({("new", "FE-07", "tests/Ravia.Three.Tests/case.rs")}, self.found())
        self.world.write("native/engine/Cargo.toml", '[package]\nname = "engine"\n')
        (self.world.root / "native/engine/data.glb").symlink_to(self.world.root / TWO)
        self.assertEqual({("new", "FE-07", TWO)}, self.found())

    def test_plain_words_in_a_crate_manifest_are_not_paths(self):
        manifest = '[package]\nname = "engine"\nexclude = ["tests"]\nkeywords = ["samples"]\n'
        self.world.write("native/engine/Cargo.toml", manifest)
        self.assertEqual(set(), self.found())
        self.world.write("tests/Ravia.Three.Tests/case.rs")
        self.world.write("native/engine/Cargo.toml", manifest + '[[test]]\nname = "t"\npath = "../../tests/Ravia.Three.Tests/case.rs"\n')
        self.assertEqual({("new", "FE-07", "tests/Ravia.Three.Tests/case.rs")}, self.found())

    def test_c_sources_and_crates_outside_the_native_folder_are_readers(self):
        self.world.write(f"{FIXTURES}/two.h")
        self.world.write("native/engine/third_party/a.c", f'#include "../../../{FIXTURES}/two.h"\n')
        self.assertEqual({("new", "FE-07", f"{FIXTURES}/two.h")}, self.found())
        (self.world.root / "native/engine/third_party/a.c").unlink()
        self.world.write("samples/Ravia.Samples.M1/rust/Cargo.toml", '[package]\nname = "app"\n')
        self.world.write("samples/Ravia.Samples.M1/rust/src/lib.rs", f'const A: &[u8] = include_bytes!("{UP}{TWO}");')
        self.assertEqual({("new", "FE-07", TWO)}, self.found())

    def test_other_samples_and_projects_are_not_covered_by_the_known_ids(self):
        self.world.write("samples/Ravia.Samples.M1/a.bin")
        self.assertReads({("new", "FE-NEW-ASSET", "samples/Ravia.Samples.M1/a.bin")},
                         f'const A: &[u8] = include_bytes!("{UP}samples/Ravia.Samples.M1/a.bin");')

    def test_managed_source_project_is_read_only_when_declared(self):
        font = "src/Ravia.A/Assets/a.ttf"
        for path in (font, "native/other/assets/b.ttf", "assets/fixtures/c.glb"):
            self.world.write(path)
        self.world.write("native/other/Cargo.toml", '[package]\nname = "other"\n')
        neutral = [f'const B: &[u8] = include_bytes!("{UP}native/other/assets/b.ttf");',
                   f'const C: &[u8] = include_bytes!("{UP}assets/fixtures/c.glb");']
        self.assertReads({("new", "FE-NEW-ASSET", font)}, *neutral, f'const A: &[u8] = include_bytes!("{UP}{font}");')
        legacy_edges.SOURCE_READS[READER, font] = "Both sides use the same bytes"
        self.assertEqual(set(), self.found())
        self.assertEqual((3, 3), legacy_edges.debt(self.world.forbidden()))
        self.assertReads({("stale", "FE-NEW-ASSET", font)}, *neutral)

    def test_comments_messages_and_own_files_are_ignored(self):
        self.world.write("native/engine/tests/fixtures/own.bin")
        self.assertReads(set(), f'// include_bytes!("{UP}{TWO}")', f'/* outer /* inner */ "{UP}{TWO}" */',
                         'const OWN: &[u8] = include_bytes!("../../tests/fixtures/own.bin");',
                         'fn a<\'a>(quote: char) { assert!(quote != \'"\', "tests/samples failed"); }')

    def test_missing_ambiguous_and_differently_spelled_targets_fail(self):
        self.assertReads({("invalid", "FE-07", f"{FIXTURES}/gone.glb")}, f'fn a() {{ read("../../{FIXTURES}/gone.glb"); }}')
        self.assertReads({("invalid", "FE-07", TWO)}, f'fn a() {{ read("../../{TWO.replace("two", "Two")}"); }}')
        self.world.write("native/engine/tests/Ravia.Three.Tests/Loaders/Fixtures/two.glb")
        self.assertReads({("invalid", "FE-07", TWO)}, f'fn a() {{ read("../../{TWO}"); }}')
        self.assertReads({("new", "FE-07", TWO)}, f'fn a() {{ read(concat!(env!("CARGO_MANIFEST_DIR"), "/../../{TWO}")); }}')

    def test_project_named_without_a_readable_path_fails(self):
        self.assertReads({("invalid", "FE-07", "tests/Ravia.Three.Tests")}, 'fn a() { find("Ravia.Three.Tests", "two"); }')

    MACRO = (f'macro_rules! f {{ ($n:literal) => {{ include_bytes!(concat!(env!("CARGO_MANIFEST_DIR"), "/../../{FIXTURES}/", $n)) }} }}')

    def assertMembers(self, expected, *lines, **options):
        self.reads(*lines, **options)
        found = [edge.get("members") for edge in self.world.forbidden() if edge["to"] == FIXTURES and edge["status"] != "stale"]
        self.assertEqual([expected], found)

    def test_folder_is_listed_with_the_files_that_are_read(self):
        self.world.edges.append(self.world.edge("FE-07", READER, FIXTURES, "directory", members=["two.glb"]))
        self.world.review()
        self.assertReads(set(), self.MACRO, 'fn a() { f!("two.glb"); }')
        changed = {("new", "FE-07", FIXTURES), ("stale", "FE-07", FIXTURES)}
        self.assertReads(changed, self.MACRO, 'fn a() { f!("two.glb"); f!("three.glb"); }')
        self.assertReads(changed, self.MACRO, 'fn a() { f!("two.glb"); f!(concat!("three", ".glb")); }')
        self.world.edges[3] = self.world.edge("FE-07", READER, FIXTURES, "file")
        self.world.review()
        self.assertReads(changed, f'fn a() {{ read_dir("../../{FIXTURES}"); }}')

    def test_names_that_cannot_be_read_are_members_too(self):
        use = 'fn a() { f!("two.glb"); }'
        for line in (f'fn b() {{ read(format!("../../{FIXTURES}/{{}}.glb", "Fox")); }}', 'fn b() { f!(NAME); }',
                     'macro_rules! g { ($n:literal) => { f!($n) } }', 'fn b() { f!("two.glb", 3); }', 'fn b() { f!("gone.glb"); }',
                     f'fn b() {{ read_dir("../../{FIXTURES}"); }}', f'const DIR: &str = "../../{FIXTURES}";',
                     f'fn b(n: &str) {{ read(root.join("../../{FIXTURES}").join(n)); }}'):
            with self.subTest(line=line):
                self.assertMembers(["*", "two.glb"], self.MACRO, use, line)
        self.assertMembers(["*"], self.MACRO.replace("$n))", '$n, ".bin"))'), use)

    def test_only_arguments_of_the_macro_are_members(self):
        self.assertMembers(["two.glb"], self.MACRO, 'fn a() { f!("two.glb"); log("three.glb"); /* f!("one.glb") */ g!("one.glb"); }')
        self.world.write("native/engine/src/other.rs", 'fn a() { f!["three.glb"]; }')
        self.assertMembers(["three.glb", "two.glb"], self.MACRO, 'fn a() { f!("two.glb"); }')
        self.world.write("native/engine/src/other.rs", 'macro_rules! f { ($n:expr) => { $n } } fn a() { f!("three.glb"); }')
        self.assertMembers(["two.glb"], self.MACRO, 'fn a() { f!("two.glb"); }')

    def test_comments_nest_only_in_rust(self):
        self.world.write(f"{FIXTURES}/two.h")
        self.world.write("native/engine/a.c", f'/* dir/*.h */\n#include "../../{FIXTURES}/two.h"\n')
        self.assertEqual({("new", "FE-07", f"{FIXTURES}/two.h")}, self.found())

    def test_links_outside_the_crate_are_followed(self):
        (self.world.root / "assets").mkdir()
        (self.world.root / "assets/model.glb").symlink_to(self.world.root / TWO)
        (self.world.root / "assets/models").symlink_to(self.world.root / FIXTURES)
        (self.world.root / "assets/alias").symlink_to("neutral")
        self.world.write("assets/neutral/a.glb")
        self.assertReads(set(), f'const A: &[u8] = include_bytes!("{UP}assets/alias/a.glb");')
        for path in ("assets/model.glb", "assets/models/two.glb"):
            with self.subTest(path=path):
                self.assertReads({("new", "FE-07", TWO)}, f'const A: &[u8] = include_bytes!("{UP}{path}");')

    def test_messages_are_not_paths(self):
        self.assertReads(set(), f'fn a() {{ panic!("../../{FIXTURES} not found"); panic!("cannot open ../../src/foo"); }}')
        self.assertReads({("invalid", "FE-07", f"{FIXTURES}/gone.glb")}, f'fn a() {{ read("../../{FIXTURES}/gone.glb"); }}')

    def test_project_name_fails_whatever_code_surrounds_it(self):
        for line in ('const PROJECT: &str = "Ravia.Three.Tests"; fn a() { read(root.join("tests").join(PROJECT)); }',
                     'fn a() { read(folder_of("Ravia.Three.Tests")); }', 'fn a() { log("Ravia.Three.Tests"); }',
                     'fn a() { log(["Ravia.Three.Tests", "b"].join(", ")); }',
                     'fn a() { std::fs::read(suites_dir().join("Ravia.Three.Tests/Loaders/Fixtures/two.glb")); }',
                     'fn a() { File::open(suites().join("Ravia.Three.Tests").join("Loaders").join("x.glb")); }'):
            with self.subTest(line=line):
                self.world.write("native/engine/src/other.rs", line)
                self.assertLessEqual({("invalid", "FE-07", "tests/Ravia.Three.Tests")}, self.found())
        self.assertIn("only known at run time", " ".join(edge["detail"] or "" for edge in self.world.forbidden()))

    def test_search_below_a_top_folder_fails_unless_the_crate_has_it(self):
        search = 'fn a() { walk(root.join("tests")); walk(root.join("samples")); log("tests"); }'
        self.world.write("native/engine/src/other.rs", search)
        self.assertEqual({("new", "FE-NEW-ASSET", "tests"), ("new", "FE-NEW-ASSET", "samples")}, self.found())
        self.world.write("native/engine/tests/own.rs")
        self.assertEqual({("new", "FE-NEW-ASSET", "samples")}, self.found())

    def test_folder_with_a_source_suffix_is_skipped(self):
        self.world.write("native/engine/src/gen.rs/note.txt")
        self.assertEqual(set(), self.found())


class LiveListTests(unittest.TestCase):
    def test_the_fingerprints_equal_the_entries(self):
        entries = legacy_edges.load(boundaries.ROOT)
        self.assertEqual(set(map(legacy_edges.fingerprint, entries)), legacy_edges.REVIEWED)


if __name__ == "__main__":
    unittest.main()
