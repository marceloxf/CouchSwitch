using System.Runtime.InteropServices;

namespace CouchSwitch.Services;

public record AudioEndpointItem(string Id, string Name, bool IsDefault, bool IsStandby = false)
{
    public const string AutoTvHdmiId = "AUTO_TV_HDMI";

    public override string ToString()
    {
        if (Id == AutoTvHdmiId) return Name;
        if (IsDefault) return $"{Name} (Current)";
        if (IsStandby) return $"{Name} (TV Standby)";
        return Name;
    }
}

public class AudioService
{
    private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    private const uint DEVICE_STATE_ACTIVE = 0x00000001;
    private const uint DEVICE_STATE_UNPLUGGED = 0x00000008;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pwszVal;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out uint pdwState);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClientComObject { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
        [PreserveSig] int SetEndpointVisibility(string pszDeviceName, bool bVisible);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 14
    };

    public List<AudioEndpointItem> GetPlaybackDevices(bool includeStandby = true)
    {
        var list = new List<AudioEndpointItem>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            string defaultId = "";
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var defDev) == 0 && defDev != null)
            {
                defDev.GetId(out defaultId);
            }

            uint mask = includeStandby ? (DEVICE_STATE_ACTIVE | DEVICE_STATE_UNPLUGGED) : DEVICE_STATE_ACTIVE;
            if (enumerator.EnumAudioEndpoints(EDataFlow.eRender, mask, out var collection) == 0)
            {
                collection.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var dev) == 0 && dev != null)
                    {
                        dev.GetId(out string id);
                        dev.GetState(out uint state);
                        string name = id;
                        if (dev.OpenPropertyStore(0, out var store) == 0 && store != null)
                        {
                            var key = PKEY_Device_FriendlyName;
                            if (store.GetValue(ref key, out var prop) == 0 && prop.vt == 31 && prop.pwszVal != IntPtr.Zero)
                            {
                                name = Marshal.PtrToStringUni(prop.pwszVal) ?? id;
                                PropVariantClear(ref prop);
                            }
                        }
                        bool isDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        bool isStandby = state != DEVICE_STATE_ACTIVE;
                        list.Add(new AudioEndpointItem(id, name, isDefault, isStandby));
                    }
                }
            }
        }
        catch { }

        return list
            .OrderBy(d => d.IsStandby)
            .ThenByDescending(d => d.IsDefault)
            .ThenBy(d => d.Name)
            .ToList();
    }

    public (bool Success, string ChosenName) SetDefaultPlaybackDevice(
        string? targetId,
        string? fallbackNameMatch,
        string? tvDisplayNameHint = null,
        string? avoidDeskAudioId = null)
    {
        try
        {
            var activeDevices = GetPlaybackDevices(includeStandby: false);
            if (activeDevices.Count == 0) return (false, "");

            AudioEndpointItem? match = null;

            bool wantsAutoTv = string.IsNullOrWhiteSpace(targetId) ||
                               string.Equals(targetId, AudioEndpointItem.AutoTvHdmiId, StringComparison.OrdinalIgnoreCase);

            // Also smart-override if user accidentally left Couch audio identical to Desk headset while a TV HDMI audio endpoint is active
            bool accidentallySameAsDesk = !string.IsNullOrWhiteSpace(avoidDeskAudioId) &&
                                          string.Equals(targetId, avoidDeskAudioId, StringComparison.OrdinalIgnoreCase);

            if (!wantsAutoTv && !accidentallySameAsDesk)
            {
                match = activeDevices.FirstOrDefault(d => string.Equals(d.Id, targetId, StringComparison.OrdinalIgnoreCase))
                        ?? activeDevices.FirstOrDefault(d => !string.IsNullOrWhiteSpace(fallbackNameMatch) && d.Name.Contains(fallbackNameMatch, StringComparison.OrdinalIgnoreCase));
            }

            if (match == null && (!string.IsNullOrWhiteSpace(tvDisplayNameHint) || wantsAutoTv || accidentallySameAsDesk))
            {
                // Match TV friendly display name first (e.g. "Beyond TV", "LG TV", "SONY")
                if (!string.IsNullOrWhiteSpace(tvDisplayNameHint))
                {
                    match = activeDevices.FirstOrDefault(d => d.Name.Contains(tvDisplayNameHint, StringComparison.OrdinalIgnoreCase));
                }

                // Otherwise match active HDMI / High Definition Audio TV output (excluding Desk audio ID)
                match ??= activeDevices.FirstOrDefault(d =>
                    !string.Equals(d.Id, avoidDeskAudioId, StringComparison.OrdinalIgnoreCase) &&
                    (d.Name.Contains("TV", StringComparison.OrdinalIgnoreCase) ||
                     d.Name.Contains("HDMI", StringComparison.OrdinalIgnoreCase) ||
                     d.Name.Contains("High Definition Audio", StringComparison.OrdinalIgnoreCase)));
            }

            // Final fallback if user genuinely uses the same speakers for both Desk and Couch
            if (match == null && !string.IsNullOrWhiteSpace(targetId))
            {
                match = activeDevices.FirstOrDefault(d => string.Equals(d.Id, targetId, StringComparison.OrdinalIgnoreCase));
            }

            if (match == null) return (false, "");

            var policy = (IPolicyConfig)new PolicyConfigClientComObject();
            policy.SetDefaultEndpoint(match.Id, ERole.eConsole);
            policy.SetDefaultEndpoint(match.Id, ERole.eMultimedia);
            policy.SetDefaultEndpoint(match.Id, ERole.eCommunications);
            return (true, match.Name);
        }
        catch
        {
            return (false, "");
        }
    }
}
