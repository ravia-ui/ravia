"""Builds that a test starts, and build outputs that it uses, without declaring them. Reads text only.

A test project declares the apps it needs as fixtures, and BuiltFixtures.Get returns exactly the files that
this build made. A path into bin or native/target instead finds whatever an earlier build left there, and a
build inside a test hides work from every plan. Each finding is one statement, so a file with one correct
lookup is not excused for the next one.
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
    ("tests/Ravia.Web.Tests/WebDevHostTests.cs", 'DotnetHostPath = "dotnet"'):
        "Starts Ravia.Web.DevHost.dll from its own test output, builds nothing",
    ("tests/Ravia.Rust.Tests/RustMsBuildPipelineTests.cs", 'Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh")'):
        "This suite tests the script itself, on the M6b crate and on one of its own, in temporary folders",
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
COMMAND = re.compile(r'"(?:dotnet|msbuild|cargo|xcodebuild|ravia-cargo-build\.sh)(?:\.exe)?"\Z')
# The name is compared with another one, given to a fake runner, or part of a file that the test reads.
HARMLESS = re.compile(r"(?:[=!]=|\bis(?:\s+not)?|\bor|\bEquals?\(|\bcase\s*\(?|\.When\()\s*\Z|\bFile\.ReadAllText\(")
STARTS_ENGINE_BUILD = re.compile(r"\bReleaseEngine\.Build\w*\(")
LOAD = re.compile(r"\bLoad(?:From|File|FromAssemblyPath)\(")
DECLARED = re.compile(r"\bBuiltFixtures\.Get\(")
ASSIGNED = re.compile(r"\b(\w+)\s*=(?![=>])")
PROJECT = re.compile(r'"(?:samples|src)"|(?:samples|src)/|\bRavia\.Samples\.\w+')
OUTPUT = re.compile(r'"bin["/]|(?<!")(?<!usr)(?<!local)/bin/')
ENGINE = re.compile(r'"native",\s*"target"|native/target/[^"]*\.(?:dylib|so|dll|a|lib)\b')

SUSPECT = re.compile("|".join(f"(?:{each})" for each in (
    r'"(?:dotnet|msbuild|cargo|xcodebuild|ravia-cargo-build)', STARTS_ENGINE_BUILD.pattern, LOAD.pattern,
    OUTPUT.pattern, ENGINE.pattern)))

# strings: (code before it, literal) of each one. code: the text with every literal blanked out.
Statement = namedtuple("Statement", "text strings code")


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
                COMMAND.search(literal) and not HARMLESS.search(before) for before, literal in item.strings)):
            builds.append(text)
        if ENGINE.search(item.text) or OUTPUT.search(item.text) and comes_from(item, PROJECT) \
                or LOAD.search(item.text) and not comes_from(item, DECLARED):
            outputs.append(text)

    def reviewed(text):
        return any(file == path and part in text for file, part in ALLOWED)
    return [text for text in builds if not reviewed(text)], [text for text in outputs if not reviewed(text)]
