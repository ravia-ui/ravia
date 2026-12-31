"""Narrowed planner triggers and boundary guards for DX3 W1 Step 1.

Covers three tightly-scoped rules without general MSBuild condition evaluation:
1. Conditional build-file imports (`graph.conditional_imports`) verified by `boundaries.py`.
2. Strictly additive edits to `tools/validation/modules.json` (`checks`, `integration`, `consumers`).
3. Focused self-test vs full `make baseline-test` selection for C# edits under `tests/`.
"""

from collections import Counter, deque, namedtuple
import json
import posixpath
import re

import changes
import graph
import hidden_work
from manifest_schema import EDGE_DEFAULTS, ManifestError, check_string_list, with_defaults

IOS_EXE_CONDITION = "'$(RaviaTargetPlatform)' == 'ios' and '$(OutputType)' == 'Exe'"
KNOWN_TARGET_PLATFORM_EXPR = "$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)'))"
KNOWN_TARGET_PLATFORM_FILES = frozenset({
    "src/Ravia.App/buildTransitive/Ravia.App.Native.props",
    "src/Ravia.App/buildTransitive/Ravia.App.Native.targets",
    "src/Ravia.App/buildTransitive/Ravia.App.props",
    "src/Ravia.App/buildTransitive/Ravia.App.targets",
})
ADDITIVE_MODULE_KEYS = frozenset({"checks", "integration", "consumers"})
PROCESS_LAUNCH = re.compile(
    r"\b(?:ProcessStartInfo|Process\.Start|StartInfo|RunProcess(?:Async)?|ReleaseEngine\.Build\w*)\b"
    r"|\bnew\s+(?:System\.Diagnostics\.)?Process\b"
    r"|\bSystem\.Diagnostics\.Process\b"
)
PROCESS_CTOR = re.compile(
    r"\bnew\s+(?:System\.Diagnostics\.)?Process(?:StartInfo)?\b"
    r"|\bProcess(?:StartInfo)?\b[^;{}]*=\s*new\s*\("
)
PROCESS_VAR_BIND = re.compile(
    r"\b(?:ProcessStartInfo|Process\.Start|StartInfo)\b"
    r"|\bnew\s+(?:System\.Diagnostics\.)?Process\b"
    r"|\bSystem\.Diagnostics\.Process\b"
)
PROCESS_MEMBER = re.compile(
    r"\.(?:ArgumentList|FileName|Arguments|WorkingDirectory|UseShellExecute|"
    r"RedirectStandard(?:Output|Error|Input)|Environment(?:Variables)?|CreateNoWindow)\b"
)
PROCESS_PARAM = re.compile(r"\b(?:System\.Diagnostics\.)?Process(?:StartInfo)?\??\s+(\w+)\b")
METHOD_HEADER = re.compile(r"\b([A-Za-z_]\w*)\s*(?:<[^>{};]*>)?\s*\([^;{}()]*\)\s*(?:where\b[^{};]*)?\Z")
METHOD_EXPR_BODY = re.compile(r"\b([A-Za-z_]\w*)\s*(?:<[^>{};]*>)?\s*\([^;{}()]*\)\s*=>")
CONTROL_KEYWORDS = frozenset({"if", "for", "foreach", "while", "switch", "catch", "using", "lock", "fixed", "checked", "unchecked"})
REPO_PATH_SEGMENT = re.compile(
    r"(?<![A-Za-z0-9_])(?:" + "|".join(changes.SOURCE_FOLDERS) + r")/[^\s\"'`]+"
)
REPO_BARE_FOLDER = re.compile(r"^(?:" + "|".join(changes.SOURCE_FOLDERS) + r")/?\Z")
REPO_FOLDER_SIGNAL = re.compile(
    r'"(?:' + "|".join(changes.SOURCE_FOLDERS) + r')(?:[/\\][^"\n]*)?"'
)
PATH_API_CALL = re.compile(r"\b(?:Path\.(?:Combine|Join|GetFullPath)|File\.|Directory\.)")
TEMPLATE_PLACEHOLDERS = ("{subject}", "{files}")

