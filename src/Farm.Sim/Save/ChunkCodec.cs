using System.Buffers.Binary;
using System.Text;
using Farm.Sim.Farming;

namespace Farm.Sim.Save;

/// <summary>
/// Binary chunk file (<c>chunks/x_y.bin</c>). Layout, little-endian:
/// "FCHK" | u8 format | i32 cx | i32 cy | 256 x (u16 kind, u8 flags) | [format 2: u16 cropCount, then per crop
/// u16 tileIndex (ly*16+lx), u8 idLen, idLen UTF-8 bytes, i32 progress, i32 moisture].
/// Format 1 = tiles only (schema v1); format 2 adds crops (schema v2, see <see cref="ChunkFormatV1ToV2"/>); format 3 (M2 Step 2,
/// ADR-006) keeps the same layout but defines the flag bits: 1 = indoor, 2 = tilled, 4 = fertilized; format 4 (M3a,
/// ADR-008) keeps the same layout and additionally defines bit 8 = cave. Format 4 is always written; formats 2, 3 and 4 are
/// decoded (a v2 file simply never has the fertilized or cave bit).
/// </summary>
public static class ChunkCodec
{
    private static readonly byte[] Magic = "FCHK"u8.ToArray();
    public const byte Format = 4;
    public const byte FormatV2 = 2;
    public const byte FormatV3 = 3;
    public const byte FormatV1 = 1;
    private const int HeaderSize = 4 + 1 + 4 + 4;
    private const int TileSize = 3;
    /// <summary>Size of a complete format-1 file (and of the tile block plus header in any format).</summary>
    public const int V1FileSize = HeaderSize + WorldConstants.ChunkTiles * TileSize;
    /// <summary>Size of a format-2 file with no crops.</summary>
    public const int FileSize = V1FileSize + 2;

    public static bool HasMagic(byte[] data) => data.Length >= 5 && data.AsSpan(0, 4).SequenceEqual(Magic);

    public static byte[] Encode(ChunkCoord coord, Chunk chunk)
    {
        using var ms = new MemoryStream(FileSize + chunk.CropCount * 24);
        Span<byte> head = stackalloc byte[HeaderSize];
        Magic.CopyTo(head);
        head[4] = Format;
        BinaryPrimitives.WriteInt32LittleEndian(head[5..], coord.X);
        BinaryPrimitives.WriteInt32LittleEndian(head[9..], coord.Y);
        ms.Write(head);

        Span<byte> tile = stackalloc byte[TileSize];
        for (var ly = 0; ly < WorldConstants.ChunkSize; ly++)
            for (var lx = 0; lx < WorldConstants.ChunkSize; lx++)
            {
                var t = chunk.Get(lx, ly);
                BinaryPrimitives.WriteUInt16LittleEndian(tile, t.Kind);
                tile[2] = t.Flags;
                ms.Write(tile);
            }

        Span<byte> u16 = stackalloc byte[2];
        Span<byte> i32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(u16, (ushort)chunk.CropCount);
        ms.Write(u16);
        foreach (var (lx, ly, crop) in chunk.Crops)
        {
            var id = Encoding.UTF8.GetBytes(crop.CropId);
            if (id.Length is 0 or > byte.MaxValue) throw new SaveException($"Crop id '{crop.CropId}' must be 1-255 UTF-8 bytes.");
            BinaryPrimitives.WriteUInt16LittleEndian(u16, (ushort)(ly * WorldConstants.ChunkSize + lx));
            ms.Write(u16);
            ms.WriteByte((byte)id.Length);
            ms.Write(id);
            BinaryPrimitives.WriteInt32LittleEndian(i32, crop.Progress);
            ms.Write(i32);
            BinaryPrimitives.WriteInt32LittleEndian(i32, crop.Moisture);
            ms.Write(i32);
        }
        return ms.ToArray();
    }

    public static (ChunkCoord Coord, Chunk Chunk) Decode(byte[] data)
    {
        if (data.Length < FileSize) throw new SaveException($"Chunk file has {data.Length} bytes, expected at least {FileSize}.");
        if (!HasMagic(data)) throw new SaveException("Chunk file has bad magic.");
        if (data[4] is not (FormatV2 or FormatV3 or Format)) throw new SaveException($"Unsupported chunk format {data[4]}.");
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

        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o));
        o += 2;
        for (var i = 0; i < count; i++)
        {
            if (o + 3 > data.Length) throw new SaveException("Chunk file truncated in crop list.");
            var index = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o));
            var idLen = data[o + 2];
            o += 3;
            if (index >= WorldConstants.ChunkTiles) throw new SaveException($"Crop tile index {index} is outside the chunk.");
            if (idLen == 0 || o + idLen + 8 > data.Length) throw new SaveException("Chunk file truncated in crop list.");
            var id = Encoding.UTF8.GetString(data, o, idLen);
            o += idLen;
            var progress = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(o));
            var moisture = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(o + 4));
            o += 8;
            if (progress < 0 || moisture < 0) throw new SaveException($"Crop at tile {index} has negative state.");
            var lx = index % WorldConstants.ChunkSize;
            var ly = index / WorldConstants.ChunkSize;
            if (chunk.TryGetCrop(lx, ly, out _)) throw new SaveException($"Duplicate crop at tile {index}.");
            chunk.SetCrop(lx, ly, new CropState(id, progress, moisture));
        }
        if (o != data.Length) throw new SaveException($"Chunk file has {data.Length - o} trailing bytes.");
        return (coord, chunk);
    }
}
