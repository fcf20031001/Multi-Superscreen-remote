"""Privacy display manager & layout aligner for Apollo dual super-screens.

Modes:
  --status     Print JSON summary of active physical and virtual displays.
  --on         Wait briefly for SudoVDA virtual screen(s), turn off physical monitors,
               set virtual screen 1 as Primary (0,0) and align virtual screen 2 tightly.
  --auto-on    Same as --on, unless auto_privacy_off.flag exists.
  --off        Restore physical monitors immediately.
  --auto-off   Wait briefly and restore physical monitors only if no active stream/virtual screen remains.
  --toggle     Toggle between privacy ON and OFF (default when run with no arguments).
"""
from __future__ import annotations

import argparse
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import sys
import time
import urllib.request

sys.path.insert(0, str(Path(__file__).resolve().parent))
import display_manager as dm_mod  # noqa: E402
from display_manager import (  # noqa: E402
    CDS_NORESET,
    CDS_SET_PRIMARY,
    CDS_UPDATEREGISTRY,
    DEVMODEW,
    DM_DISPLAYFREQUENCY,
    DM_PELSHEIGHT,
    DM_PELSWIDTH,
    DM_POSITION,
    ENUM_CURRENT_SETTINGS,
    DisplayManager,
)

STATE_DIR = Path(r"C:\ProgramData\ApolloDual")
PHYS_SAVE = STATE_DIR / "physical_monitors.json"
AUTO_OFF_FLAG = STATE_DIR / "auto_privacy_off.flag"
LOG_PATH = STATE_DIR / "privacy.log"

user32 = ctypes.windll.user32

QDC_ALL_PATHS = 1
QDC_ONLY_ACTIVE_PATHS = 2
SDC_USE_DATABASE_CURRENT = 0x00000004
SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020
SDC_APPLY = 0x00000080
SDC_ALLOW_CHANGES = 0x00000400
DISPLAYCONFIG_PATH_ACTIVE = 0x00000001
DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF


def _log(msg: str) -> None:
    try:
        STATE_DIR.mkdir(parents=True, exist_ok=True)
        ts = time.strftime("%Y-%m-%d %H:%M:%S")
        with LOG_PATH.open("a", encoding="utf-8") as f:
            f.write(f"[{ts}] {msg}\n")
    except Exception:
        pass


def _is_virtual(d: dict) -> bool:
    adapter = (d.get("adapter") or "").lower()
    mon_id = (d.get("monitor_id") or "").lower()
    return (
        bool(d.get("is_virtual"))
        or "sudomaker" in adapter
        or "apollo" in adapter
        or "smkd1ce" in mon_id
    )


def _split_displays(dm: DisplayManager) -> tuple[list[dict], list[dict]]:
    active = dm.list_displays(include_inactive=False)
    virtuals = [d for d in active if _is_virtual(d)]
    physicals = [d for d in active if d["device_name"] not in {v["device_name"] for v in virtuals}]
    return physicals, virtuals


def _save_physical_layout(physicals: list[dict]) -> None:
    if not physicals:
        return
    try:
        STATE_DIR.mkdir(parents=True, exist_ok=True)
        data = [
            {
                "device_name": d["device_name"],
                "monitor_id": d["monitor_id"],
                "primary": d["primary"],
                "x": d["x"],
                "y": d["y"],
                "width": d["width"],
                "height": d["height"],
                "hz": d["hz"],
            }
            for d in physicals
        ]
        PHYS_SAVE.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
    except Exception as exc:
        _log(f"save_physical_layout failed: {exc}")


def _align_virtual_screens(virtuals: list[dict]) -> None:
    """Place virtual SuperScreen 1 at (0,0) Primary and SuperScreen 2 immediately to its right."""
    if not virtuals:
        return
    ordered = sorted(virtuals, key=lambda d: (0 if d["primary"] else 1, d["x"], d["device_name"]))
    need_update = False
    cur_x = 0
    for idx, d in enumerate(ordered):
        should_primary = idx == 0
        if d["x"] != cur_x or d["y"] != 0 or bool(d["primary"]) != should_primary:
            need_update = True
        cur_x += max(640, int(d["width"]))
    if not need_update:
        return

    cur_x = 0
    for idx, d in enumerate(ordered):
        dev = d["device_name"]
        mode = DEVMODEW()
        mode.dmSize = ctypes.sizeof(DEVMODEW)
        if not user32.EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ctypes.byref(mode)):
            continue
        mode.dmPosition.x = cur_x
        mode.dmPosition.y = 0
        mode.dmFields = DM_POSITION
        flags = CDS_UPDATEREGISTRY | CDS_NORESET
        if idx == 0:
            flags |= CDS_SET_PRIMARY
        user32.ChangeDisplaySettingsExW(dev, ctypes.byref(mode), None, flags, None)
        cur_x += max(640, int(d["width"]))
    user32.ChangeDisplaySettingsExW(None, None, None, 0, None)


