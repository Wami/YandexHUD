#!/bin/bash
# Synthetic NaviMod broadcasts for a device test without the modded APK:
# the same intents HudBridge sends once the Navigator mod is installed.
set -e
PANEL=$'1\x01RIGHT\x01150 м\x01\x01!RIGHT90;LEFT90|STRAIGHT_AHEAD;STRAIGHT_AHEAD\x01;;lane_kind_bus\x01350 м\x0112 км\x0118 мин\x0118:40\x010.34\x018\x01GREEN\x011763111111111'
adb shell "am broadcast -a ru.yandex.yandexnavi.hud.GUIDANCE_PANEL --es d '$PANEL' --es v yhud-test" >/dev/null
adb shell "am broadcast -a ru.yandex.yandexnavi.hud.SPEED_LIMIT --es v '60 км/ч'" >/dev/null
echo "broadcasts sent"
