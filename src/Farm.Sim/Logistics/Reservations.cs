namespace Farm.Sim.Logistics;

/// <summary>
/// Claim table (ADR-004 step 3). Every claim belongs to a job (<see cref="JobState.Claims"/>), so the table can always be
/// rebuilt from worker state (load path) and released safely when a job ends or is interrupted.
/// </summary>
public sealed class Reservations
{
    private readonly Dictionary<string, int> _held = [];

    public int Get(string key) => _held.GetValueOrDefault(key);

    /// <summary>
    /// A table rebuilt from the jobs persisted on the world's workers. For commands outside the engine: it is correct even
    /// right after a load, before the engine's first tick has rebuilt its own table.
    /// </summary>
    public static Reservations FromWorld(World world)
    {
        var table = new Reservations();
        table.Rebuild(Workers.All(world).Select(e => Workers.GetState(e).Job).OfType<JobState>());
        return table;
    }

    /// <summary>Claims every entry atomically against its capacity; false (and nothing changed) if any would exceed it.</summary>
    public bool TryClaim(JobState job, IReadOnlyList<(string Key, int N, int Cap)> wants)
    {
        foreach (var (key, n, cap) in wants)
            if (Get(key) + n > cap) return false;
        foreach (var (key, n, _) in wants)
        {
            _held[key] = Get(key) + n;
            job.Claims.Add(new Claim { Key = key, N = n });
        }
        return true;
    }

    /// <summary>Releases every claim a job holds. Idempotent.</summary>
    public void Release(JobState job)
    {
        foreach (var c in job.Claims)
        {
            var left = Get(c.Key) - c.N;
            if (left > 0) _held[c.Key] = left; else _held.Remove(c.Key);
        }
        job.Claims.Clear();
    }

    public void Rebuild(IEnumerable<JobState> jobs)
    {
        _held.Clear();
        foreach (var j in jobs)
            foreach (var c in j.Claims) _held[c.Key] = Get(c.Key) + c.N;
    }

    public int Count => _held.Count;
    public IReadOnlyDictionary<string, int> Held => _held;
}