DelimStatement = namedtuple("DelimStatement", "text strings code delim depth")


# 1. Conditional import boundary guard


def _check_importers_for_target(builder, tree, g, target, spec):
    """Verify import sites, exact condition, and complete importer set for one conditional import."""
    problems = []
    source = spec["from"]
    expected_cond = spec["condition"].strip()
    declared = list(spec["importers"])

    if target not in tree.files or target not in builder.files:
        problems.append(f"conditional_imports[{target}]: target build file does not exist")
    if source not in builder.files:
        problems.append(f"conditional_imports[{target}]: source build file {source} does not exist")
        return problems

    for proj in declared:
        if proj not in g.nodes or not proj.endswith(".csproj"):
            problems.append(f"conditional_imports[{target}]: listed importer {proj} is not a known .csproj")

    shared_files = set(g.shared) | {source}
    shared_props = {name: list(values) for name, values in builder.values.items()}
    for bf_path in sorted(shared_files):
        if bf_path in builder.files:
            for name, value in builder.files[bf_path].properties:
                if name not in graph.VARIABLE and name not in builder.values:
                    shared_props.setdefault(name, []).append(value)
    from_matches = []
    for bf_path in sorted(shared_files):
        if bf_path not in builder.files:
            continue
        bf = builder.files[bf_path]
        for imp_text, imp_cond in bf.imports:
            resolved = builder.resolve(imp_text, bf_path, bf_path, bf_path, shared_props) or ()
            if target in resolved:
                if bf_path == source:
                    from_matches.append((imp_text, imp_cond))
                else:
                    problems.append(
                        f"conditional_imports[{target}]: unexpected shared import in {bf_path}"
                    )

    if len(from_matches) == 0:
        problems.append(f"conditional_imports[{target}]: missing import in {source}")
    elif len(from_matches) > 1:
        problems.append(f"conditional_imports[{target}]: duplicate imports ({len(from_matches)}) in {source}")
    elif from_matches[0][1].strip() != expected_cond:
        problems.append(
            f"conditional_imports[{target}]: import condition in {source} changed "
            f"(expected {expected_cond!r}, found {from_matches[0][1].strip()!r})"
        )

    if expected_cond != IOS_EXE_CONDITION:
        problems.append(
            f"conditional_imports[{target}]: unsupported condition {expected_cond!r}; "
            "add an explicit boundary matcher in trigger_guards.py"
        )
        return problems

    direct_importers = set()
    ios_executables = set()
    for proj in sorted(n for n in g.nodes if n.endswith(".csproj")):
        order, _, props = builder.closure(proj)
        if _imports_directly_without_source(builder, proj, target, source, props):
            direct_importers.add(proj)
        has_ios, has_exe, prop_problems = _detect_ios_exe_properties(builder, proj, order, props, target)
        problems.extend(prop_problems)
        if has_ios and has_exe:
            ios_executables.add(proj)

    expected = direct_importers | ios_executables
    declared_set = set(declared)
    for missing in sorted(expected - declared_set):
        problems.append(f"conditional_imports[{target}]: missing importer {missing}")
    for stale in sorted(declared_set - expected):
        if stale in g.nodes and stale.endswith(".csproj"):
            problems.append(f"conditional_imports[{target}]: stale or non-matching importer {stale}")
    return problems


