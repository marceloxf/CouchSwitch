using System.Runtime.InteropServices;
using CouchSwitch.Models;

namespace CouchSwitch.Services;

public sealed class ControllerWatcherService : IDisposable
{
    private const ushort XINPUT_GAMEPAD_START = 0x0010;
    private const ushort XINPUT_GAMEPAD_BACK = 0x0020;
    private const ushort CHORD_MASK = XINPUT_GAMEPAD_START | XINPUT_GAMEPAD_BACK;

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState14(uint dwUserIndex, ref XINPUT_STATE pState);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState910(uint dwUserIndex, ref XINPUT_STATE pState);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[]? pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, IntPtr pData, ref uint pcbSize);

    private CancellationTokenSource? _cts;
    private Func<TriggerConfig>? _configProvider;
    private bool _useFallbackDll;

    public event Action<string>? ControllerNewlyConnected;
    public event Action? ControllerChordTriggered;

    public void Start(Func<TriggerConfig> configProvider)
    {
        Stop();
        _configProvider = configProvider;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        bool[] prevXInput = new bool[4];
        bool prevSonyHid = false;
        bool initialized = false;
        int chordHoldTicks = 0;
        bool chordLatched = false;

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct))
        {
            var cfg = _configProvider?.Invoke();
            if (cfg == null || (!cfg.AutoSwitchOnControllerConnect && !cfg.EnableControllerChord))
                continue;

            bool anyChordDown = false;

            for (uint slot = 0; slot < 4; slot++)
            {
                var state = new XINPUT_STATE();
                bool connected = TryGetXInputState(slot, ref state);

                if (initialized && connected && !prevXInput[slot] && cfg.AutoSwitchOnControllerConnect)
                {
                    ControllerNewlyConnected?.Invoke($"XInput Controller #{slot + 1}");
                }
                prevXInput[slot] = connected;

                if (connected && (state.Gamepad.wButtons & CHORD_MASK) == CHORD_MASK)
                {
                    anyChordDown = true;
                }
            }

            if (cfg.AutoSwitchOnControllerConnect)
            {
                bool sonyConnected = IsSonyControllerPresent();
                if (initialized && sonyConnected && !prevSonyHid)
                {
                    ControllerNewlyConnected?.Invoke("PlayStation DualSense / DualShock Controller");
                }
                prevSonyHid = sonyConnected;
            }

            if (cfg.EnableControllerChord)
            {
                if (anyChordDown)
                {
                    chordHoldTicks++;
                    if (chordHoldTicks >= 3 && !chordLatched) // ~1.5 seconds hold
                    {
                        chordLatched = true;
                        ControllerChordTriggered?.Invoke();
                    }
                }
                else
                {
                    chordHoldTicks = 0;
                    chordLatched = false;
                }
            }

            initialized = true;
        }
    }

    private bool TryGetXInputState(uint slot, ref XINPUT_STATE state)
    {
        try
        {
            if (!_useFallbackDll)
                return XInputGetState14(slot, ref state) == 0;
        }
        catch (DllNotFoundException)
        {
            _useFallbackDll = true;
        }
        catch { return false; }

        try
        {
            return XInputGetState910(slot, ref state) == 0;
        }
        catch { return false; }
    }

    private static bool IsSonyControllerPresent()
    {
        try
        {
            uint count = 0;
            uint size = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
            if (GetRawInputDeviceList(null, ref count, size) != 0 || count == 0)
                return false;

            var list = new RAWINPUTDEVICELIST[count];
            if (GetRawInputDeviceList(list, ref count, size) == uint.MaxValue)
                return false;

            const uint RID_TYPE_HID = 2;
            const uint RIDI_DEVICENAME = 0x20000007;

            foreach (var item in list)
            {
                if (item.dwType != RID_TYPE_HID) continue;
                uint nameLen = 0;
                GetRawInputDeviceInfo(item.hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref nameLen);
                if (nameLen == 0) continue;

                IntPtr buf = Marshal.AllocHGlobal((int)(nameLen * 2));
                try
                {
                    if (GetRawInputDeviceInfo(item.hDevice, RIDI_DEVICENAME, buf, ref nameLen) != uint.MaxValue)
                    {
                        string? devName = Marshal.PtrToStringUni(buf);
                        // VID_054C = Sony Interactive Entertainment (DualSense / DualShock 4)
                        if (devName != null && devName.Contains("VID_054C", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }
        catch { }
        return false;
    }

    public void Dispose() => Stop();
}
