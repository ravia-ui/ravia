"""The integration suite runs in groups, and each class may start, read and write only what it declares."""

import copy
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import graph
import hidden_work
import integration_groups as groups
import launches
import suite_budgets

ROOT = Path(__file__).resolve().parents[3]
HOME = "tests/Ravia.Integration.Tests"
DATA = {
    "suite": f"{HOME}/Ravia.Integration.Tests.csproj",
    "places": {"private-temp": {"sharing": "private", "paths": ["<temp>/**"], "about": "x"},
               "source-debug": {"sharing": "exclusive", "paths": ["src/*/bin/Debug/**", "src/*/obj/**"], "about": "x"},
               "engine-release": {"sharing": "exclusive", "paths": ["native/target/release/**"], "about": "x"}},
    "groups": {
        "one": {"about": "x", "children": [], "classes": {
            "OneTests": {"commands": {"dotnet build": ["temp"], "nm <file>": ["inherited"]}, "fixtures": ["M4b"], "reads": [],
                         "writes": ["private-temp", "source-debug"]}}},
        "two": {"about": "x", "children": [], "classes": {
            "TwoTests": {"commands": {"ReleaseEngine.BuildAsync": ["repository"]}, "fixtures": [], "reads": [], "writes": ["engine-release"]}}}},
}
ONE = """
namespace Ravia.Integration.Tests;
public sealed class OneTests
{
    [Fact]
    public void Builds()
    {
        string repoRoot = FindRepoRoot();
        string folder = Path.Combine(Path.GetTempPath(), "one");
        Run("dotnet", $"build \\"{folder}\\" -nr:false", folder);
        string file = Assembly.LoadFrom(BuiltFixtures.Get("M4b").AssemblyPath).Location;
        using Process names = Process.Start("nm", file);
        /*HERE*/
    }

    private static void Run(string tool, string arguments, string workingDirectory)
    {
        var start = new ProcessStartInfo(tool, arguments) { WorkingDirectory = workingDirectory };
        using Process process = Process.Start(start)!;
    }
}
"""
TWO = """
namespace Ravia.Integration.Tests;
public sealed class TwoTests
{
    [Fact]
    public async Task Publishes() => await ReleaseEngine.BuildAsync(FindRepoRoot());
}
"""


def world(**files):
    return {f"{HOME}/{name}.cs": text for name, text in {"OneTests": ONE, "TwoTests": TWO, **files}.items() if text}


def with_line(line):
    return ONE.replace("/*HERE*/", line)


def changed(change):
    data = copy.deepcopy(DATA)
    change(data)
    return data


