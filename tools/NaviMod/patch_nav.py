#!/usr/bin/env python3
"""patch_nav.py — version-agnostic smali patcher for Yandex Navigator.

Injects a HUD bridge (tools/NaviMod/HudBridge.smali) into a decompiled
Navigator APK tree so that structured guidance data (maneuver, lanes,
camera, ETA, traffic light, speed limit) is broadcast to the YandexHUD
companion app, working for both background and foreground navigation.

Anchors are stable, non-obfuscated platform classes, so the patcher works
across Navigator versions (tested against 27.0.2 and 31.1.5 layouts):

  H1  any class `implements ...BackgroundGuidancePanelDataHandler`
      -> inject HudBridge.onPanelData(Data, Z) at the top of onUpdated(Data, Z)
  H2  BaseGuidanceNotificationViewBuilder.setLanes(RemoteViews, List<LaneItem>)
      -> inject HudBridge.onNotificationLanes(List) diagnostic probe
  H3  ru.yandex.yandexnavi.ui.guidance.speed.SpeedLimitView.setSpeedLimit(String)
      -> inject HudBridge.onSpeedLimit(String)

Usage (after `apktool d -r -f -o <src> <apk>`):

  python3 patch_nav.py --src /tmp/ynavi-mod/src-31 \
      --target-package com.avashield.yandexhud.phone \
      --mod-version yhud-1.0.0-navi31

Then rebuild:
  apktool b <src> -o out.apk && zipalign + apksigner (see README.ru.md)

Exit code 0 = all mandatory hooks patched; 1 = an anchor was not found
(the report says which one).
"""

import argparse
import os
import re
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))

HANDLER_IFACE = ("Lcom/yandex/navikit/ui/guidance/"
                 "background_guidance_panel/BackgroundGuidancePanelDataHandler;")
HANDLER_DATA = ("Lcom/yandex/navikit/ui/guidance/"
                "background_guidance_panel/BackgroundGuidancePanelData;Z)V")

H1_CALL = ("invoke-static/range {p1 .. p2}, "
           "Lru/yandex/yandexnavi/hudbridge/HudBridge;->"
           "onPanelData(Lcom/yandex/navikit/ui/guidance/"
           "background_guidance_panel/BackgroundGuidancePanelData;Z)V")

H2_CALL = ("invoke-static/range {p2 .. p2}, "
           "Lru/yandex/yandexnavi/hudbridge/HudBridge;->"
           "onNotificationLanes(Ljava/util/List;)V")

H3_CALL = ("invoke-static/range {p1 .. p1}, "
           "Lru/yandex/yandexnavi/hudbridge/HudBridge;->"
           "onSpeedLimit(Ljava/lang/String;)V")

SKIP_PREFIXES = ("", None)  # handled in function


def find_hook_dir(src):
    """Directory where the injected HudBridge class should live.

    Dex files have a hard 16-bit method reference limit (~65536). The main
    dex is usually full, so adding the bridge there breaks `apktool b`
    ("Unsigned short value out of range" while smaling). Inject into the
    smallest smali_classesN folder instead; fall back to `smali` only when
    no classesN folders exist.
    """
    candidates = []
    for name in sorted(os.listdir(src)):
        path = os.path.join(src, name)
        if name.startswith("smali_classes") and os.path.isdir(path):
            count = sum(len(files) for _r, _d, files in os.walk(path))
            candidates.append((count, path))
    if candidates:
        return min(candidates)[1]
    smali = os.path.join(src, "smali")
    if os.path.isdir(smali):
        return smali
    return None


