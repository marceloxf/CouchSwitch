using System.Runtime.InteropServices;

namespace CouchSwitch.Services;

public record DisplayTargetItem(string Token, string FriendlyName, string DevicePath, bool IsCurrentlyActive)
{
    public override string ToString() => $"{FriendlyName} ({Token})";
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TARGET_DEVICE_NAME
    {
        public uint type;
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

            if (!results.TryGetValue(token, out var existing) || (!existing.IsCurrentlyActive && active))
            {
                results[token] = new DisplayTargetItem(token, friendly, tn.monitorDevicePath ?? "", active);
            }
        }
        return results.Values.ToList();
    }

    public bool IsDisplayAvailable(string matchToken)
    {
        if (string.IsNullOrWhiteSpace(matchToken)) return false;
        return GetAvailableDisplays().Any(d =>
            d.Token.Contains(matchToken, StringComparison.OrdinalIgnoreCase) ||
            d.FriendlyName.Contains(matchToken, StringComparison.OrdinalIgnoreCase) ||
            d.DevicePath.Contains(matchToken, StringComparison.OrdinalIgnoreCase));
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

            for (int attempt = 0; attempt < 4; attempt++)
            {
                Thread.Sleep(1000);
                int resRc = ApplyResolution(width, height, targetHz);
                if (resRc == 0 && GetCurrentWidth() == width) break;
            }
            return rc == 0;
        });
    }

    public int GetCurrentWidth()
    {
        var cur = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(null, -1, ref cur) != 0 ? cur.dmPelsWidth : 0;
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
            int r = ChangeDisplaySettingsEx(null, ref best, IntPtr.Zero, 0x01, IntPtr.Zero);
            if (r != 0) r = ChangeDisplaySettingsEx(null, ref best, IntPtr.Zero, 0x00, IntPtr.Zero);
            return r;
        }

        if (EnumDisplaySettings(null, -1, ref probe) != 0)
        {
            probe.dmPelsWidth = width;
            probe.dmPelsHeight = height;
            probe.dmDisplayFrequency = targetHz;
            probe.dmFields = 0x080000 | 0x100000 | 0x400000;
            return ChangeDisplaySettingsEx(null, ref probe, IntPtr.Zero, 0x00, IntPtr.Zero);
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
