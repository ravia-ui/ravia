#!/usr/bin/env bash
# Fast, hardware-accelerated Android Emulator launcher and AVD helper for Ravia UI.
# Keeps agents and developers from accidentally falling back to slow defaults
# (software GPU rendering, low RAM/vCPUs, Play Store bloat, or cold boots).

set -euo pipefail

CMD="${1:-start}"
LOG_FILE="${ANDROID_EMU_LOG:-/tmp/ravia-android-emu.log}"
DEFAULT_FAST_AVD="Ravia_Fast_API35"

die() {
  echo "error: $*" >&2
  exit 1
}

find_sdk_root() {
  if [ -n "${ANDROID_SDK_ROOT:-}" ] && [ -d "${ANDROID_SDK_ROOT}" ]; then
    printf '%s\n' "${ANDROID_SDK_ROOT}"
  elif [ -n "${ANDROID_HOME:-}" ] && [ -d "${ANDROID_HOME}" ]; then
    printf '%s\n' "${ANDROID_HOME}"
  elif [ -d "${HOME}/Library/Android/sdk" ]; then
    printf '%s\n' "${HOME}/Library/Android/sdk"
  elif [ -d "${HOME}/Android/Sdk" ]; then
    printf '%s\n' "${HOME}/Android/Sdk"
  else
    die "Android SDK not found. Set ANDROID_SDK_ROOT or ANDROID_HOME."
  fi
}

find_tool() {
  local name="$1"
  local rel="$2"
  if command -v "$name" >/dev/null 2>&1; then
    command -v "$name"
  elif [ -x "${SDK_ROOT}/${rel}" ]; then
    printf '%s\n' "${SDK_ROOT}/${rel}"
  else
    die "Could not find ${name} (checked PATH and ${SDK_ROOT}/${rel})."
  fi
}

ensure_java_home() {
  if [ -n "${JAVA_HOME:-}" ] && [ -x "${JAVA_HOME}/bin/java" ]; then
    return 0
  fi
  local candidate
  for candidate in \
    "/Applications/Android Studio.app/Contents/jbr/Contents/Home" \
    "/Applications/Rider.app/Contents/jbr/Contents/Home"; do
    if [ -x "${candidate}/bin/java" ]; then
      export JAVA_HOME="$candidate"
      export PATH="${JAVA_HOME}/bin:${PATH}"
      return 0
    fi
  done
  if [ -x "/usr/libexec/java_home" ]; then
    candidate="$(/usr/libexec/java_home 2>/dev/null || true)"
    if [ -n "$candidate" ] && [ -x "${candidate}/bin/java" ]; then
      export JAVA_HOME="$candidate"
      export PATH="${JAVA_HOME}/bin:${PATH}"
      return 0
    fi
  fi
}

avd_home_dir() {
  if [ -n "${ANDROID_AVD_HOME:-}" ]; then
    printf '%s\n' "${ANDROID_AVD_HOME}"
  else
    printf '%s\n' "${HOME}/.android/avd"
  fi
}

ini_get() {
  local file="$1"
  local key="$2"
  if [ ! -f "$file" ]; then
    return 0
  fi
  awk -v k="$key" '
    {
      pos = index($0, "=")
      if (pos == 0) next
      lhs = substr($0, 1, pos - 1)
      gsub(/^[ \t]+|[ \t]+$/, "", lhs)
      if (lhs == k) {
        rhs = substr($0, pos + 1)
        gsub(/^[ \t]+|[ \t]+$/, "", rhs)
        print rhs
        exit
      }
    }
  ' "$file"
}

ini_set() {
  local file="$1"
  local key="$2"
  local val="$3"
  local tmp="${file}.tmp.$$"
  if [ -f "$file" ]; then
    awk -v k="$key" -v v="$val" '
      BEGIN { updated = 0 }
      {
        pos = index($0, "=")
        if (pos > 0) {
          lhs = substr($0, 1, pos - 1)
          gsub(/^[ \t]+|[ \t]+$/, "", lhs)
          if (lhs == k) {
            if (!updated) {
              print k "=" v
              updated = 1
            }
            next
          }
        }
        print
      }
      END {
        if (!updated) print k "=" v
      }
    ' "$file" > "$tmp"
    mv "$tmp" "$file"
  else
    printf '%s=%s\n' "$key" "$val" > "$file"
  fi
}

host_cpu_count() {
  if command -v sysctl >/dev/null 2>&1; then
    sysctl -n hw.ncpu 2>/dev/null || echo 4
  elif command -v nproc >/dev/null 2>&1; then
    nproc 2>/dev/null || echo 4
  else
    echo 4
  fi
}

