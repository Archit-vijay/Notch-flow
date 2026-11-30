using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchFlow.App.ViewModels;
using NotchFlow.Core.Models;
using NotchFlow.Services.Audio;
using NotchFlow.Services.Conversion;
using NotchFlow.Services.Media;

namespace NotchFlow.Tests;

public class WebSurfingAndMediaTests
{
    private static string CreateTestPngFile(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        var bmp = BitmapSource.Create(
            16, 16, 96, 96, PixelFormats.Bgra32, null,
            new byte[16 * 16 * 4], 16 * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    [Fact]
    public void PlatformLauncherService_ReturnsThreeCorePlatformsAndValidDestinations()
    {
        var svc = new PlatformLauncherService();
        var items = svc.GetBuiltInLaunchers();

        Assert.Equal(3, items.Count);
        Assert.Equal(["YT Music", "YouTube", "Spotify"], items.Select(i => i.Name).ToArray());

        foreach (var item in items)
        {
            Assert.NotNull(item.Platform);
            var (target, _) = PlatformLauncherService.ResolveLaunchDestination(item.Platform!.Value, item.Url);
            Assert.False(string.IsNullOrWhiteSpace(target));
        }
    }

    [Fact]
    public void PlatformLauncherService_NormalizeAndExtractDomain_HandlesBareAndFullUrls()
    {
        Assert.Equal("https://music.youtube.com", PlatformLauncherService.NormalizeWebUrl("music.youtube.com"));
        Assert.Equal("https://open.spotify.com", PlatformLauncherService.NormalizeWebUrl("https://open.spotify.com"));
        Assert.Equal("youtube.com", PlatformLauncherService.ExtractDomain("https://www.youtube.com/watch?v=dQw4w9WgXcQ"));
    }

    [Fact]
    public void SystemMediaBridge_ClassifySession_DetectsYtMusicYouTubeSpotifyAndExcludesOtherApps()
    {
        Assert.Equal(MediaSourceKind.Spotify,
            SystemMediaBridge.ClassifySession("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Careless Whisper", "George Michael", "Make It Big"));

        Assert.Equal(MediaSourceKind.Spotify,
            SystemMediaBridge.ClassifySession("chrome.exe", "Feeling Good", "Michael Bublé", "Spotify Web Player"));

        Assert.Equal(MediaSourceKind.YouTubeMusic,
            SystemMediaBridge.ClassifySession("com.github.th-ch.youtube-music", "NEON BLADE", "MoonDeity", "YouTube Music"));

        Assert.Equal(MediaSourceKind.YouTubeMusic,
            SystemMediaBridge.ClassifySession("msedge.exe", "Take A Slice", "Glass Animals", "YouTube Music"));

        Assert.Equal(MediaSourceKind.YouTube,
            SystemMediaBridge.ClassifySession("chrome.exe", "Lo-fi Beats", "ChilledCow", "YouTube"));

        Assert.Equal(MediaSourceKind.YouTube,
            SystemMediaBridge.ClassifySession("chrome.exe", "Some Browser Video", "Creator", ""));

        Assert.Equal(MediaSourceKind.OtherMedia,
            SystemMediaBridge.ClassifySession("chrome.exe", "Stream Title", "Streamer", "Twitch"));

        Assert.Equal(MediaSourceKind.OtherMedia,
            SystemMediaBridge.ClassifySession("vlc.exe", "movie.mkv", "VLC", "Local"));
    }

    [Fact]
    public void MediaViewModel_IsSupportedNowPlayingSource_StrictlyAllowsTargetPlatformsOnly()
    {
        Assert.True(MediaViewModel.IsSupportedNowPlayingSource(MediaSourceKind.YouTubeMusic));
        Assert.True(MediaViewModel.IsSupportedNowPlayingSource(MediaSourceKind.YouTube));
        Assert.True(MediaViewModel.IsSupportedNowPlayingSource(MediaSourceKind.Spotify));
        Assert.False(MediaViewModel.IsSupportedNowPlayingSource(MediaSourceKind.None));
        Assert.False(MediaViewModel.IsSupportedNowPlayingSource(MediaSourceKind.OtherMedia));
    }

    [Fact]
    public async Task FileConverter_ConvertsPngToJpgAndMarkdownToHtml()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "NotchFlowConv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var png = CreateTestPngFile(tempDir, "sample.png");
            var targets = FileConverterService.GetSupportedTargets(png);
            Assert.Contains("JPG", targets);
            Assert.DoesNotContain("PNG", targets);

            var (okImg, jpgOut, _) = await FileConverterService.ConvertAsync(png, "JPG");
            Assert.True(okImg);
            Assert.True(File.Exists(jpgOut));
            Assert.EndsWith(".jpg", jpgOut, StringComparison.OrdinalIgnoreCase);

            var md = Path.Combine(tempDir, "notes.md");
            await File.WriteAllTextAsync(md, "# Hello NotchFlow\nTest note");
            var (okDoc, htmlOut, _) = await FileConverterService.ConvertAsync(md, "HTML");
            Assert.True(okDoc);
            Assert.True(File.Exists(htmlOut));
            var htmlContent = await File.ReadAllTextAsync(htmlOut);
            Assert.Contains("Hello NotchFlow", htmlContent);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SystemAudioService_ReadsEndpointsWithoutThrowing()
    {
        using var audio = new SystemAudioService();
        var vol = audio.OutputVolumePercent;
        var muted = audio.IsMicMuted;
        Assert.InRange(vol, 0, 100);
        Assert.IsType<bool>(muted);
    }
}
