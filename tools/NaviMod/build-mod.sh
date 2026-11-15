#!/bin/bash
# Builds, aligns and signs the modded Navigator APK (YandexHUD HUD-data patch).
# Only the phone flavor of YandexHUD is supported: the mod broadcasts to
# com.avashield.yandexhud.phone.
#
# Usage:
#   ./build-mod.sh <navigator.apk> [keyalias]
#
# Signing key (environment, all optional except YHUD_KEYSTORE):
#   YHUD_KEYSTORE   path to your keystore (.jks / .keystore)   [required]
#   YHUD_ALIAS      key alias inside the keystore             [default: first alias]
#   YHUD_STOREPASS  keystore password                         [default: android]
#   YHUD_KEYPASS    private key password                      [default: same as store]
#
# Example:
#   YHUD_KEYSTORE=~/navi-mod.jks YHUD_STOREPASS=secret \
#     ./build-mod.sh /tmp/opencode/ynavi-mod/navi-31.1.5.apk navimod
#
# Prerequisites: apktool jar, JDK 17+, Android build-tools (zipalign, apksigner).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
TOOLCHAIN="${YHUD_TOOLCHAIN:-$HERE/../../../toolchain}"

cat >&2 <<'EOF'
[deprecated] build-mod.sh патчит устаревший мост H1-H5 и для сборки мод-APK
больше не используется. Единственный поддерживаемый путь —
toolchain/navi/build-apk.sh (docs/NAVIMOD.ru.md, раздел 5).
Скрипт оставлен для истории и совместимости.
EOF

APK="${1:?usage: build-mod.sh <navigator.apk> [keyalias]}"
TARGET_PKG="com.avashield.yandexhud.phone"

APKTOOL_JAR="${APKTOOL_JAR:-$TOOLCHAIN/bin/apktool.jar}"
BUILD_TOOLS="${ANDROID_BUILD_TOOLS:-$TOOLCHAIN/android-sdk/build-tools/35.0.0}"
ZIPALIGN="$BUILD_TOOLS/zipalign"
SIGNER="$BUILD_TOOLS/apksigner"
KEYSTORE="${YHUD_KEYSTORE:?set YHUD_KEYSTORE to your .jks path (see README, «Подпись»)}"
STORE_PASS="${YHUD_STOREPASS:-android}"
KEY_PASS="${YHUD_KEYPASS:-$STORE_PASS}"
ALIAS="${2:-${YHUD_ALIAS:-}}"

[ -f "$APK" ] || { echo "APK not found: $APK"; exit 1; }
[ -f "$APKTOOL_JAR" ] || { echo "apktool jar not found: $APKTOOL_JAR (set APKTOOL_JAR)"; exit 1; }
[ -x "$ZIPALIGN" ] || { echo "zipalign not found: $ZIPALIGN (set ANDROID_BUILD_TOOLS)"; exit 1; }
[ -x "$SIGNER" ] || { echo "apksigner not found: $SIGNER (set ANDROID_BUILD_TOOLS)"; exit 1; }
[ -f "$KEYSTORE" ] || { echo "keystore not found: $KEYSTORE"; exit 1; }

# Resolve the alias from the keystore unless it was given explicitly, and fail
# early on a wrong password instead of at the signing step.
if [ -z "$ALIAS" ]; then
    ALIAS="$(keytool -list -keystore "$KEYSTORE" -storepass "$STORE_PASS" 2>/dev/null |
        awk -F, '/PrivateKeyEntry/ {sub(/^ +/, "", $1); print $1; exit}')"
    [ -n "$ALIAS" ] || { echo "no private key entry in $KEYSTORE (check YHUD_STOREPASS)"; exit 1; }
fi
keytool -list -keystore "$KEYSTORE" -storepass "$STORE_PASS" -alias "$ALIAS" >/dev/null 2>&1 ||
    { echo "alias '$ALIAS' not found in $KEYSTORE or wrong password"; exit 1; }

VERSION="$(basename "$APK" | grep -oE '[0-9]+(\.[0-9]+)+' | head -1)"
MOD_VERSION="yhud-1.0.0+navi${VERSION:-unknown}"

WORK="$(mktemp -d -t navi-mod.XXXXXX)"
trap 'rm -rf "$WORK"' EXIT

echo "[1/6] decode $APK"
# Resources are decoded too: the manifest must stay text so the patcher can
# drop signature-permission declarations that conflict with other Yandex apps.
java -Xmx6g -jar "$APKTOOL_JAR" d -f -o "$WORK/src" "$APK" > "$WORK/decode.log" ||
    { echo "decode failed:"; tail -5 "$WORK/decode.log"; exit 1; }

echo "[2/6] patch (bridge target: $TARGET_PKG, mod: $MOD_VERSION)"
python3 "$(dirname "$0")/patch_nav.py" --src "$WORK/src" \
    --target-package "$TARGET_PKG" --mod-version "$MOD_VERSION"

echo "[3/6] rebuild"
java -Xmx4g -jar "$APKTOOL_JAR" b "$WORK/src" -o "$WORK/mod-unsigned.apk" > "$WORK/build.log" ||
    { echo "build failed:"; grep -m5 -E 'Exception|error|Invalid' "$WORK/build.log"; exit 1; }
tail -1 "$WORK/build.log"

echo "[4/6] zipalign"
"$ZIPALIGN" -p 4 "$WORK/mod-unsigned.apk" "$WORK/mod-aligned.apk"

echo "[5/6] sign (alias: $ALIAS)"
OUT="$(dirname "$APK")/navi-mod-$(basename "$APK" .apk)-signed.apk"
"$SIGNER" sign --ks "$KEYSTORE" --ks-key-alias "$ALIAS" \
    --ks-pass "pass:$STORE_PASS" --key-pass "pass:$KEY_PASS" \
    --out "$OUT" --v1-signing-enabled false --v2-signing-enabled true \
    "$WORK/mod-aligned.apk"

echo "[6/6] verify"
"$SIGNER" verify --print-certs "$OUT" | head -4

echo
echo "signed: $OUT"
echo "install (keep the downloaded offline maps; -k keeps app data):"
echo "  adb shell pm uninstall -k ru.yandex.yandexnavi"
echo "  adb push '$OUT' /data/local/tmp/navi.apk && adb shell pm install -r -d /data/local/tmp/navi.apk"
