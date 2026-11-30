using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchFlow.Core.Pets;

namespace NotchFlow.App.Controls;

/// <summary>
/// Builds crisp, frozen 12x10 pixel-art sprites for the resting notch cat pet.
/// Rendered via BitmapScalingMode.NearestNeighbor so pixels stay razor sharp across DPI scales.
/// </summary>
public static class PixelCatSprites
{
    public const int SpriteWidth = 12;
    public const int SpriteHeight = 10;

    private static readonly BitmapSource SitIdle = BuildSprite(
    [
        "..##...##...",
        "..###.###...",
        "..#######...",
        "..#e###e#...",
        "..#######...",
        "...#####....",
        "..######..#.",
        "..######..#.",
        "..########..",
        "..##..###..."
    ]);

    private static readonly BitmapSource SitBlink = BuildSprite(
    [
        "..##...##...",
        "..###.###...",
        "..#######...",
        "..#######...",
        "..#######...",
        "...#####....",
        "..######..#.",
        "..######..#.",
        "..########..",
        "..##..###..."
    ]);

    private static readonly BitmapSource SitTailTwitch = BuildSprite(
    [
        "..##...##...",
        "..###.###...",
        "..#######...",
        "..#e###e#...",
        "..#######...",
        "...#####...#",
        "..######..#.",
        "..######.#..",
        "..#######...",
        "..##..###..."
    ]);

    private static readonly BitmapSource WalkA = BuildSprite(
    [
        "......##.##.",
        ".#....######",
        "#.....####e#",
        ".#...#######",
        "..#########.",
        "..########..",
        "..########..",
        "..##....##..",
        ".#.......##.",
        "#.........##"
    ]);

    private static readonly BitmapSource WalkB = BuildSprite(
    [
        "......##.##.",
        "......######",
        "##....####e#",
        "..#..#######",
        "..#########.",
        "..########..",
        "..########..",
        "...##..##...",
        "...##..##...",
        "...#....#..."
    ]);

    public static BitmapSource GetFrame(CatActivity activity, int walkFrame) => activity switch
    {
        CatActivity.Blinking   => SitBlink,
        CatActivity.TailTwitch => SitTailTwitch,
        CatActivity.Walking    => walkFrame == 0 ? WalkA : WalkB,
        _                      => SitIdle
    };

    private static BitmapSource BuildSprite(string[] rows)
    {
        if (rows.Length != SpriteHeight)
            throw new ArgumentException($"Expected {SpriteHeight} rows.");

        var pixels = new byte[SpriteWidth * SpriteHeight * 4];
        for (int y = 0; y < SpriteHeight; y++)
        {
            var row = rows[y];
            for (int x = 0; x < SpriteWidth; x++)
            {
                char ch = x < row.Length ? row[x] : '.';
                int offset = (y * SpriteWidth + x) * 4;

                if (ch == '#')
                {
                    // Crisp off-white BGRA
                    pixels[offset + 0] = 0xF5;
                    pixels[offset + 1] = 0xF4;
                    pixels[offset + 2] = 0xF4;
                    pixels[offset + 3] = 0xFF;
                }
                else if (ch == 'e')
                {
                    // Dark pixel eyes for contrast inside the white head
                    pixels[offset + 0] = 0x0C;
                    pixels[offset + 1] = 0x09;
                    pixels[offset + 2] = 0x09;
                    pixels[offset + 3] = 0xFF;
                }
            }
        }

        var bmp = BitmapSource.Create(
            SpriteWidth, SpriteHeight, 96, 96,
            PixelFormats.Bgra32, null, pixels, SpriteWidth * 4);
        bmp.Freeze();
        return bmp;
    }
}
