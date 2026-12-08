using Farm.Sim.WorldGen;

namespace Farm.Sim.Fishing;

/// <summary>
/// Mutable integer state for one step of the deterministic 20 Hz fishing gauge (ADR-009).
/// Shared verbatim between client local play (zero felt latency) and server replay validation.
/// </summary>
public struct FishingGaugeState
{
    public const int TrackMax = 1000;
    public const int ProgressMax = 1000;
    public const int InitialProgress = 300;
    public const int MaxSteps = 120; // 6 seconds at 20 Hz (normal game is 2..4 s = 40..80 steps)

    public int CursorPos;
    public int CursorVel;
    public int FishPos;
    public int FishVel;
    public int Progress;
    public int HalfWindow;
    public int Step;

    public static FishingGaugeState Create(ulong seed, int difficulty, int captureWindowBonus = 0)
    {
        var clampedDiff = Math.Clamp(difficulty, 1, 100);
        // Base half-window: 165 at difficulty 1, down to 75 at difficulty 100, plus mastery/rod bonus.
        var halfWindow = Math.Clamp(165 - (clampedDiff * 90 / 100) + Math.Max(0, captureWindowBonus), 60, 260);
        var startFish = 300 + (int)(SeedHash.Hash(seed, 0xF154UL, 0) % 401);
        return new FishingGaugeState
        {
            CursorPos = startFish,
            CursorVel = 0,
            FishPos = startFish,
            FishVel = 0,
            Progress = InitialProgress,
            HalfWindow = halfWindow,
            Step = 0,
        };
    }

    public readonly bool IsOverlapping => Math.Abs(CursorPos - FishPos) <= HalfWindow;
    public readonly bool Won => Progress >= ProgressMax;
    public readonly bool Lost => Progress <= 0;
    public readonly bool Finished => Won || Lost || Step >= MaxSteps;
}

public readonly record struct FishingGaugeResult(bool Success, int FinalProgress, int StepsUsed);

/// <summary>
/// Pure, deterministic integer-only fishing capture gauge at 20 Hz (ADR-009).
/// Given <c>(seed, difficulty, inputs)</c>, produces the exact same outcome on client and server.
/// </summary>
public static class FishingGauge
{
    /// <summary>Advances the gauge by one 20 Hz step using integer-only physics.</summary>
    public static void Advance(ref FishingGaugeState state, ulong seed, int difficulty, bool pressed)
    {
        if (state.Finished) return;

        var clampedDiff = Math.Clamp(difficulty, 1, 100);

        // Cursor physics (integers): press accelerates up (+18), release applies gravity (-14).
        state.CursorVel = Math.Clamp(state.CursorVel + (pressed ? 18 : -14), -65, 65);
        state.CursorPos += state.CursorVel;
        if (state.CursorPos < 0) { state.CursorPos = 0; state.CursorVel = 0; }
        else if (state.CursorPos > FishingGaugeState.TrackMax) { state.CursorPos = FishingGaugeState.TrackMax; state.CursorVel = 0; }

        // Fish motion: deterministic impulse from SeedHash every 4 steps (5 Hz), amplitude scaled by difficulty.
        if ((state.Step & 3) == 0)
        {
            var h = SeedHash.Hash(seed, 0xF154_A11CUL, (ulong)state.Step);
            var maxAccel = 8 + (clampedDiff * 24 / 100);
            var delta = (int)(h % (ulong)(maxAccel * 2 + 1)) - maxAccel;
            // Gentle pull toward center so fish stays playable.
            if (state.FishPos < 180) delta += 6;
            else if (state.FishPos > 820) delta -= 6;
            var maxSpeed = 12 + (clampedDiff * 38 / 100);
            state.FishVel = Math.Clamp(state.FishVel + delta, -maxSpeed, maxSpeed);
        }

        state.FishPos += state.FishVel;
        if (state.FishPos < 40) { state.FishPos = 40; state.FishVel = Math.Abs(state.FishVel); }
        else if (state.FishPos > FishingGaugeState.TrackMax - 40) { state.FishPos = FishingGaugeState.TrackMax - 40; state.FishVel = -Math.Abs(state.FishVel); }

        // Progress: +18 per overlapping step (~39 steps = ~2.0s from 300 to 1000), -11 when outside.
        if (state.IsOverlapping)
            state.Progress = Math.Min(FishingGaugeState.ProgressMax, state.Progress + 18);
        else
            state.Progress = Math.Max(0, state.Progress - 11);

        state.Step++;
    }

    /// <summary>
    /// Pure server/client evaluation: replays <paramref name="inputs"/> (one bool per 20 Hz step) from scratch.
    /// Returns success iff the capture bar reaches <see cref="FishingGaugeState.ProgressMax"/>.
    /// </summary>
    public static FishingGaugeResult Evaluate(ulong seed, int difficulty, ReadOnlySpan<bool> inputs, int captureWindowBonus = 0)
    {
        if (inputs.Length == 0 || inputs.Length > FishingGaugeState.MaxSteps)
            return new FishingGaugeResult(false, 0, inputs.Length);

        var state = FishingGaugeState.Create(seed, difficulty, captureWindowBonus);
        for (var i = 0; i < inputs.Length; i++)
        {
            Advance(ref state, seed, difficulty, inputs[i]);
            if (state.Won) return new FishingGaugeResult(true, state.Progress, state.Step);
            if (state.Lost) return new FishingGaugeResult(false, state.Progress, state.Step);
        }

        return new FishingGaugeResult(state.Won, state.Progress, state.Step);
    }

    /// <summary>
    /// Helper for tests and bots: generates a winning input sequence for the given parameters if achievable.
    /// </summary>
    public static bool[] GenerateOptimalInputs(ulong seed, int difficulty, int captureWindowBonus = 0)
    {
        var state = FishingGaugeState.Create(seed, difficulty, captureWindowBonus);
        var list = new List<bool>(FishingGaugeState.MaxSteps);
        while (!state.Finished)
        {
            var press = state.CursorPos + state.CursorVel < state.FishPos;
            list.Add(press);
            Advance(ref state, seed, difficulty, press);
        }
        return list.ToArray();
    }
}
