using System.Diagnostics;
using System.Text.Json;
using McWorldConverter.Anvil;
using McWorldConverter.Convert;
using McWorldConverter.Convert.Schemas;
using McWorldConverter.Inventory;
using McWorldConverter.Nbt;
using NoNBT;
using NoNBT.Tags;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: McWorldConverter scan <path-to-world>");
    Console.Error.WriteLine("       McWorldConverter convert <path-to-world>");
    Console.Error.WriteLine("       McWorldConverter run <source-world> <output-world>");
    Console.Error.WriteLine("       McWorldConverter find-entity <path-to-world> <id-substring> [max]");
    Console.Error.WriteLine("       McWorldConverter find-item <path-to-world> <id-substring> [max]");
    return 1;
}

string mode = args[0];

switch (mode)
{
    case "scan":
        return await RunScan(args[1]);
    case "convert":
        return RunConvert(args[1]);
    case "run":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter run <source-world> <output-world>");
            return 1;
        }
        return RunWrite(args[1], args[2]);
    case "find-entity":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter find-entity <path-to-world> <id-substring> [max]");
            return 1;
        }
        return RunFindEntity(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 5);
    case "find-item":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter find-item <path-to-world> <id-substring> [max]");
            return 1;
        }
        return RunFindItem(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 5);
    case "scan-trinkets":
        return RunScanTrinkets(args[1]);
    case "test-player":
        return RunTestPlayer(args[1], args[2]);
    case "dump-player":
        return RunDumpPlayer(args[1], args[2]);
    case "dump-file":
        return RunDumpFile(args[1]);
    case "test-map":
        return RunTestMap(args[1]);
    case "find-blockentity":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter find-blockentity <path-to-world> <id-substring> [max]");
            return 1;
        }
        return RunFindBlockEntity(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 5);
    case "dump-blocks":
        if (args.Length < 8)
        {
            Console.Error.WriteLine("Usage: McWorldConverter dump-blocks <path-to-world> <x1> <y1> <z1> <x2> <y2> <z2> [dimension-substring]");
            return 1;
        }
        return RunDumpBlocks(args[1],
            int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]),
            int.Parse(args[5]), int.Parse(args[6]), int.Parse(args[7]),
            args.Length > 8 ? args[8] : null);
    case "dump-chunk-sections":
        if (args.Length < 4)
        {
            Console.Error.WriteLine("Usage: McWorldConverter dump-chunk-sections <path-to-world> <chunkX> <chunkZ> [minSectionY] [maxSectionY]");
            return 1;
        }
        return RunDumpChunkSections(args[1], int.Parse(args[2]), int.Parse(args[3]),
            args.Length > 4 ? int.Parse(args[4]) : int.MinValue,
            args.Length > 5 ? int.Parse(args[5]) : int.MaxValue);
    case "compare-tracks":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter compare-tracks <source-world> <target-world>");
            return 1;
        }
        return RunCompareTracks(args[1], args[2]);
    case "find-block":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter find-block <path-to-world> <id-substring> [max]");
            return 1;
        }
        return RunFindBlock(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 50);
    default:
        Console.Error.WriteLine($"Unknown mode '{mode}'. Expected 'scan', 'convert', 'run', 'find-entity', or 'find-item'.");
        return 1;
}

async Task<int> RunScan(string world)
{
    string reportPath = Path.Combine(Directory.GetCurrentDirectory(), "world-inventory.json");

    InventoryReport report;
    if (File.Exists(reportPath))
    {
        Console.WriteLine($"Using cached report at '{reportPath}' (delete it to force a rescan).");
        await using FileStream readStream = File.OpenRead(reportPath);
        report = await JsonSerializer.DeserializeAsync<InventoryReport>(readStream)
            ?? throw new InvalidDataException($"'{reportPath}' did not deserialize to a report.");
    }
    else
    {
        var stopwatch = Stopwatch.StartNew();
        report = WorldInventoryScanner.Scan(world);
        stopwatch.Stop();
        Console.WriteLine($"Scanned '{world}' in {stopwatch.Elapsed:mm\\:ss}.");

        var writeOptions = new JsonSerializerOptions { WriteIndented = true };
        await using FileStream writeStream = File.Create(reportPath);
        await JsonSerializer.SerializeAsync(writeStream, report, writeOptions);
        Console.WriteLine($"Report written to '{reportPath}'.");
    }

    Console.WriteLine($"\n== report summary ==");
    Console.WriteLine($"Dimensions scanned:      {report.DimensionsScanned}");
    Console.WriteLine($"Region files scanned:    {report.RegionFilesScanned}");
    Console.WriteLine($"Chunks scanned:          {report.ChunksScanned}");
    Console.WriteLine($"Entities files scanned:  {report.EntitiesFilesScanned}");
    Console.WriteLine($"POI files scanned:       {report.PoiFilesScanned}");
    Console.WriteLine($"Standalone files scanned:{report.StandaloneFilesScanned}");

    void PrintTop(string label, Dictionary<string, long> counts, int take = 15)
    {
        Console.WriteLine($"\n== {label}: {counts.Count} distinct IDs ==");
        foreach ((string id, long n) in counts.OrderByDescending(kv => kv.Value).Take(take))
            Console.WriteLine($"  {n,10}  {id}");
        if (counts.Count > take)
            Console.WriteLine($"  ... and {counts.Count - take} more");
    }

    PrintTop("Blocks", report.Blocks);
    PrintTop("Biomes", report.Biomes);
    PrintTop("Block entities", report.BlockEntities);
    PrintTop("Entities", report.Entities);
    PrintTop("POI types", report.PoiTypes);
    PrintTop("Structures", report.Structures, take: 50);

    Console.WriteLine($"\n== Items: {report.Items.Count} distinct IDs ==");
    foreach ((string id, ItemStat stat) in report.Items.OrderByDescending(kv => kv.Value.TotalCount).Take(15))
        Console.WriteLine($"  {stat.TotalCount,10} across {stat.Occurrences,6} stack(s)  {id}");
    if (report.Items.Count > 15)
        Console.WriteLine($"  ... and {report.Items.Count - 15} more");

    if (report.Errors.Count > 0)
    {
        Console.WriteLine($"\n== Errors: {report.Errors.Count} ==");
        foreach (string error in report.Errors)
            Console.WriteLine($"  {error}");
    }

    return 0;
}

