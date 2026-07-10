using System.Diagnostics;
using System.Text.Json;
using McWorldConverter.Convert;
using McWorldConverter.Inventory;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: McWorldConverter scan <path-to-world>");
    Console.Error.WriteLine("       McWorldConverter convert <path-to-world>");
    return 1;
}

string mode = args[0];
string worldPath = args[1];

switch (mode)
{
    case "scan":
        return await RunScan(worldPath);
    case "convert":
        return RunConvert(worldPath);
    default:
        Console.Error.WriteLine($"Unknown mode '{mode}'. Expected 'scan' or 'convert'.");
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
