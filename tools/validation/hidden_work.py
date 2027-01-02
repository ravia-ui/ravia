"""Builds that a test starts, and build outputs that it uses, without declaring them. Reads text only.

A test project declares the apps it needs as fixtures, and BuiltFixtures.Get returns exactly the files that
this build made. A path into bin or native/target instead finds whatever an earlier build left there, and a
build inside a test hides work from every plan. Each finding is one statement, so a file with one correct
lookup is not excused for the next one.

One suite owns the tests which build. `integration_groups.json` puts each of its classes into one group and says what
the class may start and where, which built fixtures it uses, and where its builds write. A class there has no general
permission: everything that it starts must be declared for exactly that class. All other suites start no build, except
for the exact statements in ALLOWED. The files which really start a tool there are in PINNED, with a hash of their code:
what a start does can depend on any line around it, and only a person can judge that.

Static text limits:
- Detects command literals and path-suffixed literals (including absolute paths and `tools/ravia-cargo-build.sh`),
  shell/env invocations (`bash -c "dotnet build"`, `/usr/bin/env dotnet build`), `native/target/<profile>` with
  or without a trailing filename, and both `/` and `\\` path separators (`\\bin\\`).
- Does not execute C#. `launches.py` follows the commands of the grouped suite through variables and helper methods of
  the same file, and reports what it cannot resolve. Other suites are checked by literal only.
- Runtime nested-build observation in `processes.py` / `scheduler.py`, and `containment.py` for the
  grouped suite, provide the dynamic backstop.
"""

from collections import Counter, namedtuple
from functools import lru_cache
import hashlib
import json
from pathlib import Path
import re

