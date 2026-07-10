using System.Diagnostics;
using System.Text.Json;
using McWorldConverter.Inventory;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: McWorldConverter <path-to-world>");
    return 1;
}

string worldPath = args[0];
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
    report = WorldInventoryScanner.Scan(worldPath);
    stopwatch.Stop();
    Console.WriteLine($"Scanned '{worldPath}' in {stopwatch.Elapsed:mm\\:ss}.");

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
