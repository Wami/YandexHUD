#!/bin/bash
# Runs a route in the modded Navigator and prints the bridge log.
# Usage: ./run-route-test.sh "55.707366,37.888799" "55.725249,37.827539" [speed, default 75]
# Requires: adb device, YandexHUD repo scripts/mock-route.sh, Navigator installed.
set -euo pipefail

FROM="${1:?usage: run-route-test.sh <lat,lon> <lat,lon> [speed]}"
TO="${2:?usage: run-route-test.sh <lat,lon> <lat,lon> [speed]}"
SPEED="${3:-75}"
REPO="$(cd "$(dirname "$0")/../.." && pwd)"

adb shell input keyevent KEYCODE_WAKEUP >/dev/null 2>&1 || true
adb shell svc power stayon true >/dev/null 2>&1 || true
adb shell appops set com.avashield.mockroute android:mock_location allow >/dev/null 2>&1 || true

"$REPO/scripts/mock-route.sh" start --from "$FROM" --to "$TO" --speed "$SPEED" >/dev/null

LAT_TO="${TO%,*}"
LON_TO="${TO#*,}"
adb logcat -c
adb shell "am start -a android.intent.action.VIEW -d 'yandexnavi://build_route_on_map?lat_to=$LAT_TO&lon_to=$LON_TO' -p ru.yandex.yandexnavi" >/dev/null 2>&1
sleep 8

# Press «Поехали» (start guidance).
adb shell uiautomator dump /sdcard/route_ui.xml >/dev/null 2>&1 || true
BOUNDS="$(adb shell cat /sdcard/route_ui.xml 2>/dev/null | tr '<' '\n<' |
    grep 'text="Поехали"' | grep -o 'bounds="\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]"' | head -1)" || true
if [ -n "$BOUNDS" ]; then
    read -r X1 Y1 X2 Y2 <<<"$(echo "$BOUNDS" | grep -o '[0-9]*' | tr '\n' ' ')"
    adb shell input tap $(( (X1 + X2) / 2 )) $(( (Y1 + Y2) / 2 ))
else
    echo "warning: «Поехали» not found, press it manually" >&2
fi

echo "route started: $FROM -> $TO @ ${SPEED} km/h"
sleep 15
echo "---- bridge log ----"
adb logcat -d -s YhudBridge | tail -40
