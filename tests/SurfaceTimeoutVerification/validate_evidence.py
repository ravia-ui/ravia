"""Structural evidence checks only. Never launch, collect traces or access devices."""
import argparse
import copy
import hashlib
import json
import math
import re
from pathlib import Path

HOSTS = {p + "." + m for p in ("Mac", "iOS", "Android") for m in ("Window", "Embedded")}
SCRIPTS = {"first1": "F", "first2": "FF", "later1": "F", "later2": "FF", "later3": "FFF",
           "cached1": "C", "cached2": "CF", "cached3": "CFF"}
TRIALS = {(s, "standard") for s in SCRIPTS} | {
    ("later1", "expiry"), ("cached1", "expiry"), ("later1", "no-post"), ("cached1", "no-post"), ("later3", "no-demand"), ("cached3", "no-demand")}
SHA = re.compile("[0-9a-f]{64}")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def fingerprint(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True).encode()).hexdigest()


def bind(cell, pins):
    """Pins come from the separate run inventory. Do not accept inline expectations."""
    require("expected" not in cell and cell["run"] in pins, "missing external run inventory")
    pin = pins[cell["run"]]
    require(fingerprint(cell) == pin["record"], "record drift")
    for field in ("source", "package", "raw"):
        require(SHA.fullmatch(cell[field]) and cell[field] == pin[field], field)
    if "manifest" in cell:
        require(fingerprint(cell["manifest"]) == pin["manifest"], "manifest drift")
    require(pin["verified"] is True, "manual artifact review incomplete")


def identity(cell):
    host = cell["host"]
    require(host in HOSTS and cell["run"] and cell["exit"] == 0, "host, run or exit")
    expected = ("Ravia.Verification.Timeout.Mac" if host.startswith("Mac.") else
                "dev.raviaui.verification.timeout." + host.split(".")[1].lower())
    require(cell["identity"] == expected, "wrong application")
    require(cell["platform"] and cell["gpu"] and math.isfinite(cell["scale"]) and cell["scale"] > 0,
            "missing platform")
    require(cell["installed"] == cell["package"], "stale installation")


