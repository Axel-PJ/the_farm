using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>
/// Client-side prediction for the local player (ADR-002). Mirrors the server's per-tick integration exactly
/// (one <see cref="MoveInput"/> per tick, normalised diagonals, fixed-point sub-tile units, <see cref="PlayerMovement.Step"/> collisions), keeps
/// unconfirmed inputs, and on every authoritative snapshot rewinds to the server position and replays them.
/// Any residual error is exposed as a decaying visual offset so corrections never pop.
/// </summary>
public sealed class MovementPredictor
{
    private readonly double _baseUnitsPerTick;
    private double _staticMultiplier = 1.0;
    private Func<int, int, double>? _speedMultiplierAtTile;
    private readonly Func<int, int, bool> _passable;
    private readonly List<(uint Seq, int Dx, int Dy, double FracX, double FracY)> _pending = [];
    private double _fracX, _fracY;
    private double _ackFracX, _ackFracY; // remainders right after the last input the server confirmed

    /// <param name="passable">Tile walkability by tile coordinates; <c>null</c> means everything is walkable.</param>
    /// <param name="speedMultiplierAtTile">Optional per-tile speed multiplier provider evaluated at each step (e.g. mastery + mount terrain speed).</param>
    public MovementPredictor(int tickRateHz, double maxSpeedTilesPerSecond = DefaultSpeedTilesPerSecond,
        Func<int, int, bool>? passable = null,
        Func<int, int, double>? speedMultiplierAtTile = null)
    {
        _passable = passable ?? ((_, _) => true);
        _speedMultiplierAtTile = speedMultiplierAtTile;
        _baseUnitsPerTick = maxSpeedTilesPerSecond * WorldConstants.SubTile / tickRateHz;
    }

    /// <summary>Updates the static walk speed multiplier (used when no per-tile provider is configured).</summary>
    public void SetSpeedMultiplier(double multiplier)
    {
        _staticMultiplier = multiplier > 0 ? multiplier : 1.0;
    }

    /// <summary>Sets or clears the per-tile speed multiplier provider evaluated during every step and reconcile replay.</summary>
    public void SetSpeedMultiplierProvider(Func<int, int, double>? provider) => _speedMultiplierAtTile = provider;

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
    /// <summary>True while movement prediction is suspended (e.g. riding a minecart).</summary>
    public bool Suspended { get; private set; }

    public double RenderX => X + OffsetX;
    public double RenderY => Y + OffsetY;

    public void Reset(int x, int y)
    {
        X = x; Y = y; _fracX = _fracY = _ackFracX = _ackFracY = 0; OffsetX = OffsetY = 0; _pending.Clear();
    }

    /// <summary>Suspends or resumes prediction (e.g. while aboard a minecart) without triggering a correction spike.</summary>
    public void SetSuspended(bool suspended, int serverX, int serverY)
    {
        if (suspended)
        {
            Suspended = true;
            Reset(serverX, serverY);
        }
        else if (Suspended)
        {
            Suspended = false;
            Reset(serverX, serverY);
        }
    }

    /// <summary>Applies the input locally. Call once per sent <see cref="MoveInput"/> with its seq.</summary>
    public void Apply(uint seq, int dirX, int dirY)
    {
        if (Suspended) return;
        dirX = Math.Clamp(dirX, -1, 1); dirY = Math.Clamp(dirY, -1, 1);
        Step(dirX, dirY);
        _pending.Add((seq, dirX, dirY, _fracX, _fracY));
        if (_pending.Count > 256) _pending.RemoveAt(0); // never grow without bound if the server goes silent
    }

    /// <summary>
    /// Reconciles with an authoritative state: <paramref name="lastProcessedSeq"/> is the last input the server
    /// applied at <paramref name="serverX"/>/<paramref name="serverY"/>.
    /// </summary>
    public void Reconcile(int serverX, int serverY, uint lastProcessedSeq)
    {
        if (Suspended)
        {
            Reset(serverX, serverY);
            return;
        }
        var beforeX = RenderX; var beforeY = RenderY;
        // The server carries its sub-unit remainders from tick to tick, so the replay must start from the same ones.
        var acked = _pending.FindLastIndex(p => p.Seq <= lastProcessedSeq);
        if (acked >= 0) (_ackFracX, _ackFracY) = (_pending[acked].FracX, _pending[acked].FracY);
        _pending.RemoveAll(p => p.Seq <= lastProcessedSeq);
        X = serverX; Y = serverY; _fracX = _ackFracX; _fracY = _ackFracY;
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
        var tileX = Math.Clamp(X / WorldConstants.SubTile, 0, WorldConstants.WorldSizeTiles - 1);
        var tileY = Math.Clamp(Y / WorldConstants.SubTile, 0, WorldConstants.WorldSizeTiles - 1);
        var mult = _speedMultiplierAtTile is not null ? _speedMultiplierAtTile(tileX, tileY) : _staticMultiplier;
        if (mult <= 0) mult = 1.0;
        var unitsPerTick = _baseUnitsPerTick * mult;
        var len = Math.Sqrt(dirX * dirX + dirY * dirY);
        _fracX += dirX / len * unitsPerTick;
        _fracY += dirY / len * unitsPerTick;
        var dx = (int)Math.Truncate(_fracX); var dy = (int)Math.Truncate(_fracY);
        _fracX -= dx; _fracY -= dy;
        (X, Y) = PlayerMovement.Step(X, Y, dx, dy, _passable);
    }
}
