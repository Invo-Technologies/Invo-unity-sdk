#!/usr/bin/env python3
"""Packs Packages/com.invonetwork.unity-sdk into the .unitypackage of a GitHub release.

Needs no Unity. Unity's own export leaves out Samples~ (the Demo), and on a Mac it adds "._" files.

Usage: python3 Tools/Release/pack_unitypackage.py <out.unitypackage>
"""
import gzip
import io
import pathlib
import re
import sys
import tarfile

REPO = pathlib.Path(__file__).resolve().parents[2]
PACKAGE = REPO / "Packages" / "com.invonetwork.unity-sdk"


def add(tar, name, data):
    info = tarfile.TarInfo(name)
    info.size = len(data)
    info.mode = 0o644
    tar.addfile(info, io.BytesIO(data))


def main():
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    seen = {}
    with open(sys.argv[1], "wb") as out, gzip.GzipFile("", "wb", mtime=0, fileobj=out) as zipped, \
            tarfile.open(fileobj=zipped, mode="w", format=tarfile.USTAR_FORMAT) as tar:
        for meta in sorted(PACKAGE.rglob("*.meta")):
            asset = meta.with_suffix("")
            path = asset.relative_to(REPO).as_posix()
            if not asset.exists():
                raise SystemExit(f".meta without an asset: {path}")
            guid = re.search(r"^guid: ([0-9a-f]{32})\s*$", meta.read_text(encoding="utf-8"), re.M)[1]
            if guid in seen:
                raise SystemExit(f"the same guid twice: {path} and {seen[guid]}")
            seen[guid] = path
            if asset.is_file():
                add(tar, f"{guid}/asset", asset.read_bytes())
            add(tar, f"{guid}/asset.meta", meta.read_bytes())
            add(tar, f"{guid}/pathname", path.encode("utf-8"))
    print(f"Packed {len(seen)} assets into {sys.argv[1]}")


if __name__ == "__main__":
    main()
