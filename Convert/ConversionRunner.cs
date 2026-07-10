using McWorldConverter.Anvil;
using McWorldConverter.Convert.Schemas;
using McWorldConverter.Nbt;
using NoNBT.Tags;

namespace McWorldConverter.Convert;

/// <summary>
/// Dry-run driver: walks level.dat, all playerdata/*.dat, and the single largest region file (by
/// bytes) through the schemas in <see cref="Schemas"/>, producing a report of what's recognized vs.
/// deferred vs. genuinely unknown. Deliberately restricted in scope for fast iteration while the
/// schemas are still being built out -- see CLAUDE.md §6.2/§10 for the full-world tooling.
/// </summary>
public static class ConversionRunner
{
    public static ConversionContext Run(string worldPath, out string biggestRegionFile)
    {
        var ctx = new ConversionContext();

        CompoundTag level = NbtIo.LoadFile(Path.Combine(worldPath, "level.dat")).Get<CompoundTag>("Data")
            ?? throw new InvalidDataException("level.dat has no top-level 'Data' compound.");
        LevelDatSchema.Data.Apply(level, "level.dat", ctx);

        string playerDataDir = Path.Combine(worldPath, "playerdata");
        if (Directory.Exists(playerDataDir))
        {
            foreach (string file in Directory.GetFiles(playerDataDir, "*.dat"))
            {
                if (file.EndsWith("_old", StringComparison.Ordinal)) continue;
                CompoundTag player = NbtIo.LoadFile(file);
                PlayerDataSchema.Root.Apply(player, "playerdata", ctx);
            }
        }

        biggestRegionFile = Directory.GetFiles(Path.Combine(worldPath, "region"), "r.*.*.mca")
            .OrderByDescending(f => new FileInfo(f).Length)
            .First();

        using (var region = new RegionFile(biggestRegionFile))
        {
            foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
            {
                var chunk = region.ReadChunk(localX, localZ);
                ChunkSchema.Root.Apply(chunk, "region", ctx);
            }
        }

        return ctx;
    }
}
