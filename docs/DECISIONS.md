# Architectural Decision Records (ADRs)

This document records the architectural and design decisions made for **NotchFlow**, including context, trade-offs, and rationale.

---

## ADR-001: UI Framework Selection — C# / .NET 9 with WPF & WPF-UI

### Context
To build a desktop Dynamic Island for Windows matching NotchPixel, the UI framework must support:
1. Low-level Win32 window style manipulation (`WS_EX_NOACTIVATE`, `WS_EX_TOOLWINDOW`, `WS_EX_LAYERED`).
2. Per-pixel Direct3D composition and custom transparent rendering without window border artifacts.
3. Minimal idle memory (~30 MB) and 0% idle CPU.
4. Fast UI prototyping and rich control ecosystem.

### Options Considered
- **WinUI 3 (Windows App SDK)**: Microsoft's newest platform. Excellent modern visuals, but non-activating floating overlays (`WS_EX_NOACTIVATE`) require fragile subclassing and have known transparency bugs with top-level popups.
- **WPF (.NET 9) with WPF-UI**: Battle-tested, first-class native P/Invoke interop, seamless non-activating layered windows, and modern Fluent 2 dark styling via `Wpf.Ui`.
- **C++ / Win32 Direct2D**: Maximum performance (~10 MB RAM), but extremely high development cost and slow UI velocity.
- **Tauri v2 / Electron**: Uses web technologies. High idle memory (60–150 MB RAM) and multiple background helper processes, conflicting with the lightweight philosophy.

### Decision
Use **C# / .NET 9 with WPF** and **Wpf.Ui**.

### Consequences
- Unlocks effortless Win32 window subclassing and absolute control over `WM_MOUSEACTIVATE`.
- Keeps idle memory under ~35 MB RAM.
- Provides immediate access to modern Windows 11 Fluent 2 controls, brushes, and icons.

---

## ADR-002: Non-Activating Window Strategy (Zero Focus Stealing)

### Context
When the user hovers over or clicks controls inside the notch (e.g. pausing music, clicking mute, or typing a quick prompt), the notch must not steal keyboard or window focus from the user's active game, IDE, or browser.

### Decision
1. Apply extended window styles upon `SourceInitialized`:
   - `WS_EX_NOACTIVATE` (`0x08000000`)
   - `WS_EX_TOPMOST` (`0x00000008`)
   - `WS_EX_TOOLWINDOW` (`0x00000080`)
2. Intercept `WM_MOUSEACTIVATE` (`0x0021`) inside the `HwndSourceHook` and return `MA_NOACTIVATE` (`0x0003`).
3. For text input fields (e.g., AI prompt), handle input via non-activating input methods or explicit temporary modal activation only when the user deliberately clicks into the input field.

### Consequences
- Prevents full-screen games from minimizing when mouse hovers near the top edge.
- Ensures ongoing typing in other applications is never interrupted.

---

## ADR-003: Headless Music Streaming vs Desktop App Automation

### Context
NotchPixel relies solely on Windows GSMTC. When the official Spotify desktop app is not running, clicking play in the notch causes errors or wakes up unintended media sessions. Furthermore, running the official Electron-based Spotify client consumes 200–300 MB of RAM.

### Decision
Implement direct headless music streaming:
1. **Spotify**: Authenticate with Spotify Web API via OAuth 2.0 PKCE to query playlists, search, and library. Stream audio data directly using a headless streaming pipeline (`librespot` / `NAudio`) into Windows Core Audio.
2. **YouTube Music**: Resolve audio streams via internal endpoints and stream directly into the local playback buffer.
3. **GSMTC Fallback**: When an external media player is already playing, seamlessly mirror its transport session so existing players remain supported.

### Consequences
- Instant playback directly from the notch without requiring Spotify or YouTube desktop apps open.
- Saves ~250 MB of system RAM.
- Users authenticate their accounts once; tokens are encrypted via Windows DPAPI.

---

## ADR-004: Hybrid AI Assistant Architecture (BYOK + Web Session Bridge)

