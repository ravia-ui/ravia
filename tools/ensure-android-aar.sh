#!/usr/bin/env bash
set -euo pipefail

# Build a federated Kotlin Android plugin's .aar only when it is missing or older than its inputs
# (build.gradle.kts, settings.gradle.kts, gradle.properties, consumer-rules.pro, build-aar.sh,
# src/**/*, tools/build-android-aar.sh). Serialized with a mkdir lock so parallel MSBuild builds
# never invoke Gradle in the same module directory simultaneously.
#
# Usage: tools/ensure-android-aar.sh <native-dir> <aar-path> [release|debug]

if [ $# -lt 2 ] || [ $# -gt 3 ]; then
  echo "Usage: $0 <native-dir> <aar-path> [release|debug]" >&2
  exit 2
fi

NATIVE_DIR="$(cd "$1" && pwd)"
AAR_PATH="$2"
VARIANT="${3:-release}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SHARED_SCRIPT="${SCRIPT_DIR}/build-android-aar.sh"
BUILD_SCRIPT="${NATIVE_DIR}/build-aar.sh"
LOCK_DIR="${NATIVE_DIR}/build/.aar.lock"

is_up_to_date() {
  [ -f "${AAR_PATH}" ] || return 1
  local inputs=()
  for candidate in \
    "${NATIVE_DIR}/build.gradle.kts" \
    "${NATIVE_DIR}/settings.gradle.kts" \
    "${NATIVE_DIR}/gradle.properties" \
    "${NATIVE_DIR}/consumer-rules.pro" \
    "${BUILD_SCRIPT}" \
    "${NATIVE_DIR}/src" \
    "${SHARED_SCRIPT}"; do
    if [ -e "${candidate}" ]; then
      inputs+=("${candidate}")
    fi
  done
  [ ${#inputs[@]} -gt 0 ] || return 0
  local newer
  newer="$(find "${inputs[@]}" -type f -newer "${AAR_PATH}" -print -quit 2>/dev/null || true)"
  [ -z "${newer}" ]
}

if is_up_to_date; then
  exit 0
fi

# ---- Java discovery (prefer JDK 17–21 for AGP 8.7 / Gradle 8.x compatibility) ----
resolve_java_home() {
  if [ -n "${JAVA_HOME:-}" ] && [ -x "${JAVA_HOME}/bin/java" ]; then
    echo "${JAVA_HOME}"
    return 0
  fi

  local candidate
  # 1. Microsoft OpenJDK 17 or 21 (standard .NET for Android JDKs on macOS)
  for candidate in \
    /Library/Java/JavaVirtualMachines/microsoft-17*.jdk/Contents/Home \
    /Library/Java/JavaVirtualMachines/microsoft-21*.jdk/Contents/Home \
    /Library/Java/JavaVirtualMachines/temurin-17*.jdk/Contents/Home \
    /Library/Java/JavaVirtualMachines/temurin-21*.jdk/Contents/Home; do
    if [ -x "${candidate}/bin/java" ]; then
      echo "${candidate}"
      return 0
    fi
  done

  # 2. macOS java_home pinned to 17 or 21
  if [ -x "/usr/libexec/java_home" ]; then
    local mac_jdk
    for ver in 17 21; do
      mac_jdk="$(/usr/libexec/java_home -v "${ver}" 2>/dev/null || true)"
      if [ -n "${mac_jdk}" ] && [ -x "${mac_jdk}/bin/java" ]; then
        echo "${mac_jdk}"
        return 0
      fi
    done
  fi

  # 3. Rider JBR or any remaining Microsoft OpenJDK / java_home fallback
  if [ -x "/Applications/Rider.app/Contents/jbr/Contents/Home/bin/java" ]; then
    echo "/Applications/Rider.app/Contents/jbr/Contents/Home"
    return 0
  fi

  for candidate in /Library/Java/JavaVirtualMachines/microsoft-*.jdk/Contents/Home; do
    if [ -x "${candidate}/bin/java" ]; then
      echo "${candidate}"
      return 0
    fi
  done

  if [ -x "/usr/libexec/java_home" ]; then
    local fallback_jdk
    fallback_jdk="$(/usr/libexec/java_home 2>/dev/null || true)"
    if [ -n "${fallback_jdk}" ] && [ -x "${fallback_jdk}/bin/java" ]; then
      echo "${fallback_jdk}"
      return 0
    fi
  fi

  return 1
}

JAVA_HOME_RESOLVED=""
if JAVA_HOME_RESOLVED="$(resolve_java_home)"; then
  export JAVA_HOME="${JAVA_HOME_RESOLVED}"
  export PATH="${JAVA_HOME}/bin:${PATH}"
elif ! command -v java >/dev/null 2>&1; then
  echo "error: ${AAR_PATH} is missing or stale and no Java 17+ runtime (JAVA_HOME or 'java' on PATH) was found." >&2
  echo "error: install JDK 17+ (e.g. Microsoft OpenJDK 17) or pass -p:RaviaSkipAndroidNativeBuild=true to build without rebuilding Android .aar artifacts." >&2
  exit 1
fi

# ---- Android SDK discovery ----
ANDROID_SDK_RESOLVED=""
if [ -n "${ANDROID_HOME:-}" ] && [ -d "${ANDROID_HOME}" ]; then
  ANDROID_SDK_RESOLVED="${ANDROID_HOME}"
elif [ -n "${ANDROID_SDK_ROOT:-}" ] && [ -d "${ANDROID_SDK_ROOT}" ]; then
  ANDROID_SDK_RESOLVED="${ANDROID_SDK_ROOT}"
elif [ -n "${ANDROID_SDK_DIRECTORY:-}" ] && [ -d "${ANDROID_SDK_DIRECTORY}" ]; then
  ANDROID_SDK_RESOLVED="${ANDROID_SDK_DIRECTORY}"
elif [ -d "${HOME}/Library/Android/sdk" ]; then
  ANDROID_SDK_RESOLVED="${HOME}/Library/Android/sdk"
fi

if [ -z "${ANDROID_SDK_RESOLVED}" ]; then
  echo "error: ${AAR_PATH} is missing or stale and no Android SDK was found (checked ANDROID_HOME, ANDROID_SDK_ROOT, ANDROID_SDK_DIRECTORY, and \$HOME/Library/Android/sdk)." >&2
  echo "error: set ANDROID_HOME/ANDROID_SDK_ROOT or pass -p:RaviaSkipAndroidNativeBuild=true to build without rebuilding Android .aar artifacts." >&2
  exit 1
fi

export ANDROID_HOME="${ANDROID_SDK_RESOLVED}"
export ANDROID_SDK_ROOT="${ANDROID_SDK_RESOLVED}"

# ---- Gradle discovery ----
resolve_gradle_bin_dir() {
  local dists="${HOME}/.gradle/wrapper/dists"
  [ -d "${dists}" ] || return 1

  local candidate=""
  local found
  # Prefer Gradle 8.x for AGP 8.7.x compatibility before falling back to any cached Gradle version.
  while IFS= read -r found; do
    if [ -x "${found}" ]; then
      candidate="${found}"
    fi
  done < <(find "${dists}" -maxdepth 5 -path "*/gradle-8.*/bin/gradle" -type f 2>/dev/null | sort -V)

  if [ -z "${candidate}" ]; then
    while IFS= read -r found; do
      if [ -x "${found}" ]; then
        candidate="${found}"
      fi
    done < <(find "${dists}" -maxdepth 5 -path "*/gradle-*/bin/gradle" -type f 2>/dev/null | sort -V)
  fi

  if [ -n "${candidate}" ]; then
    dirname "${candidate}"
    return 0
  fi

  return 1
}

if [ ! -x "${NATIVE_DIR}/gradlew" ] && ! command -v gradle >/dev/null 2>&1; then
  GRADLE_BIN_DIR=""
  if GRADLE_BIN_DIR="$(resolve_gradle_bin_dir)"; then
    export PATH="${GRADLE_BIN_DIR}:${PATH}"
  else
    echo "error: ${AAR_PATH} is missing or stale and neither ${NATIVE_DIR}/gradlew nor 'gradle' on PATH was found." >&2
    echo "error: install Gradle 8.x (e.g. brew install gradle) or pass -p:RaviaSkipAndroidNativeBuild=true to build without rebuilding Android .aar artifacts." >&2
    exit 1
  fi
fi

# ---- Lock-serialized build ----
mkdir -p "${NATIVE_DIR}/build"
waited=0
until mkdir "${LOCK_DIR}" 2>/dev/null; do
  # Reclaim a lock left behind by a killed build (older than 30 minutes).
  if [ -n "$(find "${LOCK_DIR}" -maxdepth 0 -mmin +30 2>/dev/null)" ]; then
    rmdir "${LOCK_DIR}" 2>/dev/null || true
    continue
  fi
  if [ "${waited}" -ge 1800 ]; then
    echo "error: timed out waiting for ${LOCK_DIR}" >&2
    exit 1
  fi
  sleep 1
  waited=$((waited + 1))
done
trap 'rmdir "${LOCK_DIR}" 2>/dev/null || true' EXIT

# Another build may have produced it while we waited for the lock.
if is_up_to_date; then
  exit 0
fi

echo "Building $(basename "${AAR_PATH}") (missing or older than its Android Kotlin/Gradle sources)..."
"${BUILD_SCRIPT}" "${VARIANT}"

if [ ! -f "${AAR_PATH}" ]; then
  echo "error: expected Android AAR was not produced at ${AAR_PATH}" >&2
  exit 1
fi

touch "${AAR_PATH}"
