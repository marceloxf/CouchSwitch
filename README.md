# CouchSwitch

**Turn a Windows PC into a one-click living room console for any TV — featuring Virtual HDMI-CEC, exclusive Win32 display topology switching, native CoreAudio routing, and hardware-aware game configuration.**

[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0EA5E9?style=flat-square)](#)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20WPF-6366F1?style=flat-square)](#)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)

---

## Overview

Connecting a gaming PC to both a desk monitor and a television (`1080p`, `1440p`, or `4K` at `60Hz`–`144Hz+`) introduces several operating system limitations on Windows:

1. **No GPU HDMI-CEC Support:** Desktop graphics cards do not support HDMI-CEC. Unlike dedicated consoles, a PC cannot natively wake a television from standby, switch it to the correct HDMI input, or put it back to sleep after a gaming session.
2. **Unreliable Display Switching on Windows 11:** Using extended desktop or `DisplaySwitch.exe` frequently leaves applications stranded on inactive monitors, causes games to launch on the wrong display, or fails to negotiate fractional EDID refresh rates (`59.94Hz` vs. `60Hz`).
3. **Display and Hardware Graphics Mismatches:** Graphics settings tuned for a desk monitor rarely match the pixel demand of a television. Moving between a `1080p` monitor and a `4K` TV — or running demanding titles on mid-range VRAM — typically requires manually reconfiguring resolution, upscaling (DLSS, FSR, XeSS), ray tracing, and texture budgets before every session.

**CouchSwitch** resolves these issues in a standalone, single-file Windows executable with zero external runtime dependencies.

> **Supported Display Topology & Roadmap:** CouchSwitch is currently designed for **single-PC setups connected to one desk monitor and one television** (exclusive one-to-one display switching). Built-in multi-monitor workstation restoration and multi-TV support are planned for an upcoming release.

---

## Core Capabilities

### Virtual HDMI-CEC over LAN
- **Android TV / Google TV Driver:** Wakes compatible televisions (TCL, Sony Bravia, Hisense, Philips, Xiaomi, Nvidia Shield) via Wake-on-LAN magic packets and Android Debug Bridge (ADB), switches directly to the PC's HDMI input, and places the TV into standby when returning to Desk Mode.
- **Automated Provisioning:** Includes a built-in downloader for official Google Android Platform-Tools, a local subnet scanner (Google Cast port `8008` and ADB port `5555`), and an automatic `dumpsys tv_input` parser to identify hardware HDMI passthrough URIs.
- **Display-Only Mode:** Works with any standard non-smart TV, monitor, or projector by setting the Smart TV driver to `None`.

### Exclusive Win32 Display and EDID Engine
- **Hardware-Token Topology Switching:** Uses Win32 Connecting and Configuring Displays (CCD) APIs (`QueryDisplayConfig` and `SetDisplayConfig` with `QDC_ALL_PATHS`) matched against EDID hardware identifiers. The inactive display is disabled at the topology level so fullscreen applications cannot open on the wrong screen.
- **Native EDID Mode Discovery:** Queries `DISPLAYCONFIG_TARGET_PREFERRED_MODE` and `EnumDisplaySettings` to detect each screen's native resolution and supported refresh rates automatically (`720p`, `1080p`, `1440p`, `4K 60Hz`, `4K 120Hz+`, and Ultrawide).

### Native CoreAudio Routing
- Uses Windows CoreAudio COM interfaces (`IMMDeviceEnumerator` and `IPolicyConfig`) to switch default playback endpoints across all three Windows audio roles (`Console`, `Multimedia`, and `Communications`) without third-party command-line tools.

### Hardware-Aware Game Optimization
- **System Profiling:** Evaluates GPU model tier, true 64-bit dedicated VRAM capacity (read from the Windows Display Class registry to avoid 32-bit WMI `4GB` truncation), CPU core/thread count (including `X3D` V-Cache detection), and total system RAM.
- **Dynamic Pixel-Demand Matching:** Compares hardware capability against the target screen's pixel load (`Width x Height x RefreshRate`) on both Desk and Couch profiles to select one of four rendering tiers:
  - `NativeUltra`: Native resolution without upscaling, high/ultra presets, and ray tracing enabled on capable hardware.
  - `QualityUpscale`: Vendor-matched upscaling (`DLSS`, `FSR`, or `XeSS` in Quality mode) with heavy ray tracing disabled where necessary to maintain 60+ FPS.
  - `BalancedUpscale`: Balanced upscaling for mid-range GPUs on 4K displays or high-end GPUs targeting `4K 120Hz`.
  - `PerformanceUpscale`: Aggressive upscaling (e.g., `1080p` internal rendering scaled to `4K`) paired with VRAM/RAM texture guardrails to prevent stuttering on 6–8 GB GPUs.
- **Universal Config Snapshots:** For any game without a built-in rule file, users can register the game's configuration file (`.xml`, `.ini`, `.cfg`, `.json`) and capture separate Desk and Couch snapshots that swap automatically on mode transitions.

### Input Triggers and Session Monitoring
- **Global Win32 Hotkeys:** Registers low-level `HWND_MESSAGE` hotkeys (`Ctrl+Alt+T` for Couch Mode and `Ctrl+Alt+M` as an instant Desk Mode recovery shortcut) that function reliably even when minimized to the system tray.
- **Controller Chord & Detection:** Supports toggling modes by holding `Start + Back` (`Options + Share` on DualSense) for 1.5 seconds via XInput, plus optional auto-switching when an XInput or Sony DualSense/DualShock HID controller connects.
- **Frontend Lifecycle Watcher:** Launches **Steam Big Picture** or **Playnite Fullscreen** and monitors active game processes, automatically reverting to Desk Mode and putting the TV to sleep when the frontend and all games exit.

---

## Step-by-Step Setup Tutorial

### Step 1: Installation
1. Download `CouchSwitch-win-x64-portable.zip` from the **[Releases](../../releases)** page.
2. Extract the archive to a permanent folder (for example, `C:\Tools\CouchSwitch`).
3. Run `CouchSwitch.exe`.
   - By default, configuration files and snapshots are stored in `%APPDATA%\CouchSwitch`.
   - To run in fully portable mode, create an empty JSON file (`{}`) named `settings.json` in the same folder as `CouchSwitch.exe`.

### Step 2: Configure Displays and Audio
1. Power on both your desk monitor and your television so Windows detects both HDMI/DisplayPort connections and audio endpoints.
2. Open the **Displays & Audio** tab and click **Refresh Hardware**.
3. Under **Desk Profile (PC Monitor)**:
   - Select your primary monitor from the **Target Monitor** dropdown. CouchSwitch automatically populates its native EDID resolution and maximum refresh rate.
   - Optionally select a different mode from **Supported EDID Resolutions & Refresh Rates**, or enter custom values manually.
   - Select your desk headphones or speakers under **Desk Audio Output**.
4. Under **Couch Profile (TV / Projector)**:
   - Select your television from the **Target TV Display** dropdown. Its native resolution (`1080p`, `1440p`, `4K`, etc.) and refresh rate will populate automatically.
   - Select your TV HDMI audio device, AV receiver, or soundbar under **Couch TV Audio Output**.
5. Click **Save Display & Audio**.

### Step 3: Configure Virtual HDMI-CEC (Optional — Android TV / Google TV)
If you use a standard TV or prefer to turn your TV on manually with its remote, set **Smart TV Integration Driver** to `None` in the **Smart TV (CEC)** tab and skip to Step 4.

For Android TV and Google TV devices, complete this one-time preparation:

#### 3.1 Enable Network/USB Debugging on the TV
1. On your TV, navigate to **Settings -> System -> About**.
2. Scroll down to **Android TV OS Build** and press the **OK / Select** button on your remote **7 times** until you see *"You are now a developer"*.
3. Go back one menu level to **Settings -> System -> Developer Options**.
4. Enable **USB Debugging** (or **Network Debugging** on certain OEMs).

#### 3.2 Enable Networked Standby on the TV
To allow your PC to wake the TV after it has been off for extended periods:
1. On your TV, navigate to **Settings -> Network & Internet** and enable **Networked Standby** (also labeled **Wake on LAN / Wake on Cast** or **Quick Start / Dozeless Standby** under **Settings -> System -> Power & Energy** depending on the manufacturer).
2. *Note for TCL Google TVs:* Once paired, CouchSwitch automatically executes the system property unlock required to prevent deep standby from dropping Ethernet/Wi-Fi connections.

#### 3.3 Assign a Static IP Address to the TV
Home routers frequently reassign local IP addresses via DHCP, which breaks network control. If your ISP router restricts DHCP reservation settings, configure a static IP directly on the TV:
1. Check your PC's IPv4 details by running `ipconfig` in Command Prompt (note the **Subnet Mask**, e.g. `255.255.255.0`, and **Default Gateway**, e.g. `192.168.1.1`).
2. On your TV, go to **Settings -> Network & Internet**, select your active **Ethernet** or **Wi-Fi** connection, and open **IP Settings**.
3. Change **IP Settings** from `DHCP` to `Static`:
   - **IP Address:** Pick a high address outside your router's typical DHCP pool, such as `192.168.1.200` (matching your network's first three octets).
   - **Gateway:** Enter your router's Default Gateway (e.g. `192.168.1.1`).
   - **Network Prefix Length:** `24` (equivalent to `255.255.255.0`).
   - **DNS 1 / DNS 2:** `1.1.1.1` and `8.8.8.8` (or your router's IP).

#### 3.4 Pair the TV in CouchSwitch
1. Open the **Smart TV (CEC)** tab in CouchSwitch and select **Android TV / Google TV (ADB + WoL)**.
2. If ADB is not already installed on your system, click **Download Official Google ADB** for automatic installation.
3. Click **Scan Network** and choose your TV from the discovered devices dropdown (this fills the IP and MAC address automatically), or type the Static IP manually.
4. Click **Pair TV & Detect HDMI Inputs** while watching your TV screen.
5. An authorization prompt will appear on the TV. Check **"Always allow from this computer"** and select **Allow**.
6. Click **Pair TV & Detect HDMI Inputs** once more in CouchSwitch. Select the HDMI port connected to your PC from the dropdown list and click **Save Smart TV Settings**.
7. Verify communication using the **Test Sleep TV** and **Test Wake & HDMI** buttons.

### Step 4: Configure Game Optimization and Custom Snapshots
1. Open the **Games & Triggers** tab.
2. Review the **Detected System & Auto-Optimization Tiers** banner at the top to confirm your detected GPU, VRAM, CPU, RAM, and calculated Desk/Couch tiers.
3. Choose an **Optimization Strategy**:
   - `Auto (Smart Hardware Match)` (Recommended)
   - `Prioritize Image Quality`
   - `Prioritize Max FPS (60/120+)`
4. Toggle any of the **26 Built-in Game Presets** on or off. Games currently installed on your PC are marked `Detected`.
5. **Adding Any Other Game via Universal Config Snapshots:**
   - Launch the game on your Desk Monitor, configure your preferred desk graphics settings in-game, and close the game.
   - In CouchSwitch, click **+ Add Custom Game**, select the game's settings file (`.xml`, `.ini`, `.cfg`, `.json`), and click **Capture Desk**.
   - Launch the game once on your TV, set your preferred TV graphics settings in-game, close the game, and click **Capture Couch**.
   - CouchSwitch will now swap both configurations automatically whenever you switch modes.
6. Select your preferred **Couch Frontend Launcher** (`Steam Big Picture`, `Playnite Fullscreen`, or `None`) and click **Save Games & Triggers**.

### Step 5: Daily Operation
You can switch between Desk Mode and Couch Mode at any time using:
- **Dashboard Buttons:** Click **Switch to Couch Mode (TV)** or **Return to Desk Mode**.
- **System Tray:** Right-click the CouchSwitch tray icon next to the Windows clock.
- **Keyboard Shortcuts:** Press `Ctrl+Alt+T` for Couch Mode, or `Ctrl+Alt+M` to force an immediate return to Desk Mode.
- **Gamepad Shortcut:** Hold `Start + Back` (`Options + Share`) simultaneously for 1.5 seconds.
- **Automatic Exit Revert:** Simply exit Steam Big Picture or Playnite Fullscreen from your controller when finished playing; CouchSwitch will restore your desk monitor, switch audio back to your headset, revert game profiles, and put your TV into standby automatically.

---

## Built-in Adaptive Game Profiles

The [`game-profiles/`](game-profiles/) directory provides non-destructive configuration rules (preserving keybindings, controller mappings, and save data) for 26 popular controller-friendly titles:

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
| **Palworld** | `%LOCALAPPDATA%\Pal\Saved\Config\Windows\GameUserSettings.ini` | Resolution, DLSS mode, VRAM texture quality |
| **Persona 3 Reload** | `%LOCALAPPDATA%\P3R\Saved\Config\*\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Red Dead Redemption 2** | `%USERPROFILE%\Documents\Rockstar Games\Red Dead Redemption 2\Settings\system.xml` | Resolution, refresh rate, DLSS/FSR2 tier, VRAM texture quality |
| **Sekiro: Shadows Die Twice** | `%APPDATA%\Sekiro\*\GraphicsConfig.xml` | Window/Fullscreen resolution, VRAM texture quality |
| **Silent Hill 2** | `%LOCALAPPDATA%\SilentHill2\Saved\Config\Windows\GameUserSettings.ini` | Resolution sync, VRAM texture, shadow, and reflection scalability |
| **Star Wars Jedi: Survivor** | `%LOCALAPPDATA%\SwGame\Saved\Config\WindowsNoEditor\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **Tekken 8** | `%LOCALAPPDATA%\TEKKEN 8\Saved\Config\Windows\GameUserSettings.ini` | Resolution sync, VRAM texture and shadow scalability |
| **The Elder Scrolls IV: Oblivion Remastered** | `%USERPROFILE%\Documents\My Games\Oblivion Remastered\Saved\Config\*\GameUserSettings.ini` | Resolution sync, VRAM texture, shadow, and GI scalability |
| **The Witcher 3: Wild Hunt** | `%USERPROFILE%\Documents\The Witcher 3\dx12user.settings` | Resolution, DLSS/FSR2/XeSS upscaler and quality tier, RT guardrail |

---

## Troubleshooting & FAQ

**The TV does not wake up after being powered off for more than 15–20 minutes.**
- Ensure **Networked Standby** / **Quick Start** is enabled in your TV's Network and Power settings.
- Connect the TV via wired **Ethernet** if possible; several budget Wi-Fi chipsets power down completely during deep sleep, whereas Ethernet NICs reliably accept Wake-on-LAN magic packets via the configured MAC address.

**My TV's HDMI audio device is missing from the Couch Audio dropdown.**
- Windows hides disconnected HDMI audio endpoints while a TV is powered off or inactive. Turn the TV on, switch to it (or extend displays temporarily), click **Refresh Hardware** in the **Displays & Audio** tab, select the TV audio output, and click **Save Display & Audio**. CouchSwitch remembers the device ID permanently once saved.

**I accidentally switched to Couch Mode while my TV is unplugged or off, and my monitor turned off.**
- Press **`Ctrl+Alt+M`** on your keyboard at any time. This global panic hotkey immediately forces exclusive display output back to your Desk Monitor.

**My game configuration files are set to Read-Only.**
- CouchSwitch handles `Read-Only` files transparently: it temporarily clears the attribute, writes the updated resolution/upscaler parameters, and restores the `Read-Only` attribute afterward. Note that CouchSwitch intentionally skips patching any game whose process is actively running to prevent file corruption.

---

## Contributing New Game Profiles

New game profiles can be added without modifying C# source code by placing a `.json` definition in [`game-profiles/`](game-profiles/):

```json
{
  "id": "example_game",
  "name": "Example Game",
  "configPath": "%LOCALAPPDATA%\\ExampleGame\\Saved\\Config\\Windows\\GameUserSettings.ini",
  "format": "regex",
  "processNames": ["ExampleGame-Win64-Shipping"],
  "adaptiveRules": [
    { "pattern": "ResolutionSizeX=\\d+", "replacement": "ResolutionSizeX={TARGET_WIDTH}" },
    { "pattern": "ResolutionSizeY=\\d+", "replacement": "ResolutionSizeY={TARGET_HEIGHT}" },
    { "renderTiers": ["NativeUltra"], "pattern": "Upscaler=\\w+", "replacement": "Upscaler=Off" },
    { "gpuVendor": "NVIDIA", "renderTiers": ["QualityUpscale"], "pattern": "Upscaler=\\w+", "replacement": "Upscaler=DLSS_Quality" },
    { "gpuVendor": "AMD", "renderTiers": ["QualityUpscale"], "pattern": "Upscaler=\\w+", "replacement": "Upscaler=FSR_Quality" },
    { "textureTiers": ["Medium", "Low"], "pattern": "Textures=\\w+", "replacement": "Textures=Medium" }
  ]
}
```

### Supported Placeholders & Rule Filters
- **Placeholders:** `{TARGET_WIDTH}`, `{TARGET_HEIGHT}`, `{TARGET_HZ}`, `{DESK_WIDTH}`, `{DESK_HEIGHT}`, `{DESK_HZ}`, `{COUCH_WIDTH}`, `{COUCH_HEIGHT}`, `{COUCH_HZ}`. Wildcards (`*`) in `configPath` are expanded automatically.
- **Hardware Filters:**
  - `gpuVendor`: `"NVIDIA"`, `"AMD"`, `"INTEL"`
  - `renderTiers`: `["NativeUltra", "QualityUpscale", "BalancedUpscale", "PerformanceUpscale"]`
  - `textureTiers`: `["Ultra", "High", "Medium", "Low"]`
  - `cpuTiers`: `["High", "Mid", "Low"]`
  - `allowRayTracing`: `true` or `false`
  - `minVramGb`, `maxVramGb`, `minRamGb`: integer thresholds in gigabytes

---

## Building from Source

Requires the **[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** on Windows 10 or Windows 11:

```powershell
# Run in development mode
dotnet run --project src/CouchSwitch/CouchSwitch.csproj

# Publish standalone single-file portable executable
dotnet publish src/CouchSwitch/CouchSwitch.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -p:DebugSymbols=false `
  -o dist/CouchSwitch

New-Item -ItemType Directory -Path "dist/CouchSwitch/game-profiles" -Force | Out-Null
Copy-Item -Path "game-profiles/*" -Destination "dist/CouchSwitch/game-profiles/" -Recurse -Force
```

---

## Project Structure

- `src/CouchSwitch/Services/DisplayService.cs` — Win32 CCD topology switching and EDID mode interrogation.
- `src/CouchSwitch/Services/AudioService.cs` — CoreAudio `IMMDeviceEnumerator` and `IPolicyConfig` COM interop.
- `src/CouchSwitch/Services/HardwareProfilerService.cs` — GPU tiering, 64-bit registry VRAM detection, CPU/RAM profiling, and pixel-demand evaluation.
- `src/CouchSwitch/Services/GameProfileService.cs` — Adaptive JSON rule engine, Read-Only safe patcher, and Universal Config Snapshot manager.
- `src/CouchSwitch/Services/Tv/` — Modular `ITvController` interface, `AndroidTvController` (WoL + ADB + Cast discovery), and `GenericTvController`.
- `src/CouchSwitch/Services/HotkeyService.cs` & `ControllerWatcherService.cs` — Global `HWND_MESSAGE` hotkeys and XInput/RawInput controller polling.
- `src/CouchSwitch/Services/SessionWatcherService.cs` — Steam Big Picture and Playnite Fullscreen lifecycle monitor.

---

## License

Released under the [MIT License](LICENSE). Copyright (c) 2026 Marcelo Ferreira.