### Context
Users desire an integrated AI Assistant inside the notch. Power users have API keys (OpenAI, Anthropic, Gemini, Ollama), while casual users have existing web subscriptions (ChatGPT Plus, Claude Pro) and do not want to purchase developer API tokens.

### Decision
Adopt a **Hybrid AI Architecture**:
1. **BYOK (Bring Your Own Key)**: Direct REST API clients with support for custom endpoints (Ollama, OpenRouter).
2. **Web Session Bridge**: An isolated WebView2 profile where users log in once to their web accounts, enabling quick-prompt access without API charges.

### Consequences
- Broadest accessibility: supports both technical developers and everyday subscribers.
- Secure token storage using DPAPI for keys and isolated cookie jars for web sessions.

---

## ADR-005: Hybrid File Conversion Pipeline (Local-First + Cloud API)

### Context
Users need rapid file format transformations (PDF <-> Word, MP3 <-> WebM, PNG <-> WebP) without opening complex software or third-party web uploaders.

### Decision
Use a **Hybrid Conversion Engine**:
1. **Local Offline Engine**:
   - Media: Bundled lightweight FFmpeg binary handles all audio and video transcoding locally with zero latency and 100% privacy.
   - Images: In-memory conversion via `SkiaSharp`.
2. **Cloud API Fallback**:
   - Complex document reconstruction (scanned PDF to editable Word document) uses an optional CloudConvert REST API connection.

### Consequences
- 90% of conversions occur instantaneously offline without cloud fees or privacy risks.
- Complex enterprise document transformations remain supported via optional cloud fallback.

---

## ADR-006: Modular Widget Architecture

### Context
The notch will host diverse functionalities (Media, AI, File Shelf, System Toggles, Clipboard, Hardware Stats). A monolithic implementation would create tight coupling and stability hazards.

### Decision
Define a clear `IWidgetPlugin` interface:
```csharp
public interface IWidgetPlugin : IDisposable
{
    string Id { get; }
    string DisplayName { get; }
    WidgetCategory Category { get; }
    FrameworkElement View { get; }
    Task InitializeAsync(IServiceProvider services);
    void OnExpanded();
    void OnCollapsed();
}
```
Communication between widgets and the main shell is governed by a decoupled weak-referenced `EventAggregator`.

### Consequences
- Widgets can be dynamically enabled, disabled, reordered, or developed independently.
- Collapsed widgets suspend resource utilization, ensuring zero idle overhead.

---

## ADR-007: Spotify OAuth PKCE Flow and DPAPI Token Storage

### Context
Direct Spotify integration requires user authentication without exposing a hardcoded client secret in a distributed desktop client. Storing tokens unencrypted in configuration files creates credential leak risks.

### Decision
1. **OAuth 2.0 PKCE**: Implement Authorization Code flow with Proof Key for Code Exchange (`PkceHelper` using SHA-256).
   - Generates an ephemeral cryptographic code verifier and challenge.
   - Spins up a temporary local `HttpListener` on `http://localhost:5001/callback` to capture the auth code automatically.
   - Requires zero client secret.
2. **Encrypted Persistence**: Encrypt access and refresh tokens using Windows DPAPI (`ProtectedData.Protect` with `DataProtectionScope.CurrentUser`) stored under `%APPDATA%\NotchFlow\tokens.dat`.
3. **Playback Architecture**: Use `SpotifyApiClient` for Web API interaction, and `SpotifyStreamingService` with `NAudio.Wave.WasapiOut` for direct local playback of preview streams and Spotify Connect device targeting.

### Consequences
- Eliminates reliance on the bulky official Spotify desktop client.
- Prevents token extraction across user profiles or machines.
- Authentication persists seamlessly across app restarts via automated token refresh.

---

## ADR-008: Account-Linked Recently Played & Queue Mirroring vs Text Search

### Context
Manual text search inside a compact notch HUD suffers from homonym ambiguity (multiple tracks with identical titles across different artists/versions), clutters the UI with text boxes and search buttons, and disconnects the user from their actual listening habits on Spotify.