int RunConvert(string world)
{
    var stopwatch = Stopwatch.StartNew();
    ConversionContext ctx = ConversionRunner.Run(world, out string biggestRegionFile);
    stopwatch.Stop();

    Console.WriteLine($"== dry-run conversion pass ({stopwatch.Elapsed:mm\\:ss}) ==");
    Console.WriteLine($"level.dat + all playerdata/*.dat + {Path.GetFileName(biggestRegionFile)} " +
                       $"({new FileInfo(biggestRegionFile).Length / 1024 / 1024} MiB, the largest region file)");
    Console.WriteLine($"Handled (recognized, no action needed or transform applied): {ctx.HandledCount}");

    List<ReportEntry> deferred = ctx.Deferred.ToList();
    List<ReportEntry> unknown = ctx.Unknown.ToList();

    Console.WriteLine($"\n== Deferred: {deferred.Count} distinct shapes (recognized, logic not wired up yet) ==");
    foreach (ReportEntry e in deferred)
        Console.WriteLine($"  {e.Count,8}  {e.NormalizedPath} [{e.TagType}] = {e.Sample}\n{"",10}-> {e.Reason}");

    Console.WriteLine($"\n== Unknown: {unknown.Count} distinct shapes (NOT recognized -- needs a schema entry) ==");
    foreach (ReportEntry e in unknown)
        Console.WriteLine($"  {e.Count,8}  {e.NormalizedPath} [{e.TagType}] = {e.Sample}" +
                           (e.Reason is null ? "" : $"\n{"",10}-> {e.Reason}"));

    return unknown.Count == 0 ? 0 : 2;
}

int RunWrite(string source, string output)
{
    if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    {
        Console.Error.WriteLine($"'{output}' already exists and is not empty. Refusing to overwrite -- " +
                                 "remove it first or pick a different output path.");
        return 1;
    }

    var stopwatch = Stopwatch.StartNew();
    ConversionResult result = WorldConverter.Convert(source, output);
    stopwatch.Stop();

    List<ReportEntry> unknown = result.Validation.Unknown.ToList();
    if (!result.Succeeded)
    {
        Console.WriteLine($"== validation FAILED after {stopwatch.Elapsed:mm\\:ss} -- nothing written ==");
        if (result.FailureReason is { } reason)
        {
            Console.WriteLine(reason);
        }
        else
        {
            Console.WriteLine($"{unknown.Count} unrecognized shape(s) found; fix the schemas (src/Convert/Schemas) before writing:");
            foreach (ReportEntry e in unknown)
                Console.WriteLine($"  {e.Count,8}  {e.NormalizedPath} [{e.TagType}] = {e.Sample}" +
                                   (e.Reason is null ? "" : $"\n{"",10}-> {e.Reason}"));
        }
        return 2;
    }

    List<SubstitutionEntry> substituted = result.Validation.Substituted.ToList();

    Console.WriteLine($"== wrote '{output}' in {stopwatch.Elapsed:mm\\:ss} ==");
    Console.WriteLine($"Validated {result.Validation.HandledCount} handled + {result.Validation.Deferred.Count()} deferred shapes, 0 unknown, across all region files in every discovered dimension.");
    Console.WriteLine();
    Console.WriteLine("What this pass did:");
    Console.WriteLine("  - Byte-copied everything, then overwrote level.dat, every playerdata/*.dat, and every");
    Console.WriteLine("    region file in every discovered dimension with the walked (and possibly substituted) tree.");
    Console.WriteLine("  - Rewrote level.dat's ServerBrands to [\"neoforge\"].");
    if (substituted.Count > 0)
    {
        Console.WriteLine($"  - Applied {substituted.Count} distinct §4a substitution(s):");
        foreach (SubstitutionEntry s in substituted)
            Console.WriteLine($"      {s.Count,8}  {s.NormalizedPath}: \"{s.From}\" -> \"{s.To}\"");
    }
    if (result.Validation.Relocations.Count > 0)
    {
        Console.WriteLine($"  - Relocated {result.Validation.Relocations.Count} orphaned item(s) into the salvage vault");
        Console.WriteLine("    (see salvage_vault_manifest.json in the output world for exactly where each one landed).");
    }
    Console.WriteLine();
    Console.WriteLine("What this pass deliberately did NOT do (see CLAUDE.md §6.5's WorldConverter remarks):");
    Console.WriteLine("  - No general block/item/enchantment/potion/trim ID remapping -- needs the target existence");
    Console.WriteLine("    oracle (§6.3), not built yet. Only the explicit substitutions listed above (if any) were applied.");
    Console.WriteLine("  - trinkets:trinkets -> Curios migration handles back/satchel/pouch/head; chest/cape and");
    Console.WriteLine("    other cardinal_components keys (pehkui:scale_data_types, showmeyourskin, ...) still untouched.");
    Console.WriteLine("  - No DataPacks repack to pack_format 48.");
    Console.WriteLine("  - command_storage_*.dat's own \"contents\" field stays deferred (arbitrary datapack-defined");
    Console.WriteLine("    NBT by design) -- everything else under poi/ and world/data/*.dat IS now walked and");
    Console.WriteLine("    validated (see Schemas.PoiSchema, Schemas.WorldDataSchemas, Schemas.EntitySchema,");
    Console.WriteLine("    Schemas.CreateTracksSchema).");
    Console.WriteLine();
    Console.WriteLine("This is the experiment CLAUDE.md §5 has been flagging as needed: loading this on a real");
    Console.WriteLine("NeoForge 1.21.1 server with --forceUpgrade tells us what DFU actually does with the content");
    Console.WriteLine("above that we haven't touched yet. Errors from that load are exactly the data we want.");

    return 0;
}

