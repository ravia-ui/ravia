"""Create hash-pinned Debug copies in a new fixture obj directory only."""
import argparse
import difflib
import hashlib
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent
SRC = HERE.parents[1] / "src"
PINS = {
    "Ravia.Gpu/SurfaceSubmission.cs": "c670bf72cd8144809385fb9ef8d028e06d673144877379edf356d84ce400ffc5",
    "Ravia.Host/FrameLoopController.SurfaceRecovery.cs": "f6448b5d7f87969f69e1d909bdeccea22a6001681fdc541075c0a44b4a4791cc",
    "Ravia.Host/SurfaceRecoveryPump.cs": "42adce270aad79306d37504f3283c72a29c231fe28b28facbb02ce54e797c6ce",
}
CASES = ("first1", "first2", "later1", "later2", "later3", "cached1", "cached2", "cached3")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def replace(source, anchor, replacement):
    if source.count(anchor) != 1:
        raise ValueError(f"anchor drift: {anchor}")
    return source.replace(anchor, replacement)


def gpu(source):
    source = replace(source, "    // Arm per live", """    internal int TraceId { get; } = TimeoutObserver.Register();
    internal bool TraceArmed;
    internal int TracePump;
    internal long TraceEpoch;
    // Arm per live""")
    for path in ("Full", "Cached"):
        before = f"            if (owner.Inject{path}Timeouts > 0)"
        source = replace(source, before, "            TimeoutObserver.Before(owner, "
                         + str(path == "Cached").lower() + ");\n" + before)
        decrement = f"                owner.Inject{path}Timeouts--;"
        event = f'\n                TimeoutObserver.Write(owner.TraceId, owner.TraceEpoch, "inject-{path}", owner.TracePump);'
        if path == "Cached":
            event += "\n                owner.InjectFullTimeouts = Scenario.Follow;"
        source = replace(source, decrement, decrement + event)
    for name in ("SurfaceRenderFrame", "SurfaceRedrawCached"):
        line = next(s for s in source.splitlines() if f"NativeMethods.{name}(" in s)
        source = replace(source, line, line + "\n            TimeoutObserver.Result(owner.TraceId, status);")
    return source


def pump(source):
    for anchor, extra in [
        ("    private long _epoch;", """
    internal int TraceId { get; } = TimeoutObserver.Register();
    internal Gpu.TimeoutObserver.Binding Binding { get; }
    internal SurfaceRecoveryPump() => Binding = new(TraceId);
    internal void Trace(string kind, long ticket = 0, long detail = 0) =>
        TimeoutObserver.Write(TraceId, _epoch, kind, ticket, detail);"""),
        ("        _epoch++;", '\n        Trace("cancel", Ticket); Binding.Cancel();'),
        ("        Ticket = ++_sequence;", '\n        Trace("post", Ticket, due);'),
        ("            Clock.GetTimestamp() < Due) return false;", '\n        Trace("consume", ticket);')
    ]:
        if "_epoch++" in anchor:
            source = replace(source, anchor, extra.strip("\n") + "\n" + anchor)
        else:
            source = replace(source, anchor, anchor + extra)
    return source