def _restore_via_all_paths(dm: DisplayManager) -> int:
    """Query QDC_ALL_PATHS and activate any available inactive physical targets alongside active paths."""
    np_act = wintypes.UINT(0)
    nm_act = wintypes.UINT(0)
    active_paths = []
    modes_arr = None
    num_modes = 0
    if user32.GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, ctypes.byref(np_act), ctypes.byref(nm_act)) == 0:
        ap = (dm_mod.DISPLAYCONFIG_PATH_INFO * np_act.value)()
        am = (dm_mod.DISPLAYCONFIG_MODE_INFO * nm_act.value)()
        if user32.QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ctypes.byref(np_act), ap, ctypes.byref(nm_act), am, None) == 0:
            active_paths = list(ap[: np_act.value])
            modes_arr = am
            num_modes = nm_act.value

    active_tgts = {(p.targetInfo.adapterId.LowPart, p.targetInfo.adapterId.HighPart, p.targetInfo.id) for p in active_paths}
    used_srcs = {(p.sourceInfo.adapterId.LowPart, p.sourceInfo.adapterId.HighPart, p.sourceInfo.id) for p in active_paths}

    np_all = wintypes.UINT(0)
    nm_all = wintypes.UINT(0)
    if user32.GetDisplayConfigBufferSizes(QDC_ALL_PATHS, ctypes.byref(np_all), ctypes.byref(nm_all)) != 0:
        return -1
    all_p = (dm_mod.DISPLAYCONFIG_PATH_INFO * np_all.value)()
    all_m = (dm_mod.DISPLAYCONFIG_MODE_INFO * nm_all.value)()
    if user32.QueryDisplayConfig(QDC_ALL_PATHS, ctypes.byref(np_all), all_p, ctypes.byref(nm_all), all_m, None) != 0:
        return -2

    # Pick one clean path per available inactive target
    merged = list(active_paths)
    for p in all_p[: np_all.value]:
        if not p.targetInfo.targetAvailable:
            continue
        tk = (p.targetInfo.adapterId.LowPart, p.targetInfo.adapterId.HighPart, p.targetInfo.id)
        sk = (p.sourceInfo.adapterId.LowPart, p.sourceInfo.adapterId.HighPart, p.sourceInfo.id)
        if tk in active_tgts or sk in used_srcs:
            continue
        p.flags |= DISPLAYCONFIG_PATH_ACTIVE
        p.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID
        p.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID
        merged.append(p)
        active_tgts.add(tk)
        used_srcs.add(sk)

    if not merged:
        return -3
    merged_arr = (dm_mod.DISPLAYCONFIG_PATH_INFO * len(merged))(*merged)
    return int(
        user32.SetDisplayConfig(
            len(merged),
            merged_arr,
            num_modes,
            modes_arr if num_modes > 0 else None,
            SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES,
        )
    )


def _apply_saved_physical_positions() -> None:
    if not PHYS_SAVE.exists():
        return
    try:
        saved = json.loads(PHYS_SAVE.read_text(encoding="utf-8"))
    except Exception:
        return
    if not isinstance(saved, list) or not saved:
        return
    changed = False
    for entry in saved:
        dev = entry.get("device_name")
        if not dev:
            continue
        mode = DEVMODEW()
        mode.dmSize = ctypes.sizeof(DEVMODEW)
        if not user32.EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ctypes.byref(mode)):
            continue
        mode.dmPosition.x = int(entry.get("x", 0))
        mode.dmPosition.y = int(entry.get("y", 0))
        mode.dmPelsWidth = int(entry.get("width", mode.dmPelsWidth))
        mode.dmPelsHeight = int(entry.get("height", mode.dmPelsHeight))
        mode.dmDisplayFrequency = int(entry.get("hz", mode.dmDisplayFrequency))
        mode.dmFields = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY
        flags = CDS_UPDATEREGISTRY | CDS_NORESET
        if entry.get("primary"):
            flags |= CDS_SET_PRIMARY
        user32.ChangeDisplaySettingsExW(dev, ctypes.byref(mode), None, flags, None)
        changed = True
    if changed:
        user32.ChangeDisplaySettingsExW(None, None, None, 0, None)


