using System.Reflection;

namespace Farm.Sim.Tests;

/// <summary>ADR-001: Farm.Sim, Farm.Protocol and Farm.Server must never depend on Godot.</summary>
public class ArchitectureTests
{
    [Theory]
    [InlineData(typeof(Farm.Sim.SimClock))]
    [InlineData(typeof(Farm.Protocol.Hello))]
    [InlineData(typeof(Farm.Server.EnetServerTransport))]
    public void Assembly_HasNoGodotReferences(Type marker)
    {
        var refs = marker.Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "");
        Assert.DoesNotContain(refs, n => n.StartsWith("Godot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SimSources_ContainNoGodotReferences()
    {
        var simDir = Path.Combine(TestPaths.RepoRoot, "src", "Farm.Sim");
        var offenders = Directory.EnumerateFiles(simDir, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".csproj"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("Godot", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public void TransportInterfaces_LiveInProtocol_NotServer()
    {
        Assert.Equal(typeof(Farm.Protocol.Hello).Assembly, typeof(Farm.Protocol.IServerTransport).Assembly);
        Assert.Equal(typeof(Farm.Protocol.Hello).Assembly, typeof(Farm.Protocol.IClientTransport).Assembly);
        Assert.Equal(typeof(Farm.Protocol.Hello).Assembly, typeof(Farm.Protocol.PeerId).Assembly);
    }

    [Fact]
    public void NetLayer_UsesNoGodotMultiplayerApi()
    {
        var banned = new[] { "MultiplayerAPI", "[Rpc", "MultiplayerPeer", "using Godot" };
        foreach (var proj in new[] { "Farm.Protocol", "Farm.Server", "Farm.Dedicated" })
        {
            var dir = Path.Combine(TestPaths.RepoRoot, "src", proj);
            var offenders = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                .Where(f => banned.Any(b => File.ReadAllText(f).Contains(b, StringComparison.Ordinal)))
                .ToArray();
            Assert.Empty(offenders);
        }
    }

    [Fact]
    public void Hello_RoundTripsThroughMessagePack()
    {
        var bytes = new Farm.Protocol.Hello { DisplayName = "tester", ContentHash = "abc" }.Serialize();
        var back = Farm.Protocol.Hello.Deserialize(bytes);
        Assert.Equal("tester", back.DisplayName);
        Assert.Equal(Farm.Protocol.ProtocolInfo.Version, back.ProtocolVersion);
    }
}
