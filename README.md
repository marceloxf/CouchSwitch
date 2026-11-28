# CouchSwitch 🎮📺

**Turn your Windows PC into a 1-click 4K Living Room Console — with Virtual HDMI-CEC, Exclusive Win32 Display Switching, Native Audio Routing, and Auto-4K Game Optimization.**

[![Build & Release](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0EA5E9?style=flat-square)](#)
[![.NET 8](https://img.shields.io/badge/.NET-8.0%20WPF-6366F1?style=flat-square)](#)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)

---

## Why CouchSwitch Exists

Connecting a gaming PC to both a high-refresh-rate desk monitor (e.g. `1080p @ 300Hz` or `1440p @ 240Hz`) and a `4K @ 60Hz/120Hz` Smart TV sounds great on paper — until Windows gets in the way:

1. **GPUs have no HDMI-CEC:** Unlike a PS5 or Xbox, your PC graphics card cannot wake your TV, switch it to the right HDMI port, or put the TV back to sleep when you finish playing.
2. **Windows 11 `DisplaySwitch.exe` is unreliable:** Extended desktop leaves your mouse lost on another screen, causes Steam Big Picture or games to open on the wrong monitor, and often fails to negotiate `59.94Hz` vs `60Hz` EDID modes.
3. **4K vs. Desk Graphics Mismatch:** Settings that fly at 1080p/1440p Native tank your framerate on a 4K TV unless you manually toggle DLSS / FSR / XeSS and resolution every single time you move to the couch.

**CouchSwitch** solves all of these in a single lightweight, zero-dependency portable `.exe`.

---

## Key Features

- **📺 Virtual HDMI-CEC for Smart TVs:**
  - Automatically wakes **Android TV / Google TV** models (TCL, Sony Bravia, Hisense, Philips, Xiaomi, Nvidia Shield) via **Wake-on-LAN + ADB**, switches directly to your PC's HDMI port, and puts the TV into standby when returning to Desk Mode.
  - Built-in **1-click Google ADB downloader**, local subnet **Google Cast / ADB TV scanner**, and automatic `dumpsys tv_input` HDMI URI parser (including hidden Networked Standby unlock for TCL Google TVs).
  - Works in **Display & Audio Switch Only** mode (`Controller: None`) with any standard TV or projector.
- **🖥️ Bulletproof Exclusive Display Engine:**
  - Uses direct Win32 CCD (`QueryDisplayConfig` / `SetDisplayConfig` with `QDC_ALL_PATHS`) matched by hardware EDID token — completely disabling the unused screen so games *cannot* open on the wrong monitor.
  - Smart `EnumDisplaySettings` refresh-rate matcher automatically locks exact `4K 60Hz` (`59.94Hz`/`60Hz`) or `120Hz` on TV and high refresh rate (`144Hz`/`240Hz`/`300Hz`+) on your desk monitor.
- **🔊 Zero-Dependency CoreAudio Switching:**
  - Native Windows COM (`IPolicyConfig`) switches Console, Multimedia, and Communications playback devices instantaneously between your desk headphones/speakers and TV HDMI/Soundbar.
- **⚡ GPU-Aware Auto-4K Game Profiles + Universal Snapshots:**
  - **Smart Presets (`game-profiles/*.json`):** Detects your GPU vendor (**NVIDIA -> DLSS**, **AMD -> FSR**, **Intel -> XeSS**) and surgically updates game resolution, refresh rate, and upscaling before launch — without touching your keybinds, controller layout, or saves.
  - **Universal Config Snapshots:** Add *any* game's `.xml`, `.ini`, `.cfg`, or `.json` settings file, click **Capture Desk** once and **Capture Couch** once, and CouchSwitch swaps them automatically on every transition.
- **🎮 Console-Grade Triggers & Auto-Revert:**
  - **Controller Chord:** Hold **Start + Back** (**Options + Share** on DualSense) for 1.5 seconds to toggle between Desk Mode and Couch Mode from the couch.
  - **Global Win32 Hotkeys:** `Ctrl+Alt+T` for Couch Mode and `Ctrl+Alt+M` as an instant Desk Mode panic restore key — works even while minimized to the System Tray.
  - **Frontend Session Watcher:** Launches **Steam Big Picture** or **Playnite Fullscreen** on your TV, monitors active games, and automatically restores Desk Mode + sleeps your TV when you exit Big Picture.

---

## Quick Start

1. Download `CouchSwitch-win-x64-portable.zip` from **[Releases](../../releases)**, extract it anywhere, and launch `CouchSwitch.exe`.
2. **Displays & Audio Tab:**
   - Turn your TV on once so Windows detects its HDMI connection and audio endpoint.
   - Click **Refresh Hardware**, select your **Desk Monitor + Desk Audio** on the left, and your **4K TV + TV Audio** on the right, then click **Save Display & Audio**.
3. **Smart TV (CEC) Tab *(Optional — for Android TV / Google TV)*:**
   - On your TV, go to **Settings -> System -> About** and press **Android TV OS Build** 7 times to unlock **Developer Options**.
   - Open **Developer Options** and enable **USB Debugging / Network Debugging**. *(Recommended: assign a Static IP or DHCP Reservation to your TV so its IP never changes).*
   - In CouchSwitch, click **Download Official Google ADB** (if ADB is not already installed), click **Scan Network** to pick your TV, and click **Pair TV & Detect HDMI Inputs**.
   - Tick **"Always allow from this computer"** on your TV screen, press **Pair** once more to populate your HDMI ports, select your PC's HDMI input, and click **Save Smart TV Settings**.
4. **Games & Triggers Tab:**
   - Enable/disable detected Smart Game Presets, add any custom games via **+ Add Custom Game**, pick **Steam Big Picture** or **Playnite Fullscreen**, and click **Save Games & Triggers**.
5. Press **Switch to Couch Mode (TV)** (or `Ctrl+Alt+T` / hold `Start + Back` on your controller) and enjoy!

---

## Built-in Smart Game Profiles

Out of the box, [`game-profiles/`](game-profiles/) includes vendor-aware rules for:

| Game | Desk Mode | Couch Mode (4K TV) |
| :--- | :--- | :--- |
| **Red Dead Redemption 2** | Native Desk Res & Hz (TAA) | `4K @ TV Hz` + DLSS Balanced (NVIDIA) / FSR 2 Quality (AMD & Intel) |
| **Cyberpunk 2077** | Native Desk Res + Headphones + RT | `4K Borderless` + TV Speakers + DLSS Balanced / FSR Quality / XeSS |
| **Grand Theft Auto V Enhanced** | Native Desk Res & Hz | `4K @ TV Hz` + DLSS / FSR 3 Quality |
| **FINAL FANTASY XVI** | Native Desk Res & Hz | `4K @ TV Hz` + DLSS / FSR 3 |
| **BeamNG.drive** | Native Desk Res & Hz | `4K @ TV Hz` |

### Contributing New Game Profiles

Adding support for a new game requires **zero C# code**! Drop a `.json` file into [`game-profiles/`](game-profiles/) and open a Pull Request:

```json
{
  "id": "my_game",
  "name": "Example Game",
  "configPath": "%USERPROFILE%\\Documents\\My Games\\Example\\settings.ini",
  "format": "regex",
  "processNames": ["ExampleGame"],
  "deskRules": [
    { "pattern": "ResolutionWidth=\\d+", "replacement": "ResolutionWidth={DESK_WIDTH}" },
    { "pattern": "ResolutionHeight=\\d+", "replacement": "ResolutionHeight={DESK_HEIGHT}" },
    { "pattern": "Upscaler=\\w+", "replacement": "Upscaler=Off" }
  ],
  "couchRules": [
    { "pattern": "ResolutionWidth=\\d+", "replacement": "ResolutionWidth={COUCH_WIDTH}" },
    { "pattern": "ResolutionHeight=\\d+", "replacement": "ResolutionHeight={COUCH_HEIGHT}" },
    { "gpuVendor": "NVIDIA", "pattern": "Upscaler=\\w+", "replacement": "Upscaler=DLSS_Quality" },
    { "gpuVendor": "AMD", "pattern": "Upscaler=\\w+", "replacement": "Upscaler=FSR_Quality" },
    { "gpuVendor": "INTEL", "pattern": "Upscaler=\\w+", "replacement": "Upscaler=XeSS_Quality" }
  ]
}
```

Supported placeholders: `{DESK_WIDTH}`, `{DESK_HEIGHT}`, `{DESK_HZ}`, `{COUCH_WIDTH}`, `{COUCH_HEIGHT}`, `{COUCH_HZ}`. Wildcards (`*`) in `configPath` (for Steam ID subfolders) are supported automatically.

---

## Building from Source

Requires the **[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** on Windows:

```powershell
# Run in development
dotnet run --project src/CouchSwitch/CouchSwitch.csproj

# Publish standalone single-file portable executable
dotnet publish src/CouchSwitch/CouchSwitch.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist/CouchSwitch

Copy-Item -Path "game-profiles" -Destination "dist/CouchSwitch/game-profiles" -Recurse -Force
```

> **Portable Mode Tip:** By default, user configuration is saved to `%APPDATA%\CouchSwitch\settings.json`. If you place an empty `{}` file named `settings.json` next to `CouchSwitch.exe`, CouchSwitch runs in 100% self-contained portable mode.

---

## Architecture Overview

- `DisplayService.cs` — Win32 CCD (`QueryDisplayConfig` / `SetDisplayConfig`) & `ChangeDisplaySettingsEx` EDID refresh negotiator.
- `AudioService.cs` — Native Windows CoreAudio `IMMDeviceEnumerator` & `IPolicyConfig` COM interop.
- `Services/Tv/ITvController.cs` & `AndroidTvController.cs` — Modular Smart TV driver (`Wake-on-LAN` magic packet + ADB `:5555` + Cast `:8008` discovery). Ready for future LG WebOS & Samsung Tizen drivers.
- `GameProfileService.cs` — WMI GPU vendor detection, JSON rule engine, wildcard config path resolver, and Universal Config Snapshot manager.
- `HotkeyService.cs` & `ControllerWatcherService.cs` — Message-only `HWND_MESSAGE` Win32 global hotkeys + XInput & RawInput DualSense HID poller.
- `SessionWatcherService.cs` — Steam Big Picture (`EnumWindows`) & Playnite session lifecycle watcher.

---

## License

Released under the [MIT License](LICENSE). Copyright © 2026 Marcelo Ferreira.