host_preferred_abi() {
  case "$(uname -m)" in
    arm64|aarch64) echo "arm64-v8a" ;;
    *) echo "x86_64" ;;
  esac
}

list_running_emulators() {
  "$ADB_BIN" devices 2>/dev/null | awk '$1 ~ /^emulator-/ && $2 == "device" { print $1 }'
}

pick_best_avd() {
  local avds=()
  local line
  while IFS= read -r line; do
    [ -n "$line" ] && avds+=("$line")
  done < <("$EMU_BIN" -list-avds 2>/dev/null)

  if [ "${#avds[@]}" -eq 0 ]; then
    die "No Android AVDs found. Run 'make android-emu-create' to create ${DEFAULT_FAST_AVD}."
  fi

  local avd
  for avd in "${avds[@]}"; do
    if [ "$avd" = "$DEFAULT_FAST_AVD" ]; then
      printf '%s\n' "$avd"
      return 0
    fi
  done

  local avd_dir cfg best_avd="" best_score=-99999
  avd_dir="$(avd_home_dir)"

  for avd in "${avds[@]}"; do
    cfg="${avd_dir}/${avd}.avd/config.ini"
    local score=0
    local playstore ram width api abi
    playstore="$(ini_get "$cfg" "PlayStore.enabled")"
    ram="$(ini_get "$cfg" "hw.ramSize")"
    width="$(ini_get "$cfg" "hw.lcd.width")"
    api="$(ini_get "$cfg" "target" | sed -E 's/[^0-9]//g')"
    abi="$(ini_get "$cfg" "abi.type")"

    ram="${ram%%[!0-9]*}"
    width="${width%%[!0-9]*}"
    api="${api:-0}"
    ram="${ram:-0}"
    width="${width:-0}"

    # Strongly prefer host-architecture images (no Rosetta / binary translation).
    if [ "$abi" = "$(host_preferred_abi)" ]; then
      score=$((score + 1000))
    fi
    # Prefer lean Google APIs images over Play Store bloat.
    if [ "$playstore" != "true" ]; then
      score=$((score + 500))
    fi
    # Penalize low-RAM AVDs that thrash on boot.
    if [ "$ram" -ge 4096 ]; then
      score=$((score + 200))
    elif [ "$ram" -lt 3072 ]; then
      score=$((score - 300))
    fi
    # Prefer phone resolutions over huge tablet/4K framebuffers.
    if [ "$width" -gt 0 ] && [ "$width" -le 1440 ]; then
      score=$((score + 150))
    fi
    # Tie-break by newer API level.
    score=$((score + api))

    if [ "$score" -gt "$best_score" ]; then
      best_score="$score"
      best_avd="$avd"
    fi
  done

  printf '%s\n' "${best_avd:-${avds[0]}}"
}

cmd_status() {
  local running
  running="$(list_running_emulators || true)"
  echo "Running emulators:"
  if [ -n "$running" ]; then
    printf '  %s\n' $running
  else
    echo "  (none)"
  fi
  echo
  echo "Available AVDs ($(avd_home_dir)):"
  printf '  %-24s %-8s %-12s %-10s %-8s %-6s %-8s %s\n' "AVD" "Target" "PlayStore" "ABI" "RAM" "Cores" "GPU" "Display"
  local avd avd_dir cfg
  avd_dir="$(avd_home_dir)"
  while IFS= read -r avd; do
    [ -z "$avd" ] && continue
    cfg="${avd_dir}/${avd}.avd/config.ini"
    printf '  %-24s %-8s %-12s %-10s %-8s %-6s %-8s %sx%s\n' \
      "$avd" \
      "$(ini_get "$cfg" "target")" \
      "$(ini_get "$cfg" "PlayStore.enabled")" \
      "$(ini_get "$cfg" "abi.type")" \
      "$(ini_get "$cfg" "hw.ramSize")" \
      "$(ini_get "$cfg" "hw.cpu.ncore")" \
      "$(ini_get "$cfg" "hw.gpu.mode")" \
      "$(ini_get "$cfg" "hw.lcd.width")" \
      "$(ini_get "$cfg" "hw.lcd.height")"
  done < <("$EMU_BIN" -list-avds 2>/dev/null)
}

