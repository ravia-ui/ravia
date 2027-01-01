"""The child processes that a C# test file starts, found without running it. Reads text only.

Each launch is (command, working directory, place of the launch). A command is the tool and its first argument:
`dotnet build`, `nm <nativeLibPath>`, `codesign --verify`. The values are followed through local variables and through helper methods of
the same file. What stays unknown is written as its expression in angle brackets. It then matches no declaration
that does not repeat it, so an unresolved launch is never accepted silently. Where a value depends on a branch, or is
set again later, each possible value counts as a launch of its own. A folder is temporary only if each of its possible
values is. This reads the usual forms and is no C# compiler: what it cannot prove counts as unknown, and as not private.

A launching method can be given to a helper in tests/Shared, such as StarterSmoke.RunAsync. The calls that the helper
makes with it then count. `Source.unresolved` has the places where that cannot be read. No declaration allows them.

Working directories: `inherited` (none is set), `repository`, `fixture` (the folder of a built fixture), `project`
(the folder of a project file), `program` (the folder of the program that starts), `temp` (a folder that the test
creates), `below repository`, or the expression in angle brackets.
"""

from collections import namedtuple
from functools import cached_property, lru_cache
from pathlib import Path
import re

import hidden_work

# span: (start, end) in the text of the file.
Launch = namedtuple("Launch", "command directory span")
# span: where the launch is. tool, argument, directory: sets of atoms. A `Param` stands for the caller's value.
Site = namedtuple("Site", "span tool argument directory")
Param = namedtuple("Param", "name")
Method = namedtuple("Method", "name params start body end")

SHARED = Path(__file__).resolve().parents[2] / "tests/Shared"

KEYWORDS = {"if", "while", "for", "foreach", "switch", "using", "lock", "catch", "fixed", "return", "when", "nameof", "new",
            "typeof", "await", "default", "sizeof", "checked", "unchecked", "is", "and", "or", "not"}
CALL = re.compile(r"(?<![\w.])(\w+)\s*\(")
STARTS = re.compile(
    r"\bnew\s+(?:System\.Diagnostics\.)?ProcessStartInfo\s*(?P<info>[({])"
    r"|\bProcessStartInfo\??\s+\w+\s*=\s*new\s*(?P<typed>\()"
    r"|(?<![\w.])(?:System\.Diagnostics\.)?Process\.Start\s*(?P<start>\()"
    r"|\b\w*[rR]unner\.RunAsync\s*(?P<runner>\()"
    r"|\bReleaseEngine\.(?P<engine_name>Build\w*)\s*(?P<engine>\()"
    r"|(?<![\w.])(?P<cli_name>RaviaCliApp|[A-Z]\w*Command)\.RunAsync\s*(?P<cli>\()")
OPEN, CLOSE = "([{", ")]}"
REPOSITORY = re.compile(r"\A(?:\w+\.)?(?:Find|Locate)Repo\w*\(")
# A whole expression that gives a temporary folder. Helpers of the file and its classes are followed to one of these.
TEMPORARY = re.compile(r'(?:System\.IO\.)?(?:Path\.GetTempPath\(\)|Directory\.CreateTempSubdirectory\([^()]*\)\.FullName)'
                       r'|Environment\.GetEnvironmentVariable\("RAVIA_RUN_TMP"\)|"(?:/private)?/tmp"')
INSIDE = {"repository", "below repository"}
ABSOLUTE = re.compile(r'\.\.|\A[$@]*"(?:/|\\|\w:)|\bAppContext\.BaseDirectory\b|\bEnvironment\.(?:CurrentDirectory|GetFolderPath)\b')
# An expression that gives a name without a folder: a literal, or a call that makes one.
NAME = re.compile(r'[$@]*"[^{]|(?:System\.IO\.)?Path\.(?:GetFileName\w*|GetRandomFileName)\(|nameof\(|Guid\.NewGuid\(\)')
LISTED = re.compile(r"\[|new\s*(?:\([^()]*\)|\w+)?\s*\[\]\s*\{")
WORDS = re.compile(r"\b(?:new|string|bool|int|true|false|null)\b")
COMBINED = re.compile(r"(?:System\.IO\.)?Path\.(?:Combine|GetFullPath|Join)\(")

# (call, position of the changed path). A stream that only reads is left out in `writes`.
WRITES = re.compile(r"\b(File\.(?:Write\w*|Append\w*|Create\w*|Delete|Open(?!Read|Text)\w*|Replace|Copy|Move|Set\w+)"
                    r"|Directory\.(?:Create\w*|Delete|Move|Set\w+)|ZipFile\.(?:Open(?!Read)|CreateFromDirectory|ExtractToDirectory)"
                    r"|new\s+(?:System\.IO\.)?(?:FileStream|StreamWriter))\s*\(")
