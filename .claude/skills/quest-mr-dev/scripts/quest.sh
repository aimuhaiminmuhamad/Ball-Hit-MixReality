#!/usr/bin/env bash
# Device helper for Ball Hit MR. Override with ADB=..., PACKAGE=..., APK=...
set -euo pipefail
export MSYS_NO_PATHCONV=1  # keep Git Bash from rewriting device paths

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../../.." && pwd)"
PACKAGE="${PACKAGE:-com.ai.VRBall}"
APK="${APK:-Builds/BallHitMR.apk}"
cd "$ROOT"

find_adb() {
  if command -v adb >/dev/null; then command -v adb; return; fi
  local version
  version="$(sed -n 's/^m_EditorVersion: *//p' ProjectSettings/ProjectVersion.txt | tr -d '\r')"
  echo "/c/Program Files/Unity/Hub/Editor/$version/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb.exe"
}
ADB="${ADB:-$(find_adb)}"
[ -x "$ADB" ] || { echo "adb not found: $ADB (set ADB=/path/to/adb)" >&2; exit 1; }

launch() {
  "$ADB" logcat -G 16M
  "$ADB" logcat -c
  "$ADB" shell monkey -p "$PACKAGE" -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1
  echo "Launched $PACKAGE"
}

game_log() {
  "$ADB" logcat -d -s Unity |
    grep -aE '\[(GameManager|EnemySpawner|BallTracker|BallDetector|DatasetRecorder)\]|Exception|No room' |
    cut -c1-220 || echo "No game log. Try: quest.sh status"
}

case "${1:-}" in
  deploy|launch|log|status|worn|dataset)
    # Without this, adb logcat waits forever when no headset is connected.
    [ "$("$ADB" get-state 2>/dev/null | tr -d '\r')" = device ] ||
      { echo "No Quest connected. Check the USB cable and accept the debugging prompt in the headset." >&2; exit 1; } ;;
esac

case "${1:-}" in
  deploy)
    if [ -f Builds/build_status.txt ] && ! grep -q '^DONE Succeeded' Builds/build_status.txt; then
      echo "Last build did not succeed: $(cat Builds/build_status.txt)" >&2; exit 1
    fi
    "$ADB" install -r "$APK"
    launch ;;
  launch) launch ;;
  log) game_log ;;
  status)
    "$ADB" devices
    echo "game pid: $("$ADB" shell pidof "$PACKAGE" || echo 'not running')"
    echo "worn: $("$ADB" shell getprop sys.hmt.mounted)"
    "$ADB" shell dumpsys activity activities | grep -m1 topResumedActivity || true ;;
  worn) "$ADB" logcat -d | grep -aE 'HEADSET_(UN)?MOUNTED to' | cut -c1-120 || echo "No changes in the log" ;;
  dataset) "$ADB" pull "/sdcard/Android/data/$PACKAGE/files/BallDataset" "${2:?usage: quest.sh dataset <folder>}" ;;
  *)
    cat <<'HELP'
usage: quest.sh <command>
  deploy         install the last build, clear the log, launch
  launch         clear the log, launch
  log            show the game's log
  status         device, game process, what is in front
  worn           when the headset was put on or taken off
  dataset <dir>  copy recorded photos from the headset
HELP
    [ -z "${1:-}" ] || exit 1 ;;
esac
