using NotchFlow.App.Controls;
using NotchFlow.Core.Pets;

namespace NotchFlow.Tests;

public class PixelCatEngineTests
{
    [Fact]
    public void Engine_StartsSittingCenteredWithinBounds()
    {
        var cat = new PixelCatEngine(minX: 18, maxX: 174);

        Assert.Equal(CatActivity.Sitting, cat.Activity);
        Assert.Equal(96, cat.X);
        Assert.InRange(cat.X, cat.MinX, cat.MaxX);
    }

    [Fact]
    public void Engine_WalksAroundInsideBoundsAndReturnsToSitting()
    {
        // Deterministic sequence drives transitions cleanly without timing flakiness
        double[] sequence = [0.1, 0.2, 0.9, 0.1, 0.05, 0.5];
        int cursor = 0;
        var cat = new PixelCatEngine(minX: 18, maxX: 174, walkSpeedPxPerSec: 40.0,
            randomUnit: () => sequence[cursor++ % sequence.Length]);

        bool sawWalk = false;
        bool sawSecondSit = false;
        double initialX = cat.X;

        for (int i = 0; i < 400; i++)
        {
            cat.Step(0.05);
            Assert.InRange(cat.X, cat.MinX, cat.MaxX);

            if (cat.Activity == CatActivity.Walking)
                sawWalk = true;
            else if (sawWalk && cat.Activity == CatActivity.Sitting)
            {
                sawSecondSit = true;
                break;
            }
        }

        Assert.True(sawWalk, "Cat should transition from idle sitting into walking.");
        Assert.True(sawSecondSit, "Cat should return to sitting after completing walk.");
        Assert.NotEqual(initialX, cat.X);
    }

    [Fact]
    public void Engine_TogglesWalkFramesAndUpdatesFacingDirection()
    {
        var catLeft = new PixelCatEngine(minX: 18, maxX: 174, walkSpeedPxPerSec: 30.0,
            randomUnit: () => 0.0); // target MinX (to the left of center)

        for (int i = 0; i < 80; i++)
            catLeft.Step(0.05);

        bool seenFrame0 = false;
        bool seenFrame1 = false;
        CatDirection? walkingFacing = null;

        for (int i = 0; i < 60 && catLeft.Activity == CatActivity.Walking; i++)
        {
            walkingFacing = catLeft.Facing;
            if (catLeft.WalkFrame == 0) seenFrame0 = true;
            if (catLeft.WalkFrame == 1) seenFrame1 = true;
            catLeft.Step(0.05);
        }

        Assert.Equal(CatDirection.Left, walkingFacing);
        Assert.True(seenFrame0 && seenFrame1, "Walking cat should alternate between WalkFrame 0 and 1.");
    }

    [Fact]
    public void Sprites_BuildExpectedPixelDimensions()
    {
        foreach (CatActivity activity in Enum.GetValues<CatActivity>())
        {
            var sprite = PixelCatSprites.GetFrame(activity, walkFrame: 0);
            Assert.Equal(PixelCatSprites.SpriteWidth, sprite.PixelWidth);
            Assert.Equal(PixelCatSprites.SpriteHeight, sprite.PixelHeight);
            Assert.True(sprite.IsFrozen);
        }
    }
}
