using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace CouchSwitch.Services;

public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_COUCH = 9001;
    private const int HOTKEY_ID_DESK = 9002;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _hwndSource;
    private bool _couchRegistered;
    private bool _deskRegistered;

    public event Action? CouchHotkeyPressed;
    public event Action? DeskHotkeyPressed;

    public void Initialize()
    {
        if (_hwndSource != null) return;

        var parameters = new HwndSourceParameters("CouchSwitchHotkeySink")
        {
            Width = 0,
            Height = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE (works even when hidden in system tray)
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public (bool CouchOk, bool DeskOk) ApplyHotkeys(string couchChord, string deskChord)
    {
        Initialize();
        UnregisterAll();

        if (_hwndSource == null) return (false, false);

        if (TryParseChord(couchChord, out uint cMod, out uint cVk))
        {
            _couchRegistered = RegisterHotKey(_hwndSource.Handle, HOTKEY_ID_COUCH, cMod | MOD_NOREPEAT, cVk);
        }

        if (TryParseChord(deskChord, out uint dMod, out uint dVk))
        {
            _deskRegistered = RegisterHotKey(_hwndSource.Handle, HOTKEY_ID_DESK, dMod | MOD_NOREPEAT, dVk);
        }

        return (_couchRegistered, _deskRegistered);
    }

    public void UnregisterAll()
    {
        if (_hwndSource == null) return;
        if (_couchRegistered)
        {
            UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_COUCH);
            _couchRegistered = false;
        }
        if (_deskRegistered)
        {
            UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_DESK);
            _deskRegistered = false;
        }
    }

    private static bool TryParseChord(string? chord, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(chord)) return false;

        var tokens = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Key parsedKey = Key.None;

        foreach (string token in tokens)
        {
            switch (token.ToUpperInvariant())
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
                    modifiers |= MOD_WIN;
                    break;
                default:
                    string keyToken = token.Length == 1 && char.IsDigit(token[0]) ? $"D{token}" : token;
                    if (Enum.TryParse(keyToken, ignoreCase: true, out Key k))
                        parsedKey = k;
                    break;
            }
        }

        if (parsedKey == Key.None) return false;

        // Require at least one modifier key (Ctrl/Alt/Shift/Win) unless the user picked a dedicated F1-F24 key
        bool isFunctionKey = parsedKey >= Key.F1 && parsedKey <= Key.F24;
        if (modifiers == 0 && !isFunctionKey)
            return false;

        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(parsedKey);
        return virtualKey != 0;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HOTKEY_ID_COUCH)
            {
                handled = true;
                CouchHotkeyPressed?.Invoke();
            }
            else if (id == HOTKEY_ID_DESK)
            {
                handled = true;
                DeskHotkeyPressed?.Invoke();
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
