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

    /// <summary>A hanging sign's per-face text data (yaw/color/text/etc.), used for "up_sign"/
    /// "down_sign". "wood_type" is deferred since it's a namespaced wood-species reference.</summary>
    public static readonly CompoundSchema SignFace = new("SignFace");

    /// <summary>Fields shared by "Skull"/"SkullUp": a position, a possible block-entity id, and
    /// profile data. Found on double-skull-style mechanisms.</summary>
    public static readonly CompoundSchema SkullPositionEntry = new("SkullPositionEntry");

    static ChunkSchema()
    {
        BlockPaletteEntry
            .Substitute("Name", Substitutions.BlockAndItemIds, "block ID needs target-existence check (§6.3)")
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
            .Defer("Compartments", "likely nested item/slot compartment data (a third 'Inventory' shape variant), not yet reviewed")
            .RecurseList("Items", ItemSchemas.ItemStack);

        FilterEntry
            .PassThrough("FilterAmount", "Side", "UpTo")
            .Recurse("Filter", ItemSchemas.ItemStack);

        SignFace
            .PassThrough("yaw", "color", "left", "glowing_text", "text")
            .Defer("wood_type", "wood species reference; data-driven since custom wood types can add new signs");

        SkullPositionEntry
            .PassThrough("x", "y", "z", "SkullOwner")
            .Defer("id", "block/block-entity ID needs target-existence check (§6.3)")
            .Defer("note_block_sound", "sound event ID needs target-existence check");

        BlockEntity
            .Substitute("id", Substitutions.BlockAndItemIds,
                        "block entity ID needs target-existence check (§6.3) -- a surviving block " +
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
            .Recurse("item", ItemSchemas.ItemStack) // lowercase variant
            .Recurse("Container", ItemSchemas.ItemStack)
            .Recurse("Skillet", ItemSchemas.ItemStack)
            .Recurse("RecordItem", ItemSchemas.ItemStack)
            .Recurse("back_item", ItemSchemas.ItemStack)
            .Recurse("front_item", ItemSchemas.ItemStack)
            .RecurseList("Filters", FilterEntry) // plural -- per-side filter config wrapping an item stack, not the stack itself
            .RecurseListOrCompound("Inventory", ItemSchemas.ItemStack, OrderedInventory)
            .Recurse("OutputBuffer", ItemSchemas.SizedItemsWrapper)
            .Recurse("InputItems", ItemSchemas.SizedItemsWrapper)
            .Recurse("OutputItems", ItemSchemas.SizedItemsWrapper)
            .Recurse("InputInventory", ItemSchemas.SizedItemsWrapper)
            .Recurse("OutputInventory", ItemSchemas.SizedItemsWrapper)
            .RecurseList("Enchantments", ItemSchemas.EnchantmentEntry) // e.g. an enchanter machine's configured enchantment
            // block-reference fields (same {Name, Properties} shape as a block palette entry) --
            // copycat/kinetic/skull mechanisms remembering which block they're disguised as/on
            .Recurse("Mimic", BlockPaletteEntry)
            .Recurse("Carpet", BlockPaletteEntry)
            .Recurse("SkullState", BlockPaletteEntry)
            .Recurse("SkullUpState", BlockPaletteEntry)
            .Recurse("Bracket", BlockPaletteEntry)
            .Recurse("up_sign", SignFace)
            .Recurse("down_sign", SignFace)
            .Recurse("Skull", SkullPositionEntry)
            .Recurse("SkullUp", SkullPositionEntry)
            .Defer("material_data", "Create kinetic-part appearance data (cogwheel/shaft keys) -- may reference block IDs, not yet reviewed")
            .Defer("generation_settings", "contains a 'material' field that may be a block/material ID, not yet fully reviewed")
            // Create's fluid-tank shape changed mod-wide between the source and target versions
            // (confirmed on stable, unrenamed blocks -- see FluidTankSchemas' doc). "TankContent" as
            // a bare top-level field (e.g. create:creative_fluid_tank) needs the same reshape as each
            // element of a "Tanks" list (e.g. create:spout, create:item_drain).
            .Transform("TankContent", FluidTankSchemas.ReshapeTankContent)
            .Defer("Tank", "fluid content (Amount/Variant/Capacity) -- shape not yet confirmed against a real singular \"Tank\" reference; likely needs the same reshape as TankContent/Tanks once confirmed")
            .RecurseList("Tanks", FluidTankSchemas.TankEntry)
            .RecurseList("InputTanks", FluidTankSchemas.TankEntry)
            .RecurseList("OutputTanks", FluidTankSchemas.TankEntry)
            .Defer("Targets", "Create Display Link target list -- block position/config, not yet reviewed for ID content")
            .Defer("Instructions", "Create train schedule instructions -- may reference station names or data-driven conditions, not yet reviewed")
            .Defer("Connections", "kinetic/rope connections -- not yet reviewed for ID content")
            .Defer("ConnectedInput", "wraps a Controller position + Data payload -- not yet reviewed for ID content")
            .Defer("GroupedItems", "wraps a 'Grid' -- likely nested item data, not yet reviewed")
            .Defer("BogeyData", "train bogey cosmetic style -- BogeyStyle may be a data-driven registry ID")
            .Defer("Printer", "Create schematic printer state -- DeferredBlocks may carry block IDs, not yet reviewed")
            .Defer("BoundDimension", "dimension ID needs target-existence check")
            .Defer("LootTable", "loot table ID needs target-existence check (a modded table may not exist on target)")
            .Defer("SpawnData", "mob spawner's nested entity spec has its own ID needing a check (no EntitySchema yet)")
            .Defer("SpawnPotentials", "mob spawner's weighted entity list -- same nested-entity-ID concern as SpawnData")
            .Defer("RecipesUsed", "furnace/smoker recipe tally -- dynamic map keyed by recipe ID; cosmetic (unlocked-recipe) risk only")
            .Defer("Bees", "beehive occupants carry nested entity data (EntityData) -- same concern as SpawnData")
            .Defer("sherds", "decorated pot shard IDs need target-existence check (data-driven since 1.20)")
            .Defer("note_block_sound", "sound event ID needs target-existence check")
            .Defer("TrackCasing", "block ID needs target-existence check (Railways track casing material)")
            .Defer("EngineType", "block/type ID needs target-existence check (Railways engine type)")
            .Defer("rest", "block/state reference needs target-existence check (aurorasdeco seat rest)")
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
                "TargetOffset", "LastPos", "AffectedAreaTo", "AffectedAreaFrom",
                // vanilla furnace multi-slot cooking (post-1.20), copper oxidation, misc numeric/
                // boolean/string-enum mechanism state discovered validating the full real world
                "CookingTimes", "CookingTotalTimes", "NeedsSpeedUpdate", "waxed", "locked",
                "rotation", "CountDown", "Cover", "Phase", "SkullOwner", "InitialOffset", "Color",
                "Value", "NeedsUpdate", "Ticks", "Finished", "ExitPortal", "Age", "ExactTeleport",
                "Temperature", "FermentTimeTotal", "FermentTime", "Dye", "last_interacted_slot",
                "TracksCreated", "RecipeIndex", "fuelLevel", "burnTimeRemaining", "Smoothing",
                "LastGenerated", "QueueAssembly", "isSoul", "Overlay", "Power", "Activate",
                "LastReportedCurrentFloor", "ShortName", "LongName", "ColumnTarget", "ColumnActive",
                "NeedWater", "EnginePower", "Direction", "EnginePos", "TotalUseTicks", "StartAngle",
                "TargetAngle", "Signal", "UniqueId", "MeltingTime", "CachedWasUpsideDown", "Bezier",
                "Pointer", "VanillaTag", "Air", "CapacityEnchantment", "Entity", "EffectTicks",
                "PreferredSpoutput", "leech");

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
