#!/usr/bin/env bash
# One route-33 memory run on a physical Android phone (plan m10c §8), without taps or system settings.
# usage: android-memory.sh SERIAL APK MODEL_SHA256 COMMIT RUN OUT_DIR
# APK: an M10 Android Release build. The app must already be installed from it.
# Writes meminfo-RUN.txt (dumpsys meminfo, back to back), gpu-RUN.txt (dumpsys gpu --gpumem, about 5 Hz),
# helmet-bench-RUN.csv (the app's own samples), logcat-RUN.txt and shot-RUN.png; then run android-memory.py.
set -euo pipefail
serial=$1; apk=$2; sha=$3; commit=$4; run=$5; out=$6
pkg=dev.raviaui.samples.m10
adb=${ADB:-$(command -v adb || echo "$HOME/Library/Android/sdk/platform-tools/adb")}
a() { "$adb" -s "$serial" "$@"; }
mkdir -p "$out"
packed=$(unzip -p "$apk" assets/SciFiHelmet-astc.glb | shasum -a 256 | cut -d' ' -f1)
[ "$packed" = "$sha" ] || { echo "APK holds model $packed, expected $sha" >&2; exit 1; }
a shell dumpsys window | grep -q 'mDreamingLockscreen=true' && { echo "phone is locked: unlock it" >&2; exit 2; }
a shell am force-stop "$pkg"
csv=/sdcard/Android/data/$pkg/files/helmet-bench-$run.csv
a shell rm -f "$csv"
start=$(a shell date +%s | tr -d '\r').000
a shell am start -W -n "$(a shell cmd package resolve-activity --brief "$pkg" | tail -1 | tr -d '\r')" \
  --es bench helmet --es run "$run" --es commit "$commit" --ei period 250 | grep -E 'TotalTime|Status'
# The app has one process; if pidof lists several, the first is measured and the rest are reported.
read -r pid others <<< "$(a shell pidof "$pkg" | tr -d '\r')" || true
[ -n "$pid" ] || { echo "app is not running" >&2; exit 1; }
[ -z "$others" ] || echo "more than one process: measuring $pid, not $others" >&2
pids=()
trap 'for p in ${pids[@]+"${pids[@]}"}; do kill "$p" 2>/dev/null || true; done' EXIT
a shell "while kill -0 $pid 2>/dev/null || [ -d /proc/$pid ]; do echo \"@@ \$(date +%s%3N)\"; dumpsys meminfo $pid; echo \"@@end \$(date +%s%3N)\"; sleep 0.3; done" > "$out/meminfo-$run.txt" 2>&1 & pids+=($!)
a shell "while [ -d /proc/$pid ]; do echo \"@@ \$(date +%s%3N)\"; dumpsys gpu --gpumem | grep -E 'Global|Proc $pid '; sleep 0.15; done" > "$out/gpu-$run.txt" 2>&1 & pids+=($!)
sleep 30
if a shell dumpsys activity activities | grep -m1 'topResumedActivity' | grep -q "$pkg"; then
  a exec-out screencap -p > "$out/shot-$run.png"
else echo "app not in the foreground: no screenshot" >&2; fi
for _ in $(seq 1 100); do
  a shell "[ -f $csv ]" && break
  a shell "[ -d /proc/$pid ]" || { echo "app exited early" >&2; break; }
  sleep 2
done
sleep 1
a logcat -d -T "$start" --pid="$pid" > "$out/logcat-$run.txt" || true
a pull "$csv" "$out/" > /dev/null
a shell am force-stop "$pkg"
head -1 "$out/helmet-bench-$run.csv"
echo "log faults: $(grep -c -i -E 'FATAL|RenderFailed|dequeueBuffer' "$out/logcat-$run.txt" || true)"
