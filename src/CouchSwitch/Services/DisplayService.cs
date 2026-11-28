using System.Runtime.InteropServices;

namespace CouchSwitch.Services;

public record DisplayResolutionMode(int Width, int Height, int RefreshRate, bool IsNative = false)
{
    public override string ToString() => IsNative
        ? $"{Width} x {Height} @ {RefreshRate}Hz (Native Recommended)"
        : $"{Width} x {Height} @ {RefreshRate}Hz";
}

public record DisplayTargetItem(
    string Token,
    string FriendlyName,
    string DevicePath,
    bool IsCurrentlyActive,
    int NativeWidth,
    int NativeHeight,
    int NativeHz)
{
    public override string ToString() => NativeWidth > 0
        ? $"{FriendlyName} ({Token} — {NativeWidth}x{NativeHeight}@{NativeHz}Hz)"
        : $"{FriendlyName} ({Token})";
}

public class DisplayService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RATIONAL { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public RATIONAL refreshRate;
        public uint scanLineOrdering;
        [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_INFO { public PATH_SOURCE_INFO sourceInfo; public PATH_TARGET_INFO targetInfo; public uint flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)] public byte[] data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VIDEO_SIGNAL_INFO
    {
        public ulong pixelRate;
        public RATIONAL hSyncFreq;
        public RATIONAL vSyncFreq;
        public uint activeCx;
        public uint activeCy;
        public uint totalCx;
        public uint totalCy;
        public uint videoStandard;
        public uint scanLineOrdering;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TARGET_PREFERRED_MODE
    {
        public uint type; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_PREFERRED_MODE = 3
        public uint size;
        public LUID adapterId;
        public uint id;
        public uint width;
        public uint height;
        public VIDEO_SIGNAL_INFO targetVideoSignalInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SOURCE_DEVICE_NAME
    {
        public uint type; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_DEVICE_NAME = 1
        public uint size;
        public LUID adapterId;
        public uint id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TARGET_DEVICE_NAME
    {
        public uint type; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2
        public uint size;
        public LUID adapterId;
        public uint id;
        public uint flags;
        public uint outputTech;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH_INFO[] paths, ref uint numModes, [Out] MODE_INFO[] modes, IntPtr topo);
    [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint numPathArrayElements, [In] PATH_INFO[]? pathArray, uint numModeInfoArrayElements, IntPtr modeInfoArray, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DisplayConfigGetDeviceInfo(ref TARGET_DEVICE_NAME req);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TARGET_PREFERRED_MODE req);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DisplayConfigGetDeviceInfo(ref SOURCE_DEVICE_NAME req);
    [DllImport("user32.dll", CharSet = CharSet.Ansi)] private static extern int EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);
    [DllImport("user32.dll", CharSet = CharSet.Ansi)] private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    private const uint QDC_ALL_PATHS = 1;

    public List<DisplayTargetItem> GetAvailableDisplays()
    {
        var results = new Dictionary<string, DisplayTargetItem>(StringComparer.OrdinalIgnoreCase);
        if (GetDisplayConfigBufferSizes(QDC_ALL_PATHS, out uint np, out uint nm) != 0)
            return results.Values.ToList();

        var paths = new PATH_INFO[np];
        var modes = new MODE_INFO[nm];
        if (QueryDisplayConfig(QDC_ALL_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0)
            return results.Values.ToList();

        for (int i = 0; i < np; i++)
        {
            if (!paths[i].targetInfo.targetAvailable) continue;

            var tn = new TARGET_DEVICE_NAME
            {
                type = 2,
                size = (uint)Marshal.SizeOf<TARGET_DEVICE_NAME>(),
                adapterId = paths[i].targetInfo.adapterId,
                id = paths[i].targetInfo.id
            };
            if (DisplayConfigGetDeviceInfo(ref tn) != 0) continue;

            string token = ExtractHardwareToken(tn.monitorDevicePath, tn.monitorFriendlyDeviceName);
            if (string.IsNullOrWhiteSpace(token)) continue;

            bool active = (paths[i].flags & 1) != 0;
            string friendly = string.IsNullOrWhiteSpace(tn.monitorFriendlyDeviceName) ? token : tn.monitorFriendlyDeviceName;

            var (natW, natH, natHz) = QueryPreferredEdidMode(paths[i].targetInfo.adapterId, paths[i].targetInfo.id);
            if (active && natW > 0 && natH > 0)
            {
                var src = new SOURCE_DEVICE_NAME
                {
                    type = 1,
                    size = (uint)Marshal.SizeOf<SOURCE_DEVICE_NAME>(),
                    adapterId = paths[i].sourceInfo.adapterId,
                    id = paths[i].sourceInfo.id
                };
                if (DisplayConfigGetDeviceInfo(ref src) == 0 && !string.IsNullOrWhiteSpace(src.viewGdiDeviceName))
                {
                    int maxHz = QueryMaxRefreshAtResolution(src.viewGdiDeviceName, natW, natH);
                    if (maxHz > natHz) natHz = maxHz;
                }
            }

            if (!results.TryGetValue(token, out var existing) || (!existing.IsCurrentlyActive && active))
            {
                results[token] = new DisplayTargetItem(token, friendly, tn.monitorDevicePath ?? "", active, natW, natH, natHz);
            }
        }
        return results.Values.ToList();
    }

    public List<DisplayResolutionMode> GetSupportedModesForDisplay(string? matchToken)
    {
        var list = new List<DisplayResolutionMode>();
        int natW = 0, natH = 0, natHz = 0;
        string? gdiDevice = null;

        if (!string.IsNullOrWhiteSpace(matchToken) &&
            GetDisplayConfigBufferSizes(QDC_ALL_PATHS, out uint np, out uint nm) == 0)
        {
            var paths = new PATH_INFO[np];
            var modes = new MODE_INFO[nm];
            if (QueryDisplayConfig(QDC_ALL_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) == 0)
            {
                for (int i = 0; i < np; i++)
                {
                    if (!paths[i].targetInfo.targetAvailable) continue;

                    var tn = new TARGET_DEVICE_NAME
                    {
                        type = 2,
                        size = (uint)Marshal.SizeOf<TARGET_DEVICE_NAME>(),
                        adapterId = paths[i].targetInfo.adapterId,
                        id = paths[i].targetInfo.id
                    };
                    if (DisplayConfigGetDeviceInfo(ref tn) != 0) continue;

                    string combined = $"{tn.monitorFriendlyDeviceName} {tn.monitorDevicePath}";
                    if (!combined.Contains(matchToken, StringComparison.OrdinalIgnoreCase)) continue;

                    if (natW == 0)
                        (natW, natH, natHz) = QueryPreferredEdidMode(paths[i].targetInfo.adapterId, paths[i].targetInfo.id);

                    if ((paths[i].flags & 1) != 0)
                    {
                        var src = new SOURCE_DEVICE_NAME
                        {
                            type = 1,
                            size = (uint)Marshal.SizeOf<SOURCE_DEVICE_NAME>(),
                            adapterId = paths[i].sourceInfo.adapterId,
                            id = paths[i].sourceInfo.id
                        };
                        if (DisplayConfigGetDeviceInfo(ref src) == 0 && !string.IsNullOrWhiteSpace(src.viewGdiDeviceName))
                        {
                            gdiDevice = src.viewGdiDeviceName;
                            break;
                        }
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(gdiDevice))
        {
            int maxHzAtNat = natW > 0 && natH > 0 ? QueryMaxRefreshAtResolution(gdiDevice, natW, natH) : 0;
            if (maxHzAtNat > natHz) natHz = maxHzAtNat;

            var seen = new HashSet<(int W, int H, int Hz)>();
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            for (int idx = 0; EnumDisplaySettings(gdiDevice, idx, ref dm) != 0; idx++)
            {
                if (dm.dmBitsPerPel < 32 || (dm.dmDisplayFlags & 2) != 0) continue;
                if (dm.dmPelsWidth < 1280 || dm.dmPelsHeight < 720) continue;

                int normHz = dm.dmDisplayFrequency switch
                {
                    59 => 60,
                    119 => 120,
                    239 => 240,
                    _ => dm.dmDisplayFrequency
                };

                if (seen.Add((dm.dmPelsWidth, dm.dmPelsHeight, normHz)))
                {
                    bool isNat = dm.dmPelsWidth == natW && dm.dmPelsHeight == natH && Math.Abs(normHz - natHz) <= 2;
                    list.Add(new DisplayResolutionMode(dm.dmPelsWidth, dm.dmPelsHeight, normHz, isNat));
                }
            }
        }

        if (natW > 0 && natH > 0 && !list.Any(m => m.Width == natW && m.Height == natH && Math.Abs(m.RefreshRate - natHz) <= 2))
        {
            list.Add(new DisplayResolutionMode(natW, natH, natHz > 0 ? natHz : 60, IsNative: true));
        }

        // Standard fallback modes for TVs currently in standby (720p, 1080p, 1440p, 4K 60/120Hz)
        if (list.Count <= 1)
        {
            var fallbacks = new (int W, int H, int Hz)[]
            {
                (3840, 2160, 120),
                (3840, 2160, 60),
                (2560, 1440, 144),
                (2560, 1440, 120),
                (2560, 1440, 60),
                (1920, 1080, 240),
                (1920, 1080, 144),
                (1920, 1080, 120),
                (1920, 1080, 60),
                (1366, 768, 60),
                (1280, 720, 60)
            };

            foreach (var f in fallbacks)
            {
                if (!list.Any(m => m.Width == f.W && m.Height == f.H && m.RefreshRate == f.Hz))
                    list.Add(new DisplayResolutionMode(f.W, f.H, f.Hz));
            }
        }

        return list
            .OrderByDescending(m => m.IsNative)
            .ThenByDescending(m => (long)m.Width * m.Height)
            .ThenByDescending(m => m.RefreshRate)
            .ToList();
    }

    private static int QueryMaxRefreshAtResolution(string gdiDevice, int width, int height)
    {
        int maxHz = 0;
        var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        for (int idx = 0; EnumDisplaySettings(gdiDevice, idx, ref dm) != 0; idx++)
        {
            if (dm.dmBitsPerPel >= 32 && (dm.dmDisplayFlags & 2) == 0 &&
                dm.dmPelsWidth == width && dm.dmPelsHeight == height && dm.dmDisplayFrequency > maxHz)
            {
                maxHz = dm.dmDisplayFrequency;
            }
        }
        return maxHz;
    }

    private static (int Width, int Height, int Hz) QueryPreferredEdidMode(LUID adapterId, uint targetId)
    {
        var pref = new TARGET_PREFERRED_MODE
        {
            type = 3,
            size = (uint)Marshal.SizeOf<TARGET_PREFERRED_MODE>(),
            adapterId = adapterId,
            id = targetId
        };

        if (DisplayConfigGetDeviceInfo(ref pref) == 0 && pref.width > 0 && pref.height > 0)
        {
            int hz = 60;
            if (pref.targetVideoSignalInfo.vSyncFreq.Denominator > 0)
            {
                hz = (int)Math.Round((double)pref.targetVideoSignalInfo.vSyncFreq.Numerator / pref.targetVideoSignalInfo.vSyncFreq.Denominator);
                if (hz == 59) hz = 60;
                else if (hz == 119) hz = 120;
            }
            return ((int)pref.width, (int)pref.height, hz);
        }

        return (0, 0, 0);
    }

    public bool IsDisplayAvailable(string matchToken)
    {
        if (string.IsNullOrWhiteSpace(matchToken)) return false;
        return GetAvailableDisplays().Any(d =>
            d.Token.Contains(matchToken, StringComparison.OrdinalIgnoreCase) ||
            d.FriendlyName.Contains(matchToken, StringComparison.OrdinalIgnoreCase) ||
            d.DevicePath.Contains(matchToken, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsDisplayCurrentlyActive(string? matchToken)
    {
        if (string.IsNullOrWhiteSpace(matchToken)) return false;
        return GetAvailableDisplays().Any(d =>
            d.IsCurrentlyActive &&
            (d.Token.Contains(matchToken, StringComparison.OrdinalIgnoreCase) ||
             d.FriendlyName.Contains(matchToken, StringComparison.OrdinalIgnoreCase) ||
             d.DevicePath.Contains(matchToken, StringComparison.OrdinalIgnoreCase)));
    }

    public async Task<bool> SwitchExclusiveAsync(string matchToken, int width, int height, int targetHz, bool isExternalFallback)
    {
        return await Task.Run(() =>
        {
            int rc = -1;
            if (!string.IsNullOrWhiteSpace(matchToken) &&
                GetDisplayConfigBufferSizes(QDC_ALL_PATHS, out uint np, out uint nm) == 0)
            {
                var paths = new PATH_INFO[np];
                var modes = new MODE_INFO[nm];
                if (QueryDisplayConfig(QDC_ALL_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) == 0)
                {
                    for (int i = 0; i < np; i++)
                    {
                        if (!paths[i].targetInfo.targetAvailable || paths[i].sourceInfo.id != 0) continue;

                        var tn = new TARGET_DEVICE_NAME
                        {
                            type = 2,
                            size = (uint)Marshal.SizeOf<TARGET_DEVICE_NAME>(),
                            adapterId = paths[i].targetInfo.adapterId,
                            id = paths[i].targetInfo.id
                        };
                        DisplayConfigGetDeviceInfo(ref tn);
                        string combined = $"{tn.monitorFriendlyDeviceName} {tn.monitorDevicePath}";
                        if (combined.Contains(matchToken, StringComparison.OrdinalIgnoreCase))
                        {
                            var single = new PATH_INFO[1];
                            single[0] = paths[i];
                            single[0].flags = 1; // DISPLAYCONFIG_PATH_ACTIVE
                            single[0].sourceInfo.modeInfoIdx = 0xFFFFFFFF;
                            single[0].targetInfo.modeInfoIdx = 0xFFFFFFFF;
                            single[0].targetInfo.refreshRate = new RATIONAL { Numerator = (uint)Math.Max(24, targetHz), Denominator = 1 };

                            rc = SetDisplayConfig(1, single, 0, IntPtr.Zero, 0x000006A0);
                            if (rc != 0) rc = SetDisplayConfig(1, single, 0, IntPtr.Zero, 0x000004A0);
                            break;
                        }
                    }
                }
            }

            if (rc != 0)
            {
                rc = SetDisplayConfig(0, null, 0, IntPtr.Zero, isExternalFallback ? 0x00000088u : 0x00000081u);
            }

            // Wait for HDMI/DisplayPort link training & apply exact resolution AND refresh rate (e.g. 300Hz, not 59Hz!)
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Thread.Sleep(900);
                ApplyResolution(width, height, targetHz);
                if (IsResolutionAndRefreshLocked(width, height, targetHz))
                {
                    // Re-verify once more after 800ms in case DisplayPort HPD pulse tried to revert back to 60Hz
                    Thread.Sleep(800);
                    if (!IsResolutionAndRefreshLocked(width, height, targetHz))
                        ApplyResolution(width, height, targetHz);
                    break;
                }
            }
            return rc == 0;
        });
    }

    public (int Width, int Height, int RefreshRate) GetCurrentMode()
    {
        var cur = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(null, -1, ref cur) != 0
            ? (cur.dmPelsWidth, cur.dmPelsHeight, cur.dmDisplayFrequency)
            : (0, 0, 0);
    }

    public int GetCurrentWidth() => GetCurrentMode().Width;

    private bool IsResolutionAndRefreshLocked(int width, int height, int targetHz)
    {
        var (curW, curH, curHz) = GetCurrentMode();
        if (curW != width || curH != height) return false;
        // Allow 1-2Hz fractional tolerance (e.g. 59Hz for 60Hz, 119Hz for 120Hz, 299/300Hz for 300Hz)
        return Math.Abs(curHz - targetHz) <= 2;
    }

    public int ApplyResolution(int width, int height, int targetHz)
    {
        var probe = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        var best = new DEVMODE();
        bool found = false;
        int bestDiff = int.MaxValue;

        for (int idx = 0; EnumDisplaySettings(null, idx, ref probe) != 0; idx++)
        {
            if (probe.dmPelsWidth == width && probe.dmPelsHeight == height && probe.dmBitsPerPel >= 32)
            {
                if ((probe.dmDisplayFlags & 2) != 0) continue; // skip interlaced
                int diff = Math.Abs(probe.dmDisplayFrequency - targetHz);
                if (!found || diff < bestDiff || (diff == bestDiff && probe.dmDisplayFrequency > best.dmDisplayFrequency))
                {
                    best = probe;
                    bestDiff = diff;
                    found = true;
                }
            }
        }

        if (found)
        {
            best.dmFields = 0x040000 | 0x080000 | 0x100000 | 0x400000;
            // Apply dynamically AND persist to registry (0x01 = CDS_UPDATEREGISTRY)
            int r = ChangeDisplaySettingsEx(null, ref best, IntPtr.Zero, 0x01, IntPtr.Zero);
            if (!IsResolutionAndRefreshLocked(width, height, best.dmDisplayFrequency))
            {
                r = ChangeDisplaySettingsEx(null, ref best, IntPtr.Zero, 0x00, IntPtr.Zero);
            }
            return r;
        }

        return -2;
    }

    private static string ExtractHardwareToken(string? devicePath, string? friendlyName)
    {
        if (!string.IsNullOrWhiteSpace(devicePath))
        {
            var parts = devicePath.Split('#');
            if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1]))
                return parts[1];
        }
        return friendlyName ?? "";
    }
}
