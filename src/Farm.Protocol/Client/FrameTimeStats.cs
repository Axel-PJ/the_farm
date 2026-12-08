using System.Collections.Generic;
using System.Globalization;

namespace Farm.Protocol.Client;

/// <summary>Sliding-window frame-time stats for the debug mode. Godot-free.</summary>
public sealed class FrameTimeStats(int capacity = 120, double budgetMs = 17.0)
{
    private readonly Queue<double> _frames = new(capacity);

    public void Add(double seconds)
    {
        if (seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return;
        var ms = seconds * 1000.0;
        _frames.Enqueue(ms);
        if (_frames.Count > capacity) _frames.Dequeue();
    }

    public int Count => _frames.Count;

    public double AverageMs
    {
        get
        {
            if (_frames.Count == 0) return 0.0;
            double sum = 0.0;
            foreach (var ms in _frames) sum += ms;
            return sum / _frames.Count;
        }
    }

    public double MaxMs
    {
        get
        {
            if (_frames.Count == 0) return 0.0;
            double max = 0.0;
            foreach (var ms in _frames) max = Math.Max(max, ms);
            return max;
        }
    }

    public int OverBudget
    {
        get
        {
            int count = 0;
            foreach (var ms in _frames)
                if (ms > budgetMs) count++;
            return count;
        }
    }

    public string Text()
    {
        if (_frames.Count == 0) return "frame -";
        var avg = AverageMs;
        var max = MaxMs;
        var fps = 1000.0 / avg;
        return string.Format(CultureInfo.InvariantCulture,
            "frame {0:F1} ms (max {1:F1}) | {2:F0} fps | slow {3}/{4}",
            avg, max, fps, OverBudget, _frames.Count);
    }
}
