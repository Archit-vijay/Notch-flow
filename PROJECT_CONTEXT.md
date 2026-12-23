# PROJECT_CONTEXT.md

# NotchFlow — Project Context & Architecture

## 1. Project Purpose & Vision

**NotchFlow** is an open, extensible, and high-performance **Dynamic Island / Notch utility** designed for Windows 10 and 11. It blends seamlessly into the top-center edge of the screen, providing users with instant access to media playback, system utilities, clipboard history, file sharing, AI assistance, and rapid file conversions.

The application adheres strictly to three core design pillars:
1. **Zero Intrusion**: Never steals window focus (`WS_EX_NOACTIVATE`), minimizes idle CPU utilization, and avoids background polling loops when dormant.
2. **Smart App-or-Web Integration**: Launches native Windows desktop apps/PWAs when installed (e.g., Spotify Desktop) or falls back cleanly to browser links (**YT Music**, **YouTube**, **Spotify**), mirroring active playback via Windows GSMTC.
3. **Fluid Aesthetic & Extensibility**: Matches dark OLED hardware notch aesthetics (`#040406 -> #000000`) backed by decoupled Core / Native / Services / App layers.

---

## 2. Design Focus: Solving Notch Utility Limitations

While commercial notch utilities demonstrated the appeal of a Mac-style island on Windows, NotchFlow solves several practical ergonomics gaps:

| Feature Area | Common Limitation | NotchFlow Solution |
| :--- | :--- | :--- |
| **Media & Web Launching** | Forces users either into sluggish embedded players or disconnected browser bookmarks. | **Web Surfing + Reactive Now Playing**: Detects whether Spotify / YT Music / YouTube desktop apps are installed (launching desktop app vs website automatically) and reveals the **Now Playing** tab only while those targets play. |
| **AI Capabilities** | Only displays passive status notifications for external agents. | **Interactive AI Assistant HUD**: Quick floating AI prompt bar supporting Gemini, OpenAI, Claude, and local Ollama with clipboard helpers. |
| **File Management** | Provides a drag-and-drop shelf without local transformations. | **Integrated Quick File Converter**: Drop images, Markdown/JSON/text, or audio/video files onto the notch for instant local format conversions. |
| **Resting State** | Static empty bezel bar when idle. | **Idle Pixel Cat Pet**: Pixelated cat animates when quiet and smoothly crossfades into active media (returning after an `8s` grace period). |

---

## 3. High-Level System Architecture

NotchFlow is structured into decoupled layers to ensure responsiveness, safety, and maintainability:

```
+-------------------------------------------------------------------------+
|                         PRESENTATION LAYER                              |
|                     (WPF / WPF-UI Dark Theme)                           |
|                                                                         |
|  +-------------------------------------------------------------------+  |
|  |                 NotchWindow (Borderless HWND)                     |  |
|  |   [Resting Cat/Media Pill] <--- Cubic Ease ---> [Expanded Island] |  |
|  +-------------------------------------------------------------------+  |
|  | Tabs: [Web Surfing] [Now Playing?] [AI] [Converter] [Tools]       |  |
|  +-------------------------------------------------------------------+  |
+------------------------------------+------------------------------------+
                                     | Data Binding / Commands
+------------------------------------+------------------------------------+
|                         VIEW-MODEL LAYER                                |
|                   (CommunityToolkit.Mvvm)                               |
|                                                                         |
|  NotchViewModel · MediaViewModel · NotificationViewModel · CallCheckVM  |
+------------------------------------+------------------------------------+
                                     | Models
+------------------------------------+------------------------------------+
|                       CORE & DOMAIN LAYER                               |
|                                                                         |
|  - PixelCatEngine   - WebLauncherItem / SystemMediaSnapshot             |
|  - WidgetTab / NotchState   - SystemNotificationItem / AudioDeviceItem  |
+------------------------------------+------------------------------------+
                                     |
         +---------------------------+---------------------------+
         |                                                       |
+--------v-----------------------+             +-----------------v--------+
|       SERVICES LAYER           |             |    NATIVE WIN32 LAYER    |
|                                |             |                          |
| - PlatformLauncherService      |             | - NonActivatingWindowHook|
|   (Desktop App / Browser URLs) |             |   (WS_EX_NOACTIVATE)     |
| - SystemMediaBridge (GSMTC)    |             | - GlobalHotkeyHook       |
| - SystemNotificationService    |             |   (Ctrl + Alt + M)       |
| - AiAssistantService (BYOK)    |             | - NativeMethods          |
| - FileConverterService         |             |                          |
| - SystemAudioService & DPAPI   |             |                          |
+--------------------------------+             +--------------------------+
```

---

## 4. Subsystems Detail

### A. Windowing & Spring Physics Engine
- **Window Handle (`HWND`)**: Configured with `WS_POPUP`, `WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, and `WS_EX_NOACTIVATE`.
- **Focus Guard**: Implements a custom `HwndSourceHook` that catches `WM_MOUSEACTIVATE` and responds with `MA_NOACTIVATE`. Users can interact with sliders, buttons, and text fields without detaching keyboard focus from games, IDEs, or document editors.
- **Physics**: Smooth transitions driven by a custom `SpringAnimationHelper` using critically damped harmonic oscillator equations ($F = -kx - c\dot{x}$) to mimic natural organic motion.

### B. Web Surfing & Reactive Media Engine
- **Smart Platform Launcher (`PlatformLauncherService`)**: Checks for local Windows desktop installers, Microsoft Store AppX packages, URI protocols, and Chromium/Edge PWA Start Menu shortcuts for **YT Music**, **YouTube**, and **Spotify**, launching installed desktop apps directly or opening websites otherwise (alongside user-added `+ Add a site` shortcuts).
- **Windows GSMTC Bridge (`SystemMediaBridge`)**: Event-driven monitor tracking active playback, cover thumbnails, and timelines strictly for YT Music, YouTube, and Spotify, controlling Now Playing visibility cleanly with an `8s` grace transition back to the idle pixel cat.

### C. AI Assistant HUD
- **BYOK & Local Models (`AiAssistantService`)**: Direct REST API clients for Google Gemini, OpenAI, Anthropic Claude, and local Ollama (`http://localhost:11434`).
- **HUD Interface**: Includes prompt input, response viewer, and clipboard paste/explain helpers.

### D. Quick File Converter & Tools
- **Local Conversion Pipeline (`FileConverterService`)**: Converts images natively via WPF `BitmapEncoder`, formats/exports Markdown, JSON, and plain text, and delegates audio/video transcoding to local `ffmpeg` when available on `PATH`.
- **Hardware Controls (`SystemAudioService`)**: CoreAudio master volume slider, global mic mute hotkey (`Ctrl + Alt + M`), Windows Settings shortcuts, and clipboard snippet preview.

---

## 5. Security & Configuration Storage

- All user data resides strictly within `%APPDATA%\NotchFlow\` and runtime logs under `%LOCALAPPDATA%\NotchFlow\Logs`.
- AI API keys are encrypted at rest using Windows DPAPI (`DataProtectionScope.CurrentUser`).
- No external telemetry, tracking scripts, or analytics are embedded.
