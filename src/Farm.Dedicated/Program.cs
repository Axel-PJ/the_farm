using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Save;
using Farm.Sim.Time;

// Dedicated server host (ADR-001/002): plain .NET console, no Godot. Hosts Farm.Server over xENet.
// Usage: Farm.Dedicated [--config server.toml] [--content DIR] [overrides...] [--smoke]
//   overrides (win over server.toml): --port N --bind IPV4 --save DIR --password PW --max-players 1..4 --tick-rate HZ
//              --sleep-percentage 0-100 --offline-mode paused|bills_and_projects|slow_continuous
// Runtime admin commands on stdin: players | candidates | reassign <slot> <idhash|#n> [force] | save | status | stop
// SIGINT / SIGTERM (Ctrl+C, `systemctl stop`, `docker stop`) trigger a graceful shutdown with a final save.
if (args.Contains("--smoke")) { Console.WriteLine($"Farm.Dedicated (protocol v{ProtocolInfo.Version})\nsmoke: ok"); return 0; }

string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

ServerConfig config;
var configPath = Opt("--config") ?? (File.Exists("server.toml") ? "server.toml" : null);
try
{
    config = configPath is null ? new ServerConfig() : ServerConfig.Load(configPath);
    if (config.SavePath is { } sp && configPath is not null && !Path.IsPathRooted(sp))
        config = config with { SavePath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, sp)) };
    if (Opt("--port") is { } port) config = config with { Port = int.Parse(port) };
    if (Opt("--bind") is { } bind) config = config with { Bind = bind };
    if (Opt("--save") is { } save) config = config with { SavePath = save };
    if (Opt("--password") is { } pw) config = config with { Password = pw };
    if (Opt("--max-players") is { } mp) config = config with { MaxPlayers = int.Parse(mp) };
    if (Opt("--sleep-percentage") is { } sp2) config = config with { SleepPercentage = int.Parse(sp2) };
    if (Opt("--offline-mode") is { } om) config = config with { OfflineSimMode = om };
    if (Opt("--tick-rate") is { } tr) config = config with { TickRate = int.Parse(tr) };
    if (config.SleepPercentage is < 0 or > 100 || !TimeRules.TryParseMode(config.OfflineSimMode, out _))
        throw new ServerConfigException("sleep_percentage 0..100 and offline_sim_mode paused|bills_and_projects|slow_continuous are required.");
    if (config.Port is < 1 or > 65535 || config.MaxPlayers is < 1 or > 4 || config.TickRate is < 10 or > 60)
        throw new ServerConfigException("port 1..65535, max_players 1..4 and tick_rate 10..60 are required.");
}
catch (Exception e) when (e is ServerConfigException or FormatException or OverflowException)
{
    Console.Error.WriteLine($"config error: {e.Message}");
    return 2;
}

// Content: explicit dir, else ./content next to the binary or any parent (dev checkout).
var contentDir = Opt("--content") ?? FindContentDir();
var db = ContentLoader.LoadDirectory(contentDir);
Console.WriteLine($"content: {contentDir} (hash {db.Hash[..12]})");
Console.WriteLine(configPath is null ? "config: defaults (no server.toml)" : $"config: {configPath}");

ServerHost host;
try { host = ServerHost.Listen(db, config, log: Console.WriteLine); }
catch (Exception e) when (e is InvalidOperationException or SaveException) { Console.Error.WriteLine($"cannot start: {e.Message}"); return 1; }

using (host)
{
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; cts.Cancel(); });
    using var sighup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, ctx => { ctx.Cancel = true; cts.Cancel(); });

    // Admin console: a reader thread feeds a queue that the (single-threaded) server loop drains.
    var commands = new ConcurrentQueue<string>();
    new Thread(() =>
    {
        try { while (Console.ReadLine() is { } line) commands.Enqueue(line); } catch (IOException) { /* stdin closed */ }
    }) { IsBackground = true, Name = "admin-console" }.Start();

    Console.WriteLine($"Farm.Dedicated listening on UDP {config.Port} (protocol v{ProtocolInfo.Version}, {config.TickRate} Hz, max {config.MaxPlayers} players" +
        $"{(config.Password is null ? "" : ", password set")}, autosave {(config.AutosaveMinutes > 0 ? config.AutosaveMinutes + " min" : "off")})");

    var clock = Stopwatch.StartNew();
    var last = TimeSpan.Zero;
    while (!cts.IsCancellationRequested && !host.StopRequested)
    {
        var now = clock.Elapsed;
        host.Pump(now - last);
        last = now;
        while (commands.TryDequeue(out var line)) { var reply = host.Execute(line); if (reply.Length > 0) Console.WriteLine(reply); }
        Thread.Sleep(5);
    }
    Console.WriteLine("shutting down...");
} // Dispose: final save + close the listener
return 0;

static string FindContentDir()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "content", "items.json"))) return Path.Combine(d.FullName, "content");
    throw new DirectoryNotFoundException("content/ not found; pass --content DIR");
}
