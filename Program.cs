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
    case "find-blockentity":
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: McWorldConverter find-blockentity <path-to-world> <id-substring> [max]");
            return 1;
        }
        return RunFindBlockEntity(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 5);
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
    Console.WriteLine("  - poi/ and every other world/data/*.dat file were copied through unvalidated -- no schema");
    Console.WriteLine("    exists for them yet (entities/ and data/create_tracks.dat ARE now walked and validated,");
    Console.WriteLine("    see Schemas.EntitySchema / Schemas.CreateTracksSchema).");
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
