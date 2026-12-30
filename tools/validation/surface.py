"""Conservative C# and Rust public-surface diff classifiers for DX2 Step 1.4."""

import re

from graph import matches

CS_TYPE_KINDS = frozenset({"class", "struct", "interface", "enum", "delegate", "record", "union"})
CS_MODIFIERS = frozenset({
    "public", "protected", "internal", "private", "file", "static", "readonly", "const",
    "sealed", "abstract", "virtual", "override", "new", "partial", "unsafe", "extern",
    "async", "ref", "volatile", "required", "scoped",
})
CS_SURFACE_ATTRS = frozenset({
    "Parameter", "CascadingParameter", "EditorRequired", "RaviaStyleTarget",
    "StructLayout", "FieldOffset", "LibraryImport", "DllImport", "UnmanagedCallersOnly", "Obsolete",
})
CS_PREPROC_SURFACE = ("#if", "#elif", "#else", "#endif", "#define", "#undef", "#nullable")

RUST_MULTI_OPS = (
    "..=", "::", "->", "=>", "..", "<=", ">=", "==", "!=", "&&", "||",
    "<<", ">>", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "#[", "#!",
)
RUST_VISIBLE_THROUGH_OTHERS = ("const", "static", "struct", "enum", "union", "type")
RUST_ITEM_WORDS = frozenset({"pub", "mod", "use", "fn", "async", "unsafe", "impl", *RUST_VISIBLE_THROUGH_OTHERS})
RUST_IMPL_MEMBER_WORDS = frozenset({"pub", "fn", "async", "unsafe", "const", "type"})
RUST_FAIL_CLOSED_KEYWORDS = frozenset({"trait", "macro_rules"})
RUST_FAIL_CLOSED_ATTRS = frozenset({"cfg_attr", "repr", "no_mangle", "export_name", "link"})


