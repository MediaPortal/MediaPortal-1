#!/usr/bin/env python3
"""Visual smoke/regression checks for the MediaPortal Titan skin.

Requires a Windows desktop session with a local portable MediaPortal 1.39 test
client (--client). The script copies the repository skin into the client,
renders a fixed set of Titan screens/themes, captures screenshots via
PrintWindow and compares them to reference images.

Usage:
    python scripts/titan_visual_regression.py --client C:/OpenCode/titan-work-x64
    python scripts/titan_visual_regression.py --client C:/OpenCode/titan-work-x64 --update

Reference images are stored in scripts/titan_visual_baselines/.
Exit code 0 if all scenarios match, 1 otherwise.
"""
from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import re
import shutil
import subprocess
import sys
import time
from pathlib import Path

from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
SKIN_SRC = ROOT / "mediaportal" / "MediaPortal.Base" / "skin" / "Titan"
BASELINE_DIR = Path(__file__).resolve().parent / "titan_visual_baselines"

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32


def _process_exe(hwnd):
    pid = wt.DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    h = kernel32.OpenProcess(0x1000, False, pid.value)
    if not h:
        return ""
    try:
        buf = ctypes.create_unicode_buffer(1024)
        size = wt.DWORD(1024)
        return buf.value if kernel32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)) else ""
    finally:
        kernel32.CloseHandle(h)


def find_mp_window(pid):
    user32.SetProcessDPIAware()
    found = []

    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def cb(h, l):
        if user32.IsWindowVisible(h):
            p = wt.DWORD()
            user32.GetWindowThreadProcessId(h, ctypes.byref(p))
            if p.value == pid:
                b = ctypes.create_unicode_buffer(256)
                user32.GetWindowTextW(h, b, 256)
                if b.value.strip().lower().startswith("mediaportal"):
                    r = wt.RECT()
                    user32.GetWindowRect(h, ctypes.byref(r))
                    found.append((h, b.value, (r.right - r.left) * (r.bottom - r.top)))
        return True

    user32.EnumWindows(cb, 0)
    return found


def capture(hwnd, out_path):
    r = wt.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    w, hgt = r.right - r.left, r.bottom - r.top
    if w < 640 or hgt < 480:
        raise RuntimeError(f"unexpected MediaPortal window size {w}x{hgt}")
    hdc = user32.GetWindowDC(hwnd)
    memdc = gdi32.CreateCompatibleDC(hdc)
    bmp = gdi32.CreateCompatibleBitmap(hdc, w, hgt)
    gdi32.SelectObject(memdc, bmp)
    ok = user32.PrintWindow(hwnd, memdc, 2)

    class BITMAPINFOHEADER(ctypes.Structure):
        _fields_ = [("biSize", wt.DWORD), ("biWidth", wt.LONG), ("biHeight", wt.LONG),
                    ("biPlanes", wt.WORD), ("biBitCount", wt.WORD), ("biCompression", wt.DWORD),
                    ("biSizeImage", wt.DWORD), ("biXPelsPerMeter", wt.LONG), ("biYPelsPerMeter", wt.LONG),
                    ("biClrUsed", wt.DWORD), ("biClrImportant", wt.DWORD)]

    bih = BITMAPINFOHEADER()
    bih.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bih.biWidth = w
    bih.biHeight = -hgt
    bih.biPlanes = 1
    bih.biBitCount = 32
    buf = ctypes.create_string_buffer(w * hgt * 4)
    lines = gdi32.GetDIBits(memdc, bmp, 0, hgt, buf, ctypes.byref(bih), 0)
    img = Image.frombuffer("RGBA", (w, hgt), buf, "raw", "BGRA", 0, 1).convert("RGB")
    img.save(out_path, optimize=True)
    gdi32.DeleteObject(bmp)
    gdi32.DeleteDC(memdc)
    user32.ReleaseDC(hwnd, hdc)
    if not ok or lines == 0:
        raise RuntimeError("PrintWindow/GetDIBits failed")


def close_mp(client: Path):
    """Stop only MediaPortal/WatchDog processes launched from the given test client."""
    root = str(client.resolve()).rstrip("\\/").lower().replace("'", "''")
    ps = (
        "$root = '{root}'; "
        "Get-CimInstance Win32_Process -Filter \"Name='MediaPortal.exe' OR Name='WatchDog.exe'\" | "
        "Where-Object {{ $_.ExecutablePath -and $_.ExecutablePath.ToLower().StartsWith($root + '\\') }} | "
        "ForEach-Object {{ Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }}"
    ).format(root=root)
    subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True)
    time.sleep(1)