def _is_apollo_streaming() -> bool:
    for port in (47989, 48989):
        try:
            with urllib.request.urlopen(f"http://127.0.0.1:{port}/serverinfo?uniqueid=0123456789ABCDEF", timeout=1.5) as resp:
                txt = resp.read().decode("utf-8", errors="ignore")
                if "<currentgame>0</currentgame>" not in txt and "<currentgame>" in txt:
                    return True
        except Exception:
            pass
    return False


def cmd_status() -> dict:
    dm = DisplayManager()
    physicals, virtuals = _split_displays(dm)
    return {
        "total": len(physicals) + len(virtuals),
        "physical_active": len(physicals),
        "virtual_active": len(virtuals),
        "privacy": len(virtuals) > 0 and len(physicals) == 0,
        "auto_privacy": not AUTO_OFF_FLAG.exists(),
        "physical_names": [d["device_name"] for d in physicals],
        "virtual_names": [
            {"device": d["device_name"], "w": d["width"], "h": d["height"], "hz": d["hz"], "primary": d["primary"], "x": d["x"]}
            for d in virtuals
        ],
    }


def cmd_on(auto: bool = False) -> dict:
    if auto and AUTO_OFF_FLAG.exists():
        return {"ok": True, "skipped": "auto_privacy_disabled"}
    dm = DisplayManager()
    physicals: list[dict] = []
    virtuals: list[dict] = []
    for _ in range(25):
        physicals, virtuals = _split_displays(dm)
        if virtuals:
            break
        time.sleep(0.4)

    if not virtuals:
        return {"ok": False, "error": "no_active_virtual_display"}

    if physicals:
        _save_physical_layout(physicals)
        keep = [v["device_name"] for v in virtuals]
        res = dm.set_privacy_mode(True, keep)
        _log(f"privacy_on keep={keep} res={res}")
        time.sleep(0.25)
        _, virtuals = _split_displays(dm)
        _align_virtual_screens(virtuals)
        return {"ok": bool(res.get("ok")), "res": res, "status": cmd_status()}

    _align_virtual_screens(virtuals)
    return {"ok": True, "already_privacy": True, "status": cmd_status()}


def cmd_off(auto: bool = False) -> dict:
    dm = DisplayManager()
    if auto:
        time.sleep(0.8)
        for _ in range(9):
            _, virtuals = _split_displays(dm)
            if not _is_apollo_streaming() and not virtuals:
                break
            time.sleep(0.5)
        _, virtuals = _split_displays(dm)
        if _is_apollo_streaming() or virtuals:
            _log(f"auto_off skipped: still streaming or virtuals={len(virtuals)}")
            return {"ok": True, "skipped": "still_active"}

    all_devs = dm.list_displays(include_inactive=True)
    dm._ddc_power_monitors({d["device_name"] for d in all_devs if not _is_virtual(d)}, 1)
    ret = user32.SetDisplayConfig(0, None, 0, None, SDC_APPLY | SDC_USE_DATABASE_CURRENT | SDC_ALLOW_CHANGES)
    time.sleep(0.35)
    physicals, _ = _split_displays(dm)
    expected = 1
    if PHYS_SAVE.exists():
        try:
            expected = max(1, len(json.loads(PHYS_SAVE.read_text(encoding="utf-8"))))
        except Exception:
            expected = 1
    if len(physicals) < expected:
        ret2 = _restore_via_all_paths(dm)
        _log(f"restore_via_all_paths ret={ret2}")
        time.sleep(0.35)
        _apply_saved_physical_positions()

    st = cmd_status()
    _log(f"privacy_off ret={ret} status={st}")
    return {"ok": st["physical_active"] > 0, "ret": int(ret), "status": st}


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--status", action="store_true")
    parser.add_argument("--on", action="store_true")
    parser.add_argument("--auto-on", action="store_true")
    parser.add_argument("--off", action="store_true")
    parser.add_argument("--auto-off", action="store_true")
    parser.add_argument("--toggle", action="store_true")
    args = parser.parse_args()

    if args.status:
        out = cmd_status()
    elif args.on:
        out = cmd_on(auto=False)
    elif args.auto_on:
        out = cmd_on(auto=True)
    elif args.off:
        out = cmd_off(auto=False)
    elif args.auto_off:
        out = cmd_off(auto=True)
    else:
        st = cmd_status()
        if st["physical_active"] > 0 and st["virtual_active"] > 0:
            out = cmd_on(auto=False)
        else:
            out = cmd_off(auto=False)

    print(json.dumps(out, ensure_ascii=False))


if __name__ == "__main__":
    main()