def _tokenize_csharp(text):
    """Tokenize C# source while preserving string/char literals and stripping comments.

    Returns (tokens, directives) or (None, None) on unclosed literal/comment.
    """
    tokens, directives = [], []
    n, i = len(text), 0
    line_start = True

    def skip_interpolated(pos, verbatim):
        depth_quotes = pos
        while depth_quotes < n:
            ch = text[depth_quotes]
            if verbatim:
                if ch == '"':
                    if depth_quotes + 1 < n and text[depth_quotes + 1] == '"':
                        depth_quotes += 2
                        continue
                    return depth_quotes + 1
            else:
                if ch == "\\":
                    depth_quotes += 2
                    continue
                if ch == '"':
                    return depth_quotes + 1
            if ch == "{":
                if depth_quotes + 1 < n and text[depth_quotes + 1] == "{":
                    depth_quotes += 2
                    continue
                depth_quotes += 1
                brace = 1
                while depth_quotes < n and brace > 0:
                    c2 = text[depth_quotes]
                    if c2 == "{":
                        brace += 1
                    elif c2 == "}":
                        brace -= 1
                    elif c2 == '"':
                        depth_quotes = skip_regular_str(depth_quotes + 1)
                        if depth_quotes is None:
                            return None
                        continue
                    elif c2 == "'":
                        depth_quotes = skip_char(depth_quotes + 1)
                        if depth_quotes is None:
                            return None
                        continue
                    depth_quotes += 1
                continue
            depth_quotes += 1
        return None

    def skip_regular_str(pos):
        while pos < n:
            if text[pos] == "\\":
                pos += 2
                continue
            if text[pos] == '"':
                return pos + 1
            if text[pos] == "\n":
                return None
            pos += 1
        return None

    def skip_verbatim_str(pos):
        while pos < n:
            if text[pos] == '"':
                if pos + 1 < n and text[pos + 1] == '"':
                    pos += 2
                    continue
                return pos + 1
            pos += 1
        return None

    def skip_char(pos):
        while pos < n:
            if text[pos] == "\\":
                pos += 2
                continue
            if text[pos] == "'":
                return pos + 1
            if text[pos] == "\n":
                return None
            pos += 1
        return None

    while i < n:
        ch = text[i]
        if ch in " \t\r":
            i += 1
            continue
        if ch == "\n":
            line_start = True
            i += 1
            continue
        if line_start and ch == "#":
            end = text.find("\n", i)
            end = n if end == -1 else end
            directive = " ".join(text[i:end].split())
            if directive.startswith(CS_PREPROC_SURFACE):
                directives.append(directive)
            i = end
            line_start = False
            continue
        line_start = False
        if ch == "/" and i + 1 < n and text[i + 1] == "/":
            end = text.find("\n", i + 2)
            i = n if end == -1 else end
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "*":
            end = text.find("*/", i + 2)
            if end == -1:
                return None, None
            i = end + 2
            continue
        if ch in ('"', "$", "@"):
            start = i
            j = i
            while j < n and text[j] == "$":
                j += 1
            if j + 2 < n and text[j:j + 3] == '"""':
                q = j
                while q < n and text[q] == '"':
                    q += 1
                qcount = q - j
                end = text.find('"' * qcount, q)
                if end == -1:
                    return None, None
                i = end + qcount
                if text[i:i + 2] == "u8":
                    i += 2
                tokens.append(("LIT", text[start:i]))
                continue
            if text[i:i + 2] in ('$@', '@$') and i + 2 < n and text[i + 2] == '"':
                end = skip_interpolated(i + 3, verbatim=True)
                if end is None:
                    return None, None
                i = end
                tokens.append(("LIT", text[start:i]))
                continue
            if text[i:i + 2] == '$"':
                end = skip_interpolated(i + 2, verbatim=False)
                if end is None:
                    return None, None
                i = end
                tokens.append(("LIT", text[start:i]))
                continue
            if text[i:i + 2] == '@"':
                end = skip_verbatim_str(i + 2)
                if end is None:
                    return None, None
                i = end
                if text[i:i + 2] == "u8":
                    i += 2
                tokens.append(("LIT", text[start:i]))
                continue
            if ch == '"':
                end = skip_regular_str(i + 1)
                if end is None:
                    return None, None
                i = end
                if text[i:i + 2] == "u8":
                    i += 2
                tokens.append(("LIT", text[start:i]))
                continue
        if ch == "'":
            start = i
            end = skip_char(i + 1)
            if end is None:
                return None, None
            i = end
            tokens.append(("LIT", text[start:i]))
            continue
        if ch.isalpha() or ch == "_" or (ch == "@" and i + 1 < n and (text[i + 1].isalpha() or text[i + 1] == "_")):
            start = i
            i += 1
            while i < n and (text[i].isalnum() or text[i] == "_"):
                i += 1
            tokens.append(("ID", text[start:i]))
            continue
        if ch.isdigit():
            start = i
            i += 1
            while i < n and (text[i].isalnum() or text[i] in "_."):
                if text[i] in "eE" and i + 1 < n and text[i + 1] in "+-":
                    i += 2
                    continue
                i += 1
            tokens.append(("LIT", text[start:i]))
            continue
        if text[i:i + 2] in ("=>", "::", "==", "!=", "<=", ">=", "&&", "||", "??"):
            tokens.append(("OP", text[i:i + 2]))
            i += 2
            continue
        tokens.append(("OP", ch))
        i += 1
    return tokens, directives


def _skip_balanced(tokens, pos, open_tok, close_tok):
    depth = 0
    while pos < len(tokens):
        val = tokens[pos][1]
        if val == open_tok:
            depth += 1
        elif val == close_tok:
            depth -= 1
            if depth == 0:
                return pos + 1
        pos += 1
    return None


def _join_tokens(tokens):
    return " ".join(val for _, val in tokens)


