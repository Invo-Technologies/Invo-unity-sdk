#!/usr/bin/env python3
"""Lays the SDK out for the Unity Asset Store.

The Asset Store's standard format is plain assets under one root folder in Assets/. A UPM-shaped
package (package.json, Samples~) is declined unless the publisher is enrolled in UPM publishing.
This script copies Packages/com.invonetwork.unity-sdk into <project>/Assets/InvoSDK in that shape:

  Runtime/, Editor/, Plugins/      as they are, with their .meta files (GUIDs unchanged)
  Samples~/Demo                    -> Demo/
  package.json, Tests/             left out
  LICENSE.md                       left out: the store copy is under the Asset Store EULA
  README.md                        Tools/AssetStore/store-readme.md
  Third-Party Notices.txt          Tools/AssetStore/third-party-notices.txt (guideline 1.2.a)
  Documentation/Guide.md           the repository README, without its license section
  CHANGELOG.md                     the repository changelog, without the MIT LICENSE entry

Assets/InvoSDK/Resources (the developer's own settings and catalog) is never touched.

Usage: python Tools/AssetStore/stage.py <unity project folder>
"""
import hashlib
import pathlib
import shutil
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
PACKAGE = REPO / "Packages" / "com.invonetwork.unity-sdk"
ROOT_NAME = "InvoSDK"
KEEP = {"Resources", "Resources.meta"}          # the developer's own files
SKIP = {"package.json", "Tests", "Samples~",   # not part of the store layout
        "LICENSE.md", "Third-Party Notices.md"}
# Unity declines a package that carries its own license for the publisher's files: the store copy
# is under the Asset Store EULA (guideline 1.2.c). Third-party components are listed in
# "Third-Party Notices.txt" (guideline 1.2.a); the Inter font keeps its OFL.txt.
FORBIDDEN = ["released under the [mit license]", "released under the mit license", "license-mit",
             "(license)", "`license.md`", "mit `license`", "license.md"]
MAX_PATH = 150                                  # guideline 2.1.e, measured from "Assets/"

FOLDER_META = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""
TEXT_META = """fileFormatVersion: 2
guid: {guid}
TextScriptImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""
GUIDE_NOTE = """> **Asset Store install.** This is the full guide from the SDK's GitHub repository. With the
> Asset Store package the SDK is in `Assets/InvoSDK` (not `Packages/com.invonetwork.unity-sdk`),
> the demo is in `Assets/InvoSDK/Demo` (not a Package Manager sample), and the EditMode tests are
> not included. Everything else applies as written.

"""


def without(text, block, what):
    """Removes one exact block from a copied document, or stops if the source changed."""
    nl = "\r\n" if "\r\n" in text else "\n"
    block = block.replace("\n", nl)
    if text.count(block) != 1:
        raise SystemExit(f"stage.py: could not find the {what} to remove; update stage.py")
    return text.replace(block, "")


def guid_for(relative):
    """A stable GUID for a file that has no .meta in the repository."""
    return hashlib.md5(("invo-sdk-asset-store:" + relative).encode()).hexdigest()


def write_meta(path, template, relative):
    path.with_name(path.name + ".meta").write_text(template.format(guid=guid_for(relative)), encoding="utf-8", newline="\n")


def main():
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    project = pathlib.Path(sys.argv[1]).resolve()
    assets = project / "Assets"
    if not assets.is_dir():
        raise SystemExit(f"{project} is not a Unity project (no Assets folder)")
    dest = assets / ROOT_NAME
    dest.mkdir(exist_ok=True)

    for entry in dest.iterdir():
        if entry.name in KEEP:
            continue
        shutil.rmtree(entry) if entry.is_dir() else entry.unlink()

    for entry in PACKAGE.iterdir():
        if entry.name in SKIP or entry.name.removesuffix(".meta") in SKIP or entry.name in ("README.md", "README.md.meta"):
            continue
        target = dest / entry.name
        shutil.copytree(entry, target) if entry.is_dir() else shutil.copy2(entry, target)

    shutil.copytree(PACKAGE / "Samples~" / "Demo", dest / "Demo")
    write_meta(dest / "Demo", FOLDER_META, "Demo")

    shutil.copy2(REPO / "Tools" / "AssetStore" / "store-readme.md", dest / "README.md")
    shutil.copy2(PACKAGE / "README.md.meta", dest / "README.md.meta")

    docs = dest / "Documentation"
    docs.mkdir()
    write_meta(docs, FOLDER_META, "Documentation")
    guide = (REPO / "README.md").read_text(encoding="utf-8")
    guide = without(guide, '  <a href="#license"><img src="https://img.shields.io/badge/license-MIT-orange.svg" alt="License"></a>\n',
                    "license badge")
    guide = without(guide, "- [License](#license)\n", "license contents entry")
    guide = without(guide, "## License\n\nReleased under the [MIT License](LICENSE). Copyright (c) 2026 Invo Technologies.\n\n---\n\n",
                    "license section")
    (docs / "Guide.md").write_text(GUIDE_NOTE + guide, encoding="utf-8", newline="")
    write_meta(docs / "Guide.md", TEXT_META, "Documentation/Guide.md")

    changelog = (REPO / "CHANGELOG.md").read_text(encoding="utf-8")
    changelog = without(changelog, "- MIT `LICENSE` (repository root and package).\n", "MIT LICENSE changelog entry")
    changelog = changelog.replace("`Third-Party Notices.md`", "`Third-Party Notices.txt`")
    (dest / "CHANGELOG.md").write_text(changelog, encoding="utf-8", newline="")
    write_meta(dest / "CHANGELOG.md", TEXT_META, "CHANGELOG.md")

    shutil.copy2(REPO / "Tools" / "AssetStore" / "third-party-notices.txt", dest / "Third-Party Notices.txt")
    write_meta(dest / "Third-Party Notices.txt", TEXT_META, "Third-Party Notices.txt")

    if not (assets / (ROOT_NAME + ".meta")).exists():
        write_meta(dest, FOLDER_META, "")

    check(assets, dest)


def check(assets, dest):
    problems = []
    files = 0
    for path in sorted(dest.rglob("*")):
        relative = path.relative_to(assets.parent).as_posix()
        top = path.relative_to(dest).parts[0]
        if top in KEEP:
            continue
        if path.name == "package.json" or any(part.endswith("~") for part in path.parts):
            problems.append(f"UPM-only entry: {relative}")
        if len(relative) > MAX_PATH:
            problems.append(f"path over {MAX_PATH} characters: {relative}")
        if path.suffix == ".meta":
            if not path.with_suffix("").exists():
                problems.append(f".meta without an asset: {relative}")
            continue
        if not path.with_name(path.name + ".meta").exists():
            problems.append(f"asset without a .meta: {relative}")
        if path.is_file() and path.name.lower().startswith(("license", "licence", "copying")):
            problems.append(f"license file for the SDK's own code: {relative}")
        if path.is_file() and path.suffix in (".md", ".txt", ".cs") and path.name != "OFL.txt":
            text = path.read_text(encoding="utf-8", errors="replace").lower()
            for phrase in FORBIDDEN:
                if phrase in text:
                    problems.append(f"{relative} mentions {phrase!r} (the store copy is under the Asset Store EULA)")
        if path.is_file():
            files += 1
    if not (dest / "Third-Party Notices.txt").is_file():
        problems.append("Third-Party Notices.txt is missing")
    if problems:
        raise SystemExit("Staging failed:\n  " + "\n  ".join(problems))
    print(f"Staged {files} files under {dest}")


if __name__ == "__main__":
    main()