GROUPS = Path(__file__).with_name("integration_groups.json")
PRIVATE = "private-temp"  # The place of folders that one test makes for itself.
Allowed = namedtuple("Allowed", "count reason")  # count: how often the statement is in the file.
RUST_PIPELINE = "tests/Ravia.Rust.Tests/RustMsBuildPipelineTests.cs"
SWIFT_GENERATOR = "tests/Ravia.Compiler.Tests/LaneBW5NativeModuleGeneratorTests.cs"
SWIFT_RUNTIME = "tests/Ravia.Tools.Tests/LaneBW5NativeModuleRuntimeTests.cs"
NATIVE_MODES = "tests/Ravia.Integration.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs"
WEB_HOST = "tests/Ravia.Web.Tests/WebDevHostTests.cs"
RELEASE_ENGINE = "tests/Shared/ReleaseEngine.cs"
STARTER_SMOKE = "tests/Shared/StarterSmoke.cs"
# (file, kind, whole statement) -> why it is neither a hidden build nor a stale output. Reviewed one by one. A build
# entry does not excuse an output, nor the other way round. Any change of the statement needs a new review.
ALLOWED = {
    ("tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs", "build",
     'var psi = new ProcessStartInfo("dotnet", $"\\"{lspDll}\\" --no-msbuild")'):
        Allowed(1, "Starts the language server from its own test output, builds nothing"),
    ("tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs", "output",
     'string nestedBinSrcDir = Path.Combine(underBinDir, "src", "bin")'):
        Allowed(1, "A folder that the test creates in its temporary workspace"),
    ("tests/Ravia.Tools.Tests/SetupCommandTests.cs", "build", 'private const string DotNetRoot = "/usr/local/share/dotnet"'):
        Allowed(1, "Fake DOTNET_ROOT directory path in an in-memory setup-command test environment, launches nothing"),
    (WEB_HOST, "build",
     'WasmAppHostPath = devHostDll, DotnetHostPath = "dotnet", LaunchBrowserMode = BrowserLaunchMode.Never, '
     'ForwardedArguments = ["--launch-browser", "invalid"],'):
        Allowed(1, "Starts Ravia.Web.DevHost.dll from its own test output, builds nothing"),
    (WEB_HOST, "build",
     'WasmAppHostPath = "/nonexistent/WasmAppHost.dll", DotnetHostPath = "/usr/local/share/dotnet/dotnet", '
     'ForwardedArguments = ["--use-staticwebassets", "--runtime-config", "app.runtimeconfig.json"],'):
        Allowed(1, "Constructs WebDevHostOptions in a unit test asserting StartInfo.FileName, builds nothing"),
    (WEB_HOST, "build",
     'string[] args = [ "--wasm-app-host", "/sdk/WasmAppHost.dll", "--dotnet-host", "/usr/local/share/dotnet/dotnet", '
     '"--project-dir", "/repo/MyWebApp", "--launch-browser", "auto", "--extra-before", "--", "--use-staticwebassets", '
     '"--runtime-config", "/repo/bin/app.runtimeconfig.json", ]'):
        Allowed(1, "Parses --dotnet-host CLI option in a unit test, launches nothing"),
    (WEB_HOST, "build",
     'Assert.True(WebDevHostOptions.TryParse( ["--wasm-app-host", "a.dll", "--launch-browser", "true"], static k => '
     'k == "DOTNET_HOST_PATH" ? "/custom/dotnet" : null, out WebDevHostOptions? alwaysOpts, out _))'):
        Allowed(1, "Parses DOTNET_HOST_PATH env lookup in a unit test, launches nothing"),
    (RUST_PIPELINE, "build", 'string script = Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh")'):
        Allowed(2, "This suite tests the script itself, on the M6b crate (samples/Ravia.Samples.M6b/rust/target) and on a temporary crate"),
    (RUST_PIPELINE, "build", 'string script = Path.Combine(repoRoot, "tools", "build-rust-xcframework.sh")'):
        Allowed(1, "This suite tests the script itself, on the M6b crate. It writes to the test's own folder and to $TMPDIR/ravia-rust-xcfw-*"),
    (SWIFT_RUNTIME, "build", 'var psi = new ProcessStartInfo("/usr/bin/swiftc")'):
        Allowed(1, "Compiles Swift files of the test into the test's own folder"),
    (SWIFT_GENERATOR, "build", 'if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/swiftc"))'):
        Allowed(1, "Looks for the compiler, starts nothing"),
    (SWIFT_GENERATOR, "build", 'var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/swiftc")'):
        Allowed(1, "Checks the types of generated Swift with -typecheck, which writes no output"),
    (RELEASE_ENGINE, "build",
     'foreach (string argument in (string[]) [ Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh"), "--manifest", '
     'Path.Combine(repoRoot, "native", "Cargo.toml"), "--package", "ravia_native", "--lib-name", "ravia_native", '
     '"--target-os", "desktop", "--profile", "release", "--crate-type", "both", ])'):
        Allowed(1, "The one declared Release engine build. Its callers are checked"),
    ("tests/Ravia.Tools.Tests/LaneEM9c3RegistrationAndDiagnosticsTests.cs", "output",
     "System.Reflection.Assembly asm = alc.LoadFromAssemblyPath(dllPath)"):
        Allowed(1, "An assembly that the test compiled itself"),
    ("tests/Ravia.Integration.Tests/LaneEW4aCngConfigPluginsTests.cs", "build",
     'dotnetRoot = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), '
     '"dotnet") : "/usr/local/share/dotnet"'):
        Allowed(1, "The usual folder of the SDK, where the test looks for workload packs"),
    ("tests/Ravia.Integration.Tests/NestedBuildEnvironment.cs", "build", "Directory.CreateDirectory(folder)"):
        Allowed(1, "The NuGet HTTP cache of this test run, in the run's own temporary folder"),
    ("tests/Ravia.Integration.Tests/NestedBuildEnvironment.cs", "build", "Directory.Delete(folder, recursive: true)"):
        Allowed(1, "Deletes the NuGet HTTP cache of this test run"),
    **{(NATIVE_MODES, "output", f'string {name} = Path.Combine(fakeRepo, "native", "target", {folders}"debug")'):
       Allowed(1, "A repository that the test creates")
       for name, folders in (("defaultDir", ""), ("threeDir", '"three", '), ("noSwDir", '"no-software", '))},
    (NATIVE_MODES, "output", 'string realSwLib = Path.Combine(repoRoot, "native", "target", "debug", libName)'):
        Allowed(1, "Only reads and compares the unified engine, which the project's own build makes"),
    ("tests/Ravia.Engine.Tests/SoftwareRendererPolicyTests.cs", "build",
     'p && string.Equals(Path.GetFileNameWithoutExtension(p), "dotnet", StringComparison.OrdinalIgnoreCase) ? p : "dotnet"'):
        Allowed(1, "Starts vstest on its own test output with temporary runtimeconfig.json for W5.1 separate-process policy proof, builds nothing"),
    ("tests/Ravia.Rendering.Tests/SoftwareRendererPolicyHostTests.cs", "build",
     'p && string.Equals(Path.GetFileNameWithoutExtension(p), "dotnet", StringComparison.OrdinalIgnoreCase) ? p : "dotnet"'):
        Allowed(1, "Starts vstest on its own test output with temporary runtimeconfig.json for W5.1 separate-process host policy proof, builds nothing"),
}