class DeclarationTests(unittest.TestCase):
    def assertOne(self, found, part):
        self.assertEqual(1, len(found), found)
        self.assertIn(part, found[0])

    def test_matching_declarations_have_no_problem(self):
        self.assertEqual([], groups.check_data(DATA))
        self.assertEqual([], groups.check_sources(DATA, world(), {}))

    def test_a_class_in_no_group_fails(self):
        extra = "namespace Ravia.Integration.Tests;\npublic sealed class ThreeTests\n{\n    [Theory]\n    public void Works() { }\n}\n"
        self.assertOne(groups.check_sources(DATA, world(ThreeTests=extra)), "ThreeTests is in no group")
        for own in ("[UnixFact]", '[Trait("Group", "x"), Fact]', "[Xunit.FactAttribute(Skip = null)]", '[Trait("a", "b")]\n    [Fact]',
                    "#if DEBUG\n    [Fact]", "[return: One][method: Fact]"):
            with self.subTest(own):
                self.assertOne(groups.check_sources(DATA, world(ThreeTests=extra.replace("[Theory]", own))), "ThreeTests is in no group")
        self.assertEqual([], groups.check_sources(DATA, world(ThreeTests=extra.replace("[Theory]", "[Factory]"))))
        self.assertEqual([], groups.check_sources(DATA, world(ThreeTests=extra.replace("[Theory]", "// [Theory]"))))

    def test_a_linked_file_has_no_test_class(self):
        linked = {"tests/Shared/FourTests.cs": "namespace N;\npublic class FourTests\n{\n    [Fact]\n    public void Works() { }\n}\n"}
        self.assertOne(groups.check_sources(DATA, world(), linked=linked), "tests/Shared/FourTests.cs is linked and has the test class N.FourTests")

    def test_full_names_come_from_the_source(self):
        """A filter with an assumed namespace would match nothing after such a move, and the run would still pass."""
        names = groups.full_names(world(OneTests=ONE.replace("namespace Ravia.Integration.Tests;", "namespace Ravia.Integration.Tests.Moved;")))
        self.assertEqual("FullyQualifiedName~Ravia.Integration.Tests.Moved.OneTests.", groups.group_filter("one", DATA, names))
        self.assertEqual(["A.B.Outer+Inner"], groups.test_classes("namespace A { namespace B { class Outer { class Inner { [Fact] void T() { } } } } }"))

    def test_a_class_in_two_groups_fails(self):
        data = changed(lambda d: d["groups"]["two"]["classes"].update(OneTests=d["groups"]["one"]["classes"]["OneTests"]))
        self.assertOne(groups.check_data(data), "OneTests is in more than one group: one, two")
        self.assertIsNone(hidden_work.permissions("OneTests", data))
        builds, fixtures = hidden_work.findings(f"{HOME}/OneTests.cs", ONE, data)
        self.assertTrue(builds and fixtures, "A class in two groups has no permission")

    def test_a_class_named_twice_in_one_group_fails(self):
        with tempfile.TemporaryDirectory(prefix="ravia-groups-") as folder:
            path = Path(folder) / "groups.json"
            path.write_text('{"suite": "x", "suite": "y"}', encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "names suite twice"):
                hidden_work.load_groups(path)

    def test_a_listed_class_that_does_not_exist_fails(self):
        self.assertOne(groups.check_sources(DATA, world(TwoTests=None)), "TwoTests is in a group, but no such test class exists")

    def test_a_test_class_in_the_file_of_another_one_fails(self):
        both = ONE + "\npublic sealed class TwoTests\n{\n    [Fact]\n    public void Hides() { }\n}\n"
        found = groups.check_sources(DATA, world(OneTests=both, TwoTests=None))
        self.assertOne(found, "Give it a file of its own")

    def test_a_build_without_a_writer_fails(self):
        for name, place in (("one", "dotnet build"), ("two", "ReleaseEngine.BuildAsync")):
            def strip(data, name=name):
                next(iter(data["groups"][name]["classes"].values()))["writes"] = []
            data = changed(strip)
            self.assertTrue(any(f"starts {place}, which writes" in item for item in groups.check_data(data)))
            self.assertTrue(groups.check_sources(data, world()))

    def test_the_release_engine_needs_its_own_place(self):
        data = changed(lambda d: d["groups"]["two"]["classes"]["TwoTests"].update(writes=["private-temp"]))
        self.assertOne(groups.check_sources(data, world()), "ReleaseEngine.BuildAsync")

    def test_a_temporary_write_needs_the_private_place(self):
        data = changed(lambda d: d["groups"]["one"]["classes"]["OneTests"].update(writes=["source-debug"], commands={}))
        quiet = ONE.replace('Run("dotnet", $"build \\"{folder}\\" -nr:false", folder);', "").replace('using Process names = Process.Start("nm", file);', "")
        quiet = quiet[:quiet.index("    private static void Run")] + "}\n"
        self.assertEqual([], groups.check_sources(data, world(OneTests=quiet)))
        for line in ('File.WriteAllText(Path.Combine(folder, "a.cs"), "x");', "Directory.Delete(folder, true);",
                     'string other = Directory.CreateTempSubdirectory("one-").FullName;'):
            with self.subTest(line):
                self.assertOne(groups.check_sources(data, world(OneTests=quiet.replace("/*HERE*/", line))), "starts or writes")
        data = changed(lambda d: d["groups"]["one"]["classes"]["OneTests"].update(writes=["source-debug"]))
        self.assertOne(groups.check_sources(data, world()), 'Run("dotnet"')

    def test_a_class_without_a_place_writes_nothing(self):
        """There even a path that cannot be followed is a problem."""
        quiet = TWO.replace("FindRepoRoot());", "FindRepoRoot());\n    private void Other(string path) { /*HERE*/ }")
        self.assertEqual([], groups.check_sources(DATA, world(TwoTests=quiet)))
        for line in ("using var file = new StreamWriter(path);", "using var file = new System.IO.FileStream(path, FileMode.Create);",
                     "using var file = File.Open(path, FileMode.Append);", "using var file = File.OpenWrite(path);", "ZipFile.ExtractToDirectory(zip, path);",
                     "File.AppendAllText(path, text);", "using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);"):
            with self.subTest(line):
                self.assertOne(groups.check_sources(DATA, world(TwoTests=quiet.replace("/*HERE*/", line))), "starts or writes")
        for line in ("using var file = File.OpenRead(path);", "using var file = new FileStream(path, FileMode.Open, FileAccess.Read);", "ZipFile.OpenRead(path);"):
            self.assertEqual([], groups.check_sources(DATA, world(TwoTests=quiet.replace("/*HERE*/", line))), line)
        stream = with_line('using var file = new StreamWriter(Path.Combine(repoRoot, "src", "One.cs"));')
        self.assertOne(groups.check_sources(DATA, world(OneTests=stream)), "starts or writes")

    def test_a_folder_is_private_only_if_every_value_is(self):
        for value in ("fast ? Path.GetTempPath() : AppContext.BaseDirectory", "fast ? AppContext.BaseDirectory : Path.GetTempPath()",
                      "other ?? Path.GetTempPath()", "Path.Combine(fast ? Path.GetTempPath() : repoRoot, \"x\")",
                      "kind switch { 1 => Path.GetTempPath(), _ => AppContext.BaseDirectory }", 'Path.Combine(Path.GetTempPath(), "..", "x")',
                      "Path.Combine(Path.GetTempPath(), repoRoot)", 'Path.Combine(Path.GetTempPath(), "/x")', "Path.Combine(Path.GetTempPath(), AppContext.BaseDirectory)",
                      "Describe(Path.GetTempPath())", "Made()", "box.Name"):
            members = "\n    static string Made() { if (fast) { return Path.GetTempPath(); } return AppContext.BaseDirectory; }"
            line = f'var box = new Box(); string mixed = {value}; var other = BuiltFixtures.Get("M3a", mixed);'
            with self.subTest(value):
                source = with_line(line).rstrip()[:-1] + members + "\n    class Box { string Name { get; } = AppContext.BaseDirectory; string Temp => Path.GetTempPath(); }\n}\n"
                self.assertOne(groups.check_sources(DATA, world(OneTests=source)), "uses an output or fixture")
        for value in ("fast ? Path.GetTempPath() : folder", 'Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp"', "Made()", "box.Temp",
                      '"/private" + Path.GetTempPath()', '$"{folder}/x"'):
            source = with_line(f'var box = new Box(); string own = {value}; var other = BuiltFixtures.Get("M3a", own);').rstrip()[:-1]
            source += '\n    static string Made() => Path.Combine(Path.GetTempPath(), "x");\n    class Box { public string Temp => Path.GetTempPath(); }\n}\n'
            self.assertEqual([], groups.check_sources(DATA, world(OneTests=source)), value)

    def test_a_later_part_of_a_private_folder_must_be_relative(self):
        """A rooted part replaces the folder before it, also if a variable, a caller or a row of test data gives it."""
        def problems(part, before="", calls="", members=""):
            """A `before` that ends with a brace is a loop around the line."""
            line = f'{before} var other = BuiltFixtures.Get("M3a", Path.Combine(folder, {part}));' + (" }" if before.endswith("{") else "") + calls
            return groups.check_sources(DATA, world(OneTests=with_line(line).rstrip()[:-1] + members + "\n}\n"))
        helper = '\n    {0}void Other(string name, string part = {1}) {{ string own = Path.GetTempPath(); BuiltFixtures.Get("M3a", Path.Combine(own, part)); }}'
        for part, before in (("outputDir", "string outputDir = AppContext.BaseDirectory;"), ("made", "string made = Unknown();"), ("Unknown()", ""),
                             ("part", 'string part = "x"; if (fast) { part = AppContext.BaseDirectory; }'), ('$"{root}/x"', "string root = AppContext.BaseDirectory;"),
                             ('root + "/x"', "string root = AppContext.BaseDirectory;"), ('fast ? "x" : outputDir', "string outputDir = AppContext.BaseDirectory;"),
                             ("item", 'foreach (string item in new[] { "x", "/y" }) {'), ("item", 'foreach (string item in new[] { "x", root }) {'),
                             ("kind", '(string, string)[] cases = [("a", "x"), ("b", "../y")]; foreach ((string name, string kind) in cases) {')):
            with self.subTest(part, before=before):
                self.assertOne(problems(part, before), "uses an output or fixture")
        for part, before in (('"x"', ""), ("part", 'string part = "x"; if (fast) { part = "y"; }'), ('$"{name}.txt"', 'string name = "x";'), ('$"x-{Guid.NewGuid():N}"', ""),
                             ("Path.GetFileName(file)", ""), ("item", 'foreach (string item in new[] { "x", "y" }) {'),
                             ("kind", '(string, string)[] cases = [("a", "x"), ("b", "y")]; foreach ((string name, string kind) in cases) {')):
            with self.subTest(part, before=before):
                self.assertEqual([], problems(part, before))
        for call, data, default, private in (('Other("a", "x");', "", "null", True), ('Other("a", part: "x");', "", "null", True), ('Other("a");', "", '"x"', True),
                                             ('Other("a", AppContext.BaseDirectory);', "", "null", False), ('Other("a", "x"); Other("b", AppContext.BaseDirectory);', "", "null", False),
                                             ('Other("a");', "", '"/x"', False), ("", '[InlineData("a", "x")] ', "null", True), ("", "", "null", False),
                                             ("", '[InlineData("a", "x")] [InlineData("a", "/y")] ', "null", False),
                                             *(("", f'[InlineData("a", "x")] {rows} [InlineData("b", "y")] ', "null", False) for rows in (
                                                 "[MemberData(nameof(Rows))]", "[MemberData(nameof(Rows), new object[] { 1 })]", "[ClassData(typeof(Rows))]",
                                                 "[ClassData<Rows>]", "[Trait(Name, Value), Xunit.MemberDataAttribute(nameof(Rows))]"))):
            with self.subTest(call, data=data, default=default):
                found = problems('"x"', calls=" " + call, members=helper.format(data, default))
                self.assertEqual([], found) if private else self.assertOne(found, "uses an output or fixture")

    def test_an_unclear_part_does_not_hide_the_repository(self):
        for path in ('Path.Combine(repoRoot, "src", Unknown())', "Path.Combine(folder, repoRoot, Unknown())", "Path.Combine(repoRoot, leaf)"):
            with self.subTest(path):
                self.assertOne(groups.check_sources(DATA, world(OneTests=with_line(f"string leaf = Unknown(); File.Delete({path});"))), "starts or writes")

    def test_a_folder_of_a_shared_class_depends_on_what_the_test_gives_it(self):
        shared = {"Box": 'class Box { public Box(string? leaf = null) { Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), leaf); } public string Path { get; } }'}
        for given, expected in (("", {"temp"}), ('leaf: "x"', {"temp"}), ('"x"', {"temp"}), ("AppContext.BaseDirectory", None), ("leaf: other", None)):
            with self.subTest(given):
                source = f'class A {{ void M() {{ var box = new Box({given}); Process.Start(new ProcessStartInfo("dotnet", "build") {{ WorkingDirectory = box.Path }}); }} }}'
                found = {item.directory for item in launches.find(source, shared)}
                self.assertEqual(expected, found) if expected else self.assertNotIn("temp", found)

    def test_a_folder_with_a_private_default_can_still_be_another_one(self):
        fixture = with_line("").rstrip()[:-1] + '\n    void Other(string? own = null) { own ??= Path.GetTempPath(); BuiltFixtures.Get("M3a", own); }\n}\n'
        self.assertOne(groups.check_sources(DATA, world(OneTests=fixture)), "uses an output or fixture")

    def test_templates_need_a_hive_of_the_test(self):
        data = changed(lambda d: d["groups"]["one"]["classes"]["OneTests"]["commands"].update({"dotnet new": ["temp"]}))
        text = 'string hive = Path.Combine(folder, "hive");\n        '
        good = ('Run("dotnet", $"new install one --debug:custom-hive \\"{hive}\\"", folder);',
                'List(folder, ["new", "install", "one", "--debug:custom-hive", hive]);')
        lists = """
    private static void List(string folder, string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = folder };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using Process process = Process.Start(start)!;
    }
}
"""
        def check(line, declared=data):
            source = with_line(text + line)
            return groups.check_sources(declared, world(OneTests=source.rstrip()[:-1] + lists if "List(" in line else source))
        for line in good:
            with self.subTest(line):
                self.assertEqual([], check(line))
                self.assertOne(check(line.replace("--debug:custom-hive", "--force")), "starts or writes")
                self.assertOne(check(line.replace("hive}", "repoRoot}").replace(", hive]", ", repoRoot]")), "starts or writes")
                self.assertOne(check(line.replace("hive}", "mixed}").replace(", hive]", ", mixed]").replace("Run(", "string mixed = fast ? hive : repoRoot; Run(", 1)
                                     .replace("List(", "string mixed = fast ? hive : repoRoot; List(", 1)), "starts or writes")
        for option in ('"one", /* --debug:custom-hive {hive} */ "two"]', '"one", /* "--debug:custom-hive", hive, */ "two"]', '"one", // "--debug:custom-hive", hive,\n "two"]',
                       '"one", .. fast ? ["--debug:custom-hive", hive] : []]'):
            self.assertOne(check(f'List(folder, ["new", "install", {option});'), "starts or writes")
        bare = copy.deepcopy(data)
        bare["groups"]["one"]["classes"]["OneTests"]["writes"] = []
        self.assertTrue(any("starts dotnet new, which writes" in item for item in groups.check_data(bare)))

    def test_an_unknown_or_unused_place_fails(self):
        data = changed(lambda d: d["groups"]["one"]["classes"]["OneTests"]["writes"].append("somewhere"))
        self.assertOne(groups.check_data(data), "somewhere, which is no declared place")
        data = changed(lambda d: d["places"].update(other={"sharing": "private", "paths": ["x"], "about": "x"}))
        self.assertOne(groups.check_data(data), "no class writes to the place other")
        data = changed(lambda d: d["places"]["source-debug"].update(sharing="shared"))
        self.assertOne(groups.check_data(data), "source-debug needs")

    def test_undeclared_starts_writes_and_fixtures_fail(self):
        for line in ('Run("dotnet", "publish x.csproj", folder);', 'Run("dotnet", "build x.csproj", repoRoot);',
                     'Run("cargo", "build", folder);', 'Process.Start("dotnet", "build");', 'Process.Start("codesign", file);',
                     'Process.Start("/bin/bash", [Path.Combine(repoRoot, "tools", "build-apple-xcframework.sh")]);',
                     'await MobileDiagnosticsHelper.DefaultRunner.RunAsync("swiftc", ["-version"]);',
                     'await RaviaCliApp.RunAsync(["package", "macos"], output, error);',
                     'await ReleaseEngine.BuildAsync(repoRoot);', 'await Unknown.RunAsync(file, true, Run);', "Action<string, string, string> run = Run;",
                     'start.Arguments = "publish";', "start.ArgumentList.Clear();",
                     'Launcher.Start("dotnet", file);', 'const string Tool = "msbuild";',
                     'using var process = new Process { StartInfo = other };',
                     'File.WriteAllText(Path.Combine(repoRoot, "src", "One.cs"), "x");',
                     'Directory.Delete(Path.Combine(repoRoot, "artifacts"), true);',
                     'File.Copy(file, Path.Combine(repoRoot, "One.dll"));'):
            with self.subTest(line):
                found = groups.check_sources(DATA, world(OneTests=with_line(line)))
                self.assertOne(found, "OneTests.cs starts or writes something that its class does not declare")
        self.assertOne(groups.check_sources(DATA, world(OneTests=with_line('string other = BuiltFixtures.Get("M3a").Directory;'))),
                       "uses an output or fixture")

    def test_both_forms_of_a_fixture_lookup_count(self):
        for line in ('string other = BuiltFixtures.Get("M3a", AppContext.BaseDirectory).Directory;', 'var other = BuiltFixtures.Get(name, repoRoot);',
                     "var all = names.Select(BuiltFixtures.Get);"):
            with self.subTest(line):
                self.assertOne(groups.check_sources(DATA, world(OneTests=with_line(line))), "uses an output or fixture")
        self.assertEqual([], groups.check_sources(DATA, world(OneTests=with_line('var other = BuiltFixtures.Get("M3a", folder);'))))
        loaded = with_line('Assembly.LoadFrom(BuiltFixtures.Get("M4b", folder).AssemblyPath);')
        self.assertOne(groups.check_sources(DATA, world(OneTests=loaded)), "uses an output or fixture")

    def test_allowed_work_stays_allowed(self):
        for line in ('Run("dotnet", "build other.csproj", folder);', 'File.WriteAllText(Path.Combine(folder, "a.cs"), "x");',
                     'File.Copy(Path.Combine(repoRoot, "global.json"), Path.Combine(folder, "global.json"));',
                     'Assert.Contains("dotnet build", file);', '// Run("cargo", "build", folder);'):
            with self.subTest(line):
                self.assertEqual([], groups.check_sources(DATA, world(OneTests=with_line(line))))

    def test_a_stale_output_read_fails(self):
        for line in ('string dll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Debug", "M4b.dll");',
                     'string engine = Path.Combine(repoRoot, "native", "target", "debug", "libravia_native.dylib");',
                     "Assembly.LoadFrom(other);"):
            with self.subTest(line):
                self.assertOne(groups.check_sources(DATA, world(OneTests=with_line(line))), "uses an output or fixture")

    def test_declarations_that_are_no_longer_used_fail(self):
        quiet = ONE.replace('using Process names = Process.Start("nm", file);', "")
        self.assertOne(groups.check_sources(DATA, world(OneTests=quiet)), "no longer uses: nm <file> in inherited")
        quiet = ONE.replace('BuiltFixtures.Get("M4b")', "other")
        self.assertTrue(any("no longer uses: fixture M4b" in item for item in groups.check_sources(DATA, world(OneTests=quiet))))

    def test_repository_inputs_are_declared_exactly(self):
        path = f"{HOME}/OneTests.cs"
        self.assertOne(groups.check_sources(DATA, world(), {path: {"src/Ravia.App"}}), "OneTests reads src/Ravia.App without declaring it")
        data = changed(lambda d: d["groups"]["one"]["classes"]["OneTests"].update(reads=["src/Ravia.App"]))
        self.assertEqual([], groups.check_sources(data, world(), {path: {"src/Ravia.App"}}))
        self.assertOne(groups.check_sources(data, world(), {}), "declares that it reads src/Ravia.App, and does not")

    def test_a_helper_file_has_no_permission(self):
        helper = 'namespace Ravia.Integration.Tests;\ninternal static class Helper\n{\n    internal static void Go() => Process.Start("dotnet", "build");\n}\n'
        self.assertOne(groups.check_sources(DATA, world(Helper=helper)), "Helper.cs starts or writes")
        open_helper = helper.replace("Go()", "Go(string tool)").replace('"dotnet", "build"', "tool")
        self.assertOne(groups.check_sources(DATA, world(Helper=open_helper)), "Helper.cs starts or writes")