def _find_type_kind(header):
    """Return (index, kind) if header declares a C# type (not a `where T : struct/class` constraint)."""
    depth = 0
    for idx, (kind, val) in enumerate(header):
        if val in ("(", "[", "<"):
            depth += 1
        elif val in (")", "]", ">"):
            depth = max(0, depth - 1)
        elif depth == 0:
            if val in (":", "where", "="):
                return None, None
            if kind == "ID" and val in CS_TYPE_KINDS:
                if val == "record" and idx + 1 < len(header) and header[idx + 1] == ("ID", "struct"):
                    return idx + 1, "struct"
                return idx, val
    return None, None


def _has_surface_attr(attrs):
    for block in attrs:
        for kind, val in block:
            if kind == "ID" and (val in CS_SURFACE_ATTRS or val.removesuffix("Attribute") in CS_SURFACE_ATTRS):
                return True
    return False


def _header_has_method_params(header):
    """True only when header ends its signature (before `where`/`:`/`=`) with a `(...)` parameter list.

    Prevents tuple-typed properties like `public (int A, int B) Bounds { get; private set; }`
    from being misclassified as methods.
    """
    depth_p = depth_sq = depth_ang = 0
    last_top = None
    for _, val in header:
        if depth_p == 0 and depth_sq == 0 and depth_ang == 0 and val in (":", "where", "="):
            break
        if val == "(":
            depth_p += 1
        elif val == ")":
            depth_p = max(0, depth_p - 1)
            if depth_p == 0 and depth_sq == 0 and depth_ang == 0:
                last_top = ")"
            continue
        elif val == "[":
            depth_sq += 1
        elif val == "]":
            depth_sq = max(0, depth_sq - 1)
            if depth_p == 0 and depth_sq == 0 and depth_ang == 0:
                last_top = "]"
            continue
        elif val == "<":
            depth_ang += 1
        elif val == ">":
            depth_ang = max(0, depth_ang - 1)
            if depth_p == 0 and depth_sq == 0 and depth_ang == 0:
                last_top = ">"
            continue
        if depth_p == 0 and depth_sq == 0 and depth_ang == 0:
            last_top = val
    return last_top == ")"


def _is_explicit_interface_member(header):
    """True for `IFoo.Bar` (dot before '(' or end of header, outside generics/attributes)."""
    depth = 0
    for _, val in header:
        if val in ("(", "[", "<"):
            if val == "(":
                return False
            depth += 1
        elif val in (")", "]", ">"):
            depth = max(0, depth - 1)
        elif depth == 0 and val == ".":
            return True
    return False