cmd_tune() {
  local serial="${ANDROID_SERIAL:-}"
  if [ -z "$serial" ]; then
    serial="$(list_running_emulators | head -n 1 || true)"
  fi
  [ -n "$serial" ] || die "No running Android emulator found. Run 'make android-emu' first."

  echo "Applying fast in-guest settings to ${serial}..."
  "$ADB_BIN" -s "$serial" shell settings put global window_animation_scale 0
  "$ADB_BIN" -s "$serial" shell settings put global transition_animation_scale 0
  "$ADB_BIN" -s "$serial" shell settings put global stay_on_while_plugged_in 3
  echo "Done. Close the emulator cleanly once (when launched with ANDROID_EMU_SAVE_SNAPSHOT=1) to persist into the Quick Boot snapshot."
}

cmd_create() {
  ensure_java_home
  local avdmanager
  avdmanager="$(find_tool avdmanager "cmdline-tools/latest/bin/avdmanager")"

  local avd_name="${ANDROID_AVD:-$DEFAULT_FAST_AVD}"
  local api="${ANDROID_API:-35}"
  local abi="${ANDROID_ABI:-}"
  if [ -z "$abi" ]; then
    abi="$(host_preferred_abi)"
  fi
  local tag="${ANDROID_IMAGE_TAG:-google_apis}"
  local pkg="system-images;android-${api};${tag};${abi}"
  local sysimg_dir="${SDK_ROOT}/system-images/android-${api}/${tag}/${abi}"

  if [ ! -d "$sysimg_dir" ]; then
    die "System image not installed at ${sysimg_dir}. Install it with: sdkmanager '${pkg}'"
  fi

  local avd_dir cfg
  avd_dir="$(avd_home_dir)"
  cfg="${avd_dir}/${avd_name}.avd/config.ini"

  if [ -f "$cfg" ] && [ "${ANDROID_EMU_FORCE_RECREATE:-0}" != "1" ]; then
    echo "AVD '${avd_name}' already exists; refreshing fast config.ini settings..."
  else
    echo "Creating fast AVD '${avd_name}' (${pkg}, medium_phone)..."
    echo "no" | "$avdmanager" create avd \
      --force \
      --name "$avd_name" \
      --package "$pkg" \
      --device "medium_phone"
  fi

  local host_cpus cores
  host_cpus="$(host_cpu_count)"
  cores="${ANDROID_EMU_CORES:-6}"
  if [ "$cores" -gt "$host_cpus" ]; then
    cores="$host_cpus"
  fi

  ini_set "$cfg" "hw.gpu.enabled" "yes"
  ini_set "$cfg" "hw.gpu.mode" "host"
  ini_set "$cfg" "hw.cpu.ncore" "$cores"
  ini_set "$cfg" "hw.ramSize" "${ANDROID_EMU_MEMORY:-4096}"
  ini_set "$cfg" "vm.heapSize" "512"
  ini_set "$cfg" "fastboot.forceFastBoot" "yes"
  ini_set "$cfg" "fastboot.forceColdBoot" "no"
  ini_set "$cfg" "userdata.useQcow2" "yes"
  ini_set "$cfg" "hw.audioInput" "no"
  ini_set "$cfg" "hw.audioOutput" "no"
  ini_set "$cfg" "hw.camera.back" "none"
  ini_set "$cfg" "hw.camera.front" "none"
  ini_set "$cfg" "showDeviceFrame" "no"
  ini_set "$cfg" "hw.keyboard" "yes"

  echo "Configured ${cfg} for fast hardware-accelerated Vulkan/Metal rendering."
  echo
  echo "One-time Quick Boot snapshot warmup (recommended):"
  echo "  1. ANDROID_EMU_SAVE_SNAPSHOT=1 make android-emu"
  echo "  2. tools/android-emu.sh tune"
  echo "  3. Close the emulator cleanly once to save a fast home-screen snapshot."
}

