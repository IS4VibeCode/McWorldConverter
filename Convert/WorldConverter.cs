using System.Text.Json.Nodes;
using NoNBT;
using NoNBT.Tags;
using McWorldConverter.Anvil;
using McWorldConverter.Convert.Schemas;
using McWorldConverter.Nbt;

namespace McWorldConverter.Convert;

public sealed class ConversionResult
{
    public required bool Succeeded { get; init; }
    public required ConversionContext Validation { get; init; }

    /// <summary>Set only when <see cref="Succeeded"/> is false for a reason other than
    /// <see cref="ConversionContext.Unknown"/> being non-empty -- currently just "not enough room in
    /// the salvage vault" (see <see cref="SalvageVault"/>).</summary>
    public string? FailureReason { get; init; }
}

/// <summary>
/// The actual Phase 1 write pass (CLAUDE.md §5): copies a world byte-for-byte into a new directory
/// and applies only the Phase 1 rewrites we're currently certain about. Fail-closed per §4a --
/// refuses to write anything if <see cref="ConversionRunner.RunFullValidateOnly"/> finds an
/// unrecognized shape, since writing a world we don't fully understand is exactly the
/// silent-data-loss risk this project exists to prevent.
/// </summary>
/// <remarks>
/// This is intentionally far short of full Phase 1: no general block/item/enchantment/potion/trim ID
/// remapping beyond the curated <see cref="Substitutions"/> table (needs the target existence
/// oracle, §6.3, which isn't built), no trinkets/cardinal_components/pehkui migration (needs
/// confirmed target shapes, §6.3.1), no DataPacks repacking to pack_format 48. Everything of that
/// kind is copied through completely unchanged. entities/ and poi/ region files ARE now walked and
/// validated (see <see cref="Schemas.EntitySchema"/>/<see cref="Schemas.PoiSchema"/>) alongside chunk
/// region files, and so is every world/data/*.dat file with a real schema (<see
/// cref="Schemas.CreateTracksSchema"/>, <see cref="Schemas.WorldDataSchemas"/> -- see
/// <see cref="ConversionRunner.WorldDataFileSchemas"/> for the full file list) -- CLAUDE.md §6.5.21's
/// audit covered every file in world/data/ once. fabricRegistry.dat(.1/.2) is excluded from the copy
/// entirely (Fabric/Quilt-only artifact, meaningless on NeoForge). The point right
/// now is to produce something loadable enough to run the real experiment CLAUDE.md §5 has been
/// flagging since the pipeline was first designed: does NeoForge's --forceUpgrade actually leave
/// unregistered modded NBT untouched, and what does it do with unknown IDs? We only find that out by
/// loading a real, honestly-labeled partial conversion on a real server.
/// <para/>
/// Runs the source world through two full passes rather than one: <see
/// cref="ConversionRunner.RunFullValidateOnly"/> validates without retaining anything, and only if
/// that comes back clean does this class re-walk the source a second time, writing each mutated tree
/// out immediately after parsing it instead of accumulating them. An earlier version parsed once and
/// kept every chunk of every region/entities file (across the whole world) in memory simultaneously
/// so it could write from that after validating -- correct, but it OOM'd converting the real ~10 GB
/// world. Two streamed full walks cost roughly double the CPU/IO of one, but peak memory no longer
/// scales with world size.
/// </remarks>
public static class WorldConverter
{
    public static ConversionResult Convert(string sourcePath, string outputPath)
    {
        ConversionContext validation = ConversionRunner.RunFullValidateOnly(sourcePath);
        if (validation.Unknown.Any())
            return new ConversionResult { Succeeded = false, Validation = validation };

        // Fail-closed for the salvage vault too (CLAUDE.md §4a): checked before any output is written,
        // exactly like the Unknown gate above, not deferred until the injection step actually runs.
        SalvageVault.Location? vaultLocation = null;
        if (validation.Relocations.Count > 0)
        {
            vaultLocation = SalvageVault.GetLocation(sourcePath);
            if (vaultLocation is null)
                return new ConversionResult
                {
                    Succeeded = false, Validation = validation,
                    FailureReason = $"{validation.Relocations.Count} item(s) need the salvage vault, but this world's " +
                                     "level.dat LevelName has no configured vault location (SalvageVault.LocationsByLevelName)."
                };

            int freeSlots = SalvageVault.CountFreeSlots(sourcePath, vaultLocation);
            if (validation.Relocations.Count > freeSlots)
                return new ConversionResult
                {
                    Succeeded = false, Validation = validation,
                    FailureReason = $"{validation.Relocations.Count} item(s) need the salvage vault, but it only has " +
                                     $"{freeSlots} free slot(s) across both chests -- add more chests or free up space " +
                                     "before converting."
                };
        }

        // Byte-copy everything first (poi/, world/data/*.dat, datapacks, playerdata/*_old, etc. --
        // anything with no schema yet), then overwrite the files we actually walk below with their
        // mutated trees. Simpler than excluding those files from the copy, and correctness matters
        // far more than the extra I/O for the world sizes this pass targets.
        CopyDirectory(sourcePath, outputPath);
        TimelessGrottoDatapack.WriteTo(outputPath);

        // A fresh context for the write pass: re-walking the source a second time re-applies the
        // same (already-validated) schema logic, so reusing `validation`'s accumulator here would
        // double-count every substitution/deferred entry against the one that actually got written.
        var writeCtx = new ConversionContext();
        WriteLevelDat(sourcePath, outputPath, writeCtx);
        WritePlayerFiles(sourcePath, outputPath, writeCtx);
        WriteStatsFiles(sourcePath, outputPath, writeCtx);
        WriteCreateTracksDat(sourcePath, outputPath, writeCtx);
        WriteMapFiles(sourcePath, outputPath, writeCtx);

        List<string> dimensionRoots = ConversionRunner.DiscoverDimensionRoots(sourcePath).ToList();
        StreamWriteRegions(sourcePath, outputPath, dimensionRoots, "region", "region", ChunkSchema.Root, writeCtx);
        StreamWriteRegions(sourcePath, outputPath, dimensionRoots, "entities", "entities", EntitySchema.Root, writeCtx);
        StreamWriteRegions(sourcePath, outputPath, dimensionRoots, "poi", "poi", PoiSchema.Root, writeCtx);

        // Only after every region file (including whichever one holds the vault chest chunks) has
        // already been streamed out normally -- this is a small, targeted second pass reading back
        // just the vault's own region file(s) from the output, not a re-walk of the whole world.
        if (vaultLocation is not null)
            SalvageVault.InjectRelocatedItems(outputPath, vaultLocation, writeCtx.Relocations);

        return new ConversionResult { Succeeded = true, Validation = writeCtx };
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            if (IsFabricOnlyArtifact(source, file)) continue;
            string destFile = Path.Combine(dest, Path.GetRelativePath(source, file));
            string? destDir = Path.GetDirectoryName(destFile);
            if (destDir != null) Directory.CreateDirectory(destDir);
            File.Copy(file, destFile, overwrite: true);
        }
    }

    /// <summary>world/data/fabricRegistry.dat(.1/.2) -- a Fabric/Quilt-only numeric-ID sync cache with
    /// no meaning on NeoForge (CLAUDE.md §6.1: "can be deleted -- the game regenerates it"). Excluded
    /// from the copy entirely rather than carried over stale, since nothing on the NeoForge side reads
    /// this file format at all.</summary>
    private static bool IsFabricOnlyArtifact(string sourceRoot, string file) =>
        Path.GetRelativePath(sourceRoot, file) is var rel &&
        rel.StartsWith("data" + Path.DirectorySeparatorChar) &&
        Path.GetFileName(rel).StartsWith("fabricRegistry.dat");

    private static void WriteLevelDat(string sourcePath, string outputPath, ConversionContext ctx)
    {
        CompoundTag root = NbtIo.LoadFile(Path.Combine(sourcePath, "level.dat"));
        CompoundTag data = root.Get<CompoundTag>("Data")
            ?? throw new InvalidDataException("level.dat has no top-level 'Data' compound.");
        LevelDatSchema.Data.Apply(data, "level.dat", ctx);

        var brands = new ListTag(null, NbtTagType.String) { new StringTag(null, "neoforge") };
        data["ServerBrands"] = brands;

        // TimelessGrottoDatapack (CLAUDE.md §93): a narrow, targeted mutation alongside the existing
        // blanket Defer on "DataPacks" -- appends our generated datapack the same way this world's own
        // pre-existing folder-based packs are listed ("file/<name>"), not a dependency on the separate
        // (still not built) pack_format-48 repack task.
        if (data.Get<CompoundTag>("DataPacks") is { } dataPacks && dataPacks.Get<ListTag>("Enabled") is { } enabled)
            enabled.Add(new StringTag(null, TimelessGrottoDatapack.EnabledEntry));

        NbtIo.SaveFile(Path.Combine(outputPath, "level.dat"), root);
    }

    private static void WritePlayerFiles(string sourcePath, string outputPath, ConversionContext ctx)
    {
        string playerDataDir = Path.Combine(sourcePath, "playerdata");
        if (!Directory.Exists(playerDataDir)) return;

        foreach (string file in Directory.GetFiles(playerDataDir, "*.dat"))
        {
            if (!ConversionRunner.IsRealPlayerDataFile(file)) continue;
            CompoundTag player = NbtIo.LoadFile(file);
            PlayerDataSchema.Root.Apply(player, "playerdata", ctx);
            string relativePath = Path.GetRelativePath(sourcePath, file);
            NbtIo.SaveFile(Path.Combine(outputPath, relativePath), player);
        }
    }

    /// <summary>Rewrites stale ids in every player's stats.json (CLAUDE.md §6.5.28's own "own low
    /// priority task", now built -- see <see cref="StatsFileSubstitution"/>). Plain JSON, not NBT;
    /// skips rewriting a file if nothing in it actually needed substitution, since the byte-copy in
    /// <see cref="Convert"/> already placed an identical copy at the destination.</summary>
    private static void WriteStatsFiles(string sourcePath, string outputPath, ConversionContext ctx)
    {
        string statsDir = Path.Combine(sourcePath, "stats");
        if (!Directory.Exists(statsDir)) return;

        foreach (string file in Directory.GetFiles(statsDir, "*.json"))
        {
            string relativePath = Path.GetRelativePath(sourcePath, file).Replace('\\', '/');
            JsonNode? root = JsonNode.Parse(File.ReadAllText(file));
            if (root is null) continue;

            if (StatsFileSubstitution.Substitute(root, relativePath, ctx))
                File.WriteAllText(Path.Combine(outputPath, relativePath), root.ToJsonString());
        }
    }

    private static void WriteCreateTracksDat(string sourcePath, string outputPath, ConversionContext ctx)
    {
        string file = Path.Combine(sourcePath, "data", "create_tracks.dat");
        if (!File.Exists(file)) return;

        CompoundTag createTracks = NbtIo.LoadFile(file);
        CreateTracksSchema.Root.Apply(createTracks, "data/create_tracks.dat", ctx);
        NbtIo.SaveFile(Path.Combine(outputPath, "data", "create_tracks.dat"), createTracks);
    }

    /// <summary>See <see cref="Schemas.MapDataSchema"/>'s own doc comment for why this file, unlike
    /// most of world/data/*.dat, has a real Phase 1 rewrite rather than just validation.</summary>
    private static void WriteMapFiles(string sourcePath, string outputPath, ConversionContext ctx)
    {
        string dataDir = Path.Combine(sourcePath, "data");
        if (!Directory.Exists(dataDir)) return;

        foreach (string file in Directory.GetFiles(dataDir, "map_*.dat"))
        {
            CompoundTag map = NbtIo.LoadFile(file);
            MapDataSchema.Root.Apply(map, $"data/{Path.GetFileName(file)}", ctx);
            NbtIo.SaveFile(Path.Combine(outputPath, "data", Path.GetFileName(file)), map);
        }
    }

    /// <summary>Parses, walks, and writes one region/entities file at a time -- see the class remarks
    /// for why this replaced the earlier collect-everything-then-write approach.</summary>
    private static void StreamWriteRegions(
        string sourcePath, string outputPath, IEnumerable<string> dimensionRoots,
        string subdirName, string pathLabel, CompoundSchema schema, ConversionContext ctx)
    {
        foreach (string dimensionRoot in dimensionRoots)
        {
            string dir = Path.Combine(dimensionRoot, subdirName);
            if (!Directory.Exists(dir)) continue;

            string relativeDimRoot = Path.GetRelativePath(sourcePath, dimensionRoot);

            foreach (string regionFile in Directory.GetFiles(dir, "r.*.*.mca"))
            {
                var chunks = new List<(int LocalX, int LocalZ, CompoundTag Chunk, uint Timestamp)>();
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

                string outputRegionPath = Path.Combine(outputPath, relativeDimRoot, subdirName, Path.GetFileName(regionFile));
                RegionFile.WriteRegion(outputRegionPath, chunks);
            }
        }
    }
}
