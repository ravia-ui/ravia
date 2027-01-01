"""The groups of Ravia.Integration.Tests: their check and their test filter.

    python3 -B tools/validation/integration_groups.py list
    python3 -B tools/validation/integration_groups.py filter <group>

`integration_groups.json` declares the groups. `make check-boundaries` runs `check`, and `hidden_work.py` compares each
test file with what its class may do. `containment.py` runs the classes and looks at what they really start and write.
"""

import argparse
from collections import defaultdict
from pathlib import Path
import re
import sys

from graph import matches
import hidden_work
import launches

SHARING = {"private", "exclusive"}
GROUP_KEYS = {"about", "children", "classes"}
CLASS_KEYS = {"commands", "fixtures", "reads", "writes"}
TEST = re.compile(r"\s*(?:\w+\s*:\s*)?(?:\w+\.)*\w*(?:Fact|Theory)(?:Attribute)?\s*(?:\(|\Z)")
CLASS = re.compile(r"\bclass\s+(\w+)[^{;]*(\{)")
NAMESPACE = re.compile(r"\bnamespace\s+([\w.]+)\s*([;{])")
DIRECTIVE = re.compile(r"^[ \t]*#.*$", re.M)


def test_classes(source):
    """Full names of the classes that have a [Fact] or [Theory], also in a form of their own such as [UnixFact], and
    next to other attributes in one pair of brackets. Comments do not count."""
    code = launches.Source(source)
    plain = DIRECTIVE.sub(lambda match: " " * len(match[0]), code.code)
    bodies = [(match.start(2), code.close(match.start(2)), match[1]) for match in CLASS.finditer(plain)]
    spaces = [(match.start(), len(plain) if match[2] == ";" else code.close(match.start(2)), match[1]) for match in NAMESPACE.finditer(plain)]
    found = set()
    for match in re.finditer(r"\[", plain):
        before = plain[:match.start()].rstrip()[-1:]
        if before and before not in "{};]" or not any(TEST.match(plain[a:b]) for a, b in code.inside(match.start())):
            continue
        around = [body[2] for body in sorted(bodies) if body[0] < match.start() < body[1]]
        if around:
            outer = [space[2] for space in sorted(spaces) if space[0] < match.start() < space[1]]
            found.add(".".join([*outer, "+".join(around)]))
    return sorted(found)


def short(name):
    """The class name without its namespace and outer class."""
    return re.split(r"[.+]", name)[-1]


def area(target):
    """The project folder of a path, or the path itself for templates and tools."""
    parts = target.split("/")
    return target if parts[0] in ("templates", "tools") else "/".join(parts[:2])


def check_data(data):
    """Problems of the declarations alone."""
    problems, seen, places = [], defaultdict(list), data["places"]
    for name, place in places.items():
        if place.get("sharing") not in SHARING or not place.get("paths") or not place.get("about"):
            problems.append(f"place {name} needs paths, about, and sharing {' or '.join(sorted(SHARING))}")
    for name, group in data["groups"].items():
        if set(group) != GROUP_KEYS or not group["classes"]:
            problems.append(f"group {name} needs exactly {', '.join(sorted(GROUP_KEYS))}, and at least one class")
            continue
        for each, allowed in group["classes"].items():
            seen[each].append(name)
            if set(allowed) != CLASS_KEYS:
                problems.append(f"{each} needs exactly {', '.join(sorted(CLASS_KEYS))}")
                continue
            problems += [f"{each} writes to {place}, which is no declared place" for place in allowed["writes"] if place not in places]
            if not allowed["writes"]:
                problems += [f"{each} starts {command}, which writes, and declares no place for it"
                             for command in allowed["commands"] if hidden_work.BUILDS.match(command)]
    problems += [f"{each} is in more than one group: {', '.join(names)}" for each, names in seen.items() if len(names) > 1]
    used = {place for group in data["groups"].values() for each in group.get("classes", {}).values() for place in each.get("writes", ())}
    return problems + [f"no class writes to the place {name}" for name in sorted(places.keys() - used)]