def extract_csharp_surface(text):
    """Extract canonical non-private C# declarations, attributes, constants, and struct layouts.

    Returns a list of canonical surface entries, or None when syntax/layout cannot be safely verified.
    """
    tokens, directives = _tokenize_csharp(text)
    if tokens is None:
        return None
    stack = []
    pairs = {"}": "{", ")": "(", "]": "["}
    for _, val in tokens:
        if val in ("{", "(", "["):
            stack.append(val)
        elif val in pairs:
            if not stack or stack[-1] != pairs[val]:
                return None
            stack.pop()
    if stack:
        return None
    if any(kind == "ID" and val in ("StructLayout", "StructLayoutAttribute", "FieldOffset", "FieldOffsetAttribute")
           for kind, val in tokens):
        return None

    surface = [f"PREPROC {d}" for d in directives]

    def parse_accessors(start, end):
        pos, items = start, []
        while pos < end:
            attrs = []
            while pos < end and tokens[pos][1] == "[":
                nxt = _skip_balanced(tokens, pos, "[", "]")
                if nxt is None or nxt > end:
                    return None
                attrs.append(tokens[pos:nxt])
                pos = nxt
            head_start = pos
            while pos < end and tokens[pos][1] not in (";", "{", "=>"):
                pos += 1
            if pos >= end:
                break
            head = tokens[head_start:pos]
            attr_str = " ".join(_join_tokens(a) for a in attrs)
            prefix = f"{attr_str} " if attr_str else ""
            if tokens[pos][1] == ";":
                items.append(f"{prefix}{_join_tokens(head)};")
                pos += 1
            elif tokens[pos][1] == "{":
                items.append(f"{prefix}{_join_tokens(head)}")
                nxt = _skip_balanced(tokens, pos, "{", "}")
                if nxt is None or nxt > end:
                    return None
                pos = nxt
            elif tokens[pos][1] == "=>":
                items.append(f"{prefix}{_join_tokens(head)}")
                while pos < end and tokens[pos][1] != ";":
                    if tokens[pos][1] == "{":
                        nxt = _skip_balanced(tokens, pos, "{", "}")
                        if nxt is None:
                            return None
                        pos = nxt
                    else:
                        pos += 1
                pos += 1
        return " ".join(items)

    def walk(start, end, container):
        pos = start
        while pos < end:
            if tokens[pos][1] == ";":
                pos += 1
                continue
            attrs = []
            while pos < end and tokens[pos][1] == "[":
                nxt = _skip_balanced(tokens, pos, "[", "]")
                if nxt is None or nxt > end:
                    return False
                attrs.append(tokens[pos:nxt])
                pos = nxt
            if pos >= end:
                for a in attrs:
                    surface.append(f"ATTR {_join_tokens(a)}")
                break
            if container == "file" and attrs and len(attrs[0]) >= 3 and attrs[0][1][1] in ("assembly", "module"):
                for a in attrs:
                    surface.append(f"ATTR {_join_tokens(a)}")
                attrs = []
                if pos >= end:
                    break
            if container in ("file", "namespace") and (
                tokens[pos][1] == "using"
                or (tokens[pos][1] == "global" and pos + 1 < end and tokens[pos + 1][1] == "using")
            ):
                u_start = pos
                while pos < end and tokens[pos][1] != ";":
                    pos += 1
                surface.append(f"USING {_join_tokens(tokens[u_start:pos])};")
                pos += 1
                continue
            if container in ("file", "namespace") and tokens[pos][1] == "namespace":
                ns_start = pos
                while pos < end and tokens[pos][1] not in (";", "{"):
                    pos += 1
                surface.append(f"NS {_join_tokens(tokens[ns_start:pos])}")
                if pos < end and tokens[pos][1] == ";":
                    pos += 1
                    continue
                if pos < end and tokens[pos][1] == "{":
                    nxt = _skip_balanced(tokens, pos, "{", "}")
                    if nxt is None or nxt > end:
                        return False
                    if not walk(pos + 1, nxt - 1, "namespace"):
                        return False
                    pos = nxt
                    continue

            head_start = pos
            p_depth = b_depth = 0
            saw_assign = False
            while pos < end:
                val = tokens[pos][1]
                if val == "(":
                    p_depth += 1
                elif val == ")":
                    p_depth -= 1
                elif val == "[":
                    b_depth += 1
                elif val == "]":
                    b_depth -= 1
                elif p_depth == 0 and b_depth == 0:
                    if val == "=":
                        saw_assign = True
                    elif val == "{":
                        if saw_assign:
                            nxt = _skip_balanced(tokens, pos, "{", "}")
                            if nxt is None or nxt > end:
                                return False
                            pos = nxt
                            continue
                        break
                    elif val in (";", "=>"):
                        break
                pos += 1
            if pos >= end:
                return False
            header = tokens[head_start:pos]
            delim = tokens[pos][1]

            mods = set()
            for kind, val in header:
                if kind == "ID" and val in CS_MODIFIERS:
                    mods.add(val)
                else:
                    break

            _, type_kind = _find_type_kind(header)
            is_struct_instance_field = (
                container == "struct"
                and delim == ";"
                and type_kind is None
                and not (mods & {"static", "const"})
                and not _header_has_method_params(header)
            )
            if _has_surface_attr(attrs) or is_struct_instance_field:
                is_surface = True
            elif mods & {"public", "protected", "internal"}:
                is_surface = True
            elif mods & {"private", "file"}:
                is_surface = False
            elif container in ("file", "namespace", "interface"):
                is_surface = True
            elif type_kind is None and _is_explicit_interface_member(header):
                is_surface = True
            else:
                is_surface = False

            attr_prefix = (" ".join(_join_tokens(a) for a in attrs) + " ") if attrs else ""

            if delim == ";":
                if is_surface:
                    surface.append(f"DECL {attr_prefix}{_join_tokens(header)};")
                pos += 1
            elif delim == "=>":
                if is_surface:
                    surface.append(f"EXPR {attr_prefix}{_join_tokens(header)} =>")
                pos += 1
                while pos < end and tokens[pos][1] != ";":
                    if tokens[pos][1] == "{":
                        nxt = _skip_balanced(tokens, pos, "{", "}")
                        if nxt is None:
                            return False
                        pos = nxt
                    else:
                        pos += 1
                pos += 1
            else:  # delim == "{"
                nxt = _skip_balanced(tokens, pos, "{", "}")
                if nxt is None or nxt > end:
                    return False
                if type_kind is not None:
                    if is_surface:
                        surface.append(f"TYPE {attr_prefix}{_join_tokens(header)}")
                        if type_kind == "enum":
                            surface.append(f"ENUM_BODY {_join_tokens(tokens[pos + 1:nxt - 1])}")
                        elif not walk(pos + 1, nxt - 1, type_kind):
                            return False
                    pos = nxt
                elif _header_has_method_params(header):
                    if is_surface:
                        surface.append(f"METHOD {attr_prefix}{_join_tokens(header)}")
                    pos = nxt
                else:
                    acc = parse_accessors(pos + 1, nxt - 1) if is_surface else ""
                    if acc is None:
                        return False
                    pos = nxt
                    init_str = ""
                    if pos < end and tokens[pos][1] == "=":
                        init_start = pos
                        while pos < end and tokens[pos][1] != ";":
                            if tokens[pos][1] == "{":
                                skip_end = _skip_balanced(tokens, pos, "{", "}")
                                if skip_end is None or skip_end > end:
                                    return False
                                pos = skip_end
                            else:
                                pos += 1
                        init_str = f" {_join_tokens(tokens[init_start:pos])};"
                        pos += 1
                    if is_surface:
                        surface.append(f"PROP {attr_prefix}{_join_tokens(header)} {{ {acc} }}{init_str}")
        return True

    if not walk(0, len(tokens), "file"):
        return None
    return surface


