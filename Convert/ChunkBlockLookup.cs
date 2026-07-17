using NoNBT.Tags;

namespace McWorldConverter.Convert;

/// <summary>
/// Decodes a single chunk's packed block-state data into a lookup of world-space (x,y,z) -&gt; block
/// name and blockstate Properties. A block entity's own NBT carries no information about the actual
/// block currently occupying its position -- e.g. whether a "minecraft:banner" block entity's block is
/// a ceiling banner (morebannerfeatures' non-vanilla "hanging" property, task #58) or an ordinary
/// standing one -- so <see cref="Schemas.BannerSchemas"/> cross-references this decode against each
/// banner block entity's own x/y/z. Same bit-unpacking algorithm as Program.cs's dump-blocks/
/// dump-chunk-sections commands, kept separate since those serve a different (multi-chunk, bounding-box)
/// use case and are already validated as-is.
/// </summary>
public static class ChunkBlockLookup
{
    public static Dictionary<(int X, int Y, int Z), (string Name, CompoundTag? Properties)> Decode(CompoundTag chunkRoot)
    {
        var result = new Dictionary<(int, int, int), (string, CompoundTag?)>();
        if (chunkRoot.Get<ListTag>("sections") is not { } sections) return result;

        int chunkX = chunkRoot.Get<IntTag>("xPos")?.Value ?? 0;
        int chunkZ = chunkRoot.Get<IntTag>("zPos")?.Value ?? 0;

        foreach (CompoundTag section in sections.OfType<CompoundTag>())
        {
            if (section.Get<ByteTag>("Y") is not { } yTag) continue;
            int sectionBaseY = unchecked((sbyte)yTag.Value) * 16;

            if (section.Get<CompoundTag>("block_states") is not { } blockStates) continue;
            if (blockStates.Get<ListTag>("palette") is not { } palette) continue;

            var entries = new (string Name, CompoundTag? Properties)[palette.Count];
            int pi = 0;
            foreach (CompoundTag entry in palette.OfType<CompoundTag>())
            {
                string name = entry.Get<StringTag>("Name")?.Value ?? "?";
                CompoundTag? props = entry.Get<CompoundTag>("Properties") is { Count: > 0 } p ? p : null;
                entries[pi++] = (name, props);
            }

            long[]? data = blockStates.Get<LongArrayTag>("data")?.Value;
            int bits = Math.Max(4, (int)Math.Ceiling(Math.Log2(Math.Max(1, palette.Count))));
            int blocksPerLong = 64 / bits;
            long mask = (1L << bits) - 1;

            for (int y = 0; y < 16; y++)
            for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
            {
                int paletteIndex;
                if (data is null)
                {
                    paletteIndex = 0; // uniform section: single-entry palette, no data array at all
                }
                else
                {
                    int i = (y * 16 + z) * 16 + x;
                    int longIndex = i / blocksPerLong;
                    int bitOffset = (i % blocksPerLong) * bits;
                    if (longIndex >= data.Length) continue;
                    paletteIndex = (int)((data[longIndex] >> bitOffset) & mask);
                }

                if (paletteIndex < 0 || paletteIndex >= entries.Length) continue;
                (string name, CompoundTag? props) = entries[paletteIndex];
                if (name == "minecraft:air") continue;

                result[(chunkX * 16 + x, sectionBaseY + y, chunkZ * 16 + z)] = (name, props);
            }
        }

        return result;
    }
}
