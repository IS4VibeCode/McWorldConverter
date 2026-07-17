using System.Text.Json;
using McWorldConverter.Anvil;
using McWorldConverter.Nbt;
using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert;

/// <summary>
/// CLAUDE.md §4a's "relocate" rule, finally implemented: items whose container is gone on target (so
/// far: <see cref="Schemas.BrewinAndChewinSchemas"/>'s orphaned keg-slot items) survive by being placed
/// into a real, pre-existing chest the user has confirmed is unclaimed, one per world (chosen by
/// <c>level.dat</c>'s own <c>LevelName</c> -- the real world is named <c>"world"</c>, the fast-iteration
/// sample world is named <c>"Flat"</c>). Fail-closed per §4a: if the vault doesn't have enough free
/// slots for everything queued, the whole conversion aborts rather than silently overflowing or
/// dropping anything -- checked once up front (<see cref="CountFreeSlots"/>, called from
/// <see cref="WorldConverter"/> right alongside its existing <c>Unknown</c> gate) before any output is
/// written.
/// </summary>
public static class SalvageVault
{
    public const int SlotsPerChest = 27;

    public sealed record ChestPos(int X, int Y, int Z);
    public sealed record Location(ChestPos ChestA, ChestPos ChestB);

    /// <summary>User-confirmed unclaimed double-chest locations, one per world (CLAUDE.md §9's
    /// long-open "salvage vault location" item, resolved). Both are in the overworld ("region", not a
    /// DIM-1/DIM1/dimensions/* subdir).</summary>
    private static readonly IReadOnlyDictionary<string, Location> LocationsByLevelName = new Dictionary<string, Location>
    {
        ["world"] = new Location(new ChestPos(845, 44, -221), new ChestPos(845, 44, -222)),
        ["Flat"] = new Location(new ChestPos(-83, -60, -23), new ChestPos(-82, -60, -23)),
    };

    public static Location? GetLocation(string worldPath)
    {
        string levelName = ReadLevelName(worldPath);
        return LocationsByLevelName.GetValueOrDefault(levelName);
    }

    private static string ReadLevelName(string worldPath)
    {
        CompoundTag root = NbtIo.LoadFile(Path.Combine(worldPath, "level.dat"));
        CompoundTag data = root.Get<CompoundTag>("Data")
            ?? throw new InvalidDataException("level.dat has no top-level 'Data' compound.");
        return data.Get<StringTag>("LevelName")?.Value
            ?? throw new InvalidDataException("level.dat's Data has no LevelName.");
    }

    private static (int RegionX, int RegionZ, int LocalX, int LocalZ) ResolveChunk(ChestPos pos)
    {
        int chunkX = FloorDiv(pos.X, 16);
        int chunkZ = FloorDiv(pos.Z, 16);
        int regionX = FloorDiv(chunkX, 32);
        int regionZ = FloorDiv(chunkZ, 32);
        int localX = ((chunkX % 32) + 32) % 32;
        int localZ = ((chunkZ % 32) + 32) % 32;
        return (regionX, regionZ, localX, localZ);
    }

    private static int FloorDiv(int a, int b) => (int)Math.Floor((double)a / b);

    /// <summary>Counts empty slots (0..26 per chest) across both vault chests. Reads straight from
    /// whichever world path is given -- source and output give the same count, since nothing in Phase 1
    /// changes how many slots a chest already has occupied, only the ids/shapes of what's already
    /// there.</summary>
    public static int CountFreeSlots(string worldPath, Location location) =>
        CountFreeSlotsInChest(worldPath, location.ChestA) + CountFreeSlotsInChest(worldPath, location.ChestB);

    private static int CountFreeSlotsInChest(string worldPath, ChestPos pos)
    {
        CompoundTag blockEntity = FindBlockEntity(worldPath, pos)
            ?? throw new InvalidOperationException($"No block entity found at the configured vault chest position ({pos.X},{pos.Y},{pos.Z}) -- confirm this location still has a real chest.");
        string? id = blockEntity.Get<StringTag>("id")?.Value;
        if (id is not ("minecraft:chest" or "minecraft:trapped_chest"))
            throw new InvalidOperationException($"Block entity at the configured vault chest position ({pos.X},{pos.Y},{pos.Z}) is not a chest (id={id}) -- confirm the location.");

        int occupied = blockEntity.Get<ListTag>("Items")?.Count ?? 0;
        return SlotsPerChest - occupied;
    }

    private static CompoundTag? FindBlockEntity(string worldPath, ChestPos pos)
    {
        (int regionX, int regionZ, int localX, int localZ) = ResolveChunk(pos);
        string regionPath = Path.Combine(worldPath, "region", $"r.{regionX}.{regionZ}.mca");
        if (!File.Exists(regionPath)) return null;

        using var region = new RegionFile(regionPath);
        if (!region.HasChunk(localX, localZ)) return null;

        CompoundTag chunk = region.ReadChunk(localX, localZ);
        return FindChestInChunk(chunk, pos);
    }

