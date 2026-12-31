"""Static dependency graph of the repository.

Project files are read as text. MSBuild, Cargo and restore never run, so conditions are not
evaluated: every conditional edge counts. An edge that cannot be read is reported as
unresolved, and the planner then falls back to full validation.
"""

from collections import defaultdict, deque
from dataclasses import dataclass, field
from functools import lru_cache
import itertools
import os
from pathlib import Path
import posixpath
import re
import tomllib
import xml.etree.ElementTree as ET

import changes

ROOT = "/@repo/"
BUILD_FILES = (".csproj", ".props", ".targets", ".proj", ".slnx")
IMPLICIT = ("Directory.Build.props", "Directory.Packages.props", "Directory.Build.targets")
PROPERTY = re.compile(r"\$\(([A-Za-z_][\w.-]*)\)")
NORMALIZE = re.compile(r"\$\(\[(?:MSBuild|System\.IO\.Path)\]::(?:NormalizePath|GetFullPath)\('([^']*)'\)\)")
# Values that differ per build and never choose a source file.
VARIABLE = {"Configuration", "TargetFramework", "TargetFrameworks", "RuntimeIdentifier", "Platform",
            "BaseOutputPath", "BaseIntermediateOutputPath", "OutputPath", "IntermediateOutputPath",
            "OutDir", "PublishDir", "Version", "PackageVersion"}
# Values that point outside the repository.
EXTERNAL = {"HOME", "NuGetPackageRoot", "MSBuildExtensionsPath", "MSBuildToolsPath",
            "MSBuildSDKsPath", "NetCoreTargetingPackRoot", "AndroidSdkDirectory",
            "AndroidNdkDirectory", "DOTNET_HOST_PATH", "TMPDIR", "USERPROFILE"}
# Items that name packages, symbols or settings instead of files.
NOT_FILES = {"PackageReference", "PackageVersion", "PackageDownload", "Using", "InternalsVisibleTo",
             "FrameworkReference", "KnownFrameworkReference", "RuntimeHostConfigurationOption",
             "DirectPInvoke", "LinkerArg", "AssemblyAttribute", "SupportedPlatform", "Reference",
             "TrimmerRootAssembly", "ProjectCapability", "CompilerVisibleProperty",
             "CompilerVisibleItemMetadata", "NativeSystemLibrary", "GlobalPackageReference"}
SOURCES = {"Compile", "AdditionalFiles", "EmbeddedResource", "Content"}
TOP = "(?:" + "|".join(changes.SOURCE_FOLDERS) + ")"
STRING = re.compile(r'"([^"\\\n]*)"')
# Project settings. A test that names a project and no other kind of file only checks these.
SETTINGS = ("csproj", "props", "targets", "proj", "slnx", "nuspec")
BARE = re.compile('"' + TOP + '/?"')
START = re.compile(TOP + r"(?:/|\Z)")
OUTPUT = re.compile(r"(?:^|/)(?:bin|obj|target|artifacts|native/build)/")
TEST_CLASS = re.compile(r"\bclass\s+(\w+)")


@lru_cache(maxsize=None)
def pattern(glob):
    """`**/` spans directories, `*` and `?` stay within one name."""
    out = ""
    for part in re.findall(r"\*\*/|\*\*|\*|\?|[^*?]+", glob):
        out += {"**/": "(?:.*/)?", "**": ".*", "*": "[^/]*", "?": "[^/]"}.get(part) or re.escape(part)
    return re.compile(out + r"\Z", re.DOTALL)


def matches(glob, path):
    return pattern(glob).match(path) is not None


class Tree:
    """A set of files and a way to read some of them: the checkout, or an older commit."""

    def __init__(self, files, read):
        self.files = frozenset(files)
        self.read = read
        self.directories = frozenset(parent for path in self.files for parent in parents(path))


def parents(path):
    while "/" in path:
        path = path.rsplit("/", 1)[0]
        yield path


def work_tree(root):
    root = Path(root)
    listed = changes.split(changes.git(root, "ls-files", "-z", "--cached", "--others",
                                       "--exclude-standard"))

    def read(paths):
        return {path: (root / path).read_bytes() for path in paths}
    return Tree((path for path in listed if os.path.lexists(root / path)), read)


