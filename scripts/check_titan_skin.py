#!/usr/bin/env python3
"""Static contract checks for the MediaPortal Titan skin.

Checks:
- all XML files parse
- <import> and <include> targets exist
- literal texture/mask references exist under Media/ (case-insensitive)
- referenced fonts are defined in fonts.xml
- duplicate top-level window IDs are limited to the documented variants
- reference gaps of plugin-owned layouts (verbatim plugin MPE1 payloads) are
  listed in scripts/titan_plugin_layout_baseline.json and reported as
  documented warnings instead of errors
- optional --extended overlay (TitanExtended worktree or skin tree):
  validates its XML/assets together with Titan, checks theme versions and
  reports any file that would replace a stock Titan file

Exit code 0 on success, 1 on errors.
"""
from __future__ import annotations

import filecmp
import json
import os
import re
import sys
import xml.etree.ElementTree as ET

DEFAULT_SKIN = "mediaportal/MediaPortal.Base/skin/Titan"
ALLOWED_DUPLICATE_WINDOW_IDS = {"35", "510", "3005"}
TEXTURE_TAGS = {
    "texture", "textureFocus", "textureNoFocus", "textureCheckmark",
    "textureCheckmarkNoFocus",
}
FONT_TAGS = {"font", "font2", "labelFont", "fontFocus"}
BASELINE_FILE = os.path.join(
    os.path.dirname(os.path.abspath(__file__)), "titan_plugin_layout_baseline.json"
)


def load_plugin_layout_baseline() -> dict:
    if not os.path.exists(BASELINE_FILE):
        return {}
    try:
        with open(BASELINE_FILE, encoding="utf-8") as fh:
            return json.load(fh)
    except Exception as exc:  # noqa: BLE001
        print(f"baseline file unreadable: {exc}", file=sys.stderr)
        return {}


def apply_plugin_layout_baseline(errors: list[str], baseline: dict) -> tuple[list[str], list[tuple[str, str]]]:
    """Downgrade documented reference gaps of plugin-owned layouts to warnings."""
    layouts = {k.lower(): v for k, v in (baseline.get("plugin_layouts") or {}).items()}
    textures = {x.lower() for x in baseline.get("missing_textures") or []}
    masks = {x.lower() for x in baseline.get("missing_masks") or []}
    fonts = {x.lower() for x in baseline.get("missing_fonts") or []}
    imports = {x.replace("\\", "/").lower() for x in baseline.get("missing_imports") or []}
    duplicate_ids = baseline.get("duplicate_window_ids") or {}
    pat_file = re.compile(
        r"^(missing texture|missing mask texture|undefined font|missing import|missing include): "
        r"(.*) \(in (?:extended/)?([^)]+)\)$"
    )
    pat_dup = re.compile(r"^duplicate window id (\d+): (.*)$")
    kept: list[str] = []
    documented: list[tuple[str, str]] = []
    for err in errors:
        m = pat_file.match(err)
        if m:
            kind, val, filename = m.groups()
            origin = layouts.get(filename.lower())
            if origin:
                v = val.replace("\\", "/").lower()
                if ((kind == "missing texture" and v in textures)
                        or (kind == "missing mask texture" and v in masks)
                        or (kind == "undefined font" and v in fonts)
                        or (kind in ("missing import", "missing include") and v in imports)):
                    documented.append((err, origin))
                    continue
            kept.append(err)
            continue
        m = pat_dup.match(err)
        if m:
            wid, names = m.groups()
            files = sorted(x.strip() for x in names.split(","))
            if wid in duplicate_ids and sorted(duplicate_ids[wid]) == files:
                documented.append((err, "duplicate window id in plugin layouts"))
                continue
        kept.append(err)
    return kept, documented


def _rel(path: str, base: str) -> str:
    return os.path.relpath(path, base).replace("\\", "/")