def controller(source):
    source = replace(source, "        _stepping = true;", """        _stepping = true;
        var previousBinding = Gpu.TimeoutObserver.Active;
        Gpu.TimeoutObserver.Active = Recovery.Binding;""")
    source = replace(source, "            _stepping = false;", """            Gpu.TimeoutObserver.Active = previousBinding;
            _stepping = false;""")
    for anchor, extra in [
        ("    private FrameStepResult Step(long ticket)\n    {", 'Recovery.Trace("entry", ticket);'),
        ("            ParkReason = SurfaceParkReason.Expired;", 'Recovery.Trace("expired", ticket);'),
        ("        if (!retry) _start = Recovery.Clock.GetTimestamp();",
         'Recovery.Trace(retry ? "auto" : _probe ? "probe" : "ordinary", ticket, _start);'),
        ("            FrameStepResult result = StepCore();", 'Recovery.Trace("result", ticket, (int)result.Kind);'),
        ("            LastTimeoutTicks = Recovery.Clock.GetTimestamp() - _start;",
         'Recovery.Trace("timeout", SurfaceTimeoutCount, LastTimeoutTicks);'),
        ("        _isolated = true;", 'Recovery.Trace("isolated");'),
        ("    internal bool RequestSurfaceProbe()\n    {", 'Recovery.Trace("wake");'),
        ("            _automatic = true;", 'Recovery.Trace("request-auto");'),
    ]:
        source = replace(source, anchor, anchor + "\n        " + extra)
    anchor = "        return true;\n    }\n\n    private bool AbortPlacement()"
    source = replace(source, anchor, '        Recovery.Trace("commit");\n' + anchor)
    anchor = "        return expired ? default : new(FrameStepKind.SurfaceTimeout, default);\n    }"
    return replace(source, anchor, '        Recovery.Trace("decision", Recovery.Ticket, (int)ParkReason); Recovery.Trace("probe-due", Recovery.Ticket, _probeDue);\n' + anchor)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("platform", choices=("Mac", "iOS", "Android"))
    parser.add_argument("case", nargs="?", choices=CASES)
    parser.add_argument("--configuration", choices=("Debug",), required=True)
    parser.add_argument("--verify", type=Path, help="recompute an existing observer directory")
    parser.add_argument("--armed", action="store_true")
    parser.add_argument("--owner", type=int, default=1)
    args = parser.parse_args()
    if args.verify:
        selected = json.loads((args.verify / "manifest.json").read_text())
        args.armed = selected["armed"]
        args.owner = selected["owner"]
        args.case = selected["case"]
        if args.case not in CASES or type(args.armed) is not bool:
            parser.error("invalid scenario manifest")
    if not args.case:
        parser.error("a case is required for generation")
    if not 1 <= args.owner <= 8:
        parser.error("select an owner in [1,8]")
    name = args.case + ("-armed" if args.armed else "-control") + str(args.owner)
    dest = HERE / args.platform / "obj" / "Verification" / name
    if not dest.resolve().is_relative_to(HERE / args.platform / "obj"):
        raise ValueError("non-local obj")
    assembly = "Ravia.Verification.Timeout." + args.platform
    friend = f'[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("{assembly}")]\n'
    cached = args.case.startswith("cached")
    count = int(args.case[-1]) if args.armed else 0
    values = f"""internal static class Scenario
{{
    internal static readonly int Owner = {args.owner};
    internal static readonly bool Initial = {str(args.case.startswith("first")).lower()};
    internal static readonly bool Cached = {str(cached).lower()};
    internal static readonly int Count = {min(count, 1) if cached else count};
    internal static readonly int Follow = {max(count-1, 0) if cached else 0};
}}
"""
    changes = []
    output = {}
    manifest = {"assembly": assembly, "inputs": PINS, "case": args.case, "armed": args.armed,
                "owner": args.owner, "normalized": {}, "copies": {}}
    for path, transform in zip(PINS, (gpu, controller, pump), strict=True):
        raw = (SRC / path).read_bytes()
        if digest(raw) != PINS[path]:
            raise ValueError(f"source mismatch: {path}")
        original = raw.decode()
        new = transform(original)
        if transform != pump:
            new = replace(new, "namespace Ravia.", friend + "namespace Ravia.")
        if transform == gpu:
            new += "\n" + values
        normalized = "\n".join(line for line in new.splitlines()
                               if not line.startswith(("    internal static readonly int Count =",
                                                       "    internal static readonly int Follow =")))
        manifest["normalized"][path] = digest(normalized.encode())
        manifest["copies"][path] = digest(new.encode())
        output[Path(path).name] = new
        changes.extend(difflib.unified_diff(original.splitlines(True), new.splitlines(True), path, path))
    for file in ("Shared/Observer.cs", "Observer.targets"):
        manifest["normalized"][file] = digest((HERE / file).read_bytes())
    if args.verify:
        if args.verify.resolve() != dest.resolve() or selected != manifest:
            parser.error("observer provenance mismatch")
        output["observer.diff"] = "".join(changes)
        for file, text in output.items():
            if (dest / file).read_bytes() != text.encode():
                parser.error(f"unexpected observer delta in {file}")
        return
    dest.mkdir(parents=True, exist_ok=False)
    for file, text in output.items():
        (dest / file).write_text(text)
    (dest / "manifest.json").write_text(json.dumps(manifest, indent=2))
    (dest / "observer.diff").write_text("".join(changes))
    print(dest)


if __name__ == "__main__":
    main()
