using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using NotchFlow.Core.Models;

namespace NotchFlow.Services.Media;

/// <summary>
/// Resolves Web Surfing targets (YT Music, YouTube, Spotify) with smart desktop-app detection:
/// launches the locally installed Windows desktop app / PWA if present, otherwise opens the web URL.
/// Also persists optional user-pinned websites cleanly in AppData.
/// </summary>
public sealed class PlatformLauncherService
{
    private static readonly string ShortcutsPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "NotchFlow", "web_shortcuts.json");

    public IReadOnlyList<WebLauncherItem> GetBuiltInLaunchers()
    {
        return
        [
            new WebLauncherItem
            {
                Id = "ytmusic",
                Platform = PlatformTarget.YouTubeMusic,
                Name = "YT Music",
                Url = "https://music.youtube.com",
                DomainLabel = "music.youtube.com",
                AccentHex = "#FF2D55",
                IsDesktopAppInstalled = ResolveInstalledTarget(PlatformTarget.YouTubeMusic) is not null
            },
            new WebLauncherItem
            {
                Id = "youtube",
                Platform = PlatformTarget.YouTube,
                Name = "YouTube",
                Url = "https://www.youtube.com",
                DomainLabel = "youtube.com",
                AccentHex = "#FF453A",
                IsDesktopAppInstalled = ResolveInstalledTarget(PlatformTarget.YouTube) is not null
            },
            new WebLauncherItem
            {
                Id = "spotify",
                Platform = PlatformTarget.Spotify,
                Name = "Spotify",
                Url = "https://open.spotify.com",
                DomainLabel = "open.spotify.com",
                AccentHex = "#1DB954",
                IsDesktopAppInstalled = ResolveInstalledTarget(PlatformTarget.Spotify) is not null
            }
        ];
    }

    public void Launch(WebLauncherItem item)
    {
        if (item.Platform is { } platform)
        {
            var resolved = ResolveLaunchDestination(platform, item.Url);
            StartProcess(resolved.target, resolved.arguments);
            return;
        }

        if (!string.IsNullOrWhiteSpace(item.Url))
            StartProcess(NormalizeWebUrl(item.Url), null);
    }

    public static (string target, string? arguments) ResolveLaunchDestination(PlatformTarget platform, string fallbackUrl)
    {
        var installed = ResolveInstalledTarget(platform);
        if (installed is { } app)
            return app;

        return (NormalizeWebUrl(fallbackUrl), null);
    }

    /// <summary>
    /// Detects if a native Windows desktop app, Store AppX package, protocol handler,
    /// or Chromium/Edge installed PWA shortcut exists for the specified platform.
    /// </summary>
    internal static (string target, string? arguments)? ResolveInstalledTarget(PlatformTarget platform)
    {
        return platform switch
        {
            PlatformTarget.Spotify      => DetectSpotifyDesktop(),
            PlatformTarget.YouTubeMusic => DetectYouTubeMusicApp(),
            PlatformTarget.YouTube      => DetectYouTubeApp(),
            _ => null
        };
    }

    private static (string target, string? arguments)? DetectSpotifyDesktop()
    {
        try
        {
            var classicExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Spotify", "Spotify.exe");
            if (File.Exists(classicExe))
                return (classicExe, null);

            using var key = Registry.ClassesRoot.OpenSubKey("spotify");
            if (key is not null)
                return ("spotify:", null);

            var localPkgs = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages");
            if (Directory.Exists(localPkgs))
            {
                var storePkg = Directory.EnumerateDirectories(localPkgs, "SpotifyAB.SpotifyMusic*").FirstOrDefault();
                if (!string.IsNullOrEmpty(storePkg))
                {
                    var pkgName = Path.GetFileName(storePkg);
                    return ("explorer.exe", $@"shell:AppsFolder\{pkgName}!Spotify");
                }
            }
        }
        catch { }

        return null;
    }

    private static (string target, string? arguments)? DetectYouTubeMusicApp()
    {
        try
        {
            var localPrograms = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] knownExes =
            [
                Path.Combine(localPrograms, "Programs", "youtube-music", "YouTube Music.exe"),
                Path.Combine(localPrograms, "Programs", "ytmdesktop", "YouTube Music Desktop App.exe"),
                Path.Combine(localPrograms, "YouTubeMusicDesktopApp", "YouTube Music Desktop App.exe")
            ];
            foreach (var exe in knownExes)
            {
                if (File.Exists(exe)) return (exe, null);
            }

            if (FindStartMenuShortcut(name => name.Contains("YouTube Music", StringComparison.OrdinalIgnoreCase)) is { } lnk)
                return (lnk, null);
        }
        catch { }

        return null;
    }

    private static (string target, string? arguments)? DetectYouTubeApp()
    {
        try
        {
            if (FindStartMenuShortcut(name =>
                name.Contains("YouTube", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("Music", StringComparison.OrdinalIgnoreCase)) is { } lnk)
            {
                return (lnk, null);
            }
        }
        catch { }

        return null;
    }

    private static string? FindStartMenuShortcut(Func<string, bool> predicate)
    {
        string[] roots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs")
        ];

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
            {
                var stem = Path.GetFileNameWithoutExtension(file);
                if (predicate(stem))
                    return file;
            }
        }
        return null;
    }

    public IReadOnlyList<WebLauncherItem> LoadCustomSites()
    {
        try
        {
            if (!File.Exists(ShortcutsPath)) return [];
            var raw = File.ReadAllText(ShortcutsPath);
            var list = JsonSerializer.Deserialize<List<CustomSiteDto>>(raw);
            if (list is null) return [];

            return list
                .Where(s => !string.IsNullOrWhiteSpace(s.Name) && !string.IsNullOrWhiteSpace(s.Url))
                .Select(s =>
                {
                    var norm = NormalizeWebUrl(s.Url);
                    return new WebLauncherItem
                    {
                        Id = s.Id ?? Guid.NewGuid().ToString("N")[..8],
                        Name = s.Name.Trim(),
                        Url = norm,
                        DomainLabel = ExtractDomain(norm),
                        AccentHex = "#60A5FA",
                        IsCustom = true
                    };
                })
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public void SaveCustomSites(IEnumerable<WebLauncherItem> customSites)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutsPath)!);
            var dtos = customSites
                .Where(s => s.IsCustom)
                .Select(s => new CustomSiteDto(s.Id, s.Name, s.Url))
                .ToList();
            File.WriteAllText(ShortcutsPath, JsonSerializer.Serialize(dtos));
        }
        catch { }
    }

    public static string NormalizeWebUrl(string url)
    {
        var trimmed = url.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }
        return trimmed;
    }

    public static string ExtractDomain(string url)
    {
        try
        {
            var host = new Uri(NormalizeWebUrl(url)).Host;
            return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        }
        catch
        {
            return url;
        }
    }

    private static void StartProcess(string target, string? arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(target) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(arguments))
                psi.Arguments = arguments;
            Process.Start(psi);
        }
        catch { }
    }

    private sealed record CustomSiteDto(string? Id, string Name, string Url);
}
