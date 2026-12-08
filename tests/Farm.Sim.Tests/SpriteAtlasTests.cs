using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class SpriteAtlasTests : IDisposable
{
    private readonly string _tempDir = TestPaths.NewTempDir();

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private void WriteSprite(string relativePath, string content)
    {
        var fullPath = Path.Combine(_tempDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private static string MakeTwoAnim16x16Json(string anim0 = "stage0", string anim1 = "stage1") => $$"""
    {
      "id": "wheat",
      "width": 16,
      "height": 16,
      "outline": false,
      "palette": { "g": "#4a9e3b", "y": "#ffe08a" },
      "parts": { "a": ["gg", "gg"], "b": ["yy", "yy"] },
      "animations": {
        "{{anim0}}": [{ "ms": 160, "layers": [{ "part": "a", "x": 2, "y": 3 }] }],
        "{{anim1}}": [{ "ms": 160, "layers": [{ "part": "b", "x": 5, "y": 7 }] }]
      }
    }
    """;

    [Fact]
    public void Example_loads_animations_and_returns_expected_regions()
    {
        WriteSprite(Path.Combine("crop", "wheat.json"), MakeTwoAnim16x16Json());

        var atlas = SpriteAtlas.Load(_tempDir);

        Assert.Equal(512, atlas.Width);
        Assert.Equal(32, atlas.Height);
        Assert.Equal(new SpriteRegion(0, 0, 8, 8), atlas.Marker);
        Assert.True(atlas.Has("crop/wheat"));
        Assert.False(atlas.Has("item/absent"));
        Assert.Equal(new SpriteRegion(32, 0, 16, 16), atlas.Region("crop/wheat"));
        Assert.Equal(new SpriteRegion(32, 0, 16, 16), atlas.Region("crop/wheat", "stage0"));
        Assert.Equal(new SpriteRegion(64, 0, 16, 16), atlas.Region("crop/wheat", "stage1"));
        Assert.Equal(atlas.Marker, atlas.Region("item/absent"));
        Assert.Equal(atlas.Marker, atlas.Region("crop/wheat", "nonexistent"));
    }

    [Fact]
    public void Missing_dir_returns_marker_only_atlas()
    {
        var missing = Path.Combine(_tempDir, "does-not-exist");

        var atlas = SpriteAtlas.Load(missing);

        Assert.Equal(512, atlas.Width);
        Assert.Equal(32, atlas.Height);
        Assert.Equal(new SpriteRegion(0, 0, 8, 8), atlas.Marker);
        Assert.False(atlas.Has("x"));
        Assert.Equal(atlas.Marker, atlas.Region("x"));
    }

    [Fact]
    public void Region_pixels_match_recipe_and_marker_checkerboard_is_correct()
    {
        var json = MakeTwoAnim16x16Json();
        WriteSprite(Path.Combine("crop", "wheat.json"), json);

        var atlas = SpriteAtlas.Load(_tempDir);
        var parsed = SpriteRecipe.Parse(json);

        Assert.Equal(0xD1586AFFu, atlas.Pixels[0 * atlas.Width + 0]);
        Assert.Equal(0x211C2BFFu, atlas.Pixels[0 * atlas.Width + 2]);
        Assert.Equal(0x211C2BFFu, atlas.Pixels[2 * atlas.Width + 0]);
        Assert.Equal(0xD1586AFFu, atlas.Pixels[2 * atlas.Width + 2]);

        foreach (var (animName, image) in parsed)
        {
            var region = atlas.Region("crop/wheat", animName);
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    var expected = image.Pixels[y * image.Width + x];
                    var actual = atlas.Pixels[(region.Y + y) * atlas.Width + (region.X + x)];
                    Assert.Equal(expected, actual);
                }
            }
        }
    }

    [Fact]
    public void Twenty_entries_wraps_seventeenth_entry_to_second_row()
    {
        // 19 sprite keys (01..19), 1 animation each -> 1 marker + 19 animations = 20 entries.
        for (var i = 1; i <= 19; i++)
        {
            var json = """
            {"id":"s","width":4,"height":4,"outline":false,"palette":{"y":"#ffe08a"},
             "parts":{"p":["y"]},"animations":{"idle":[{"ms":100,"layers":[{"part":"p","x":0,"y":0}]}]}}
            """;
            WriteSprite($"s{i:D2}.json", json);
        }

        var atlas = SpriteAtlas.Load(_tempDir);

        Assert.Equal(64, atlas.Height);
        // Entry index 15 (16th entry, s15) is last cell of row 0.
        Assert.Equal(new SpriteRegion(15 * 32, 0, 4, 4), atlas.Region("s15"));
        // Entry index 16 (17th entry, s16) wraps to row 1 (Y == 32, X == 0).
        Assert.Equal(new SpriteRegion(0, 32, 4, 4), atlas.Region("s16"));
        // Entry index 19 (20th entry, s19) is at (3 * 32, 32).
        Assert.Equal(new SpriteRegion(3 * 32, 32, 4, 4), atlas.Region("s19"));
    }

    [Fact]
    public void Invalid_json_throws_format_exception_with_key()
    {
        WriteSprite(Path.Combine("broken", "bad.json"), "{");

        var ex = Assert.Throws<FormatException>(() => SpriteAtlas.Load(_tempDir));
        Assert.Contains("broken/bad", ex.Message);
    }
}
