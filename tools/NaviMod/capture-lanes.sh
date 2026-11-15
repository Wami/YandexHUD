#!/bin/bash
# Captures the Navigator screen every two seconds while a route runs, so the
# lane panel on the phone can be compared against what the bridge reports.
set -e
OUT="${1:-/tmp/opencode/lane-capture}"
mkdir -p "$OUT"
for i in $(seq 1 "${2:-15}"); do
    adb exec-out screencap -p > "$OUT/shot-$i.png" 2>/dev/null || true
    adb logcat -d -s YhudBridge YandexHudMod 2>/dev/null | tail -40 > "$OUT/log-$i.txt" || true
    sleep 2
done
echo "captured $OUT"
