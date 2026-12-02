using System.Buffers.Binary;

namespace Farm.Sim.Save;

/// <summary>
/// Binary chunk file (<c>chunks/x_y.bin</c>). Layout, little-endian:
/// "FCHK" | u8 format | i32 cx | i32 cy | 256 x (u16 kind, u8 flags). Format 1 = tiles only; crops arrive with M1 Step 3
/// as a new format number plus a migration.
/// </summary>
public static class ChunkCodec
{
    private static readonly byte[] Magic = "FCHK"u8.ToArray();
    public const byte Format = 1;
    private const int HeaderSize = 4 + 1 + 4 + 4;
    private const int TileSize = 3;
    public const int FileSize = HeaderSize + WorldConstants.ChunkTiles * TileSize;

    public static byte[] Encode(ChunkCoord coord, Chunk chunk)
    {
        var buf = new byte[FileSize];
        Magic.CopyTo(buf, 0);
        buf[4] = Format;
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(5), coord.X);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(9), coord.Y);
        var o = HeaderSize;
        for (var ly = 0; ly < WorldConstants.ChunkSize; ly++)
            for (var lx = 0; lx < WorldConstants.ChunkSize; lx++)
            {
                var t = chunk.Get(lx, ly);
                BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(o), t.Kind);
                buf[o + 2] = t.Flags;
                o += TileSize;
            }
        return buf;
    }

    public static (ChunkCoord Coord, Chunk Chunk) Decode(byte[] data)
    {
        if (data.Length != FileSize) throw new SaveException($"Chunk file has {data.Length} bytes, expected {FileSize}.");
        if (!data.AsSpan(0, 4).SequenceEqual(Magic)) throw new SaveException("Chunk file has bad magic.");
        if (data[4] != Format) throw new SaveException($"Unsupported chunk format {data[4]}.");
        var coord = new ChunkCoord(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(5)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(9)));
        if (!coord.InBounds) throw new SaveException($"Chunk coordinate {coord} is outside the world.");
        var chunk = new Chunk();
        var o = HeaderSize;
        for (var ly = 0; ly < WorldConstants.ChunkSize; ly++)
            for (var lx = 0; lx < WorldConstants.ChunkSize; lx++)
            {
                chunk.Set(lx, ly, new Tile(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o)), data[o + 2]));
                o += TileSize;
            }
        return (coord, chunk);
    }
}