/// <summary>
/// Throwaway investigation tool (same shape as the "exhaustive recursive string search" probes used
/// throughout this project's history): walks every entities/*.mca file in every discovered dimension
/// (including nested Passengers), finds the first <paramref name="max"/> top-level entities whose "id"
/// contains <paramref name="idSubstring"/>, and pretty-prints their full NBT tree. Also checks
/// playerdata/*.dat and level.dat's embedded Player field for RootVehicle-nested entities, and region
/// block entities for SpawnData/Bees-nested entities, since a real entity of interest could be hiding
/// in any of those, not just entities/.
/// </summary>
int RunFindEntity(string world, string idSubstring, int max)
{
    int found = 0;

    void Visit(CompoundTag entity, string path)
    {
        if (found >= max) return;
        if (entity.Get<StringTag>("id")?.Value is { } id && id.Contains(idSubstring, StringComparison.OrdinalIgnoreCase))
        {
            found++;
            Console.WriteLine($"== match {found} at {path} (BEFORE) ==");
            NbtDump.Print(entity, 0);
            Console.WriteLine();

            var ctx = new ConversionContext();
            EntitySchema.Entity.Apply(entity, path, ctx);
            Console.WriteLine($"== match {found} at {path} (AFTER transform; {ctx.Unknown.Count()} unknown) ==");
            NbtDump.Print(entity, 0);
            foreach (var u in ctx.Unknown) Console.WriteLine($"  UNKNOWN: {u.NormalizedPath} [{u.TagType}] = {u.Sample}" + (u.Reason is null ? "" : $"\n{"",10}-> {u.Reason}"));
            Console.WriteLine();
        }

        if (entity.Get<ListTag>("Passengers") is { } passengers)
        {
            int i = 0;
            foreach (NbtTag p in passengers)
            {
                if (p is CompoundTag pc) Visit(pc, $"{path}/Passengers[{i}]");
                i++;
            }
        }
    }

    foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
    {
        string entitiesDir = Path.Combine(dimensionRoot, "entities");
        if (!Directory.Exists(entitiesDir)) continue;

        foreach (string regionFile in Directory.GetFiles(entitiesDir, "r.*.*.mca"))
        {
            if (found >= max) break;
            using var region = new RegionFile(regionFile);
            foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
            {
                if (found >= max) break;
                CompoundTag chunk = region.ReadChunk(localX, localZ);
                if (chunk.Get<ListTag>("Entities") is not { } entities) continue;
                int i = 0;
                foreach (NbtTag e in entities)
                {
                    if (e is CompoundTag ec)
                        Visit(ec, $"{Path.GetFileName(regionFile)}[{localX},{localZ}]/Entities[{i}]");
                    i++;
                }
            }
        }
    }

    Console.WriteLine($"Found {found} matching entities (max {max}).");
    return 0;
}

/// <summary>Same investigative purpose as <see cref="RunFindEntity"/>, but for block entities: walks
/// every region file in every dimension looking for a "block_entities" entry whose "id" contains
/// <paramref name="idSubstring"/>, printing its real NBT before/after <see cref="ChunkSchema.BlockEntity"/>.</summary>
int RunFindBlockEntity(string world, string idSubstring, int max)
{
    int found = 0;

    foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
    {
        string regionDir = Path.Combine(dimensionRoot, "region");
        if (!Directory.Exists(regionDir)) continue;

        foreach (string regionFile in Directory.GetFiles(regionDir, "r.*.*.mca"))
        {
            if (found >= max) break;
            using var region = new RegionFile(regionFile);
            foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
            {
                if (found >= max) break;
                CompoundTag chunk = region.ReadChunk(localX, localZ);
                if (chunk.Get<ListTag>("block_entities") is not { } blockEntities) continue;
                int i = 0;
                foreach (NbtTag be in blockEntities)
                {
                    if (found >= max) break;
                    if (be is CompoundTag bec && bec.Get<StringTag>("id")?.Value is { } id
                        && id.Contains(idSubstring, StringComparison.OrdinalIgnoreCase))
                    {
                        found++;
                        string path = $"{Path.GetFileName(regionFile)}[{localX},{localZ}]/block_entities[{i}]";
                        Console.WriteLine($"== match {found} at {path} (BEFORE) ==");
                        NbtDump.Print(bec, 0);
                        Console.WriteLine();

                        var ctx = new ConversionContext();
                        ChunkSchema.BlockEntity.Apply(bec, path, ctx);
                        Console.WriteLine($"== match {found} at {path} (AFTER transform; {ctx.Unknown.Count()} unknown) ==");
                        NbtDump.Print(bec, 0);
                        foreach (var u in ctx.Unknown) Console.WriteLine($"  UNKNOWN: {u.NormalizedPath} [{u.TagType}] = {u.Sample}" + (u.Reason is null ? "" : $"\n{"",10}-> {u.Reason}"));
                        Console.WriteLine();
                    }
                    i++;
                }
            }
        }
    }

    Console.WriteLine($"Found {found} matching block entities (max {max}).");
    return 0;
}

