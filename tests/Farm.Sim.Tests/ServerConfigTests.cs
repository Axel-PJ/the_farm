using Farm.Server;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class ServerConfigTests
{
    [Fact]
    public void Defaults_MatchAdr002()
    {
        var c = ServerConfig.Parse("");
        Assert.Equal(50, c.SleepPercentage);
        Assert.Equal("bills_and_projects", c.OfflineSimMode);
        Assert.Equal(0.25, c.OfflineSpeedMult);
        Assert.Equal(8, c.OfflineMaxHours);
        Assert.Equal(4, c.MaxPlayers);
        Assert.Equal(20, c.TickRate);
        Assert.Null(c.Password);
        Assert.Null(c.SavePath);
    }

    [Fact]
    public void Parse_ReadsEveryKey_WithCommentsAndQuotes()
    {
        var c = ServerConfig.Parse("""
            # my server
            sleep_percentage = 75   # most must sleep
            offline_sim_mode = "slow_continuous"
            offline_speed_mult = 0.5
            offline_max_hours = 12
            max_players = 3
            tick_rate = 30
            password = "p#ss \"w\"rd"
            save_path = 'C:\saves\farm'
            port = 9000
            bind = "127.0.0.1"
            autosave_minutes = 2.5
            disconnect_grace_seconds = 45
            """);
        Assert.Equal(75, c.SleepPercentage);
        Assert.Equal("slow_continuous", c.OfflineSimMode);
        Assert.Equal(0.5, c.OfflineSpeedMult);
        Assert.Equal(12, c.OfflineMaxHours);
        Assert.Equal(3, c.MaxPlayers);
        Assert.Equal(30, c.TickRate);
        Assert.Equal("p#ss \"w\"rd", c.Password);
        Assert.Equal(@"C:\saves\farm", c.SavePath);
        Assert.Equal(9000, c.Port);
        Assert.Equal("127.0.0.1", c.Bind);
        Assert.Equal(2.5, c.AutosaveMinutes);
        Assert.Equal(45, c.DisconnectGraceSeconds);
    }

    [Fact]
    public void Parse_EmptyPasswordAndSavePath_MeanUnset_AndCrlfIsFine()
    {
        var c = ServerConfig.Parse("password = \"\"\r\nsave_path = \"\"\r\n");
        Assert.Null(c.Password);
        Assert.Null(c.SavePath);
    }

    [Theory]
    [InlineData("max_players = 5", "line 1")]
    [InlineData("max_players = 0", "line 1")]
    [InlineData("tick_rate = 5", "line 1")]
    [InlineData("sleep_percentage = 101", "line 1")]
    [InlineData("offline_sim_mode = \"turbo\"", "one of")]
    [InlineData("offline_speed_mult = -1", "line 1")]
    [InlineData("max_playerz = 2", "unknown key")]
    [InlineData("max_players", "key = value")]
    [InlineData("password = hunter2", "quoted string")]
    [InlineData("[server]", "tables")]
    [InlineData("max_players = 2\nmax_players = 3", "duplicate")]
    public void Parse_RejectsInvalidInput_NamingTheProblem(string toml, string expected)
    {
        var e = Assert.Throws<ServerConfigException>(() => ServerConfig.Parse(toml));
        Assert.Contains(expected, e.Message);
    }

    [Fact]
    public void ApplyTo_KeepsCallerStartingItems_AndOverridesRules()
    {
        var baseOpt = new ServerOptions { StartingItems = [new ItemStack("wheat_seed", 3)], StartingTreasury = 9 };
        var o = ServerConfig.Parse("max_players = 2\npassword = \"x\"\ndisconnect_grace_seconds = 5").ApplyTo(baseOpt);
        Assert.Equal(2, o.MaxPlayers);
        Assert.Equal("x", o.Password);
        Assert.Equal(5, o.DisconnectGraceSeconds);
        Assert.Single(o.StartingItems);
        Assert.Equal(9, o.StartingTreasury);
    }

    [Fact]
    public void ApplyTo_WiresSleepAndOfflineRulesIntoStep8TimeRules()
    {
        var o = ServerConfig.Parse("sleep_percentage = 80\noffline_sim_mode = \"slow_continuous\"\noffline_speed_mult = 0.5\noffline_max_hours = 3").ApplyTo();
        Assert.Equal(80, o.Time.SleepPercentage);
        Assert.Equal(Farm.Sim.Time.OfflineSimMode.SlowContinuous, o.Time.OfflineMode);
        Assert.Equal(0.5, o.Time.OfflineSpeedMult);
        Assert.Equal(3, o.Time.OfflineMaxHours);
        Assert.Equal(400, o.Time.MaxTicksPerSlice); // untouched tuning survives
    }

    [Fact]
    public void ShippedExampleConfig_Parses()
    {
        var c = ServerConfig.Load(Path.Combine(TestPaths.RepoRoot, "server.example.toml"));
        Assert.Equal(7777, c.Port);
        Assert.Equal("saves/world", c.SavePath);
        Assert.Equal(4, c.MaxPlayers);
    }
}
