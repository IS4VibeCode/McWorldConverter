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

    /// <summary>
    /// Full validation for worlds small enough to afford it (see <see cref="WorldConverter"/>):
    /// level.dat, all playerdata/*.dat, and every chunk in every region file across every
    /// discovered dimension. Does <b>not</b> cover entities/poi region files or world/data/*.dat --
    /// no schema exists for those shapes yet, so they are copied through unvalidated by
    /// <see cref="WorldConverter"/> rather than blocking on schema gaps that don't exist yet.
    /// </summary>
    public static ConversionContext RunFull(string worldPath)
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

        foreach (string dimensionRoot in DiscoverDimensionRoots(worldPath))
        {
            string regionDir = Path.Combine(dimensionRoot, "region");
            foreach (string regionFile in Directory.GetFiles(regionDir, "r.*.*.mca"))
            {
                using var region = new RegionFile(regionFile);
                foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                {
                    var chunk = region.ReadChunk(localX, localZ);
                    ChunkSchema.Root.Apply(chunk, "region", ctx);
                }
            }
        }

        return ctx;
    }

    private static IEnumerable<string> DiscoverDimensionRoots(string worldPath)
    {
        if (Directory.Exists(Path.Combine(worldPath, "region")))
            yield return worldPath;

        foreach (string candidate in new[] { "DIM-1", "DIM1" })
        {
            string dir = Path.Combine(worldPath, candidate);
            if (Directory.Exists(Path.Combine(dir, "region")))
                yield return dir;
        }

        string dimensionsRoot = Path.Combine(worldPath, "dimensions");
        if (!Directory.Exists(dimensionsRoot)) yield break;

        foreach (string dir in Directory.EnumerateDirectories(dimensionsRoot, "*", SearchOption.AllDirectories))
        {
            if (Directory.Exists(Path.Combine(dir, "region")))
                yield return dir;
        }
    }
}
