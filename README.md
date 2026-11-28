# CouchSwitch 🎮📺

**Turn your Windows PC into a 1-click Living Room Console for *any* TV — with Virtual HDMI-CEC, Exclusive Win32 Display Switching, Native Audio Routing, and Hardware-Aware Auto Game Optimization.**

[![Build & Release](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0EA5E9?style=flat-square)](#)
[![.NET 8](https://img.shields.io/badge/.NET-8.0%20WPF-6366F1?style=flat-square)](#)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)

---

## Why CouchSwitch Exists

Connecting a gaming PC to both a desk monitor and a living room/bedroom TV (`1080p @ 60Hz`, `1440p @ 120Hz`, or `4K @ 60Hz/120Hz+`) sounds effortless on paper — until Windows gets in the way:

1. **GPUs have no HDMI-CEC:** Unlike a PS5 or Xbox, your PC graphics card cannot wake your TV, switch it to the right HDMI port, or put the TV back to sleep when you finish playing.
2. **Windows 11 `DisplaySwitch.exe` is unreliable:** Extended desktop leaves your mouse lost on another screen, causes Steam Big Picture or games to open on the wrong monitor, and often fails to negotiate `59.94Hz` vs `60Hz` EDID modes.
3. **Monitor vs. TV Graphics Mismatch:** Every user has a different combination of TV resolution (`720p`, `1080p`, `1440p`, `4K`) and PC hardware (`GTX 1660` to `RTX 5090`, `8GB` to `64GB` RAM). Moving between screens normally forces you to re-tweak resolution, DLSS/FSR/XeSS, Ray Tracing, and textures every single session.

**CouchSwitch** solves all of these in a single lightweight, zero-dependency portable `.exe`.

---

## Key Features

- **📺 Virtual HDMI-CEC for Smart TVs:**
  - Automatically wakes **Android TV / Google TV** models (TCL, Sony Bravia, Hisense, Philips, Xiaomi, Nvidia Shield) via **Wake-on-LAN + ADB**, switches directly to your PC's HDMI port, and puts the TV into standby when returning to Desk Mode.
  - Built-in **1-click Google ADB downloader**, local subnet **Google Cast / ADB TV scanner**, and automatic `dumpsys tv_input` HDMI URI parser (including hidden Networked Standby unlock for TCL Google TVs).
  - Works in **Display & Audio Switch Only** mode (`Controller: None`) with any standard TV or projector.
- **🖥️ Native EDID Auto-Detection & Exclusive Display Engine:**
  - Automatically reads your TV and Monitor's **Preferred Native EDID Resolution & Supported Refresh Rates** (`720p`, `1080p`, `1440p`, `4K 60Hz`, `4K 120Hz/144Hz+`, Ultrawide).
  - Uses direct Win32 CCD (`QueryDisplayConfig` / `SetDisplayConfig` with `QDC_ALL_PATHS`) matched by hardware EDID token — completely disabling the unused screen so games *cannot* open on the wrong monitor.
- **🔊 Zero-Dependency CoreAudio Switching:**
  - Native Windows COM (`IPolicyConfig`) switches Console, Multimedia, and Communications playback devices instantaneously between your desk headphones/speakers and TV HDMI/Soundbar.
- **🧠 Hardware-Aware Smart Game Optimizer (`GPU + VRAM + CPU + RAM + Resolution`):**
  - Profiles your PC in milliseconds: **GPU performance tier (1–5)**, **64-bit dedicated VRAM** (via Windows Display Class Registry), **CPU cores/threads & X3D cache**, and **System RAM**.
  - Crosses your PC's power against the **target screen's pixel demand (`Width × Height × Hz`)** on both Desk and Couch to pick the optimal tier automatically:
    - **`NativeUltra`** *(e.g. RX 6800 XT on a 1080p TV, or RTX 4090 on 4K 60Hz)* -> 100% Native resolution, Ultra presets, Ray Tracing enabled where supported.
    - **`QualityUpscale`** *(e.g. RX 6800 XT / RTX 4070 on 4K 60Hz)* -> **DLSS / FSR / XeSS Quality**, High/Ultra settings, disables heavy RT to lock 60–90 FPS.
    - **`BalancedUpscale`** *(e.g. RTX 3060 / 4060 on 4K 60Hz, or High-End GPU on 4K 120Hz)* -> **DLSS / FSR / XeSS Balanced**.
    - **`PerformanceUpscale`** *(e.g. GTX 1660 / RX 6600 / Handheld APU on a 4K TV)* -> **DLSS / FSR Performance** (clean 1080p internal upscale) + **VRAM/RAM Texture Guardrails** so 6–8GB cards never stutter at high resolutions.
  - Includes **Universal Config Snapshots** so you can capture & swap Desk vs. Couch configs for *any* custom game in 2 clicks.
- **🎮 Console-Grade Triggers & Auto-Revert:**
  - **Controller Chord:** Hold **Start + Back** (**Options + Share** on DualSense) for 1.5 seconds to toggle between Desk Mode and Couch Mode from the couch.
  - **Global Win32 Hotkeys:** `Ctrl+Alt+T` for Couch Mode and `Ctrl+Alt+M` as an instant Desk Mode panic restore key.
  - **Frontend Session Watcher:** Launches **Steam Big Picture** or **Playnite Fullscreen** on your TV, monitors active games, and automatically restores Desk Mode + sleeps your TV when you exit Big Picture.

---

## Built-in Steam Controller Blockbusters (13 Games)

[`game-profiles/`](game-profiles/) ships with hardware-adaptive rules (preserving all keybinds, controller layouts, and saves) for:

- **Elden Ring** *(Resolution sync + VRAM Texture scaling + RT guardrail)*
- **Black Myth: Wukong** *(Resolution sync + VRAM Texture & Shadow tiering)*
- **Cyberpunk 2077** *(Resolution + DLSS/FSR3/XeSS tiering + CPU Crowd Density + RT guardrail + Headphones ↔ TV Speakers)*
- **Red Dead Redemption 2** *(Resolution & Hz + DLSS/FSR2 tiering + VRAM Texture scaling)*
- **Baldur's Gate 3** *(Resolution & Hz + DLSS/FSR2 tiering)*
- **Grand Theft Auto V Enhanced** *(Resolution & Hz + DLSS/FSR3 tiering)*
- **The Witcher 3: Wild Hunt (DX12)** *(Resolution + DLSS/FSR2/XeSS tiering + RT guardrail)*
- **Hogwarts Legacy** *(Resolution + DLSS/FSR2/XeSS tiering + RT guardrail)*
- **God of War** *(Resolution + DLSS/FSR tiering)*
- **FINAL FANTASY XVI** *(Resolution & Hz + DLSS/FSR3 tiering)*
- **Sekiro: Shadows Die Twice** *(Resolution sync + VRAM Texture scaling)*
- **Palworld** *(Resolution + DLSS tiering + VRAM Texture scaling)*
- **BeamNG.drive** *(Resolution & Hz + Texture scaling)*

### Contributing New Adaptive Game Profiles

Adding support for a new game requires **zero C# code** — create a `.json` file in [`game-profiles/`](game-profiles/):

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

Supported rule filters: `gpuVendor` (`NVIDIA`, `AMD`, `INTEL`), `renderTiers` (`NativeUltra`, `QualityUpscale`, `BalancedUpscale`, `PerformanceUpscale`), `textureTiers` (`Ultra`, `High`, `Medium`, `Low`), `cpuTiers` (`High`, `Mid`, `Low`), `allowRayTracing` (`true`/`false`), `minVramGb`, `maxVramGb`, `minRamGb`.

---

## Quick Start

1. Download `CouchSwitch-win-x64-portable.zip` from **[Releases](../../releases)**, extract it anywhere, and launch `CouchSwitch.exe`.
2. **Displays & Audio Tab:** Turn your TV on once, click **Refresh Hardware**, select your **Monitor** and **TV** (CouchSwitch auto-reads each screen's native EDID resolution & refresh rate!), choose your audio outputs, and click **Save Display & Audio**.
3. **Smart TV (CEC) Tab *(Optional — Android TV / Google TV)*:** Enable **Developer Options -> USB/Network Debugging** on your TV, click **Scan Network**, click **Pair TV & Detect HDMI Inputs**, select your PC's HDMI port, and save.
4. **Games & Triggers Tab:** Verify your detected hardware tier, pick **Auto / Quality / Max FPS**, choose **Steam Big Picture** or **Playnite**, and press **Switch to Couch Mode (TV)** (`Ctrl+Alt+T` or hold `Start + Back` on your controller)!

---

## Building from Source

Requires the **[.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** on Windows:

```powershell
dotnet publish src/CouchSwitch/CouchSwitch.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist/CouchSwitch

Copy-Item -Path "game-profiles" -Destination "dist/CouchSwitch/game-profiles" -Recurse -Force
```

---

## License

Released under the [MIT License](LICENSE). Copyright © 2026 Marcelo Ferreira.
