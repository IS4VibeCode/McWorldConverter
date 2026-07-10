using System.Diagnostics;
using System.Text.Json;
using McWorldConverter.Convert;
using McWorldConverter.Inventory;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: McWorldConverter scan <path-to-world>");
    Console.Error.WriteLine("       McWorldConverter convert <path-to-world>");
    Console.Error.WriteLine("       McWorldConverter run <source-world> <output-world>");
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
    default:
        Console.Error.WriteLine($"Unknown mode '{mode}'. Expected 'scan', 'convert', or 'run'.");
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
        Console.WriteLine($"  {e.Count,8}  {e.NormalizedPath} [{e.TagType}] = {e.Sample}");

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
        Console.WriteLine($"{unknown.Count} unrecognized shape(s) found; fix the schemas (src/Convert/Schemas) before writing:");
        foreach (ReportEntry e in unknown)
            Console.WriteLine($"  {e.Count,8}  {e.NormalizedPath} [{e.TagType}] = {e.Sample}");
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
    Console.WriteLine();
    Console.WriteLine("What this pass deliberately did NOT do (see CLAUDE.md §6.5's WorldConverter remarks):");
    Console.WriteLine("  - No general block/item/enchantment/potion/trim ID remapping -- needs the target existence");
    Console.WriteLine("    oracle (§6.3), not built yet. Only the explicit substitutions listed above (if any) were applied.");
    Console.WriteLine("  - No trinkets:trinkets / cardinal_components / pehkui:scale_data_types migration to NeoForge attachments.");
    Console.WriteLine("  - No DataPacks repack to pack_format 48.");
    Console.WriteLine("  - poi/ and world/data/*.dat were copied through unvalidated -- no schema exists for them yet");
    Console.WriteLine("    (entities/ IS now walked and validated alongside region/, see Schemas.EntitySchema).");
    Console.WriteLine();
    Console.WriteLine("This is the experiment CLAUDE.md §5 has been flagging as needed: loading this on a real");
    Console.WriteLine("NeoForge 1.21.1 server with --forceUpgrade tells us what DFU actually does with the content");
    Console.WriteLine("above that we haven't touched yet. Errors from that load are exactly the data we want.");

    return 0;
}