def install_helper(src, target_pkg, action_panel, action_speed, mod_version):
    hook_dir = find_hook_dir(src)
    if hook_dir is None:
        return "ERROR: no smali directory found in %s" % src
    dst_dir = os.path.join(hook_dir, "ru", "yandex", "yandexnavi", "hudbridge")
    os.makedirs(dst_dir, exist_ok=True)
    dst = os.path.join(dst_dir, "HudBridge.smali")
    with open(os.path.join(HERE, "HudBridge.smali"), "r", encoding="utf-8") as f:
        text = f.read()
    text = (text
            .replace("@@TARGET_PACKAGE@@", target_pkg)
            .replace("@@ACTION_PANEL@@", action_panel)
            .replace("@@ACTION_SPEED_LIMIT@@", action_speed)
            .replace("@@MOD_VERSION@@", mod_version))
    with open(dst, "w", encoding="utf-8") as f:
        f.write(text)
    return dst


def walk_smali(src):
    for root, _dirs, files in os.walk(src):
        for name in files:
            if name.endswith(".smali"):
                yield os.path.join(root, name)


def method_text(content, sig_regex):
    """Return the full .method ... .end method block matching sig_regex."""
    for m in re.finditer(r"\.method[^\n]*\n", content):
        start = m.start()
        end_m = re.search(r"\.end method\n", content[start:])
        if not end_m:
            continue
        end = start + end_m.end()
        block = content[start:end]
        if re.search(sig_regex, block):
            return start, end, block
    return None


def insert_after_directives(block, call_line, method_header_line):
    """Insert call_line into the method body right after the leading
    directives (.locals/.registers/.annotation blocks/.param/.line/labels),
    i.e. before the first real instruction."""
    lines = block.splitlines(keepends=True)
    header_idx = next(i for i, ln in enumerate(lines)
                      if ln.strip().startswith(method_header_line))
    i = header_idx + 1
    while i < len(lines):
        stripped = lines[i].strip()
        if stripped == "" or stripped.startswith(".") or stripped.startswith("#"):
            # .annotation blocks are consumed as a whole
            if stripped.startswith(".annotation"):
                while i < len(lines) and ".end annotation" not in lines[i]:
                    i += 1
            i += 1
            continue
        break
    lines.insert(i, "    " + call_line + "\n")
    return "".join(lines)


def patch_method_in_file(path, sig_regex, call_line, method_header_line):
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()
    if "Lru/yandex/yandexnavi/hudbridge/HudBridge;->" in content and call_line.split("->")[-1] in content:
        return "already"
    found = method_text(content, sig_regex)
    if not found:
        return "missing"
    start, end, block = found
    patched_block = insert_after_directives(block, call_line, method_header_line)
    new_content = content[:start] + patched_block + content[end:]
    with open(path, "w", encoding="utf-8") as f:
        f.write(new_content)
    return "patched"


def hook_h1(src):
    results = []
    iface_re = re.compile(r"\.implements\s+" + re.escape(HANDLER_IFACE))
    for path in walk_smali(src):
        with open(path, "r", encoding="utf-8") as f:
            content = f.read()
        if not iface_re.search(content):
            continue
        sig = (r"\.method [^\n]*onUpdated\("
               r"Lcom/yandex/navikit/ui/guidance/"
               r"background_guidance_panel/BackgroundGuidancePanelData;Z\)V")
        res = patch_method_in_file(path, sig, H1_CALL, ".method")
        results.append((path, res))
    return results


def hook_h2(src):
    target = None
    for path in walk_smali(src):
        if os.path.basename(path) == "BaseGuidanceNotificationViewBuilder.smali":
            target = path
            break
    if target is None:
        return [("BaseGuidanceNotificationViewBuilder.smali", "not found")]
    sig = (r"\.method [^\n]*setLanes\("
           r"Landroid/widget/RemoteViews;Ljava/util/List;\)V")
    res = patch_method_in_file(target, sig, H2_CALL, ".method")
    return [(target, res)]


def hook_h3(src):
    target = None
    for path in walk_smali(src):
        if os.path.basename(path) == "SpeedLimitView.smali" and \
                os.sep + "ui" + os.sep + "guidance" + os.sep + "speed" + os.sep in path:
            target = path
            break
    if target is None:
        return [("SpeedLimitView.smali", "not found")]
    sig = r"\.method [^\n]*setSpeedLimit\(Ljava/lang/String;\)V"
    res = patch_method_in_file(target, sig, H3_CALL, ".method")
    return [(target, res)]