def _detect_ios_exe_properties(builder, proj, order, props, target):
    """Expand TargetFramework(s), RaviaTargetPlatform, and OutputType across the full import closure."""
    has_ios = False
    has_exe = False
    problems = []
    for bf_path in order:
        if bf_path not in builder.files:
            continue
        for name, raw_val in builder.files[bf_path].properties:
            if name not in ("TargetFramework", "TargetFrameworks", "OutputType", "RaviaTargetPlatform"):
                continue
            if (name == "RaviaTargetPlatform"
                    and bf_path in KNOWN_TARGET_PLATFORM_FILES
                    and raw_val.strip() == KNOWN_TARGET_PLATFORM_EXPR):
                continue
            expanded = builder.expand(raw_val, bf_path, proj, props)
            if expanded is None:
                problems.append(
                    f"conditional_imports[{target}]: {proj} has unexpanded {name}={raw_val!r} in {bf_path}"
                )
                continue
            for value in expanded:
                if name in ("TargetFramework", "TargetFrameworks"):
                    for token in value.split(";"):
                        if "-ios" in token.strip().lower():
                            has_ios = True
                elif name == "RaviaTargetPlatform":
                    if value.strip().lower() == "ios":
                        has_ios = True
                elif name == "OutputType":
                    if value.strip().lower() == "exe":
                        has_exe = True
    return has_ios, has_exe, problems


def _imports_directly_without_source(builder, project, target, source, props):
    """True when `project` imports `target` directly or via non-`source` build files."""
    seen, queue = set(), deque([project])
    while queue:
        path = queue.popleft()
        if path in seen or path not in builder.files:
            continue
        seen.add(path)
        for imp_text, _ in builder.files[path].imports:
            resolved = builder.resolve(imp_text, path, path, project, props) or ()
            for dest in resolved:
                if dest not in builder.files:
                    continue
                if dest == target and path != source:
                    return True
                if dest != source and dest not in seen:
                    queue.append(dest)
    return False


def check_conditional_imports(manifest, tree, g):
    """Enforce manifest `graph.conditional_imports` sites, conditions, and complete importer lists."""
    cond_imports = manifest.get("graph", {}).get("conditional_imports", {})
    if not cond_imports:
        return []
    builder = graph.Builder(tree, manifest)
    wanted = sorted(path for path in tree.files if path.endswith(graph.BUILD_FILES) and not builder.hidden(path))
    for path, raw in tree.read(wanted).items():
        if not path.endswith(".slnx"):
            try:
                builder.files[path] = graph.parse_msbuild(path, raw)
            except Exception:
                builder.files[path] = graph.BuildFile(path)
    problems = []
    for target, spec in sorted(cond_imports.items()):
        problems.extend(_check_importers_for_target(builder, tree, g, target, spec))
    return problems


# 2. Strictly additive `tools/validation/modules.json` classification


def _parse_strict_json(text):
    """Parse JSON while rejecting duplicate object keys."""
    def no_dups(pairs):
        obj = {}
        for k, v in pairs:
            if k in obj:
                raise ValueError(f"Duplicate JSON key: {k!r}")
            obj[k] = v
        return obj
    return json.loads(text, object_pairs_hook=no_dups)


def _json_equal(left, right):
    """Type-strict JSON equality (distinguishes bool from int)."""
    if type(left) is not type(right):
        return False
    if isinstance(left, dict):
        return left.keys() == right.keys() and all(_json_equal(left[k], right[k]) for k in left)
    if isinstance(left, list):
        return len(left) == len(right) and all(_json_equal(a, b) for a, b in zip(left, right))
    return left == right


def _strict_subsequence_additions(before_list, after_list):
    """Return newly inserted elements if `before_list` is an ordered subsequence of `after_list`, else None."""
    if not isinstance(before_list, list) or not isinstance(after_list, list):
        return None
    keys = [json.dumps(item, sort_keys=True) for item in after_list]
    if len(set(keys)) != len(keys):
        return None
    bi = 0
    added = []
    for item in after_list:
        if bi < len(before_list) and _json_equal(before_list[bi], item):
            bi += 1
        else:
            added.append(item)
    if bi != len(before_list):
        return None
    return added


def _validate_consumer_edge(edge, mid, current_nodes):
    """Verify field types and node existence for one consumer edge."""
    if not isinstance(edge["node"], str) or not edge["node"].strip():
        return False
    if not isinstance(edge["reason"], str) or not edge["reason"].strip():
        return False
    if edge["from"] is not None and (not isinstance(edge["from"], str) or not edge["from"].strip()):
        return False
    if edge["inputs"] is not None:
        try:
            check_string_list(edge["inputs"], f"{mid}.consumers.inputs", allow_empty=False)
        except ManifestError:
            return False
    if current_nodes is not None:
        if edge["node"] not in current_nodes:
            return False
        if edge["from"] is not None and edge["from"] not in current_nodes:
            return False
    return True


