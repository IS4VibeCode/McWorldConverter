using McWorldConverter.Anvil;
using McWorldConverter.Nbt;
using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Inventory;

/// <summary>
/// Builds the ground-truth content inventory of a world by scanning it directly, rather than
/// trusting a mods folder (see CLAUDE.md §3). Read-only: never writes into the world directory.
/// </summary>
public static class WorldInventoryScanner
{
    /// <summary>A dimension's data root: contains region/, and optionally entities/ and poi/.</summary>
    private readonly record struct DimensionPaths(string Label, string Root);

    public static InventoryReport Scan(string worldPath)
    {
        var report = new InventoryReport();

        ScanLevelDat(worldPath, report);
        ScanPlayerData(worldPath, report);
        ScanStandaloneDataFiles(worldPath, report);

        foreach (DimensionPaths dim in DiscoverDimensions(worldPath))
        {
            report.DimensionsScanned++;
            ScanDimension(dim, report);
        }

        return report;
    }

    private static IEnumerable<DimensionPaths> DiscoverDimensions(string worldPath)
    {
        if (Directory.Exists(Path.Combine(worldPath, "region")))
            yield return new DimensionPaths(".", worldPath);

        foreach (string candidate in new[] { "DIM-1", "DIM1" })
        {
            string dir = Path.Combine(worldPath, candidate);
            if (Directory.Exists(Path.Combine(dir, "region")))
                yield return new DimensionPaths(candidate, dir);
        }

        string dimensionsRoot = Path.Combine(worldPath, "dimensions");
        if (!Directory.Exists(dimensionsRoot)) yield break;

        foreach (string dir in Directory.EnumerateDirectories(dimensionsRoot, "*", SearchOption.AllDirectories))
        {
            if (Directory.Exists(Path.Combine(dir, "region")))
                yield return new DimensionPaths(Path.GetRelativePath(worldPath, dir), dir);
        }
    }

    private static void ScanDimension(DimensionPaths dim, InventoryReport report)
    {
        string regionDir = Path.Combine(dim.Root, "region");
        foreach (string regionFile in Directory.GetFiles(regionDir, "r.*.*.mca"))
        {
            report.RegionFilesScanned++;
            try
            {
                using var region = new RegionFile(regionFile);
                foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                {
                    CompoundTag chunk = region.ReadChunk(localX, localZ);
                    report.ChunksScanned++;
                    WalkRegionChunk(chunk, report);
                    WalkForItems(chunk, report);
                }
            }
            catch (Exception ex)
            {
                report.Errors.Add($"[{dim.Label}] region file '{Path.GetFileName(regionFile)}': {ex.Message}");
            }
        }

        string entitiesDir = Path.Combine(dim.Root, "entities");
        if (Directory.Exists(entitiesDir))
        {
            foreach (string entitiesFile in Directory.GetFiles(entitiesDir, "r.*.*.mca"))
            {
                report.EntitiesFilesScanned++;
                try
                {
                    using var region = new RegionFile(entitiesFile);
                    foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                    {
                        CompoundTag chunk = region.ReadChunk(localX, localZ);
                        if (chunk.Get<ListTag>("Entities") is { } entities)
                        {
                            foreach (CompoundTag entity in entities.OfType<CompoundTag>())
                                WalkEntity(entity, report);
                        }
                        WalkForItems(chunk, report);
                    }
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"[{dim.Label}] entities file '{Path.GetFileName(entitiesFile)}': {ex.Message}");
                }
            }
        }