def commit_tree(root, sha):
    blobs = {}
    for entry in changes.split(changes.git(root, "ls-tree", "-r", "-z", sha)):
        meta, path = entry.split("\t", 1)
        blobs[path] = meta.split()[2]

    def read(paths):
        paths = list(paths)
        raw = changes.git(root, "cat-file", "--batch",
                          stdin="".join(blobs[path] + "\n" for path in paths).encode())
        found, at = {}, 0
        for path in paths:
            end = raw.index(b"\n", at)
            size = int(raw[at:end].split()[2])
            found[path] = raw[end + 1:end + 1 + size]
            at = end + size + 2
        return found
    return Tree(blobs, read)


@dataclass(frozen=True)
class Edge:
    kind: str
    via: str


@dataclass(frozen=True)
class Reader:
    """A test that opens repository files by path. No project reference shows this."""
    test: str
    project: str
    target: str
    classes: tuple
    starts_process: bool = False  # It may build the project it names, not only read its text.
    settings_only: bool = False   # It names the project, but opens no source file by name or pattern.


@dataclass
class Graph:
    nodes: set = field(default_factory=set)
    references: dict = field(default_factory=lambda: defaultdict(dict))  # node -> target -> Edge
    exact: dict = field(default_factory=lambda: defaultdict(dict))       # path -> node -> Edge
    globs: dict = field(default_factory=lambda: defaultdict(dict))       # glob -> node -> Edge
    files: frozenset = frozenset()
    platforms: dict = field(default_factory=dict)
    solution: set = field(default_factory=set)
    shared: set = field(default_factory=set)
    readers: list = field(default_factory=list)
    # Reads that routing does not use: in the reader's own folder, or by a file that belongs to no project.
    other_readers: list = field(default_factory=list)
    unresolved: list = field(default_factory=list)
    opaque: tuple = ()

    def problem(self, source, detail):
        item = {"source": source, "detail": detail}
        if item not in self.unresolved:
            self.unresolved.append(item)

    def owner(self, path):
        """The deepest project or crate folder that holds the file."""
        for folder in itertools.chain(parents(path), [""]):
            for node in self.folders.get(folder, ()):
                return node
        return None

    @property
    def folders(self):
        if not hasattr(self, "_folders"):
            self._folders = defaultdict(list)
            for node in sorted(self.nodes):
                if "#" not in node:
                    self._folders[posixpath.dirname(node)].append(node)
        return self._folders

    def direct(self, path):
        """Nodes that have the file as an input of their own."""
        found = dict(self.exact.get(path, {}))
        for glob, nodes in self.globs.items():
            if matches(glob, path):
                for node, edge in nodes.items():
                    found.setdefault(node, edge)
        folder = posixpath.dirname(path)
        siblings = self.folders.get(folder, []) if path in self.nodes else []
        owner = path if path in siblings else self.owner(path)
        if owner:
            found[owner] = Edge("owns", owner)
        # A project also compiles or embeds what lies in folders below it, such as its own crate.
        for above in parents(path):
            for node in self.folders.get(above, ()):
                if node.endswith(".csproj"):
                    found[node] = Edge("owns", node)
        return found

    def consumers(self):
        if not hasattr(self, "_consumers"):
            self._consumers = defaultdict(dict)
            for node, targets in self.references.items():
                for target, edge in targets.items():
                    self._consumers[target][node] = edge
        return self._consumers

    def impact(self, starts, declared=None, skip=()):
        """Everything that may break, each with one shortest chain back to a changed file."""
        chains = {node: [{"node": path, "edge": None, "via": None},
                         {"node": node, "edge": edge.kind, "via": edge.via}]
                  for node, (path, edge) in sorted(starts.items())}
        queue = deque(chains)
        while queue:
            node = queue.popleft()
            following = {**self.consumers().get(node, {}), **(declared or {}).get(node, {})}
            for consumer, edge in sorted(following.items()):
                if consumer not in chains and (node, consumer) not in skip:
                    chains[consumer] = chains[node] + [
                        {"node": consumer, "edge": edge.kind, "via": edge.via}]
                    queue.append(consumer)
        return chains

    def prerequisites(self, node):
        """Everything a build of the node compiles first. These are not affected by it."""
        seen, queue = set(), [node]
        while queue:
            for target in self.references.get(queue.pop(), {}):
                if target not in seen:
                    seen.add(target)
                    queue.append(target)
        return seen

    def build_prerequisites(self, nodes):
        """Build-only prerequisite closure for target nodes (excludes the targets themselves).

        Walking references backward finds what must be compiled to build these targets,
        never what is impacted by changing them.
        """
        targets = set(nodes)
        prereqs = set()
        for node in targets:
            prereqs |= self.prerequisites(node)
        return sorted(prereqs - targets)

    def merge(self, prior):
        """Add edges that existed before the change, so a removed link keeps its consumers."""
        both = Graph(nodes=self.nodes | prior.nodes, files=self.files,
                     platforms={**prior.platforms, **self.platforms}, solution=self.solution,
                     shared=self.shared | prior.shared,
                     # A path in pieces is only recognised while the file exists.
                     readers=list(dict.fromkeys([*self.readers, *(
                         item for item in prior.readers if item.test in self.files)])),
                     unresolved=list(self.unresolved), opaque=self.opaque)
        for item in prior.unresolved:
            both.problem(item["source"], item["detail"])
        for name in ("references", "exact", "globs"):
            for part in (prior, self):
                for key, edges in getattr(part, name).items():
                    getattr(both, name)[key].update(edges)
        return both


