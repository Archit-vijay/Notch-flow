namespace NotchFlow.Core.Pets;

public enum CatActivity
{
    Sitting,
    Blinking,
    TailTwitch,
    Walking
}

public enum CatDirection
{
    Right = 1,
    Left = -1
}

/// <summary>
/// Lightweight, UI-independent state machine for the resting notch pixel cat pet.
/// Designed for deterministic stepping cleanly inside fixed pill bounds with zero thread polling.
/// </summary>
public sealed class PixelCatEngine
{
    private readonly Func<double> _randomUnit;

    private double _stateTimer;
    private double _microAnimTimer;
    private double _walkTargetX;
    private double _walkFrameAccumulator;

    public double MinX { get; }
    public double MaxX { get; }
    public double WalkSpeedPxPerSec { get; }

    public double X { get; private set; }
    public CatDirection Facing { get; private set; } = CatDirection.Right;
    public CatActivity Activity { get; private set; } = CatActivity.Sitting;
    public int WalkFrame { get; private set; }

    public PixelCatEngine(
        double minX = 18.0,
        double maxX = 174.0,
        double walkSpeedPxPerSec = 26.0,
        Func<double>? randomUnit = null)
    {
        if (maxX <= minX)
            throw new ArgumentException("maxX must be greater than minX.");

        MinX = minX;
        MaxX = maxX;
        WalkSpeedPxPerSec = walkSpeedPxPerSec;
        _randomUnit = randomUnit ?? (() => Random.Shared.NextDouble());

        X = Math.Round((minX + maxX) / 2.0);
        ResetSitSchedule();
    }

    /// <summary>
    /// Advances the pet state machine by <paramref name="deltaSeconds"/>.
    /// </summary>
    public void Step(double deltaSeconds)
    {
        if (deltaSeconds <= 0) return;
        // Clamp large deltas (e.g. after resuming from expanded notch) to prevent teleporting
        var dt = Math.Min(deltaSeconds, 0.1);

        if (Activity == CatActivity.Walking)
        {
            StepWalking(dt);
            return;
        }

        StepIdle(dt);
    }

    private void StepIdle(double dt)
    {
        _stateTimer -= dt;

        if (Activity is CatActivity.Blinking or CatActivity.TailTwitch)
        {
            _microAnimTimer -= dt;
            if (_microAnimTimer <= 0)
                Activity = CatActivity.Sitting;
        }
        else if (_stateTimer > 0.6)
        {
            // Trigger occasional subtle blink or tail twitch while seated
            _microAnimTimer -= dt;
            if (_microAnimTimer <= 0)
            {
                if (NextUnit() < 0.65)
                {
                    Activity = CatActivity.Blinking;
                    _microAnimTimer = 0.18;
                }
                else
                {
                    Activity = CatActivity.TailTwitch;
                    _microAnimTimer = 0.42;
                }
            }
        }

        if (_stateTimer <= 0)
        {
            BeginWalk();
        }
    }

    private void BeginWalk()
    {
        var span = MaxX - MinX;
        var candidate = MinX + NextUnit() * span;

        // Pick a destination meaningfully away from current X so walks look purposeful
        if (Math.Abs(candidate - X) < Math.Min(28.0, span * 0.4))
        {
            candidate = X > (MinX + MaxX) / 2.0
                ? MinX + NextUnit() * (span * 0.35)
                : MaxX - NextUnit() * (span * 0.35);
        }

        _walkTargetX = Math.Clamp(candidate, MinX, MaxX);
        Facing = _walkTargetX >= X ? CatDirection.Right : CatDirection.Left;
        Activity = CatActivity.Walking;
        WalkFrame = 0;
        _walkFrameAccumulator = 0;
    }

    private void StepWalking(double dt)
    {
        var delta = _walkTargetX - X;
        var step = WalkSpeedPxPerSec * dt;

        if (Math.Abs(delta) <= step)
        {
            X = _walkTargetX;
            Activity = CatActivity.Sitting;
            ResetSitSchedule();
            return;
        }

        X = Math.Clamp(X + Math.Sign(delta) * step, MinX, MaxX);

        _walkFrameAccumulator += dt;
        if (_walkFrameAccumulator >= 0.18)
        {
            _walkFrameAccumulator -= 0.18;
            WalkFrame = WalkFrame == 0 ? 1 : 0;
        }
    }

    private void ResetSitSchedule()
    {
        _stateTimer = 2.8 + NextUnit() * 3.7;
        _microAnimTimer = 1.2 + NextUnit() * 1.8;
    }

    private double NextUnit() => Math.Clamp(_randomUnit(), 0.0, 0.999999);
}
