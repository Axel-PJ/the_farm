using Farm.Sim.Fishing;

namespace Farm.Protocol.Client;

public enum FishingPhase
{
    Idle,
    WaitingForBite,
    Biting,
    WaitingToSend,
    Sent,
}

/// <summary>
/// Client-side controller for the deterministic 20 Hz fishing gauge (ADR-009).
/// Waits for the server's explicit <see cref="FishingStateMsg.Biting"/> signal rather than comparing against
/// <see cref="ServerClock"/> (which follows <c>GameServer.Tick</c>, not <c>World.Clock.TickCount</c>), starts the gauge
/// with a zeroed accumulator, delays <see cref="ReelFishIntent"/> by a small safety margin, and automatically retries
/// if the server rejects the reel as too early.
/// </summary>
public sealed class FishingController
{
    public const double StepSeconds = 1.0 / 20.0;
    public const int DefaultSendDelayTicks = 3;
    public const int DefaultRetryDelayTicks = 2;
    public const int MaxEarlyRetries = 10;

    private long _castTick = -1;
    private ulong _gaugeSeed;
    private FishingGaugeState _gauge;
    private readonly List<bool> _inputs = [];
    private double _accum;
    private double _waitElapsed;
    private double _sendDelay;
    private uint _pendingSeq;
    private int _retryCount;

    public FishingPhase Phase { get; private set; } = FishingPhase.Idle;
    public bool IsActive => Phase != FishingPhase.Idle;
    public FishingGaugeState Gauge => _gauge;
    public IReadOnlyList<bool> Inputs => _inputs;
    public double WaitElapsedSeconds => _waitElapsed;
    public int RetryCount => _retryCount;

    public double WaitRemainingSeconds(FishingStateMsg? state)
    {
        if (state is null || !state.Active || state.Biting) return 0;
        var expected = Math.Max(0, state.BiteTick - state.CastTick) * StepSeconds;
        return Math.Max(0, expected - _waitElapsed);
    }

    public void Reset()
    {
        Phase = FishingPhase.Idle;
        _castTick = -1;
        _gaugeSeed = 0;
        _gauge = default;
        _inputs.Clear();
        _accum = 0;
        _waitElapsed = 0;
        _sendDelay = 0;
        _pendingSeq = 0;
        _retryCount = 0;
    }

    /// <summary>
    /// Advances the local fishing state machine for one frame.
    /// Returns <c>true</c> when a new fishing session just started on this frame (so the HUD can open its panel).
    /// </summary>
    public bool Update(FishingStateMsg? state, double delta, bool held, Func<ReelFishIntent, uint> sendReel)
    {
        if (state is null || !state.Active)
        {
            if (Phase != FishingPhase.Idle) Reset();
            return false;
        }

        var dt = Math.Max(0, delta);
        var started = false;
        if (Phase == FishingPhase.Idle || _castTick != state.CastTick || _gaugeSeed != state.GaugeSeed)
        {
            Reset();
            _castTick = state.CastTick;
            _gaugeSeed = state.GaugeSeed;
            started = true;
            if (state.Biting)
            {
                StartBite(state);
                return started;
            }
            Phase = FishingPhase.WaitingForBite;
            return started;
        }

        switch (Phase)
        {
            case FishingPhase.WaitingForBite:
                if (state.Biting)
                {
                    StartBite(state);
                    return false;
                }
                _waitElapsed += dt;
                return false;

            case FishingPhase.Biting:
                _accum = Math.Min(_accum + dt, StepSeconds * 5);
                while (_accum >= StepSeconds && !_gauge.Finished)
                {
                    _accum -= StepSeconds;
                    _inputs.Add(held);
                    FishingGauge.Advance(ref _gauge, state.GaugeSeed, state.Difficulty, held);
                }
                if (_gauge.Finished)
                {
                    _sendDelay = DefaultSendDelayTicks * StepSeconds;
                    Phase = FishingPhase.WaitingToSend;
                }
                return false;

            case FishingPhase.WaitingToSend:
                _sendDelay -= dt;
                if (_sendDelay <= 0)
                {
                    _pendingSeq = sendReel(new ReelFishIntent { Inputs = _inputs.ToList() });
                    Phase = FishingPhase.Sent;
                }
                return false;

            case FishingPhase.Sent:
            default:
                return false;
        }
    }

    /// <summary>Observes server command acknowledgements to retry if <see cref="ReelFishIntent"/> arrived too early.</summary>
    public void OnAck(CommandAck ack)
    {
        if (Phase != FishingPhase.Sent || _pendingSeq == 0 || ack.ClientSeq != _pendingSeq)
            return;

        _pendingSeq = 0;
        if (ack.Status == CommandStatus.Rejected
            && !string.IsNullOrEmpty(ack.Error)
            && ack.Error.Contains("too early", StringComparison.OrdinalIgnoreCase)
            && _retryCount < MaxEarlyRetries)
        {
            _retryCount++;
            _sendDelay = DefaultRetryDelayTicks * StepSeconds;
            Phase = FishingPhase.WaitingToSend;
        }
    }

    private void StartBite(FishingStateMsg state)
    {
        _gauge = FishingGaugeState.Create(state.GaugeSeed, state.Difficulty, state.CaptureWindowBonus);
        _inputs.Clear();
        _accum = 0;
        _sendDelay = 0;
        _pendingSeq = 0;
        _retryCount = 0;
        Phase = FishingPhase.Biting;
    }
}
