using Farm.Protocol;

namespace Farm.Sim.Tests;

/// <summary>Peers are untrusted: garbage on the wire must be rejected, never thrown to the server loop.</summary>
public class MalformedPacketTests
{
    [Fact]
    public void ValidHello_RoundTrips()
    {
        var bytes = new Hello { DisplayName = "ok", ContentHash = "abc" }.Serialize();
        Assert.True(Hello.TryDeserialize(bytes, out var h));
        Assert.Equal("ok", h!.DisplayName);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0xC1 })]                         // reserved/never-used msgpack code
    [InlineData(new byte[] { 0xDD, 0xFF, 0xFF, 0xFF, 0xFF })] // array32 claiming 4G elements, no body
    [InlineData(new byte[] { 0x93, 0x01 })]                   // truncated array
    [InlineData(new byte[] { 0xC0 })]                         // nil
    [InlineData(new byte[] { 0xA5, 0x61 })]                   // str5 truncated
    public void MalformedBytes_AreRejectedWithoutThrowing(byte[] data)
    {
        Assert.False(Hello.TryDeserialize(data, out var h));
        Assert.Null(h);
    }

    [Fact]
    public void CorruptedValidPacket_NeverThrows()
    {
        var good = new Hello { DisplayName = "corrupt me", ContentHash = "deadbeef" }.Serialize();
        var rng = new Random(1234);
        for (int i = 0; i < 2000; i++)
        {
            var bad = (byte[])good.Clone();
            bad[rng.Next(bad.Length)] = (byte)rng.Next(256);
            if (rng.Next(3) == 0) Array.Resize(ref bad, rng.Next(bad.Length));
            Hello.TryDeserialize(bad, out _); // must not throw
        }
    }

    [Fact]
    public void DeeplyNestedPayload_IsRejected()
    {
        var bytes = Enumerable.Repeat((byte)0x91, 10_000).Append((byte)0x01).ToArray(); // [[[[...1]]]]
        Assert.False(Hello.TryDeserialize(bytes, out _));
    }
}
