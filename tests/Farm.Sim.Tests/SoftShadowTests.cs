using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class SoftShadowTests
{
    [Fact]
    public void Default_pixels_match_documented_examples_and_length()
    {
        var pixels = SoftShadow.Pixels();

        Assert.Equal(72, pixels.Length);
        Assert.Equal(0x211C2B80u, pixels[3 * SoftShadow.Width + 6]);
        Assert.Equal(0x211C2B40u, pixels[3 * SoftShadow.Width + 0]);
        Assert.Equal(0u, pixels[0]);
    }

    [Theory]
    [InlineData(SoftShadow.Width, SoftShadow.Height)]
    [InlineData(7, 5)]
    public void Pixels_are_horizontally_and_vertically_symmetric(int width, int height)
    {
        var pixels = SoftShadow.Pixels(width, height);

        Assert.Equal(width * height, pixels.Length);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = pixels[y * width + x];
                Assert.Equal(value, pixels[y * width + (width - 1 - x)]);
                Assert.Equal(value, pixels[(height - 1 - y) * width + x]);
            }
        }
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(12, 0)]
    public void Non_positive_dimensions_throw_ArgumentOutOfRangeException(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SoftShadow.Pixels(width, height));
    }
}
