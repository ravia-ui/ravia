"""Tests must not start builds, or use build outputs, that no project declares."""

from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import graph
import hidden_work

ROOT = Path(__file__).resolve().parents[3]
FILE = "tests/Ravia.Tests/OneTests.cs"
OWNER = f"tests/{hidden_work.BUILDING_SUITE}/OneTests.cs"
# The commit before W3 ended FE-08 to FE-10, and every test file from which it removed a build or a probe.
BEFORE_W3 = "7417d0b8"
BUILDS = """
Compiler.Tests/LaneBM16ReloadAndStaleFilesTests Compiler.Tests/LaneBM16StylesheetParserTests
Compiler.Tests/ModelBuildTests Host.MacOS.Tests/LaneDM9c2ExternalFixtureTests
Host.MacOS.Tests/M9HostExtractionIsolationTests Host.MacOS.Tests/M9MacOsBaselineTests
Tests/LaneAW2BidiRtlBordersTests Tests/LaneBW5NativeModuleRuntimeTests Tests/LaneEM16TokenAdoptionAndLearnTests
Tests/LaneEM9IsolatedBuildsAndNativeModesTests Tests/LaneEM9c1PreRestoreAndCpmTests
Tests/LaneEM9c3CleanConsumerAndRegistrationTests Tests/LaneEM9c3RegistrationAndDiagnosticsTests
Tests/LaneEW2PackageMacOsTests Tests/LaneEW3aWatchAndHotReloadTests Tests/LaneEW4aCngConfigPluginsTests
Tests/M4d2CliAndTemplatesTests Tests/M6a2SwiftPluginPipelineAndTemplateTests Tests/M6b/RustMsBuildPipelineTests
Tests/M9cJointIntegrationTests Tests/MobileNativeAotDefaultsTests
""".split()
PROBES = """
Host.MacOS.Tests/M9MacOsBaselineTests Tests/LaneAW2BidiRtlBordersTests Tests/LaneBW5NativeModuleRuntimeTests
Tests/LaneCM16CompositePartsTests Tests/LaneCM16ControlAdoptionTests Tests/LaneCW1TextAndErrorBoundaryTests
Tests/LaneCW2PickersAndShowcaseTests Tests/LaneCW3aTreeDrawerMenuTests Tests/LaneCW3bZeroGcAndLintTests
Tests/LaneCW4NavLinkAndUniversalLinksTests Tests/LaneCW6aFxControlsAndLightSceneTests
Tests/LaneEM16TokenAdoptionAndLearnTests Tests/LaneEM9IsolatedBuildsAndNativeModesTests
Tests/LaneEM9c3CleanConsumerAndRegistrationTests Tests/LaneEW2PackageMacOsTests Tests/LaneEW3aWatchAndHotReloadTests
Tests/LaneEW4aCngConfigPluginsTests Tests/LaneEW5aCngAndTemplateTests Tests/Wave9BM16F2IntegrationTests
Tests/Wave9CM16F3IntegrationTests Tests/Wave9DM16F4IntegrationTests
""".split()


def has_commit(name):
    try:
        return bool(graph.commit_tree(ROOT, name).files)
    except Exception:  # A shallow clone. The statements below hold the same patterns.
        return False