def _tokenize_rust(text):
    """Fail-closed Rust tokenizer preserving all operators, literals, and lifetimes.

    Returns a list of tokens or None when raw strings, unclosed literals/comments,
    or ambiguous constructs appear.
    """
    tokens, n, i = [], len(text), 0
    while i < n:
        ch = text[i]
        if ch in " \t\r\n":
            i += 1
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "/":
            end = text.find("\n", i + 2)
            i = n if end == -1 else end
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "*":
            depth, i = 1, i + 2
            while i < n and depth > 0:
                if text[i] == "/" and i + 1 < n and text[i + 1] == "*":
                    depth += 1
                    i += 2
                elif text[i] == "*" and i + 1 < n and text[i + 1] == "/":
                    depth -= 1
                    i += 2
                else:
                    i += 1
            if depth != 0:
                return None
            continue
        # Fail closed on raw strings (r"...", r#"..."#, br#"..."#, cr#"..."#).
        if ch in ("r", "b", "c"):
            m_raw = re.match(r"(?:[bc]?r)#*\"", text[i:])
            if m_raw:
                return None
            if ch in ("b", "c") and i + 1 < n and text[i + 1] == '"':
                start = i
                i += 2
                while i < n:
                    if text[i] == "\\":
                        i += 2
                        continue
                    if text[i] == '"':
                        i += 1
                        break
                    i += 1
                else:
                    return None
                tokens.append(text[start:i])
                continue
            if ch == "b" and i + 1 < n and text[i + 1] == "'":
                m_bchar = re.match(r"b'(?:\\(?:x[0-9A-Fa-f]{2}|['\"\\nrt0])|[^'\\\n])'", text[i:])
                if not m_bchar:
                    return None
                tokens.append(m_bchar.group(0))
                i += m_bchar.end()
                continue
        if ch == '"':
            start = i
            i += 1
            while i < n:
                if text[i] == "\\":
                    i += 2
                    continue
                if text[i] == '"':
                    i += 1
                    break
                i += 1
            else:
                return None
            tokens.append(text[start:i])
            continue
        if ch == "'":
            m_char = re.match(r"'(?:\\(?:u\{[0-9A-Fa-f_]+\}|x[0-9A-Fa-f]{2}|['\"\\nrt0])|[^'\\\n])'", text[i:])
            if m_char:
                tokens.append(m_char.group(0))
                i += m_char.end()
                continue
            m_life = re.match(r"'[A-Za-z_][A-Za-z0-9_]*", text[i:])
            if m_life:
                tokens.append(m_life.group(0))
                i += m_life.end()
                continue
            return None
        if ch.isalpha() or ch == "_":
            start = i
            i += 1
            while i < n and (text[i].isalnum() or text[i] == "_"):
                i += 1
            tokens.append(text[start:i])
            continue
        if ch.isdigit():
            start = i
            i += 1
            while i < n and (text[i].isalnum() or text[i] in "_."):
                if text[i] == "." and i + 1 < n and text[i + 1] == ".":
                    break
                if text[i] in "eE" and i + 1 < n and text[i + 1] in "+-":
                    i += 2
                    continue
                i += 1
            tokens.append(text[start:i])
            continue
        matched_multi = None
        for op in RUST_MULTI_OPS:
            if text.startswith(op, i):
                matched_multi = op
                break
        if matched_multi:
            tokens.append(matched_multi)
            i += len(matched_multi)
            continue
        if ch in "{}()[];:,=<>&*-+/%|^!.?@~#$":
            tokens.append(ch)
            i += 1
            continue
        return None
    return tokens


