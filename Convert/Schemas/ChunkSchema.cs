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

    /// <summary>Some block entities' "Inventory" field is <c>{ PositiveOrder, Items: [...] }</c>
    /// instead of a bare list (or an empty list when unused) -- same "same key, different shape"
    /// pattern as ItemSchemas' Items/Stack findings, one level up at the block-entity level.</summary>
    public static readonly CompoundSchema OrderedInventory = new("OrderedInventory");

    /// <summary>An entry of a block entity's "Filters" list: a per-side filter config wrapping an
    /// item-stack-shaped filter, not the item stack directly.</summary>
    public static readonly CompoundSchema FilterEntry = new("FilterEntry");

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

        OrderedInventory
            .PassThrough("PositiveOrder", "Size", "RecipeTime", "ProcessingTime", "AppliedRecipe")
            .RecurseList("Items", ItemSchemas.ItemStack);

        FilterEntry
            .PassThrough("FilterAmount", "Side", "UpTo")
            .Recurse("Filter", ItemSchemas.ItemStack);

        BlockEntity
            .Defer("id", "block entity ID needs target-existence check (§6.3) -- a surviving block " +
                         "does not imply a surviving block entity (§6.3.2, Create's encased_fluid_pipe)")
            .PassThrough("x", "y", "z", "keepPacked")
            .RecurseList("Items", ItemSchemas.ItemStack)
            .Recurse("Item", ItemSchemas.ItemStack) // singular -- e.g. Create depot/mechanical arm holding one stack
            .Recurse("Material", BlockPaletteEntry) // e.g. copycat/kinetic blocks storing a disguise block reference
            // more single-item-stack-shaped fields, same treatment as "Item"/"Filter" above
            .Recurse("Filter", ItemSchemas.ItemStack)
            .Recurse("filter", ItemSchemas.ItemStack)
            .Recurse("FrequencyFirst", ItemSchemas.ItemStack)
            .Recurse("FrequencyLast", ItemSchemas.ItemStack)
            .Recurse("StackToDistribute", ItemSchemas.ItemStack)
            .Recurse("HeldItem", ItemSchemas.ItemStack)
            .Recurse("copyTarget", ItemSchemas.ItemStack)
            .Recurse("Book", ItemSchemas.ItemStack)
            .Recurse("TargetItem", ItemSchemas.ItemStack)
            .RecurseList("Filters", FilterEntry) // plural -- per-side filter config wrapping an item stack, not the stack itself
            .RecurseListOrCompound("Inventory", ItemSchemas.ItemStack, OrderedInventory)
            .Recurse("OutputBuffer", ItemSchemas.SizedItemsWrapper)
            .Recurse("InputItems", ItemSchemas.SizedItemsWrapper)
            .Recurse("OutputItems", ItemSchemas.SizedItemsWrapper)
            .RecurseList("Enchantments", ItemSchemas.EnchantmentEntry) // e.g. an enchanter machine's configured enchantment
            .Defer("material_data", "Create kinetic-part appearance data (cogwheel/shaft keys) -- may reference block IDs, not yet reviewed")
            .Defer("TankContent", "fluid content -- Variant likely holds a fluid ID needing a target-existence check")
            .Defer("Tank", "fluid content (Amount/Variant/Capacity) -- same fluid-ID concern as TankContent")
            .Defer("Tanks", "list of fluid tank contents -- same fluid-ID concern as TankContent")
            .Defer("InputTanks", "list of fluid tank contents -- same fluid-ID concern as TankContent")
            .Defer("OutputTanks", "list of fluid tank contents -- same fluid-ID concern as TankContent")
            .Defer("Targets", "Create Display Link target list -- block position/config, not yet reviewed for ID content")
            .Defer("Instructions", "Create train schedule instructions -- may reference station names or data-driven conditions, not yet reviewed")
            .Defer("Connections", "kinetic/rope connections -- not yet reviewed for ID content")
            .Defer("BogeyData", "train bogey cosmetic style -- BogeyStyle may be a data-driven registry ID")
            .Defer("Printer", "Create schematic printer state -- DeferredBlocks may carry block IDs, not yet reviewed")
            .Defer("BoundDimension", "dimension ID needs target-existence check")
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
                "Patterns", "CustomName", "front_text", "back_text",
                // brewing stand
                "BrewTime", "Fuel", "LootTableSeed",
                // Create kinetics / fluid pipes -- numeric mechanism state, position references, no content IDs
                "Owner", "EnableCT", "down", "west", "east", "south", "north", "up", "Speed",
                "Network", "Source", "Size", "LastKnownPos", "Window", "Luminosity", "Boiler",
                "Height", "ScrollValue", "Backwards", "InUse", "Connection",
                // Create logistics (funnels/belts/depots/etc.) -- numeric/boolean mechanism state
                "Length", "Casing", "Covered", "Index", "IsController", "FilterAmount", "UpTo",
                "Progress", "NextTick", "ReceivedChanged", "Transmitter", "Receive", "Transmit",
                "LastKnownPosition", "ConnectedRight", "ConnectedLeft", "FilteredTargets",
                "SyncedOutput", "Flaps", "Sides", "DistanceRight", "PreviousIndex",
                "DistributionProgress", "DistanceLeft", "TransferCooldown", "Pitch", "Powered",
                "StorageType", "Timer", "AlternateModel", "State", "Running", "Overflow",
                "HasAttachedComputer", "ProcessingTicks", "TurnOff", "Pull", "ItemPosition",
                "BottomAirFlowDistance", "Push", "Mode", "Angle", "DoorControl", "PrevAxis",
                "Ortho", "Id", "TargetDirection", "FailedCarriageIndex", "InstructionProgress",
                "InstructionDuration", "InstructionIndex", "PrevPowered", "Distance",
                "OutputSignal", "PoweredAfterDelay", "OnAbove", "Inverted", "OffBelow", "Current",
                "is_waxed", "tooExpensive", "IsItemCarved", "Secondary", "Levels", "Primary",
                "Offset", "Waiting", "ExtensionLength", "HorizontalDistance", "LaunchedItems",
                "VerticalDistance", "ChangeTimer", "Page", "PrevTrainName", "TargetLine",
                "PaperProgress", "Options", "DefaultYaw", "AmountPlaced", "FlyingBlocks", "Status",
                "AmountToPlace", "RemainingFuel", "StackEnteredFrom", "FlowScore", "CoreActive",
                "Goggles", "Infinite", "DisabledSpoutput", "FluidOverflow", "Lid",
                // block-position references (Y/Z/X compounds) -- no content IDs, just coordinates
                "Controller", "FlowerPos", "Breaking", "TargetTrack", "BoundLocation",
                "TargetOffset", "LastPos", "AffectedAreaTo", "AffectedAreaFrom");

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