class HiddenWorkTests(unittest.TestCase):
    def builds(self, *lines, path=FILE):
        return hidden_work.findings(path, "\n".join(lines))[0]

    def outputs(self, *lines, path=FILE):
        return hidden_work.findings(path, "\n".join(lines))[1]

    def test_the_repository_has_no_hidden_build_and_no_undeclared_output(self):
        tree = graph.work_tree(ROOT)
        files = [path for path in tree.files if path.startswith("tests/") and path.endswith(".cs") and not any(
            graph.matches(glob, path) for glob in ("tests/Ravia.M9c.ExternalFixtures/**", "tests/Ravia.M16.CleanFeed/**",
                                                   "tests/SurfaceTimeoutVerification/**"))]
        texts = {path: raw.decode("utf-8-sig") for path, raw in tree.read(files).items()}
        self.assertEqual({}, {path: found for path, text in texts.items()
                              if any(found := hidden_work.findings(path, text))})
        for key in hidden_work.ALLOWED:
            with self.subTest(key), patch.dict(hidden_work.ALLOWED):
                del hidden_work.ALLOWED[key]
                self.assertTrue(any(hidden_work.findings(key[0], texts[key[0]])), "This exception is no longer needed")

    @unittest.skipUnless(has_commit(BEFORE_W3), "The history does not reach the commit before W3")
    def test_every_file_that_w3_cleaned_is_reported_when_it_comes_back(self):
        paths = {name: f"tests/Ravia.{name}.cs" for name in {*BUILDS, *PROBES}}
        old = graph.commit_tree(ROOT, BEFORE_W3).read(paths.values())
        for name, path in sorted(paths.items()):
            with self.subTest(name):
                builds, outputs = hidden_work.findings(path, old[path].decode("utf-8-sig"))
                self.assertEqual((name in BUILDS, name in PROBES), (bool(builds), bool(outputs)))

    def test_removed_builds_are_reported_in_every_form(self):
        for line in ('var psi = new ProcessStartInfo("dotnet", arguments);', 'var psi = new ProcessStartInfo("dotnet");',
                     'var psi = new ProcessStartInfo { FileName = "dotnet", Arguments = $"build {app}" };',
                     'ProcessStartInfo start = new("dotnet");', 'ProcessStartInfo start = new("dotnet", ["build", app]);',
                     'Process.Start("dotnet", "build")!.WaitForExit();',
                     'using Process? build = Process.Start("dotnet", ["build", app]);',
                     '(code, text) = RunProcess(\n    "dotnet",\n    ["build", app, "-c", "Debug"],\n    root);',
                     'buildRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync("dotnet", ["build", app]);',
                     'static Task Run(string[] args, string folder) => RunProcessAsync("dotnet", args, folder);',
                     'const string Tool = "dotnet";', 'string with = Run("msbuild", query);', 'Run("cargo", "build");',
                     'string script = Path.Combine(root, "tools", "ravia-cargo-build.sh");',
                     'string script = Path.Combine(root, "tools/ravia-cargo-build.sh");',
                     'string script = $"{root}/tools/ravia-cargo-build.sh";',
                     'Process.Start("bash", "-c \\"dotnet build\\"");',
                     'Process.Start("/usr/bin/env", "dotnet build");',
                     'Process.Start("/usr/local/bin/dotnet", ["build", app]);',
                     "await ReleaseEngine.BuildAsync(root);"):
            with self.subTest(line):
                self.assertEqual(1, len(self.builds(line)))
                self.assertEqual([], self.builds(line, path=OWNER))

    def test_names_that_are_only_compared_or_faked_start_nothing(self):
        self.assertEqual([], self.builds(
            'if (file == "dotnet" && args[0] == "build") { }', 'Assert.Equal("dotnet", startInfo.FileName);',
            'Assert.Contains(runner.Calls, static c => c.FileName == "dotnet");', 'case ("dotnet", "restore"):',
            'runner.When("dotnet", "build", ok);', 'if (file is "cargo" or "dotnet") { }', '// Run("dotnet", "build");',
            'string text = File.ReadAllText(Path.Combine(root, "tools", "ravia-cargo-build.sh"));',
            'Assert.Contains("dotnet publish failed", error);',
            'throw new InvalidOperationException("Run dotnet build first.");'))
        self.assertEqual(1, len(self.builds('if (file == "dotnet") { Run("dotnet", "build"); }')))

    def test_h2_nested_builds_and_engine_probes_wrapped_in_assertions_are_still_caught(self):
        for line in (
            'Assert.Equal(0, await RunProcessAsync("dotnet", ["build", app]));',
            'Assert.Equal(0, RunProcess("cargo", "build --release"));',
            'throw new InvalidOperationException(Run("dotnet", "build"));',
        ):
            with self.subTest(build=line):
                self.assertEqual(1, len(self.builds(line)))
        for line in (
            'Assert.True(File.Exists(Path.Combine(root, "native/target/debug/libravia_native.dylib")));',
            'Assert.NotNull(NativeLibrary.Load(root + "/native/target/release/libravia_native.dylib"));',
        ):
            with self.subTest(probe=line):
                self.assertEqual(1, len(self.outputs(line)))

    def test_removed_probes_are_reported_in_every_form(self):
        for line in ('string dll = Path.Combine(root, "samples", "Ravia.Samples.M4b", "bin", config, "M4b.dll");',
                     'string tasks = Path.Combine(root, "src", "Ravia.App", "bin", "Release", "Ravia.App.Tasks.dll");',
                     'string app = root + "/samples/Ravia.Samples.M3a/bin/Debug/net11.0/Ravia.Samples.M3a";',
                     'string app = Path.Combine(root, "samples/Ravia.Samples.M3a", "bin/Debug/net11.0/M3a");',
                     'string engine = Path.Combine(root, "native", "target", "debug", "libravia_native.dylib");',
                     'string engineDir = Path.Combine(root, "native/target/debug");',
                     'File.Copy(root + "/native/target/release/libravia_native.a", copy);',
                     'string winBin = root + @"\\samples\\Ravia.Samples.M4b\\bin\\Debug\\M4b.dll";',
                     'string winBinEsc = root + "\\\\samples\\\\Ravia.Samples.M4b\\\\bin\\\\Debug\\\\M4b.dll";',
                     'Assembly app = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "One.dll"));',
                     'string folder = Path.Combine(root, "samples", "Ravia.Samples.M4b");\n'
                     'string output = Path.Combine(folder, "net11.0");\nstring dll = Path.Combine(folder, "bin", "M4b.dll");',
                     'foreach (string name in new[] { "One" }) { x = Path.Combine(root, "src", name, "bin", "Debug"); }'):
            with self.subTest(line):
                self.assertEqual(1, len(self.outputs(line)))
                self.assertEqual(1, len(self.outputs(line, path=OWNER)), "The building suite must declare its apps too")

    def test_one_declared_app_does_not_excuse_the_rest_of_the_file(self):
        declared = ['BuiltFixture app = BuiltFixtures.Get("M4b");', "string path = app.AssemblyPath;",
                    "Assembly one = Assembly.LoadFrom(path);",
                    'Assembly two = Assembly.LoadFrom(BuiltFixtures.Get("M2a").AssemblyPath);']
        self.assertEqual([], self.outputs(*declared))
        for line in ('string other = Path.Combine(root, "samples", "Ravia.Samples.M3a", "bin", "Debug", "M3a.dll");',
                     "Assembly three = Assembly.LoadFrom(found);"):
            self.assertEqual([line[:-1]], self.outputs(*declared, line))

    def test_folders_of_the_test_itself_are_no_probe(self):
        self.assertEqual([], self.outputs(
            'string dll = Path.Combine(tempRoot, "bin", "Release", "net11.0", "Smoke.dll");',
            'if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)) { }',
            'Run("/bin/bash", [Path.Combine(root, "src", "one.sh")]);', 'Run("/usr/bin/env", root + "/src/one.sh");',
            '// Path.Combine(root, "samples", "bin")', 'string text = "Ravia.Samples.M4b"; string bin = "bin/x";'))

    def test_text_is_split_into_statements_by_code_only(self):
        found = hidden_work.statements(
            'a = "x;{y}"; /* b; */ c = \'"\'; d = @"e""f;"; g = $$"""\n h; "i" {{j}} """; k = \';\'; l = "m\\";";')
        self.assertEqual(['a = "x;{y}"', "c = '\"'", 'd = @"e""f;"', 'g = $$"""\n h; "i" {{j}} """', "k = ';'",
                          'l = "m\\";"'], [item.text.strip() for item in found])


if __name__ == "__main__":
    unittest.main()
