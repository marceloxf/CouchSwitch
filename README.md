# CouchSwitch

**Turn a Linux or Windows PC into a one-click living room console for any TV — featuring Virtual HDMI-CEC, exclusive display topology switching, native audio routing, and hardware-aware game configuration.**

[![Platform](https://img.shields.io/badge/platform-Linux%20%7C%20Windows%20(x64)-111111?style=flat-square)](#)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20Avalonia-222222?style=flat-square)](#)
[![License: MIT](https://img.shields.io/badge/License-MIT-333333?style=flat-square)](LICENSE)

---

## Overview

Connecting a gaming PC to both a desk monitor and a television (`1080p`, `1440p`, or `4K` at `60Hz`–`144Hz+`) introduces several operating system limitations on both Linux and Windows:

1. **No GPU HDMI-CEC Support:** Desktop graphics cards do not support HDMI-CEC. Unlike dedicated consoles, a PC cannot natively wake a television from standby, switch it to the correct HDMI input, or put it back to sleep after a gaming session.
2. **Unreliable Display & Audio Switching:** Extended desktop layouts frequently open fullscreen games on the wrong screen, drop high-refresh desk modes (`144Hz`–`300Hz`), or leave audio routed to desk headphones while gaming on the TV.
3. **Display and Hardware Graphics Mismatches:** Graphics settings tuned for a desk monitor rarely match the pixel demand of a television. Moving between a `1080p` monitor and a `4K` TV — or running demanding titles on mid-range VRAM — typically requires manually reconfiguring resolution, upscaling (DLSS, FSR, XeSS), ray tracing, and texture budgets before every session.

**CouchSwitch** resolves these issues in a cross-platform, self-contained executable for **Linux** (KDE Plasma Wayland primary, plus Hyprland, wlroots, and X11) and **Windows 10/11**.

> **Supported Display Topology:** CouchSwitch is currently designed for single-PC setups connected to one desk monitor and one television (exclusive one-to-one display switching).

---

## Core Capabilities

### Virtual HDMI-CEC over LAN
- **Android TV / Google TV Driver:** Wakes compatible televisions (TCL, Sony Bravia, Hisense, Philips, Xiaomi, Nvidia Shield) via Wake-on-LAN magic packets and Android Debug Bridge (ADB), retries ADB connection across Suspend-to-RAM network renegotiation, switches directly to the PC's HDMI input, and places the TV into standby when returning to Desk Mode.
- **Automated Provisioning:** Includes a cross-platform downloader for official Google Android Platform-Tools, a local subnet scanner (Google Cast port `8008` and ADB port `5555`), ARP/neighbor MAC discovery, and an automatic `dumpsys tv_input` parser to identify hardware HDMI passthrough URIs.
- **Display-Only Mode:** Works with any standard non-smart TV, monitor, or projector by setting the Smart TV driver to `None`.

### Exclusive Display & EDID Engine
- **Linux (`CouchSwitch.Platform.Linux`):**
  - **KDE Plasma (Wayland / X11):** Primary backend via `kscreen-doctor -j` structured JSON mode selection, atomic exclusive switching, and refresh-rate lock verification.
  - **Multi-Compositor Fallbacks:** Supports **Hyprland** (`hyprctl`), **wlroots** (`wlr-randr`), and **X11** (`xrandr`).
  - **Direct EDID Naming:** Reads hardware monitor names directly from `/sys/class/drm/card*-*/edid`.
- **Windows (`CouchSwitch.Platform.Windows`):**
  - Uses Win32 Connecting and Configuring Displays (CCD) APIs (`QueryDisplayConfig` and `SetDisplayConfig` with `QDC_ALL_PATHS`) matched against EDID hardware tokens, plus `DISPLAYCONFIG_TARGET_PREFERRED_MODE` and `EnumDisplaySettings`.

### Native Audio Routing
- **Linux (PipeWire / PulseAudio):** Routes audio via `pactl`, activates available HDMI card profiles when waking a standby TV, sets the default sink, and migrates all active playback streams immediately.
- **Windows (CoreAudio COM):** Switches default playback endpoints across `Console`, `Multimedia`, and `Communications` roles via `IMMDeviceEnumerator` and `IPolicyConfig`.

### Hardware-Aware Game Optimization & Proton Support
- **Cross-Platform System Profiling:** Reads GPU model tier, dedicated VRAM (`/sys/class/drm/card*/device/mem_info_vram_total` or `nvidia-smi` on Linux; 64-bit Display Class registry on Windows), CPU core/thread count (including `X3D` V-Cache detection), and total system RAM.
- **Automatic Steam Proton `compatdata` & Library Mapping:** Automatically parses Steam `libraryfolders.vdf` (Windows multi-drive libraries plus native/Flatpak Steam, Heroic, and Lutris prefixes on Linux) and maps all **40 built-in game profiles** directly into each game's `{STEAM_COMMON}` install folder or `compatdata/<appid>/pfx/drive_c/users/steamuser` directory with case-insensitive path resolution.
- **Dynamic Pixel-Demand Matching:** Evaluates `Width x Height x RefreshRate` against GPU/VRAM/CPU/RAM to select `NativeUltra`, `QualityUpscale`, `BalancedUpscale`, or `PerformanceUpscale` with vendor-matched upscaling (`DLSS`, `FSR`, `XeSS`) and VRAM texture guardrails.
- **Universal Config Snapshots:** Capture and automatically swap Desk and Couch config files (`.xml`, `.ini`, `.cfg`, `.json`) for any other game.

### Triggers, CLI & Session Monitoring
- **CLI & IPC Control:** Run `CouchSwitch --couch`, `--desk`, `--toggle`, `--status`, or `--probe`. If the background GUI/tray instance is running, CLI flags forward over local IPC (Unix domain socket on Linux, named pipe on Windows); otherwise they execute standalone headless.
- **Global Hotkeys:**
  - **Linux (Wayland/KDE Plasma):** Built-in one-click KDE Plasma Global Shortcuts installer (`kglobalshortcutsrc` + `.desktop` actions) or custom compositor bindings pointing to `CouchSwitch --couch` / `--desk` / `--toggle`.
  - **Windows:** Native Win32 `RegisterHotKey` (`Ctrl+Alt+T` / `Ctrl+Alt+M`).
- **Gamepad Automation:** Detects Start+Back (`Options+Share`) 1.5s chord and controller connect events via `/dev/input/js*` on Linux (with automatic sim-racing wheel/shifter/pedal filtering) and XInput/RawInput on Windows.
- **Console Launchers & Auto-Revert:** Supports **Steam Big Picture**, **Gamescope + Steam** (Linux, with optional `--hdr-enabled`), and **Playnite Fullscreen** (Windows). Monitors active games (including Linux Steam `reaper` / Proton processes) and automatically returns to Desk Mode and sleeps the TV when finished.

---

## Step-by-Step Setup Tutorial

### Step 1: Installation

#### Linux (Arch / EndeavourOS / Fedora / Ubuntu)
1. Download `CouchSwitch-linux-x64-portable.tar.gz` from the **[Releases](../../releases)** page and extract it to a permanent folder (e.g., `~/.local/share/CouchSwitch`).
2. Recommended system tools (usually pre-installed on KDE Plasma + PipeWire):
   - Display control: `kscreen-doctor` (KDE Plasma), `hyprctl` (Hyprland), `wlr-randr` (wlroots), or `xrandr` (X11)
   - Audio routing: `pactl` (PipeWire-Pulse / PulseAudio)
   - Optional: `adb` (`android-tools` package, or use the built-in 1-click Google ADB downloader), `gamescope`
3. Run `./CouchSwitch` (or `./CouchSwitch --minimized` for tray-only startup).
   - Configuration and snapshots are stored in `~/.config/CouchSwitch` (`$XDG_CONFIG_HOME/CouchSwitch`), or next to the binary if a `settings.json` file exists in the app folder.

#### Windows 10 / 11
1. Download `CouchSwitch-win-x64-portable.zip` from the **[Releases](../../releases)** page.
2. Extract to a permanent folder and run `CouchSwitch.exe`.
   - Configuration and snapshots are stored in `%APPDATA%\CouchSwitch` (or next to `CouchSwitch.exe` if `settings.json` exists there).

### Step 2: Configure Displays and Audio
1. Power on both your desk monitor and your television so the OS detects both display connections and audio endpoints.
2. Open the **Displays & Audio** tab and click **Refresh Hardware**.
3. Select your **Target Monitor** and **Desk Audio Output** under **Desk Profile**, and your **Target TV Display** and **Couch TV Audio Output** under **Couch Profile**.
4. Click **Save Display & Audio**.

### Step 3: Configure Virtual HDMI-CEC (Optional — Android TV / Google TV)
1. On your TV, enable **Settings -> System -> Developer Options -> USB / Network Debugging** and enable **Networked Standby / Wake on LAN**.
2. Assign a static IP address to the TV (e.g. `192.168.1.50` outside your router's DHCP range).
3. In CouchSwitch's **Smart TV (CEC)** tab, select **Android TV / Google TV (ADB + WoL)**, click **Scan Network**, click **Pair TV & Detect HDMI Inputs**, accept the prompt on the TV screen, choose your PC's HDMI input, and click **Save Smart TV Settings**.

### Step 4: Configure Game Optimization, Hotkeys & Triggers
1. Open **Games & Triggers**, confirm your detected hardware tiers, choose your **Optimization Strategy**, and toggle any of the **40 Built-in Game Presets** or add custom games via **Universal Config Snapshots**.
2. Choose your **Couch Frontend Launcher** (`Steam Big Picture`, `Gamescope + Steam`, `Playnite Fullscreen`, or `None`).
3. On **KDE Plasma (Linux)**, click **Install KDE Global Shortcuts** to bind your Couch and Desk hotkeys to `CouchSwitch --couch` and `CouchSwitch --desk`.
4. Click **Save Games & Triggers**.

---

## CLI Reference

```bash
CouchSwitch              # Launch GUI and background service
CouchSwitch --minimized  # Launch minimized to system tray
CouchSwitch --couch      # Switch to Couch Mode (TV)
CouchSwitch --desk       # Return to Desk Mode (Monitor)
CouchSwitch --toggle     # Toggle between Desk Mode and Couch Mode
CouchSwitch --status     # Print active mode and display status
CouchSwitch --probe      # Print detected hardware, displays, audio, and game profiles
```

---

## Built-in Adaptive Game Profiles

The [`game-profiles/`](game-profiles/) directory provides non-destructive configuration rules for 40 controller-friendly titles (`{STEAM_COMMON}` auto-discovers Steam Libraries across drives on both Windows and Linux, and Windows `AppData`/`Documents` paths are mapped automatically to Steam Proton `compatdata` prefixes on Linux):

| Title | Configuration Target | Adaptive Adjustments |
| :--- | :--- | :--- |
| **Armored Core VI: Fires of Rubicon** | `%APPDATA%\ArmoredCore6\GraphicsConfig.xml` | Window/Fullscreen resolution, VRAM texture & shadow scaling, RT guardrail |
| **Assetto Corsa** | `%USERPROFILE%\Documents\Assetto Corsa\cfg\video.ini` | Output resolution, shadow map resolution scaling |
| **Assetto Corsa Competizione** | `%LOCALAPPDATA%\AC2\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Baldur's Gate 3** | `%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3\graphicSettings.lsx` | Resolution, refresh rate, DLSS/FSR2 tier |
| **BeamNG.drive** | `%LOCALAPPDATA%\BeamNG\BeamNG.drive\current\settings\settings.json` | Resolution, refresh rate, texture quality |
| **Black Myth: Wukong** | `%LOCALAPPDATA%\b1\Saved\Config\Windows\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Clair Obscur: Expedition 33** | `%LOCALAPPDATA%\Sandfall\Saved\Config\*\GameUserSettings.ini` | Resolution sync, VRAM texture, shadow, and GI scalability |
| **Cyberpunk 2077** | `%LOCALAPPDATA%\CD Projekt Red\Cyberpunk 2077\UserSettings.json` | Resolution, DLSS/FSR3/XeSS tier, CPU crowd density, RT, Headphones/TV audio |
| **Dark Souls III** | `%APPDATA%\DarkSoulsIII\GraphicsConfig.xml` | Window/Fullscreen resolution, VRAM texture and shadow scaling |
| **Elden Ring** | `%APPDATA%\EldenRing\*\GraphicsConfig.xml` | Window/Fullscreen resolution, VRAM texture scaling, RT guardrail |
| **Final Fantasy VII Rebirth** | `%USERPROFILE%\Documents\My Games\FINAL FANTASY VII REBIRTH\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Final Fantasy VII Remake Intergrade** | `%USERPROFILE%\Documents\My Games\FINAL FANTASY VII REMAKE\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **FINAL FANTASY XVI** | `%USERPROFILE%\Documents\My Games\FINAL FANTASY XVI\Steam\*\config.xml` | Resolution, refresh rate, DLSS/FSR3 super-resolution tier |
| **God of War** | `%USERPROFILE%\Saved Games\God of War\settings.ini` | Output resolution, DLSS/FSR quality tier |
| **Grand Theft Auto V Enhanced** | `%USERPROFILE%\Documents\Rockstar Games\GTAV Enhanced\settings.xml` | Resolution, refresh rate, DLSS/FSR3 tier |
| **Hogwarts Legacy** | `%LOCALAPPDATA%\Hogwarts Legacy\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution, DLSS/FSR2/XeSS mode, RT shadow/reflection guardrails |
| **It Takes Two** | `%LOCALAPPDATA%\ItTakesTwo\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Lies of P** | `{STEAM_COMMON}\Lies of P\LiesofP\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Palworld** | `%LOCALAPPDATA%\Pal\Saved\Config\Windows\GameUserSettings.ini` | Resolution, DLSS mode, VRAM texture quality |
| **Persona 3 Reload** | `%LOCALAPPDATA%\P3R\Saved\Config\*\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Red Dead Redemption 2** | `%USERPROFILE%\Documents\Rockstar Games\Red Dead Redemption 2\Settings\system.xml` | Resolution, refresh rate, DLSS/FSR2 tier, VRAM texture quality |
| **Resident Evil 0 HD Remaster** | `%LOCALAPPDATA%\CAPCOM\RE0\config.ini` | Output resolution, refresh rate sync |
| **Resident Evil 2** | `{STEAM_COMMON}\RESIDENT EVIL 2*BIOHAZARD RE2\re2_config.ini` | Borderless active-display sync, render scale tier, RT guardrail |
| **Resident Evil 3** | `{STEAM_COMMON}\RE3\re3_config.ini` | Borderless active-display sync, render scale tier, RT guardrail |
| **Resident Evil 4 (2005)** | `%USERPROFILE%\Documents\My Games\Capcom\RE4\config.ini` | Output resolution and refresh rate sync |
| **Resident Evil 4 (2023)** | `{STEAM_COMMON}\RESIDENT EVIL 4*BIOHAZARD RE4\local_config.ini` | Borderless active-display sync, render scale tier, RT guardrail |
| **Resident Evil 5** | `%USERPROFILE%\Documents\CAPCOM\RESIDENT EVIL 5\config.ini` | Output resolution, refresh rate sync |
| **Resident Evil 6** | `%USERPROFILE%\Documents\CAPCOM\RESIDENT EVIL 6\config.ini` | Output resolution, refresh rate sync |
| **Resident Evil 7: Biohazard** | `{STEAM_COMMON}\RESIDENT EVIL 7*biohazard\re7_config.ini` | Borderless active-display sync, render scale tier, RT guardrail |
| **Resident Evil HD Remaster** | `%LOCALAPPDATA%\CAPCOM\Resident Evil - biohazard @HD REMASTER\config.ini` | Output resolution, refresh rate sync |
| **Resident Evil Requiem** | `{STEAM_COMMON}\RESIDENT EVIL requiem*BIOHAZARD requiem\config.ini` | Borderless active-display sync, render scale tier, RT guardrail |
| **Resident Evil Revelations** | `%LOCALAPPDATA%\CAPCOM\RESIDENT EVIL REVELATIONS\config.ini` | Output resolution, refresh rate sync |
| **Resident Evil Revelations 2** | `%LOCALAPPDATA%\CAPCOM\RESIDENT EVIL REVELATIONS2\config.ini` | Output resolution, refresh rate sync |
| **Resident Evil Village** | `{STEAM_COMMON}\Resident Evil Village*BIOHAZARD VILLAGE\config.ini` | Borderless active-display sync, render scale tier, RT guardrail |
| **Sekiro: Shadows Die Twice** | `%APPDATA%\Sekiro\*\GraphicsConfig.xml` | Window/Fullscreen resolution, VRAM texture quality |
| **Silent Hill 2** | `%LOCALAPPDATA%\SilentHill2\Saved\Config\Windows\GameUserSettings.ini` | Resolution sync, VRAM texture, shadow, and reflection scalability |
| **Star Wars Jedi: Survivor** | `%LOCALAPPDATA%\SwGame\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Tekken 8** | `%LOCALAPPDATA%\TEKKEN 8\Saved\Config\Windows\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **The Elder Scrolls IV: Oblivion Remastered** | `%USERPROFILE%\Documents\My Games\Oblivion Remastered\Saved\Config\*\GameUserSettings.ini` | Resolution sync, VRAM texture, shadow, and GI scalability |
| **The Witcher 3: Wild Hunt** | `%USERPROFILE%\Documents\The Witcher 3\dx12user.settings` | Resolution, DLSS/FSR2/XeSS upscaler and quality tier, RT guardrail |

---

## Building from Source

Requires the **[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)**:

```bash
# Run on Linux
dotnet run --project src/CouchSwitch/CouchSwitch.csproj

# Publish standalone Linux x64 binary
dotnet publish src/CouchSwitch/CouchSwitch.csproj \
  -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o dist/CouchSwitch-linux-x64

# Publish standalone Windows x64 executable
dotnet publish src/CouchSwitch/CouchSwitch.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o dist/CouchSwitch-win-x64
```

---

## Project Structure

- `src/CouchSwitch.Core/` — Shared domain models, `IPlatformServices` contracts, hardware tier evaluator, 40-title game profile patcher with Steam `{STEAM_COMMON}` and Linux Proton `compatdata` resolvers, Android TV WoL/ADB controller, `ModeOrchestrator`, and single-instance IPC.
- `src/CouchSwitch.Platform.Linux/` — Native Linux drivers (`kscreen-doctor -j`, `hyprctl`, `wlr-randr`, `xrandr`, PipeWire `pactl`, `/sys/class/drm` VRAM/EDID probe, `/dev/input/js*` gamepad watcher, Steam/Gamescope session watcher, KDE shortcut installer, XDG autostart).
- `src/CouchSwitch.Platform.Windows/` — Native Windows drivers (Win32 CCD topology switching, CoreAudio COM routing, WMI/Registry hardware probe, XInput/RawInput watcher, Win32 `RegisterHotKey`, Steam/Playnite session watcher, Registry Run startup).
- `src/CouchSwitch/` — Cross-platform Avalonia UI monochrome dashboard, system tray icon, in-memory vector icon renderer, and headless CLI entry point.

---

## License

Released under the [MIT License](LICENSE). Copyright (c) 2026 Marcelo Ferreira.