SECOND = {"File.Copy", "ZipFile.CreateFromDirectory", "ZipFile.ExtractToDirectory"}
SETTINGS = ("FileName", "Arguments", "WorkingDirectory")
SETTER = re.compile(rf"\.(?:{'|'.join(SETTINGS)})\s*\+?=(?![=>])|\.ArgumentList\s*(?:\[|\.(?:Insert|Clear|Remove\w*)\s*\()")
# Code in any other block, or in a lambda, may not run.
RUNS = re.compile(r"(?:try|finally|do|using|lock|fixed|unsafe|checked|unchecked|(?:await\s+)?using)\b(?!.*=>)|\Z", re.S)
BRANCH = re.compile(r"(?:\}\s*)?(?:else|if|while|for|foreach|switch|case|default|catch)\b|.*=>", re.S)
HIVE = "--debug:custom-hive"
DEEPEST = 20  # How many steps a folder is followed through variables and helpers.


class Source:
    """One C# file. `code` has the length of `text`, with comments blanked and literals filled with a mark."""

    def __init__(self, text, helpers=None):
        self.text = text
        self.helpers = helpers  # class name -> text of tests/Shared. None reads the real folder.
        self.created = None  # (Source, arguments) of the expression that creates an object of this file's class.
        self.unresolved = []
        self.followed_settings = set()
        code, last = [], 0
        for match in hidden_work.TOKEN.finditer(text):
            if match["end"]:
                continue
            code += [text[last:match.start()], (" " if match["comment"] else "\x01") * len(match[0])]
            last = match.end()
        self.code = "".join([*code, text[last:]])

    def close(self, start):
        """The place after the bracket that closes the one at `start`."""
        depth = 0
        for at in range(start, len(self.code)):
            if self.code[at] in OPEN:
                depth += 1
            elif self.code[at] in CLOSE:
                depth -= 1
                if depth == 0:
                    return at + 1
        return len(self.code)

    def parts(self, start, end, generic=False):
        """The spans between top level commas."""
        found, depth, last = [], 0, start
        for at in range(start, end):
            sign = self.code[at]
            if sign in OPEN or generic and sign == "<":
                depth += 1
            elif sign in CLOSE or generic and sign == ">" and self.code[at - 1] != "=":
                depth -= 1
            elif sign == "," and depth == 0:
                found.append((last, at))
                last = at + 1
        return [(a, b) for a, b in [*found, (last, end)] if self.code[a:b].strip()]

    def inside(self, start):
        return self.parts(start + 1, self.close(start) - 1)

    def strip(self, span):
        start, end = span
        while start < end and self.code[start].isspace():
            start += 1
        while end > start and self.code[end - 1].isspace():
            end -= 1
        return start, end

    def expression_end(self, start):
        """The end of an expression: a comma, semicolon or closing bracket at its own depth."""
        depth = 0
        for at in range(start, len(self.code)):
            sign = self.code[at]
            if sign in OPEN:
                depth += 1
            elif sign in CLOSE:
                if depth == 0:
                    return at
                depth -= 1
            elif sign in ",;" and depth == 0:
                return at
        return len(self.code)

    @cached_property
    def methods(self):
        """Methods and local functions that have a body."""
        found = []
        for match in CALL.finditer(self.code):
            before = re.search(r"([\w>\])?])\s+\Z", self.code[:match.start()][-200:])
            word = re.search(r"(\w+)\s+\Z", self.code[:match.start()][-200:])
            if match[1] in KEYWORDS or not before or word and word[1] in KEYWORDS | {"else", "in", "class", "struct", "record"}:
                continue
            end = self.close(match.end() - 1)
            body = re.compile(r"\s*(=>|\{)").match(self.code, end)
            if not body:
                continue
            params = []
            for a, b in self.parts(match.end(), end - 1, generic=True):
                name = re.search(r"(\w+)\s*(?:=(?!>).*)?\Z", self.code[a:b].strip(), re.S)
                params.append((name[1] if name else "", bool(re.match(r"\s*params\b", self.code[a:b]))))
            stop = self.close(body.start(1)) if body[1] == "{" else self.code.find(";", body.end())
            found.append(Method(match[1], tuple(params), match.start(1), body.start(1), stop))
        return found

    def method_at(self, at):
        """The innermost method around a place."""
        return max((each for each in self.methods if each.body <= at < each.end), key=lambda each: each.body, default=None)

    def parameter(self, name, at):
        """The method around `at` that has this parameter, unless a nearer variable hides it."""
        return any(name == param for each in self.methods if each.body <= at < each.end for param, _ in each.params)

    def statement_start(self, at):
        """The place where a statement begins. The semicolons of a `for` do not end it."""
        depth = 0
        for before in range(at - 1, -1, -1):
            sign = self.code[before]
            depth = max(depth + (sign == ")") - (sign == "("), 0)
            if sign in "{}" or sign == ";" and depth == 0:
                return before + 1
        return 0

    @cached_property
    def blocks(self):
        """(start, end, header) of everything in braces. The header is the code before it in its statement."""
        return [(at, self.close(at), self.code[self.statement_start(at):at].strip()) for at, sign in enumerate(self.code) if sign == "{"]

    def depends(self, at, other, loop=None):
        """Whether the code at a place may not run before the other place. loop: pattern of a loop that does not count."""
        def counts(header):
            return not (loop and loop.match(header))
        start = self.statement_start(at)
        header = self.code[start:at].strip()
        return bool(BRANCH.match(header)) and counts(header) and not start <= other < at or any(
            not RUNS.match(header) and counts(header) for begin, end, header in self.blocks if begin < at < end and not begin < other < end)

    def assignments(self, name, at):
        """The spans of all values that a variable can have at a place, from the last certain one on. None is the value
        that a parameter had before."""
        pattern = re.compile(rf"(?<![\w.]){re.escape(name)}\s*(?:\?\?)?=(?![=>])\s*")
        def value(match):
            return self.strip((match.end(), self.expression_end(match.end())))
        # In a loop, a later line of the body sets the value for the next round.
        ends = [end for begin, end, header in self.blocks if begin < at < end and re.match(r"(?:for|foreach|while|do)\b", header)]
        found = [value(match) for match in pattern.finditer(self.code, at, max(ends, default=at)) if self.method_at(match.start()) == self.method_at(at)]
        for start in sorted((each.body for each in self.methods if each.body <= at < each.end), reverse=True):
            for match in reversed(list(pattern.finditer(self.code, start, at))):
                if at < value(match)[1]:
                    continue  # In `root = "/private" + root` the second one is the earlier value.
                if value(match) not in found:
                    found.append(value(match))
                if "??" not in match[0] and not self.depends(match.start(), at):  # `??=` keeps an earlier value.
                    return found
        if self.parameter(name, at):
            return [*found, None] if found else []
        fields = [value(match) for match in pattern.finditer(self.code) if name.startswith("_") or self.method_at(match.start()) is None]
        fields = fields or [value(match) for match in re.finditer(rf"[\w>?\]]\s+{re.escape(name)}\s*=>\s*", self.code)
                            if self.method_at(match.start()) is None]  # A property with an expression.
        loops = re.compile(rf"\bforeach\s*\([^()]*?\b{re.escape(name)}\s+in\s+").finditer(self.code, 0, at)
        return found + (fields if name.startswith("_") else fields[:1]) or [value(match) for match in loops][-1:]

    def unknown(self, span):
        return "<" + re.sub(r"\s+", " ", self.text[slice(*span)]) + ">"

    def choices(self, span):
        """Every value that an expression can have: both sides of `?:` and `??`, and the arms of a switch."""
        start, end = span = self.strip(span)
        if self.code[end - 1:end] == "!":
            return self.choices((start, end - 1))
        if self.code[start:start + 1] == "(" and self.close(start) == end:
            return self.choices((start + 1, end - 1))
        depth, question, marks, other = 0, None, 0, None
        for at in range(start, end):
            sign, two = self.code[at], self.code[at:at + 2]
            depth += (sign in OPEN) - (sign in CLOSE)
            if depth or self.code[at - 1:at + 1] == "??":
                continue
            if two == "??":
                other = at if other is None else other
            elif sign == "?" and self.code[at + 1:at + 2] not in (".", "["):
                question = at if question is None else question
                marks += 1
            elif sign == ":" and question is not None:
                marks -= 1
                if marks == 0:
                    return [*self.choices((question + 1, at)), *self.choices((at + 1, end))]
        if other is not None:
            return [*self.choices((start, other)), *self.choices((other + 2, end))]
        if arms := re.search(r"\bswitch\s*(\{)", self.code[start:end]):
            return [each for a, b in self.inside(start + arms.start(1)) for each in self.choices((self.code.index("=>", a) + 2, b))]
        return [] if re.match(r"throw\b", self.code[start:end]) else [span]

    def value(self, span, first_word, depth=0):
        """The atoms of an expression. first_word: only the first argument of a list or a command line counts."""
        span = self.strip(span)
        options = self.choices(span)
        if options != [span]:
            return frozenset().union(*(self.value(each, first_word, depth) for each in options))
        code, text = self.code[slice(*span)], self.text[slice(*span)]
        if not code or depth > 8:
            return frozenset({""} if not code else {self.unknown(span)})
        if first_word and (listed := re.match(r"(?:\(string\[\]\)\s*)?\[|new\s*(?:\w+(?:<\w+>)?)?\s*(?:\(\)|\[\])?\s*\{", code)):
            items = self.inside(span[0] + listed.end() - 1)
            if not items:
                return frozenset({""})
            start, end = self.strip(items[0])
            spread = self.code.startswith("..", start)
            return self.value((start + 2 if spread else start, end), spread, depth + 1)
        if code[0] == "\x01" or code[0] in "$@":
            literal = hidden_work.TOKEN.match(self.text, span[0])
            whole = literal is not None and literal.end() == span[1]
            inner = hidden_work._unquote(literal[0]) if literal else text
            if first_word:
                inner = inner.lstrip('"\' ')
                named = re.match(r"\{([^{}]*)\}", inner)
                return frozenset({f"<{named[1]}>" if named else re.split(r'[\s"]', inner, maxsplit=1)[0]})
            return frozenset({inner if whole and "{" not in inner else self.unknown(span)})
        if code == "string.Empty":
            return frozenset({""})
        if re.fullmatch(r"\w+", code):
            assigned = self.assignments(code, span[0])
            if not assigned:
                return frozenset({Param(code) if self.parameter(code, span[0]) else self.unknown(span)})
            atoms = frozenset().union(*(self.value(each, first_word, depth + 1) if each else {Param(code)} for each in assigned))
            return frozenset(self.unknown(span) if isinstance(atom, str) and atom.startswith("<") else atom for atom in atoms)
        if script := re.search(r'"([\w.-]+\.sh)"\s*\)\Z', text):
            return frozenset({script[1]})
        return frozenset({self.unknown(span)})

    def place(self, span, depth=0, tool=None):
        """The atoms of a folder, one for each value that it can have. tool: the variable with the program that starts there."""
        return frozenset().union(*(self.one_place(each, depth, tool) for each in self.choices(span)))

    def one_place(self, span, depth, tool):
        code, text = self.code[slice(*span)], self.text[slice(*span)]
        unknown = frozenset({self.unknown(span)})
        if depth > DEEPEST:
            return unknown
        if REPOSITORY.match(code):
            return frozenset({"repository"})
        if parent := re.match(r"Path\.GetDirectoryName\(\s*(\w*)", code):
            return frozenset({"program" if tool and parent[1] == tool else "project"})
        if TEMPORARY.fullmatch(text):
            return frozenset({"temp"})
        if re.fullmatch(r"\w+", code):
            found = frozenset().union(*(self.place(each, depth + 1, tool) if each else {Param(code)} for each in self.assignments(code, span[0])))
            if not found:
                return frozenset({Param(code)}) if self.parameter(code, span[0]) else unknown
            return frozenset(self.unknown(span) if isinstance(each, str) and each.startswith("<") else each for each in found)
        below, rest = None, []
        if (combined := COMBINED.match(code)) and self.close(span[0] + combined.end() - 1) == span[1]:
            below, *rest = self.inside(span[0] + combined.end() - 1)
        elif prefixed := re.match(r'"/private"\s*\+', text):  # The other name of the same folder on macOS.
            below = span[0] + prefixed.end(), span[1]
        elif added := re.match(r"(\w+|\w+(?:\.\w+)*\([^()]*\))\s*\+", code):
            below = span[0], span[0] + len(added[1])
        elif inserted := re.match(r'\$"\{(\w+)\}', text):
            places = [each and self.place(each, depth + 1, tool) for each in self.assignments(inserted[1], span[0])]
            return frozenset({"temp"}) if places and all(each == {"temp"} for each in places) else unknown
        if below:
            found = self.place(below, depth + 1, tool)
            # A later part can leave the first one. Then the folder is not private, but it can still be in the repository.
            stays = all(self.relative(each, depth + 1) for each in rest)
            found |= frozenset().union(*(self.place(each, depth + 1) & INSIDE for each in rest))
            return frozenset(each if each == "temp" and stays else "below repository" if each in INSIDE else self.unknown(span) for each in found)
        if called := re.fullmatch(r"(\w+)\([^()]*\)", code):
            methods = [each for each in self.methods if each.name == called[1]]
            return self.values_of([self.returned(each) for each in methods], depth) or unknown
        if member := re.fullmatch(r"(\w+)\.(\w+)", code):
            values = self.assignments(member[1], span[0])
            if member[2] == "Directory" and values and all(each and "BuiltFixtures.Get(" in self.text[slice(*each)] for each in values):
                return frozenset({"fixture"})
            made = [re.compile(r"new\s+(\w+)\(").match(self.code, self.strip(each)[0]) for each in values if each]
            if made and all(made) and len(made) == len(values):
                return frozenset().union(*(self.member_place(each[1], member[2], depth, self.inside(each.end() - 1)) for each in made)) or unknown
        return unknown

    def relative(self, span, depth=0):
        """Whether every value of a later part of a path is known to stay below the first part."""
        def stays(span):
            text = self.text[slice(*span)]
            if depth > DEEPEST or ABSOLUTE.search(text):
                return False
            # The begin of a path decides: `$"{name}.txt"` and `name + ".txt"` are as relative as the variable.
            if begin := re.match(r'\$"\{(\w+)[^\w.(\[?]|(\w+)\s*(?:\+|\Z)', text):
                name = begin[1] or begin[2]
                tuples = re.compile(rf"\bforeach\s*\(\s*(?:var\s*)?\([^()]*\b{name}\b[^()]*\)\s+in\s+").finditer(self.code, 0, span[0])
                values = self.assignments(name, span[0]) or [(each.end(), self.expression_end(each.end())) for each in tuples][-1:]
                return bool(values or self.parameter(name, span[0])) and all(
                    self.relative(each, depth + 1) if each else self.given_relative(name, span[0], depth + 1) for each in values or [None])
            if constant := re.fullmatch(r"([A-Z]\w*)\.(\w+)", text):
                found = re.findall(rf'\bconst\s+string\s+{constant[2]}\s*=\s*("[^"]*")', self.shared(constant[1]))
                return len(found) == 1 and not ABSOLUTE.search(found[0])
            if LISTED.match(text):  # The variable of a loop over literals, also over tuples of them.
                literals = [each[0] for each in hidden_work.TOKEN.finditer(self.text, *span) if each["text"] is not None]
                return not re.search(r"[^\W\d]", WORDS.sub("", self.code[slice(*span)])) and all(NAME.match(each) and not ABSOLUTE.search(each) for each in literals)
            return bool(NAME.match(text))
        return all(stays(each) for each in self.choices(span))

    def attributes_start(self, at):
        """The end of the member before the one at a place. Its attributes can have braces of their own."""
        depth = 0
        for before in range(at - 1, -1, -1):
            sign = self.code[before]
            if depth == 0 and sign in "{};":
                return before + 1
            depth += (sign in CLOSE) - (sign in OPEN)
        return 0

    def given_relative(self, name, at, depth):
        """The same for a parameter: in every call in this file, or in every row of the test data."""
        owner = self.method_at(at)
        while owner and name not in (names := [each for each, _ in owner.params]):
            owner = self.method_at(owner.start)
        if not owner:
            return False
        index = names.index(name)
        kind = re.search(rf"\bclass\s+{owner.name}\b", self.code)  # Of a constructor: its name is also a type.
        calls = [(self, arguments) for _, arguments, _ in self.calls(owner) if arguments is not None or not kind] + ([self.created] if self.created else [])
        header = self.attributes_start(owner.start)
        if re.compile(r"\[[^\]]*\b(?!InlineData\b)\w*Data(?:Attribute)?\s*[<(\],]").search(self.code, header, owner.start):
            return False  # Rows from elsewhere, for example of MemberData.
        calls += [(self, self.inside(match.end() - 1)) for match in re.compile(r"\bInlineData\s*\(").finditer(self.code, header, owner.start)]
        default = re.search(rf'\b{name}\s*=\s*(null\b|"[^"]*")', self.text[owner.start:owner.body])
        for source, arguments in calls:
            if arguments is None:
                return False
            named = [(a + match.end(), b) for a, b in arguments if (match := re.match(rf"\s*{name}\s*:(?!:)", source.code[a:b]))]
            span = named[0] if named else arguments[index] if index < len(arguments) else None
            # A path with null throws.
            if not (source.relative(span, depth) if span else default and not ABSOLUTE.search(default[1])):
                return False
        return bool(calls)

    def returned(self, method):
        """The spans of all values that a method can return."""
        if self.code.startswith("=>", method.body):
            return [(method.body + 2, method.end)]
        return [(match.end(), self.expression_end(match.end())) for match in re.compile(r"\breturn\b").finditer(self.code, method.body, method.end)]

    def values_of(self, groups, depth):
        """The places of all these values. A value that only the caller knows is unknown here."""
        found = frozenset().union(*(self.place(each, depth + 1) for group in groups for each in group))
        return frozenset(f"<{each.name}>" if isinstance(each, Param) else each for each in found) if all(groups) else frozenset()

    def member_place(self, kind, member, depth, arguments=()):
        """The places of a property of a class in this file or in tests/Shared, from every value that the class gives it."""
        source = self if re.search(rf"\bclass\s+{kind}\b", self.code) else Source(self.shared(kind), self.helpers)
        if source is not self:
            source.created = self, arguments
        for match in re.finditer(rf"\bclass\s+{kind}\b[^{{;]*(\{{)", source.code):
            inside = re.compile(rf"(?<![\w.]){member}\s*(?:\{{[^{{}}]*\}}\s*)?=>?(?![=>])\s*").finditer(source.code, match.start(1), source.close(match.start(1)))
            return source.values_of([[(each.end(), source.expression_end(each.end()))] for each in inside], depth)
        return frozenset()

    def settings(self, variable, name, first, start, end):
        """All values of `variable.name` from its start information at `start` to `end`. first: the value there, or None."""
        found, always = [] if first is None else [first], first is not None
        for match in re.compile(rf"(?<![\w.]){re.escape(variable)}\.{name}\s*\+?=(?!=)\s*").finditer(self.code, start, end):
            found.append((match.end(), self.expression_end(match.end())))
            always = always or not self.depends(match.start(), start)
            self.followed_settings.add(match.start() + len(variable))
        return found if always else [None, *found]

    def added(self, variable, start, end):
        """The values that can be the first one in the argument list. None: there may be no argument."""
        found, listed = [], False
        for match in re.compile(rf"(?<![\w.]){re.escape(variable)}\.ArgumentList\.Add\(").finditer(self.code, start, end):
            span = self.strip((match.end(), self.close(match.end() - 1) - 1))
            name = re.fullmatch(r"(\w+)(?:\[(\w+)\])?", self.code[slice(*span)])
            found.append((span[0], span[0] + len(name[1])) if name else span)
            if not self.depends(match.start(), start):
                return found
            # A loop over the list itself adds its first value, and the value of an empty list says that there is none.
            loop = name and re.compile(rf"for\s*\(int\s+{name[2]}\s*=\s*0\b" if name[2] else rf"foreach\s*\([^()]*?\b{name[1]}\s+in\b")
            listed = listed or bool(loop) and not self.depends(match.start(), start, loop)
        return found if listed or not found else [None, *found]

    def start_site(self, match):
        kind = next(name for name in ("info", "typed", "start", "runner", "engine", "cli") if match[name])
        opened = match.start(kind)
        end = self.close(opened)
        arguments = self.inside(opened) if self.code[opened] == "(" else []
        none = frozenset({""})
        if kind == "engine":
            return Site((match.start(), end), frozenset({f"ReleaseEngine.{match['engine_name']}"}), none, frozenset({"repository"}))
        if kind == "cli":
            name = match["cli_name"]
            tool = "ravia" if name == "RaviaCliApp" else f"ravia {name.removesuffix('Command').lower()}"
            return Site((match.start(), end), frozenset({tool}), self.value(arguments[0], True), frozenset({"inherited"}))
        if kind == "start" and len(arguments) == 1:
            name = self.code[slice(*self.strip(arguments[0]))]
            values = self.assignments(name, match.start()) if re.fullmatch(r"\w+", name) else []
            if values and all(value and re.match(r"new\b", self.code[value[0]:]) for value in values) or "ProcessStartInfo" in name:
                return None  # The start information is a launch of its own.
        tools, lists = arguments[:1] or [None], arguments[1:2] or [None]
        directories = [None]
        if kind in ("info", "typed"):
            opening = re.compile(r"\s*\{").match(self.code, opened if self.code[opened] == "{" else end)
            if opening:
                end = self.close(opening.end() - 1)
                for a, b in self.inside(opening.end() - 1):
                    setting = re.match(r"\s*(FileName|Arguments|ArgumentList|WorkingDirectory)\s*=\s*", self.code[a:b])
                    if setting:
                        span = [(a + setting.end(), b)]
                        tools = span if setting[1] == "FileName" else tools
                        lists = span if setting[1] in ("Arguments", "ArgumentList") else lists
                        directories = span if setting[1] == "WorkingDirectory" else directories
            variable = re.search(r"(\w+)\s*=\s*\Z", self.code[:match.start()]) \
                or re.match(r"ProcessStartInfo\??\s+(\w+)", match[0])
            around = self.method_at(match.start())
            if variable and around:
                name = variable[1]
                again = re.compile(rf"(?<![\w.]){name}\s*=(?![=>])").search(self.code, end, around.end)
                last = again.start() if again else around.end
                tools = self.settings(name, "FileName", tools[0], end, last)
                lists = self.settings(name, "Arguments", lists[0], end, last)
                directories = self.settings(name, "WorkingDirectory", directories[0], end, last)
                added = self.added(name, end, last)
                if added and lists == [None]:
                    lists = added
        return Site((match.start(), end),
                    frozenset().union(*(self.value(each, False) if each else {"<unknown>"} for each in tools)),
                    frozenset().union(*(self.argument(each) for each in lists)),
                    frozenset().union(*(self.place(each) if each else {"inherited"} for each in directories)))

    def argument(self, span):
        """The first argument. One that is added in a loop over a list is the first of that list."""
        if span is None:
            return frozenset({""})
        name = self.code[slice(*self.strip(span))]
        if re.fullmatch(r"\w+", name):
            loop = re.compile(rf"\bforeach\s*\([^()]*?\b{name}\s+in\s+").findall(self.code[:span[0]])
            if loop:
                return frozenset().union(*(self.value(each, True) if each else {Param(name)} for each in self.assignments(name, span[0])))
        return self.value(span, True)

    def calls(self, method):
        """(span, arguments) of each call of a method. The arguments are None where only its name is passed on."""
        outer = self.method_at(method.start)
        for match in re.finditer(rf"(?<![\w.]){method.name}\b", self.code):
            if match.start() == method.start or outer and not outer.body <= match.start() < outer.end:
                continue
            inner = self.method_at(match.start())
            if outer is None and any(each.name == method.name and each != method and (around := self.method_at(each.start))
                                     and around.body <= match.start() < around.end for each in self.methods):
                continue  # A local function with the same name is nearer.
            opened = re.compile(r"\s*\(").match(self.code, match.end())
            if opened:
                yield (match.start(), self.close(opened.end() - 1)), self.inside(opened.end() - 1), inner
            elif not re.compile(r"\s*<").match(self.code, match.end()):
                yield match.span(), None, inner

    def substitute(self, atoms, method, arguments, resolve, first_word):
        """The atoms with the values that one call gives to the parameters."""
        found = set()
        for atom in atoms:
            if not isinstance(atom, Param):
                found.add(atom)
                continue
            index = next((i for i, (name, _) in enumerate(method.params) if name == atom.name), None)
            if index is None:
                found.add(atom)  # A parameter of the method around a local function.
                continue
            named = [(a + match.end(), b) for a, b in arguments
                     if (match := re.match(rf"\s*{atom.name}\s*:(?!:)", self.code[a:b]))]
            span = named[0] if named else arguments[index] if index < len(arguments) else None
            if span is None:
                found.add("")
            elif first_word and method.params[index][1]:
                found |= self.value(span, self.code[slice(*self.strip(span))][0] not in "\x01$@")
            else:
                found |= resolve(span)
        return frozenset(found)

    def launches(self):
        found, work, seen = [], [], set()
        self.followed, self.unresolved = [], []
        for match in STARTS.finditer(self.code):
            if site := self.start_site(match):
                work.append((site, self.method_at(match.start())))
        while work:
            site, method = work.pop()
            if (site, method) in seen:
                continue
            seen.add((site, method))
            self.followed.append(site.span)
            atoms = site.tool | site.argument | site.directory
            unresolved = {atom.name for atom in atoms if isinstance(atom, Param)}
            owner = method
            while owner and unresolved and not unresolved & {name for name, _ in owner.params}:
                owner = self.method_at(owner.start)
            if not unresolved or owner is None:
                found.append(site)
                continue
            callers = list(self.calls(owner))
            if not callers:
                found.append(site)  # Another file may call it. Its command stays unknown here.
            for span, arguments, inner in callers:
                if arguments is None:
                    work += self.delegate(span, site, owner)
                    continue
                work.append((Site(span, self.substitute(site.tool, owner, arguments, lambda s: self.value(s, False), False),
                                  self.substitute(site.argument, owner, arguments, lambda s: self.value(s, True), True),
                                  self.substitute(site.directory, owner, arguments, self.place, False)), inner))
        # A conditional value gives several commands. Each one counts.
        return sorted({Launch(f"{show(tool)} {show(argument)}".strip(), show(directory), span)
                       for span, tools, arguments, directories in found
                       for tool in tools for argument in arguments for directory in directories},
                      key=lambda item: (item.span, item.command, item.directory))

    def delegate(self, span, site, owner):
        """The launches of a helper that gets the launching method `owner` as a value, as work for `launches`."""
        inner = self.method_at(span[0])
        depth, at = 0, span[0] - 1
        while at >= 0 and depth >= 0 and not (depth == 0 and self.code[at] in ";{}="):
            depth += (self.code[at] in CLOSE) - (self.code[at] in OPEN)
            at -= 1
        called = re.search(r"(?:(\w+)\.)?(\w+)\s*\Z", self.code[:at + 1]) if depth < 0 and self.code[at + 1] == "(" else None
        if called:
            arguments = self.inside(at + 1)
            index = next(i for i, (a, b) in enumerate(arguments) if a <= span[0] < b)
            helper = Source(self.shared(called[1]), self.helpers) if called[1] else self
            for method in helper.methods:
                if method.name == called[2] and len(method.params) > index \
                        and (starts := self.through(helper, method, index, arguments, site, owner)):
                    return [(Site((called.start(), self.close(at + 1)), *each), inner) for each in starts]
        self.unresolved.append(span)
        return []

    def shared(self, name):
        return (shared_classes(SHARED) if self.helpers is None else self.helpers).get(name, "")

    def through(self, helper, method, index, arguments, site, owner):
        """(tool, argument, directory) of each call that a helper makes with the method it got. None if one is unclear."""
        name, starts = method.params[index][0], []
        for use in re.compile(rf"(?<![\w.]){name}\b(?!\s*:)").finditer(helper.code, method.body, method.end):
            opened = re.compile(r"(?:\.Invoke)?\s*\(").match(helper.code, use.end())
            if not opened or helper.method_at(use.start()) != method:
                return None
            given = helper.inside(opened.end() - 1)
            # The name of the variable with the program, so that its own folder is recognized.
            tools = [i for i, (param, _) in enumerate(owner.params) if Param(param) in site.tool and i < len(given)]
            tool = helper.code[slice(*helper.strip(given[tools[0]]))] if tools else None
            atoms = (helper.substitute(site.tool, owner, given, lambda s: helper.value(s, False), False),
                     helper.substitute(site.argument, owner, given, lambda s: helper.value(s, True), True),
                     helper.substitute(site.directory, owner, given, lambda s, tool=tool: helper.place(s, 0, tool), False))
            starts.append((self.substitute(atoms[0], method, arguments, lambda s: self.value(s, False), False),
                           self.substitute(atoms[1], method, arguments, lambda s: self.value(s, True), True),
                           self.substitute(atoms[2], method, arguments, self.place, False)))
        return starts

    def calls_to_start(self):
        """Every start, and every call of a helper that leads to one."""
        self.launches()
        return [(match.start(), self.close(match.end() - 1)) for match in STARTS.finditer(self.code)] + self.followed

    def statement(self, at):
        """The span from the end of the statement before a place to the end of its own."""
        start = max(self.code.rfind(sign, 0, at) for sign in ";{}") + 1
        end = self.code.find(";", at)
        return self.strip((start, len(self.code) if end < 0 else end))

    def hands_over(self, at):
        """Whether the literal at a place is assigned, or is an argument of a call that can use it as a tool."""
        depth = 0
        for before in range(at - 1, -1, -1):
            sign = self.code[before]
            if depth == 0 and (sign == "=" or sign in ";{}["):
                return sign == "="
            if sign == "(" and depth == 0:
                return not re.search(r"\b(?:Path\.\w+|Equals|Trait|InlineData)\s*\Z", self.code[:before])
            depth += (sign in CLOSE) - (sign in OPEN)
        return False

    def writes(self, *places):
        """Files and folders in these places that the test creates, changes or deletes by itself. Without places: all."""
        found = []
        for match in WRITES.finditer(self.code):
            arguments, call = self.inside(match.end() - 1), " ".join(match[1].split())
            if re.search(r"\bFileAccess\.Read\b(?!\s*\|)", self.code[match.end():self.close(match.end() - 1)]):
                continue
            targets = arguments[:2] if call.endswith("Move") else arguments[1:2] if call in SECOND else arguments[:1]
            if not places or any(self.place(span) & set(places) for span in targets):
                found.append((match.start(), self.close(match.end() - 1)))
        return found

    def loose_settings(self):
        """Changes of a start information that `launches` did not follow: of another method, or of its argument list."""
        return [self.statement(match.start() + 1) for match in SETTER.finditer(self.code) if match.start() not in self.followed_settings]

    def has_private_hive(self, span):
        """Whether `dotnet new` keeps its templates in a folder of the test. Otherwise it changes those of the user.
        Only the arguments count, and not a comment between them. A list that depends on something proves nothing."""
        found = []
        for literal in hidden_work.TOKEN.finditer(self.text, *span):
            if literal["text"] is None or HIVE not in literal[0]:
                continue
            listed = re.compile(r"\s*,\s*(\w+)\s*[,\]})]").match(self.code, literal.end()) if literal[0] == f'"{HIVE}"' else None
            found.append(listed or re.search(rf'{HIVE}[ =](?:\\")?\{{(\w+)\}}', literal[0]))
        if len(found) != 1 or not found[0] or re.search(r"\?(?![.\[])|\bswitch\b", self.code[slice(*span)]):
            return False
        return bool(values := self.assignments(found[0][1], span[0])) and all(each and self.place(each) == {"temp"} for each in values)


@lru_cache
def shared_classes(folder):
    """The text of each file in tests/Shared, by the classes in it."""
    return {name: text for path in sorted(folder.glob("*.cs")) for text in [path.read_text(encoding="utf-8-sig")]
            for name in re.findall(r"\bclass\s+(\w+)", text)}


def show(atom):
    return f"<{atom.name}>" if isinstance(atom, Param) else atom


def find(text, helpers=None):
    """Every launch of a test file."""
    return Source(text, helpers).launches()
