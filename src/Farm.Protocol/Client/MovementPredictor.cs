using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>
/// Client-side prediction for the local player (ADR-002). Mirrors the server's per-tick integration exactly
/// (one <see cref="MoveInput"/> per tick, normalised diagonals, fixed-point sub-tile units, world clamp), keeps
/// unconfirmed inputs, and on every authoritative snapshot rewinds to the server position and replays them.
/// Any residual error is exposed as a decaying visual offset so corrections never pop.
/// </summary>
public sealed class MovementPredictor
{
    private readonly double _unitsPerTick;
    private readonly List<(uint Seq, int Dx, int Dy)> _pending = [];
    private double _fracX, _fracY;

    public MovementPredictor(int tickRateHz, double maxSpeedTilesPerSecond = DefaultSpeedTilesPerSecond)
    {
        _unitsPerTick = maxSpeedTilesPerSecond * WorldConstants.SubTile / tickRateHz;
    }

    /// <summary>Matches <c>ServerOptions.MaxSpeedTilesPerSecond</c>'s default; the server stays authoritative either way.</summary>
    public const double DefaultSpeedTilesPerSecond = 5.0;

    /// <summary>Predicted position, sub-tile units.</summary>
    public int X { get; private set; }
    public int Y { get; private set; }
    /// <summary>Visual correction (sub-tile units) added to the predicted position when rendering; decays toward 0.</summary>
    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }
    public int PendingCount => _pending.Count;
    /// <summary>Largest reconcile error seen (sub-tile units); diagnostics/tests.</summary>
    public double MaxCorrection { get; private set; }

    public double RenderX => X + OffsetX;
    public double RenderY => Y + OffsetY;

    public void Reset(int x, int y)
    {
        X = x; Y = y; _fracX = _fracY = 0; OffsetX = OffsetY = 0; _pending.Clear();
    }

    /// <summary>Applies the input locally. Call once per sent <see cref="MoveInput"/> with its seq.</summary>
    public void Apply(uint seq, int dirX, int dirY)
    {
        dirX = Math.Clamp(dirX, -1, 1); dirY = Math.Clamp(dirY, -1, 1);
        _pending.Add((seq, dirX, dirY));
        if (_pending.Count > 256) _pending.RemoveAt(0); // never grow without bound if the server goes silent
        Step(dirX, dirY);
    }

    /// <summary>
    /// Reconciles with an authoritative state: <paramref name="lastProcessedSeq"/> is the last input the server
    /// applied at <paramref name="serverX"/>/<paramref name="serverY"/>.
    /// </summary>
    public void Reconcile(int serverX, int serverY, uint lastProcessedSeq)
    {
        var beforeX = RenderX; var beforeY = RenderY;
        _pending.RemoveAll(p => p.Seq <= lastProcessedSeq);
        X = serverX; Y = serverY; _fracX = _fracY = 0;
        foreach (var p in _pending) Step(p.Dx, p.Dy);
        // Keep what's on screen continuous: fold the jump into the offset, then let it decay.
        OffsetX = beforeX - X; OffsetY = beforeY - Y;
        var err = Math.Sqrt(OffsetX * OffsetX + OffsetY * OffsetY);
        if (err > MaxCorrection) MaxCorrection = err;
        if (err > TeleportThreshold) { OffsetX = OffsetY = 0; } // large error (teleport/respawn): snap
    }

    /// <summary>Errors beyond this (2 tiles) snap instead of smoothing.</summary>
    public static readonly double TeleportThreshold = 2.0 * WorldConstants.SubTile;

    /// <summary>Decays the visual offset by <paramref name="dt"/> seconds (exponential, ~100 ms time constant).</summary>
    public void Decay(double dt)
    {
        var k = Math.Exp(-dt / 0.1);
        OffsetX *= k; OffsetY *= k;
        if (Math.Abs(OffsetX) < 0.01) OffsetX = 0;
        if (Math.Abs(OffsetY) < 0.01) OffsetY = 0;
    }

    private void Step(int dirX, int dirY)
    {
        if (dirX == 0 && dirY == 0) return;
        var len = Math.Sqrt(dirX * dirX + dirY * dirY);
        _fracX += dirX / len * _unitsPerTick;
        _fracY += dirY / len * _unitsPerTick;
        var dx = (int)Math.Truncate(_fracX); var dy = (int)Math.Truncate(_fracY);
        _fracX -= dx; _fracY -= dy;
        X = Math.Clamp(X + dx, 0, WorldConstants.WorldSizeSubTiles - 1);
        Y = Math.Clamp(Y + dy, 0, WorldConstants.WorldSizeSubTiles - 1);
    }
}
