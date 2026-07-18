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
    /// Full validation for worlds of any size: level.dat, all playerdata/*.dat, every chunk in every
    /// region/entities/poi file across every discovered dimension, and world/data/create_tracks.dat (if
    /// present). Does <b>not</b> cover any other world/data/*.dat file (accumulative_data.dat,
    /// fabricRegistry.dat, etc.) -- no schema exists for those shapes yet, so they are copied through
    /// unvalidated by <see cref="WorldConverter"/> rather than blocking on schema gaps that don't exist
    /// yet.
    /// <para/>
    /// Deliberately does not retain any parsed chunk/player/level tree -- each is discarded right
    /// after its schema walk, so peak memory stays bounded by one region file's worth of chunks
    /// (plus the <see cref="ConversionContext"/> report, which per its own doc comment collapses
    /// per-path regardless of world size) rather than growing with total world size. An earlier
    /// design (<c>RunFullCollecting</c>/<c>FullWalkResult</c>, since removed) kept every walked tree
    /// in memory for the whole run so <see cref="WorldConverter"/> could write mutated trees back out
    /// without re-parsing -- that OOM'd on the real ~10 GB world. <see cref="WorldConverter"/> now
    /// re-walks the source a second time (via its own streaming write pass) instead of reusing this
    /// pass's trees, trading one extra full read+re-parse of the source world for flat memory use.
    /// </summary>
    public static ConversionContext RunFullValidateOnly(string worldPath)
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

        List<string> dimensionRoots = DiscoverDimensionRoots(worldPath).ToList();
        WalkRegionLikeDirectoryValidateOnly(dimensionRoots, "region", "region", ChunkSchema.Root, ctx);
        WalkRegionLikeDirectoryValidateOnly(dimensionRoots, "entities", "entities", EntitySchema.Root, ctx);
        WalkRegionLikeDirectoryValidateOnly(dimensionRoots, "poi", "poi", PoiSchema.Root, ctx);

        string createTracksFile = Path.Combine(worldPath, "data", "create_tracks.dat");
        if (File.Exists(createTracksFile))
        {
            CompoundTag createTracks = NbtIo.LoadFile(createTracksFile);
            CreateTracksSchema.Root.Apply(createTracks, "data/create_tracks.dat", ctx);
        }

        foreach ((string fileName, CompoundSchema schema) in WorldDataFileSchemas)
        {
            string file = Path.Combine(worldPath, "data", fileName);
            if (!File.Exists(file)) continue;
            CompoundTag root = NbtIo.LoadFile(file);
            schema.Apply(root, $"data/{fileName}", ctx);
        }

        // command_storage_<namespace>.dat -- one per namespace any datapack has used with
        // "/data storage", so matched by pattern rather than a fixed filename list.
        string dataDir = Path.Combine(worldPath, "data");
        if (Directory.Exists(dataDir))
        {
            foreach (string file in Directory.GetFiles(dataDir, "command_storage_*.dat"))
            {
                CompoundTag root = NbtIo.LoadFile(file);
                WorldDataSchemas.CommandStorageRoot.Apply(root, $"data/{Path.GetFileName(file)}", ctx);
            }

            // map_<N>.dat -- one per generated map, so matched by pattern like command_storage_*.dat
            // above, not a fixed filename list. Unlike every other WorldDataFileSchemas entry, this one
            // has a confirmed real Phase 1 rewrite (see MapDataSchema's own doc comment) -- validated
            // here the same as everywhere else; the actual write happens in WorldConverter.WriteMapFiles.
            foreach (string file in Directory.GetFiles(dataDir, "map_*.dat"))
            {
                CompoundTag root = NbtIo.LoadFile(file);
                MapDataSchema.Root.Apply(root, $"data/{Path.GetFileName(file)}", ctx);
            }
        }

        return ctx;
    }

    /// <summary>Every world/data/*.dat file with a real schema besides create_tracks.dat (handled
    /// separately above since it also needs write-path support for §4a substitutions, unlike these --
    /// none of them have any real Phase 1 rewrite yet, see CLAUDE.md §6.5.21/§6.5.22's audit).</summary>
    internal static readonly IReadOnlyDictionary<string, CompoundSchema> WorldDataFileSchemas = new Dictionary<string, CompoundSchema>
    {
        ["accumulative_data.dat"] = WorldDataSchemas.AccumulativeDataRoot,
        ["cardinal_world_components.dat"] = WorldDataSchemas.CardinalWorldComponentsRoot,
        ["chunks.dat"] = WorldDataSchemas.ChunksRoot,
        ["customportalapi.dat"] = WorldDataSchemas.CustomPortalApiRoot,
        ["idcounts.dat"] = WorldDataSchemas.IdCountsRoot,
        ["mfix_strongholds.dat"] = WorldDataSchemas.MfixStrongholdsRoot,
        ["niftycarts.dat"] = WorldDataSchemas.NiftyCartsRoot,
        ["raids.dat"] = WorldDataSchemas.RaidsRoot,
        ["ritchiesprojectilelib_chunk_manager.dat"] = WorldDataSchemas.RitchiesProjectileLibChunkManagerRoot,
        ["scoreboard.dat"] = WorldDataSchemas.ScoreboardRoot,
        ["immersive_melodies.dat"] = WorldDataSchemas.ImmersiveMelodiesRoot,
        ["immersive_melodies_settings.dat"] = WorldDataSchemas.ImmersiveMelodiesSettingsRoot,
        ["random_sequences.dat"] = WorldDataSchemas.RandomSequencesRoot,
    };

    /// <summary>
    /// Walks every ".mca" file in <paramref name="subdirName"/> under each discovered dimension root
    /// (used for both "region" chunk files and "entities" entity files -- same Anvil sector-packed
    /// container, different root NBT shape/schema), applying <paramref name="schema"/> to each root
    /// tag purely for its report side effects on <paramref name="ctx"/>. Each chunk is discarded
    /// immediately after its walk -- see <see cref="RunFullValidateOnly"/> for why.
    /// </summary>
    private static void WalkRegionLikeDirectoryValidateOnly(
        IEnumerable<string> dimensionRoots, string subdirName, string pathLabel, CompoundSchema schema, ConversionContext ctx)
    {
        foreach (string dimensionRoot in dimensionRoots)
        {
            string dir = Path.Combine(dimensionRoot, subdirName);
            if (!Directory.Exists(dir)) continue;

            foreach (string regionFile in Directory.GetFiles(dir, "r.*.*.mca"))
            {
                using var region = new RegionFile(regionFile);
                foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                {
                    CompoundTag chunk = region.ReadChunk(localX, localZ);
                    schema.Apply(chunk, pathLabel, ctx);
                }
            }
        }
    }

    /// <summary>
    /// Real playerdata files are named "&lt;uuid&gt;.dat". Excludes "_old" backups and, crucially,
    /// atomic-write temp files like "&lt;uuid&gt;-10238128177077209864.dat" -- observed as a genuine
    /// leftover from a live Minecraft save in the user's world_sample (10 bytes, mid-write when
    /// something snapshotted the directory), which is not a real player file and can't be parsed as
    /// one.
    /// </summary>
    internal static bool IsRealPlayerDataFile(string file) =>
        Guid.TryParse(Path.GetFileNameWithoutExtension(file), out _);

    internal static IEnumerable<string> DiscoverDimensionRoots(string worldPath)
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
