using McWorldConverter.Anvil;
using McWorldConverter.Nbt;
using NoNBT.Tags;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: McWorldConverter <path-to-world>");
    return 1;
}

string worldPath = args[0];

string levelDatPath = Path.Combine(worldPath, "level.dat");
CompoundTag level = NbtIo.LoadFile(levelDatPath).Get<CompoundTag>("Data")
    ?? throw new InvalidDataException($"'{levelDatPath}' has no top-level 'Data' compound.");

Console.WriteLine("== level.dat ==");
Console.WriteLine($"LevelName:    {level.Get<StringTag>("LevelName")?.Value}");
Console.WriteLine($"DataVersion:  {level.Get<IntTag>("DataVersion")?.Value}");
Console.WriteLine($"Version.Name: {level.Get<CompoundTag>("Version")?.Get<StringTag>("Name")?.Value}");
string[] serverBrands = level.Get<ListTag>("ServerBrands")?.OfType<StringTag>().Select(t => t.Value).ToArray() ?? [];
Console.WriteLine($"ServerBrands: [{string.Join(", ", serverBrands)}]");

string regionDir = Path.Combine(worldPath, "region");
if (!Directory.Exists(regionDir))
{
    Console.WriteLine($"\nNo region/ directory at '{regionDir}'; skipping chunk scan.");
    return 0;
}

Console.WriteLine("\n== region/ scan ==");
string[] regionFiles = Directory.GetFiles(regionDir, "r.*.*.mca");
Console.WriteLine($"Region files: {regionFiles.Length}");

var totalChunks = 0;
CompoundTag? sampleChunk = null;
string? sampleRegionFile = null;
(int LocalX, int LocalZ) sampleCoords = default;

foreach (string regionFile in regionFiles)
{
    using var region = new RegionFile(regionFile);
    foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
    {
        totalChunks++;
        if (sampleChunk == null)
        {
            sampleChunk = region.ReadChunk(localX, localZ);
            sampleRegionFile = Path.GetFileName(regionFile);
            sampleCoords = (localX, localZ);
        }
    }
}

Console.WriteLine($"Total chunks present (header scan): {totalChunks}");

if (sampleChunk == null)
{
    Console.WriteLine("No chunks found to sample.");
    return 0;
}

Console.WriteLine($"\n== sample chunk: {sampleRegionFile} local ({sampleCoords.LocalX},{sampleCoords.LocalZ}) ==");
Console.WriteLine($"DataVersion: {sampleChunk.Get<IntTag>("DataVersion")?.Value}");
Console.WriteLine($"xPos/zPos:   {sampleChunk.Get<IntTag>("xPos")?.Value}, {sampleChunk.Get<IntTag>("zPos")?.Value}");
Console.WriteLine($"Status:      {sampleChunk.Get<StringTag>("Status")?.Value}");

ListTag? sections = sampleChunk.Get<ListTag>("sections");
Console.WriteLine($"Sections:    {sections?.Count ?? 0}");

CompoundTag? sectionWithPalette = sections?.OfType<CompoundTag>()
    .FirstOrDefault(s => s.Get<CompoundTag>("block_states")?.Get<ListTag>("palette") != null);

if (sectionWithPalette != null)
{
    ListTag palette = sectionWithPalette.Get<CompoundTag>("block_states")!.Get<ListTag>("palette")!;
    Console.WriteLine($"Section Y={sectionWithPalette.Get<ByteTag>("Y")?.Value} block palette ({palette.Count} entries):");
    foreach (StringTag name in palette.OfType<CompoundTag>().Select(p => p.Get<StringTag>("Name")).OfType<StringTag>())
    {
        Console.WriteLine($"  {name.Value}");
    }
}

return 0;