@dataclass
class BuildFile:
    path: str
    properties: list = field(default_factory=list)
    imports: list = field(default_factory=list)
    projects: list = field(default_factory=list)
    items: list = field(default_factory=list)
    tasks: list = field(default_factory=list)
    commands: list = field(default_factory=list)


def attribute(element, name):
    return next((v for k, v in element.attrib.items() if k.lower() == name.lower()), None)


def parse_msbuild(path, raw):
    result = BuildFile(path)

    def visit(element, inside):
        tag = element.tag.rsplit("}", 1)[-1]
        condition = attribute(element, "Condition") or ""
        include = attribute(element, "Include")
        if tag == "Import":
            if attribute(element, "Sdk") is None:
                result.imports.append((attribute(element, "Project") or "", condition))
        elif tag == "MSBuild":
            result.tasks.append(attribute(element, "Projects") or "")
        elif tag == "Exec":
            result.commands.append(attribute(element, "Command") or "")
        elif inside == "PropertyGroup":
            result.properties.append((tag, (element.text or "").strip()))
        elif inside == "ItemGroup" and include and tag not in NOT_FILES:
            if tag == "ProjectReference":
                output = attribute(element, "OutputItemType") == "Analyzer"
                linked = attribute(element, "ReferenceOutputAssembly") != "false"
                kind = "analyzer" if output else "reference" if linked else "build order"
                result.projects += [(one, kind) for one in map(str.strip, include.split(";")) if one]
            else:
                packed = attribute(element, "Pack") == "true"
                result.items.append((tag, include, packed))
        for child in element:
            if inside != "PropertyGroup":
                visit(child, tag)
    visit(ET.fromstring(raw), "")
    return result


