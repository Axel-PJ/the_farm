namespace Farm.Sim.Save;

/// <summary>
/// Schema v1 -> v2 (M1 Step 3): chunks gain a crop list. Every v1 chunk file (format 1, tiles only) is rewritten as format 2
/// with an empty crop list. World and entity JSON are unchanged, so existing v1 saves load with all tiles intact and no crops.
/// </summary>
public sealed class ChunkFormatV1ToV2 : ISaveMigration
{
    public int FromVersion => 1;

    public void Migrate(SaveDocument doc)
    {
        foreach (var coord in doc.Chunks.Keys.ToList())
        {
            var old = doc.Chunks[coord];
            if (old.Length != ChunkCodec.V1FileSize) throw new SaveException($"Chunk {coord} has {old.Length} bytes, expected {ChunkCodec.V1FileSize} for format 1.");
            if (!ChunkCodec.HasMagic(old)) throw new SaveException($"Chunk {coord} has bad magic.");
            if (old[4] != ChunkCodec.FormatV1) throw new SaveException($"Chunk {coord} has format {old[4]}, expected 1 in a schema v1 save.");
            var upgraded = new byte[ChunkCodec.FileSize]; // trailing u16 crop count stays 0
            old.CopyTo(upgraded, 0);
            upgraded[4] = ChunkCodec.FormatV2; // loads as-is; the codec writes format 3 on the next save
            doc.Chunks[coord] = upgraded;
        }
    }
}