/// <summary>
/// Decodes and prints the real block (palette name + properties) at every non-air position inside a
/// world-space bounding box, straight from a chunk's packed "block_states.data" -- something no other
/// command does (the scanner/schemas only ever handle the block *palette* as a histogram/ID-rewrite
/// target, never resolve "what block is physically at this specific x,y,z"). Built to investigate a
/// real report: a Create curved track disappearing after conversion despite the train still running on
/// it (i.e. the logical create_tracks.dat graph survives; only the placed track blocks themselves are
/// suspect). Uses the standard post-1.16 "no padding" packed long array format (confirmed via CLAUDE.md
/// §6.1's own ByteTag sign gotcha discipline: section "Y" is read as a signed sbyte here too).
/// </summary>
int RunDumpBlocks(string world, int x1, int y1, int z1, int x2, int y2, int z2, string? dimensionSubstring)
{
    int minX = Math.Min(x1, x2), maxX = Math.Max(x1, x2);
    int minY = Math.Min(y1, y2), maxY = Math.Max(y1, y2);
    int minZ = Math.Min(z1, z2), maxZ = Math.Max(z1, z2);

    int minChunkX = minX >> 4, maxChunkX = maxX >> 4;
    int minChunkZ = minZ >> 4, maxChunkZ = maxZ >> 4;

    string worldFull = Path.GetFullPath(world.TrimEnd('/', '\\'));
    foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
    {
        string dimLabel = Path.GetFullPath(dimensionRoot.TrimEnd('/', '\\')) == worldFull
            ? "overworld" : Path.GetFileName(dimensionRoot.TrimEnd('/', '\\'));

        if (dimensionSubstring is not null && !dimLabel.Contains(dimensionSubstring, StringComparison.OrdinalIgnoreCase))
            continue;

        string regionDir = Path.Combine(dimensionRoot, "region");
        if (!Directory.Exists(regionDir)) continue;

        foreach (string regionFile in Directory.GetFiles(regionDir, "r.*.*.mca"))
        {
            using var region = new RegionFile(regionFile);
            foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
            {
                int chunkX = region.RegionX * 32 + localX;
                int chunkZ = region.RegionZ * 32 + localZ;
                if (chunkX < minChunkX || chunkX > maxChunkX || chunkZ < minChunkZ || chunkZ > maxChunkZ) continue;

                CompoundTag chunk = region.ReadChunk(localX, localZ);
                if (chunk.Get<ListTag>("sections") is not { } sections) continue;

                foreach (CompoundTag section in sections.OfType<CompoundTag>())
                {
                    if (section.Get<ByteTag>("Y") is not { } yTag) continue;
                    int sectionBaseY = unchecked((sbyte)yTag.Value) * 16;
                    if (sectionBaseY + 15 < minY || sectionBaseY > maxY) continue;

                    if (section.Get<CompoundTag>("block_states") is not { } blockStates) continue;
                    if (blockStates.Get<ListTag>("palette") is not { } palette) continue;

                    var names = new (string Name, string? Properties)[palette.Count];
                    int pi = 0;
                    foreach (CompoundTag entry in palette.OfType<CompoundTag>())
                    {
                        string name = entry.Get<StringTag>("Name")?.Value ?? "?";
                        string? props = null;
                        if (entry.Get<CompoundTag>("Properties") is { } p && p.Count > 0)
                        {
                            var parts = new List<string>();
                            foreach ((string pk, NbtTag pv) in p) parts.Add($"{pk}={(pv as StringTag)?.Value}[{pv.GetType().Name}]");
                            props = string.Join(",", parts);
                        }
                        names[pi++] = (name, props);
                    }

                    long[]? data = blockStates.Get<LongArrayTag>("data")?.Value;
                    int bits = Math.Max(4, (int)Math.Ceiling(Math.Log2(Math.Max(1, palette.Count))));
                    int blocksPerLong = 64 / bits;
                    long mask = (1L << bits) - 1;

                    for (int y = 0; y < 16; y++)
                    {
                        int wy = sectionBaseY + y;
                        if (wy < minY || wy > maxY) continue;
                        for (int z = 0; z < 16; z++)
                        {
                            int wz = chunkZ * 16 + z;
                            if (wz < minZ || wz > maxZ) continue;
                            for (int x = 0; x < 16; x++)
                            {
                                int wx = chunkX * 16 + x;
                                if (wx < minX || wx > maxX) continue;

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

                                if (paletteIndex < 0 || paletteIndex >= names.Length) continue;
                                (string name, string? props) = names[paletteIndex];
                                if (name == "minecraft:air") continue;
                                Console.WriteLine($"[{dimLabel,10}] ({wx,5},{wy,3},{wz,5})  idx={paletteIndex,2}  {name}" + (props is null ? "" : $"  [{props}]"));
                            }
                        }
                    }
                }
            }
        }
    }

    return 0;
}

/// <summary>
/// The "where is this block" counterpart to <see cref="RunDumpBlocks"/>: instead of decoding a known
/// bounding box, scans every section of every chunk in every dimension and reports the world position
/// of every placed block whose palette name contains the given substring. Neither the world inventory
/// scanner (histogram counts only, no positions) nor <c>find-blockentity</c> (block ENTITIES only --
/// a plain block with no persisted data, like a chair or pressure plate, has no block entity at all)
/// can answer "where is this specific block" -- this fills that gap. Reuses the identical packed
/// block_states.data decode as RunDumpBlocks.
/// </summary>
int RunFindBlock(string world, string idSubstring, int max)
{
    int found = 0;
    string worldFull = Path.GetFullPath(world.TrimEnd('/', '\\'));

    foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
    {
        if (found >= max) break;
        string dimLabel = Path.GetFullPath(dimensionRoot.TrimEnd('/', '\\')) == worldFull
            ? "overworld" : Path.GetFileName(dimensionRoot.TrimEnd('/', '\\'));

        string regionDir = Path.Combine(dimensionRoot, "region");
        if (!Directory.Exists(regionDir)) continue;

        foreach (string regionFile in Directory.GetFiles(regionDir, "r.*.*.mca"))
        {
            if (found >= max) break;
            using var region = new RegionFile(regionFile);
            foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
            {
                if (found >= max) break;
                int chunkX = region.RegionX * 32 + localX;
                int chunkZ = region.RegionZ * 32 + localZ;

                CompoundTag chunk = region.ReadChunk(localX, localZ);
                if (chunk.Get<ListTag>("sections") is not { } sections) continue;

                foreach (CompoundTag section in sections.OfType<CompoundTag>())
                {
                    if (found >= max) break;
                    if (section.Get<ByteTag>("Y") is not { } yTag) continue;
                    int sectionBaseY = unchecked((sbyte)yTag.Value) * 16;

                    if (section.Get<CompoundTag>("block_states") is not { } blockStates) continue;
                    if (blockStates.Get<ListTag>("palette") is not { } palette) continue;

                    var names = new (string Name, string? Properties)[palette.Count];
                    int pi = 0;
                    bool anyMatch = false;
                    foreach (CompoundTag entry in palette.OfType<CompoundTag>())
                    {
                        string name = entry.Get<StringTag>("Name")?.Value ?? "?";
                        if (name.Contains(idSubstring, StringComparison.OrdinalIgnoreCase)) anyMatch = true;
                        string? props = null;
                        if (entry.Get<CompoundTag>("Properties") is { } p && p.Count > 0)
                        {
                            var parts = new List<string>();
                            foreach ((string pk, NbtTag pv) in p) parts.Add($"{pk}={(pv as StringTag)?.Value}");
                            props = string.Join(",", parts);
                        }
                        names[pi++] = (name, props);
                    }
                    if (!anyMatch) continue; // this section's palette has no matching block at all

                    long[]? data = blockStates.Get<LongArrayTag>("data")?.Value;
                    int bits = Math.Max(4, (int)Math.Ceiling(Math.Log2(Math.Max(1, palette.Count))));
                    int blocksPerLong = 64 / bits;
                    long mask = (1L << bits) - 1;

                    for (int y = 0; y < 16 && found < max; y++)
                    {
                        for (int z = 0; z < 16 && found < max; z++)
                        {
                            for (int x = 0; x < 16 && found < max; x++)
                            {
                                int paletteIndex;
                                if (data is null)
                                {
                                    paletteIndex = 0;
                                }
                                else
                                {
                                    int i = (y * 16 + z) * 16 + x;
                                    int longIndex = i / blocksPerLong;
                                    int bitOffset = (i % blocksPerLong) * bits;
                                    if (longIndex >= data.Length) continue;
                                    paletteIndex = (int)((data[longIndex] >> bitOffset) & mask);
                                }

                                if (paletteIndex < 0 || paletteIndex >= names.Length) continue;
                                (string name, string? props) = names[paletteIndex];
                                if (!name.Contains(idSubstring, StringComparison.OrdinalIgnoreCase)) continue;

                                found++;
                                int wx = chunkX * 16 + x, wy = sectionBaseY + y, wz = chunkZ * 16 + z;
                                Console.WriteLine($"[{dimLabel,10}] ({wx,6},{wy,4},{wz,6})  {name}" + (props is null ? "" : $"  [{props}]"));
                            }
                        }
                    }
                }
            }
        }
    }

    Console.WriteLine($"Found {found} matching blocks (max {max}).");
    return 0;
}