def validate(cell, pins):
    bind(cell, pins)
    identity(cell)
    script, trial = cell["script"], cell["trial"]
    require((script, trial) in TRIALS and type(cell["armed"]) is bool, "unknown script or trial")
    require(cell["environment"], "missing setup")
    require(cell["method"] == "diagnostic" and cell["build"] == "Debug", "observer in Release")
    require(all(cell[b]["overflow"] is False and cell[b]["wrongThread"] is False
                for b in ("hostTrace", "gpuTrace")) and cell["lost"] == 0,
            "trace loss or cross-thread write")
    freq = cell["frequency"]
    require(type(freq) is int and freq > 0 and type(cell["owner"]) is int and 1 <= cell["owner"] <= 8
            and cell["armOwner"] == cell["owner"],
            "clock or owner")
    manifest = cell["manifest"]
    require(manifest["case"] == script and manifest["armed"] is cell["armed"]
            and manifest["owner"] == cell["owner"]
            and manifest["assembly"] == "Ravia.Verification.Timeout." + cell["host"].split(".")[0], "mismatched manifest")
    copies = {"Ravia.Gpu/SurfaceSubmission.cs", "Ravia.Host/SurfaceRecoveryPump.cs",
              "Ravia.Host/FrameLoopController.SurfaceRecovery.cs"}
    require(set(manifest["inputs"]) == set(manifest["copies"]) == copies and
            set(manifest["normalized"]) == copies | {"Observer.targets", "Shared/Observer.cs"}
            and all(SHA.fullmatch(v) for group in ("inputs", "copies", "normalized")
                    for v in manifest[group].values()), "invalid manifest inventory")
    require(SHA.fullmatch(cell["raw"]) and SHA.fullmatch(cell["boundaryEvidence"]), "missing raw proof")
    # Reject omitted and extra events. Keep expiry and cooldown variants separate.
    events = cell["events"]
    require(events and all(len(e) == 6 for e in events), "malformed trace")
    epoch = events[0][3]
    require(type(epoch) is int and epoch >= 0, "invalid epoch")
    index, previous, sequence, boundary = 0, -1, 0, -1

    def take(kind, ticket=0):
        nonlocal index, previous, boundary
        require(index < len(events), f"missing {kind}")
        name, stamp, actual, generation, turn, due = events[index]
        require(type(due) is int and (due >= 0 if kind in ("auto", "probe") else due == 0),
                "missing or unexpected due tick")
        require(name == kind and type(stamp) is int and stamp >= 0 and stamp >= previous,
                f"expected {kind} in clock order")
        require(type(actual) is int and actual == ticket and type(generation) is int
                and generation == epoch, "stale ticket or attachment")
        require(type(turn) is int and turn >= 0 and turn >= boundary, "invalid boundary")
        index += 1
        previous, boundary = stamp, turn
        return stamp

    def schedule(kind, burst=False):
        nonlocal sequence
        require(index < len(events), "missing post")
        ticket = events[index][2]
        require(type(ticket) is int and ticket > sequence, "duplicate ticket")
        sequence = ticket
        take(kind, ticket)
        posted, at, due = boundary, previous, events[index-1][5]
        require(due == failed + freq if burst else due <= at, "wrong post deadline")
        if burst:
            require(take("coalesced") - failed < freq, "late burst or delayed posting")
        consumed = take("consume", ticket)
        require(boundary > posted and consumed > at and consumed >= due, "same-turn delivery")
        return consumed

    if not script.startswith("first"):
        take("start")
        take("full")
        take("commit")
    take("arm")
    start = take("start")
    if not cell["armed"]:
        take("cached" if script.startswith("cached") else "full")
    else:
        faults = SCRIPTS[script]
        take(faults[0])
        take("isolated")
        if trial != "no-post":
            schedule("auto")
        if trial in ("expiry", "no-post"):
            require((take("expired") - start)*1000 >= 1250*freq, "premature expiry")
        else:
            retry = take("F" if len(faults) > 1 else "full")
            require((retry - start)*1000 < 1250*freq, "late automatic admission")
        if len(faults) > 1 or trial in ("expiry", "no-post"):
            parked = take("park")
            require(take("wake") - parked >= 2*freq, "missing parked quiet interval")
            schedule("probe")
            if len(faults) == 3:
                take("F")
                failed = take("park")
                if trial == "no-demand":
                    require(take("wake") - failed >= 2*freq, "spontaneous cooldown wake")
                    schedule("probe")
                else:
                    require(take("wake") - failed < freq, "missing cooldown input")
                    require(schedule("probe", burst=True) - failed >= freq, "early probe")
            take("full")
    take("commit")
    require(index == len(events), "extra event after commit")


def matrix(cells, pins):
    pairs, runs, raw = {}, set(), set()
    for cell in cells:
        validate(cell, pins)
        key = cell["host"], cell["script"], cell["trial"]
        pair = pairs.setdefault(key, {})
        require(cell["armed"] not in pair and cell["run"] not in runs and cell["raw"] not in raw,
                "duplicate trial or trace")
        runs.add(cell["run"])
        raw.add(cell["raw"])
        pair[cell["armed"]] = cell
    require(set(pairs) == {(h, s, t) for h in HOSTS for s, t in TRIALS}, "incomplete matrix")
    for pair in pairs.values():
        require(set(pair) == {False, True}, "missing matched control")
        a, b = pair[False], pair[True]
        require(all(a[k] == b[k] for k in ("source", "identity", "owner", "gpu", "platform",
                                          "scale", "frequency", "environment")), "unmatched setup")
        require(a["package"] != b["package"], "identical packages")
        left, right = a["manifest"], b["manifest"]
        gpu = "Ravia.Gpu/SurfaceSubmission.cs"
        require(left["normalized"] == right["normalized"] and left["inputs"] == right["inputs"]
                and left["copies"].keys() == right["copies"].keys()
                and {p for p in left["copies"] if left["copies"][p] != right["copies"][p]} == {gpu},
                "unmatched observer copies")


