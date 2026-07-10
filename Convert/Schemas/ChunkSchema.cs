namespace McWorldConverter.Convert.Schemas;

/// <summary>A region-file chunk root and everything nested in it. Field list confirmed against
/// real chunks in CLAUDE.md §2/§6.2 (world inventory scanner) and the shape-probing done while
/// building it.</summary>
public static class ChunkSchema
{
    public static readonly CompoundSchema BlockPaletteEntry = new("BlockPaletteEntry");
    public static readonly CompoundSchema BlockStates = new("block_states");
    public static readonly CompoundSchema Biomes = new("biomes");
    public static readonly CompoundSchema Section = new("Section");
    public static readonly CompoundSchema BlockEntity = new("BlockEntity");
    public static readonly CompoundSchema StructureStart = new("StructureStart");
    public static readonly CompoundSchema Structures = new("structures");
    public static readonly CompoundSchema Root = new("ChunkRoot");

    static ChunkSchema()
    {
        BlockPaletteEntry
            .Defer("Name", "block ID needs target-existence check (§6.3)")
            .Defer("Properties", "blockstate property VALUES occasionally need remapping too, e.g. " +
                                  "Create's rope True->true casing, fluid_tank light_level removal (§6.3.2)");

        BlockStates
            .RecurseList("palette", BlockPaletteEntry)
            .PassThrough("data"); // packed indices; repacking (if palette size changes) is separate from key recognition

        Biomes
            .HandleEachListElement("palette", (v, p, c) => c.Defer(p, v, "biome ID needs target-existence check (§6.3)"))
            .PassThrough("data");

        Section
            .PassThrough("Y", "SkyLight", "BlockLight")
            .Recurse("block_states", BlockStates)
            .Recurse("biomes", Biomes);

        BlockEntity
            .Defer("id", "block entity ID needs target-existence check (§6.3) -- a surviving block " +
                         "does not imply a surviving block entity (§6.3.2, Create's encased_fluid_pipe)")
            .PassThrough("x", "y", "z", "keepPacked")
            .RecurseList("Items", ItemSchemas.ItemStack)
            .Defer("LootTable", "loot table ID needs target-existence check (a modded table may not exist on target)")
            .Defer("SpawnData", "mob spawner's nested entity spec has its own ID needing a check (no EntitySchema yet)")
            .Defer("SpawnPotentials", "mob spawner's weighted entity list -- same nested-entity-ID concern as SpawnData")
            .Defer("RecipesUsed", "furnace/smoker recipe tally -- dynamic map keyed by recipe ID; cosmetic (unlocked-recipe) risk only")
            .Defer("Bees", "beehive occupants carry nested entity data (EntityData) -- same concern as SpawnData")
            .PassThrough(
                // sculk sensor / shrieker
                "listener", "last_vibration_frequency", "warning_level",
                // jukebox
                "cursors", "RecordStartTick", "IsPlaying", "TickCount",
                // mob spawner (numeric config only; SpawnData/SpawnPotentials carry the entity ID concern above)
                "MaxNearbyEntities", "MinSpawnDelay", "MaxSpawnDelay", "RequiredPlayerRange",
                "SpawnCount", "SpawnRange", "Delay",
                // furnace/smoker/blast furnace
                "CookTimeTotal", "CookTime", "BurnTime",
                // banner / sign
                "Patterns", "CustomName",
                // brewing stand
                "BrewTime", "Fuel", "LootTableSeed");

        StructureStart
            .PassThrough("ChunkX", "ChunkZ", "references", "Processed")
            .Defer("id", "redundant with the containing map key; same structure ID needing an existence check (§6.3)")
            .Defer("Children", "jigsaw piece tree -- world-gen bookkeeping, not yet reviewed for " +
                                "ID content (piece pool references, etc.)");

        Structures
            .RecurseMap("starts", StructureStart,
                onEachKey: (k, p, c) => c.Defer(p, k, "structure ID needs target-existence check (§6.3); filter \"INVALID\" placeholders (§6.2)"))
            .Defer("References", "map of structure-id -> referencing chunk coords; bookkeeping only, not yet reviewed");

        Root
            .PassThrough(
                "xPos", "yPos", "zPos", "InhabitedTime", "LastUpdate", "PostProcessing",
                "Heightmaps", "block_ticks", "fluid_ticks", "isLightOn", "CarvingMasks",
                "Railways_DataVersion", "DataVersion", "Status", "entities" /* always-empty stub, §6.3.1 */)
            .RecurseList("sections", Section)
            .RecurseList("block_entities", BlockEntity)
            .Recurse("structures", Structures);
    }
}
