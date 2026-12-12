#!/usr/bin/env python3
"""Warren's translations.

Translations live in Resources/Localization/<language>.lproj as Localizable.strings
(plain strings) and Localizable.stringsdict (sentences that change with a count).
English is the source language: the keys are the English text in the code.

    Scripts/localizations.py import <dir>   Write .lproj files from <dir>/<language>.json
                                            ({"strings": {...}, "plurals": {key: {category: text}}})
    Scripts/localizations.py check          List strings in the code that a language is missing
"""
import glob
import json
import os
import plistlib
import re
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LPROJ = os.path.join(ROOT, "Resources", "Localization")
PLACEHOLDER = re.compile(r"%(?:\d+\$)?(?:@|lld)")


def strings_escape(text):
    return text.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n")


def write_strings(path, strings):
    lines = [f'"{strings_escape(k)}" = "{strings_escape(v)}";' for k, v in sorted(strings.items())]
    with open(path, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")


def plural_entry(key, forms):
    """A stringsdict entry: the whole sentence varies with the count (the key's %lld)."""
    placeholders = PLACEHOLDER.findall(key)
    count_position = next(i for i, p in enumerate(placeholders, 1) if p.endswith("lld"))
    rule = {"NSStringFormatSpecTypeKey": "NSStringPluralRuleType", "NSStringFormatValueTypeKey": "lld"}
    rule.update(forms)
    if "other" not in rule:
        raise ValueError(f"no 'other' form for {key!r}")
    return {"NSStringLocalizedFormatKey": f"%{count_position}$#@count@", "count": rule}


def write_language(code, data):
    folder = os.path.join(LPROJ, f"{code}.lproj")
    os.makedirs(folder, exist_ok=True)
    if data.get("strings"):
        write_strings(os.path.join(folder, "Localizable.strings"), data["strings"])
    plurals = {k: plural_entry(k, forms) for k, forms in data.get("plurals", {}).items()}
    if plurals:
        with open(os.path.join(folder, "Localizable.stringsdict"), "wb") as f:
            plistlib.dump(plurals, f, sort_keys=True)


def code_keys():
    """Every translatable string in the code, as the Swift compiler sees it."""
    with tempfile.TemporaryDirectory() as out:
        subprocess.run(["swift", "build", "--build-path", os.path.join(out, "build"),
                        "-Xswiftc", "-emit-localized-strings",
                        "-Xswiftc", "-emit-localized-strings-path", "-Xswiftc", out],
                       cwd=ROOT, check=True, capture_output=True)
        keys = set()
        for path in glob.glob(os.path.join(out, "*.stringsdata")):
            for entries in json.load(open(path))["tables"].values():
                keys.update(e["key"] for e in entries)
    keys.discard("")
    return keys


def language_keys(folder):
    keys = set()
    strings = os.path.join(folder, "Localizable.strings")
    if os.path.exists(strings):
        with open(strings, encoding="utf-8") as f:
            for line in f:
                m = re.match(r'"((?:[^"\\]|\\.)*)" = ', line)
                if m:
                    keys.add(m.group(1).replace("\\n", "\n").replace('\\"', '"').replace("\\\\", "\\"))
    plurals = os.path.join(folder, "Localizable.stringsdict")
    if os.path.exists(plurals):
        keys.update(plistlib.load(open(plurals, "rb")).keys())
    return keys


def main():
    if len(sys.argv) == 3 and sys.argv[1] == "import":
        for path in sorted(glob.glob(os.path.join(sys.argv[2], "*.json"))):
            code = os.path.splitext(os.path.basename(path))[0]
            write_language(code, json.load(open(path, encoding="utf-8")))
            print(f"wrote {code}.lproj")
    elif len(sys.argv) == 2 and sys.argv[1] == "check":
        keys = code_keys()
        ok = True
        for folder in sorted(glob.glob(os.path.join(LPROJ, "*.lproj"))):
            code = os.path.basename(folder)[:-6]
            if code == "en":
                continue
            missing = sorted(keys - language_keys(folder))
            print(f"{code}: {len(missing)} missing" + (f", e.g. {missing[:3]}" if missing else ""))
            ok = ok and not missing
        sys.exit(0 if ok else 1)
    else:
        print(__doc__)
        sys.exit(2)


if __name__ == "__main__":
    main()