def acceptance(rows, pins):
    # Independent evidence references only. Never infer live checks from normalized diagnostics.
    required = set()
    for host in HOSTS:
        targets = ["physical"]
        if host.startswith("iOS."):
            targets.append("simulator")
        if host.startswith("Android."):
            targets.append("emulator")
        for target in targets:
            for script in SCRIPTS:
                required.add((host, target, "debugger", script))
            required.add((host, target, "clean", "control"))
            required.add((host, target, "clean", "release"))
    seen, runs = set(), set()
    for row in rows:
        require(row.get("method") in ("clean", "debugger"), "diagnostic is not live proof")
        key = row["host"], row["target"], row["method"], row["script"]
        require(key in required and key not in seen, "unexpected or repeated live cell")
        seen.add(key)
        require(row["run"] not in runs, "reused run")
        runs.add(row["run"])
        require(row["status"] == "pass", f"{key} remains {row['status']}")
        bind(row, pins)
        identity(row)
        clean = row["method"] == "clean"
        require(row["build"] == ("Release" if row["script"] == "release" else "Debug") and row["observer"] is False
                and row["injection"] is (not clean), "wrong live build")
        checks = {"lifecycle", "input", "native", "editor", "idle", "cleanup", "packageScan"}
        if not clean:
            checks.update(("literalArm", "driver", "accessibility", "hardware", "isolation", "recovery"))
            if row["script"].endswith("3"):
                checks.update(("noDemand", "burst"))
                require(row["evidence"].get("noDemand") != row["evidence"].get("burst"),
                        "cooldown trials require separate evidence")
        if clean or row["script"].startswith("cached"):
            checks.update(("viewport", "cachedPath"))
        if row["host"] == "Android.Window":
            checks.add("back")
        require(all(SHA.fullmatch(row["evidence"].get(k, "")) for k in checks), "missing live proof")
    require(seen == required, "missing live cells")


def startup(records):
    """Check order and provenance only. Smoke exit status uses unrounded thresholds."""
    expected = [(pair, arm, phase) for pair, order in enumerate(("AB", "BA", "BA", "AB"), 1)
                for arm in order for phase in ("first", "repeat")]
    require(len(records) == len(expected), "incomplete startup series")
    images, processes = {}, set()
    for entry, (pair, arm, phase) in zip(records, expected, strict=True):
        require((entry["pair"], entry["arm"], entry["phase"]) == (pair, arm, phase),
                "order change or warm substitution")
        require(entry["quiet"] is True and entry["exit"] == 0 and entry["metal"] is True,
                "contaminated run or missed smoke gate")
        require(entry["process"] and entry["process"] not in processes, "reused launch")
        processes.add(entry["process"])
        sha = entry["binary"]
        require(SHA.fullmatch(sha) and sha == images.setdefault(arm, sha), "changed image")
        require(entry["sourceVerified"] is True and entry["clean"] is True, "tainted source")
    require(images["A"] != images["B"], "same executable in both arms")


def synthetic_cell(host, script, trial, armed):
    """Build normalized synthetic tuples without creating files or calling a host."""
    run = f"{host}-{script}-{trial}-{armed}"
    trace = []
    time, turn, sequence = 0, 0, 0

    def add(kind, delay=1, ticket=0):
        nonlocal time
        time += delay
        trace.append([kind, time, ticket, 1, turn, time if kind in ("auto", "probe") else 0])

    def schedule(kind, delay=10, burst=False):
        nonlocal turn, sequence
        sequence += 1
        add(kind, ticket=sequence)
        if burst:
            trace[-1][5] = trace[-3][1] + 1000
            add("coalesced")
        turn += 1
        add("consume", delay, sequence)

    cached = script.startswith("cached")
    if not script.startswith("first"):
        add("start")
        add("full")
        add("commit")
        turn += 1
    add("arm")
    add("start")
    if not armed:
        add("cached" if cached else "full")
    else:
        add(SCRIPTS[script][0])
        add("isolated")
        if trial != "no-post":
            schedule("auto")
        count = len(SCRIPTS[script])
        if trial in ("expiry", "no-post"):
            add("expired", 1250)
        elif count > 1:
            add("F")
        if count > 1 or trial in ("expiry", "no-post"):
            add("park")
            add("wake", 2000)
            schedule("probe")
            if count == 3:
                add("F")
                add("park")
                if trial == "no-demand":
                    add("wake", 2000)
                    schedule("probe")
                else:
                    add("wake", 30)
                    schedule("probe", 1000, True)
        add("full")
    add("commit")
    platform = host.split(".")[0]
    app = ("Ravia.Verification.Timeout.Mac" if platform == "Mac" else
           "dev.raviaui.verification.timeout." + host.split(".")[1].lower())
    copies = {p: fingerprint(p) for p in ("Ravia.Gpu/SurfaceSubmission.cs",
              "Ravia.Host/SurfaceRecoveryPump.cs", "Ravia.Host/FrameLoopController.SurfaceRecovery.cs")}
    normalized = dict(copies, **{"Observer.targets": fingerprint(1), "Shared/Observer.cs": fingerprint(2)})
    normalized["Ravia.Gpu/SurfaceSubmission.cs"] = fingerprint(script)
    generated = dict(copies, **{"Ravia.Gpu/SurfaceSubmission.cs": fingerprint([script, armed])})
    manifest = dict(case=script, armed=armed, owner=1, inputs=copies, copies=generated,
                    normalized=normalized, assembly="Ravia.Verification.Timeout." + platform)
    return dict(host=host, script=script, trial=trial, armed=armed, run=run, build="Debug",
                platform="synthetic", gpu="synthetic", scale=1, environment="synthetic",
                identity=app, method="diagnostic", exit=0, source=fingerprint("source"),
                package=fingerprint(run), installed=fingerprint(run), frequency=1000, manifest=manifest,
                hostTrace=dict(overflow=False, wrongThread=False), gpuTrace=dict(overflow=False, wrongThread=False),
                lost=0, owner=1, armOwner=1, raw=fingerprint([run, trace]),
                boundaryEvidence=fingerprint(turn), events=trace)