### Decision
1. **Remove search input** from the expanded notch HUD.
2. **Account-Linked Queue & Recent History**:
   - Query `/v1/me/player/queue` to fetch the user's active Spotify queue.
   - If inactive, query `/v1/me/player/recently-played` to load their genuine listening history.
   - The most recently played track becomes the default resting state (`🎵 Track Title`).
3. **Queue Navigation**:
   - The `Next` (`⏭`) and `Previous` (`⏮`) buttons dispatch official Spotify player commands (`/v1/me/player/next`, `/v1/me/player/previous`) while stepping through the local queue.
   - A live "Up Next" preview displays upcoming queued tracks.
4. **Multi-Device State Sync**:
   - A lightweight 4-second polling timer queries `/v1/me/player/currently-playing` to mirror playback changes happening on the user's phone, desktop, or web player.

### Consequences
- Eliminates typing friction entirely: the user simply opens the notch and hits play.
- Displays the user's actual favorite music rather than generic search results.
- 100% faithful to the Spotify queue order.

---

## ADR-009: Serialized Audio Playback Pipeline & Native Vector Obsidian Design System

### Context
1. Concurrent async `PlayAsync` calls and an unguarded `PlaybackStopped` handler caused orphaned `NAudio` outputs, mismatched displayed titles vs. playing audio, and unstoppable playback when pressing Stop or Next.
2. Third-party `WPF-UI` buttons clipped rounded corner radii into sharp boxes and rendered default emojis awkwardly across dark surfaces.

### Decision
1. **Serialized Generation-Guarded Playback (`SpotifyStreamingService`)**:
   - Guard all transport transitions (`PlayAsync`, `PauseAsync`, `ResumeAsync`, `StopAsync`) with a `SemaphoreSlim` and monotonic `_playbackGeneration` counter + linked cancellation token.
   - Explicitly unsubscribe `PlaybackStopped` and set `_suppressStopAdvance = true` before stopping/disposing `WasapiPlayer` so Stop/Pause/Next NEVER triggers spurious auto-advance.
   - Only launch local `NAudio` playback (`WasapiPlayerBuilder`) when Spotify Connect (`PlayOnSpotifyAsync`) has no active device, preventing two conflicting audio streams.
   - Score fallback iTunes track candidates by cleaned title + artist similarity before streaming.
2. **Native Vector Obsidian Design System (`App.xaml` + `NotchWindow.xaml`)**:
   - Replace `ui:Button` boxes and Unicode emojis with custom WPF geometric `Path` icons, custom rounded pill & slider `ControlTemplate`s, top-lit hairline glass borders, pointer-tracking spotlight glow, and playback-synced animated equalizer bars.

### Consequences
- Track metadata and audio playback stay strictly synchronized, and Stop/Pause halt audio reliably.
- Eliminates all compiler warnings (`WasapiPlayerBuilder` replaces deprecated `WasapiOut`) and unifies the visual craft across all 4 notch tabs and `SettingsWindow`.

---

## ADR-010: Full-Track `0:00` Audio Resolution, Spotify Playlist `/items` Migration & Windows GSMTC Media-Aware Idle Transition

### Context
1. Fallback streaming via iTunes `previewUrl` only delivered 30-second chorus clips cut from the middle of songs, causing every direct-played or skipped track inside the notch to start in the middle and terminate after 30s.
2. Spotify Developer Mode apps receive `403 Forbidden` on `GET /v1/playlists/{id}/tracks` and `404` on `/v1/recommendations`, blocking dynamic context queue continuation.
3. Users needed NotchFlow to automatically mirror external Spotify Desktop and browser YouTube playback (with cover art, `"YouTube Playing"` label, and beat bars), while showing the idle Pixel Cat Pet only when nothing is playing after an `8s` grace delay with a subtle crossfade.