# The stock Navigator declares Yandex/Samsung signature permissions
# (com.yandex.permission.READ_CREDENTIALS, AM_COMMUNICATION,
# com.samsung.android.mapsagent.permission.READ_APP_INFO). A mod signed with a
# different key cannot redeclare them: install fails with
# INSTALL_FAILED_DUPLICATE_PERMISSION when another app already owns the name.
# The declarations are only needed for signature-level exchange between stock
# Yandex apps, so the mod drops them and keeps its own namespace.
def strip_permissions(src, keep_prefix):
    manifest = os.path.join(src, "AndroidManifest.xml")
    if not os.path.isfile(manifest):
        return "no manifest"
    with open(manifest, "r", encoding="utf-8") as f:
        text = f.read()
    if text.startswith("\x03\x00"):
        return "binary manifest (decode without -r)"
    pattern = re.compile(r"[ \t]*<permission\b.*?(?:/>|</permission>)[ \t]*\r?\n", re.S)
    removed, kept = [], []

    def repl(match):
        block = match.group(0)
        name = re.search(r'android:name="([^"]+)"', block)
        name = name.group(1) if name else "?"
        if name.startswith(keep_prefix):
            kept.append(name)
            return block
        removed.append(name)
        return ""

    text = pattern.sub(repl, text)
    with open(manifest, "w", encoding="utf-8") as f:
        f.write(text)
    return "removed %d (%s), kept %d" % (
        len(removed), ", ".join(sorted(set(removed))) or "-", len(kept))


# The stock Navigator's Passport runtime refuses to run under a foreign signing
# certificate: it logs "Passport initial error: ... application signature
# mismatch", kills the :passport process and calls System.exit(0), so the app
# closes ~2 s after launch. The guard is a release check, not navigation logic,
# so the patcher makes the method that raises it return immediately. Anchoring
# by the message text keeps the hook version-agnostic (class names are
# obfuscated and change between releases).
PASSPORT_GUARD = "Internal error, application signature mismatch"


def hook_passport_guard(src):
    for path in walk_smali(src):
        with open(path, "r", encoding="utf-8") as f:
            content = f.read()
        if PASSPORT_GUARD not in content:
            continue
        found = None
        for match in re.finditer(r"\.method[^\n]*\n", content):
            start = match.start()
            end_m = re.search(r"\.end method\n", content[start:])
            if not end_m:
                continue
            end = start + end_m.end()
            if PASSPORT_GUARD in content[start:end]:
                found = (start, end)
        if not found:
            return [(path, "guard found outside a method")]
        start, end = found
        block = content[start:end]
        if "PASSPORT_GUARD_BYPASS" in block or re.search(
                r"\.locals \d+\n\n    return-void\n", block):
            return [(path, "already")]
        patched = re.sub(r"(\.locals \d+\n)", r"\1\n    # PASSPORT_GUARD_BYPASS\n    return-void\n",
                         block, count=1)
        if patched == block:
            return [(path, "missing .locals")]
        with open(path, "w", encoding="utf-8") as f:
            f.write(content[:start] + patched + content[end:])
        return [(path, "patched")]
    return [("passport guard", "not found")]


H5_CALL = ("invoke-static/range {p1 .. p1}, "
           "Lru/yandex/yandexnavi/hudbridge/HudBridge;->"
           "onUiLanes(Ljava/util/List;)V")