def synthetic_pins(rows):
    return {r["run"]: dict(record=fingerprint(r), manifest=fingerprint(r.get("manifest")),
                            source=r["source"], package=r["package"], raw=r["raw"], verified=True)
            for r in rows}


def raw_export(report):
    """Validate a post-trial export only. Admission and driver evidence remain independent."""
    names = {
        "host": {"registered", "cancel", "post", "consume", "entry", "expired", "auto", "probe",
                 "ordinary", "result", "timeout", "isolated", "commit", "wake", "request-auto",
                 "decision", "probe-due"},
        "gpu": {"registered", "unbind", "arm-request", "unbound", "bind", "intervening-attempt",
                "armed", "cached-attempt", "full-attempt", "native-result", "inject-Cached", "inject-Full"},
    }
    require(type(report) is dict and report.keys() == {"stamp", "host", "gpu"}, "raw keys")
    require(type(report["stamp"]) is int and 0 < report["stamp"] < 2**63, "cutoff")
    for source, events in names.items():
        trace = report[source]
        require(type(trace) is dict and trace.keys() == {"frequency", "count", "wrongThread", "overflow",
                                                        "entries"}, "trace keys")
        require(trace["overflow"] is False and trace["wrongThread"] is False, "lost events or wrong thread")
        require(type(trace["frequency"]) is int and 0 < trace["frequency"] < 2**63, "frequency")
        require(type(trace["entries"]) is list and type(trace["count"]) is int and
                0 < trace["count"] == len(trace["entries"]) <= 4096, "entry count")
        previous = 0
        for row in trace["entries"]:
            require(type(row) is list and len(row) == 6 and type(row[3]) is str and row[3] in events, "event")
            require(all(type(row[i]) is int and -2**63 <= row[i] < 2**63 for i in (0, 1, 2, 4, 5)), "integer")
            # Binding.Cancel also runs before the first surface and between detached attachments.
            unassigned = source == "gpu" and row[3] == "unbind" and row[0] == 0 and 0 < row[4] < 2**31
            require(unassigned or 0 < row[0] < 2**31, "owner")
            require(row[1] >= 0 and previous <= row[2] <= report["stamp"], "order")
            previous = row[2]
    require(report["host"]["frequency"] == report["gpu"]["frequency"], "clock mismatch")


