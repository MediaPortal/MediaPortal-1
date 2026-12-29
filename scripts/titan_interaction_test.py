#!/usr/bin/env python3
"""Real click, keyboard and live-stream checks for the MediaPortal Titan skin.

Unlike titan_visual_regression.py (which renders static fixture layouts), this
script drives a real portable MediaPortal 1.39 client with mouse and keyboard
messages and exercises the actual windows:

  * dialog_context_menu  - double/single click My Music, open the F9 context
                           menu dialog and close it with Escape.
  * global_search        - click My Plugins -> Search music, click Search
                           Phrase, type a query in the real virtual keyboard
                           dialog, submit it and check the rendered result list.
  * radio_live           - open My StreamRadio from My Plugins, click the live
                           SomaFM Groove Salad station, start playback and
                           verify BASS connects to the Icecast stream and the
                           elapsed time in the player bar advances.

Requirements (all on a Windows desktop session, never the production install):
  * --client points to a portable MediaPortal 1.39 x64 test client.
  * GUIGlobalSearch.dll and the default GUIMusic GlobalSearch plugin are
    available; the client enables "Search music". The script ensures the
    relevant plugins/sections are present in MediaPortal.xml when possible.
  * For radio_live: Streamradio (MyStreamRadio) is installed and enabled with
    the Titan skin, a station XML is configured and points at
    http://ice1.somafm.com/groovesalad-128-mp3. The script expects the station
    on the ninth tile of the Streamradio logo grid (6 AudioAddict folders +
    Icecast + Shoutcast + station).
  * A music database with a track matching the query "Input" is needed for the
    GlobalSearch result assertion (the local test fixtures use the 21 test
    tracks from the production MusicDatabaseV14.db3).
  * Internet access to ice1.somafm.com for the live radio check.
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
user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32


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
    if not found:
        return None, ""
    h, title, _ = max(found, key=lambda x: x[2])
    return h, title


def capture(hwnd, out_path):
    r = wt.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    w, hgt = r.right - r.left, r.bottom - r.top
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


def ensure_entry(xml_path: Path, section: str, name: str, value: str = "yes"):
    txt = xml_path.read_text(encoding="utf-8-sig", errors="replace")
    m = re.search(r'(<section name="' + re.escape(section) + r'">)(.*?)(</section>)', txt, re.S)
    if not m:
        return
    body = m.group(2)
    entry = f'<entry name="{name}">{value}</entry>'
    if f'name="{name}"' in body:
        body = re.sub(r'<entry name="' + re.escape(name) + r'">[^<]*</entry>', entry, body)
    else:
        body = body + "\n    " + entry + "\n  "
    xml_path.write_text(txt[:m.start(2)] + body + txt[m.end(2):], encoding="utf-8")


class InteractionClient:
    def __init__(self, client: Path, out_dir: Path):
        self.client = client
        self.out = out_dir
        self.skin = client / "data" / "skin" / "Titan"
        self.cfg = client / "data" / "MediaPortal.xml"
        self.log = client / "data" / "log" / "MediaPortal.log"
        self.backup = out_dir / "MediaPortal.xml.backup"
        self.proc = None
        self.hwnd = None
        self.client_w = 1936
        self.client_h = 1089
        self.origin_x = 8
        self.origin_y = 51
        self.user32 = user32

    def sync_skin(self):
        for r, _, fs in os.walk(SKIN_SRC):
            rel = os.path.relpath(r, SKIN_SRC)
            dst = self.skin if rel == "." else self.skin / rel
            dst.mkdir(parents=True, exist_ok=True)
            for f in fs:
                shutil.copy2(os.path.join(r, f), dst / f)
        cache = self.client / "data" / "cache" / "Titan"
        if cache.exists():
            shutil.rmtree(cache)

    def patch_config(self):
        if not self.backup.exists():
            shutil.copy2(self.cfg, self.backup)
        self.cfg.write_text(self.cfg.read_text(encoding="utf-8-sig", errors="replace"), encoding="utf-8")
        for sec, name, val in [
            ("pluginsdlls", "GUIGlobalSearch.dll", "yes"),
            ("pluginswindows", "MediaPortal.GUI.GlobalSearch.GUIGlobalMusicSearch", "yes"),
            ("pluginswindows", "MediaPortal.GUI.MyStreamRadio.GUIRadio", "yes"),
            ("plugins", "Search music", "yes"), ("home", "Search music", "yes"),
            ("myplugins", "Search music", "yes"),
            ("plugins", "StreamRadio", "yes"), ("myplugins", "StreamRadio", "yes"),
        ]:
            ensure_entry(self.cfg, sec, name, val)
        txt = self.cfg.read_text(encoding="utf-8-sig", errors="replace")
        for k, v in [("showlastactivemodule", "no"), ("lastactivemodule", "0"),
                     ("startbasichome", "yes")]:
            txt = re.sub(r'<entry name="' + k + r'">[^<]*</entry>',
                         f'<entry name="{k}">{v}</entry>', txt)
        self.cfg.write_text(txt, encoding="utf-8")

    def launch(self):
        close_mp(self.client)
        if self.log.exists():
            self.log.unlink()
        self.proc = subprocess.Popen([str(self.client / "MediaPortal.exe"), "/windowed"],
                                     cwd=str(self.client))
        t0 = time.time()
        ready = False
        while time.time() - t0 < 90:
            if self.proc.poll() is not None:
                break
            if self.log.exists() and "Main: Running" in self.log.read_text(encoding="utf-8", errors="replace"):
                ready = True
                break
            time.sleep(1)
        if not ready:
            raise RuntimeError("MediaPortal did not reach Main: Running")
        time.sleep(10)
        self.hwnd, _ = find_mp_window(self.proc.pid)
        if not self.hwnd:
            raise RuntimeError("MediaPortal window not found")
        self.bring_foreground()
        r = wt.RECT()
        cr = wt.RECT()
        user32.GetWindowRect(self.hwnd, ctypes.byref(r))
        user32.GetClientRect(self.hwnd, ctypes.byref(cr))
        pt = wt.POINT(0, 0)
        user32.ClientToScreen(self.hwnd, ctypes.byref(pt))
        self.client_w, self.client_h = cr.right, cr.bottom
        self.origin_x, self.origin_y = pt.x, pt.y

    def bring_foreground(self):
        u = user32
        u.ShowWindow(self.hwnd, 9)
        u.SetWindowPos(self.hwnd, -1, 0, 0, 0, 0, 0x0001 | 0x0002)
        time.sleep(0.3)
        fg = u.GetForegroundWindow()
        cur = kernel32.GetCurrentThreadId()
        fgt = u.GetWindowThreadProcessId(fg, 0)
        tgt = u.GetWindowThreadProcessId(self.hwnd, 0)
        u.AttachThreadInput(cur, fgt, True)
        u.AttachThreadInput(cur, tgt, True)
        u.BringWindowToTop(self.hwnd)
        u.SetForegroundWindow(self.hwnd)
        u.SetFocus(self.hwnd)
        u.AttachThreadInput(cur, fgt, False)
        u.AttachThreadInput(cur, tgt, False)
        time.sleep(0.8)

    def title(self):
        b = ctypes.create_unicode_buffer(256)
        user32.GetWindowTextW(self.hwnd, b, 256)
        return b.value

    def click(self, skin_x, skin_y, double=False):
        x = int(self.origin_x + skin_x * self.client_w / 1920)
        y = int(self.origin_y + skin_y * self.client_h / 1080)
        user32.SetCursorPos(x, y)
        time.sleep(0.25)
        for _ in range(2 if double else 1):
            user32.mouse_event(2, 0, 0, 0, 0)
            time.sleep(0.12)
            user32.mouse_event(4, 0, 0, 0, 0)
            time.sleep(0.7)

    def key(self, vk, wait=0.4):
        user32.PostMessageW.argtypes = [wt.HWND, wt.UINT, wt.WPARAM, wt.LPARAM]
        user32.PostMessageW(self.hwnd, 0x0100, vk, 0)
        time.sleep(0.1)
        user32.PostMessageW(self.hwnd, 0x0101, vk, 0)
        time.sleep(wait)

    def type_text(self, text):
        user32.PostMessageW.argtypes = [wt.HWND, wt.UINT, wt.WPARAM, wt.LPARAM]
        for ch in text:
            user32.PostMessageW(self.hwnd, 0x0102, ord(ch), 0)
            time.sleep(0.25)

    def capture(self, name):
        p = self.out / f"{name}.png"
        capture(self.hwnd, p)
        return p

    def log_text(self):
        return self.log.read_text(encoding="utf-8", errors="replace") if self.log.exists() else ""

    def close(self):
        close_mp(self.client)
        self.proc = None


def wait_title(c, needle, timeout=8):
    t0 = time.time()
    while time.time() - t0 < timeout:
        if needle.lower() in c.title().lower():
            return True
        time.sleep(0.4)
    return False


def region_diff(a_path, b_path, skin_box):
    """Changed fraction inside a skin-coordinate box between two captures."""
    a = Image.open(a_path).convert("RGB")
    b = Image.open(b_path).convert("RGB")
    if a.size != b.size:
        return 1.0
    # window chrome -> screenshot coordinates: title + menu at top, left border at x=8
    x0, y0, x1, y1 = skin_box
    scale_x = (a.size[0] - 16) / 1920.0
    scale_y = (a.size[1] - 67) / 1080.0
    box = (int(8 + x0 * scale_x), int(51 + y0 * scale_y),
           int(8 + x1 * scale_x), int(51 + y1 * scale_y))
    da = a.crop(box)
    db = b.crop(box)
    diff = ImageChops.difference(da, db).convert("L")
    total = diff.size[0] * diff.size[1]
    changed = sum(1 for px in diff.get_flattened_data() if px > 16)
    return changed / total if total else 0.0


def scenario_context_menu(c):
    c.launch()
    c.click(353, 582, double=True)  # My Music tile
    if not wait_title(c, "Music"):
        raise AssertionError(f"My Music did not open (title={c.title()})")
    c.key(0x78, wait=2.0)  # F9 context menu
    if not wait_title(c, "Context menu"):
        raise AssertionError(f"F9 context menu did not open (title={c.title()})")
    shot = c.capture("interaction_context_menu")
    c.key(0x1B, wait=1.5)  # Escape
    if "Context menu" in c.title():
        raise AssertionError("Escape did not close the context menu")
    log = c.log_text()
    return {"ok": True, "screenshot": str(shot),
            "log_evidence": [l for l in log.splitlines() if "Window:" in l][-3:]}


def scenario_global_search(c):
    c.launch()
    c.click(1575, 842, double=True)  # My Plugins tile
    if not wait_title(c, "My Plugins"):
        raise AssertionError(f"My Plugins did not open (title={c.title()})")
    c.click(1280, 338)  # Search music row (first list entry)
    if not wait_title(c, "Search music"):
        raise AssertionError(f"Search music did not open (title={c.title()})")
    empty = c.capture("interaction_search_empty")
    c.click(250, 299)  # Search Phrase button
    if not wait_title(c, "Virtual Standard Keyboard"):
        raise AssertionError(f"Virtual keyboard did not open (title={c.title()})")
    c.type_text("Input")
    typed = c.capture("interaction_search_keyboard")
    c.key(0x0D, wait=0.5)  # Done/accept search phrase
    # progress dialog runs and closes; notification would appear for no results
    t0 = time.time()
    while time.time() - t0 < 12:
        if "Search music" in c.title():
            break
        time.sleep(0.4)
    if "Search music" not in c.title():
        raise AssertionError(f"GlobalSearch did not return to results (title={c.title()})")
    time.sleep(1)
    results = c.capture("interaction_search_results")
    diff = region_diff(empty, results, (570, 270, 1790, 990))
    if diff <= 0.0005:
        raise AssertionError(f"GlobalSearch result list stayed empty (diff={diff:.6f})")
    log = c.log_text()
    if "GUIGlobalMusicSearch init" not in log:
        raise AssertionError("GlobalSearch plugin init missing in log")
    if "HandleListViewClick" in log and "NullReferenceException" in log:
        raise AssertionError("GlobalSearch logged a NullReferenceException")
    return {"ok": True, "result_region_changed": round(diff, 6),
            "screenshots": [str(empty), str(typed), str(results)],
            "log_evidence": [l for l in log.splitlines()
                              if "GUIDialogProgress" in l or "GUIGlobalMusicSearch init" in l][-4:]}


def scenario_radio_live(c):
    c.launch()
    c.click(1575, 842, double=True)  # My Plugins
    if not wait_title(c, "My Plugins"):
        raise AssertionError(f"My Plugins did not open (title={c.title()})")
    for _ in range(6):
        c.key(0x28, wait=0.35)  # Down to My StreamRadio
    c.key(0x0D, wait=0.5)
    if not wait_title(c, "StreamRadio"):
        raise AssertionError(f"StreamRadio did not open (title={c.title()})")
    stations = c.capture("interaction_radio_stations")
    c.click(1353, 402)  # SomaFM station tile (9th grid entry)
    time.sleep(0.5)
    c.key(0x0D, wait=0.5)  # play selected station
    # wait for live BASS stream connection
    t0 = time.time()
    connected = False
    while time.time() - t0 < 25:
        log = c.log_text()
        if "BASS: playback started" in log and "icy-name: Groove Salad" in log:
            connected = True
            break
        if "Error start playing" in log or "Could not play the stream" in log:
            break
        time.sleep(0.5)
    if not connected:
        raise AssertionError("Live stream did not start; log tail: " + " | ".join(c.log_text().splitlines()[-6:]))
    time.sleep(2)
    p1 = c.capture("interaction_radio_playing_1")
    time.sleep(10)
    p2 = c.capture("interaction_radio_playing_2")
    log = c.log_text()
    if "BASS: playback stopped" in log or "Stream ended" in log:
        raise AssertionError("Stream stopped before the second capture")
    elapsed_changed = region_diff(p1, p2, (0, 980, 900, 1080))
    if elapsed_changed <= 0.00005:
        raise AssertionError(f"Radio player bar did not advance (diff={elapsed_changed:.6f})")
    evidence = [l for l in log.splitlines()
                if any(k in l for k in ["BASS: playback started", "icy-name:", "BASS: File:",
                                        "BASS: Internet Stream. New Song"])]
    return {"ok": True, "elapsed_region_changed": round(elapsed_changed, 6),
            "screenshots": [str(stations), str(p1), str(p2)],
            "log_evidence": evidence[-8:]}


SCENARIOS = [
    ("dialog_context_menu", scenario_context_menu),
    ("global_search", scenario_global_search),
    ("radio_live", scenario_radio_live),
]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--client", required=True)
    ap.add_argument("--out", default=str(ROOT / "titan-interaction-output"))
    ap.add_argument("--scenario", action="append")
    args = ap.parse_args()
    client = Path(args.client)
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    if not (client / "MediaPortal.exe").exists() or not (client / "data" / "MediaPortal.xml").exists():
        print(f"MediaPortal client not found: {client}")
        return 1
    c = InteractionClient(client, out)
    c.sync_skin()
    c.patch_config()
    selected = set(args.scenario or [])
    results = {}
    ok = True
    try:
        for name, fn in SCENARIOS:
            if selected and name not in selected:
                continue
            try:
                res = fn(c)
            except Exception as e:
                res = {"ok": False, "error": str(e)}
            finally:
                c.close()
            results[name] = res
            ok &= bool(res.get("ok"))
            print(f"{name:22} {'PASS' if res.get('ok') else 'FAIL'} {json.dumps(res, ensure_ascii=False)}")
    finally:
        c.close()
        if c.backup.exists():
            shutil.copy2(c.backup, c.cfg)
    (out / "results.json").write_text(json.dumps(results, indent=1), encoding="utf-8")
    print("interaction tests:", "PASS" if ok else "FAIL")
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
