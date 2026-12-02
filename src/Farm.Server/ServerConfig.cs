using System.Globalization;
using System.Text;
using Farm.Sim.Time;

namespace Farm.Server;

/// <summary>Thrown for an unreadable or invalid <c>server.toml</c>; the message names the file line.</summary>
public sealed class ServerConfigException(string message) : Exception(message);

/// <summary>
/// ADR-002 <c>server.toml</c>: the operator-facing rules of a dedicated or hosted server. Flat <c>key = value</c> file
/// (strings, numbers, booleans, <c>#</c> comments); unknown keys are an error so typos never silently fall back to defaults.
/// <para>
/// <c>sleep_percentage</c> / <c>offline_*</c> become the Step 8 <see cref="TimeRules"/> (<see cref="ToTimeRules"/>); the rest maps
/// onto <see cref="ServerOptions"/> and the host loop.
/// </para>
/// </summary>
public sealed record ServerConfig
{
    public const string OfflinePaused = "paused", OfflineBillsAndProjects = "bills_and_projects", OfflineSlowContinuous = "slow_continuous";

    public int SleepPercentage { get; init; } = 50;
    public string OfflineSimMode { get; init; } = OfflineBillsAndProjects;
    public double OfflineSpeedMult { get; init; } = 0.25;
    public double OfflineMaxHours { get; init; } = 8;
    public int MaxPlayers { get; init; } = 4;
    public int TickRate { get; init; } = 20;
    public string? Password { get; init; }
    public string? SavePath { get; init; }

    // Operational extras (not in the ADR list, but a dedicated server needs them).
    public int Port { get; init; } = 7777;
    /// <summary>IPv4 address to bind; null = all interfaces (dual-stack).</summary>
    public string? Bind { get; init; }
    /// <summary>Autosave period in wall-clock minutes; 0 disables periodic autosave (shutdown save still happens).</summary>
    public double AutosaveMinutes { get; init; } = 5;
    /// <summary>How long a dropped player's character stays in the world before being parked at its saved state.</summary>
    public double DisconnectGraceSeconds { get; init; } = 30;

    public static ServerConfig Load(string path)
    {
        try { return Parse(File.ReadAllText(path)); }
        catch (IOException e) { throw new ServerConfigException($"Cannot read '{path}': {e.Message}"); }
    }

    public static ServerConfig Parse(string toml)
    {
        var c = new ServerConfig();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lineNo = 0;
        foreach (var raw in toml.Replace("\r\n", "\n").Split('\n'))
        {
            lineNo++;
            var line = StripComment(raw).Trim();
            if (line.Length == 0) continue;
            ServerConfigException Err(string m) => new($"server.toml line {lineNo}: {m}");
            if (line.StartsWith('[')) throw Err("tables are not supported; use flat 'key = value' lines.");
            var eq = line.IndexOf('=');
            if (eq <= 0) throw Err("expected 'key = value'.");
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (!seen.Add(key)) throw Err($"duplicate key '{key}'.");
            try
            {
                c = key switch
                {
                    "sleep_percentage" => c with { SleepPercentage = Int(val, 0, 100) },
                    "offline_sim_mode" => c with { OfflineSimMode = Mode(Str(val)) },
                    "offline_speed_mult" => c with { OfflineSpeedMult = Dbl(val, 0.0001, 100) },
                    "offline_max_hours" => c with { OfflineMaxHours = Dbl(val, 0, 24 * 30) },
                    "max_players" => c with { MaxPlayers = Int(val, 1, 4) },
                    "tick_rate" => c with { TickRate = Int(val, 10, 60) },
                    "password" => c with { Password = Str(val) is { Length: > 0 } p ? p : null },
                    "save_path" => c with { SavePath = Str(val) is { Length: > 0 } p ? p : null },
                    "port" => c with { Port = Int(val, 1, 65535) },
                    "bind" => c with { Bind = Str(val) is { Length: > 0 } b ? b : null },
                    "autosave_minutes" => c with { AutosaveMinutes = Dbl(val, 0, 24 * 60) },
                    "disconnect_grace_seconds" => c with { DisconnectGraceSeconds = Dbl(val, 0, 3600) },
                    _ => throw new FormatException($"unknown key '{key}'."),
                };
            }
            catch (FormatException e) { throw Err($"{key}: {e.Message}"); }
        }
        return c;
    }

    /// <summary>Maps the rules onto <see cref="ServerOptions"/>, preserving any caller-provided base (starting items, spawn, ...).</summary>
    public ServerOptions ApplyTo(ServerOptions? baseOptions = null) => (baseOptions ?? new ServerOptions()) with
    {
        MaxPlayers = MaxPlayers,
        Password = Password,
        DisconnectGraceSeconds = DisconnectGraceSeconds,
        Time = ToTimeRules((baseOptions ?? new ServerOptions()).Time),
    };

    /// <summary>Co-op sleep and offline-sim rules from this config (other <see cref="TimeRules"/> tuning is kept from <paramref name="baseRules"/>).</summary>
    public TimeRules ToTimeRules(TimeRules? baseRules = null)
    {
        TimeRules.TryParseMode(OfflineSimMode, out var mode); // validated at parse time
        return (baseRules ?? new TimeRules()) with { SleepPercentage = SleepPercentage, OfflineMode = mode, OfflineSpeedMult = OfflineSpeedMult, OfflineMaxHours = OfflineMaxHours };
    }

    private static string Mode(string s) =>
        s is OfflinePaused or OfflineBillsAndProjects or OfflineSlowContinuous
            ? s : throw new FormatException($"must be one of {OfflinePaused}, {OfflineBillsAndProjects}, {OfflineSlowContinuous}.");

    private static int Int(string v, int min, int max) =>
        int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n : throw new FormatException($"expected an integer {min}..{max}.");

    private static double Dbl(string v, double min, double max) =>
        double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max && double.IsFinite(n)
            ? n : throw new FormatException($"expected a number {min}..{max}.");

    /// <summary>A basic (double-quoted, with \\ \" \n \t escapes) or literal (single-quoted) TOML string.</summary>
    private static string Str(string v)
    {
        if (v.Length >= 2 && v[0] == '\'' && v[^1] == '\'') return v[1..^1];
        if (v.Length < 2 || v[0] != '"' || v[^1] != '"') throw new FormatException("expected a quoted string.");
        var sb = new StringBuilder();
        for (var i = 1; i < v.Length - 1; i++)
        {
            if (v[i] != '\\') { sb.Append(v[i]); continue; }
            if (++i >= v.Length - 1) throw new FormatException("dangling escape.");
            sb.Append(v[i] switch { '\\' => '\\', '"' => '"', 'n' => '\n', 't' => '\t', _ => throw new FormatException($"unsupported escape '\\{v[i]}'.") });
        }
        return sb.ToString();
    }

    /// <summary>Removes a trailing <c>#</c> comment, ignoring <c>#</c> inside quotes.</summary>
    private static string StripComment(string line)
    {
        char quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quote != '\0') { if (ch == '\\' && quote == '"') i++; else if (ch == quote) quote = '\0'; }
            else if (ch is '"' or '\'') quote = ch;
            else if (ch == '#') return line[..i];
        }
        return line;
    }
}