def collect_overlay(path: str, errors: list[str]) -> dict[str, str]:
    """Return overlay files mapped to their Titan skin relative path.

    Accepts:
    - an upstream MediaPortal/TitanExtended worktree (extensions/, Themes/)
    - a built TitanExtended checkout (skin/Titan/)
    - a plain skin overlay directory
    """
    if not os.path.isdir(path):
        errors.append(f"extended directory not found: {path}")
        return {}
    files: dict[str, str] = {}
    duplicates: set[str] = set()

    def add(dest: str, source: str) -> None:
        key = dest.replace("\\", "/")
        if key.lower() in files:
            duplicates.add(key)
        else:
            files[key.lower()] = source

    ext_dir = os.path.join(path, "extensions")
    if os.path.isdir(ext_dir):
        for root, _, names in os.walk(ext_dir):
            for name in names:
                full = os.path.join(root, name)
                rel = _rel(full, ext_dir)
                parts = rel.split("/")
                low = [p.lower() for p in parts]
                if "media" in low:
                    idx = low.index("media")
                    add("Media/" + "/".join(parts[idx + 1:]), full)
                elif name.lower().endswith(".xml"):
                    add(name, full)
        themes_dir = os.path.join(path, "Themes")
        if os.path.isdir(themes_dir):
            for root, _, names in os.walk(themes_dir):
                for name in names:
                    full = os.path.join(root, name)
                    add("Themes/" + _rel(full, themes_dir), full)
    else:
        root_dir = path
        for possible in (os.path.join(path, "skin", "Titan"),
                         os.path.join(path, "tree", "skin", "Titan")):
            if os.path.isdir(possible):
                root_dir = possible
                break
        for root, _, names in os.walk(root_dir):
            for name in names:
                full = os.path.join(root, name)
                add(_rel(full, root_dir), full)
    for dup in sorted(duplicates):
        errors.append(f"duplicate extended file: {dup}")
    return files