    private static CompoundTag? FindChestInChunk(CompoundTag chunk, ChestPos pos)
    {
        if (chunk.Get<ListTag>("block_entities") is not { } blockEntities) return null;
        foreach (NbtTag be in blockEntities)
        {
            if (be is CompoundTag bec &&
                bec.Get<IntTag>("x")?.Value == pos.X &&
                bec.Get<IntTag>("y")?.Value == pos.Y &&
                bec.Get<IntTag>("z")?.Value == pos.Z)
                return bec;
        }
        return null;
    }

    /// <summary>
    /// Injects every relocated item into the vault's free chest slots (chest A first, then chest B),
    /// operating directly on the already-written OUTPUT region file(s) -- called after
    /// <c>StreamWriteRegions</c> for "region" has finished, so both the vault chest chunk and everything
    /// else already reflect the normal Phase 1 write. Rewrites only the region file(s) actually touched.
    /// Writes a JSON manifest recording every relocation (origin path, item id/count, where it landed)
    /// per CLAUDE.md §4a's design.
    /// </summary>
    public static void InjectRelocatedItems(string outputPath, Location location, IReadOnlyList<RelocationCandidate> relocations)
    {
        if (relocations.Count == 0) return;

        var manifest = new List<ManifestEntry>();
        var remaining = new Queue<RelocationCandidate>(relocations);

        foreach (ChestPos pos in new[] { location.ChestA, location.ChestB })
        {
            if (remaining.Count == 0) break;
            InjectIntoChest(outputPath, pos, remaining, manifest);
        }

        if (remaining.Count > 0)
            throw new InvalidOperationException(
                $"{remaining.Count} relocated item(s) did not fit in the vault chests -- this should have been caught by the pre-write capacity check (WorldConverter/SalvageVault.CountFreeSlots).");

        string manifestPath = Path.Combine(outputPath, "salvage_vault_manifest.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed record ManifestEntry(string OriginPath, string Reason, string ItemId, long Count, int ChestX, int ChestY, int ChestZ, int Slot);

    private static void InjectIntoChest(string outputPath, ChestPos pos, Queue<RelocationCandidate> remaining, List<ManifestEntry> manifest)
    {
        (int regionX, int regionZ, int localX, int localZ) = ResolveChunk(pos);
        string regionPath = Path.Combine(outputPath, "region", $"r.{regionX}.{regionZ}.mca");
        if (!File.Exists(regionPath))
            throw new InvalidOperationException($"Vault chest region file '{regionPath}' does not exist in the output world.");

        var chunks = new List<(int LocalX, int LocalZ, CompoundTag Chunk, uint Timestamp)>();
        CompoundTag? targetChunk = null;
        using (var region = new RegionFile(regionPath))
        {
            foreach ((int cx, int cz) in region.EnumeratePresentChunks())
            {
                CompoundTag chunk = region.ReadChunk(cx, cz);
                var timestamp = (uint)region.GetTimestamp(cx, cz).ToUnixTimeSeconds();
                chunks.Add((cx, cz, chunk, timestamp));
                if (cx == localX && cz == localZ) targetChunk = chunk;
            }
        }

        if (targetChunk is null)
            throw new InvalidOperationException($"Vault chest chunk ({localX},{localZ}) not found in '{regionPath}'.");

        CompoundTag chest = FindChestInChunk(targetChunk, pos)
            ?? throw new InvalidOperationException($"No chest block entity found at ({pos.X},{pos.Y},{pos.Z}) in the output world.");

        if (chest.Get<ListTag>("Items") is not { } items)
        {
            items = new ListTag("Items", NbtTagType.Compound);
            chest["Items"] = items;
        }

        var occupiedSlots = new HashSet<int>();
        foreach (NbtTag item in items)
            if (item is CompoundTag ic && ic.Get<ByteTag>("Slot") is { } slot)
                occupiedSlots.Add(slot.Value);

        for (int slot = 0; slot < SlotsPerChest && remaining.Count > 0; slot++)
        {
            if (occupiedSlots.Contains(slot)) continue;
            RelocationCandidate candidate = remaining.Dequeue();
            CompoundTag itemToPlace = candidate.Item;
            itemToPlace["Slot"] = new ByteTag("Slot", (byte)slot);
            items.Add(itemToPlace);

            string itemId = itemToPlace.Get<StringTag>("id")?.Value ?? "?";
            long count = itemToPlace.Get<ByteTag>("Count")?.Value ?? itemToPlace.Get<IntTag>("count")?.Value ?? 0;
            manifest.Add(new ManifestEntry(candidate.OriginPath, candidate.Reason, itemId, count, pos.X, pos.Y, pos.Z, slot));
        }

        RegionFile.WriteRegion(regionPath, chunks);
    }
}