# Reviewed files that start a tool -> SHA-256 of their code, from `fingerprint`. Comments and white space do not count.
PINNED = {
    RUST_PIPELINE: "ed43168104ede1acd8bde32bf22c70b1f7cb30da80b09342087370aa2aef83e2",
    SWIFT_RUNTIME: "adcead27c11e66ff76db5382ae58e846ba4540c711996e2eeff6afd3ad04175b",
    SWIFT_GENERATOR: "d20ec1d5a02e54ce10eea49bce58c8562cd6705aa32e068a2bacd32e1b153c51",
    RELEASE_ENGINE: "0c17f644c3faccc7701e8b72aebe0977c468ba22e9e29d5edfc75a1ded1040e5",
    STARTER_SMOKE: "1e5762496b4ab42f8d243dfcaaf30c96a1d39031e926f102c62be222de00843f",
}

TOKEN = re.compile(
    r'(?P<comment>//[^\n]*|/\*.*?\*/)'
    r'|(?P<raw>\$*(?P<quotes>"{3,}).*?(?P=quotes)(?!"))'
    r'|(?P<text>(?:\$@|@\$|@)"(?:""|[^"])*"|\$?"(?:\\.|[^"\\\n])*")'
    r"|(?P<char>'(?:\\.[^'\n]*|[^'\\\n])')"
    r"|(?P<end>[;{}])", re.S)
# Every tool that builds. The first two do so only with one of these subcommands.
SUBCOMMANDS = {"dotnet": "build|clean|msbuild|new|pack|publish|restore|run|test", "cargo": "build|check|clippy|llvm-cov|run|test"}
COMPILERS = ("msbuild", "xcodebuild", "swiftc")
SCRIPTS = ("ravia-cargo-build.sh", "build-rust-xcframework.sh", "build-apple-xcframework.sh")
TOOL = "|".join(re.escape(name) for name in (*SUBCOMMANDS, *COMPILERS, *SCRIPTS))
# Exact tool/script name, or path ending in that tool/script (e.g. tools/ravia-cargo-build.sh, /usr/local/bin/dotnet).
COMMAND_PATH = re.compile(rf"(?:^|[/\\\"'])(?:{TOOL})(?:\.exe)?[\"']?\Z")
QUOTE = r"""(?:\\?["'])*"""  # Around the whole line, or around a program whose path may have spaces.
# One of them with arguments. An argument looks like an option, a path, a file or a value, and not like the next word of a message.
WITH_ARGUMENTS = "|".join((
    *(rf"{name}(?:\.exe)?{QUOTE}\s+(?:{verbs})\b" for name, verbs in SUBCOMMANDS.items()),
    rf"(?:{'|'.join(map(re.escape, (*COMPILERS, *SCRIPTS)))})(?:\.exe)?{QUOTE}(?:\s+(?:[-/$\"'{{]|\S+\.\w|build\b|restore\b)|\Z)"))