def _is_template_check(check_id, item, templates):
    if check_id in templates:
        return True
    return any(ph in word for word in item.get("command", ()) for ph in TEMPLATE_PLACEHOLDERS)


def classify_manifest_diff(before_text, after_text, after_manifest, current_nodes=None):
    """Return additive diff details if `modules.json` changed strictly additively, else None (keep full)."""
    if before_text is None or after_text is None:
        return None
    checks_catalog = after_manifest.get("checks", {})
    if "validation.selftest" not in checks_catalog or "validation.boundaries" not in checks_catalog:
        return None
    templates = set(after_manifest.get("templates", {}).values())
    try:
        before_raw = _parse_strict_json(before_text)
        after_raw = _parse_strict_json(after_text)
    except (ValueError, TypeError):
        return None
    if not isinstance(before_raw, dict) or not isinstance(after_raw, dict):
        return None
    if before_raw.keys() != after_raw.keys():
        return None
    for key in before_raw:
        if key != "modules" and not _json_equal(before_raw[key], after_raw[key]):
            return None

    before_mods = before_raw.get("modules")
    after_mods = after_raw.get("modules")
    if not isinstance(before_mods, list) or not isinstance(after_mods, list):
        return None
    if len(before_mods) != len(after_mods):
        return None
    if any(not isinstance(m, dict) or "id" not in m for m in (*before_mods, *after_mods)):
        return None
    if [m["id"] for m in before_mods] != [m["id"] for m in after_mods]:
        return None

    added_checks = []
    added_integration = []
    added_consumers = []

    for bm, am in zip(before_mods, after_mods):
        if _json_equal(bm, am):
            continue
        mid = bm["id"]
        if bm.get("escalate") or am.get("escalate"):
            return None
        if bm.get("private_inputs") or am.get("private_inputs"):
            return None
        if not (bm.get("checks") or bm.get("integration")):
            return None

        for key in set(bm) | set(am):
            if key in ADDITIVE_MODULE_KEYS:
                continue
            if (key in bm) != (key in am) or not _json_equal(bm.get(key), am.get(key)):
                return None

        for field_name, bucket in (("checks", added_checks), ("integration", added_integration)):
            in_b, in_a = field_name in bm, field_name in am
            if not in_b and not in_a:
                continue
            if in_b and not in_a:
                return None
            b_list = bm.get(field_name, [])
            a_list = am.get(field_name, [])
            if not isinstance(b_list, list) or not isinstance(a_list, list):
                return None
            if any(not isinstance(x, str) or not x.strip() for x in (*b_list, *a_list)):
                return None
            if not in_b and len(a_list) == 0:
                return None
            added = _strict_subsequence_additions(b_list, a_list)
            if added is None:
                return None
            for ck in added:
                item = checks_catalog.get(ck)
                if item is None or item["stage"] in ("full", "prerequisite") or _is_template_check(ck, item, templates):
                    return None
                bucket.append((mid, ck))

        in_b_c, in_a_c = "consumers" in bm, "consumers" in am
        if in_b_c or in_a_c:
            if in_b_c and not in_a_c:
                return None
            b_cons = bm.get("consumers", [])
            a_cons = am.get("consumers", [])
            if not isinstance(b_cons, list) or not isinstance(a_cons, list):
                return None
            if any(not isinstance(x, dict) for x in (*b_cons, *a_cons)):
                return None
            if not in_b_c and len(a_cons) == 0:
                return None
            added = _strict_subsequence_additions(b_cons, a_cons)
            if added is None:
                return None
            for raw_edge in added:
                try:
                    edge = with_defaults(raw_edge, EDGE_DEFAULTS, ("node", "reason"), mid)
                except ManifestError:
                    return None
                if not _validate_consumer_edge(edge, mid, current_nodes):
                    return None
                added_consumers.append((mid, edge))

    if not (added_checks or added_integration or added_consumers):
        return None
    return {
        "added_checks": added_checks,
        "added_integration": added_integration,
        "added_consumers": added_consumers,
    }