def self_check():
    rejected = 0

    def reject(fn, *args):
        nonlocal rejected
        try:
            fn(*args)
        except ValueError:
            rejected += 1
            return
        raise AssertionError(f"invalid {fn.__name__} input accepted")

    trace = dict(frequency=1000, overflow=False, wrongThread=False, count=1,
                 entries=[[1, 0, 1, "registered", 0, 0]])
    raw = dict(stamp=2, host=trace, gpu=trace)
    raw_export(raw)
    empty_binding = [0, 0, 1, "unbind", 1, 0]
    initial = [empty_binding, [1, 0, 1, "registered", 0, 0], [1, 1, 2, "bind", 1, 0]]
    raw_export({**raw, "gpu": dict(trace, count=3, entries=initial)})
    reject(raw_export, {**raw, "gpu": dict(trace, entries=[[0, 0, 1, "unbind", 0, 0]])})
    reject(raw_export, {**raw, "gpu": dict(trace, entries=[[0, 0, 1, "bind", 1, 0]])})
    reject(raw_export, {**raw, "host": dict(trace, entries=[[0, 0, 1, "registered", 0, 0]])})
    reject(raw_export, {"host": trace})
    for source in ("host", "gpu"):
        for edit in (dict(overflow=True), dict(wrongThread=True), dict(count=2), dict(frequency=999),
                     dict(entries=[[1, 0, 3, "registered", 0, 0]]), dict(count=0, entries=[]),
                     dict(entries=[[1, 0, 1, "unexpected", 0, 0]]), dict(extra=1),
                     dict(entries=trace["entries"] * 4097, count=4097)):
            reject(raw_export, {**raw, source: {**trace, **edit}})

    cells = [synthetic_cell(h, s, t, a) for h in sorted(HOSTS) for s, t in sorted(TRIALS)
             for a in (False, True)]
    pins = synthetic_pins(cells)
    matrix(cells, pins)
    reject(matrix, cells[:-1], pins)
    reject(matrix, cells+[cells[0]], pins)
    for field in ("gpu", "platform", "environment"):
        modified = cells[:-1]+[dict(cells[-1], **{field: "different"})]
        reject(matrix, modified, synthetic_pins(modified))
    modified = copy.deepcopy(cells)
    modified[-1]["manifest"]["normalized"]["Observer.targets"] = fingerprint("drift")
    reject(matrix, modified, synthetic_pins(modified))
    cell = synthetic_cell("Mac.Window", "cached2", "standard", True)
    for change in ({"identity": ""}, {"build": "Release"}, {"installed": "b"*64}, {"exit": 1},
                   {"hostTrace": dict(overflow=True)}, {"gpuTrace": dict(overflow=False, wrongThread=True)},
                   {"hostTrace": dict(overflow=False, wrongThread=True)}, {"armOwner": 2}, {"lost": 1}, {"script": "later2"},
                   {"boundaryEvidence": ""}, {"events": cell["events"][:-1]}):
        bad = dict(cell, **change)
        reject(validate, bad, synthetic_pins([bad]))
    for change in ({"package": "b"*64, "installed": "b"*64}, {"source": "b"*64},
                   {"expected": {}}, {"raw": "a"*64}):
        reject(validate, dict(cell, **change), synthetic_pins([cell]))
    for name in ("arm", "isolated", "park", "wake", "consume", "probe"):
        bad = copy.deepcopy(cell)
        bad["events"] = [e for e in bad["events"] if e[0] != name]
        reject(validate, bad, synthetic_pins([bad]))
    for name, field, value in (("consume", 2, 99), ("consume", 3, 5), ("consume", 0, "cancel"),
                               ("probe", 2, 1), ("probe", 0, "auto"), ("F", 0, "full"),
                               ("F", 0, "commit"), ("consume", 4, 1), ("wake", 1, 25)):
        bad = copy.deepcopy(cell)
        next(e for e in bad["events"] if e[0] == name)[field] = value
        reject(validate, bad, synthetic_pins([bad]))
    for elapsed in (1249, 1250, 1251):
        bad = copy.deepcopy(cell)
        offset = bad["events"][4][1] + elapsed - bad["events"][9][1]
        for e in bad["events"][9:]:
            e[1] += offset
            if e[5]: e[5] += offset
        if elapsed == 1249:
            validate(bad, synthetic_pins([bad]))
        else:
            reject(validate, bad, synthetic_pins([bad]))
    for trial in ("standard", "no-demand"):
        bad = synthetic_cell("Mac.Window", "cached3", trial, True)
        if trial == "standard":
            for event in bad["events"][-3:]:
                event[1] -= 990
        else:
            bad["events"][-5][1] -= 1
        reject(validate, bad, synthetic_pins([bad]))
    bad = synthetic_cell("Mac.Window", "later3", "standard", True)
    bad["events"][-5][5] -= 1
    reject(validate, bad, synthetic_pins([bad]))
    bad = synthetic_cell("Mac.Window", "later1", "no-post", True)
    bad["events"][7][1] = bad["events"][4][1] + 1249
    reject(validate, bad, synthetic_pins([bad]))
    bad = copy.deepcopy(cell)
    bad["events"].append(["arm", 10000, 0, 1, 4, 0])
    reject(validate, bad, synthetic_pins([bad]))
    swapped = copy.deepcopy(cells)
    other = next(r for r in swapped if r["script"] != swapped[0]["script"] and not r["armed"])
    swapped[0]["manifest"], other["manifest"] = other["manifest"], swapped[0]["manifest"]

    reject(matrix, swapped, synthetic_pins(swapped))
    live = []
    for host in sorted(HOSTS):
        for target in (["physical"] if host.startswith("Mac.") else
                       ["physical", "emulator" if host.startswith("Android.") else "simulator"]):
            for script in (*SCRIPTS, "control", "release"):
                clean = script in ("release", "control")
                key = f"{host}-{target}-{script}"
                sample = synthetic_cell(host, "first1", "standard", False)
                fields = ("identity", "host", "platform", "gpu", "scale", "source", "installed", "package")
                row = {field: sample[field] for field in fields}
                checks = ("lifecycle input native editor idle cleanup packageScan literalArm driver "
                          "accessibility hardware isolation back recovery burst noDemand viewport cachedPath").split()
                row.update(run=key, target=target, script=script, observer=False, status="pass",
                           method="clean" if clean else "debugger", build="Release" if script == "release" else "Debug",
                           injection=not clean, exit=0, raw=fingerprint(key),
                           evidence={k: fingerprint([key, k]) for k in checks})
                live.append(row)
    acceptance(live, synthetic_pins(live))
    for change in ({"status": "blocked"}, {"evidence": {}}, {"observer": True}):
        rows = [dict(live[0], **change)] + live[1:]
        reject(acceptance, rows, synthetic_pins(rows))
    for script, proof in (("release", "viewport"), ("release", "cachedPath"), ("control", "cachedPath"),
                          ("cached3", "noDemand"), ("later3", "burst"), ("first1", "recovery")):
        bad_rows = copy.deepcopy(live)
        del next(r for r in bad_rows if r["script"] == script)["evidence"][proof]
        reject(acceptance, bad_rows, synthetic_pins(bad_rows))
    reject(acceptance, [r for r in live if r["script"] != "control"], synthetic_pins(live))
    reject(acceptance, live[:-1], synthetic_pins(live))
    reject(acceptance, [], {})
    reject(acceptance, cells, pins)
    # A probe exactly one second from admission can still be early from failure completion.
    bad = synthetic_cell("Mac.Window", "later3", "standard", True)
    bad["events"][-3][1] = bad["events"][-8][1] + 1000
    reject(validate, bad, synthetic_pins([bad]))
    bad = synthetic_cell("Mac.Window", "later1", "expiry", True)
    bad["events"][9][1] = bad["events"][4][1] + 1249
    reject(validate, bad, synthetic_pins([bad]))
    bad = synthetic_cell("Mac.Window", "first1", "standard", True)
    bad["events"][5][1] = bad["events"][4][1]
    reject(validate, bad, synthetic_pins([bad]))
    launches = [dict(pair=i, arm=a, phase=p, quiet=True, exit=0, metal=True, process=f"{i}-{a}-{p}",
                     binary=a.lower()*64, sourceVerified=True, clean=True)
                for i, order in enumerate(("AB", "BA", "BA", "AB"), 1)
                for a in order for p in ("first", "repeat")]
    startup(launches)
    for change in ({"phase": "repeat"}, {"exit": 1}, {"quiet": False}, {"sourceVerified": False}):
        try:
            startup([dict(launches[0], **change)] + launches[1:])
        except ValueError:
            continue
        raise AssertionError(change)
    print(f"{len(cells)} diagnostic and {len(live)} live-schema synthetic cells, one synthetic startup series and {rejected+4} negative cases")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--self-check", action="store_true")
    mode.add_argument("--raw-export", action="store_true")
    mode.add_argument("--startup", action="store_true")
    mode.add_argument("--acceptance", action="store_true")
    parser.add_argument("--pins", type=Path)
    parser.add_argument("report", nargs="?", type=Path)
    args = parser.parse_args()
    if args.self_check:
        self_check()
    elif args.report and args.raw_export:
        require(args.report.stat().st_size <= 2_000_000, "oversize raw export")
        raw_export(json.loads(args.report.read_text()))
    elif args.report and args.startup:
        startup(json.loads(args.report.read_text()))
    elif args.report and args.pins and args.report.resolve() != args.pins.resolve():
        check = acceptance if args.acceptance else matrix
        check(json.loads(args.report.read_text()), json.loads(args.pins.read_text()))
    else:
        parser.error("provide a JSON matrix and separate --pins, --startup report or --self-check")
    print("Validated structural checks only")
