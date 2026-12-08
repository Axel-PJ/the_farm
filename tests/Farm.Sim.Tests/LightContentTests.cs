using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class LightContentTests
{
    private static Dictionary<string, string> RealSources()
    {
        var sources = new Dictionary<string, string>();
        foreach (var name in ContentLoader.KnownFiles)
        {
            var path = Path.Combine(TestPaths.ContentDir, name);
            if (File.Exists(path)) sources[name] = File.ReadAllText(path);
        }
        return sources;
    }

    private static Dictionary<string, string> WithLights(string json)
    {
        var s = RealSources();
        s[ContentLoader.LightsFile] = json;
        return s;
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));

    [Fact]
    public void ShippedLights_LoadsCaveLantern()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

        Assert.True(db.Lights.TryGetValue("cave_lantern", out var lantern));
        Assert.Equal("Cave Lantern", lantern.Name);
        Assert.Equal(6, lantern.Radius);
        Assert.Equal(12000, lantern.BurnTicks);
        Assert.Equal(0.25, lantern.TendThreshold);
        Assert.Equal(20, lantern.WorkUnits);
    }

    [Fact]
    public void MissingLightsFile_LoadsEmptyWithoutError()
    {
        var src = RealSources();
        src.Remove(ContentLoader.LightsFile);

        var db = ContentLoader.Load(src);

        Assert.Empty(db.Lights);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    public void RadiusOutOfRange_FailsValidation(int radius)
    {
        var ex = Fails(WithLights($$"""[{"id":"cave_lantern","name":"L","radius":{{radius}},"burn_ticks":12000,"tend_threshold":0.25,"work_units":20}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LightsFile && i.Path == "cave_lantern.radius");
    }

    [Fact]
    public void BurnTicksZero_FailsValidation()
    {
        var ex = Fails(WithLights("""[{"id":"cave_lantern","name":"L","radius":6,"burn_ticks":0,"tend_threshold":0.25,"work_units":20}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LightsFile && i.Path == "cave_lantern.burn_ticks");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void TendThresholdOutOfOpenInterval_FailsValidation(double threshold)
    {
        var ex = Fails(WithLights($$"""[{"id":"cave_lantern","name":"L","radius":6,"burn_ticks":12000,"tend_threshold":{{threshold.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"work_units":20}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LightsFile && i.Path == "cave_lantern.tend_threshold");
    }

    [Fact]
    public void WorkUnitsZero_FailsValidation()
    {
        var ex = Fails(WithLights("""[{"id":"cave_lantern","name":"L","radius":6,"burn_ticks":12000,"tend_threshold":0.25,"work_units":0}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LightsFile && i.Path == "cave_lantern.work_units");
    }

    [Fact]
    public void InvalidId_FailsValidation()
    {
        var ex = Fails(WithLights("""[{"id":"CaveLantern","name":"L","radius":6,"burn_ticks":12000,"tend_threshold":0.25,"work_units":20}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LightsFile && i.Message.Contains("snake_case"));
    }
}
