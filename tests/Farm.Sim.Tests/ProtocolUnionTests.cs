using System.Reflection;
using Farm.Protocol;
using MessagePack;
using Xunit;

namespace Farm.Sim.Tests;

/// <summary>Guards wire-ID collisions between parallel feature branches (e.g. tool intents vs construction intents).</summary>
public sealed class ProtocolUnionTests
{
    [Theory]
    [InlineData(typeof(NetMessage))]
    [InlineData(typeof(Intent))]
    public void UnionKeysAndTypes_AreUnique(Type baseType)
    {
        var attrs = baseType.GetCustomAttributes<UnionAttribute>().ToList();
        Assert.NotEmpty(attrs);
        Assert.Equal(attrs.Count, attrs.Select(a => a.Key).Distinct().Count());
        Assert.Equal(attrs.Count, attrs.Select(a => a.SubType).Distinct().Count());
    }

    [Fact]
    public void ConstructionIntents_DoNotReuseToolIntentKeys()
    {
        var keys = typeof(Intent).GetCustomAttributes<UnionAttribute>().ToDictionary(a => a.SubType.Name, a => a.Key);
        Assert.Equal(26, keys["GatherNodeIntent"]);
        Assert.Equal(27, keys["PlantSaplingIntent"]);
        foreach (var n in new[] { "PlaceSiteIntent", "StartSiteIntent", "SiteDeliverIntent", "SiteBuildIntent", "CancelSiteIntent", "RespawnIntent" })
            Assert.True(keys[n] >= 40, n);
        Assert.Equal(70, keys["PlaceLightIntent"]);
        Assert.Equal(71, keys["TendLightIntent"]);
        Assert.Equal(72, keys["CreateRouteIntent"]);
        Assert.Equal(73, keys["DeleteRouteIntent"]);
        Assert.Equal(74, keys["PinRouteIntent"]);
        Assert.Equal(75, keys["SendErrandIntent"]);
        Assert.Equal(76, keys["PlaceFarmObjectIntent"]);
        Assert.Equal(77, keys["RemoveFarmObjectIntent"]);
        Assert.Equal(78, keys["OpenShortcutIntent"]);
        Assert.Equal(79, keys["UseBombIntent"]);
        Assert.Equal(80, keys["PlaceMinecartIntent"]);
        Assert.Equal(81, keys["RemoveRailObjectIntent"]);
        Assert.Equal(82, keys["BoardCartIntent"]);
        Assert.Equal(83, keys["DismountCartIntent"]);
        Assert.Equal(84, keys["CallCartIntent"]);
    }
}
