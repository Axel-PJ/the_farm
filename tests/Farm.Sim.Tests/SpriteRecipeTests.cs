using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class SpriteRecipeTests
{
    private const string ExampleJson = """
    {"id":"x","width":4,"height":4,"outline":true,"palette":{"i":"#211c2b","y":"#ffe08a"},
     "parts":{"p":["yy","yy"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":1,"y":1}]}]}}
    """;

    private const string OutlineFalseJson = """
    {"id":"x","width":4,"height":4,"outline":false,"palette":{"i":"#211c2b","y":"#ffe08a"},
     "parts":{"p":["yy","yy"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":1,"y":1}]}]}}
    """;

    private const string TwoAnimationsJson = """
    {"id":"x","width":2,"height":2,"outline":false,"palette":{"y":"#ffe08a"},
     "parts":{"p":["y"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":0,"y":0}]}],"walk":[{"ms":80,"layers":[{"part":"p","x":1,"y":0}]}]}}
    """;

    [Fact]
    public void Example_renders_pixel_by_pixel()
    {
        var result = SpriteRecipe.Parse(ExampleJson);
        Assert.Single(result);
        var (animation, image) = result[0];
        Assert.Equal("idle", animation);
        Assert.Equal(4, image.Width);
        Assert.Equal(4, image.Height);
        Assert.Equal(4 * 4, image.Pixels.Length);

        uint[] expected =
        [
            0x00000000, 0x211C2BFF, 0x211C2BFF, 0x00000000,
            0x211C2BFF, 0xFFE08AFF, 0xFFE08AFF, 0x211C2BFF,
            0x211C2BFF, 0xFFE08AFF, 0xFFE08AFF, 0x211C2BFF,
            0x00000000, 0x211C2BFF, 0x211C2BFF, 0x00000000,
        ];
        Assert.Equal(expected, image.Pixels);
    }

    [Fact]
    public void Outline_false_paints_only_painted_pixels()
    {
        var result = SpriteRecipe.Parse(OutlineFalseJson);
        Assert.Single(result);
        var (_, image) = result[0];
        uint[] expected =
        [
            0u, 0u, 0u, 0u,
            0u, 0xFFE08AFF, 0xFFE08AFF, 0u,
            0u, 0xFFE08AFF, 0xFFE08AFF, 0u,
            0u, 0u, 0u, 0u,
        ];
        Assert.Equal(expected, image.Pixels);
    }

    [Fact]
    public void Animations_are_returned_in_file_order()
    {
        var result = SpriteRecipe.Parse(TwoAnimationsJson);
        Assert.Equal(2, result.Count);
        Assert.Equal("idle", result[0].Animation);
        Assert.Equal("walk", result[1].Animation);
        Assert.Equal(0xFFE08AFF, result[0].Image.Pixels[0 * 2 + 0]); // idle: part at (0,0)
        Assert.Equal(0xFFE08AFF, result[1].Image.Pixels[0 * 2 + 1]); // walk: part at (1,0)
    }

    [Fact]
    public void Part_at_x_zero_with_outline_is_rejected()
    {
        var json = ExampleJson.Replace("\"x\":1", "\"x\":0");
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Bounds_check_does_not_overflow()
    {
        const string json = """
        {"id":"x","width":4,"height":4,"outline":false,"palette":{"y":"#ffe08a"},
         "parts":{"p":["..","yy"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":0,"y":2147483647}]}]}}
        """;
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Unknown_key_in_unused_part_is_rejected()
    {
        const string json = """
        {"id":"x","width":4,"height":4,"outline":false,"palette":{"y":"#ffe08a"},
         "parts":{"p":["y"],"q":["z"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":0,"y":0}]}]}}
        """;
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Unknown_part_in_second_image_is_rejected()
    {
        const string json = """
        {"id":"x","width":4,"height":4,"outline":false,"palette":{"y":"#ffe08a"},
         "parts":{"p":["y"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":0,"y":0}]},{"ms":160,"layers":[{"part":"q","x":0,"y":0}]}]}}
        """;
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Out_of_frame_layer_in_second_image_is_rejected()
    {
        const string json = """
        {"id":"x","width":4,"height":4,"outline":false,"palette":{"y":"#ffe08a"},
         "parts":{"p":["y"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":0,"y":0}]},{"ms":160,"layers":[{"part":"p","x":10,"y":0}]}]}}
        """;
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Outline_without_i_is_rejected()
    {
        const string json = """
        {"id":"x","width":4,"height":4,"outline":true,"palette":{"y":"#ffe08a"},
         "parts":{"p":["y"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":1,"y":1}]}]}}
        """;
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Part_one_pixel_too_far_right_with_outline_is_rejected()
    {
        var json = ExampleJson.Replace("\"x\":1", "\"x\":2");
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Two_overlapping_layers_last_wins_and_dot_does_not_erase()
    {
        const string json = """
        {"id":"x","width":3,"height":3,"outline":false,"palette":{"y":"#ffe08a","i":"#211c2b"},
         "parts":{"p":["y","y"],"q":["i","."]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":1,"y":0},{"part":"q","x":0,"y":0}]}]}}
        """;
        var result = SpriteRecipe.Parse(json);
        Assert.Single(result);
        var (_, image) = result[0];
        // bottom layer p (1,0): y,y at (1,0),(1,1)
        // top layer q (0,0): i at (0,0), . at (0,1)
        uint[] expected =
        [
            0x211C2BFF, 0xFFE08AFF, 0u,
            0u, 0xFFE08AFF, 0u,
            0u, 0u, 0u,
        ];
        Assert.Equal(expected, image.Pixels);
    }

    [Fact]
    public void Missing_palette_key_in_part_is_rejected()
    {
        const string json = """
        {"id":"x","width":2,"height":2,"outline":false,"palette":{"y":"#ffe08a"},
         "parts":{"p":["z"]},"animations":{"idle":[{"ms":160,"layers":[{"part":"p","x":0,"y":0}]}]}}
        """;
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse(json));
    }

    [Fact]
    public void Unreadable_json_is_rejected()
    {
        Assert.Throws<FormatException>(() => SpriteRecipe.Parse("{"));
    }
}
