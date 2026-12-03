using System.Runtime.InteropServices;
using CouchSwitch.Models;

namespace CouchSwitch.Platform.Windows;

public sealed class WindowsHotkeyService : IHotkeyService
{
    private const uint WM_HOTKEY = 0x0312;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_APP_REBIND = 0x8001;

    private const int HOTKEY_ID_COUCH = 9001;
    private const int HOTKEY_ID_DESK = 9002;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private Thread? _pumpThread;
    private uint _threadId;
    private readonly ManualResetEventSlim _readyEvent = new(false);
    private readonly ManualResetEventSlim _rebindDoneEvent = new(false);

    private string _pendingCouch = "";
    private string _pendingDesk = "";
    private bool _couchRegistered;
    private bool _deskRegistered;

    public bool SupportsNativeGlobalHotkeys => true;
    public string HotkeySetupHint => "Global hotkeys are registered natively via Win32 RegisterHotKey.";

    public event Action? CouchHotkeyPressed;
    public event Action? DeskHotkeyPressed;

    public (bool CouchOk, bool DeskOk) ApplyHotkeys(string couchChord, string deskChord)
    {
        EnsureThread();
        _pendingCouch = couchChord;
        _pendingDesk = deskChord;
        _rebindDoneEvent.Reset();
        PostThreadMessage(_threadId, WM_APP_REBIND, IntPtr.Zero, IntPtr.Zero);
        _rebindDoneEvent.Wait(2000);
        return (_couchRegistered, _deskRegistered);
    }

    public void UnregisterAll()
    {
        if (_threadId == 0) return;
        _pendingCouch = "";
        _pendingDesk = "";
        _rebindDoneEvent.Reset();
        PostThreadMessage(_threadId, WM_APP_REBIND, IntPtr.Zero, IntPtr.Zero);
        _rebindDoneEvent.Wait(1500);
    }

    public bool TryInstallDesktopShortcuts(string couchChord, string deskChord, out string message)
    {
        var (cOk, dOk) = ApplyHotkeys(couchChord, deskChord);
        message = $"Registered Windows hotkeys (Couch: {(cOk ? "OK" : "Busy")}, Desk: {(dOk ? "OK" : "Busy")}).";
        return cOk || dOk;
    }

    private void EnsureThread()
    {
        if (_pumpThread != null && _pumpThread.IsAlive) return;
        _readyEvent.Reset();
        _pumpThread = new Thread(MessageLoop) { IsBackground = true, Name = "CouchSwitchWin32Hotkeys" };
        _pumpThread.Start();
        _readyEvent.Wait(2000);
    }

    private void MessageLoop()
    {
        _threadId = GetCurrentThreadId();
        // Force creation of the thread message queue before signaling ready
        _readyEvent.Set();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_APP_REBIND)
            {
                if (_couchRegistered) { UnregisterHotKey(IntPtr.Zero, HOTKEY_ID_COUCH); _couchRegistered = false; }
                if (_deskRegistered) { UnregisterHotKey(IntPtr.Zero, HOTKEY_ID_DESK); _deskRegistered = false; }

                if (TryParseChord(_pendingCouch, out uint cMod, out uint cVk))
                    _couchRegistered = RegisterHotKey(IntPtr.Zero, HOTKEY_ID_COUCH, cMod | MOD_NOREPEAT, cVk);

                if (TryParseChord(_pendingDesk, out uint dMod, out uint dVk))
                    _deskRegistered = RegisterHotKey(IntPtr.Zero, HOTKEY_ID_DESK, dMod | MOD_NOREPEAT, dVk);

                _rebindDoneEvent.Set();
            }
            else if (msg.message == WM_HOTKEY)
            {
                int id = msg.wParam.ToInt32();
                if (id == HOTKEY_ID_COUCH) CouchHotkeyPressed?.Invoke();
                else if (id == HOTKEY_ID_DESK) DeskHotkeyPressed?.Invoke();
            }
        }

        if (_couchRegistered) { UnregisterHotKey(IntPtr.Zero, HOTKEY_ID_COUCH); _couchRegistered = false; }
        if (_deskRegistered) { UnregisterHotKey(IntPtr.Zero, HOTKEY_ID_DESK); _deskRegistered = false; }
    }

    private static bool TryParseChord(string? chord, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(chord)) return false;

        var tokens = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        uint vk = 0;
        bool isFunctionKey = false;

        foreach (string token in tokens)
        {
            string upper = token.ToUpperInvariant();
            switch (upper)
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= MOD_CONTROL;
                    break;
                case "ALT":
                    modifiers |= MOD_ALT;
                    break;
                case "SHIFT":
                    modifiers |= MOD_SHIFT;
                    break;
                case "WIN":
                case "WINDOWS":
                case "SUPER":
                case "META":
                    modifiers |= MOD_WIN;
                    break;
                default:
                    if (upper.Length == 1 && upper[0] >= 'A' && upper[0] <= 'Z')
                    {
                        vk = upper[0];
                    }
                    else if (upper.Length == 1 && upper[0] >= '0' && upper[0] <= '9')
                    {
                        vk = upper[0];
                    }
                    else if (upper.StartsWith('F') && int.TryParse(upper[1..], out int fNum) && fNum is >= 1 and <= 24)
                    {
                        vk = (uint)(0x6F + fNum);
                        isFunctionKey = true;
                    }
                    break;
            }
        }

        if (vk == 0) return false;
        if (modifiers == 0 && !isFunctionKey) return false;

        virtualKey = vk;
        return true;
    }

    public void Dispose()
    {
        if (_threadId != 0)
        {
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _pumpThread?.Join(1500);
            _threadId = 0;
        }
        _readyEvent.Dispose();
        _rebindDoneEvent.Dispose();
    }
}
