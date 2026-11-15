#!/bin/bash
# Sends the foreground (H5) lane payload exactly as HudBridge builds it:
# drawable ids, lanes only. Verifies the phone parser independently of the mod.
set -e
PANEL=$'1\x01\x01\x01\x01!context_lane_right90_large|context_lane_straightahead_large;context_lane_left90_large;context_lane_straightahead_large\x01;;context_lane_bus_ru\x01\x01\x01\x01\x01null\x01null\x01\x011763111111111'
adb shell "am broadcast -a ru.yandex.yandexnavi.hud.GUIDANCE_PANEL --es d '$PANEL' --es v yhud-h5-test" >/dev/null
echo "H5 payload sent"