class Builder:
    def __init__(self, tree, manifest):
        settings = manifest.get("graph", {})
        self.tree = tree
        self.opaque = tuple(settings.get("opaque", ()))
        self.standalone = set(settings.get("standalone", {}))
        self.values = {name: [value] for name, value in settings.get("properties", {}).items()}
        self.external = set(settings.get("external", {}))
        self.shared_tasks = set(settings.get("shared_tasks", {}))
        self.conditional_imports = {
            target: {**spec, "importers": frozenset(spec["importers"])}
            for target, spec in settings.get("conditional_imports", {}).items()
        }
        self.solution = manifest.get("solution", "RaviaUi.slnx")
        self.graph = Graph(opaque=self.opaque, files=tree.files)
        self.files = {}

    def hidden(self, path):
        return any(matches(glob, path) for glob in self.opaque)

    def build(self):
        wanted = sorted(path for path in self.tree.files
                        if path.endswith(BUILD_FILES) and not self.hidden(path))
        for path, raw in self.tree.read(wanted).items():
            try:
                self.files[path] = ET.fromstring(raw) if path.endswith(".slnx") else parse_msbuild(path, raw)
            except ET.ParseError as exc:
                self.graph.problem(path, f"is not valid XML ({exc})")
                self.files[path] = BuildFile(path)
        projects = [path for path in wanted if path.endswith(".csproj")]
        self.graph.nodes.update(projects)
        self.read_solution(projects)
        for path in projects:
            self.read_project(path)
        self.read_crates()
        self.connect_files_to_nodes()
        self.read_embedded_rust_files()
        self.read_tests()
        return self.graph

    def read_solution(self, projects):
        root = self.files.get(self.solution)
        if root is None or isinstance(root, BuildFile):
            self.graph.problem(self.solution, "is missing or unreadable")
            return
        entries = {attribute(item, "Path").replace("\\", "/") for item in root.iter("Project")}
        self.graph.solution = entries & set(projects)
        for path in sorted(entries - set(projects)):
            self.graph.problem(self.solution, f"lists {path}, which does not exist")
        for path in sorted(set(projects) - entries - self.standalone):
            self.graph.problem(path, f"is not listed in {self.solution}")

    # MSBuild

    def expand(self, text, this, project, properties, depth=0):
        """Every path the expression can mean. None if any of its values is unknown."""
        text = NORMALIZE.sub(r"\1", text)
        name = PROPERTY.search(text)
        if name is None:
            return None if "$(" in text else [text]
        key = name[1]
        folder = {"MSBuildThisFileDirectory": this, "MSBuildProjectDirectory": project}
        if key in folder:
            values = [ROOT + posixpath.dirname(folder[key]) + "/"]
        elif key in VARIABLE:
            values = ["*"]
        elif key in EXTERNAL or key in self.external:
            return []
        elif key in ("MSBuildProjectName", "MSBuildThisFileName"):
            values = [posixpath.splitext(posixpath.basename(
                project if key == "MSBuildProjectName" else this))[0]]
        elif depth < 8 and key in properties:
            values = properties[key]
        else:
            return None
        results = {}
        for value in dict.fromkeys(values):
            found = self.expand(text[:name.start()] + value + text[name.end():], this, project,
                                properties, depth + 1)
            if found is None or len(results) > 256:
                return None
            results.update(dict.fromkeys(found))
        return list(results)

    def locate(self, text, base):
        """Turn an expanded path into a repository path, or None when it lies outside."""
        text = text.replace("\\", "/")
        text = text if text.startswith(ROOT) else ROOT + posixpath.dirname(base) + "/" + text
        path = posixpath.normpath(text)
        return path[len(ROOT):] if path.startswith(ROOT) else None

    def resolve(self, text, base, this, project, properties):
        found = self.expand(text, this, project, properties)
        return None if found is None else [path for path in (self.locate(item, base) for item in found) if path]

    def nearest(self, project, name):
        for folder in itertools.chain(parents(project), [""]):
            path = posixpath.join(folder, name)
            if path in self.files:
                return path
        return None

    def closure(self, project):
        """The project and every build file it imports, directly or by convention."""
        implicit = [path for path in (self.nearest(project, name) for name in IMPLICIT) if path]
        properties = {name: list(values) for name, values in self.values.items()}
        order, queue, shared = [], deque([(path, True) for path in implicit] + [(project, False)]), set()
        while queue:
            path, common = queue.popleft()
            if path in order:
                continue
            order.append(path)
            if common:
                shared.add(path)
            for name, value in self.files[path].properties:
                if name not in VARIABLE and name not in self.values:
                    properties.setdefault(name, []).append(value)
            for text, condition in self.files[path].imports:
                targets = self.resolve(text, path, path, project, properties)
                if targets is None:
                    self.graph.problem(path, f"imports {text}, which cannot be resolved")
                    continue
                present = [target for target in targets if target in self.files]
                for target in present:
                    spec = self.conditional_imports.get(target)
                    if spec and path == spec["from"] and condition.strip() == spec["condition"].strip():
                        if project in spec["importers"]:
                            queue.append((target, False))
                    else:
                        queue.append((target, common))
                if targets and not present and "exists(" not in condition.lower():
                    self.graph.problem(path, f"imports {text}, which does not exist")
        return order, shared, properties

    def read_project(self, project):
        order, shared, properties = self.closure(project)
        home = posixpath.dirname(project) + "/"
        self.graph.shared |= shared
        platforms = [value for path in order for name, value in self.files[path].properties
                     if name in ("TargetFramework", "TargetFrameworks") and "$(" not in value]
        own = [value for name, value in self.files[project].properties
               if name in ("TargetFramework", "TargetFrameworks")]
        names = [item for value in (own or platforms) for item in value.split(";") if item]
        self.graph.platforms[project] = sorted(set(names))

        def add_input(path, kind, via):
            # The folder already owns its files. A crate inside it is a node of its own.
            if OUTPUT.search(path) or (path.startswith(home) and not path.endswith("/Cargo.toml")):
                return
            table = self.graph.globs if "*" in path or "?" in path else self.graph.exact
            table[path].setdefault(project, Edge(kind, via))

        for via in order:
            if via != project:
                add_input(via, "import", via)
            build = self.files[via]
            for text, kind in build.projects:
                if "@(" in text:
                    continue
                self.add_references(project, text, kind, via, properties)
            for text in build.tasks:
                if "@(" not in text:
                    self.add_task(project, text, via, via in shared, properties)
            for tag, text, packed in build.items:
                for part in filter(None, (piece.strip() for piece in text.split(";"))):
                    if "@(" in part or "%(" in part or packed:
                        continue
                    found = self.resolve(part, project, via, project, properties)
                    if found is None:
                        if tag in SOURCES:
                            self.graph.problem(via, f"{tag} item {part} cannot be resolved")
                        continue
                    for path in found:
                        add_input(path, "linked " + tag, via)
            if via in shared:
                continue
            # Scripts and native inputs named in commands and properties.
            texts = list(build.commands) + [value for _, value in build.properties]
            for word in (word for text in texts for word in re.split(r'["\s;]+', text) if "/" in word):
                for path in self.resolve(word, project, via, project, properties) or ():
                    if path in self.tree.files:
                        add_input(path, "tool", via)

    def add_references(self, project, text, kind, via, properties):
        found = self.resolve(text, project, via, project, properties)
        if found is None:
            self.graph.problem(via, f"references {text}, which cannot be resolved")
            return
        for path in found:
            targets = [node for node in self.graph.nodes if matches(path, node)] if "*" in path else [path]
            for target in targets:
                if target not in self.graph.nodes:
                    self.graph.problem(via, f"references {target}, which does not exist")
                elif target != project:
                    self.graph.references[project].setdefault(target, Edge(kind, via))

    def add_task(self, project, text, via, shared, properties):
        found = self.resolve(text, project, via, project, properties)
        for path in found or [None]:
            if path in self.shared_tasks:
                continue  # Declared in the manifest, because only some projects run it.
            if path in self.graph.nodes and not shared:
                self.graph.references[project].setdefault(path, Edge("build task", via))
            else:
                self.graph.problem(via, f"builds {text}, which has no declared consumers")

    # Cargo

    def _workspace_dep_paths(self, manifests):
        """Map workspace Cargo.toml -> {dep_name: (workspace_base, path, features, default_features)}."""
        ws_deps = {}
        for path, data in manifests.items():
            workspace = data.get("workspace")
            if not isinstance(workspace, dict):
                continue
            entries = {}
            for name, value in workspace.get("dependencies", {}).items():
                if isinstance(value, dict) and "path" in value:
                    entries[name] = (path, value["path"], tuple(value.get("features", ())),
                                     value.get("default-features", True))
            if entries:
                ws_deps[path] = entries
        return ws_deps

    def _find_workspace(self, crate_path, ws_deps):
        for folder in itertools.chain(parents(crate_path), [""]):
            candidate = posixpath.join(folder, "Cargo.toml") if folder else "Cargo.toml"
            if candidate != crate_path and candidate in ws_deps:
                return candidate
        return None

    def _collect_crate_deps(self, path, data, ws_deps):
        """Collect (local, optional) maps of dep_name -> [(base, where, section, features, default_features)]."""
        tables = [data, *(t for t in data.get("target", {}).values() if isinstance(t, dict))]
        ws_path = self._find_workspace(path, ws_deps)
        ws_table = ws_deps.get(ws_path, {}) if ws_path else {}
        local, optional = defaultdict(list), defaultdict(list)
        for table in tables:
            for section in ("dependencies", "dev-dependencies", "build-dependencies"):
                for name, value in table.get(section, {}).items():
                    if not isinstance(value, dict):
                        continue
                    if "path" in value:
                        entry = (path, value["path"], section, tuple(value.get("features", ())),
                                 value.get("default-features", True))
                    elif value.get("workspace") and name in ws_table:
                        wbase, wwhere, wfeats, wdef = ws_table[name]
                        combined = tuple(dict.fromkeys([*wfeats, *value.get("features", ())]))
                        entry = (wbase, wwhere, section, combined,
                                 value.get("default-features", wdef))
                    else:
                        continue
                    (optional if value.get("optional") else local)[name].append(entry)
        return local, optional

    def _ensure_crate_flavour(self, crate_path, feature, defaults):
        flavour = crate_path if feature in defaults[crate_path] else f"{crate_path}#{feature}"
        if flavour != crate_path:
            self.graph.nodes.add(flavour)
            self.graph.references[flavour].setdefault(crate_path, Edge("cargo feature", crate_path))
        return flavour

    @staticmethod
    def _all_optional_dep_names(data):
        tables = [data, *(t for t in data.get("target", {}).values() if isinstance(t, dict))]
        names = set()
        for table in tables:
            for section in ("dependencies", "dev-dependencies", "build-dependencies"):
                for name, value in table.get(section, {}).items():
                    if isinstance(value, dict) and value.get("optional"):
                        names.add(name)
        return names

    def _forward_crate_feature(self, source_node, source_manifest, target, sub_feature,
                               defaults, crate_deps, weak=False):
        target_data = self.crates[target]
        target_features = target_data.get("features", {})
        _, target_optional = crate_deps[target]
        all_target_opt = self._all_optional_dep_names(target_data)
        if sub_feature not in target_features and sub_feature not in all_target_opt:
            self.graph.problem(source_manifest,
                               f"forwards unknown feature {sub_feature} to {target}")
            return
        if sub_feature not in target_features and sub_feature not in target_optional:
            # Optional external (non-path) dependency on target: valid feature, no local crate edge.
            return
        target_flavour = self._ensure_crate_flavour(target, sub_feature, defaults)
        if sub_feature in target_optional and sub_feature not in target_features:
            for base, where, section, dep_feats, _ in target_optional[sub_feature]:
                dep_target = self.add_crate_edge(target_flavour, base, where, section, source_base=target)
                if dep_target:
                    for feat in dep_feats:
                        self._forward_crate_feature(target_flavour, target, dep_target, feat,
                                                    defaults, crate_deps)
        kind = "cargo weak feature" if weak else "cargo feature"
        self.graph.references[source_node].setdefault(target_flavour, Edge(kind, source_manifest))

    def read_crates(self):
        manifests = {}
        paths = sorted(path for path in self.tree.files
                       if posixpath.basename(path) == "Cargo.toml" and not self.hidden(path))
        for path, raw in self.tree.read(paths).items():
            try:
                manifests[path] = tomllib.loads(raw.decode())
            except (tomllib.TOMLDecodeError, UnicodeDecodeError) as exc:
                self.graph.problem(path, f"is not valid TOML ({exc})")
                manifests[path] = {}
        self.crates = manifests
        self.graph.nodes.update(manifests)
        ws_deps = self._workspace_dep_paths(manifests)
        defaults = {path: self.default_features(data) for path, data in manifests.items()}
        crate_deps = {path: self._collect_crate_deps(path, data, ws_deps)
                      for path, data in manifests.items()}
        for path, data in manifests.items():
            local, optional = crate_deps[path]
            all_deps = {name: [*local.get(name, ()), *optional.get(name, ())]
                        for name in set(local) | set(optional)}
            for entries in local.values():
                for base, where, section, dep_feats, _ in entries:
                    target = self.add_crate_edge(path, base, where, section, source_base=path)
                    if target:
                        for sub_feature in dep_feats:
                            self._forward_crate_feature(path, path, target, sub_feature,
                                                        defaults, crate_deps)
            for feature in data.get("features", {}):
                _, members = self.expand_feature(data, feature)
                for member in members:
                    if "/" in member:
                        dep_part, sub_feature = member.split("/", 1)
                        weak = dep_part.endswith("?")
                        dep_name = dep_part[:-1] if weak else dep_part
                        if dep_name not in all_deps:
                            continue
                        flavour = self._ensure_crate_flavour(path, feature, defaults)
                        for base, where, section, dep_feats, _ in all_deps[dep_name]:
                            target = self.locate(posixpath.join(where, "Cargo.toml"), base)
                            if target not in self.crates:
                                self.graph.problem(path, f"depends on the crate {where}, which does not exist")
                                continue
                            if dep_name in optional and not weak:
                                self.add_crate_edge(flavour, base, where, section, source_base=path)
                                for feat in dep_feats:
                                    self._forward_crate_feature(flavour, path, target, feat,
                                                                defaults, crate_deps)
                            self._forward_crate_feature(flavour, path, target, sub_feature,
                                                        defaults, crate_deps, weak=weak)
                    else:
                        dep_name = member[4:] if member.startswith("dep:") else member
                        if dep_name not in optional:
                            continue
                        flavour = self._ensure_crate_flavour(path, feature, defaults)
                        for base, where, section, dep_feats, _ in optional[dep_name]:
                            target = self.add_crate_edge(flavour, base, where, section, source_base=path)
                            if target:
                                for feat in dep_feats:
                                    self._forward_crate_feature(flavour, path, target, feat,
                                                                defaults, crate_deps)
            self.read_workspace(path, data)

    @staticmethod
    def expand_feature(data, start):
        features = data.get("features", {})
        seen, queue, members = {start}, deque([start]), []
        while queue:
            item = queue.popleft()
            for member in features.get(item, ()):
                members.append(member)
                if member in features and member not in seen:
                    seen.add(member)
                    queue.append(member)
        return seen, members

    @staticmethod
    def default_features(data):
        return Builder.expand_feature(data, "default")[0]

    def add_crate_edge(self, node, base, where, kind, source_base=None):
        target = self.locate(posixpath.join(where, "Cargo.toml"), base)
        via = source_base or base
        if target in self.crates:
            self.graph.references[node].setdefault(target, Edge("cargo " + kind, via))
            return target
        self.graph.problem(via, f"depends on the crate {where}, which does not exist")
        return None

    def read_workspace(self, path, data):
        workspace = data.get("workspace")
        if workspace is None:
            return
        folder = posixpath.dirname(path)
        globs = [posixpath.join(folder, member, "Cargo.toml") for member in workspace.get("members", ())]
        members = [node for node in self.crates if any(matches(glob, node) for glob in globs)]
        for member in members:
            self.graph.references[member][path] = Edge("cargo workspace", path)
        for source in data.get("patch", {}).values():
            for value in source.values():
                if isinstance(value, dict) and "path" in value:
                    for member in members:
                        self.add_patch(member, path, value["path"])

    def add_patch(self, member, base, where):
        target = self.locate(posixpath.join(where, "Cargo.toml"), base)
        if target in self.crates:
            self.graph.references[member][target] = Edge("cargo patch", base)
        else:
            self.graph.problem(base, f"patches the crate {where}, which does not exist")

    def connect_files_to_nodes(self):
        """A project that names a crate's manifest consumes the crate, not only that file."""
        for path in list(self.graph.exact):
            if path in self.graph.nodes:
                for node, edge in self.graph.exact[path].items():
                    self.graph.references[node].setdefault(path, Edge("crate", edge.via))

    # Files opened by path from code

    def grep(self, suffix, prefix, needle):
        paths = sorted(path for path in self.tree.files
                       if path.endswith(suffix) and path.startswith(prefix) and not self.hidden(path))
        for path, raw in self.tree.read(paths).items():
            if needle(raw):
                yield path, raw.decode("utf-8-sig", errors="replace")

    def read_embedded_rust_files(self):
        """include_bytes!, include_str! and fixture paths that leave the crate."""
        for path, text in self.grep(".rs", "", lambda raw: b"../" in raw):
            crate = self.graph.owner(path)
            if crate not in self.crates:
                continue
            home = posixpath.dirname(crate) + "/"
            for literal in re.findall(r'"([^"\n]*\.\./[^"\n]*)"', text):
                for base in (path, crate):
                    target = self.locate(literal.lstrip("/"), base)
                    if target is None or target.startswith(home):
                        continue
                    if target in self.tree.files:
                        self.graph.exact[target].setdefault(crate, Edge("include", path))
                    elif target in self.tree.directories:
                        self.graph.globs[target + "/**"].setdefault(crate, Edge("include", path))

    def paths_named_in(self, text):
        """Repository paths a test spells out, whole or in pieces.

        Finds "src/A/B.cs", ("src", "A", "B.cs"), ("A", "B.cs") below a variable that holds the
        source folder, "A/B.cs", and "A" alone, such as a name in a list the test loops over.
        """
        known = self.tree.files | self.tree.directories
        if not hasattr(self, "_homes"):
            self._homes = project_homes(self.graph.nodes)
        return extract_named_paths(text, known, self._homes)

    def read_tests(self):
        """Tests that open repository files."""
        homes = {posixpath.dirname(node) for node in self.graph.nodes}
        kinds = {posixpath.splitext(path)[1][1:] for path in self.tree.files
                 if path.startswith(("src/", "samples/"))} - {"", *SETTINGS}
        assemblies = {posixpath.basename(node)[:-7] for node in self.graph.nodes if node.endswith(".csproj")}
        opens_sources = re.compile(r'"[^"\n]*\.(?:\*|' + "|".join(map(re.escape, sorted(kinds))) + r')"|"\*"|"(?:'
                                   + "|".join(map(re.escape, sorted(assemblies))) + r')\.dll"'
                                   r"|(?:EnumerateFiles|GetFiles)\([^,;]*\)")
        for path, text in self.grep(".cs", "tests/", lambda raw: b'"' in raw):
            targets = self.paths_named_in(text)
            if not targets:
                continue
            stem = posixpath.basename(path).split(".")[0]
            names = TEST_CLASS.findall(text) if "[Fact" in text or "[Theory" in text else []
            classes = (stem,) if stem in names else ()
            project = self.graph.owner(path)
            home = posixpath.dirname(project or path) + "/"
            for target in sorted(targets):
                # The restore output is a build result, not a source file.
                named = text.replace('"project.assets.json"', "")
                settings = target in homes and opens_sources.search(named) is None
                routed = project and not (target + "/").startswith(home)
                (self.graph.readers if routed else self.graph.other_readers).append(
                    Reader(path, project, target, classes, "Process" in text, settings))


