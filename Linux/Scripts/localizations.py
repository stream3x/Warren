#!/usr/bin/env python3
"""Warren for Linux: which text still needs translating.

The Linux app reads the Mac translations (Resources/Localization), then Windows/Localization, then
Linux/Localization for text only the Linux app has. Keys are the English text. aliases.json swaps a
Windows sentence in the shared code for the one Linux uses.

    Linux/Scripts/localizations.py check          List keys each language is missing
    Linux/Scripts/localizations.py missing        Print the keys no other translation covers, as JSON
"""
import glob
import importlib.util
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.dirname(ROOT)
spec = importlib.util.spec_from_file_location("windows", os.path.join(REPO, "Windows", "Scripts", "localizations.py"))
sys.dont_write_bytecode = True
windows = importlib.util.module_from_spec(spec)
spec.loader.exec_module(windows)
OWN = os.path.join(ROOT, "Localization")


def sources():
    """The files the Linux app is built from: its own, and the shared ones it doesn't replace."""
    project = open(os.path.join(ROOT, "Warren.Core", "Warren.Core.csproj"), encoding="utf-8").read()
    replaced = {p.replace("\\", "/") for p in re.findall(r"\$\(Shared\)([\w\\]+\.cs)", project)}
    shared = os.path.join(REPO, "Windows", "Warren.Core")
    for base in (ROOT, shared):
        for path in glob.glob(os.path.join(base, "**", "*.cs"), recursive=True):
            if "/obj/" in path or "/bin/" in path or ".Tests" in path:
                continue
            if base == shared and os.path.relpath(path, shared) in replaced:
                continue
            yield path


def code_keys():
    aliases = json.load(open(os.path.join(OWN, "aliases.json"), encoding="utf-8"))
    keys = set(windows.EXTRA)
    for path in sources():
        for m in windows.CALL.finditer(open(path, encoding="utf-8").read()):
            key = windows.unescape(m.group(1))
            keys.add(aliases.get(key, key))
    return keys


def own_keys(code):
    path = os.path.join(OWN, f"{code}.json")
    if not os.path.exists(path):
        return set(), set()
    data = json.load(open(path, encoding="utf-8"))
    return set(data.get("strings", {})), set(data.get("plurals", {}))


def main():
    keys = code_keys()
    english = set().union(*(f("en")[1] for f in (windows.mac_keys, windows.win_keys, own_keys)))
    if (sys.argv[1:] or ["check"])[0] == "missing":
        have = set().union(*windows.mac_keys("ru"), *windows.win_keys("ru"))
        print(json.dumps(sorted(keys - have), ensure_ascii=False, indent=1))
        return
    bad = 0
    for code in windows.LANGUAGES:
        found = [f(code) for f in (windows.mac_keys, windows.win_keys, own_keys)]
        strings, plurals = (set().union(*(f[i] for f in found)) for i in (0, 1))
        missing = sorted(keys - strings - plurals)
        # A sentence with a count that English treats as plural must be plural here too.
        wrong = sorted(k for k in keys & english if k not in plurals)
        unused = sorted((found[2][0] | found[2][1]) - keys)
        bad += bool(missing or wrong or unused)
        for label, items in (("missing", missing), ("needs plural forms", wrong), ("not used any more", unused)):
            for k in items:
                print(f"{code}: {label}: {json.dumps(k, ensure_ascii=False)}")
    print("All languages complete." if bad == 0 else f"{bad} languages incomplete.")
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
