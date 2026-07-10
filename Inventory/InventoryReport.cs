namespace McWorldConverter.Inventory;

/// <summary>Occurrence count plus summed stack quantity for one item ID.</summary>
public sealed class ItemStat
{
    public long Occurrences { get; set; }
    public long TotalCount { get; set; }
}

/// <summary>
/// The ground-truth content inventory of a world: every block/biome/block-entity/entity/POI/
/// structure ID and every item stack found anywhere, keyed by ID with occurrence counts.
/// This is source-side only -- it says nothing about what exists on the conversion target.
/// </summary>
public sealed class InventoryReport
{
    // `init`, not a bare getter: System.Text.Json does not populate get-only collection
    // properties on deserialize (unlike Newtonsoft.Json) -- it needs somewhere to assign the
    // instance it builds from the JSON array/object. Confirmed by round-tripping this exact shape.
    public Dictionary<string, long> Blocks { get; init; } = new();
    public Dictionary<string, long> Biomes { get; init; } = new();
    public Dictionary<string, long> BlockEntities { get; init; } = new();
    public Dictionary<string, long> Entities { get; init; } = new();
    public Dictionary<string, long> PoiTypes { get; init; } = new();
    public Dictionary<string, long> Structures { get; init; } = new();
    public Dictionary<string, ItemStat> Items { get; init; } = new();

    public List<string> Errors { get; init; } = new();

    public int DimensionsScanned { get; set; }
    public long RegionFilesScanned { get; set; }
    public long ChunksScanned { get; set; }
    public long EntitiesFilesScanned { get; set; }
    public long PoiFilesScanned { get; set; }
    public long StandaloneFilesScanned { get; set; }

    public void AddBlock(string? name) => Increment(Blocks, name);
    public void AddBiome(string? name) => Increment(Biomes, name);
    public void AddBlockEntity(string? id) => Increment(BlockEntities, id);
    public void AddEntity(string? id) => Increment(Entities, id);
    public void AddPoiType(string? type) => Increment(PoiTypes, type);
    public void AddStructure(string? id) => Increment(Structures, id);

    public void AddItem(string id, long count)
    {
        if (!Items.TryGetValue(id, out ItemStat? stat))
        {
            stat = new ItemStat();
            Items[id] = stat;
        }

        stat.Occurrences++;
        stat.TotalCount += count;
    }

    private static void Increment(Dictionary<string, long> dict, string? key)
    {
        if (key == null) return;
        dict[key] = dict.GetValueOrDefault(key) + 1;
    }
}
