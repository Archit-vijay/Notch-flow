# AGENTS.md

## Project Overview

**NotchFlow** is a modern, extensible, and high-performance **Dynamic Island / Notch utility for Windows 10 and Windows 11**, built in **C# / .NET 9 with WPF and WPF-UI**.

It provides a fluid, context-aware interactive notch pinned to the top center of the display that expands on hover and collapses on mouse leave. Key modules include:
1. **Smart Web Surfing & Reactive Now Playing**: Quick-launches **YT Music**, **YouTube**, and **Spotify** (preferring installed Windows desktop apps/PWAs or falling back to browser links), while dynamically revealing the Now Playing HUD (`SystemMediaBridge`) only while those platforms play.
2. **Integrated AI Assistant HUD**: Instant access to Gemini, OpenAI, Claude, and local models (Ollama) with DPAPI-encrypted BYOK storage.
3. **Quick File Converter**: Instant drag-and-drop file format conversions (images, Markdown/JSON/text, and local FFmpeg media when available on `PATH`).
4. **Modular Widget Architecture**: Pluggable widgets (`IWidgetPlugin`) and real hardware controls (CoreAudio master volume, `Ctrl + Alt + M` global mic mute).

---

## Technical Stack & Dependencies

### Runtime & Core
- **Platform**: Windows 10 (Build 19041+) and Windows 11 (64-bit)
- **Language**: C# 13 / .NET 9.0
- **UI Framework**: WPF (Windows Presentation Foundation) with hardware-accelerated Direct3D composition
- **Design System**: `Wpf.Ui` (Fluent 2 design, native Windows 11 dark mode styling, subtle glassmorphism/acrylic borders)
- **Architecture Pattern**: MVVM (Model-View-ViewModel) with CommunityToolkit.Mvvm

### Native Interoperability & System Control
- **Win32 P/Invoke**: `User32.dll`, `DwmApi.dll`, `Shell32.dll`
- **Window Management**: `WS_POPUP`, `WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, `WS_EX_NOACTIVATE`
- **Input & Hover**: `WM_MOUSEACTIVATE` (`MA_NOACTIVATE`), `TrackMouseEvent` (`WM_MOUSEHOVER`, `WM_MOUSELEAVE`)
- **Audio Control**: Core Audio APIs (`MMDeviceAPI`, `IAudioEndpointVolume`) for global master mic mute and per-app volume
- **Global Hotkeys**: `RegisterHotKey` / `UnregisterHotKey` for system-wide shortcuts (e.g. `Ctrl + Alt + M`)
- **System Media**: WinRT `Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager` (GSMTC)

### Services & Subsystems
- **Web & Media Companion**: `PlatformLauncherService` (desktop/PWA app detection with browser fallback) + event-driven Windows GSMTC monitor (`SystemMediaBridge`).
- **AI Hub**: Multi-provider REST client (Google Gemini, OpenAI, Anthropic Claude, Ollama).
- **File Conversion**: WPF `BitmapEncoder` image conversion, Markdown/JSON/Text transforms, and local `ffmpeg` CLI runner.
- **Security**: Windows Data Protection API (`ProtectedData` / DPAPI) for encrypting API keys.

---

## Repository Structure

```
NotchFlow/
├── AGENTS.md                   # Project rules, architecture standards, AI guidelines
├── PROJECT_CONTEXT.md          # Comprehensive domain models, architecture, and state
├── ROADMAP.md                  # Living checklist of development milestones
├── docs/
│   └── DECISIONS.md            # Architectural Decision Records (ADRs)
└── src/
    ├── NotchFlow.App/          # WPF Presentation layer (Views, ViewModels, Controls)
    │   ├── Assets/             # Icons, vector resources, sounds
    │   ├── Behaviors/          # WPF blend behaviors (hover, drag-and-drop)
    │   ├── Controls/           # Custom notch widgets, capsule sliders, lyric views
    │   ├── Styles/             # Fluent 2 XAML themes, brush dictionaries
    │   ├── ViewModels/         # MainNotchViewModel, MediaViewModel, AIViewModel
    │   └── Views/              # NotchWindow.xaml, SettingsWindow.xaml
    ├── NotchFlow.Core/         # Shared contracts, plugin interfaces, domain entities
    │   ├── Contracts/          # IWidgetPlugin, IMediaService, IAIService, IConverter
    │   ├── Events/             # Weak-referenced EventAggregator message types
    │   └── Models/             # TrackInfo, AIConversation, ConversionJob, WidgetConfig
    ├── NotchFlow.Native/       # Low-level Windows OS interop
    │   ├── Audio/              # EndpointVolumeWatcher, MasterMicController
    │   ├── Display/            # MultiMonitorManager, FullscreenDetector
    │   ├── Hotkeys/            # GlobalHotkeyHook
    │   └── Win32/              # NativeMethods, WindowStyles, DwmApiWrappers
    └── NotchFlow.Services/     # Business logic & background workers
        ├── AI/                 # Hybrid AI providers (OpenAI, Claude, Gemini, WebSession)
        ├── Conversion/         # FFmpegService, DocumentConversionService
        ├── Media/              # HeadlessSpotifyService, YouTubeMusicService, GsmtcBridge
        ├── Network/            # LocalQrTransferServer, WifiDirectService
        └── Storage/            # EncryptedSettingsStore, ClipboardHistoryRepository
