"""Per-phase maxima of one android-memory.sh run. usage: python3 -I android-memory.py OUT_DIR RUN"""
import re
import sys

out, run = sys.argv[1], sys.argv[2]
MIB = 1048576.0
lines = open(f"{out}/helmet-bench-{run}.csv").read().splitlines()
start = int(re.search(r"startUnixMs=(\d+)", lines[0]).group(1))
names = lines[1].split(",")
rows = [dict(zip(names, l.split(","))) for l in lines[2:]]
marks = [(float(r["seconds"]), r["phase"]) for r in rows]


def phase(ms):
    t, found = (ms - start) / 1000.0, "launch"
    for s, p in marks:
        if s > t:
            break
        found = p
    return t, found


def blocks(name):
    stamp, body = None, []
    for l in open(f"{out}/{name}-{run}.txt", errors="replace"):
        if l.startswith("@@ "):
            if stamp:
                yield stamp, end, "".join(body)
            stamp, end, body = int(l[3:]), None, []
        elif l.startswith("@@end "):
            end = int(l[6:])
        else:
            body.append(l)
    if stamp:
        yield stamp, end, "".join(body)


gpu = []
for ms, _, text in blocks("gpu"):
    m = re.search(r"Proc \d+ total: (\d+)", text)
    if m:
        gpu.append((*phase(ms), int(m.group(1)) / MIB))

mem = []
for ms, end, text in blocks("meminfo"):
    def kb(label):
        m = re.search(rf"^\s*{label}\s+(\d+)", text, re.M)
        return int(m.group(1)) / 1024 if m else 0.0
    m = re.search(r"TOTAL PSS:\s+(\d+).*?TOTAL SWAP PSS:\s+(\d+)", text)
    if not m or end is None:
        continue
    t, p = phase((ms + end) / 2)
    d = dict(total=int(m.group(1)) / 1024, swap=int(m.group(2)) / 1024, GL=kb("GL mtrack"), EGL=kb("EGL mtrack"),
             gfxdev=kb("Gfx dev"), native=kb("Native Heap"), so=kb(r"\.so mmap"), unknown=kb("Unknown"), took=(end - ms) / 1000)
    # the detail table's PSS column already contains swap, as TOTAL PSS does
    d["other"] = d["total"] - sum(d[k] for k in ("GL", "EGL", "gfxdev", "native", "so", "unknown"))
    mem.append((t, p, d))

if not gpu:
    print("GPU memory: unavailable (dumpsys gpu reported no total for the process); the figures that need it are left out\n")
order = ["launch"] + [p for i, (_, p) in enumerate(marks) if i == 0 or marks[i - 1][1] != p]
keys = ["total", "swap", "GL", "EGL", "gfxdev", "native", "so", "unknown", "other"]
print(f"{'phase':9} n   " + " ".join(f"{k:>7}" for k in keys) + "  gpumemMax  appPssMax  (row of the phase's largest TOTAL)")
for p in order:
    these = [d for _, q, d in mem if q == p]
    g = max((v for _, q, v in gpu if q == p), default=None)
    g = f"{g:9.1f}" if g is not None else f"{'n/a':>9}"
    a = max((int(r["footprint"]) / MIB for r in rows if r["phase"] == p), default=0)
    if these:
        top = max(these, key=lambda d: d["total"])
        print(f"{p:9} {len(these):3} " + " ".join(f"{top[k]:7.1f}" for k in keys) + f" {g} {a:9.1f}")
    else:
        print(f"{p:9}   0 {'':71} {g} {a:9.1f}")
print(f"\nmax sampled TOTAL PSS {max(d['total'] for _, _, d in mem):.1f} MiB; dump time max {max(d['took'] for _, _, d in mem):.2f} s; samples {len(mem)}")

# Overlap: GL + EGL mtrack equal to the driver's per-process figure, and TOTAL PSS equal to app PSS + both, means nothing is excluded.
pairs = [(t, d, min(gpu, key=lambda x: abs(x[0] - t))) for t, p, d in mem if p in ("warm", "pause")] if gpu else []
if pairs:
    print("steady: GL + EGL mtrack - gpumem = " + ", ".join(f"{d['GL'] + d['EGL'] - g[2]:+.1f}" for _, d, g in pairs[::8]))
    def app(t):
        return int(min(rows, key=lambda r: abs(float(r["seconds"]) - t))["footprint"]) / MIB
    print("steady: TOTAL - app PSS - GL - EGL = " + ", ".join(f"{d['total'] - app(t) - d['GL'] - d['EGL']:+.1f}" for t, d, _ in pairs[::8]))

# Between dumps: the app's 250 ms PSS plus the 5 Hz driver counter (which holds both GL and EGL mtrack).
best = (0, 0, "")
for r in rows if gpu else []:
    t = float(r["seconds"])
    g = min(gpu, key=lambda x: abs(x[0] - t))
    if abs(g[0] - t) < 0.6:
        best = max(best, (int(r["footprint"]) / MIB + g[2], t, r["phase"]))
print("fast estimate (app PSS + gpumem): " + (f"max {best[0]:.1f} MiB at {best[1]:.1f} s in {best[2]}" if best[2] else "unavailable"))
print(f"VmHWM (RSS, includes shared pages): {max(int(r['peak']) for r in rows) / MIB:.1f} MiB")
