#!/usr/bin/env bash
# Record one lane run: mock route + lane probe + screen frames + logcat.
# The Navigator must stay in the foreground: the lane panel only exists while
# guidance is on screen, and the notification path is a different source.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
package="com.avashield.yandexhud.headunit"
navigator="ru.yandex.yandexnavi"
from=""
to=""
speed="50"
seconds="180"
mtu="23"
out_root="$repo_root/artifacts/lane-run"
screen="1"

usage() {
    cat <<'EOF'
Usage: scripts/lane-run.sh --from LAT,LON --to LAT,LON [options]

Options:
  --from LAT,LON     Route start passed to mock-route.sh
  --to LAT,LON       Route destination passed to mock-route.sh
  --speed KMH        Playback speed (default 50)
  --seconds N        Probe length (default 180)
  --mtu N            Negotiated MTU recorded in the run (default 23)
  --out DIR          Run root (default artifacts/lane-run)
  --package NAME     App package (default com.avashield.yandexhud.headunit)
  --no-screen        Skip screen capture
  -h, --help         Show this help

The Navigator must be running guidance and stay in the foreground; this script
checks the top activity and warns when it is not the Navigator.
EOF
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --from) from="${2:-}"; shift 2 ;;
        --to) to="${2:-}"; shift 2 ;;
        --speed) speed="${2:-}"; shift 2 ;;
        --seconds) seconds="${2:-}"; shift 2 ;;
        --mtu) mtu="${2:-}"; shift 2 ;;
        --out) out_root="${2:-}"; shift 2 ;;
        --package) package="${2:-}"; shift 2 ;;
        --no-screen) screen="0"; shift ;;
        -h|--help) usage; exit 0 ;;
        *) echo "unknown option: $1" >&2; usage >&2; exit 2 ;;
    esac
done

if [[ -z "$from" || -z "$to" ]]; then
    echo "both --from and --to are required" >&2
    usage >&2
    exit 2
fi

command -v adb >/dev/null || { echo "adb not found on PATH" >&2; exit 1; }
adb get-state >/dev/null 2>&1 || { echo "no device attached (adb get-state failed)" >&2; exit 1; }

# Both APKs come from one project; use whichever build is actually installed
# instead of failing with "Activity class does not exist". One `pm list` call,
# no `grep -q` in a pipe: under `set -o pipefail` an early-exiting grep kills the
# producer with SIGPIPE and turns a successful match into a failed pipeline.
installed_packages="$(adb shell pm list packages 2>/dev/null | tr -d '\r' || true)"
if [[ "$package" == "com.avashield.yandexhud.headunit" && "$installed_packages" != *"package:$package"* ]]; then
    if [[ "$installed_packages" == *"package:com.avashield.yandexhud.phone"* ]]; then
        package="com.avashield.yandexhud.phone"
        echo "using installed package $package (headunit build is not installed)"
    fi
fi

stamp="$(date +%Y%m%d-%H%M%S)"
run_dir="$out_root/$stamp"
mkdir -p "$run_dir"

foreground_package() {
    adb shell dumpsys activity activities 2>/dev/null \
        | grep -m1 -E "topResumedActivity|mResumedActivity" \
        | sed -E 's/.* ([A-Za-z0-9_.]+)\/[A-Za-z0-9_.]+.*/\1/' || true
}

echo "[1/6] clearing logcat"
adb logcat -c || true

echo "[2/6] starting mock route $from -> $to at ${speed} km/h"
"$repo_root/scripts/mock-route.sh" stop >/dev/null 2>&1 || true
"$repo_root/scripts/mock-route.sh" start --from "$from" --to "$to" --speed "$speed"

# Open the route in the Navigator and press "Поехали" if guidance is not running
# yet. Without a route the Navigator shows the map and the lane panel never
# appears, which looks like "lanes are broken" in the recording.
press_drive_button() {
    adb shell uiautomator dump /sdcard/lane-ui.xml >/dev/null 2>&1 || return 1
    local bounds
    bounds="$(adb shell cat /sdcard/lane-ui.xml 2>/dev/null | tr '>' '\n' \
        | grep -o 'text="Поехали"[^/]*bounds="\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]"' \
        | head -1)"
    [[ -n "$bounds" ]] || return 1
    local coords x1 y1 x2 y2
    coords="$(echo "$bounds" | sed -E 's/.*\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\].*/\1 \2 \3 \4/')"
    read -r x1 y1 x2 y2 <<<"$coords"
    adb shell input tap "$(( (x1 + x2) / 2 ))" "$(( (y1 + y2) / 2 ))"
    return 0
}

echo "      opening the route in the Navigator"
"$repo_root/scripts/mock-route.sh" navi --from "$from" --to "$to" >/dev/null 2>&1 || true
sleep 8

# A promo banner can sit over the route card right after a fresh install and
# swallow the tap, so the button is dismissed first: "Поехали" alone is not a
# reliable signal that guidance actually started.
dismiss_ads() {
    adb shell uiautomator dump /sdcard/lane-ui-ads.xml >/dev/null 2>&1 || return 0
    local bounds
    bounds="$(adb shell cat /sdcard/lane-ui-ads.xml 2>/dev/null | tr '>' '\n' \
        | grep -o 'content-desc="Закрыть"[^/]*bounds="\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]"' \
        | head -1)"
    [[ -n "$bounds" ]] || return 0
    local coords x1 y1 x2 y2
    coords="$(echo "$bounds" | sed -E 's/.*\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\].*/\1 \2 \3 \4/')"
    read -r x1 y1 x2 y2 <<<"$coords"
    adb shell input tap "$(( (x1 + x2) / 2 ))" "$(( (y1 + y2) / 2 ))"
    echo "      dismissed the promo banner"
}
dismiss_ads