def extract_rust_surface(text):
    """Conservatively extract public Rust items, inner attributes, constants, and FFI markers.

    Fails closed (returns None) on FFI/ABI attributes, cfg attributes, impl/trait/macro_rules blocks, items
    that a macro call makes, `extern crate`, every other item it does not know, raw strings, or unparseable
    syntax so no breaking Rust change can ever classify as private. `unsafe` may
    only open a block or mark a function, whose signature then shows it. Constants, `const fn` bodies and
    types count even when they are private, because a public constant or type can be made of them.
    """
    tokens = _tokenize_rust(text)
    if tokens is None:
        return None
    stack = []
    pairs = {"}": "{", ")": "(", "]": "["}
    for idx, tok in enumerate(tokens):
        if tok in RUST_FAIL_CLOSED_KEYWORDS:
            return None
        if tok == "unsafe" and tokens[idx + 1:idx + 2] not in (["{"], ["fn"]):
            return None
        if tok == "extern" and idx + 1 < len(tokens) and tokens[idx + 1].startswith('"'):
            return None
        if tok in ("{", "(", "[", "#["):
            stack.append("[" if tok == "#[" else tok)
        elif tok in pairs:
            if not stack or stack[-1] != pairs[tok]:
                return None
            stack.pop()
    if stack:
        return None

    surface, pos, end = [], 0, len(tokens)

    def read_attr(start):
        p = start
        if tokens[p] == "#!":
            if p + 1 >= end or tokens[p + 1] != "[":
                return None, None
            p += 2
            depth = 1
        elif tokens[p] == "#[":
            p += 1
            depth = 1
        else:
            return None, None
        while p < end and depth > 0:
            if tokens[p] in ("[", "#["):
                depth += 1
            elif tokens[p] == "]":
                depth -= 1
            p += 1
        if depth != 0:
            return None, None
        return tokens[start:p], p

    def parse_impl_block(impl_attrs, impl_header, block_start, block_end):
        """Parse a safe `impl` block conservatively, failing closed on macros or unknown items."""
        surface.append("IMPL " + " ".join([*impl_attrs, *impl_header]))
        is_trait_impl = "for" in impl_header
        p = block_start
        while p < block_end:
            m_attrs = []
            while p < block_end and tokens[p] in ("#[", "#!"):
                is_inner = tokens[p] == "#!"
                block, nxt = read_attr(p)
                if block is None or nxt > block_end:
                    return False
                if any(tok in RUST_FAIL_CLOSED_ATTRS for tok in block):
                    return False
                if is_inner:
                    surface.append("IMPL_INNER_ATTR " + " ".join(block))
                else:
                    m_attrs.append(" ".join(block))
                p = nxt
            if p >= block_end:
                for a in m_attrs:
                    surface.append("IMPL_ATTR " + a)
                break
            m_start = p
            mp_depth = mb_depth = 0
            saw_eq = False
            while p < block_end:
                t = tokens[p]
                if t == "(":
                    mp_depth += 1
                elif t == ")":
                    mp_depth -= 1
                elif t in ("[", "#["):
                    mb_depth += 1
                elif t == "]":
                    mb_depth -= 1
                elif mp_depth == 0 and mb_depth == 0:
                    if t == "=":
                        head = tokens[m_start:p]
                        if "fn" not in head and ("const" in head or "type" in head):
                            saw_eq = True
                    elif t == "{" and saw_eq:
                        m_depth = 1
                        p += 1
                        while p < block_end and m_depth > 0:
                            if tokens[p] == "{":
                                m_depth += 1
                            elif tokens[p] == "}":
                                m_depth -= 1
                            p += 1
                        continue
                    elif t in (";", "{"):
                        break
                p += 1
            if p >= block_end:
                return False
            m_header = tokens[m_start:p]
            m_delim = tokens[p]
            if not m_header or m_header[0] not in RUST_IMPL_MEMBER_WORDS:
                return False
            # Reject macro invocations inside impl blocks (e.g., `foo!(...);`).
            if "!" in m_header and "fn" not in m_header:
                return False
            is_member_surface = is_trait_impl or m_header[0] in ("pub", "const", "type")
            if m_delim == ";":
                if is_member_surface:
                    surface.append("IMPL_ITEM " + " ".join([*m_attrs, *m_header]) + ";")
                else:
                    for a in m_attrs:
                        if "cfg" in a:
                            surface.append("IMPL_CFG " + a)
                p += 1
            else:
                mb_start = p
                m_depth = 1
                p += 1
                while p < block_end and m_depth > 0:
                    if tokens[p] == "{":
                        m_depth += 1
                    elif tokens[p] == "}":
                        m_depth -= 1
                    p += 1
                if is_member_surface:
                    if "fn" in m_header and "const" not in m_header[:m_header.index("fn")]:
                        surface.append("IMPL_METHOD " + " ".join([*m_attrs, *m_header]))
                    else:
                        surface.append("IMPL_ITEM " + " ".join([*m_attrs, *m_header, *tokens[mb_start:p]]))
                else:
                    for a in m_attrs:
                        if "cfg" in a:
                            surface.append("IMPL_CFG " + a)
        return True

    while pos < end:
        attrs = []
        while pos < end and tokens[pos] in ("#[", "#!"):
            is_inner = tokens[pos] == "#!"
            block, nxt = read_attr(pos)
            if block is None:
                return None
            if any(tok in RUST_FAIL_CLOSED_ATTRS for tok in block):
                return None
            if is_inner:
                surface.append("INNER_ATTR " + " ".join(block))
            else:
                attrs.append(" ".join(block))
            pos = nxt
        if pos >= end:
            for a in attrs:
                surface.append("ATTR " + a)
            break
        stmt_start = pos
        p_depth = b_depth = 0
        while pos < end:
            t = tokens[pos]
            if t == "(":
                p_depth += 1
            elif t == ")":
                p_depth -= 1
            elif t in ("[", "#["):
                b_depth += 1
            elif t == "]":
                b_depth -= 1
            elif p_depth == 0 and b_depth == 0 and t in (";", "{"):
                break
            pos += 1
        if pos >= end:
            return None
        header = tokens[stmt_start:pos]
        delim = tokens[pos]
        if header and header[0] not in RUST_ITEM_WORDS or not header and delim == "{":
            return None
        is_pub = bool(header) and header[0] in ("pub", "mod", "use", *RUST_VISIBLE_THROUGH_OTHERS)
        is_cfg_test_mod = (
            len(header) >= 2 and header[0] == "mod"
            and any(a.replace(" ", "") == "#[cfg(test)]" for a in attrs)
        )
        if delim == ";":
            if is_pub and not is_cfg_test_mod:
                surface.append(" ".join([*attrs, *header]) + ";")
            elif not is_cfg_test_mod:
                for a in attrs:
                    if "cfg" in a:
                        surface.append("CFG " + a)
            pos += 1
        else:
            b_start = pos
            depth = 1
            pos += 1
            while pos < end and depth > 0:
                if tokens[pos] == "{":
                    depth += 1
                elif tokens[pos] == "}":
                    depth -= 1
                pos += 1
            if header and header[0] == "impl":
                if not parse_impl_block(attrs, header, b_start + 1, pos - 1):
                    return None
            elif is_cfg_test_mod:
                continue
            elif is_pub:
                if "fn" in header and "const" not in header[:header.index("fn")]:
                    surface.append(" ".join([*attrs, *header]))
                else:
                    surface.append(" ".join([*attrs, *header, *tokens[b_start:pos]]))
            else:
                for a in attrs:
                    if "cfg" in a:
                        surface.append("CFG " + a)
    return surface


