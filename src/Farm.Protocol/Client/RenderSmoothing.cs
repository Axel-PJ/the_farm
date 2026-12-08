namespace Farm.Protocol.Client;

/// <summary>
/// Pure client-side rendering helpers for 60 FPS fluidity: camera damping toward the local player and
/// interpolation between two prediction ticks. No sim state, no I/O — safe to unit test in isolation.
/// </summary>
public static class RenderSmoothing
{
    /// <summary>
    /// Damps <paramref name="current"/> toward <paramref name="target"/>. Distance strictly greater than
    /// <paramref name="snapDistance"/> snaps to <paramref name="target"/>; <paramref name="dt"/> &lt;= 0 keeps
    /// <paramref name="current"/>. Otherwise uses an exponential approach with coefficient
    /// <c>f = 1 - Math.Exp(-rate * dt)</c>.
    /// </summary>
    public static (double X, double Y) Damp((double X, double Y) current, (double X, double Y) target,
        double dt, double rate = 12, double snapDistance = 64)
    {
        double dx = target.X - current.X, dy = target.Y - current.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance > snapDistance) return target;
        if (dt <= 0) return current;
        double f = 1.0 - Math.Exp(-rate * dt);
        return (current.X + dx * f, current.Y + dy * f);
    }

    /// <summary>
    /// Interpolates the local player between two prediction ticks. <paramref name="alpha"/> is clamped to
    /// 0..1. A jump larger than <paramref name="maxStep"/> between <paramref name="previous"/> and
    /// <paramref name="current"/> means the correction is implausible, so <paramref name="render"/> is returned unchanged.
    /// </summary>
    public static double BetweenTicks(double render, int previous, int current, double alpha, int maxStep = 16)
    {
        alpha = Math.Clamp(alpha, 0.0, 1.0);
        if (Math.Abs(current - previous) > maxStep) return render;
        return render - (current - previous) * (1.0 - alpha);
    }
}
