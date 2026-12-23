# NotchFlow

A native, non-activating **Dynamic Island / Notch companion** for Windows 10 and Windows 11, built with C# / .NET 9 and WPF.

Pinned at the top center of the primary display, NotchFlow expands smoothly on hover and collapses cleanly when you move away—without stealing focus from active apps or games.

---

## Features

- **Idle Pixel Cat Pet (`PixelCatEngine`)**
  - When nothing is playing, the collapsed pill hosts a monochrome pixel cat that sits quietly and periodically strolls within the notch bounds (with rendering timers automatically stopped when hidden).
- **Smart Web Surfing Dock**
  - Quick-launch cards for **YT Music**, **YouTube**, and **Spotify**, plus custom persistent website shortcuts (`+ Add a site`).
  - Automatically checks whether a platform's Windows desktop app / Store package / Start Menu PWA is installed and launches it directly—or falls back cleanly to your default browser (`music.youtube.com`, `youtube.com`, `open.spotify.com`).
- **Windows Notification Drawer (`SystemNotificationService`)**
  - Displays live Windows toast notifications via `UserNotificationListener` grouped by app with real app icons (or branded monogram fallbacks), unread dot indicators, `+N` overflow counts, expandable per-notice details, per-card/per-notice `×` dismiss buttons, and a `Clear all` action.
  - Uses push events when available and falls back to lightweight `2s` polling when unpackaged, persisting dismissed IDs locally so cleared alerts stay dismissed.
- **Reactive Now Playing HUD (`SystemMediaBridge`)**
  - Uses Windows GSMTC (`GlobalSystemMediaTransportControlsSessionManager`) to mirror **YT Music**, **YouTube**, and **Spotify** playback automatically.
  - The resting pill transitions subtly from the pixel cat to cover art, track title (or `YouTube Playing`), and animated beat bars—waiting an `8s` grace period after pause/stop before settling back to the cat.
  - The **Now Playing** tab is visible only while one of those platforms is active and includes cover artwork, elapsed/remaining timestamps, click-to-seek scrubber, and Previous / Play-Pause / Next transport controls.
- **AI Assistant HUD**
  - Quick prompt bar and clipboard explain/paste helpers supporting **Google Gemini**, **OpenAI**, **Anthropic Claude**, and local **Ollama**. API keys are encrypted per-user at rest via Windows DPAPI (`ProtectedData`).
- **Drag-and-Drop File Converter**
  - Drop images (`.png`, `.jpg`, `.bmp`, `.gif`, `.tiff`), text/data (`.md`, `.json`, `.txt`), or audio/video files onto the notch for quick local conversions (uses `ffmpeg` from `PATH` for audio/video formats).
- **System Controls & Global Shortcut**
  - CoreAudio master speaker volume slider, live microphone mute toggle (`Ctrl + Alt + M`), quick links to Wi-Fi and Bluetooth settings, and live clipboard snippet preview.
- **Ready for Calls (`CallCheckViewModel`)**
  - Two-column pre-call check drawer with a large circular mic mute toggle, active speaker/microphone device selectors, stereo speaker chime test, live microphone RMS level test (with inline emerald level bar), and a mirrored native WinRT webcam preview (`CameraPreviewWindow`, with fallback to `microsoft.windows.camera:`).
- **Zero-Focus-Stealing Window**
  - Enforces `WS_EX_NOACTIVATE` + `WS_EX_TOOLWINDOW` and suppresses `WM_MOUSEACTIVATE` unless interacting directly inside a text input.

---

## Tech Stack

- **Runtime:** .NET 9 (`net9.0-windows10.0.19041.0`)
- **UI:** WPF, CommunityToolkit.Mvvm, WPF-UI
- **System Integration:** Win32 `User32.dll` hooks, WinRT `GlobalSystemMediaTransportControlsSessionManager` & `UserNotificationListener`, `NAudio.CoreAudioApi` (`MMDeviceAPI`)
- **Testing:** xUnit (`NotchFlow.Tests`)

---

## Solution Layout

```text
NotchFlow/
├── src/
│   ├── NotchFlow.Core/        # Enums, models, and PixelCatEngine
│   ├── NotchFlow.Native/      # Win32 WS_EX_NOACTIVATE hooks and global hotkeys
│   ├── NotchFlow.Services/    # PlatformLauncherService, GSMTC bridge, Notifications, CoreAudio, AI, FileConverter, DPAPI storage
│   └── NotchFlow.App/         # WPF presentation layer, ViewModels, Views, sprites
├── tests/
│   └── NotchFlow.Tests/       # Unit & service tests (PixelCatEngine, notifications, call check, launcher, GSMTC, converter, audio)
├── docs/
│   └── DECISIONS.md           # Architectural Decision Records (ADRs)
├── ROADMAP.md
└── NotchFlow.sln
```

---

## Getting Started

### Prerequisites

- Windows 10 (19041+) or Windows 11
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- Optional: [`ffmpeg`](https://ffmpeg.org/) on `PATH` for audio/video conversions in the Converter tab

### Build & Test

```powershell
dotnet restore NotchFlow.sln
dotnet build NotchFlow.sln
dotnet test NotchFlow.sln
```

### Run

```powershell
dotnet build src/NotchFlow.App/NotchFlow.App.csproj
# Launch the compiled executable directly so shell handles detach cleanly:
Start-Process .\src\NotchFlow.App\bin\Debug\net9.0-windows10.0.19041.0\NotchFlow.App.exe
```

Runtime logs (if any) are stored per-user under `%LOCALAPPDATA%\NotchFlow\Logs`, and encrypted settings/shortcuts reside under `%APPDATA%\NotchFlow`.

---

## License

Released under the [MIT License](LICENSE).
