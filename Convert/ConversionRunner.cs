using McWorldConverter.Anvil;
using McWorldConverter.Convert.Schemas;
using McWorldConverter.Nbt;
using NoNBT.Tags;

namespace McWorldConverter.Convert;

/// <summary>One region file's worth of chunks, walked (and possibly mutated in place by §4a
/// substitution rules) and ready to be handed to <see cref="Anvil.RegionFile.WriteRegion"/>.</summary>
public sealed class RegionWalkResult
{
    /// <summary>Absolute path to the dimension root this region file belongs to (the world root
    /// itself for the overworld, or e.g. ".../DIM-1", ".../dimensions/deeperdarker/otherside").</summary>
    public required string DimensionRoot { get; init; }

    /// <summary>"region" or "entities" -- which sibling directory under the dimension root this file
    /// came from, since both use the identical Anvil container format.</summary>
    public required string SubdirName { get; init; }
    public required string RegionFileName { get; init; }
    public required List<(int LocalX, int LocalZ, CompoundTag Chunk, uint Timestamp)> Chunks { get; init; }
}

/// <summary>Everything <see cref="ConversionRunner.RunFullCollecting"/> parsed and walked, kept
/// around (rather than discarded like plain validation) so <see cref="WorldConverter"/> can write
/// the actual mutated trees back out instead of byte-copying the untouched source files.</summary>
public sealed class FullWalkResult
{
    public required ConversionContext Context { get; init; }

    /// <summary>The whole level.dat root tag (not just its "Data" child), already walked through
    /// <see cref="Schemas.LevelDatSchema"/> -- any §4a substitutions have already been applied.</summary>
    public required CompoundTag LevelDatRoot { get; init; }

    /// <summary>Each playerdata/*.dat file's path (relative to the world root) and its walked tree.</summary>
    public required List<(string RelativePath, CompoundTag Tree)> PlayerFiles { get; init; }

    public required List<RegionWalkResult> Regions { get; init; }

    /// <summary>Same as <see cref="Regions"/> but for entities/*.mca -- see <see cref="Schemas.EntitySchema"/>.</summary>
    public required List<RegionWalkResult> EntityRegions { get; init; }
}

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
                if (!IsRealPlayerDataFile(file)) continue;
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
    public static ConversionContext RunFull(string worldPath) => RunFullCollecting(worldPath).Context;

    /// <summary>
    /// Same walk as <see cref="RunFull"/>, but keeps every parsed (and possibly §4a-substituted)
    /// tree around instead of discarding it, so <see cref="WorldConverter"/> can write the mutated
    /// trees back out rather than byte-copying the original files unchanged.
    /// </summary>
    public static FullWalkResult RunFullCollecting(string worldPath)
    {
        var ctx = new ConversionContext();

        CompoundTag levelRoot = NbtIo.LoadFile(Path.Combine(worldPath, "level.dat"));
        CompoundTag level = levelRoot.Get<CompoundTag>("Data")
            ?? throw new InvalidDataException("level.dat has no top-level 'Data' compound.");
        LevelDatSchema.Data.Apply(level, "level.dat", ctx);

        var playerFiles = new List<(string, CompoundTag)>();
        string playerDataDir = Path.Combine(worldPath, "playerdata");
        if (Directory.Exists(playerDataDir))
        {
            foreach (string file in Directory.GetFiles(playerDataDir, "*.dat"))
            {
                if (!IsRealPlayerDataFile(file)) continue;
                CompoundTag player = NbtIo.LoadFile(file);
                PlayerDataSchema.Root.Apply(player, "playerdata", ctx);
                playerFiles.Add((Path.GetRelativePath(worldPath, file), player));
            }
        }

        List<string> dimensionRoots = DiscoverDimensionRoots(worldPath).ToList();
        List<RegionWalkResult> regions = WalkRegionLikeDirectory(dimensionRoots, "region", "region", ChunkSchema.Root, ctx);
        List<RegionWalkResult> entityRegions = WalkRegionLikeDirectory(dimensionRoots, "entities", "entities", EntitySchema.Root, ctx);

        return new FullWalkResult
        {
            Context = ctx,
            LevelDatRoot = levelRoot,
            PlayerFiles = playerFiles,
            Regions = regions,
            EntityRegions = entityRegions,
        };
    }

    /// <summary>
    /// Walks every ".mca" file in <paramref name="subdirName"/> under each discovered dimension root
    /// (used for both "region" chunk files and "entities" entity files -- same Anvil sector-packed
    /// container, different root NBT shape/schema), applying <paramref name="schema"/> to each root
    /// tag and collecting the (possibly §4a-mutated) results for <see cref="WorldConverter"/> to
    /// write back out.
    /// </summary>
    private static List<RegionWalkResult> WalkRegionLikeDirectory(
        IEnumerable<string> dimensionRoots, string subdirName, string pathLabel, CompoundSchema schema, ConversionContext ctx)
    {
        var results = new List<RegionWalkResult>();
        foreach (string dimensionRoot in dimensionRoots)
        {
            string dir = Path.Combine(dimensionRoot, subdirName);
            if (!Directory.Exists(dir)) continue;

            foreach (string regionFile in Directory.GetFiles(dir, "r.*.*.mca"))
            {
                var chunks = new List<(int, int, CompoundTag, uint)>();
                using (var region = new RegionFile(regionFile))
                {
                    foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                    {
                        CompoundTag chunk = region.ReadChunk(localX, localZ);
                        schema.Apply(chunk, pathLabel, ctx);
                        var timestamp = (uint)region.GetTimestamp(localX, localZ).ToUnixTimeSeconds();
                        chunks.Add((localX, localZ, chunk, timestamp));
                    }
                }

                results.Add(new RegionWalkResult
                {
                    DimensionRoot = dimensionRoot,
                    SubdirName = subdirName,
                    RegionFileName = Path.GetFileName(regionFile),
                    Chunks = chunks,
                });
            }
        }
        return results;
    }

    /// <summary>
    /// Real playerdata files are named "&lt;uuid&gt;.dat". Excludes "_old" backups and, crucially,
    /// atomic-write temp files like "&lt;uuid&gt;-10238128177077209864.dat" -- observed as a genuine
    /// leftover from a live Minecraft save in the user's world_sample (10 bytes, mid-write when
    /// something snapshotted the directory), which is not a real player file and can't be parsed as
    /// one.
    /// </summary>
    private static bool IsRealPlayerDataFile(string file) =>
        Guid.TryParse(Path.GetFileNameWithoutExtension(file), out _);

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
