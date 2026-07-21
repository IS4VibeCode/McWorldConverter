using NoNBT.Tags;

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

    /// <summary>One entry of "material_data" (keyed by kinetic-part name -- "cogwheel"/"shaft" on a
    /// copycat_cogwheel, a face name on other copycat blocks): the disguise block reference (same
    /// {Name, Properties} shape as a block palette entry) plus the real item that was consumed to
    /// apply it. The consumedItem field was found by ConversionContext's PassThrough/Defer item-hiding
    /// guard -- material_data had been a blanket Defer with no recursion into its own contents at all,
    /// so this real item sat untouched in old {id, Count} shape indefinitely.</summary>
    public static readonly CompoundSchema MaterialDataEntry = new("MaterialDataEntry");

    /// <summary>A mob spawner's "SpawnData": <c>{entity: &lt;Entity&gt;}</c> -- confirmed real via
    /// ConversionContext's item-hiding guard that this nested entity can be fully equipped
    /// (HandItems/ArmorItems), not just a bare mob id.</summary>
    public static readonly CompoundSchema SpawnDataEntry = new("SpawnDataEntry");

    static ChunkSchema()
    {
        BlockPaletteEntry
            .Transform("Name", BannerSchemas.DispatchBlockPaletteEntryName)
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
            // Confirmed real via ConversionContext's item-hiding guard: a bare list of plain item
            // stacks, a second inventory-like list alongside "Items" (this is the schema actually
            // exercised at the block-entity level via BrewinAndChewinSchemas.GenericInventoryHandling's
            // CompoundTag branch -- ItemSchemas.CompartmentedInventory's own near-identical
            // "Compartments" handling is a separate, unrelated call site for an item's own tag).
            .RecurseList("Compartments", ItemSchemas.ItemStack)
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

        MaterialDataEntry
            .PassThrough("enableCT")
            .Recurse("material", BlockPaletteEntry)
            .Recurse("consumedItem", ItemSchemas.ItemStack);

        SpawnDataEntry
            .Recurse("entity", EntitySchema.Entity);

        BlockEntity
            .Transform("id", DispatchBlockEntityIdSubstitution)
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
            // brewinandchewin:keg needs a slot-index remap (source's 9-slot layout -> target's
            // 6-slot layout, see BrewinAndChewinSchemas) on top of the generic Inventory handling
            // every other block entity gets; dispatches on the sibling "id" field.
            .Transform("Inventory", BrewinAndChewinSchemas.DispatchInventory)
            .Recurse("OutputBuffer", ItemSchemas.SizedItemsWrapper)
            .Recurse("InputItems", ItemSchemas.SizedItemsWrapper)
            .Recurse("OutputItems", ItemSchemas.SizedItemsWrapper)
            .Recurse("InputInventory", ItemSchemas.SizedItemsWrapper)
            .Recurse("OutputInventory", ItemSchemas.SizedItemsWrapper)
            // A modded machine's own configured-enchantments field (e.g. createenchantablemachinery's
            // enchantable drill/saw/mixer/etc.) -- real 1.21.1 shape confirmed via bytecode
            // disassembly of that mod's own source/target jars, see DispatchBlockEntityEnchantments.
            .Transform("Enchantments", ItemComponentization.DispatchBlockEntityEnchantments)
            // A placed banner block entity's CustomName -- real ominous-banner case, see
            // DispatchBlockEntityCustomName's own doc comment. Every other block entity's CustomName
            // (signs, etc.) still just passes through unchanged.
            .Transform("CustomName", ItemComponentization.DispatchBlockEntityCustomName)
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
            // Keyed by kinetic-part/face name ("cogwheel"/"shaft" on copycat_cogwheel, or a face name
            // on other copycat blocks) -- each entry holds a disguise block reference AND the real
            // item consumed to apply it (confirmed real via ConversionContext's item-hiding guard,
            // see MaterialDataEntry's doc comment).
            .RecurseMap("material_data", MaterialDataEntry)
            .Defer("generation_settings", "contains a 'material' field that may be a block/material ID, not yet fully reviewed")
            // Create's fluid-tank shape changed mod-wide between the source and target versions
            // (confirmed on stable, unrenamed blocks -- see FluidTankSchemas' doc). "TankContent" as
            // a bare top-level field (e.g. create:creative_fluid_tank) needs the same reshape as each
            // element of a "Tanks" list (e.g. create:spout, create:item_drain).
            .Transform("TankContent", FluidTankSchemas.ReshapeTankContent)
            .Transform("FluidContent", FluidTankSchemas.ReshapeTankContent) // same old Create shape (Amount/Variant/Capacity), different field name
            .Defer("Tank", "fluid content (Amount/Variant/Capacity) -- shape not yet confirmed against a real singular \"Tank\" reference; likely needs the same reshape as TankContent/Tanks once confirmed")
            .RecurseList("Tanks", FluidTankSchemas.TankEntry)
            .RecurseList("InputTanks", FluidTankSchemas.TankEntry)
            .RecurseList("OutputTanks", FluidTankSchemas.TankEntry)
            .Defer("Targets", "Create Display Link target list -- block position/config, not yet reviewed for ID content")
            .Defer("Instructions", "Create train schedule instructions -- may reference station names or data-driven conditions, not yet reviewed")
            // create:track's own Connections[].Positions[] shape change (X/Y/Z -> Pos IntArray[3])
            // has a confirmed 100% target-side migration failure rate (§6.5.39) -- dispatches on the
            // sibling "id" field, falling back to the original blanket defer for every other block
            // entity's own (unreviewed, differently-shaped) "Connections" field.
            .Transform("Connections", TrackGeometrySchemas.DispatchBlockEntityConnections)
            // BlockPosFormatAndRenamesFix's addBlockEntityRules: minecraft:beehive's FlowerPos and
            // minecraft:end_gateway's ExitPortal both rename+reshape {X,Y,Z} -> IntArray[3], same as
            // the entity-level fields already fixed in EntitySchema (WanderTarget/HivePos/etc.).
            .Transform("FlowerPos", EntitySchema.MigratePositionField("flower_pos"))
            .Transform("ExitPortal", EntitySchema.MigratePositionField("exit_portal"))
            .Defer("ConnectedInput", "wraps a Controller position + Data payload -- not yet reviewed for ID content")
            .Defer("GroupedItems", "wraps a 'Grid' -- likely nested item data, not yet reviewed")
            .Defer("BogeyData", "train bogey cosmetic style -- BogeyStyle may be a data-driven registry ID")
            .Defer("Printer", "Create schematic printer state -- DeferredBlocks may carry block IDs, not yet reviewed")
            .Defer("BoundDimension", "dimension ID needs target-existence check")
            .Defer("InteractionPoints", "list of compounds of unconfirmed shape (Create contraption-actor interaction points?) -- not yet reviewed for ID content")
            .Defer("Welds", "list of strings of unconfirmed meaning (train/bogey coupling identifiers?) -- not yet reviewed, could be names/UUIDs or could be content references")
            .Defer("LootTable", "loot table ID needs target-existence check (a modded table may not exist on target)")
            // Confirmed real via ConversionContext's item-hiding guard: a real mob-spawner SpawnData
            // configures an equipped mob (HandItems/ArmorItems), not just a bare "id" -- the previous
            // blanket Defer never looked inside far enough to notice. SpawnPotentials shares the same
            // {entity: {...}} nested-entity shape (vanilla's weighted-entity-list format) but hasn't
            // been confirmed populated with equipment in this world yet -- left deferred until real
            // content proves otherwise, per this project's evidence-driven default.
            .Recurse("SpawnData", SpawnDataEntry)
            .Defer("SpawnPotentials", "mob spawner's weighted entity list -- same nested-entity-ID concern as SpawnData, not yet confirmed populated with equipment")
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
                // banner / sign -- CustomName handled separately below (Transform), not PassThrough,
                // for the real ominous-banner case (see DispatchBlockEntityCustomName's own doc comment)
                "Patterns", "front_text", "back_text",
                // brewing stand
                "BrewTime", "Fuel", "LootTableSeed",
                // fuel-consuming captured block (e.g. a Storage entry riding a contraption) -- boolean flag, no IDs
                "NoFuel",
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
                // block-position references (Y/Z/X compounds) -- no content IDs, just coordinates.
                // "FlowerPos" (beehive)/"ExitPortal" (end_gateway) handled separately below (Transform),
                // not PassThrough -- real BlockPosFormatAndRenamesFix rename+reshape into
                // "flower_pos"/"exit_portal" IntArray[3] (see EntitySchema.MigratePositionField).
                "Controller", "Breaking", "TargetTrack", "BoundLocation",
                "TargetOffset", "LastPos", "AffectedAreaTo", "AffectedAreaFrom",
                // vanilla furnace multi-slot cooking (post-1.20), copper oxidation, misc numeric/
                // boolean/string-enum mechanism state discovered validating the full real world
                "CookingTimes", "CookingTotalTimes", "NeedsSpeedUpdate", "waxed", "locked",
                "rotation", "CountDown", "Cover", "Phase", "SkullOwner", "InitialOffset", "Color",
                "Value", "NeedsUpdate", "Ticks", "Finished", "Age", "ExactTeleport",
                "Temperature", "FermentTimeTotal", "FermentTime", "Dye", "last_interacted_slot",
                "TracksCreated", "RecipeIndex", "fuelLevel", "burnTimeRemaining", "Smoothing",
                "LastGenerated", "QueueAssembly", "isSoul", "Overlay", "Power", "Activate",
                "LastReportedCurrentFloor", "ShortName", "LongName", "ColumnTarget", "ColumnActive",
                "NeedWater", "EnginePower", "Direction", "EnginePos", "TotalUseTicks", "StartAngle",
                "TargetAngle", "Signal", "UniqueId", "MeltingTime", "CachedWasUpsideDown", "Bezier",
                "Pointer", "VanillaTag", "Air", "CapacityEnchantment", "Entity", "EffectTicks",
                "PreferredSpoutput", "leech",
                // more Create-ish numeric/boolean mechanism state and a lowercase "color"/direction
                // string, found validating the full real (updated) world -- no content IDs
                "MovementProgress", "TargetPointIndex", "Disabled", "color", "Facing");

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
                "Railways_DataVersion", "DataVersion", "Status")
            .RecurseList("sections", Section)
            .Transform("block_entities", BannerSchemas.DispatchBlockEntities)
            .Recurse("structures", Structures)
            // §6.3.1 documented this chunk-level "entities" key as "a benign leftover stub, always
            // empty" (distinct from the real per-chunk entity list in the separate entities/ region
            // files) and it was PassThrough'd on that assumption. ConversionContext's item-hiding guard
            // found that assumption wrong at least once (a real HandItems entry nested inside it in
            // world_sample) -- walk it with the same EntitySchema.Entity used for the real entities/
            // files rather than trusting it's always empty.
            .RecurseList("entities", EntitySchema.Entity);
    }

    /// <summary>
    /// A block entity's own "id" almost always needs the same target-existence-check-and-substitute
    /// treatment as any block/item id -- but not always: see
    /// <see cref="Substitutions.BlockEntityIdUnchanged"/>'s own doc comment for the one confirmed real
    /// exception (farmersdelight:basket, whose block-entity TYPE is shared unchanged across the block's
    /// own wood-variant rename). Checked first; every other id falls through to the ordinary
    /// <see cref="Substitutions.BlockAndItemIds"/> substitute-or-defer logic, unchanged from before.
    /// </summary>
    public static void DispatchBlockEntityIdSubstitution(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is StringTag st)
        {
            if (Substitutions.BlockEntityIdUnchanged.Contains(st.Value))
            {
                ctx.MarkHandled();
                return;
            }
            if (Substitutions.BlockAndItemIds.TryGetValue(st.Value, out string? replacement))
            {
                parent[key] = new StringTag(key, replacement);
                ctx.ReportSubstituted(path, st.Value, replacement);
                return;
            }
        }
        ctx.Defer(path, parent[key],
            "block entity ID needs target-existence check (§6.3) -- a surviving block " +
            "does not imply a surviving block entity (§6.3.2, Create's encased_fluid_pipe)");
    }
}
