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
    public void Hello_RoundTripsThroughMessagePack()
    {
        var bytes = new Farm.Protocol.Hello { DisplayName = "tester", ContentHash = "abc" }.Serialize();
        var back = Farm.Protocol.Hello.Deserialize(bytes);
        Assert.Equal("tester", back.DisplayName);
        Assert.Equal(Farm.Protocol.ProtocolInfo.Version, back.ProtocolVersion);
    }
}
