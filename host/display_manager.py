"""Windows multi-display enumeration, DXGI output mapping, resolution switching, and layout manager."""
from __future__ import annotations

import ctypes
from ctypes import wintypes
import threading
import time
from typing import Optional

user32 = ctypes.windll.user32
dxgi = ctypes.windll.dxgi
try:
    dxva2 = ctypes.windll.dxva2
except Exception:
    dxva2 = None

# Ensure per-monitor DPI awareness v2 so all rects and coordinates are true physical pixels
try:
    user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
except Exception:
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        pass


DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001
DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004

ENUM_CURRENT_SETTINGS = 0xFFFFFFFF
DM_POSITION = 0x00000020
DM_PELSWIDTH = 0x00080000
DM_PELSHEIGHT = 0x00100000
DM_DISPLAYFREQUENCY = 0x00400000

CDS_UPDATEREGISTRY = 0x00000001
CDS_SET_PRIMARY = 0x00000010
CDS_NORESET = 0x10000000
DISP_CHANGE_SUCCESSFUL = 0


class DISPLAY_DEVICEW(ctypes.Structure):
    _fields_ = [
        ("cb", wintypes.DWORD),
        ("DeviceName", wintypes.WCHAR * 32),
        ("DeviceString", wintypes.WCHAR * 128),
        ("StateFlags", wintypes.DWORD),
        ("DeviceID", wintypes.WCHAR * 128),
        ("DeviceKey", wintypes.WCHAR * 128),
    ]


class POINTL(ctypes.Structure):
    _fields_ = [("x", wintypes.LONG), ("y", wintypes.LONG)]


class DEVMODEW(ctypes.Structure):
    _fields_ = [
        ("dmDeviceName", wintypes.WCHAR * 32),
        ("dmSpecVersion", wintypes.WORD),
        ("dmDriverVersion", wintypes.WORD),
        ("dmSize", wintypes.WORD),
        ("dmDriverExtra", wintypes.WORD),
        ("dmFields", wintypes.DWORD),
        ("dmPosition", POINTL),
        ("dmDisplayOrientation", wintypes.DWORD),
        ("dmDisplayFixedOutput", wintypes.DWORD),
        ("dmColor", ctypes.c_short),
        ("dmDuplex", ctypes.c_short),
        ("dmYResolution", ctypes.c_short),
        ("dmTTOption", ctypes.c_short),
        ("dmCollate", ctypes.c_short),
        ("dmFormName", wintypes.WCHAR * 32),
        ("dmLogPixels", wintypes.WORD),
        ("dmBitsPerPel", wintypes.DWORD),
        ("dmPelsWidth", wintypes.DWORD),
        ("dmPelsHeight", wintypes.DWORD),
        ("dmDisplayFlags", wintypes.DWORD),
        ("dmDisplayFrequency", wintypes.DWORD),
        ("dmICMMethod", wintypes.DWORD),
        ("dmICMIntent", wintypes.DWORD),
        ("dmMediaType", wintypes.DWORD),
        ("dmDitherType", wintypes.DWORD),
        ("dmReserved1", wintypes.DWORD),
        ("dmReserved2", wintypes.DWORD),
        ("dmPanningWidth", wintypes.DWORD),
        ("dmPanningHeight", wintypes.DWORD),
    ]


class GUID(ctypes.Structure):
    _fields_ = [
        ("Data1", wintypes.DWORD),
        ("Data2", wintypes.WORD),
        ("Data3", wintypes.WORD),
        ("Data4", ctypes.c_ubyte * 8),
    ]


class LUID(ctypes.Structure):
    _fields_ = [("LowPart", wintypes.DWORD), ("HighPart", wintypes.LONG)]


class DISPLAYCONFIG_RATIONAL(ctypes.Structure):
    _fields_ = [("Numerator", wintypes.UINT), ("Denominator", wintypes.UINT)]


class DISPLAYCONFIG_PATH_SOURCE_INFO(ctypes.Structure):
    _fields_ = [
        ("adapterId", LUID),
        ("id", wintypes.UINT),
        ("modeInfoIdx", wintypes.UINT),
        ("statusFlags", wintypes.UINT),
    ]