/// <summary>
/// Prints the raw palette (in list order, with index) and packed "data" array length/bit-width for a
/// single chunk's sections, without decoding individual positions -- built alongside
/// <see cref="RunDumpBlocks"/> to check whether a chunk's block palette itself changed shape (size,
/// order) between a source world and its converted output, which would silently invalidate every
/// position's packed index even though "data" itself is passed through byte-for-byte (see
/// ChunkSchema.BlockStates' own doc comment: "repacking ... is separate from key recognition" -- this
/// command exists to check whether that assumption (palette never changes shape) actually holds).
/// </summary>
int RunDumpChunkSections(string world, int chunkX, int chunkZ, int minSectionY, int maxSectionY)
{
    int regionX = chunkX >> 5, regionZ = chunkZ >> 5;
    int localX = chunkX - regionX * 32, localZ = chunkZ - regionZ * 32;

    foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
    {
        string regionFile = Path.Combine(dimensionRoot, "region", $"r.{regionX}.{regionZ}.mca");
        if (!File.Exists(regionFile)) continue;

        using var region = new RegionFile(regionFile);
        if (!region.HasChunk(localX, localZ)) continue;

        Console.WriteLine($"== {Path.GetFileName(dimensionRoot.TrimEnd('/', '\\'))} chunk ({chunkX},{chunkZ}) in {Path.GetFileName(regionFile)}[{localX},{localZ}] ==");
        CompoundTag chunk = region.ReadChunk(localX, localZ);
        if (chunk.Get<ListTag>("sections") is not { } sections) continue;

        foreach (CompoundTag section in sections.OfType<CompoundTag>())
        {
            if (section.Get<ByteTag>("Y") is not { } yTag) continue;
            int sectionY = unchecked((sbyte)yTag.Value);
            if (sectionY < minSectionY || sectionY > maxSectionY) continue;

            if (section.Get<CompoundTag>("block_states") is not { } blockStates) continue;
            if (blockStates.Get<ListTag>("palette") is not { } palette) continue;

            long[]? data = blockStates.Get<LongArrayTag>("data")?.Value;
            int bits = Math.Max(4, (int)Math.Ceiling(Math.Log2(Math.Max(1, palette.Count))));
            Console.WriteLine($"-- section Y={sectionY} (blocks y={sectionY * 16}..{sectionY * 16 + 15}): palette.Count={palette.Count}, bits={bits}, data.Length={data?.Length.ToString() ?? "null (uniform)"}");
            if (data is not null) Console.WriteLine("     data=" + string.Join(",", data));
            int idx = 0;
            foreach (CompoundTag entry in palette.OfType<CompoundTag>())
            {
                string name = entry.Get<StringTag>("Name")?.Value ?? "?";
                string? props = null;
                if (entry.Get<CompoundTag>("Properties") is { } p && p.Count > 0)
                {
                    var parts = new List<string>();
                    foreach ((string pk, NbtTag pv) in p) parts.Add($"{pk}={(pv as StringTag)?.Value}[{pv.GetType().Name}]");
                    props = string.Join(",", parts);
                }
                Console.WriteLine($"     [{idx}] {name}" + (props is null ? "" : $"  [{props}]"));
                idx++;
            }
        }
        Console.WriteLine();
    }

    return 0;
}