class LaunchTests(unittest.TestCase):
    def find(self, body, members=""):
        source = f"class OneTests\n{{\n    void Test()\n    {{\n{body}\n    }}\n{members}\n}}"
        return {(item.command, item.directory) for item in launches.find(source)}

    def test_commands_are_followed_through_variables_helpers_and_lists(self):
        helper = """    static void Dotnet(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = folder };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        Process.Start(start);
    }"""
        verb = '\n    static void Verb(string verb, string folder) => Dotnet(folder, [verb, "-nr:false"]);'
        temp = 'string one = Path.Combine(Path.GetTempPath(), "x");\n'
        for body, expected in ((temp + 'Dotnet(one, "pack", "-o", one);', {("dotnet pack", "temp")}),
                               (temp + 'Verb("restore", one);', {("dotnet restore", "temp")}),
                               (temp + 'Verb(folder: one, verb: "clean");', {("dotnet clean", "temp")}),
                               ('string[] query = ["msbuild", "x"];\nDotnet(FindRepoRoot(), [.. query, "y"]);', {("dotnet msbuild", "repository")}),
                               (temp + 'string[] both = fast ? ["build"] : ["test"];\nDotnet(one, both);', {("dotnet build", "temp"), ("dotnet test", "temp")}),
                               ('Dotnet(unknown, other);', {("dotnet <other>", "<unknown>")}),
                               ('string root = FindRepoRoot();\nDotnet(Path.Combine(root, "src"), "build");', {("dotnet build", "below repository")})):
            with self.subTest(body):
                self.assertEqual(expected, self.find(body, helper + verb * ("Verb(" in body)))

    def test_each_value_that_can_reach_a_start_counts(self):
        """The last one alone, or the first one alone, would hide a command."""
        start = 'var start = new ProcessStartInfo("dotnet") { WorkingDirectory = one };\n'
        temp = 'string one = Path.Combine(Path.GetTempPath(), "x");\n'
        both = {("dotnet build", "temp"), ("dotnet publish", "temp")}
        for body, expected in ((start + 'start.Arguments = "build";\nstart.Arguments = "publish";', both),
                               (start + 'start.Arguments = "build";\nif (fast) start.Arguments = "publish";', both),
                               (start + 'if (fast) start.Arguments = "build";', {("dotnet build", "temp"), ("dotnet", "temp")}),
                               (start + 'start.Arguments = "build";\nstart.WorkingDirectory = FindRepoRoot();', {("dotnet build", "temp"), ("dotnet build", "repository")}),
                               (start + 'if (fast) { start.ArgumentList.Add("build"); }\nelse { start.ArgumentList.Add("publish"); }\nstart.ArgumentList.Add("x");',
                                both | {("dotnet x", "temp")}),
                               ('string verb = "build";\nif (fast) { verb = "publish"; }\n' + start + "start.Arguments = verb;", both),
                               ('string verb = "build";\nverb = "publish";\n' + start + "start.Arguments = verb;", {("dotnet publish", "temp")}),
                               ('string verb = "publish";\nforeach (var item in items) { verb = "build"; }\n' + start + "start.Arguments = verb;", both),
                               ('string verb = "publish";\nfor (int i = 0; i < count; i++) verb = "build";\n' + start + "start.Arguments = verb;", both),
                               ('string verb = "build";\nwhile (more) {\n' + start + 'start.Arguments = verb;\nverb = "publish";\n}', both),
                               ('string verb = "publish";\nwhile (more) verb = "build";\n' + start + "start.Arguments = verb;", both),
                               ('string verb = "publish";\nitems.ForEach(item => { verb = "build"; });\n' + start + "start.Arguments = verb;", both),
                               ('string verb = "publish";\ntry { verb = "build"; } finally { }\n' + start + "start.Arguments = verb;", {("dotnet build", "temp")}),
                               (start + 'foreach (var item in items) { start.ArgumentList.Add("build"); }\nstart.ArgumentList.Add("publish");', both),
                               (start + 'for (int i = 0; i < count; i++) start.ArgumentList.Add("build");', {("dotnet build", "temp"), ("dotnet", "temp")}),
                               ('string[] all = [];\n' + start + 'foreach (var item in all) start.ArgumentList.Add(item);\nstart.ArgumentList.Add("build");',
                                {("dotnet build", "temp"), ("dotnet", "temp")}),
                               ('string[] all = ["build", "x"];\n' + start + "for (int i = 0; i < all.Length; i++) { start.ArgumentList.Add(all[i]); }", {("dotnet build", "temp")}),
                               (start + 'start.Arguments = "build";\nProcess.Start(start);\nstart = new ProcessStartInfo("nm");\nstart.Arguments = "publish";',
                                {("dotnet build", "temp"), ("nm publish", "inherited")})):
            with self.subTest(body):
                self.assertEqual(expected, self.find(temp + body))

    def test_a_branch_keeps_the_value_of_the_caller(self):
        members = '    static void Go(string verb, string folder) { if (fast) { verb = "build"; } Process.Start(new ProcessStartInfo("dotnet", verb) { WorkingDirectory = folder }); }'
        self.assertEqual({("dotnet build", "repository"), ("dotnet publish", "repository")}, self.find('Go("publish", FindRepoRoot());', members))

    def test_a_default_keeps_the_value_that_was_there(self):
        """`x ??= y` changes nothing if the caller, or a line before it, gave a value."""
        members = '    static void Go(string? verb, string folder) { verb ??= "build"; Process.Start(new ProcessStartInfo("dotnet", verb) { WorkingDirectory = folder }); }'
        self.assertEqual({("dotnet build", "repository"), ("dotnet publish", "repository")}, self.find('Go("publish", FindRepoRoot());', members))
        members = ('    static void Go(string? folder) { folder ??= Path.GetTempPath(); '
                   'Process.Start(new ProcessStartInfo("dotnet", "build") { WorkingDirectory = folder }); }')
        self.assertEqual({("dotnet build", "repository"), ("dotnet build", "temp")}, self.find("Go(FindRepoRoot());", members))
        self.assertEqual({("dotnet build", "repository"), ("dotnet build", "temp")}, self.find(
            'string? one = FindRepoRoot();\none ??= Path.GetTempPath();\nProcess.Start(new ProcessStartInfo("dotnet", "build") { WorkingDirectory = one });'))

    def test_a_helper_that_gets_the_launching_method_is_followed(self):
        helper = """internal static class Smoke
{
    public static async Task RunAsync(string app, bool mac, Func<string, string[], string, Task> run)
    {
        string publish = Path.GetDirectoryName(app)!;
        await run(app, ["--warm"], publish);
        string retry = publish + "-retry";
        string copy = Path.Combine(retry, "app");
        await run(copy, ["--check"], retry);
    }
}"""
        body = "await Smoke.RunAsync(exePath, true, Go);"
        members = "    static Task Go(string tool, string[] args, string folder) => Process.Start(new ProcessStartInfo(tool, args) { WorkingDirectory = folder });"
        source = f"class OneTests\n{{\n    void Test()\n    {{\n{body}\n    }}\n{members}\n}}"
        def found(text):
            code = launches.Source(source, {"Smoke": text})
            return {(item.command, item.directory) for item in code.launches()}, code.unresolved
        self.assertEqual(({("<exePath> --warm", "program"), ("<copy> --check", "<retry>")}, []), found(helper))
        self.assertIn(("<exePath> --warm", "<Root()>"), found(helper.replace('["--warm"], publish', '["--warm"], Root()'))[0])
        for unclear in ("", helper.replace("await run(copy", "await Again(run); await run(copy"), helper.replace("RunAsync", "Other")):
            with self.subTest(unclear[:60]):
                self.assertEqual(1, len(found(unclear)[1]))

    def test_the_starter_smoke_check_is_declared_as_it_runs(self):
        commands = hidden_work.permissions("LaneEW4aCngConfigPluginsTests")["commands"]
        self.assertEqual(["program"], commands["<exePath> --smoke-check"])
        self.assertEqual(["<retry>"], commands["<copy> --smoke-check"])
        self.assertFalse([command for command in commands if command.startswith("StarterSmoke")])

    def test_a_helper_without_a_caller_stays_unknown(self):
        self.assertEqual({("<tool>", "inherited")}, self.find("", "    static void Go(string tool) => Process.Start(tool);"))

    def test_local_functions_with_one_name_keep_their_own_commands(self):
        source = """class OneTests
{
    void A() { Run("a"); void Run(string x) => Process.Start("nm", x); }
    void B() { Run("b"); void Run(string x) => Process.Start("otool", x); }
}"""
        self.assertEqual({"nm a", "otool b"}, {item.command for item in launches.find(source)})


class RepositoryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = hidden_work.load_groups()
        cls.manifest = json.loads((ROOT / "tools/validation/modules.json").read_text(encoding="utf-8"))
        cls.graph = graph.build(graph.work_tree(ROOT), cls.manifest)

    def test_the_groups_match_the_suite(self):
        self.assertEqual([], groups.check(ROOT, self.graph))
        self.assertEqual({"templates-cng", "feed-consumers", "build-model-checks", "live-host", "built-samples"}, set(self.data["groups"]))

    def test_the_boundary_check_runs_the_guard(self):
        data = copy.deepcopy(self.data)
        del data["groups"]["live-host"]["classes"]["M9MacOsBaselineTests"]
        self.assertIn("Integration groups: M9MacOsBaselineTests is in no group", groups.check(ROOT, self.graph, data))
        source = Path(suite_budgets.__file__).read_text(encoding="utf-8")
        self.assertIn("return problems + integration_groups.check(root, g)", source)

    def test_every_filter_matches_only_its_own_classes(self):
        names = groups.full_names(groups.own_sources(ROOT, self.data))
        self.assertEqual({name for group in self.data["groups"].values() for name in group["classes"]}, set(names))
        for group, item in self.data["groups"].items():
            parts = [part.removeprefix("FullyQualifiedName~") for part in groups.group_filter(group, self.data, names).split("|")]
            matched = {name for name, full in names.items() if any(part in f"{full}.Case" for part in parts)}
            self.assertEqual(set(item["classes"]), matched, group)

    def test_a_checkout_with_declarations_needs_the_suite(self):
        data = changed(lambda d: d.update(suite="tests/Moved/Moved.csproj"))
        self.assertEqual(["Integration groups: the suite tests/Moved/Moved.csproj does not exist"], groups.check(ROOT, self.graph, data))
        with tempfile.TemporaryDirectory(prefix="ravia-groups-") as folder:
            self.assertEqual([], groups.check(folder, self.graph, data))

    def test_linked_files_are_checked(self):
        """The suite links all of tests/Shared, and a test class there would run without a group."""
        text = groups.test_classes
        with patch.object(groups, "test_classes", lambda source: ["N.SmokeTests"] if "class StarterSmoke" in source else text(source)):
            self.assertEqual(1, len([item for item in groups.check(ROOT, self.graph) if "StarterSmoke.cs is linked" in item]))

    def test_the_suite_stays_serial(self):
        text = (ROOT / HOME / "AssemblyInfo.cs").read_text(encoding="utf-8")
        self.assertIn("DisableTestParallelization = true", text)
        for name in ("GlobalRegistryAndZeroGc", "M4d1DiagnosticsNonParallel", "MacOsHostRegistry"):
            self.assertIn(name, text)

    def test_the_groups_do_not_reach_the_planner(self):
        """Routes stay as they are until W3. The manifest names no group, and the planner does not read the file."""
        text = (ROOT / "tools/validation/modules.json").read_text(encoding="utf-8")
        for name in self.data["groups"]:
            self.assertNotIn(f'"{name}"', text)
        for name in ("planner.py", "manifest_schema.py", "scheduler.py", "runner.py"):
            self.assertNotIn("integration_groups", (ROOT / "tools/validation" / name).read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