class DISPLAYCONFIG_PATH_TARGET_INFO(ctypes.Structure):
    _fields_ = [
        ("adapterId", LUID),
        ("id", wintypes.UINT),
        ("modeInfoIdx", wintypes.UINT),
        ("outputTechnology", wintypes.UINT),
        ("rotation", wintypes.UINT),
        ("scaling", wintypes.UINT),
        ("refreshRate", DISPLAYCONFIG_RATIONAL),
        ("scanLineOrdering", wintypes.UINT),
        ("targetAvailable", wintypes.BOOL),
        ("statusFlags", wintypes.UINT),
    ]


class DISPLAYCONFIG_PATH_INFO(ctypes.Structure):
    _fields_ = [
        ("sourceInfo", DISPLAYCONFIG_PATH_SOURCE_INFO),
        ("targetInfo", DISPLAYCONFIG_PATH_TARGET_INFO),
        ("flags", wintypes.UINT),
    ]


class DISPLAYCONFIG_SOURCE_MODE(ctypes.Structure):
    _fields_ = [
        ("width", wintypes.UINT),
        ("height", wintypes.UINT),
        ("pixelFormat", wintypes.UINT),
        ("position", POINTL),
    ]


class DISPLAYCONFIG_MODE_INFO_UNION(ctypes.Union):
    _fields_ = [("sourceMode", DISPLAYCONFIG_SOURCE_MODE), ("pad", ctypes.c_byte * 48)]


class DISPLAYCONFIG_MODE_INFO(ctypes.Structure):
    _fields_ = [
        ("infoType", wintypes.UINT),
        ("id", wintypes.UINT),
        ("adapterId", LUID),
        ("u", DISPLAYCONFIG_MODE_INFO_UNION),
    ]


class DISPLAYCONFIG_DEVICE_INFO_HEADER(ctypes.Structure):
    _fields_ = [
        ("type", wintypes.UINT),
        ("size", wintypes.UINT),
        ("adapterId", LUID),
        ("id", wintypes.UINT),
    ]


class DISPLAYCONFIG_SOURCE_DEVICE_NAME(ctypes.Structure):
    _fields_ = [
        ("header", DISPLAYCONFIG_DEVICE_INFO_HEADER),
        ("viewGdiDeviceName", wintypes.WCHAR * 32),
    ]


class RECT(ctypes.Structure):
    _fields_ = [
        ("left", wintypes.LONG),
        ("top", wintypes.LONG),
        ("right", wintypes.LONG),
        ("bottom", wintypes.LONG),
    ]


class PHYSICAL_MONITOR(ctypes.Structure):
    _fields_ = [
        ("hPhysicalMonitor", wintypes.HANDLE),
        ("szPhysicalMonitorDescription", wintypes.WCHAR * 128),
    ]


class MONITORINFOEXW(ctypes.Structure):
    _fields_ = [
        ("cbSize", wintypes.DWORD),
        ("rcMonitor", RECT),
        ("rcWork", RECT),
        ("dwFlags", wintypes.DWORD),
        ("szDevice", wintypes.WCHAR * 32),
    ]


class DXGI_ADAPTER_DESC1(ctypes.Structure):
    _fields_ = [
        ("Description", wintypes.WCHAR * 128),
        ("VendorId", wintypes.UINT),
        ("DeviceId", wintypes.UINT),
        ("SubSysId", wintypes.UINT),
        ("Revision", wintypes.UINT),
        ("DedicatedVideoMemory", ctypes.c_size_t),
        ("DedicatedSystemMemory", ctypes.c_size_t),
        ("SharedSystemMemory", ctypes.c_size_t),
        ("AdapterLuid", LUID),
        ("Flags", wintypes.UINT),
    ]


class DXGI_OUTPUT_DESC(ctypes.Structure):
    _fields_ = [
        ("DeviceName", wintypes.WCHAR * 32),
        ("DesktopCoordinates", RECT),
        ("AttachedToDesktop", wintypes.BOOL),
        ("Rotation", wintypes.UINT),
        ("Monitor", wintypes.HMONITOR),
    ]