```

---

## Critical Engineering Rules

### 1. The Non-Activating Window Rule (Zero Focus Stealing)
- **Rule**: The notch window must **NEVER** steal input focus from the user's active foreground application (games, code editors, full-screen videos).
- **Implementation**:
  - The window handle (`HWND`) must always enforce `WS_EX_NOACTIVATE` (0x08000000) and `WS_EX_TOOLWINDOW` (0x00000080).
  - Intercept `WM_MOUSEACTIVATE` in the `WndProc` hook and return `MA_NOACTIVATE` (3) or `MA_NOACTIVATEANDEAT` (4).
  - Never call `window.Activate()` or `window.Focus()` on mouse hover or widget clicks.

### 2. Low Memory & 0% Idle CPU Budget
- **Rule**: Background idle resource consumption must not exceed ~30 MB RAM and ~0% CPU.
- **Implementation**:
  - Do not use continuous polling loops (`while(true) Thread.Sleep`) for hover detection or hardware monitoring.
  - Use native Windows events (`TrackMouseEvent`, `RegisterShellHookWindow`, `IAudioEndpointVolumeCallback`).
  - Stop timers and rendering ticks when the notch is in its resting/collapsed state.
  - Unsubscribe from event subscriptions using weak references or explicit `IDisposable` cleanups.

### 3. UI/UX Parity with NotchPixel
- **Visuals**:
  - Dark OLED aesthetic: Deep black background (`#0A0A0A` or `#000000`), smooth corner radius (pill shape in resting state, rounded rectangle in expanded state).
  - Subtle borders: 1px border with `#FFFFFF12` opacity for depth.
  - Fluid Physics: Spring animations with natural damping (no abrupt linear resizing; use cubic ease-out or spring physics formulas).
- **Interactions**:
  - Resting state: Compact pill (approx. 180px × 32px) pinned to the top center.
  - Hover trigger: Expands smoothly within 200–250ms when hovered.
  - Exit trigger: Delays collapse by ~150ms on mouse leave to prevent accidental flickering.
  - File Drop: Automatically expands into the File Shelf when dragging files over the notch.

### 4. Reactive & Low-Overhead Media Handling
- **Rule**: Keep Now Playing dormant and hidden when target media (YT Music, YouTube, Spotify) is inactive.
- Use event-driven Windows GSMTC updates and keep progress interpolation timers paused when playback stops.

### 5. Secure Token & Key Management
- Never store raw API keys (OpenAI, Anthropic, Gemini) or OAuth refresh tokens in plain text JSON or XML.
- Encrypt all credentials using `System.Security.Cryptography.ProtectedData` (Windows DPAPI) locked to the current Windows user profile.

---

## Communication & Maintenance Guidelines
- When updating features, update `ROADMAP.md` to reflect real, validated completion.
- Significant design trade-offs or architectural pivots must be documented in `docs/DECISIONS.md`.
- Keep changes incremental, testable, and cleanly separated between Presentation, Services, and Native layers.