def check_sources(data, sources, reads=None, linked=None):
    """Problems between the declarations and the C# files of the suite. sources, linked: path -> text, of the files in its
    folder and of those that the project links. reads: path -> areas."""
    problems, home = [], data["suite"].rpartition("/")[0]
    listed = {name for group in data["groups"].values() for name in group["classes"]}
    present = set()
    for path, text in sorted((linked or {}).items()):
        problems += [f"{path} is linked and has the test class {name}. Move it to {home}/{short(name)}.cs" for name in test_classes(text)]
    for path, text in sorted(sources.items()):
        names, stem = [short(name) for name in test_classes(text)], Path(path).stem
        present |= set(names)
        problems += [f"{path} has the test class {name}. Give it a file of its own: {home}/{name}.cs"
                     for name in names if f"{home}/{name}.cs" != path]
        problems += [f"{name} is in no group" for name in names if name not in listed]
        builds, fixtures = hidden_work.findings(path, text, data)
        problems += [f"{path} starts or writes something that its class does not declare: {item}" for item in builds]
        problems += [f"{path} uses an output or fixture that its class does not declare: {item}" for item in fixtures]
        if stem not in names or hidden_work.permissions(stem, data) is None:
            continue
        problems += [f"{stem} declares something that it no longer uses: {item}" for item in hidden_work.unused(path, text, data)]
        if reads is not None:
            declared, actual = set(hidden_work.permissions(stem, data)["reads"]), reads.get(path, set())
            problems += [f"{stem} reads {item} without declaring it" for item in sorted(actual - declared)]
            problems += [f"{stem} declares that it reads {item}, and does not" for item in sorted(declared - actual)]
    return problems + [f"{name} is in a group, but no such test class exists" for name in sorted(listed - present)]


def read(root, paths):
    return {path: (Path(root) / path).read_text(encoding="utf-8-sig") for path in paths}


def own_sources(root, data):
    """The C# files in the folder of the suite."""
    folder = Path(root) / data["suite"].rpartition("/")[0]
    return read(root, [path.relative_to(root).as_posix() for path in folder.rglob("*.cs")
                       if not {"bin", "obj"} & set(path.relative_to(folder).parts)])


def check(root, g, data=None):
    """Problems of the grouped suite in a checkout. A tree without the suite and without declarations has none."""
    try:
        data = data or hidden_work.load_groups()
    except ValueError as error:
        return [f"Integration groups: {error}"]
    if data["suite"] not in g.nodes:
        declared = (Path(root) / "tools/validation" / hidden_work.GROUPS.name).is_file()
        return [f"Integration groups: the suite {data['suite']} does not exist"] if declared else []
    found = check_data(data)
    if not found:
        reads = defaultdict(set)
        for reader in (*g.readers, *g.other_readers):
            reads[reader.test].add(area(reader.target))
        globs = [path for table in (g.exact, g.globs) for path, edges in table.items()
                 if data["suite"] in edges and edges[data["suite"]].kind == "linked Compile"]
        linked = [path for path in g.files if path.endswith(".cs") and any(matches(glob, path) for glob in globs)]
        found = check_sources(data, own_sources(root, data), reads, read(root, linked))
    return [f"Integration groups: {item}" for item in found]


def full_names(sources):
    """Class -> full name, from the C# files."""
    return {short(name): name for text in sources.values() for name in test_classes(text)}


def class_filter(name):
    """The filter of `dotnet test` for one class. The dot at the end keeps it from matching a longer name."""
    return f"FullyQualifiedName~{name}."


def group_filter(group, data, names):
    return "|".join(class_filter(names[each]) for each in data["groups"][group]["classes"])


def main(arguments=None):
    parser = argparse.ArgumentParser(description="Groups of the integration suite")
    actions = parser.add_subparsers(dest="action", required=True)
    actions.add_parser("list")
    data = hidden_work.load_groups()
    actions.add_parser("filter").add_argument("group", choices=data["groups"])
    options = parser.parse_args(arguments)
    if options.action == "filter":
        print(group_filter(options.group, data, full_names(own_sources(Path(__file__).resolve().parents[2], data))))
        return 0
    for name, group in data["groups"].items():
        print(f"{name}: {group['about']}\n  " + "\n  ".join(group["classes"]))
    return 0


if __name__ == "__main__":
    sys.exit(main())