def patch_config(cfg_path: Path, skin_name: str, backup: Path):
    if not backup.exists():
        shutil.copy2(cfg_path, backup)
    txt = cfg_path.read_text(encoding="utf-8-sig", errors="replace")
    txt = re.sub(r'(<section name="skin">\s*<entry name="name">)[^<]*(</entry>)',
                 lambda m: m.group(1) + skin_name + m.group(2), txt, count=1)
    txt = re.sub(r'<entry name="showlastactivemodule">[^<]*</entry>',
                 '<entry name="showlastactivemodule">no</entry>', txt, count=1)
    txt = re.sub(r'<entry name="lastactivemodule">[^<]*</entry>',
                 '<entry name="lastactivemodule">0</entry>', txt, count=1)
    txt = re.sub(r'<entry name="startbasichome">[^<]*</entry>',
                 '<entry name="startbasichome">yes</entry>', txt, count=1)
    cfg_path.write_text(txt, encoding="utf-8")


def sample_radio(s: str) -> str:
    s = re.sub(r"<id>\d+</id>", "<id>35</id>", s, count=1)
    repl = {
        "#Radio.Listen.Channel": "Deutschlandfunk",
        "#Radio.Listen.Group": "Information",
        "#Radio.Listen.Title": "Sample Radio",
        "#Radio.Listen.Description": "Sample description text for the Titan radio playing now layout. This line checks wrapping and spacing.",
        "#Radio.Listen.Played": "01:23",
        "#Radio.Listen.Remaining": "-02:37",
        "#Radio.Listen.Start - #Radio.Listen.Stop": "20:00 - 21:00",
        "#Radio.Listen.Percentage": "48",
    }
    for a, b in repl.items():
        s = s.replace(a, b)
    return s


def sample_overlay(s: str) -> str:
    s = re.sub(r"<id>\d+</id>", "<id>35</id>", s, count=1)
    s = s.replace("+!window.isvisible(35)", "")
    for a, b in [("Player.HasVideo", "true"), ("Player.HasAudio", "true"),
                 ("Player.Playing", "true"), ("Player.Paused", "false"),
                 ("Player.Forwarding", "false"), ("Player.Rewinding", "false"),
                 ("#Play.Current.Thumb", "defaultAudioBig.png"),
                 ("#Play.Current.Title - #Play.Current.Artist", "Fixture Song - Fixture Artist"),
                 ("#Play.Current.Title", "Fixture Song"),
                 ("#currentplaytime", "0:42"), ("#currentremaining", "-2:18")]:
        s = s.replace(a, b)
    return s


def scenario_transform(name: str, skin_dir: Path, theme: str | None):
    target = None
    fn = None
    if name == "dialog_checklist":
        target, fn = "DialogCheckList.xml", lambda s: re.sub(r"<id>\d+</id>", "<id>35</id>", s, count=1)
    elif name == "dialog_preview":
        target, fn = "DialogPreview.xml", lambda s: re.sub(r"<id>\d+</id>", "<id>35</id>", s, count=1)
    elif name == "radio":
        target, fn = "RadioPlayingNow.xml", sample_radio
    elif name == "video_overlay":
        target, fn = "videoOverlay.xml", sample_overlay
    elif name == "music_overlay":
        target, fn = "musicOverlay.xml", sample_overlay
    if target:
        s = (SKIN_SRC / target).read_text(encoding="utf-8-sig")
        s = fn(s)
        # suppress the auto-hiding topbar so static render scenarios stay deterministic
        s = s.replace("<id>35</id>", "<id>35</id>\n  <disabletopbar>yes</disabletopbar>", 1)
        (skin_dir / "BasicHome.xml").write_text(s, encoding="utf-8")
    if theme:
        p = skin_dir / "SkinSettings.xml"
        s = p.read_text(encoding="utf-8-sig")
        s = re.sub(r'(<section name="theme">\s*<entry name="name">)[^<]*(</entry>)',
                   lambda m: m.group(1) + theme + m.group(2), s, count=1)
        p.write_text(s, encoding="utf-8")


def mask_dynamic(img: Image.Image, name: str):
    """Mask volatile top bar, clock/date and BasicHome Pulse status strip."""
    if not name.startswith("home_"):
        return img
    out = img.copy()
    w, h = out.size
    # Top bar + clock/date
    out.paste((0, 0, 0), (int(w * 0.30), 0, w, int(h * 0.16)))
    # Pulse weather/ticker/playback status text near the bottom
    out.paste((0, 0, 0), (int(w * 0.18), int(h * 0.88), int(w * 0.98), int(h * 0.98)))
    return out