# The same inside a shell or env line (e.g. bash -c "dotnet build", /usr/bin/env swiftc -o one One.swift).
SHELL_COMMAND = re.compile(rf"(?:\A|&&|\|\||;|-c\s+[\"'][^\"']*?(?<![\w.-]))\s*(?:-c\s+)?{QUOTE}\s*(?:\S*[/\\]|(?<=[\"'])[^\"']*[/\\])?(?:{WITH_ARGUMENTS})")
# The name is compared with another one, given to a fake runner, or read as text.
HARMLESS = re.compile(
    r"(?:[=!]=|\bis(?:\s+not)?|\bor|\bEquals?\(|\bcase\s*\(?|\.When\(|\bContains\(|\bStartsWith\(|\bEndsWith\()\s*\Z"
    r"|\bFile\.ReadAllText\("
)
_DIRECT_HARMLESS_CALL = re.compile(r"(?:\bAssert\.\w+|\bthrow\s+new\s+\w+)\s*\Z")
STARTS_ENGINE_BUILD = re.compile(r"\bReleaseEngine\.Build\w*\(")
LOAD = re.compile(r"\bLoad(?:From|File|FromAssemblyPath)\(")
# With a second argument it reads a list in another folder, which proves nothing about the file.
DECLARED = re.compile(r"\bBuiltFixtures\.Get\(\s*[^,()]*\)")
ASSIGNED = re.compile(r"\b(\w+)\s*=(?![=>])")
PROJECT = re.compile(r'"(?:samples|src)"|(?:samples|src)[/\\]|\bRavia\.Samples\.\w+')
OUTPUT = re.compile(r'(?<!\\)"bin["/\\]|(?<!")(?<!usr)(?<!local)[/\\]+bin[/\\]+')
ENGINE_COMBINE = re.compile(r'"native",\s*"target"')
ENGINE_PATH = re.compile(
    r'native[/\\]target[/\\](?:[^"\s]*\.(?:dylib|so|dll|a|lib)\b'
    r'|(?:debug|release|three|no-software|llvm-cov-target|aarch64-[^"\\/\s]+)(?:[/\\]|\Z))',
    re.I,
)
ENGINE = re.compile(r'"native",\s*"target"|native[/\\]+target[/\\]+', re.I)

SUSPECT = re.compile("|".join(f"(?:{each})" for each in (
    TOOL, STARTS_ENGINE_BUILD.pattern, LOAD.pattern, OUTPUT.pattern, ENGINE.pattern)))

# Commands whose result is files. A class that starts one must say where they go.
BUILDS = re.compile(rf"(?:\S*/)?(?:dotnet (?:{SUBCOMMANDS['dotnet']})|cargo|{'|'.join(COMPILERS)}|env|(?:ba|z)?sh -c)\b"
                    r"|ReleaseEngine\.|.*\.sh\Z")
FIXTURE = re.compile(r"\bBuiltFixtures\.Get\b\s*(\(?)")

# strings: (code before it, literal) of each one. code: the text with every literal blanked out.
Statement = namedtuple("Statement", "text strings code")


def _unquote(literal):
    """Return the logical inner text of a C# string literal for command pattern matching."""
    text = literal
    is_verbatim = False
    while text and text[0] in ("$", "@"):
        if text[0] == "@":
            is_verbatim = True
        text = text[1:]
    if text.startswith('"""') and text.endswith('"""'):
        quotes = len(text) - len(text.lstrip('"'))
        return text[quotes:-quotes]
    if len(text) >= 2 and text[0] == '"' and text[-1] == '"':
        inner = text[1:-1]
        if is_verbatim:
            return inner.replace('""', '"')
        return inner.replace(r'\"', '"').replace(r"\\", "\\")
    return text


def _is_harmless_context(before):
    if HARMLESS.search(before):
        return True
    # Excuse Assert.*(...) / throw new *(...) ONLY when the literal is a direct argument
    # of that call, with no inner call (such as RunProcess/File.Exists/NativeLibrary.Load) opened inside it.
    depth = 0
    for idx in range(len(before) - 1, -1, -1):
        ch = before[idx]
        if ch == ")":
            depth += 1
        elif ch == "(":
            if depth == 0:
                return bool(_DIRECT_HARMLESS_CALL.search(before[:idx]))
            depth -= 1
    return False


def _is_hidden_command_literal(before, literal):
    if _is_harmless_context(before):
        return False
    inner = _unquote(literal)
    if COMMAND_PATH.search(inner):
        return True
    if SHELL_COMMAND.search(inner):
        return True
    return False