route_state="none"
for attempt in 1 2 3; do
    if press_drive_button; then
        sleep 4
        # Verify that guidance really started: the button disappearing is the
        # only cheap proof that the tap landed and the route is being driven.
        if ! press_drive_button; then
            route_state="started"
            echo "      pressed «Поехали» (attempt $attempt, guidance confirmed)"
            break
        fi
        dismiss_ads
    fi
    sleep 4
done
sleep 2
if [[ "$route_state" == "none" ]]; then
    echo "WARNING: no «Поехали» button found — guidance may not be running." >&2
    echo "         Start the route by hand, then re-run with --no-route-start." >&2
fi

top="$(foreground_package)"
if [[ "$top" != "$navigator" ]]; then
    echo "WARNING: top activity is '${top:-unknown}', expected $navigator." >&2
    echo "         Open guidance in the Navigator and leave it in the foreground;" >&2
    echo "         a backgrounded Navigator reports through the notification path." >&2
fi

if [[ "$screen" == "1" ]]; then
    # screenrecord refuses more than 180 s per file on most devices, so the clip
    # is capped and the run beyond it has no frames.
    limit=$((seconds + 10))
    if (( limit > 170 )); then
        limit=170
        echo "note: screen recording capped at 170 s (device limit); later samples have no frames"
    fi
    echo "[3/6] recording screen for ${limit}s (2 Hz frames after extraction)"
    adb shell rm -f /sdcard/lane-run.mp4 >/dev/null 2>&1 || true
    adb shell screenrecord --time-limit "$limit" --bit-rate 8000000 /sdcard/lane-run.mp4 &
    screen_pid=$!
else
    echo "[3/6] screen capture skipped"
    screen_pid=""
fi

echo "[4/6] launching lane probe for ${seconds}s (mtu $mtu)"
# A plain `am start` on a running activity only brings the task forward and
# OnCreate never runs, so a stale probe from a previous run keeps writing. Stop
# the app first so the new extras are actually applied.
adb shell am force-stop "$package" >/dev/null 2>&1 || true
sleep 1
adb shell am start -n "$package/.MainActivity" \
    --ez probe_lanes true \
    --ei probe_seconds "$seconds" \
    --ei probe_mtu "$mtu" >/dev/null

# The probe runs in the background, but starting its activity put our app on
# top and pushed the Navigator behind it — the lane panel only exists while
# guidance is on screen, so bring it straight back.
sleep 2
adb shell monkey -p "$navigator" -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1 || true
sleep 1
top="$(foreground_package)"
if [[ "$top" != "$navigator" ]]; then
    echo "WARNING: Navigator is not on top after the probe launch (top=${top:-unknown})." >&2
    echo "         The lane panel may be missing for the whole run." >&2
fi

echo "[5/6] capturing logcat"
probe_pid=""
adb logcat -v time -s YhudLaneRun YhudLanes YhudTx YhudBridge YandexHudMod > "$run_dir/logcat.txt" &
probe_pid=$!

sleep "$((seconds + 5))"

kill "$probe_pid" >/dev/null 2>&1 || true
if [[ -n "$screen_pid" ]]; then
    wait "$screen_pid" 2>/dev/null || true
fi

echo "[6/6] collecting artefacts into $run_dir"
adb shell run-as "$package" cat cache/lane-run.jsonl > "$run_dir/lane-run.jsonl" 2>/dev/null \
    || echo "WARNING: lane-run.jsonl not collected (debug build installed?)" >&2

if [[ "$screen" == "1" ]]; then
    adb pull /sdcard/lane-run.mp4 "$run_dir/screen.mp4" >/dev/null 2>&1 || true
    if [[ -s "$run_dir/screen.mp4" ]] && command -v ffmpeg >/dev/null; then
        mkdir -p "$run_dir/frames"
        ffmpeg -loglevel error -i "$run_dir/screen.mp4" -vf fps=2 "$run_dir/frames/f%05d.jpg" || true
    elif [[ -s "$run_dir/screen.mp4" ]]; then
        echo "WARNING: ffmpeg not found, frames not extracted; screen.mp4 kept" >&2
    fi
fi

"$repo_root/scripts/mock-route.sh" stop >/dev/null 2>&1 || true

version="$(adb shell dumpsys package "$package" | grep -m1 versionName | tr -d ' ' || true)"
samples="$(wc -l < "$run_dir/lane-run.jsonl" 2>/dev/null || echo 0)"
frames="$(find "$run_dir/frames" -type f 2>/dev/null | wc -l || echo 0)"

cat > "$run_dir/meta.json" <<EOF
{
  "from": "$from",
  "to": "$to",
  "speed_kmh": $speed,
  "seconds": $seconds,
  "mtu": $mtu,
  "package": "$package",
  "version": "${version#versionName=}",
  "started_at": "$stamp",
  "finished_at": "$(date +%Y%m%d-%H%M%S)",
  "samples": $samples,
  "frames": $frames,
  "navigator_foreground": $( [[ "$top" == "$navigator" ]] && echo true || echo false )
}
EOF

echo "done: $run_dir (samples=$samples frames=$frames)"