/// <summary>
/// Scans every "create:track" block entity in two worlds (matched by dimension + exact x/y/z, since
/// placed blocks don't move between a source world and its converted/loaded counterpart) and checks
/// whether each track's real per-connection geometry survived. The real shape, confirmed by direct
/// inspection (an earlier version of this tool wrongly treated "X"/"Y"/"Z"/"Pos" as top-level fields on
/// the block entity itself -- they are NOT; see CLAUDE.md §6.5.37/§6.5.38 for the correction): each
/// block entity has a <c>Connections</c> list (one entry per neighboring track edge, so up to 2 for an
/// ordinary track), and each connection has a <c>Positions</c> list of exactly 2 entries, each either
/// <c>{X,Y,Z}</c> (source, three scalar Ints) or <c>{Pos: IntArray[3]}</c> (target). Everything else in
/// a connection (<c>Starts</c>/<c>Normals</c>/<c>Axes</c>/<c>Material</c>/<c>Girder</c>/<c>ShiftDown</c>/
/// <c>Primary</c>) is stable across the version boundary, confirmed identical in every case checked so
/// far -- so those fields are used as a connection's own "identity" to match source connections to their
/// target counterpart, independently of list order, before comparing just the <c>Positions</c> data.
/// <list type="bullet">
/// <item>OK -- a target connection with matching identity exists, and its Positions match the source's
/// X/Y/Z exactly.</item>
/// <item>POSITION FAULT -- matched by identity, but the position values differ (most commonly zeroed to
/// [0,0,0] while the source value wasn't all-zero) -- the real per-connection data-loss bug.</item>
/// <item>CONNECTION MISSING -- no target connection has a matching identity at all -- the whole edge
/// was dropped from the list, not just its position data.</item>
/// <item>EXTRA CONNECTION -- a target connection identity has no source counterpart -- seen after a
/// manual re-place added a freshly-correct connection without removing the old broken one, leaving two
/// connections with the same geometry, one correct and one still zeroed.</item>
/// </list>
/// </summary>
int RunCompareTracks(string sourceWorld, string targetWorld)
{
    string FormatDouble(NbtTag? t) => t is DoubleTag d ? d.Value.ToString("R") : "?";

    string VectorTripleKey(ListTag? list)
    {
        if (list is null) return "none";
        var parts = new List<string>();
        foreach (NbtTag el in list)
        {
            if (el is not CompoundTag c || c.Get<ListTag>("V") is not { } v) { parts.Add("?"); continue; }
            var coords = new List<string>();
            foreach (NbtTag comp in v) coords.Add(FormatDouble(comp));
            parts.Add(string.Join(",", coords));
        }
        return string.Join("|", parts);
    }

    string ConnectionIdentity(CompoundTag conn)
    {
        string material = conn.Get<StringTag>("Material")?.Value ?? "?";
        string girder = conn.Get<ByteTag>("Girder")?.Value.ToString() ?? "?";
        string shiftDown = conn.Get<ByteTag>("ShiftDown")?.Value.ToString() ?? "?";
        string primary = conn.Get<ByteTag>("Primary")?.Value.ToString() ?? "?";
        string starts = VectorTripleKey(conn.Get<ListTag>("Starts"));
        string normals = VectorTripleKey(conn.Get<ListTag>("Normals"));
        string axes = VectorTripleKey(conn.Get<ListTag>("Axes"));
        return $"{material}/{girder}/{shiftDown}/{primary}/{starts}/{normals}/{axes}";
    }

    ((int X, int Y, int Z)[] Positions, bool Migrated)? ConnectionPositions(CompoundTag conn)
    {
        if (conn.Get<ListTag>("Positions") is not { } positions) return null;
        var result = new List<(int, int, int)>();
        bool anyMigrated = false;
        foreach (NbtTag posTag in positions)
        {
            if (posTag is not CompoundTag posC) return null;
            if (posC.Get<IntArrayTag>("Pos") is { Value.Length: 3 } arr)
            {
                result.Add((arr.Value[0], arr.Value[1], arr.Value[2]));
                anyMigrated = true;
            }
            else if (posC.Get<IntTag>("X") is { } x && posC.Get<IntTag>("Y") is { } y && posC.Get<IntTag>("Z") is { } z)
                result.Add((x.Value, y.Value, z.Value));
            else
                return null;
        }
        return (result.ToArray(), anyMigrated);
    }

    var sourceTracks = new Dictionary<(string Dim, int X, int Y, int Z), List<(string Identity, (int, int, int)[] Positions, bool Migrated)>>();
    var targetTracks = new Dictionary<(string Dim, int X, int Y, int Z), List<(string Identity, (int, int, int)[] Positions, bool Migrated)>>();

    void Scan(string world, Dictionary<(string, int, int, int), List<(string, (int, int, int)[], bool)>> into)
    {
        string worldFull = Path.GetFullPath(world.TrimEnd('/', '\\'));
        foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
        {
            string dimLabel = Path.GetFullPath(dimensionRoot.TrimEnd('/', '\\')) == worldFull
                ? "overworld" : Path.GetRelativePath(world, dimensionRoot);

            string regionDir = Path.Combine(dimensionRoot, "region");
            if (!Directory.Exists(regionDir)) continue;

            foreach (string regionFile in Directory.GetFiles(regionDir, "r.*.*.mca"))
            {
                using var region = new RegionFile(regionFile);
                foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                {
                    CompoundTag chunk = region.ReadChunk(localX, localZ);
                    if (chunk.Get<ListTag>("block_entities") is not { } blockEntities) continue;

                    foreach (NbtTag be in blockEntities)
                    {
                        if (be is not CompoundTag bec) continue;
                        if (bec.Get<StringTag>("id")?.Value != "create:track") continue;
                        if (bec.Get<IntTag>("x") is not { } xt || bec.Get<IntTag>("y") is not { } yt || bec.Get<IntTag>("z") is not { } zt) continue;
                        if (bec.Get<ListTag>("Connections") is not { } connections) continue;

                        var key = (dimLabel, xt.Value, yt.Value, zt.Value);
                        var list = new List<(string, (int, int, int)[], bool)>();
                        foreach (NbtTag connTag in connections)
                        {
                            if (connTag is not CompoundTag conn) continue;
                            var posResult = ConnectionPositions(conn);
                            if (posResult is null) continue;
                            (var positions, bool migrated) = posResult.Value;
                            list.Add((ConnectionIdentity(conn), positions, migrated));
                        }
                        into[key] = list;
                    }
                }
            }
        }
    }

    Console.WriteLine($"Scanning source '{sourceWorld}' for create:track block entities...");
    Scan(sourceWorld, sourceTracks);
    Console.WriteLine($"  found {sourceTracks.Count} track positions.");

    Console.WriteLine($"Scanning target '{targetWorld}' for create:track block entities...");
    Scan(targetWorld, targetTracks);
    Console.WriteLine($"  found {targetTracks.Count} track positions.");

    int okMigrated = 0, okUnmigrated = 0, positionFault = 0, connectionMissing = 0, extraConnection = 0, missingPositionInTarget = 0;
    var issues = new List<string>();

    foreach ((var key, List<(string Identity, (int, int, int)[] Positions, bool Migrated)> srcConns) in sourceTracks)
    {
        if (!targetTracks.TryGetValue(key, out List<(string Identity, (int, int, int)[] Positions, bool Migrated)>? tgtConns))
        {
            missingPositionInTarget++;
            continue;
        }

        var tgtByIdentity = tgtConns.ToLookup(c => c.Identity);
        var matchedTargetIdentities = new HashSet<string>();

        foreach ((string identity, (int, int, int)[] srcPositions, bool _) in srcConns)
        {
            var candidates = tgtByIdentity[identity].ToList();
            if (candidates.Count == 0)
            {
                connectionMissing++;
                issues.Add($"[{key.Dim}] ({key.X},{key.Y},{key.Z}) CONNECTION MISSING -- no target connection matches identity {identity}");
                continue;
            }

            matchedTargetIdentities.Add(identity);
            (string, (int, int, int)[] Positions, bool Migrated) match = candidates[0];
            bool same = srcPositions.Length == match.Positions.Length
                        && srcPositions.Zip(match.Positions).All(p => p.First == p.Second);
            if (same)
            {
                if (match.Migrated) okMigrated++; else okUnmigrated++;
            }
            else
            {
                positionFault++;
                string srcStr = string.Join(";", srcPositions.Select(p => $"({p.Item1},{p.Item2},{p.Item3})"));
                string tgtStr = string.Join(";", match.Positions.Select(p => $"({p.Item1},{p.Item2},{p.Item3})"));
                issues.Add($"[{key.Dim}] ({key.X},{key.Y},{key.Z}) POSITION FAULT (target migrated={match.Migrated}) -- source Positions=[{srcStr}] target Positions=[{tgtStr}]");
            }
        }

        foreach (string tgtIdentity in tgtConns.Select(c => c.Identity).Distinct())
        {
            if (matchedTargetIdentities.Contains(tgtIdentity)) continue;
            if (srcConns.Any(c => c.Identity == tgtIdentity)) continue; // already counted as OK/fault above
            extraConnection++;
            issues.Add($"[{key.Dim}] ({key.X},{key.Y},{key.Z}) EXTRA CONNECTION -- target has a connection with no source counterpart: {tgtIdentity}");
        }
    }

    Console.WriteLine();
    Console.WriteLine("== compare-tracks summary ==");
    Console.WriteLine($"  OK, migrated (target has Pos, correctly matches source):  {okMigrated}");
    Console.WriteLine($"  OK, unmigrated (target chunk never loaded on server yet): {okUnmigrated}");
    Console.WriteLine($"  POSITION FAULT (matched, positions differ):               {positionFault}");
    Console.WriteLine($"  CONNECTION MISSING (whole edge dropped):                  {connectionMissing}");
    Console.WriteLine($"  EXTRA CONNECTION (no source counterpart):                 {extraConnection}");
    Console.WriteLine($"  Track position missing from target entirely:             {missingPositionInTarget}");
    Console.WriteLine();
    if (issues.Count > 0)
    {
        Console.WriteLine("== issues ==");
        foreach (string i in issues) Console.WriteLine("  " + i);
    }

    return 0;
}