def _is_engine_probe(item):
    if ENGINE_COMBINE.search(item.text):
        return True
    for before, literal in item.strings:
        if _is_harmless_context(before):
            continue
        inner = _unquote(literal)
        if not re.search(r"\s", inner) and ENGINE_PATH.search(inner):
            return True
    return False


def statements(source):
    """The statements of a C# file without comments."""
    parts, code, strings, last, found = [], [], [], 0, []

    def add(text, literal=False):
        parts.append(text)
        code.append(" " * len(text) if literal else text)

    def close():
        if "".join(parts).strip():
            found.append(Statement("".join(parts), tuple(strings), "".join(code)))
        for each in (parts, code, strings):
            each.clear()
    for match in TOKEN.finditer(source):
        add(source[last:match.start()])
        last = match.end()
        if match["end"]:
            close()
        elif not match["comment"]:
            if match["raw"] or match["text"]:
                strings.append(("".join(parts), match[0]))
            add(match[0], literal=True)
    add(source[last:])
    close()
    return found


def carriers(found, starts):
    """Variables that hold a value matching `starts`, directly or through other variables."""
    values = [(match[1], starts.search(item.text, match.end()), set(re.findall(r"\w+", item.code[match.end():])))
              for item in found if (match := ASSIGNED.search(item.code))]
    names, before = set(), None
    while names != before:
        before = set(names)
        names |= {name for name, direct, words in values if direct or words & before}
    return names


def no_duplicates(pairs):
    """A JSON object that names nothing twice. json.load would keep only the last one."""
    found = {}
    for key, value in pairs:
        if key in found:
            raise ValueError(f"{GROUPS.name} names {key} twice")
        found[key] = value
    return found


@lru_cache
def load_groups(path=GROUPS):
    return json.loads(Path(path).read_text(encoding="utf-8"), object_pairs_hook=no_duplicates)


def grouped_suite(groups=None):
    """The one suite whose tests may build."""
    return Path((groups or load_groups())["suite"]).stem


def permissions(name, groups=None):
    """What a class may do, or None if it is in no group or in two."""
    found = [group["classes"][name] for group in (groups or load_groups())["groups"].values() if name in group["classes"]]
    return found[0] if len(found) == 1 else None


def used(source):
    """(launches, fixture names) of a file of the grouped suite."""
    import launches  # It reads C# with the patterns above.
    code, names = launches.Source(source), []
    for match in FIXTURE.finditer(code.code):
        arguments = code.inside(match.end() - 1) if match[1] else []
        if len(arguments) == 2 and code.place(arguments[1]) == {"temp"}:
            continue  # A list that the test wrote into its own folder.
        name = source[slice(*code.strip(arguments[0]))] if arguments else "unknown"
        names.append((_unquote(name) if name.startswith('"') else f"<{name}>", source[slice(*code.statement(match.start()))]))
    return code, names


def undeclared(path, source, groups):
    """(starts and writes, fixtures) of one file of the grouped suite that its class does not declare."""
    parts = path.split("/")
    allowed = permissions(Path(path).stem, groups) if len(parts) == 3 else None
    allowed = allowed or {"commands": {}, "fixtures": [], "writes": []}
    code, fixtures = used(source)
    found, problems, writes = code.launches(), [], allowed["writes"]
    for item in found:
        builds = BUILDS.match(item.command)
        if item.directory not in allowed["commands"].get(item.command, ()) \
                or builds and (not writes or item.directory == "temp" and PRIVATE not in writes) \
                or item.command.startswith("ReleaseEngine.") and "engine-release" not in writes \
                or item.command == "dotnet new" and not (PRIVATE in writes and code.has_private_hive(item.span)):
            problems.append(item.span)
    problems += code.unresolved + code.loose_settings()
    # A class without a place of its own writes nothing, so there even a path that cannot be followed is a problem.
    problems += code.writes("repository", "below repository") if PRIVATE in writes else code.writes()
    known = code.calls_to_start()

    def is_loose_script(literal):
        """A build script that no launch above runs. Its path may go to something that this file does not show."""
        name = re.split(r"[/\\]", _unquote(literal))[-1]
        return name.endswith(".sh") and not any(item.command.endswith(name) for item in found)
    # A start in a form that launches.py does not read: a bare Process, or a tool name given to another call or variable.
    problems += [match.span() for match in re.finditer(r"\bnew\s+(?:System\.Diagnostics\.)?Process\s*[({]", code.code)]
    for match in TOKEN.finditer(source):
        if (match["text"] or match["raw"]) and not any(start <= match.start() < end for start, end in known) \
                and _is_hidden_command_literal(source[max(0, match.start() - 200):match.start()], match[0]) \
                and (code.hands_over(match.start()) or is_loose_script(match[0])):
            problems.append(code.statement(match.start()))
    return ([re.sub(r"\s+", " ", source[start:end].strip()) for start, end in sorted(set(problems))],
            [re.sub(r"\s+", " ", text.strip()) for name, text in fixtures if name not in allowed["fixtures"]])