# 3. `tests/**/*.cs` self-test escalation classifier


def _statements_with_delims(source):
    """Split C# source into statements without comments while preserving closing delimiter and brace depth."""
    parts, code, strings, last, found, depth = [], [], [], 0, [], 0

    def close(delim):
        text = "".join(parts)
        if text.strip():
            found.append(DelimStatement(text, tuple(strings), "".join(code), delim, depth))
        parts.clear()
        code.clear()
        strings.clear()

    for match in hidden_work.TOKEN.finditer(source):
        chunk = source[last:match.start()]
        parts.append(chunk)
        code.append(chunk)
        last = match.end()
        if match["end"]:
            delim = match["end"]
            close(delim)
            if delim == "{":
                depth += 1
            elif delim == "}" and depth > 0:
                depth -= 1
        elif not match["comment"]:
            if match["raw"] or match["text"]:
                strings.append(("".join(parts), match[0]))
            parts.append(match[0])
            code.append(" " * len(match[0]))
    tail = source[last:]
    parts.append(tail)
    code.append(tail)
    close("")
    return found


def _norm_stmt(text):
    return re.sub(r"\s+", " ", text.strip())


def _process_signature(text):
    """Counter of normalized process-related statements, initializers, variable mutations, and wrapper calls."""
    stmts = _statements_with_delims(text)
    selected_indices = set()
    proc_vars = set()
    wrapper_methods = set()

    # Pass 1: find direct process statements, object initializers, bound variables, and enclosing wrapper methods.
    method_stack = []  # list of (body_depth, method_name)
    init_until_depth = None
    for idx, stmt in enumerate(stmts):
        while method_stack and stmt.depth < method_stack[-1][0]:
            method_stack.pop()
        if init_until_depth is not None and stmt.depth < init_until_depth:
            init_until_depth = None

        is_proc = bool(PROCESS_LAUNCH.search(stmt.code))
        if init_until_depth is not None or is_proc or PROCESS_MEMBER.search(stmt.code):
            selected_indices.add(idx)

        if is_proc:
            if PROCESS_VAR_BIND.search(stmt.code):
                for m in hidden_work.ASSIGNED.finditer(stmt.code):
                    proc_vars.add(m.group(1))
            for m in PROCESS_PARAM.finditer(stmt.code):
                proc_vars.add(m.group(1))
            if method_stack:
                wrapper_methods.add(method_stack[-1][1])
            m_expr = METHOD_EXPR_BODY.search(stmt.code)
            if m_expr and m_expr.group(1) not in CONTROL_KEYWORDS:
                wrapper_methods.add(m_expr.group(1))

        if stmt.delim == "{":
            if PROCESS_CTOR.search(stmt.code):
                selected_indices.add(idx)
                if init_until_depth is None:
                    init_until_depth = stmt.depth + 1
            else:
                m_hdr = METHOD_HEADER.search(stmt.code.strip())
                if m_hdr and m_hdr.group(1) not in CONTROL_KEYWORDS:
                    method_stack.append((stmt.depth + 1, m_hdr.group(1)))

    # Pass 2: include statements mutating/using process variables or calling local process wrapper methods.
    var_rx = re.compile(r"\b(?:" + "|".join(re.escape(v) for v in sorted(proc_vars)) + r")\b") if proc_vars else None
    wrap_rx = (
        re.compile(r"\b(?:" + "|".join(re.escape(m) for m in sorted(wrapper_methods)) + r")\s*\(")
        if wrapper_methods else None
    )
    for idx, stmt in enumerate(stmts):
        if idx in selected_indices:
            continue
        if (var_rx and var_rx.search(stmt.code)) or (wrap_rx and wrap_rx.search(stmt.code)):
            selected_indices.add(idx)

    counts = Counter()
    for idx in sorted(selected_indices):
        counts[_norm_stmt(stmts[idx].text)] += 1
    return counts