        string poiDir = Path.Combine(dim.Root, "poi");
        if (Directory.Exists(poiDir))
        {
            foreach (string poiFile in Directory.GetFiles(poiDir, "r.*.*.mca"))
            {
                report.PoiFilesScanned++;
                try
                {
                    using var region = new RegionFile(poiFile);
                    foreach ((int localX, int localZ) in region.EnumeratePresentChunks())
                    {
                        CompoundTag chunk = region.ReadChunk(localX, localZ);
                        WalkPoiChunk(chunk, report);
                    }
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"[{dim.Label}] poi file '{Path.GetFileName(poiFile)}': {ex.Message}");
                }
            }
        }
    }

    private static void WalkRegionChunk(CompoundTag chunk, InventoryReport report)
    {
        if (chunk.Get<ListTag>("sections") is { } sections)
        {
            foreach (CompoundTag section in sections.OfType<CompoundTag>())
            {
                if (section.Get<CompoundTag>("block_states")?.Get<ListTag>("palette") is { } blockPalette)
                {
                    foreach (CompoundTag entry in blockPalette.OfType<CompoundTag>())
                        report.AddBlock(entry.Get<StringTag>("Name")?.Value);
                }

                if (section.Get<CompoundTag>("biomes")?.Get<ListTag>("palette") is { } biomePalette)
                {
                    foreach (StringTag entry in biomePalette.OfType<StringTag>())
                        report.AddBiome(entry.Value);
                }
            }
        }

        if (chunk.Get<ListTag>("block_entities") is { } blockEntities)
        {
            foreach (CompoundTag be in blockEntities.OfType<CompoundTag>())
                report.AddBlockEntity(be.Get<StringTag>("id")?.Value);
        }

        if (chunk.Get<CompoundTag>("structures")?.Get<CompoundTag>("starts") is { } starts)
        {
            foreach (NbtTag startTag in starts.Values)
            {
                if (startTag is not CompoundTag start) continue;
                string? id = start.Get<StringTag>("id")?.Value;
                if (id != null && id != "INVALID")
                    report.AddStructure(id);
            }
        }
    }

    private static void WalkPoiChunk(CompoundTag chunk, InventoryReport report)
    {
        if (chunk.Get<CompoundTag>("Sections") is not { } sectionsByY) return;

        foreach (NbtTag sectionTag in sectionsByY.Values)
        {
            if (sectionTag is not CompoundTag section) continue;
            if (section.Get<ListTag>("Records") is not { } records) continue;

            foreach (CompoundTag record in records.OfType<CompoundTag>())
                report.AddPoiType(record.Get<StringTag>("type")?.Value);
        }
    }

    private static void WalkEntity(CompoundTag entity, InventoryReport report)
    {
        report.AddEntity(entity.Get<StringTag>("id")?.Value);

        if (entity.Get<ListTag>("Passengers") is { } passengers)
        {
            foreach (CompoundTag passenger in passengers.OfType<CompoundTag>())
                WalkEntity(passenger, report);
        }
    }

    /// <summary>
    /// Recurses through arbitrary NBT looking for anything shaped like an item stack:
    /// a compound with a string "id" and a byte "Count" (the 1.20.1 shape; DataVersion 3465
    /// predates the 1.20.5 componentized "count"/"components" rename -- see CLAUDE.md §4).
    /// This structural match, rather than enumerating known container field names, is what makes
    /// the scan cover nested shulker boxes, bundles, mob equipment, villager offers, Create
    /// contraption snapshots, and anything else shaped the same way without special-casing each one.
    /// </summary>
    private static void WalkForItems(NbtTag tag, InventoryReport report)
    {
        switch (tag)
        {
            case CompoundTag compound:
                if (compound.Get<StringTag>("id")?.Value is { } itemId &&
                    compound.Get<ByteTag>("Count")?.Value is { } count)
                {
                    report.AddItem(itemId, count);
                }

                foreach (NbtTag child in compound.Values)
                    WalkForItems(child, report);
                break;

            case ListTag list:
                foreach (NbtTag element in list)
                    WalkForItems(element, report);
                break;
        }
    }

    private static void ScanLevelDat(string worldPath, InventoryReport report)
    {
        string path = Path.Combine(worldPath, "level.dat");
        try
        {
            CompoundTag root = NbtIo.LoadFile(path);
            report.StandaloneFilesScanned++;
            WalkForItems(root, report);
        }
        catch (Exception ex)
        {
            report.Errors.Add($"level.dat: {ex.Message}");
        }
    }

    private static void ScanPlayerData(string worldPath, InventoryReport report)
    {
        string playerDataDir = Path.Combine(worldPath, "playerdata");
        if (!Directory.Exists(playerDataDir)) return;

        foreach (string file in Directory.GetFiles(playerDataDir, "*.dat"))
        {
            try
            {
                CompoundTag root = NbtIo.LoadFile(file);
                report.StandaloneFilesScanned++;
                WalkForItems(root, report);
            }
            catch (Exception ex)
            {
                report.Errors.Add($"playerdata/{Path.GetFileName(file)}: {ex.Message}");
            }
        }
    }

    private static void ScanStandaloneDataFiles(string worldPath, InventoryReport report)
    {
        string dataDir = Path.Combine(worldPath, "data");
        if (!Directory.Exists(dataDir)) return;

        foreach (string file in Directory.GetFiles(dataDir, "*.dat"))
        {
            // map_*.dat are map item images/banner decorations, not containers -- no items to find.
            if (Path.GetFileName(file).StartsWith("map_", StringComparison.Ordinal)) continue;

            try
            {
                CompoundTag root = NbtIo.LoadFile(file);
                report.StandaloneFilesScanned++;
                WalkForItems(root, report);
            }
            catch (Exception ex)
            {
                report.Errors.Add($"data/{Path.GetFileName(file)}: {ex.Message}");
            }
        }
    }
}
