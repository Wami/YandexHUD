#!/bin/bash
# Sends the exact payload captured from the mod's in-app lane hook (ui-v4) to
# check the phone-side lane translation without rebuilding the Navigator.
set -e
DATA=$'1\x01\x01\x01\x01|context_lane_straightahead_large;|context_lane_straightahead_large;|context_lane_straightahead_large;!context_lane_right90_small|context_lane_straightahead_large|context_lane_right90_small;!context_lane_right90_small|context_lane_right90_small\x01\x01\x01\x01\x01\x01null\x01null\x01\x011794672156181'
adb shell "am broadcast -a ru.yandex.yandexnavi.hud.GUIDANCE_PANEL --es d '$DATA' --es v ui-v4-test" >/dev/null
echo "ui-v4 payload sent"