def main() -> int:
    skin = DEFAULT_SKIN
    extended = None
    strict_baseline = False
    args = sys.argv[1:]
    while args:
        arg = args.pop(0)
        if arg == "--extended" and args:
            extended = args.pop(0)
        elif arg == "--strict-baseline":
            strict_baseline = True
        else:
            skin = arg
    errors: list[str] = []
    warnings: list[str] = []

    if not os.path.isdir(skin):
        print(f"skin directory not found: {skin}")
        return 1

    # Collect file maps (lower-case relative path -> actual path/source).
    core_files: dict[str, str] = {}
    for root, _, names in os.walk(skin):
        for name in names:
            full = os.path.join(root, name)
            core_files[_rel(full, skin).lower()] = full

    overlay_files: dict[str, str] = {}
    overlay_origin: dict[str, str] = {}
    if extended:
        for rel_low, source in collect_overlay(extended, errors).items():
            if rel_low in core_files:
                if filecmp.cmp(source, core_files[rel_low], shallow=False):
                    continue
                errors.append(f"extended file replaces stock file: {rel_low}")
            overlay_files[rel_low] = source
            overlay_origin[rel_low] = os.path.basename(source)

    media_index: set[str] = set()
    media_rel_index: set[str] = set()

    def add_media(rel: str) -> None:
        parts = rel.lower().split("/")
        if "media" in parts:
            idx = parts.index("media")
            tail = "/".join(parts[idx + 1:])
            media_index.add(os.path.basename(rel))
            media_rel_index.add(tail)

    for rel in set(core_files) | set(overlay_files):
        add_media(rel)

    fonts: set[str] = set()

    def add_fonts(path: str) -> None:
        if not os.path.exists(path):
            return
        root = ET.parse(path).getroot()
        for f in root.findall("font"):
            n = (f.findtext("name") or "").strip()
            if n:
                fonts.add(n.lower())

    fonts_path = os.path.join(skin, "fonts.xml")
    if not os.path.exists(fonts_path):
        errors.append("fonts.xml missing")
    else:
        add_fonts(fonts_path)
    if extended:
        for rel_low, source in overlay_files.items():
            if rel_low == "fonts.xml":
                add_fonts(source)

    # Core version for theme version checks.
    core_version = ""
    ref_path = os.path.join(skin, "references.xml")
    if os.path.exists(ref_path):
        ref_root = ET.parse(ref_path).getroot()
        skip = ref_root.find("skin")
        if skip is not None:
            core_version = (skip.findtext("version") or "").strip()

    all_paths_lower = set(core_files) | set(overlay_files)
    xml_entries: list[tuple[str, str, bool]] = []
    for rel_low, path in sorted(core_files.items()):
        if rel_low.endswith(".xml"):
            xml_entries.append((rel_low, path, False))
    for rel_low, path in sorted(overlay_files.items()):
        if rel_low.endswith(".xml"):
            xml_entries.append((rel_low, path, True))

    window_ids: dict[str, list[str]] = {}
    for rel_low, path, is_overlay in xml_entries:
        rel = rel_low if not is_overlay else "extended/" + rel_low
        try:
            root = ET.parse(path).getroot()
        except Exception as exc:  # noqa: BLE001
            errors.append(f"XML parse error: {rel}: {exc}")
            continue

        if os.path.dirname(rel_low) == "" and root.tag.lower() == "window":
            wid = (root.findtext("id") or "").strip()
            if wid:
                window_ids.setdefault(wid, []).append(rel)

        if is_overlay and re.match(r"themes/[^/]+/theme\.xml$", rel_low):
            tv = (root.findtext(".//version") or root.findtext("version") or "").strip()
            if core_version and tv != core_version:
                errors.append(f"theme version mismatch in {rel}: {tv} != Titan {core_version}")

        for elem in root.iter():
            tag = elem.tag.split("}")[-1]
            text = (elem.text or "").strip()
            if tag == "import" or tag == "include":
                name = text.replace("\\", "/")
                if not name:
                    continue
                base_dir = os.path.dirname(rel_low)
                candidates = [
                    os.path.normpath(os.path.join(base_dir, name)).replace("\\", "/").lower(),
                    os.path.normpath(name).replace("\\", "/").lower(),
                ]
                if not any(c in all_paths_lower for c in candidates):
                    errors.append(f"missing {tag}: {name} (in {rel})")
            elif tag in TEXTURE_TAGS:
                val = text.replace("\\", "/")
                if not val or val == "-" or any(ch in val for ch in "#$%{}") or val.startswith(("http:", "https:")):
                    continue
                check_name = val.lower()
                if check_name not in media_rel_index and os.path.basename(check_name) not in media_index:
                    errors.append(f"missing texture: {val} (in {rel})")
            elif tag in FONT_TAGS:
                val = text.strip()
                if not val or val == "-" or "#" in val:
                    continue
                if val.lower() not in fonts:
                    errors.append(f"undefined font: {val} (in {rel})")
            if elem.attrib.get("mask"):
                val = (elem.attrib.get("mask") or "").strip()
                if val and val != "-":
                    check_name = val.replace("\\", "/").lower()
                    if check_name not in media_rel_index and os.path.basename(check_name) not in media_index:
                        errors.append(f"missing mask texture: {val} (in {rel})")

    for wid, files in sorted(window_ids.items(), key=lambda kv: int(kv[0]) if kv[0].isdigit() else 0):
        if len(files) > 1:
            msg = f"duplicate window id {wid}: {', '.join(files)}"
            if wid in ALLOWED_DUPLICATE_WINDOW_IDS and all(not f.startswith("extended/") for f in files):
                warnings.append(msg)
            else:
                errors.append(msg)

    baseline = load_plugin_layout_baseline()
    documented: list[tuple[str, str]] = []
    if baseline and not strict_baseline:
        errors, documented = apply_plugin_layout_baseline(errors, baseline)

    print(f"skin: {skin}")
    if extended:
        print(f"extended: {extended} ({len(overlay_files)} files)")
    if strict_baseline:
        print("strict baseline: documented plugin layout gaps are reported as errors")
    print(f"xml files: {len(xml_entries)}; fonts: {len(fonts)}; media files: {len(media_index)}")
    print(f"allowed duplicate window ids: {len(ALLOWED_DUPLICATE_WINDOW_IDS)}")
    if documented:
        print(f"documented plugin layout gaps: {len(documented)} (scripts/titan_plugin_layout_baseline.json)")
    for w in warnings:
        print(f"WARN  {w}")
    for e, origin in documented:
        print(f"WARN  documented plugin layout gap ({origin}): {e}")
    for e in errors:
        print(f"ERROR {e}")
    print(f"result: {'FAIL' if errors else 'PASS'} ({len(errors)} errors, {len(warnings) + len(documented)} warnings)")
    return 1 if errors else 0


if __name__ == "__main__":
    raise SystemExit(main())
