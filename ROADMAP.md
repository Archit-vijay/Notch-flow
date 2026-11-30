# ROADMAP.md

# NotchFlow — Development Roadmap

This roadmap tracks the development milestones for **NotchFlow**. 
Items are marked complete (`[x]`) only after the functionality is implemented, tested, and validated.

---

## Phase 1 — Project Foundation & Non-Activating Shell

- [x] Initialize repository structure (`NotchFlow.App`, `NotchFlow.Core`, `NotchFlow.Native`, `NotchFlow.Services`)
- [x] Configure .NET 9.0 build configuration and NuGet dependencies (`WPF-UI`, `CommunityToolkit.Mvvm`)
- [x] Implement Win32 `HwndSource` hook with `WS_POPUP`, `WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, and `WS_EX_NOACTIVATE`
- [x] Implement `WM_MOUSEACTIVATE` suppression returning `MA_NOACTIVATE` (zero focus stealing from active apps)
- [x] Configure Per-Monitor dynamic display geometry pinning
- [x] Build baseline dark OLED resting pill window (200px × 34px, corner radius 17px, `#0C0C0E` background)
- [x] Implement right-click context menu (Expand/Collapse, Exit NotchFlow) and Escape key support
- [ ] Implement system tray icon for background lifecycle, quick settings, and clean exit

**Status: COMPLETE (Milestone 1)**

---

## Phase 2 — Fluid Spring Physics & Interaction Engine

- [x] Implement hardware-accelerated cubic spring animation engine for seamless width/height expansion
- [x] Implement static zero-jitter transparent canvas with pass-through click-through outside the pill
- [x] Add debounced entry (40ms) and exit (240ms) hover tracking to eliminate jitter/glitching
- [x] Build the expanded island container with 4 dedicated widget tabs (Music, AI, Converter, Tools)
- [x] Implement idle Pixel Cat Pet (`PixelCatEngine` + crisp nearest-neighbor sprites) sitting & wandering inside the resting notch
- [x] Implement drag-over file detection to automatically trigger the Converter tab & stage file
- [x] Add animated equalizer & pointer spotlight micro-interactions on obsidian glass UI

**Status: COMPLETE (Milestone 2)**

---

## Phase 3 — Baseline NotchPixel Parity

- [x] **Windows GSMTC Bridge**: Connect to `GlobalSystemMediaTransportControlsSessionManager` (`SystemMediaBridge`) to mirror Spotify, YT Music & YouTube playback + thumbnails
- [x] **Media Controls**: Album/video cover art, interactive scrub bar, play/pause, next/previous buttons & elapsed/remaining timestamps
- [ ] **Synced Lyrics Viewer**: Real-time timed lyrics overlay using LRCLIB API
- [x] **Global Mic Mute**: Real CoreAudio master microphone toggle (`SystemAudioService`) with global shortcut (`Ctrl + Alt + M` via `GlobalHotkeyHook`)
- [x] **Quick System Toggles**: Real CoreAudio master volume slider, Wi-Fi/Bluetooth Windows Settings deep links, and live network indicator
- [x] **Clipboard Snippet**: Live Windows clipboard text preview in Tools & one-click AI Clipboard/Explain
- [ ] **Utility Widgets**: World time, live weather, focus timer, and quick reminders

**Status: IN PROGRESS**

---

## Phase 4 — Web Surfing Smart Launcher & Reactive Now Playing

- [x] **Web Surfing Launcher (`PlatformLauncherService`, `NotchWindow`)**:
  - [x] Smart 3-card platform dock (**YT Music**, **YouTube**, **Spotify**) styled natively from React Bits `BorderGlow` + `GlareHover`
  - [x] Automatic Windows desktop app / PWA detection (`Spotify.exe` / AppX `SpotifyAB.SpotifyMusic`, YouTube Music / YouTube desktop & shortcuts) with clean browser URL fallback
  - [x] Custom website shortcut bar (`+ Add a site`, saved cleanly in `%APPDATA%\NotchFlow\web_shortcuts.json`)