### Decision
1. **Full-Track `0:00` Resolution (`SpotifyStreamingService` & `Mp4DashAdtsConverter`)**:
   - Replace iTunes 30s chorus clips with duration-scored full-track audio resolution via `YoutubeExplode` (`GetVideosAsync` + `GetManifestAsync`), remuxing fragmented DASH MP4 (`ftypdash`/`moof`/`mdat`) streams into standard ADTS `.aac` via pure-managed `Mp4DashAdtsConverter` so Windows `MediaFoundationReader` decodes and seeks reliably from `TimeSpan.Zero`, caching up to 15 `.aac`/`.m4a` files in `%LOCALAPPDATA%\NotchFlow\audio_cache`.
   - `PreviousAsync()` follows Spotify semantics by seeking to `0:00` when `CurrentTime > 3s`.
2. **Spotify Dev-Mode Dynamic Queue (`SpotifyApiClient` & `SpotifyStreamingService`)**:
   - Migrate playlist queries to `GET /v1/playlists/{id}/items?limit=50` parsing `entry["item"] ?? entry["track"]`, extract `ContextUri` on `recently-played`, and dynamically append upcoming context playlist items and liked tracks when `QueueIndex` nears the end.
3. **Windows GSMTC Bridge (`SystemMediaBridge`) & Idle Grace Crossfade (`MediaViewModel`, `NotchWindow`)**:
   - Target `net9.0-windows10.0.19041.0` to subscribe to `GlobalSystemMediaTransportControlsSessionManager` events, extracting cover thumbnails, playback timelines, and classifying Spotify Desktop vs browser YouTube sessions while ignoring `NotchFlow` itself.
   - Maintain an `8s` `IdleReturnGraceDelay` timer (`DispatcherTimer`) in `MediaViewModel` so transient pauses/skips do not flicker back to the pixel cat; when idle grace expires or resumes, smoothly crossfade opacity, slide transform, and pill width (`216px` cat <-> `248px` media pill with animated beat bars), halting the cat frame timer whenever hidden.

### Consequences
- Direct playback inside NotchFlow starts cleanly at `0:00` for the full song duration without requiring the Spotify desktop app or browser open.
- External Spotify Desktop streams and YouTube browser videos appear seamlessly in both the collapsed pill and expanded player card (even before Spotify sign-in) and gracefully yield back to the idle Pixel Cat Pet `8s` after playback stops.

---

## ADR-011: Zero-Config Browser Spotify Login, Strict Artist-Verified Audio Resolution, Live UpNextQueue & Editorial Notch UI

### Context
1. Requiring users to manually open `developer.spotify.com/dashboard`, copy a Client ID, and configure Redirect URIs created unnecessary developer onboarding friction for everyday NotchFlow users.
2. YouTube fallback resolution previously scored title similarity without enforcing a hard artist check, causing different songs that merely shared a track name (or unrequested remixes/covers) to play.
3. The queue remained static (`15` initial items) whenever `GET /v1/me/player/queue` returned empty or tracks advanced locally/externally, and the UI suffered from nested card borders and boxed button chrome.

### Decision
1. **1-Click Browser OAuth PKCE (`SpotifyAuthService.DefaultClientId`, `SettingsWindow`)**:
   - Embed a default Client ID (`SpotifyAuthService.DefaultClientId`) so `Log in with Spotify` launches Spotify's browser login directly without requiring user configuration, tucking optional custom Client ID overrides inside a collapsed `Expander` in `SettingsWindow`.
   - Probed `Microsoft.Web.WebView2` on Windows 11 (`CreateCoreWebView2ControllerAsync` threw `COMException 0x80070578` under runtime `158.0.4370.45`), confirming browser-launched OAuth PKCE loopback (`http://127.0.0.1:5001/callback`) + native `NAudio` playback remains the reliable headless audio transport.
2. **Strict Artist & Version Verification (`SpotifyStreamingService`)**:
   - Require multi-artist token/channel verification (`HasArtistMatch`) before accepting any candidate (returning `-500` on wrong-artist matches even if title & duration match identically), enforce requested variant alignment (`slowed`, `sped up`, `remix`, `instrumental`, etc.), add `- Topic` second-pass search, and version audio cache entries as `*_v2.aac`.