def _repo_path_literals_and_statements(text, homes):
    """(literal_counts, path_statement_counts) capturing explicit, backslash, and split-variable repo paths."""
    stmts = hidden_work.statements(text)
    carriers = hidden_work.carriers(stmts, REPO_FOLDER_SIGNAL)
    carrier_rx = (
        re.compile(r"\b(?:" + "|".join(re.escape(c) for c in sorted(carriers)) + r")\b")
        if carriers else None
    )
    literals = Counter()
    path_stmts = Counter()
    for stmt in stmts:
        touches_repo_literal = False
        for _, literal in stmt.strings:
            inner = hidden_work._unquote(literal).replace("\\", "/")
            if REPO_BARE_FOLDER.match(inner):
                literals[inner.rstrip("/")] += 1
                touches_repo_literal = True
            for match in REPO_PATH_SEGMENT.finditer(inner):
                literals[match.group(0)] += 1
                touches_repo_literal = True
            if "/" in inner:
                lead = inner.lstrip("/").split("/", 1)[0]
                if lead in homes:
                    literals[inner.lstrip("/")] += 1
                    touches_repo_literal = True
        if PATH_API_CALL.search(stmt.code) and (touches_repo_literal or (carrier_rx and carrier_rx.search(stmt.code))):
            path_stmts[_norm_stmt(stmt.text)] += 1
    return literals, path_stmts


def _reader_classes(path, text):
    stem = posixpath.basename(path).split(".")[0]
    names = graph.TEST_CLASS.findall(text) if "[Fact" in text or "[Theory" in text else []
    return (stem,) if stem in names else ()


def test_source_needs_full_selftest(path, before_text, after_text, prior_graph, current_graph):
    """Return escalation reason for full `make baseline-test` if `path` changed repo paths or processes."""
    if before_text is None and after_text is None:
        return "cannot inspect diff of C# test file"

    b_text = before_text or ""
    a_text = after_text or ""

    # 1. Compare graph readers directly (including classes) when prior and current graphs differ.
    if prior_graph is not None and prior_graph is not current_graph:
        prior_readers = {
            (r.target, r.starts_process, r.settings_only, r.classes)
            for r in (*prior_graph.readers, *prior_graph.other_readers)
            if r.test == path
        }
        current_readers = {
            (r.target, r.starts_process, r.settings_only, r.classes)
            for r in (*current_graph.readers, *current_graph.other_readers)
            if r.test == path
        }
        if prior_readers != current_readers:
            return "changes repository file paths or reader class metadata"

    # 2. Direct text-level repo path extraction (works even when compose() receives file_diffs on one graph).
    known = set(current_graph.files) | {p for p in current_graph.files for p in graph.parents(p)}
    nodes = set(current_graph.nodes)
    if prior_graph is not None and prior_graph is not current_graph:
        known |= set(prior_graph.files) | {p for p in prior_graph.files for p in graph.parents(p)}
        nodes |= set(prior_graph.nodes)
    homes = graph.project_homes(nodes)
    b_paths = graph.extract_named_paths(b_text, known, homes)
    a_paths = graph.extract_named_paths(a_text, known, homes)
    if b_paths != a_paths:
        return "changes repository file paths named in tests"
    if (b_paths or a_paths) and _reader_classes(path, b_text) != _reader_classes(path, a_text):
        return "changes reader test class name for repository file paths"
    if _repo_path_literals_and_statements(b_text, homes) != _repo_path_literals_and_statements(a_text, homes):
        return "changes repository path literals or Path.Combine statements in tests"

    # 3. Process-starting code, initializers, mutations, wrappers, and hidden-work patterns.
    if ("Process" in b_text) != ("Process" in a_text):
        return "changes Process usage in tests"
    if _process_signature(b_text) != _process_signature(a_text):
        return "starts or modifies process execution in tests"
    if hidden_work.findings(path, b_text) != hidden_work.findings(path, a_text):
        return "changes nested build or output probe statements in tests"

    return None