cmd_start() {
  local pre_existing
  pre_existing="$(list_running_emulators || true)"

  if [ "${ANDROID_EMU_FORCE_NEW:-0}" != "1" ] && [ -n "$pre_existing" ]; then
    if [ -z "${ANDROID_AVD:-}" ]; then
      local existing
      existing="$(printf '%s\n' "$pre_existing" | head -n 1)"
      echo "Reusing running Android emulator: ${existing}"
      exit 0
    fi
    local s running_avd
    for s in $pre_existing; do
      running_avd="$("$ADB_BIN" -s "$s" emu avd name 2>/dev/null | head -n 1 | tr -d '\r\n' || true)"
      if [ "$running_avd" = "${ANDROID_AVD}" ]; then
        echo "Reusing running Android emulator: ${s} (avd=${running_avd})"
        exit 0
      fi
    done
  fi

  local avd="${ANDROID_AVD:-}"
  if [ -z "$avd" ]; then
    avd="$(pick_best_avd)"
  fi
  local host_cpus cores memory gpu
  host_cpus="$(host_cpu_count)"
  cores="${ANDROID_EMU_CORES:-6}"
  if [ "$cores" -gt "$host_cpus" ]; then
    cores="$host_cpus"
  fi
  memory="${ANDROID_EMU_MEMORY:-4096}"
  gpu="${ANDROID_EMU_GPU:-host}"

  local args=(
    -avd "$avd"
    -gpu "$gpu"
    -cores "$cores"
    -memory "$memory"
    -feature Vulkan
    -feature GLDirectMem
    -feature HostComposition
    -no-boot-anim
    -no-metrics
  )

  if [ "${ANDROID_EMU_SAVE_SNAPSHOT:-0}" != "1" ]; then
    args+=(-no-snapshot-save)
  fi
  if [ "${ANDROID_EMU_AUDIO:-0}" != "1" ]; then
    args+=(-no-audio)
  fi
  if [ "${ANDROID_EMU_HEADLESS:-0}" = "1" ]; then
    args+=(-no-window)
  fi
  if [ -n "${ANDROID_EMU_EXTRA_ARGS:-}" ]; then
    # shellcheck disable=SC2206
    local extra=(${ANDROID_EMU_EXTRA_ARGS})
    args+=("${extra[@]}")
  fi

  echo "Launching Android emulator '${avd}' (gpu=${gpu}, cores=${cores}, memory=${memory}MB)..."
  echo "Log: ${LOG_FILE}"

  local start_ts
  start_ts="$(date +%s)"

  nohup "$EMU_BIN" "${args[@]}" > "$LOG_FILE" 2>&1 </dev/null &
  local emu_pid=$!

  local timeout="${ANDROID_EMU_TIMEOUT:-120}"
  local serial=""
  while true; do
    if ! kill -0 "$emu_pid" 2>/dev/null; then
      echo "error: emulator process (pid ${emu_pid}) exited before boot completed." >&2
      tail -n 40 "$LOG_FILE" >&2 || true
      exit 1
    fi

    serial=""
    local candidate
    for candidate in $(list_running_emulators || true); do
      if ! printf '%s\n' "$pre_existing" | grep -qx "$candidate"; then
        serial="$candidate"
        break
      fi
    done
    if [ -n "$serial" ]; then
      local booted
      booted="$("$ADB_BIN" -s "$serial" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r\n' || true)"
      if [ "$booted" = "1" ]; then
        local elapsed=$(( $(date +%s) - start_ts ))
        echo "Android emulator ready: ${serial} (avd=${avd}, booted in ${elapsed}s, pid=${emu_pid})"
        exit 0
      fi
    fi

    if [ $(( $(date +%s) - start_ts )) -ge "$timeout" ]; then
      echo "error: timed out after ${timeout}s waiting for Android emulator '${avd}' to boot." >&2
      tail -n 40 "$LOG_FILE" >&2 || true
      exit 1
    fi
    sleep 1
  done
}

SDK_ROOT="$(find_sdk_root)"
EMU_BIN="$(find_tool emulator "emulator/emulator")"
ADB_BIN="$(find_tool adb "platform-tools/adb")"

case "$CMD" in
  start) cmd_start ;;
  create) cmd_create ;;
  tune) cmd_tune ;;
  status) cmd_status ;;
  -h|--help|help)
    cat <<'EOF'
Usage: tools/android-emu.sh [start|create|tune|status]

Commands:
  start   Reuse an already-running emulator or boot one with fast host-GPU/Vulkan settings (default).
  create  Create and tune the Play-Store-free Ravia_Fast_API35 AVD.
  tune    Disable Android system transition animations and keep screen awake on the running emulator.
  status  Show running emulators and local AVD hardware configurations.

Environment overrides:
  ANDROID_AVD                Specific AVD name to launch or create (default: auto-select fastest)
  ANDROID_EMU_GPU            GPU mode (default: host)
  ANDROID_EMU_CORES          Virtual CPU cores (default: 6, capped to host CPUs)
  ANDROID_EMU_MEMORY         RAM in MB (default: 4096)
  ANDROID_EMU_AUDIO=1        Keep virtual audio enabled (e.g. for <Video> audio tests)
  ANDROID_EMU_HEADLESS=1     Run with -no-window for headless CI/agent runs
  ANDROID_EMU_SAVE_SNAPSHOT=1 Allow saving Quick Boot snapshot on clean exit
  ANDROID_EMU_TIMEOUT        Boot wait timeout in seconds (default: 120)
EOF
    ;;
  *)
    die "Unknown command '${CMD}'. Run 'tools/android-emu.sh --help'."
    ;;
esac
