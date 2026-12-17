#!/usr/bin/env python3
"""Warren for Windows: which text still needs translating.

The Windows app reads the Mac app's translations (Resources/Localization/<lang>.lproj) as they are,
plus Windows/Localization/<lang>.json for text only the Windows app has. Keys are the English text.

    Windows/Scripts/localizations.py check          List keys each language is missing
    Windows/Scripts/localizations.py keys           Print every key the Windows code uses, as JSON
    Windows/Scripts/localizations.py missing        Print the keys no Mac translation covers, as JSON
                                                    ({"strings": [...], "plurals": [...]})
"""
import glob
import json
import os
import plistlib
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.dirname(ROOT)
MAC = os.path.join(REPO, "Resources", "Localization")
WIN = os.path.join(ROOT, "Localization")
LANGUAGES = ["ar", "de", "es", "fr", "he", "it", "ja", "ko", "pt-BR", "ru", "uk", "zh-Hans"]
CALL = re.compile(r'L\.T\(\s*"((?:[^"\\]|\\.)*)"\s*[,)]')
# Keys built in code rather than written out.
EXTRA = ["%@ KB", "%@ MB", "%@ GB", "%@ TB", "%@ PB"]


def unescape(s):
    return bytes(s, "utf-8").decode("unicode_escape").encode("latin-1").decode("utf-8")


def code_keys():
    keys = set(EXTRA)
    for path in glob.glob(os.path.join(ROOT, "**", "*.cs"), recursive=True):
        if "/obj/" in path or "/bin/" in path or ".Tests" in path:
            continue
        with open(path, encoding="utf-8") as f:
            for m in CALL.finditer(f.read()):
                keys.add(unescape(m.group(1)))
    return keys


def mac_keys(code):
    strings, plurals = set(), set()
    folder = os.path.join(MAC, f"{code}.lproj")
    sp = os.path.join(folder, "Localizable.strings")
    if os.path.exists(sp):
        for line in open(sp, encoding="utf-8"):
            m = re.match(r'^"((?:[^"\\]|\\.)*)"\s*=', line)
            if m:
                strings.add(unescape(m.group(1)))
    dp = os.path.join(folder, "Localizable.stringsdict")
    if os.path.exists(dp):
        with open(dp, "rb") as f:
            plurals.update(plistlib.load(f).keys())
    return strings, plurals


def win_keys(code):
    path = os.path.join(WIN, f"{code}.json")
    if not os.path.exists(path):
        return set(), set()
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    return set(data.get("strings", {})), set(data.get("plurals", {}))


def main():
    command = sys.argv[1] if len(sys.argv) > 1 else "check"
    keys = code_keys()
    if command == "keys":
        print(json.dumps(sorted(keys), ensure_ascii=False, indent=1))
        return
    if command == "missing":
        s, p = mac_keys("ru")
        missing = sorted(k for k in keys if k not in s and k not in p)
        print(json.dumps(missing, ensure_ascii=False, indent=1))
        return
    en_plurals = mac_keys("en")[1] | win_keys("en")[1]
    bad = 0
    for code in LANGUAGES:
        ms, mp = mac_keys(code)
        ws, wp = win_keys(code)
        have = ms | mp | ws | wp
        missing = sorted(k for k in keys if k not in have)
        # A sentence with a count that English treats as plural must be plural here too.
        wrong = sorted(k for k in keys if k in en_plurals and k not in mp and k not in wp)
        if missing or wrong:
            bad += 1
            print(f"{code}: {len(missing)} missing" + (f", {len(wrong)} need plural forms" if wrong else ""))
            for k in missing[:200]:
                print("   ", json.dumps(k, ensure_ascii=False))
            for k in wrong:
                print("    plural:", json.dumps(k, ensure_ascii=False))
    print("All languages complete." if bad == 0 else f"{bad} languages incomplete.")
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