/// <summary>
/// Same investigative purpose as <see cref="RunFindItem"/>'s entity sibling, but for item stacks:
/// walks level.dat, playerdata/*.dat, and every region/entities file in every dimension, using the
/// same structural "id string + Count byte" item-stack detection as
/// <see cref="McWorldConverter.Inventory.WorldInventoryScanner"/> (so it finds nested shulker boxes,
/// Inmis/Satchel container contents, etc. without needing to know each mod's specific field names up
/// front), and pretty-prints the full compound (including its "tag") for the first
/// <paramref name="max"/> matches whose "id" contains <paramref name="idSubstring"/>.
/// </summary>
int RunFindItem(string world, string idSubstring, int max)
{
    int found = 0;

    void WalkForItems(NbtTag tag, string path)
    {
        if (found >= max) return;
        switch (tag)
        {
            case CompoundTag compound:
                if (compound.Get<StringTag>("id")?.Value is { } itemId && compound.ContainsKey("Count") &&
                    itemId.Contains(idSubstring, StringComparison.OrdinalIgnoreCase))
                {
                    found++;
                    Console.WriteLine($"== match {found} ({itemId}) at {path} (BEFORE) ==");
                    NbtDump.Print(compound, 0);
                    Console.WriteLine();

                    var ctx = new ConversionContext();
                    ItemSchemas.ItemStack.Apply(compound, path, ctx);
                    Console.WriteLine($"== match {found} ({itemId}) at {path} (AFTER transform; {ctx.Unknown.Count()} unknown) ==");
                    NbtDump.Print(compound, 0);
                    foreach (var u in ctx.Unknown) Console.WriteLine($"  UNKNOWN: {u.NormalizedPath} [{u.TagType}] = {u.Sample}" + (u.Reason is null ? "" : $"\n{"",10}-> {u.Reason}"));
                    Console.WriteLine();
                }

                foreach ((string key, NbtTag child) in compound)
                {
                    if (found >= max) return;
                    WalkForItems(child, $"{path}/{key}");
                }
                break;

            case ListTag list:
                int i = 0;
                foreach (NbtTag element in list)
                {
                    if (found >= max) return;
                    WalkForItems(element, $"{path}[{i}]");
                    i++;
                }
                break;
        }
    }

    CompoundTag levelRoot = NbtIo.LoadFile(Path.Combine(world, "level.dat"));
    WalkForItems(levelRoot, "level.dat");

    string playerDataDir = Path.Combine(world, "playerdata");
    if (Directory.Exists(playerDataDir))
    {
        foreach (string file in Directory.GetFiles(playerDataDir, "*.dat"))
        {
            if (found >= max) break;
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out _)) continue;
            WalkForItems(NbtIo.LoadFile(file), $"playerdata/{Path.GetFileName(file)}");
        }
    }

    foreach (string dimensionRoot in ConversionRunner.DiscoverDimensionRoots(world))
    {
        foreach (string subdirName in new[] { "region", "entities" })
        {
            if (found >= max) break;
            string dir = Path.Combine(dimensionRoot, subdirName);
            if (!Directory.Exists(dir)) continue;

            foreach (string regionFile in Directory.GetFiles(dir, "r.*.*.mca"))
            {
                if (found >= max) break;
                using var region = new RegionFile(regionFile);
                foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                {
                    if (found >= max) break;
                    CompoundTag chunk = region.ReadChunk(localX, localZ);
                    WalkForItems(chunk, $"{subdirName}/{Path.GetFileName(regionFile)}[{localX},{localZ}]");
                }
            }
        }
    }

    Console.WriteLine($"Found {found} matching items (max {max}).");
    return 0;
}

/// <summary>
/// Investigative probe for the Trinkets->Curios slot migration: walks every playerdata/*.dat file's
/// cardinal_components/trinkets:trinkets map and tallies every distinct (group, slot, item id) tuple
/// found, across the whole world. Used to ground the migration's slot-mapping table in real occupancy
/// data rather than the smaller sample CLAUDE.md's own history happened to record.
/// </summary>
int RunScanTrinkets(string world)
{
    var tally = new Dictionary<(string Group, string Slot, string ItemId), int>();
    var perPlayerSlots = new Dictionary<string, HashSet<(string Group, string Slot)>>();

    string playerDataDir = Path.Combine(world, "playerdata");
    if (Directory.Exists(playerDataDir))
    {
        foreach (string file in Directory.GetFiles(playerDataDir, "*.dat"))
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out _)) continue;
            CompoundTag player = NbtIo.LoadFile(file);
            if (player.Get<CompoundTag>("cardinal_components")?.Get<CompoundTag>("trinkets:trinkets") is not { } trinkets) continue;

            foreach ((string groupName, NbtTag groupValue) in trinkets)
            {
                if (groupValue is not CompoundTag slots) continue;
                foreach ((string slotName, NbtTag slotValue) in slots)
                {
                    if (slotValue is not CompoundTag slotCompound || slotCompound.Get<ListTag>("Items") is not { } items) continue;
                    foreach (NbtTag item in items)
                    {
                        if (item is not CompoundTag itemCompound) continue;
                        string? id = itemCompound.Get<StringTag>("id")?.Value;
                        if (id is null or "minecraft:air") continue;
                        var key = (groupName, slotName, id);
                        tally[key] = tally.GetValueOrDefault(key) + 1;
                        string playerFile = Path.GetFileName(file);
                        if (!perPlayerSlots.TryGetValue(playerFile, out HashSet<(string, string)>? set))
                            perPlayerSlots[playerFile] = set = new HashSet<(string, string)>();
                        set.Add((groupName, slotName));
                    }
                }
            }
        }
    }

    foreach (var kv in tally.OrderBy(kv => kv.Key.Group).ThenBy(kv => kv.Key.Slot).ThenByDescending(kv => kv.Value))
        Console.WriteLine($"{kv.Value,6}  {kv.Key.Group}/{kv.Key.Slot}  {kv.Key.ItemId}");

    Console.WriteLine($"\n{tally.Count} distinct (group, slot, item) tuples.");

    // Which real players have more than one occupied (group, slot) -- surfaces slot-collision risk
    // when two source-side groups/slots are candidates for migrating into the same target Curios slot.
    Console.WriteLine("\nPer-player occupied (group, slot) sets (only players with 2+ shown):");
    foreach ((string playerFile, HashSet<(string Group, string Slot)> slots) in perPlayerSlots)
    {
        if (slots.Count < 2) continue;
        Console.WriteLine($"  {playerFile}: {string.Join(", ", slots.Select(s => $"{s.Group}/{s.Slot}"))}");
    }
    return 0;
}

