"""Builds that a test starts, and build outputs that it uses, without declaring them. Reads text only.

A test project declares the apps it needs as fixtures, and BuiltFixtures.Get returns exactly the files that
this build made. A path into bin or native/target instead finds whatever an earlier build left there, and a
build inside a test hides work from every plan. Each finding is one statement, so a file with one correct
lookup is not excused for the next one.

Static text limits:
- Detects command literals and path-suffixed literals (including absolute paths and `tools/ravia-cargo-build.sh`),
  shell/env invocations (`bash -c "dotnet build"`, `/usr/bin/env dotnet build`), `native/target/<profile>` with
  or without a trailing filename, and both `/` and `\\` path separators (`\\bin\\`).
- Does not execute C# or evaluate command names assembled dynamically across separate methods or via reflection;
  runtime nested-build observation in `processes.py` / `scheduler.py` provides the dynamic backstop.
"""

from collections import namedtuple
import re

# The suite that owns the tests which build. Every other suite must name each exception below.
BUILDING_SUITE = "Ravia.Integration.Tests"
# (file, text of the statement) -> why it is neither a hidden build nor a stale output. Reviewed one by one.
ALLOWED = {
    ("tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs", 'new ProcessStartInfo("dotnet", $"\\"{lspDll}\\"'):
        "Starts the language server from its own test output, builds nothing",
    ("tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs", 'Path.Combine(underBinDir, "src", "bin")'):
        "A folder that the test creates in its temporary workspace",
    ("tests/Ravia.Tests/SetupCommandTests.cs", 'private const string DotNetRoot = "/usr/local/share/dotnet"'):
        "Fake DOTNET_ROOT directory path in an in-memory setup-command test environment, launches nothing",
    ("tests/Ravia.Web.Tests/WebDevHostTests.cs", 'DotnetHostPath = "dotnet"'):
        "Starts Ravia.Web.DevHost.dll from its own test output, builds nothing",
    ("tests/Ravia.Web.Tests/WebDevHostTests.cs", 'DotnetHostPath = "/usr/local/share/dotnet/dotnet"'):
        "Constructs WebDevHostOptions in a unit test asserting StartInfo.FileName, builds nothing",
    ("tests/Ravia.Web.Tests/WebDevHostTests.cs", '"--dotnet-host", "/usr/local/share/dotnet/dotnet"'):
        "Parses --dotnet-host CLI option in a unit test, launches nothing",
    ("tests/Ravia.Web.Tests/WebDevHostTests.cs", 'k == "DOTNET_HOST_PATH" ? "/custom/dotnet" : null'):
        "Parses DOTNET_HOST_PATH env lookup in a unit test, launches nothing",
    ("tests/Ravia.Rust.Tests/RustMsBuildPipelineTests.cs", 'Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh")'):
        "This suite tests the script itself, on the M6b crate (samples/Ravia.Samples.M6b/rust/target) and on a temporary crate",
    ("tests/Shared/ReleaseEngine.cs", '"ravia-cargo-build.sh"'):
        "The one declared Release engine build. Its callers are checked",
    ("tests/Ravia.Tests/LaneEM9c3RegistrationAndDiagnosticsTests.cs", "alc.LoadFromAssemblyPath(dllPath)"):
        "An assembly that the test compiled itself",
    ("tests/Ravia.Integration.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs", 'Path.Combine(fakeRepo, "native", "target"'):
        "A repository that the test creates",
    ("tests/Ravia.Integration.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs", 'Path.Combine(repoRoot, "native", "target"'):
        "Compares the engines of the native modes, which the project's own build makes",
}

TOKEN = re.compile(
    r'(?P<comment>//[^\n]*|/\*.*?\*/)'
    r'|(?P<raw>\$*(?P<quotes>"{3,}).*?(?P=quotes)(?!"))'
    r'|(?P<text>(?:\$@|@\$|@)"(?:""|[^"])*"|\$?"(?:\\.|[^"\\\n])*")'
    r"|(?P<char>'(?:\\.[^'\n]*|[^'\\\n])')"
    r"|(?P<end>[;{}])", re.S)
# Exact tool/script name, or path ending in that tool/script (e.g. tools/ravia-cargo-build.sh, /usr/local/bin/dotnet).
COMMAND_PATH = re.compile(r'(?:^|[/\\])(?:dotnet|msbuild|cargo|xcodebuild|ravia-cargo-build\.sh)(?:\.exe)?\Z')
# Shell/env argument invoking a build tool (e.g. bash -c "dotnet build", /usr/bin/env dotnet build).
SHELL_COMMAND = re.compile(
    r'(?:^\s*(?:-c\s+)?["\']?\s*(?:(?:\S*[/\\])?(?:dotnet|msbuild|cargo|xcodebuild)(?:\.exe)?\s+'
    r'(?:build|restore|publish|pack|test|run|msbuild|check|clippy|llvm-cov)\b'
    r'|(?:\S*[/\\])?ravia-cargo-build\.sh(?:\s+--?|\Z)))'
    r'|(?:-c\s+["\'][^"\']*\b(?:dotnet\s+(?:build|restore|publish|pack|test|run|msbuild)'
    r'|cargo\s+(?:build|test|check|clippy|llvm-cov)|msbuild(?:\.exe)?\b|xcodebuild\b|ravia-cargo-build\.sh\b))'
)
# The name is compared with another one, given to a fake runner, or read as text.
HARMLESS = re.compile(
    r"(?:[=!]=|\bis(?:\s+not)?|\bor|\bEquals?\(|\bcase\s*\(?|\.When\(|\bContains\(|\bStartsWith\(|\bEndsWith\()\s*\Z"
    r"|\bFile\.ReadAllText\("
)
_DIRECT_HARMLESS_CALL = re.compile(r"(?:\bAssert\.\w+|\bthrow\s+new\s+\w+)\s*\Z")
STARTS_ENGINE_BUILD = re.compile(r"\bReleaseEngine\.Build\w*\(")
LOAD = re.compile(r"\bLoad(?:From|File|FromAssemblyPath)\(")
DECLARED = re.compile(r"\bBuiltFixtures\.Get\(")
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
    r'(?:dotnet|msbuild|cargo|xcodebuild|ravia-cargo-build\.sh)', STARTS_ENGINE_BUILD.pattern, LOAD.pattern,
    OUTPUT.pattern, ENGINE.pattern)))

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


def findings(path, source):
    """(nested builds, undeclared outputs) of one test file, each as the text of a statement."""
    if not SUSPECT.search(source):
        return [], []
    found = statements(source)
    suite = path.split("/")[1]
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
        if suite != BUILDING_SUITE and (STARTS_ENGINE_BUILD.search(item.text) or any(
                _is_hidden_command_literal(before, literal) for before, literal in item.strings)):
            builds.append(text)
        if _is_engine_probe(item) or OUTPUT.search(item.text) and comes_from(item, PROJECT) \
                or LOAD.search(item.text) and not comes_from(item, DECLARED):
            outputs.append(text)

    def reviewed(text):
        return any(file == path and part in text for file, part in ALLOWED)
    return [text for text in builds if not reviewed(text)], [text for text in outputs if not reviewed(text)]