def classify_csharp_edit(path, before_text, after_text, module):
    """Conservatively classify a modified C# or Rust file as private, public_surface, contract, or unreviewed."""
    if any(matches(glob, path) for glob in module.get("contract_inputs", ())):
        return {
            "path": path, "scope": "contract",
            "reasons": [f"{path} is a declared contract input of {module['id']}"],
            "surface_changes": [],
        }
    if not any(matches(glob, path) for glob in module.get("private_inputs", ())):
        return {
            "path": path, "scope": "unreviewed",
            "reasons": [f"{path} is not in reviewed private_inputs of {module['id']}"],
            "surface_changes": [],
        }
    if not path.endswith((".cs", ".rs")):
        return {
            "path": path, "scope": "unreviewed",
            "reasons": [f"{path} is not a C# or Rust file eligible for surface diff inspection"],
            "surface_changes": [],
        }
    if before_text is None or after_text is None:
        return {
            "path": path, "scope": "unreviewed",
            "reasons": [f"{path} has no before/after content pair to verify unchanged public surface"],
            "surface_changes": [],
        }
    extractor = extract_rust_surface if path.endswith(".rs") else extract_csharp_surface
    lang = "Rust" if path.endswith(".rs") else "C#"
    before_surface = extractor(before_text)
    after_surface = extractor(after_text)
    if before_surface is None or after_surface is None:
        return {
            "path": path, "scope": "unreviewed",
            "reasons": [f"{path} could not be conservatively verified by the {lang} surface parser"],
            "surface_changes": [],
        }
    if before_surface == after_surface:
        return {
            "path": path, "scope": "private",
            "reasons": [f"{path} is in private_inputs and its public surface is unchanged"],
            "surface_changes": [],
        }
    before_set = set(before_surface)
    after_set = set(after_surface)
    diffs = []
    for item in before_surface:
        if item not in after_set:
            diffs.append(f"removed/changed: {item}")
    for item in after_surface:
        if item not in before_set:
            diffs.append(f"added/changed: {item}")
    if not diffs:
        diffs.append("reordered non-private declarations")
    return {
        "path": path, "scope": "public_surface",
        "reasons": [f"{path} changed public surface ({len(diffs)} declaration change(s))"],
        "surface_changes": diffs,
    }