def hook_h5(src):
    """In-app lane balloon: the foreground Navigator never refreshes the
    background guidance panel, so lanes come from LaneBalloonViewImpl (balloon
    attached to the maneuver) and StatusPanelImpl (pinned top-left panel)."""
    results = []
    for name, method in (
            ("LaneAndManeuverBalloonViewImpl.smali", r"setItems\(Ljava/util/List;\)V"),
            ("LaneBalloonViewImpl.smali", r"setItems\(Ljava/util/List;\)V"),
            ("ContextManeuverView.smali", r"setLanesItems\(Ljava/util/List;\)V"),
            ("StatusPanelImpl.smali", r"setCurrentLanesContent\(Ljava/util/List;\)V")):
        target = None
        for path in walk_smali(src):
            if os.path.basename(path) == name:
                target = path
                break
        if target is None:
            results.append((name, "not found"))
            continue
        sig = r"\.method [^\n]*" + method
        results.append((target, patch_method_in_file(target, sig, H5_CALL, ".method")))
    return results


def main():
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--src", required=True, help="apktool-decoded src directory")
    ap.add_argument("--target-package", default="com.avashield.yandexhud.phone",
                    help="package of the HUD companion app (phone flavor only)")
    ap.add_argument("--action-panel", default="ru.yandex.yandexnavi.hud.GUIDANCE_PANEL",
                    help="broadcast action for the guidance snapshot")
    ap.add_argument("--action-speed-limit", default="ru.yandex.yandexnavi.hud.SPEED_LIMIT",
                    help="broadcast action for the speed limit")
    ap.add_argument("--mod-version", default="yhud-patch-1",
                    help="diagnostic version marker included in broadcasts")
    ap.add_argument("--no-h2", action="store_true",
                    help="skip the notification-lanes diagnostic probe")
    ap.add_argument("--no-h3", action="store_true",
                    help="skip the speed limit hook")
    ap.add_argument("--keep-all-permissions", action="store_true",
                    help="keep every <permission> declaration (breaks install when "
                         "another Yandex/Samsung app owns the same signature permission)")
    ap.add_argument("--permission-keep-prefix", default="ru.yandex.yandexnavi.",
                    help="permission names with this prefix are kept (own namespace)")
    ap.add_argument("--no-passport-guard", action="store_true",
                    help="do not bypass the Passport signature check (the mod then "
                         "exits ~2 s after launch with «application signature mismatch»)")
    args = ap.parse_args()

    src = os.path.abspath(args.src)
    if not os.path.isdir(src):
        print("ERROR: --src does not exist: %s" % src)
        return 2

    helper_path = install_helper(src, args.target_package, args.action_panel,
                                 args.action_speed_limit, args.mod_version)
    print("[helper] installed -> %s" % helper_path)
    if "ERROR" in helper_path:
        return 2

    failed = False

    h1 = hook_h1(src)
    if not h1:
        print("[H1] no implementers of BackgroundGuidancePanelDataHandler found")
        failed = True
    for path, res in h1:
        print("[H1] %-6s %s" % (res, os.path.relpath(path, src)))
        if res == "missing":
            failed = True

    if not args.no_h2:
        for path, res in hook_h2(src):
            print("[H2] %-6s %s" % (res, os.path.relpath(path, src)))
            if res in ("not found", "missing"):
                print("[H2] (diagnostic probe skipped — not fatal)")

    if not args.no_h3:
        for path, res in hook_h3(src):
            print("[H3] %-6s %s" % (res, os.path.relpath(path, src)))
            if res in ("not found", "missing"):
                print("[H3] (speed limit hook skipped — not fatal)")

    for path, res in hook_h5(src):
        print("[H5] %-6s %s" % (res, os.path.relpath(path, src)))
        if res in ("not found", "missing"):
            print("[H5] (foreground lanes hook skipped — background only)")

    if not args.keep_all_permissions:
        print("[PERM] %s" % strip_permissions(src, args.permission_keep_prefix))

    if not args.no_passport_guard:
        for path, res in hook_passport_guard(src):
            print("[H4] %-6s %s" % (res, os.path.relpath(path, src)))
            if res in ("not found", "missing .locals", "guard found outside a method"):
                failed = True

    print("\nDone. Now rebuild: apktool b %s -o out.apk" % src)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
