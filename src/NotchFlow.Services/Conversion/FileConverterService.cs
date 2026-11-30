using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace NotchFlow.Services.Conversion;

/// <summary>
/// Real local file conversion engine:
/// - Images (.png, .jpg, .bmp, .gif, .tiff) converted natively via WPF BitmapEncoder.
/// - Text / Data (.md -> .html, .json -> pretty/minified .json, .txt -> .html).
/// - Audio / Video (.mp4, .mp3, .wav, .webm, .gif) transcoded via local ffmpeg when installed on PATH.
/// </summary>
public static class FileConverterService
{
    private static readonly string[] ImageExts = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tiff", ".tif", ".webp"];
    private static readonly string[] MediaExts = [".mp4", ".mov", ".mkv", ".webm", ".avi", ".mp3", ".wav", ".aac", ".flac", ".m4a", ".ogg"];
    private static readonly string[] DocExts   = [".md", ".markdown", ".json", ".txt"];

    public static IReadOnlyList<string> GetSupportedTargets(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            return [];

        var ext = Path.GetExtension(inputPath).ToLowerInvariant();
        if (ImageExts.Contains(ext))
        {
            return new[] { "PNG", "JPG", "BMP", "GIF", "TIFF" }
                .Where(t => !string.Equals("." + t, ext, StringComparison.OrdinalIgnoreCase) && !(ext == ".jpeg" && t == "JPG"))
                .ToList();
        }
        if (MediaExts.Contains(ext))
        {
            return new[] { "MP3", "WAV", "M4A", "MP4", "WEBM", "GIF" }
                .Where(t => !string.Equals("." + t, ext, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        if (DocExts.Contains(ext))
        {
            return ext switch
            {
                ".md" or ".markdown" => ["HTML", "TXT"],
                ".json" => ["TXT", "JSON (Pretty)"],
                ".txt" => ["HTML", "MD"],
                _ => []
            };
        }

        return [];
    }

    public static async Task<(bool success, string outputPath, string message)> ConvertAsync(
        string inputPath,
        string targetFormat,
        CancellationToken ct = default)
    {
        if (!File.Exists(inputPath))
            return (false, string.Empty, "Source file no longer exists.");

        var ext = Path.GetExtension(inputPath).ToLowerInvariant();
        var dir = Path.GetDirectoryName(inputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var stem = Path.GetFileNameWithoutExtension(inputPath);
        var cleanExt = targetFormat.StartsWith("JSON", StringComparison.OrdinalIgnoreCase)
            ? ".pretty.json"
            : "." + targetFormat.ToLowerInvariant();

        var outputPath = GetUniqueOutputPath(dir, stem, cleanExt);

        if (ImageExts.Contains(ext))
        {
            return await Task.Run(() => ConvertImage(inputPath, outputPath, targetFormat), ct);
        }

        if (DocExts.Contains(ext))
        {
            return await ConvertDocumentAsync(inputPath, outputPath, targetFormat, ct);
        }

        if (MediaExts.Contains(ext))
        {
            return await ConvertMediaWithFfmpegAsync(inputPath, outputPath, ct);
        }

        return (false, string.Empty, $"Unsupported input format: {ext}");
    }

    private static (bool success, string outputPath, string message) ConvertImage(
        string inputPath,
        string outputPath,
        string targetFormat)
    {
        try
        {
            using var inStream = File.OpenRead(inputPath);
            var decoder = BitmapDecoder.Create(inStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];

            BitmapEncoder encoder = targetFormat.ToUpperInvariant() switch
            {
                "PNG"  => new PngBitmapEncoder(),
                "JPG"  => new JpegBitmapEncoder { QualityLevel = 92 },
                "BMP"  => new BmpBitmapEncoder(),
                "GIF"  => new GifBitmapEncoder(),
                "TIFF" => new TiffBitmapEncoder(),
                _      => throw new NotSupportedException($"Unsupported target image format {targetFormat}")
            };

            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var outStream = File.Create(outputPath);
            encoder.Save(outStream);

            return (true, outputPath, $"Saved {Path.GetFileName(outputPath)}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Image error: {ex.Message}");
        }
    }

    private static async Task<(bool success, string outputPath, string message)> ConvertDocumentAsync(
        string inputPath,
        string outputPath,
        string targetFormat,
        CancellationToken ct)
    {
        try
        {
            var raw = await File.ReadAllTextAsync(inputPath, ct);
            string outputText;

            if (targetFormat.Equals("HTML", StringComparison.OrdinalIgnoreCase))
            {
                outputText = $$"""
                    <!DOCTYPE html>
                    <html><head><meta charset="utf-8"><title>{{WebUtility.HtmlEncode(Path.GetFileName(inputPath))}}</title>
                    <style>body{font-family:system-ui,sans-serif;max-width:740px;margin:40px auto;padding:0 20px;line-height:1.6;color:#111;}</style></head>
                    <body><pre style="white-space:pre-wrap;font-family:inherit;">{{WebUtility.HtmlEncode(raw)}}</pre></body></html>
                    """;
            }
            else if (targetFormat.StartsWith("JSON", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = JsonDocument.Parse(raw);
                outputText = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
            }
            else
            {
                outputText = raw;
            }

            await File.WriteAllTextAsync(outputPath, outputText, Encoding.UTF8, ct);
            return (true, outputPath, $"Saved {Path.GetFileName(outputPath)}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Document error: {ex.Message}");
        }
    }

    private static async Task<(bool success, string outputPath, string message)> ConvertMediaWithFfmpegAsync(
        string inputPath,
        string outputPath,
        CancellationToken ct)
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
            return (false, string.Empty, "FFmpeg not found on PATH. Install via: winget install Gyan.FFmpeg");

        try
        {
            var psi = new ProcessStartInfo(ffmpeg)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(inputPath);
            psi.ArgumentList.Add(outputPath);

            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, string.Empty, "Could not start FFmpeg.");

            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0)
            {
                var err = await proc.StandardError.ReadToEndAsync(ct);
                return (false, string.Empty, $"FFmpeg failed ({proc.ExitCode}): {err[..Math.Min(err.Length, 100)]}");
            }

            return (true, outputPath, $"Saved {Path.GetFileName(outputPath)}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Media error: {ex.Message}");
        }
    }

    private static string? FindFfmpeg()
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string GetUniqueOutputPath(string dir, string stem, string ext)
    {
        var candidate = Path.Combine(dir, $"{stem}_converted{ext}");
        int idx = 1;
        while (File.Exists(candidate))
            candidate = Path.Combine(dir, $"{stem}_converted_{idx++}{ext}");
        return candidate;
    }
}