def unused(path, source, groups=None):
    """Commands, working directories and fixtures that a class declares, and no longer uses."""
    allowed = permissions(Path(path).stem, groups)
    code, fixtures = used(source)
    found, names = {(item.command, item.directory) for item in code.launches()}, {name for name, _ in fixtures}
    return [f"{command} in {directory}" for command, directories in allowed["commands"].items() for directory in directories
            if (command, directory) not in found] + [f"fixture {name}" for name in allowed["fixtures"] if name not in names]


def findings(path, source, groups=None):
    """(nested builds, undeclared outputs) of one test file without the reviewed ones, each as the text of a statement."""
    builds, outputs = all_findings(path, source, groups)
    return not_allowed(path, "build", builds) + unreviewed(path, source), not_allowed(path, "output", outputs)


def not_allowed(path, kind, texts):
    """The statements that no entry of ALLOWED covers, and those beyond its count."""
    seen, found = Counter(), []
    for text in texts:
        seen[text] += 1
        if (entry := ALLOWED.get((path, kind, text))) is None or seen[text] > entry.count:
            found.append(text)
    return found


def fingerprint(source):
    """SHA-256 of the code of a C# file, without comments and with one space for each white space. Literals count as they are."""
    parts, last, source = [], 0, source.replace("\r\n", "\n")
    for match in TOKEN.finditer(source):
        if not match["end"]:
            parts += [*source[last:match.start()].split(), *([] if match["comment"] else [match[0]])]
            last = match.end()
    return hashlib.sha256(" ".join([*parts, *source[last:].split()]).encode()).hexdigest()


def unreviewed(path, source):
    """The change of a pinned file, as a finding."""
    if path not in PINNED or (now := fingerprint(source)) == PINNED[path]:
        return []
    return [f"{path} starts a tool and has changed since its review. Check each start in it: the program, all arguments, "
            f"the folder and where it writes. Then set its value in PINNED of tools/validation/hidden_work.py to {now}"]


def all_findings(path, source, groups=None):
    """What `findings` gives, with the reviewed statements."""
    groups = groups or load_groups()
    grouped = path.split("/")[1] == grouped_suite(groups)
    if not grouped and not SUSPECT.search(source):
        return [], []
    found = statements(source)
    known, builds, outputs = {}, [], []

    def comes_from(item, starts):
        """Whether the statement names such a value, or a variable that holds one."""
        if starts.search(item.text):
            return True
        if starts not in known:
            known[starts] = carriers(found, starts)
        return bool(known[starts] & set(re.findall(r"\w+", item.code)))
    for item in found:
        text = re.sub(r"\s+", " ", item.text.strip())
        if not grouped and (STARTS_ENGINE_BUILD.search(item.text) or any(
                _is_hidden_command_literal(before, literal) for before, literal in item.strings)):
            builds.append(text)
        if _is_engine_probe(item) or OUTPUT.search(item.text) and comes_from(item, PROJECT) \
                or LOAD.search(item.text) and not comes_from(item, DECLARED):
            outputs.append(text)

    if grouped:
        starts, fixtures = undeclared(path, source, groups)
        builds, outputs = builds + starts, outputs + fixtures
    return builds, outputs