3. **Live Shifting Queue (`MediaViewModel.UpNextQueue`, `SpotifyApiClient.GetAlbumTracksAsync`)**:
   - Separate pinned `CurrentTrack` from `UpNextQueue` (`Skip(QueueIndex + 1)`), trigger instant queue resync on GSMTC Spotify track changes + `2.5s` sync ticks, capture `ContextUri` on `/me/player/currently-playing`, and dynamically populate upcoming items from playlist (`/items`), album (`/albums/{id}`), artist search, liked tracks, and recently played when `/me/player/queue` is empty.
4. **Seamless Editorial Notch UI (`NotchWindow.xaml`, `App.xaml`)**:
   - Remove nested outer bento borders on `#040406 -> #000000` obsidian glass, center a minimalist monochrome icon dock header (`Dock` pattern), elevate artwork + clean typographic hierarchy + minimal white transport controls, and add an interactive `ElasticSlider`-inspired full-width seek scrubber displaying elapsed & remaining (`-m:ss`) timestamps.

### Consequences
- End users sign into Spotify in a normal browser page in one click without ever opening Spotify Developer Dashboard (within Spotify's OAuth app quota rules).
- Wrong-artist same-title tracks are strictly rejected, queued songs advance and refresh cleanly as tracks change, and the expanded HUD cleanly matches seamless hardware notch aesthetics.

---

## ADR-012: Smart Web Surfing Dock & Conditional GSMTC-Only Now Playing Architecture

### Context
1. Replicating Spotify inside the notch via OAuth PKCE Dev-Mode + unofficial third-party stream lookups caused quota limits, static queues, and mismatch risk, while adding complex account/auth surface area.
2. Users launch their actual music & video platforms from the notch (`YT Music`, `YouTube`, `Spotify`), preferring installed desktop apps when present or browser links otherwise, and want a clean Now Playing tab that appears ONLY while one of those 3 platforms is playing—without a Stop button.

### Decision
1. **Remove Standalone Streaming Subsystem**:
   - Deleted `SpotifyAuthService`, `SpotifyApiClient`, `SpotifyStreamingService`, `Mp4DashAdtsConverter`, `PkceHelper`, `OAuthCallbackListener`, `IDirectMusicService`, Spotify Settings onboarding, and `YoutubeExplode` dependency.
2. **Smart Web Surfing Launcher (`PlatformLauncherService`, `NotchWindow`)**:
   - Built a 3-card launcher (**YT Music**, **YouTube**, **Spotify**) plus inline persistent `+ Add a site` shortcuts (`web_shortcuts.json`), inspired by React Bits `BorderGlow` and `GlareHover` (asymmetric radial corner aura, specular hairline borders, diagonal hover sheen, and subtle vertical lift).
   - Automatically detects installed Windows apps (classic `Spotify.exe`, Store `SpotifyAB.SpotifyMusic`, `spotify:` protocol, YT Music desktop binaries, and Chromium/Edge Start Menu PWA shortcuts) and launches desktop app vs website cleanly.
3. **Conditional Stop-Free Now Playing HUD (`SystemMediaBridge`, `MediaViewModel`)**:
   - Extend `SystemMediaBridge.ClassifySession` to identify `Spotify`, `YouTubeMusic`, and `YouTube` while excluding unrelated apps (`OtherMedia`), smoothly interpolating elapsed progress only while actively playing (`0%` idle CPU).
   - Hide the Now Playing dock tab completely when quiet (defaulting to `WebSurfing`), reveal it only while one of the 3 target apps/sites is playing (plus the `8s` `IdleReturnGraceDelay`), keep resting Pixel Cat <-> Media Pill crossfade transitions intact, and show clean `Previous` · `Play / Pause` · `Next` controls without a Stop button.

### Consequences
- Eliminates OAuth setup, Dev-Mode 25-user limits, and wrong-song audio mismatches completely.
- Preserves seamless desktop + browser playback mirroring and interactive scrubber/transport controls with minimal footprint.