def compare(cur_path: Path, base_path: Path, name: str):
    cur = Image.open(cur_path).convert("RGB")
    base = Image.open(base_path).convert("RGB")
    if cur.size != base.size:
        return False, {"error": f"size mismatch {cur.size} vs {base.size}"}
    cur_m = mask_dynamic(cur, name)
    base_m = mask_dynamic(base, name)
    diff = ImageChops.difference(cur_m, base_m)
    gray = diff.convert("L")
    changed = sum(1 for px in gray.get_flattened_data() if px > 16)
    total = gray.size[0] * gray.size[1]
    frac = changed / total
    hist = gray.histogram()
    mean = sum(i * n for i, n in enumerate(hist)) / total
    ok = frac <= 0.004 and mean <= 1.0
    return ok, {"changed_fraction": round(frac, 6), "mean_abs_diff": round(mean, 3),
                "changed_pixels": changed, "size": list(cur.size)}


SCENARIOS = [
    ("home_default", None),
    ("home_amber", "amber"),
    ("home_emerald", "emerald"),
    ("dialog_checklist", None),
    ("radio", None),
    ("video_overlay", None),
    ("music_overlay", None),
]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--client", required=True, help="portable MediaPortal client root")
    ap.add_argument("--update", action="store_true", help="write/update baseline images")
    ap.add_argument("--scenario", action="append", help="run only named scenario(s)")
    ap.add_argument("--out", default=str(ROOT / "titan-visual-output"))
    args = ap.parse_args()

    client = Path(args.client)
    exe = client / "MediaPortal.exe"
    log = client / "data" / "log" / "MediaPortal.log"
    cfg = client / "data" / "MediaPortal.xml"
    if not exe.exists() or not cfg.exists():
        print(f"MediaPortal client not found: {client}")
        return 1
    out_dir = Path(args.out)
    out_dir.mkdir(parents=True, exist_ok=True)
    BASELINE_DIR.mkdir(parents=True, exist_ok=True)
    config_backup = out_dir / "MediaPortal.xml.backup"
    close_mp(client)
    if config_backup.exists():
        config_backup.unlink()
    cache = client / "data" / "cache" / "Titan"
    if cache.exists():
        shutil.rmtree(cache)

    selected = set(args.scenario or [])
    scenarios = [s for s in SCENARIOS if not selected or s[0] in selected]
    results = {}
    overall_ok = True
    try:
        for name, theme in scenarios:
            close_mp(client)
            skin_dst = client / "data" / "skin" / "Titan"
            if skin_dst.exists():
                shutil.rmtree(skin_dst)
            shutil.copytree(SKIN_SRC, skin_dst)
            scenario_transform(name, skin_dst, theme)
            patch_config(cfg, "Titan", config_backup)
            if log.exists():
                log.unlink()
            env = os.environ.copy()
            proc = subprocess.Popen([str(exe), "/windowed"], cwd=str(client), env=env)
            t0 = time.time()
            ready = False
            while time.time() - t0 < 90:
                if proc.poll() is not None:
                    break
                if log.exists() and "Main: Running" in log.read_text(encoding="utf-8", errors="replace"):
                    ready = True
                    break
                time.sleep(1)
            if not ready:
                raise RuntimeError(f"{name}: MediaPortal did not reach Main: Running")
            time.sleep(10)
            wins = find_mp_window(proc.pid)
            if not wins:
                raise RuntimeError(f"{name}: MediaPortal window not found")
            hwnd = max(wins, key=lambda x: x[2])[0]
            shot = out_dir / f"{name}.png"
            capture(hwnd, shot)
            time.sleep(0.5)
            base = BASELINE_DIR / f"{name}.png"
            if args.update:
                shutil.copy2(shot, base)
                results[name] = {"updated": True, "file": str(shot)}
                print(f"{name:18} UPDATED -> {base}")
            else:
                if not base.exists():
                    raise RuntimeError(f"{name}: baseline missing; run with --update first")
                ok, details = compare(shot, base, name)
                results[name] = {"ok": ok, **details}
                print(f"{name:18} {'PASS' if ok else 'FAIL'} {details}")
                overall_ok &= ok
    finally:
        close_mp(client)
        if config_backup.exists():
            shutil.copy2(config_backup, cfg)
    (out_dir / "results.json").write_text(json.dumps(results, indent=1), encoding="utf-8")
    if not args.update:
        print("visual regression:", "PASS" if overall_ok else "FAIL")
    return 0 if (args.update or overall_ok) else 1


if __name__ == "__main__":
    raise SystemExit(main())