- [x] **Reactive Now Playing HUD (`SystemMediaBridge`, `MediaViewModel`)**:
  - [x] Conditional tab & pill visibility: Now Playing tab (`IconMusic`) appears ONLY when YT Music, YouTube, or Spotify is actively playing (or within its `8s` grace delay), returning smoothly to Pixel Cat & Web Surfing when quiet
  - [x] Editorial Now Playing controls (`Previous` · `Play / Pause` · `Next` — no Stop button), ambient cover art, and `ElasticSlider`-style interactive scrub bar with elapsed & remaining (`-1:50`) timestamps
  - [x] Removed standalone headless OAuth / YouTube downloading music streaming subsystem

**Status: COMPLETE (Web Surfing + Reactive Now Playing HUD)**

---

## Phase 5 — Hybrid AI Assistant HUD

- [x] **AI Provider Engine**:
  - [x] Implement BYOK REST clients supporting Google Gemini, OpenAI, Anthropic Claude, and local Ollama (`AiAssistantService`)
  - [x] Secure BYOK API Key storage using DPAPI (`SecureTokenStore`)
- [ ] **Web Session Companion**:
  - [ ] Implement isolated WebView2 authentication session for users with consumer web subscriptions
  - [ ] Automated conversation synchronization without API token charges
- [x] **Floating AI Interface**:
  - [x] Compact prompt input field with provider switcher & scrollable response card
  - [x] One-click Paste Clipboard, Explain Clipboard, and Copy Reply actions
  - [ ] Code block syntax highlighting

**Status: IN PROGRESS (BYOK + Ollama COMPLETE, WebView2 Session Companion Pending)**

---

## Phase 6 — Quick File Converter & Staging Shelf

- [x] **File Staging Shelf**:
  - [x] Drag-and-drop onto notch + file picker dialog staging file metadata & supported targets
  - [ ] Multi-file staging buffer
- [x] **Local Fast Conversions**:
  - [x] FFmpeg CLI runner for audio/video when FFmpeg is present on PATH (`FileConverterService`)
  - [x] Native local image conversion (PNG, JPG, BMP, GIF, TIFF) via WPF `BitmapEncoder`
- [x] **Hybrid Document Conversions**:
  - [x] Local Markdown / Text -> HTML and JSON pretty formatting (`FileConverterService`)
  - [ ] CloudConvert API integration for advanced document conversions (PDF to Word, Word to PDF)
- [ ] **Progress Indicators**:
  - [ ] Circular progress ring UI

**Status: IN PROGRESS (Local Image, Text & FFmpeg Runner COMPLETE, CloudConvert Pending)**

---

## Phase 7 — Gaming Mode & Hardware Performance Strip

- [ ] **Fullscreen Detection**:
  - [ ] Hook `GetForegroundWindow` and monitor active display bounds to detect DirectX/Vulkan games
  - [ ] Configurable rule: Auto-hide notch OR collapse into compact performance strip
- [ ] **Performance Monitor HUD**:
  - [ ] Real-time FPS counter using DXGI / PresentMon telemetry
  - [ ] CPU usage, GPU utilization, RAM consumption, and hardware temperatures (via PDH / LibreHardwareMonitor)

**Status: PENDING**

---

## Phase 8 — Local Wi-Fi Sharing, Settings & Release

- [ ] **Instant Phone Transfer**:
  - [ ] Embedded local HTTP server (`HttpListener`) serving staged files
  - [ ] Dynamic QR code generation for camera scanning on iOS and Android
- [ ] **Settings Dashboard**:
  - [ ] Modern WPF-UI settings window (widget ordering, shortcut remapping, display selector)
- [ ] **System Integration**:
  - [ ] Run on Windows Startup toggle (Windows Registry `CurrentVersion\Run`)
  - [ ] Multi-monitor support: Pin to primary display or follow active mouse display
- [ ] **Packaging & Distribution**:
  - [ ] Self-contained single-file publish profile with trim optimizations
  - [ ] MSIX / InnoSetup installer creation

**Status: PENDING**
