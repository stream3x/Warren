#!/usr/bin/env python3
"""Packs a published Warren into a .deb and a .tar.gz, on any OS. Used by publish.sh.

    package.py <published folder> <x64|arm64> <version> <output folder>
"""
import io
import os
import sys
import tarfile
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACKAGING = os.path.join(ROOT, "Packaging")
ICON = os.path.join(ROOT, "Warren", "Assets", "Warren-256.png")
NOW = int(os.environ.get("SOURCE_DATE_EPOCH", time.time()))

# .NET loads these when it needs them, and their package names change with each release of a distribution.
ICU = " | ".join(f"libicu{v}" for v in (78, 77, 76, 75, 74, 73, 72, 71, 70, 69, 68, 67, 66))
DEPENDS = ["libc6 (>= 2.31)", "libgcc-s1", "libstdc++6", ICU, "libssl3t64 | libssl3 | libssl1.1", "ca-certificates",
           "libfontconfig1", "libx11-6", "libice6", "libsm6", "libxext6", "libxi6", "libxrandr2", "libxcursor1"]
RECOMMENDS = ["pkexec | policykit-1", "xdg-utils", "dbus-bin | dbus", "libglib2.0-bin"]


class Tar:
    """A tar whose files belong to root and have the right modes, whoever builds it."""

    def __init__(self, mode, fileobj):
        self.tar = tarfile.open(fileobj=fileobj, mode=mode, format=tarfile.GNU_FORMAT)
        self.folders = set()
        self.size = 0

    def _add(self, info, data=None):
        info.mtime = NOW
        info.uname = info.gname = "root"
        self.tar.addfile(info, io.BytesIO(data) if data is not None else None)

    def folder(self, path):
        parts = path.strip("/").split("/")
        for i in range(1, len(parts) + 1):
            name = "/".join(parts[:i])
            if not name or name in (".",) or name in self.folders:
                continue
            self.folders.add(name)
            info = tarfile.TarInfo(name)
            info.type, info.mode = tarfile.DIRTYPE, 0o755
            self._add(info)

    def data(self, path, data, mode=0o644):
        self.folder(os.path.dirname(path))
        info = tarfile.TarInfo(path)
        info.size, info.mode = len(data), mode
        self.size += len(data)
        self._add(info, data)

    def file(self, path, source, mode=0o644):
        with open(source, "rb") as f:
            self.data(path, f.read(), mode)

    def link(self, path, target):
        self.folder(os.path.dirname(path))
        info = tarfile.TarInfo(path)
        info.type, info.linkname, info.mode = tarfile.SYMTYPE, target, 0o777
        self._add(info)

    def tree(self, path, source):
        for base, folders, files in os.walk(source):
            folders.sort()
            for name in sorted(files):
                full = os.path.join(base, name)
                self.file(f"{path}/{os.path.relpath(full, source)}", full, 0o755 if name in ("Warren", "createdump") else 0o644)


def targz(app, arch, output):
    top = "dutydesk-warren"
    path = os.path.join(output, f"DutyDesk-Warren-Linux-{arch}.tar.gz")
    with open(path, "wb") as f:
        t = Tar("w:gz", f)
        t.file(f"{top}/install.sh", os.path.join(PACKAGING, "install.sh"), 0o755)
        t.file(f"{top}/dutydesk-warren.desktop", os.path.join(PACKAGING, "dutydesk-warren.desktop"))
        t.file(f"{top}/dutydesk-warren.png", ICON)
        t.tree(f"{top}/app", app)
        t.tar.close()
    return path


def deb(app, arch, version, output):
    debian = {"x64": "amd64", "arm64": "arm64"}[arch]
    body, head = io.BytesIO(), io.BytesIO()
    t = Tar("w:xz", body)
    t.tree("./usr/lib/dutydesk-warren", app)
    t.link("./usr/bin/dutydesk-warren", "../lib/dutydesk-warren/Warren")
    t.file("./usr/share/applications/dutydesk-warren.desktop", os.path.join(PACKAGING, "dutydesk-warren.desktop"))
    t.file("./usr/share/icons/hicolor/256x256/apps/dutydesk-warren.png", ICON)
    t.file("./usr/share/polkit-1/actions/pro.dutydesk.warren.policy", os.path.join(PACKAGING, "pro.dutydesk.warren.policy"))
    t.data("./usr/share/doc/dutydesk-warren/copyright", "DutyDesk Warren\nhttps://dutydesk.pro/\n\n© DutyDesk\n".encode())
    t.tar.close()
    control = "\n".join([
        "Package: dutydesk-warren", f"Version: {version}", f"Architecture: {debian}",
        "Maintainer: DutyDesk <noreply@dutydesk.pro>", f"Installed-Size: {t.size // 1024}",
        f"Depends: {', '.join(DEPENDS)}", f"Recommends: {', '.join(RECOMMENDS)}",
        "Section: utils", "Priority: optional", "Homepage: https://dutydesk.pro/warren",
        "Description: see what's using your disk and what's safe to remove",
        " Warren scans the whole system drive, groups what it finds, labels each item",
        " Safe, Review or Managed, and moves what you select to the Trash.", ""])
    c = Tar("w:xz", head)
    c.data("./control", control.encode())
    c.tar.close()
    path = os.path.join(output, f"dutydesk-warren_{version}_{debian}.deb")
    with open(path, "wb") as f:
        f.write(b"!<arch>\n")
        for name, data in (("debian-binary", b"2.0\n"), ("control.tar.xz", head.getvalue()), ("data.tar.xz", body.getvalue())):
            f.write(f"{name:<16}{NOW:<12}{0:<6}{0:<6}{'100644':<8}{len(data):<10}`\n".encode())
            f.write(data + (b"\n" if len(data) % 2 else b""))
    return path


app, arch, version, output = sys.argv[1:]
for made in (targz(app, arch, output), deb(app, arch, version, output)):
    print(f"  {made} ({os.path.getsize(made) / 1e6:.0f} MB)")