/// <summary>Runs one real playerdata/*.dat file through PlayerDataSchema.Root.Apply and dumps the
/// NeoForgeData/cardinal_components portions before and after, plus the validation report -- used to
/// directly verify the Trinkets-&gt;Curios migration against real world content without a full run.</summary>
int RunTestPlayer(string world, string fileName)
{
    string path = Path.Combine(world, "playerdata", fileName);
    CompoundTag player = NbtIo.LoadFile(path);

    Console.WriteLine("== BEFORE ==");
    if (player.Get<CompoundTag>("cardinal_components") is { } before) NbtDump.Print(before, 1);
    Console.WriteLine();

    var ctx = new ConversionContext();
    PlayerDataSchema.Root.Apply(player, "playerdata", ctx);

    Console.WriteLine("== AFTER: neoforge:attachments ==");
    if (player.Get<CompoundTag>("neoforge:attachments") is { } neo) NbtDump.Print(neo, 1);
    Console.WriteLine("== AFTER: cardinal_components ==");
    if (player.Get<CompoundTag>("cardinal_components") is { } after) NbtDump.Print(after, 1);

    Console.WriteLine($"\nHandled={ctx.HandledCount} Deferred={ctx.Deferred.Count()} Unknown={ctx.Unknown.Count()} Substituted={ctx.Substituted.Count()}");
    foreach (var u in ctx.Unknown) Console.WriteLine($"  UNKNOWN: {u.NormalizedPath} [{u.TagType}] = {u.Sample}" + (u.Reason is null ? "" : $"\n{"",10}-> {u.Reason}"));
    foreach (var s in ctx.Substituted.Where(s => s.NormalizedPath.Contains("trinkets") || s.NormalizedPath.Contains("curios")))
        Console.WriteLine($"  SUBSTITUTED ({s.Count}x): {s.NormalizedPath}: {s.From} -> {s.To}");

    return 0;
}

/// <summary>Dumps a playerdata/*.dat file's full raw NBT tree, unmodified -- for inspecting real
/// target-side reference data (e.g. world_neoforge_sample) directly, not running any schema over it.</summary>
int RunDumpPlayer(string world, string fileName)
{
    CompoundTag player = NbtIo.LoadFile(Path.Combine(world, "playerdata", fileName));
    NbtDump.Print(player, 0);
    return 0;
}

/// <summary>Dumps any standalone compressed NBT file's full raw tree, unmodified -- e.g. a
/// world/data/*.dat file whose path isn't playerdata-specific like RunDumpPlayer's.</summary>
int RunDumpFile(string path)
{
    CompoundTag root = NbtIo.LoadFile(path);
    NbtDump.Print(root, 0);
    return 0;
}

int RunTestMap(string path)
{
    CompoundTag root = NbtIo.LoadFile(path);
    Console.WriteLine("== BEFORE ==");
    NbtDump.Print(root, 0);
    Console.WriteLine();

    var ctx = new ConversionContext();
    MapDataSchema.Root.Apply(root, path, ctx);

    Console.WriteLine($"== AFTER ({ctx.Unknown.Count()} unknown) ==");
    NbtDump.Print(root, 0);
    foreach (var u in ctx.Unknown) Console.WriteLine($"  UNKNOWN: {u.NormalizedPath} [{u.TagType}] = {u.Sample}" + (u.Reason is null ? "" : $"\n{"",10}-> {u.Reason}"));
    return 0;
}

static class NbtDump
{
    public static void Print(NbtTag tag, int depth)
    {
        string indent = new string(' ', depth * 2);
        switch (tag)
        {
            case CompoundTag c:
                foreach ((string key, NbtTag value) in c)
                {
                    if (value is CompoundTag or ListTag)
                    {
                        Console.WriteLine($"{indent}{key}:");
                        Print(value, depth + 1);
                    }
                    else
                    {
                        Console.WriteLine($"{indent}{key}: {Describe(value)}");
                    }
                }
                break;
            case ListTag l:
                int i = 0;
                foreach (NbtTag element in l)
                {
                    if (element is CompoundTag or ListTag)
                    {
                        Console.WriteLine($"{indent}[{i}]:");
                        Print(element, depth + 1);
                    }
                    else
                    {
                        Console.WriteLine($"{indent}[{i}]: {Describe(element)}");
                    }
                    i++;
                }
                break;
            default:
                Console.WriteLine($"{indent}{Describe(tag)}");
                break;
        }
    }

    private static string Describe(NbtTag tag) => tag switch
    {
        StringTag s => $"\"{s.Value}\"",
        ByteTag b => $"{b.Value}b",
        ShortTag sh => $"{sh.Value}s",
        IntTag n => n.Value.ToString(),
        LongTag lo => $"{lo.Value}L",
        FloatTag f => $"{f.Value}f",
        DoubleTag d => $"{d.Value}d",
        ByteArrayTag ba => $"ByteArray[{ba.Value.Length}]",
        IntArrayTag ia => $"IntArray[{ia.Value.Length}] = [{string.Join(",", ia.Value)}]",
        LongArrayTag la => $"LongArray[{la.Value.Length}]",
        _ => tag.ToString() ?? "",
    };
}