user32.EnumDisplayDevicesW.restype = wintypes.BOOL
user32.EnumDisplayDevicesW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, ctypes.POINTER(DISPLAY_DEVICEW), wintypes.DWORD]
user32.EnumDisplaySettingsW.restype = wintypes.BOOL
user32.EnumDisplaySettingsW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, ctypes.POINTER(DEVMODEW)]
user32.ChangeDisplaySettingsExW.restype = wintypes.LONG
user32.ChangeDisplaySettingsExW.argtypes = [
    wintypes.LPCWSTR, ctypes.POINTER(DEVMODEW), wintypes.HWND, wintypes.DWORD, ctypes.c_void_p
]


def _vcall(obj: ctypes.c_void_p, idx: int, restype, argtypes, *args):
    vt = ctypes.cast(obj, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
    fn = ctypes.WINFUNCTYPE(restype, ctypes.c_void_p, *argtypes)(vt[idx])
    return fn(obj, *args)


def enumerate_dxgi_outputs() -> dict[str, dict]:
    """Map GDI device name (e.g. \\\\.\\DISPLAY18) -> DXGI adapter_idx and output_idx."""
    iid = GUID(0x770AAE78, 0xF26F, 0x4DBA, (ctypes.c_ubyte * 8)(0xA8, 0x29, 0x25, 0x3C, 0x83, 0xD1, 0xB3, 0x87))
    factory = ctypes.c_void_p()
    hr = dxgi.CreateDXGIFactory1(ctypes.byref(iid), ctypes.byref(factory))
    if hr != 0 or not factory:
        return {}

    result: dict[str, dict] = {}
    try:
        adapter_idx = 0
        while True:
            adapter = ctypes.c_void_p()
            r = _vcall(
                factory, 12, ctypes.c_long, [wintypes.UINT, ctypes.POINTER(ctypes.c_void_p)],
                adapter_idx, ctypes.byref(adapter)
            )
            if r != 0 or not adapter:
                break
            try:
                adesc = DXGI_ADAPTER_DESC1()
                _vcall(adapter, 10, ctypes.c_long, [ctypes.POINTER(DXGI_ADAPTER_DESC1)], ctypes.byref(adesc))
                out_idx = 0
                while True:
                    out = ctypes.c_void_p()
                    ro = _vcall(
                        adapter, 7, ctypes.c_long, [wintypes.UINT, ctypes.POINTER(ctypes.c_void_p)],
                        out_idx, ctypes.byref(out)
                    )
                    if ro != 0 or not out:
                        break
                    try:
                        od = DXGI_OUTPUT_DESC()
                        _vcall(out, 7, ctypes.c_long, [ctypes.POINTER(DXGI_OUTPUT_DESC)], ctypes.byref(od))
                        result[od.DeviceName] = {
                            "adapter_idx": adapter_idx,
                            "output_idx": out_idx,
                            "adapter_desc": adesc.Description,
                            "attached": bool(od.AttachedToDesktop),
                            "rect": [
                                od.DesktopCoordinates.left,
                                od.DesktopCoordinates.top,
                                od.DesktopCoordinates.right,
                                od.DesktopCoordinates.bottom,
                            ],
                        }
                    finally:
                        _vcall(out, 2, wintypes.ULONG, [])
                    out_idx += 1
            finally:
                _vcall(adapter, 2, wintypes.ULONG, [])
            adapter_idx += 1
    finally:
        _vcall(factory, 2, wintypes.ULONG, [])
    return result


class DisplayManager:
    """Controls virtual and physical Windows displays and coordinates dual-screen layouts."""

    def __init__(self) -> None:
        self._lock = threading.RLock()
        self._layout_mode = "lr"  # lr, rl, tb, bt
        self._detached_physical: list[str] = []
        self._saved_topology = None  # tuple(paths_copy, modes_copy) before privacy mode

    def get_layout_mode(self) -> str:
        return self._layout_mode

    def set_layout_mode(self, mode: str) -> None:
        if mode in ("lr", "rl", "tb", "bt"):
            self._layout_mode = mode

    @staticmethod
    def _enum_modes(device_name: str) -> list[dict]:
        seen: set[tuple[int, int, int]] = set()
        dm = DEVMODEW()
        dm.dmSize = ctypes.sizeof(DEVMODEW)
        idx = 0
        while user32.EnumDisplaySettingsW(device_name, idx, ctypes.byref(dm)):
            idx += 1
            if dm.dmBitsPerPel == 32 and dm.dmPelsWidth >= 640 and dm.dmPelsHeight >= 480:
                seen.add((int(dm.dmPelsWidth), int(dm.dmPelsHeight), int(dm.dmDisplayFrequency)))
        return [
            {"width": w, "height": h, "hz": hz}
            for (w, h, hz) in sorted(seen, key=lambda x: (x[0] * x[1], x[0], x[2]), reverse=True)
        ]

    def list_displays(self, include_inactive: bool = False) -> list[dict]:
        with self._lock:
            dxgi_map = enumerate_dxgi_outputs()
            items: list[dict] = []
            idx = 0
            while True:
                dd = DISPLAY_DEVICEW()
                dd.cb = ctypes.sizeof(DISPLAY_DEVICEW)
                if not user32.EnumDisplayDevicesW(None, idx, ctypes.byref(dd), 0):
                    break
                idx += 1
                active = bool(dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP)
                if not active and not include_inactive:
                    continue
                mon = DISPLAY_DEVICEW()
                mon.cb = ctypes.sizeof(DISPLAY_DEVICEW)
                mon_name = ""
                mon_id = ""
                if user32.EnumDisplayDevicesW(dd.DeviceName, 0, ctypes.byref(mon), 0):
                    mon_name = mon.DeviceString
                    mon_id = mon.DeviceID

                dm = DEVMODEW()
                dm.dmSize = ctypes.sizeof(DEVMODEW)
                x = y = w = h = hz = 0
                if active and user32.EnumDisplaySettingsW(dd.DeviceName, ENUM_CURRENT_SETTINGS, ctypes.byref(dm)):
                    x = int(dm.dmPosition.x)
                    y = int(dm.dmPosition.y)
                    w = int(dm.dmPelsWidth)
                    h = int(dm.dmPelsHeight)
                    hz = int(dm.dmDisplayFrequency)

                dinfo = dxgi_map.get(dd.DeviceName, {})
                is_parsec = ("Parsec" in dd.DeviceString) or ("PSCCDD0" in mon_id)
                is_virtual = is_parsec or ("Virtual" in dd.DeviceString) or ("Idd" in dd.DeviceString)
                items.append({
                    "device_name": dd.DeviceName,
                    "adapter": dd.DeviceString,
                    "monitor_name": mon_name or dd.DeviceString,
                    "monitor_id": mon_id,
                    "active": active,
                    "primary": bool(dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE),
                    "is_parsec": is_parsec,
                    "is_virtual": is_virtual,
                    "x": x,
                    "y": y,
                    "width": w,
                    "height": h,
                    "hz": hz,
                    "dxgi_adapter_idx": dinfo.get("adapter_idx"),
                    "dxgi_output_idx": dinfo.get("output_idx"),
                    "modes": self._enum_modes(dd.DeviceName) if active else [],
                })
            return items

    def get_active_super_screens(self, prefer_parsec: bool = True) -> list[dict]:
        """Return ordered list of active displays prioritizing Parsec VDD virtual displays."""
        all_active = self.list_displays(include_inactive=False)
        parsec = [d for d in all_active if d["is_parsec"]]
        if prefer_parsec and parsec:
            others = [d for d in all_active if not d["is_parsec"]]
            # If 2 Parsec screens exist, return those 2; if 1 exists + 1 other virtual, include it
            if len(parsec) >= 2:
                return sorted(parsec, key=lambda d: (0 if d["primary"] else 1, d["x"], d["y"], d["device_name"]))
            virtual_others = [d for d in others if d["is_virtual"]]
            combined = parsec + virtual_others
            if len(combined) >= 2:
                return combined[:2]
            return parsec + others
        return sorted(all_active, key=lambda d: (0 if d["primary"] else 1, d["x"], d["y"], d["device_name"]))

    def attach_parsec_displays(self, target_count: int = 2) -> list[dict]:
        """Ensure newly plugged Parsec VDD displays are attached to desktop with valid positions."""
        with self._lock:
            # Wait briefly for Windows PnP to expose new Parsec monitors
            for _ in range(15):
                all_devs = self.list_displays(include_inactive=True)
                parsec_all = [d for d in all_devs if d["is_parsec"]]
                parsec_active = [d for d in parsec_all if d["active"]]
                if len(parsec_active) >= target_count:
                    return parsec_active
                # Check if Parsec device exists with modes even if not attached
                attached_any = False
                for d in parsec_all:
                    if not d["active"]:
                        modes = self._enum_modes(d["device_name"])
                        if modes:
                            # Attach at default 1920x1080@60 or first available
                            pref = next((m for m in modes if m["width"] == 1920 and m["height"] == 1080 and m["hz"] == 60), modes[0])
                            dm = DEVMODEW()
                            dm.dmSize = ctypes.sizeof(DEVMODEW)
                            dm.dmFields = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY
                            dm.dmPelsWidth = pref["width"]
                            dm.dmPelsHeight = pref["height"]
                            dm.dmDisplayFrequency = pref["hz"]
                            dm.dmPosition.x = 3840
                            dm.dmPosition.y = 0
                            user32.ChangeDisplaySettingsExW(
                                d["device_name"], ctypes.byref(dm), None, CDS_UPDATEREGISTRY | CDS_NORESET, None
                            )
                            attached_any = True
                if attached_any:
                    user32.ChangeDisplaySettingsExW(None, None, None, 0, None)
                    time.sleep(0.35)
                else:
                    time.sleep(0.2)
            return [d for d in self.list_displays(include_inactive=False) if d["is_parsec"]]

    def _find_best_mode(self, device_name: str, width: int, height: int, hz: int) -> Optional[DEVMODEW]:
        dm = DEVMODEW()
        dm.dmSize = ctypes.sizeof(DEVMODEW)
        exact = None
        same_res: list[tuple[int, DEVMODEW]] = []
        idx = 0
        while user32.EnumDisplaySettingsW(device_name, idx, ctypes.byref(dm)):
            idx += 1
            if dm.dmBitsPerPel != 32:
                continue
            if dm.dmPelsWidth == width and dm.dmPelsHeight == height:
                copy_dm = DEVMODEW()
                ctypes.memmove(ctypes.byref(copy_dm), ctypes.byref(dm), ctypes.sizeof(DEVMODEW))
                if hz <= 0 or dm.dmDisplayFrequency == hz:
                    exact = copy_dm
                    break
                same_res.append((int(dm.dmDisplayFrequency), copy_dm))
        if exact is not None:
            return exact
        if same_res:
            # Prefer nearest >= requested, else highest available
            ge = [item for item in same_res if item[0] >= hz]
            if ge:
                return min(ge, key=lambda x: x[0])[1]
            return max(same_res, key=lambda x: x[0])[1]
        return None

    def set_display_mode(
        self,
        device_name: str,
        width: int,
        height: int,
        hz: int = 60,
        partner_device: Optional[str] = None,
        layout_mode: Optional[str] = None,
    ) -> dict:
        with self._lock:
            dm = self._find_best_mode(device_name, int(width), int(height), int(hz))
            if dm is None:
                avail = self._enum_modes(device_name)
                return {
                    "ok": False,
                    "error": f"Resolution {width}x{height}@{hz} is not available on {device_name}",
                    "available_modes": avail[:20],
                }

            cur = DEVMODEW()
            cur.dmSize = ctypes.sizeof(DEVMODEW)
            user32.EnumDisplaySettingsW(device_name, ENUM_CURRENT_SETTINGS, ctypes.byref(cur))

            dm.dmPosition = cur.dmPosition
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_POSITION
            res = user32.ChangeDisplaySettingsExW(
                device_name, ctypes.byref(dm), None, CDS_UPDATEREGISTRY | CDS_NORESET, None
            )
            if res != DISP_CHANGE_SUCCESSFUL:
                return {"ok": False, "error": f"ChangeDisplaySettingsExW returned {res}"}

            if partner_device:
                self._apply_pair_positions_locked(
                    device_name, partner_device,
                    int(dm.dmPelsWidth), int(dm.dmPelsHeight),
                    layout_mode or self._layout_mode,
                    anchor_first=True,
                )

            commit = user32.ChangeDisplaySettingsExW(None, None, None, 0, None)
            if commit != DISP_CHANGE_SUCCESSFUL:
                return {"ok": False, "error": f"Commit display settings returned {commit}"}

            time.sleep(0.2)
            return {
                "ok": True,
                "device_name": device_name,
                "width": int(dm.dmPelsWidth),
                "height": int(dm.dmPelsHeight),
                "hz": int(dm.dmDisplayFrequency),
            }

    def _apply_pair_positions_locked(
        self,
        dev_a: str,
        dev_b: str,
        w_a: Optional[int],
        h_a: Optional[int],
        layout: str,
        anchor_first: bool = False,
        primary_dev: Optional[str] = None,
    ) -> None:
        dm_a = DEVMODEW()
        dm_a.dmSize = ctypes.sizeof(DEVMODEW)
        dm_b = DEVMODEW()
        dm_b.dmSize = ctypes.sizeof(DEVMODEW)
        if not user32.EnumDisplaySettingsW(dev_a, ENUM_CURRENT_SETTINGS, ctypes.byref(dm_a)):
            return
        if not user32.EnumDisplaySettingsW(dev_b, ENUM_CURRENT_SETTINGS, ctypes.byref(dm_b)):
            return

        wa = w_a or int(dm_a.dmPelsWidth)
        ha = h_a or int(dm_a.dmPelsHeight)
        wb = int(dm_b.dmPelsWidth)
        hb = int(dm_b.dmPelsHeight)

        # Keep primary display at (0, 0) where possible
        if primary_dev == dev_b:
            pos_b = (0, 0)
            if layout == "lr":
                pos_a = (-wa, 0)
            elif layout == "rl":
                pos_a = (wb, 0)
            elif layout == "tb":
                pos_a = (0, -ha)
            else:
                pos_a = (0, hb)
        else:
            pos_a = (0, 0)
            if layout == "lr":
                pos_b = (wa, 0)
            elif layout == "rl":
                pos_b = (-wb, 0)
            elif layout == "tb":
                pos_b = (0, ha)
            else:
                pos_b = (0, -hb)

        if not anchor_first:
            dm_a.dmPosition.x, dm_a.dmPosition.y = pos_a
            dm_a.dmFields = DM_POSITION
            flags_a = CDS_UPDATEREGISTRY | CDS_NORESET | (CDS_SET_PRIMARY if primary_dev == dev_a else 0)
            user32.ChangeDisplaySettingsExW(dev_a, ctypes.byref(dm_a), None, flags_a, None)

        dm_b.dmPosition.x, dm_b.dmPosition.y = pos_b
        dm_b.dmFields = DM_POSITION
        flags_b = CDS_UPDATEREGISTRY | CDS_NORESET | (CDS_SET_PRIMARY if primary_dev == dev_b else 0)
        user32.ChangeDisplaySettingsExW(dev_b, ctypes.byref(dm_b), None, flags_b, None)

    def apply_dual_layout(self, dev_a: str, dev_b: str, layout: str = "lr", primary_index: int = 0) -> dict:
        with self._lock:
            self.set_layout_mode(layout)
            primary_dev = dev_a if primary_index == 0 else dev_b
            self._apply_pair_positions_locked(
                dev_a, dev_b, None, None, self._layout_mode, anchor_first=False, primary_dev=primary_dev
            )
            commit = user32.ChangeDisplaySettingsExW(None, None, None, 0, None)
            time.sleep(0.2)
            return {"ok": commit == DISP_CHANGE_SUCCESSFUL, "code": int(commit), "layout": self._layout_mode}

    @staticmethod
    def _ddc_power_monitors(target_devices: set[str], power_mode: int) -> None:
        """Send DDC/CI VCP 0xD6 (Display Power Mode: 1=On, 4=Standby, 5=Off) to physical monitors."""
        if not dxva2 or not target_devices:
            return
        try:
            MON_ENUM_PROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HMONITOR, wintypes.HDC, ctypes.POINTER(RECT), wintypes.LPARAM)

            def _cb(hmon, _hdc, _lprect, _lparam):
                mi = MONITORINFOEXW()
                mi.cbSize = ctypes.sizeof(MONITORINFOEXW)
                if user32.GetMonitorInfoW(hmon, ctypes.byref(mi)) and mi.szDevice in target_devices:
                    cnt = wintypes.DWORD(0)
                    if dxva2.GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, ctypes.byref(cnt)) and cnt.value > 0:
                        arr = (PHYSICAL_MONITOR * cnt.value)()
                        if dxva2.GetPhysicalMonitorsFromHMONITOR(hmon, cnt.value, arr):
                            for pm in arr:
                                dxva2.SetVCPFeature(pm.hPhysicalMonitor, 0xD6, power_mode)
                            dxva2.DestroyPhysicalMonitors(cnt.value, arr)
                return True

            user32.EnumDisplayMonitors(None, None, MON_ENUM_PROC(_cb), 0)
        except Exception:
            pass

    @staticmethod
    def _query_active_config():
        QDC_ONLY_ACTIVE_PATHS = 2
        np = wintypes.UINT(0)
        nm = wintypes.UINT(0)
        if user32.GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, ctypes.byref(np), ctypes.byref(nm)) != 0:
            return None, None
        paths = (DISPLAYCONFIG_PATH_INFO * np.value)()
        modes = (DISPLAYCONFIG_MODE_INFO * nm.value)()
        if user32.QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ctypes.byref(np), paths, ctypes.byref(nm), modes, None) != 0:
            return None, None
        return paths, modes

    @staticmethod
    def _path_gdi_name(path: DISPLAYCONFIG_PATH_INFO) -> str:
        sn = DISPLAYCONFIG_SOURCE_DEVICE_NAME()
        sn.header.type = 1
        sn.header.size = ctypes.sizeof(sn)
        sn.header.adapterId = path.sourceInfo.adapterId
        sn.header.id = path.sourceInfo.id
        if user32.DisplayConfigGetDeviceInfo(ctypes.byref(sn)) == 0:
            return sn.viewGdiDeviceName
        return ""

    def set_privacy_mode(self, enabled: bool, keep_devices: list[str]) -> dict:
        """Detach non-virtual physical monitors cleanly via SetDisplayConfig + DDC/CI while keeping virtual super screens active."""
        SDC_APPLY = 0x00000080
        SDC_USE_DATABASE_CURRENT = 0x00000004
        SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020
        SDC_ALLOW_CHANGES = 0x00000400

        with self._lock:
            active = self.list_displays(include_inactive=False)
            keep_set = set(keep_devices)
            if enabled:
                if not any(d["device_name"] in keep_set for d in active):
                    return {"ok": False, "error": "Cannot enable privacy mode without at least one active virtual screen"}
                targets = [d for d in active if d["device_name"] not in keep_set and not d["is_virtual"]]
                if not targets:
                    return {"ok": True, "detached": [], "message": "Physical monitors are already off"}

                # Put physical monitors into hardware DPMS standby/off immediately if DDC/CI supported
                self._ddc_power_monitors({t["device_name"] for t in targets}, 5)

                paths, modes = self._query_active_config()
                if paths is not None and modes is not None:
                    # Save full topology before detaching physical monitors
                    if self._saved_topology is None:
                        saved_p = (DISPLAYCONFIG_PATH_INFO * len(paths))()
                        saved_m = (DISPLAYCONFIG_MODE_INFO * len(modes))()
                        ctypes.memmove(saved_p, paths, ctypes.sizeof(paths))
                        ctypes.memmove(saved_m, modes, ctypes.sizeof(modes))
                        self._saved_topology = (saved_p, saved_m)

                    kept = [p for p in paths if self._path_gdi_name(p) in keep_set]
                    if kept:
                        # Ensure at least one kept sourceMode sits at (0, 0) primary
                        has_origin = False
                        first_pos = None
                        for p in kept:
                            idx = p.sourceInfo.modeInfoIdx
                            if idx < len(modes) and modes[idx].infoType == 1:
                                pos = modes[idx].u.sourceMode.position
                                if first_pos is None:
                                    first_pos = (pos.x, pos.y)
                                if pos.x == 0 and pos.y == 0:
                                    has_origin = True
                        if not has_origin and first_pos is not None:
                            ox, oy = first_pos
                            for p in kept:
                                idx = p.sourceInfo.modeInfoIdx
                                if idx < len(modes) and modes[idx].infoType == 1:
                                    modes[idx].u.sourceMode.position.x -= ox
                                    modes[idx].u.sourceMode.position.y -= oy

                        kept_arr = (DISPLAYCONFIG_PATH_INFO * len(kept))(*kept)
                        ret = user32.SetDisplayConfig(
                            len(kept), kept_arr, len(modes), modes,
                            SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES
                        )
                        if ret == 0:
                            detached = [t["device_name"] for t in targets]
                            self._detached_physical = detached
                            return {"ok": True, "detached": detached, "method": "SetDisplayConfig"}

                # Fallback to ChangeDisplaySettingsExW if SetDisplayConfig did not apply
                if any(d["primary"] for d in targets):
                    first_keep = next(d for d in active if d["device_name"] in keep_set)
                    dm_p = DEVMODEW()
                    dm_p.dmSize = ctypes.sizeof(DEVMODEW)
                    user32.EnumDisplaySettingsW(first_keep["device_name"], ENUM_CURRENT_SETTINGS, ctypes.byref(dm_p))
                    dm_p.dmPosition.x = 0
                    dm_p.dmPosition.y = 0
                    dm_p.dmFields = DM_POSITION
                    user32.ChangeDisplaySettingsExW(
                        first_keep["device_name"], ctypes.byref(dm_p), None,
                        CDS_UPDATEREGISTRY | CDS_SET_PRIMARY, None
                    )
                detached = []
                for t in targets:
                    dm_off = DEVMODEW()
                    dm_off.dmSize = ctypes.sizeof(DEVMODEW)
                    dm_off.dmFields = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT
                    dm_off.dmPelsWidth = 0
                    dm_off.dmPelsHeight = 0
                    res = user32.ChangeDisplaySettingsExW(
                        t["device_name"], ctypes.byref(dm_off), None, CDS_UPDATEREGISTRY | CDS_NORESET, None
                    )
                    if res == DISP_CHANGE_SUCCESSFUL:
                        detached.append(t["device_name"])
                commit = user32.ChangeDisplaySettingsExW(None, None, None, 0, None)
                self._detached_physical = detached
                return {"ok": commit == DISP_CHANGE_SUCCESSFUL, "detached": detached, "method": "ChangeDisplaySettingsExW"}
            else:
                if self._saved_topology is not None:
                    sp, sm = self._saved_topology
                    ret = user32.SetDisplayConfig(
                        len(sp), sp, len(sm), sm,
                        SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES
                    )
                    self._saved_topology = None
                    restored = list(self._detached_physical)
                    self._detached_physical.clear()
                    return {"ok": ret == 0, "restored": restored, "code": int(ret), "method": "SavedTopology"}
                if not self._detached_physical:
                    return {"ok": True, "restored": []}
                ret = user32.SetDisplayConfig(0, None, 0, None, SDC_APPLY | SDC_USE_DATABASE_CURRENT | SDC_ALLOW_CHANGES)
                restored = list(self._detached_physical)
                self._detached_physical.clear()
                return {"ok": ret == 0, "restored": restored, "code": int(ret)}