def project_homes(nodes):
    """Map single-folder project names (e.g. 'Ravia.Maps') to their repository folder(s)."""
    homes = defaultdict(set)
    for node in nodes:
        home = posixpath.dirname(node)
        if home.count("/") == 1:
            homes[home.split("/")[1]].add(home)
    return homes


def extract_named_paths(text, known, homes):
    """Repository paths a test spells out, whole or in pieces."""
    # Without a source folder nearby, a project's name is an assembly or a namespace.
    builds_paths = BARE.search(text) is not None

    def begin(segment):
        segment = segment.rstrip("/")
        if START.match(segment):
            return {segment}
        if "/" in segment:
            return {f"{top}/{segment}" for top in changes.SOURCE_FOLDERS} & known
        return homes.get(segment, set()) if builds_paths else set()

    found, current, end = set(), set(), None
    for match in STRING.finditer(text):
        joined = end is not None and re.fullmatch(r"\s*,\s*", text[end:match.start()])
        end = match.end()
        longer = {posixpath.join(path, match[1]) for path in current} & known \
            if joined and match[1] else set()
        if longer:
            current = longer
            continue
        found |= current
        current = begin(match[1])
    # A bare top-level folder is a scan of the repository. Those are in the manifest.
    return {path for path in found | current if "/" in path}


def build(tree, manifest):
    return Builder(tree, manifest).build()
