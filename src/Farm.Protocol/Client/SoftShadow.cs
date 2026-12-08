namespace Farm.Protocol.Client;

public static class SoftShadow
{
    public const int Width = 12, Height = 6;

    /// Ligne par ligne, 0xRRGGBBAA, longueur width * height. ArgumentOutOfRangeException si width < 1 ou height < 1.
    public static uint[] Pixels(int width = Width, int height = Height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);

        var pixels = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            var ny = (2 * y + 1 - height) / (double)height;
            var ny2 = ny * ny;
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var nx = (2 * x + 1 - width) / (double)width;
                var d = nx * nx + ny2;
                pixels[row + x] = d <= 0.5
                    ? 0x211C2B80u
                    : d <= 1.0
                        ? 0x211C2B40u
                        : 0u;
            }
        }

        return pixels;
    }
}
