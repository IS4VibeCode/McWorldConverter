namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// Create's "Contraption" snapshot -- a moving structure (minecart contraption, train carriage, etc.)
/// that carries a full copy of the blocks/block-entities/items it captured, entirely independent of
/// the normal chunk save format (CLAUDE.md §4a: "a drill with a chest on it is a container living
/// inside an entity"). Previously a single blanket <c>Defer</c> on <see cref="EntitySchema"/>'s entity
/// root; the user has since populated <c>world_sample</c> with real trains whose carriages carry this
/// exact shape both as a normal entity (<see cref="EntitySchema"/>) <i>and</i> embedded inside
/// <c>world/data/create_tracks.dat</c>'s own <c>Trains</c> list (<see cref="CreateTracksSchema"/>) --
/// this schema is shared by both call sites.
/// <para/>
/// <c>Blocks.Palette</c>/<c>Blocks.BlockList[].Data</c> reuse <see cref="ChunkSchema.BlockPaletteEntry"/>
/// and <see cref="ChunkSchema.BlockEntity"/> directly rather than duplicating them -- confirmed via
/// real content that a captured block's <c>Data</c> compound is shaped exactly like an ordinary block
/// entity (same <c>id</c>, same <c>material_data</c>/<c>Item</c>/<c>Material</c> fields already handled
/// there), just without <c>x</c>/<c>y</c>/<c>z</c> (replaced by <c>BlockList[].Pos</c>, a packed relative
/// offset the schema doesn't need to touch).
/// </summary>
public static class ContraptionSchema
{
    /// <summary>
    /// Registered wherever a "Contraption" field is reached (a plain entity's own field via
    /// <see cref="EntitySchema"/>, or a nested reference inside an item's own tag via
    /// <see cref="ItemSchemas"/>' <c>ItemTag</c>) in place of a plain <c>Recurse(key, Contraption)</c>.
    /// Runs the ordinary schema walk, then proactively componentizes every item stack found anywhere
    /// inside (<see cref="ItemComponentization.ComponentizeNestedItemsRecursively"/>) -- confirmed
    /// necessary not only for the item form (<c>create:minecart_contraption_data</c>, where the whole
    /// compound becomes a real component and DFU can never reach it again) but ALSO for a Contraption
    /// reached as a plain entity field: a real live test found an enchanted book's enchantment still
    /// didn't survive inside a placed <c>create:contraption</c> entity's own captured chest, confirming
    /// DFU doesn't reliably walk this deep into entity-embedded data either -- the same class of gap
    /// already flagged (but left unfixed, pending real confirmation) for entity-held equipment in
    /// CLAUDE.md §6.5.27. Since a Contraption's item content needs this treatment unconditionally
    /// regardless of which context it was reached from, this is now the ONLY way "Contraption" gets
    /// processed anywhere in the schema -- there is no plain, non-componentizing path left.
    /// </summary>
    public static void DispatchContraptionField(NoNBT.Tags.CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not NoNBT.Tags.CompoundTag contraption) { ctx.ReportUnknown(path, parent[key]); return; }
        ApplyFully(contraption, path, ctx);
        ctx.MarkHandled();
    }

    /// <summary>Shared by <see cref="DispatchContraptionField"/> and
    /// <see cref="ItemComponentization"/>'s own minecart-contraption-item componentization, so both
    /// paths run the identical ordinary-schema-walk-then-componentize-items sequence.</summary>
    public static void ApplyFully(NoNBT.Tags.CompoundTag contraption, string path, ConversionContext ctx)
    {
        Contraption.Apply(contraption, path, ctx);
        ItemComponentization.ComponentizeNestedItemsRecursively(contraption, path, ctx);
    }

    public static readonly CompoundSchema Contraption = new("Contraption");
    public static readonly CompoundSchema Blocks = new("Contraption.Blocks");
    public static readonly CompoundSchema BlockListEntry = new("Contraption.BlockListEntry");
    public static readonly CompoundSchema Actor = new("Contraption.Actor");

    /// <summary>An actor's "Data" compound -- shape varies per actor type, tolerated on one schema
    /// object since only one shape's keys are ever present in a given instance (same trick as
    /// ItemSchemas.ItemStack's Stack/Item wrapper tolerance). "frequencies" (confirmed real via
    /// ConversionContext's item-hiding guard -- a movement-direction-keyed redstone-link actor,
    /// jump/forward/sneak/left/right/backward, each holding two linked item stacks, the same "linked
    /// item stack" concept as BlockEntity's own FrequencyFirst/FrequencyLast) was the actor type this
    /// project's own doc comment predicted might hold a real item stack, now confirmed.</summary>
    public static readonly CompoundSchema ActorData = new("Contraption.Actor.Data");

    /// <summary>One movement direction's pair of linked-frequency item stacks under Actor.Data's
    /// "frequencies" map.</summary>
    public static readonly CompoundSchema FrequencyEntry = new("Contraption.Actor.FrequencyEntry");

    /// <summary>One entry of a Contraption's (or a train carriage's own EntityPositioning entry's)
    /// "Storage" list -- confirmed real via ConversionContext's item-hiding guard to be real carriage
    /// cargo, exactly the "a drill with a chest on it is a container living inside an entity" case
    /// CLAUDE.md §4a already named. Shape confirmed via a real populated example (a minecart
    /// contraption item's own Storage): <c>{Data: {Size, Items: [...]}}</c> -- identical to
    /// <see cref="ChunkSchema.OrderedInventory"/>, just wrapped one level deeper under "Data".</summary>
    public static readonly CompoundSchema StorageEntry = new("Contraption.StorageEntry");

    static ContraptionSchema()
    {
        Contraption
            // Discriminator strings ("carriage", "minecart_contraption", ...), not registry IDs.
            .PassThrough("Type", "AssemblyDirection")
            .PassThrough("Anchor", "BoundsFront")
            .Recurse("Blocks", Blocks)
            // Position-only bookkeeping -- no IDs, just relative coordinates/vectors.
            .PassThrough("Superglue", "Seats", "Interactors")
            .PassThrough("BottomlessSupply", "BackBlazeConductor", "FrontBlazeConductor",
                         "FrontControls", "BackControls", "TicksSinceLastExchange", "Stalled")
            .RecurseList("Actors", Actor)
            // All observed empty in every real sample so far -- deferred rather than assumed safe,
            // since none of these have been seen with real (non-empty) content yet.
            .Defer("FluidStorage", "Create fluid tank content on a contraption -- old Amount/Variant/" +
                                    "Capacity shape needs the same reshape as FluidTankSchemas' Tanks " +
                                    "handling once a populated real sample is seen (empty in every " +
                                    "sample checked so far)")
            .Defer("FluidFuelStorage", "same as FluidStorage, separate fuel tank -- empty in every sample so far")
            .Defer("SubContraptions", "nested contraption-within-contraption -- recursive, empty in every sample so far")
            .Defer("CapturedMultiblocks", "empty in every sample checked so far, shape unconfirmed")
            .Defer("ConductorSeats", "empty in every sample checked so far, shape unconfirmed (player/seat assignment?)")
            .Defer("DisabledActors", "empty in every sample checked so far, likely a list of actor indices")
            .RecurseList("Storage", StorageEntry) // real carriage cargo, see StorageEntry's doc comment
            .Defer("SoundQueue", "Sources may hold sound event IDs needing target-existence check, not yet reviewed")
            // Seen on a windmill/sail-type contraption -- plain orientation/extension state, no IDs.
            .PassThrough("Facing", "Sails", "Orientation", "ExtensionLength", "InitialLength")
            .Defer("Passengers", "empty in every sample checked so far -- if populated, likely a nested entity (rider), same shape as EntitySchema's own Passengers handling")
            // createbigcannons extends the Contraption compound directly with its own namespaced keys.
            .PassThrough("createbigcannons:fragile_blocks") // list of packed block positions (Long), no IDs
            .Defer("createbigcannons:cannon_loading_colliders", "empty in every sample checked so far -- unconfirmed shape, possibly entity/collider references")
            // Confirmed real (a full-world run): a generic sign-post/rotation-lock discriminator plus
            // createbigcannons' own cannon-carriage extension fields -- ballistic trajectory tracking
            // (Column/ContactY family) and cannon barrel state (Front/BackExtensionLength/HasFired),
            // all plain numeric/boolean/position state, no IDs except CannonMaterial below.
            .PassThrough("InitialOrientation", "RotationMode")
            .PassThrough("FrontExtensionLength", "BackExtensionLength", "LocalStartingPos", "HasFired")
            .PassThrough("Column", "InitialOffset", "MinContactY", "MaxContactY", "ContactY", "Arrived")
            .Substitute("CannonMaterial", Substitutions.BlockAndItemIds, "createbigcannons cannon barrel material block id needs target-existence check (§6.3)");

        Blocks
            .RecurseList("Palette", ChunkSchema.BlockPaletteEntry)
            .RecurseList("BlockList", BlockListEntry);

        BlockListEntry
            .PassThrough("Pos", "State")
            .Recurse("Data", ChunkSchema.BlockEntity);

        // A contraption "actor" -- a captured block that has its own per-tick moving-structure behavior
        // (seat, door, drill, deployer, redstone-link, etc.). "Data" varies per actor type -- see
        // ActorData's own doc comment.
        Actor
            .PassThrough("Stall", "RelativeMotion", "Motion", "FirstMovement", "Position", "Pos")
            .Recurse("Data", ActorData);

        ActorData
            .PassThrough("Open", "SeatIndex") // door / seat actor state, no IDs
            // A raw Int, never a content reference in this codebase (every real registry ID this
            // whole project has found is a namespaced string) -- almost certainly an internal
            // correlation index for a "breaker"-type actor (e.g. a rotational saw/drill), not a lookup
            // into any registry.
            .PassThrough("BreakerId")
            .PassThrough("WorkingPos") // plain {X,Y,Z} position (e.g. a drill/saw's target block), no ID content
            .PassThrough("BreakingPos") // same shape/concern as WorkingPos, a second position field on the same breaker-type actor
            .PassThrough("Progress", "TicksUntilNextProgress") // plain numeric drilling-progress state, no IDs
            // Confirmed real via ConversionContext's item-hiding guard: a deployer-type actor really
            // does hold a real item stack, exactly as this schema's own doc comment had predicted
            // before any real sample confirmed it.
            .Recurse("HeldItem", ItemSchemas.ItemStack)
            .RecurseMap("frequencies", FrequencyEntry); // direction-keyed redstone-link actor (jump/forward/sneak/left/right/backward)

        FrequencyEntry
            .Recurse("first", ItemSchemas.ItemStack)
            .Recurse("second", ItemSchemas.ItemStack);

        StorageEntry
            .PassThrough("Pos") // sibling relative-position field alongside "Data", same pattern as BlockListEntry's own Pos/State
            // Confirmed real via a second full-world run: a Storage entry's "Data" can carry fields
            // beyond plain Size/Items (e.g. "NoFuel" on what's presumably a fuel-consuming captured
            // block) -- switched from the narrower OrderedInventory to the full BlockEntity schema,
            // matching BlockListEntry's own precedent that a captured block's Data is shaped exactly
            // like an ordinary block entity.
            .Recurse("Data", ChunkSchema.BlockEntity);
    }
}
