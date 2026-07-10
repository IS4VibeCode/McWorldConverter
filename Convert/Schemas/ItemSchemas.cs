namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// The 1.20.1 item-stack shape and everything that nests inside it. Phase 1 (CLAUDE.md §5) leaves
/// item stacks in 1.20.1 shape -- DFU componentizes vanilla items in Phase 2, and Phase 3 handles
/// modded containers DFU can't reach. So this schema's job isn't to rewrite `tag`/`Count`; it's to
/// find every ID inside an item stack that might need a target-existence check or remap, wherever
/// that item is nested (chest, shulker box, bundle, block-entity-as-item, ...).
/// </summary>
public static class ItemSchemas
{
    public static readonly CompoundSchema EnchantmentEntry = new("EnchantmentEntry");
    public static readonly CompoundSchema MobEffectEntry = new("MobEffectEntry");
    public static readonly CompoundSchema TrimEntry = new("TrimEntry");
    public static readonly CompoundSchema ItemStack = new("ItemStack");
    public static readonly CompoundSchema ItemTag = new("ItemTag");

    /// <summary>The <c>{ Size, Items: [...] }</c> wrapper shape a non-vanilla container uses in
    /// place of a bare list for its own "Items" key (observed: a backpack-style item).</summary>
    public static readonly CompoundSchema SizedItemsWrapper = new("SizedItemsWrapper");

    /// <summary>Cached block-entity NBT on a placed-block-as-item (shulker box, banner, ...).
    /// Shares its shape with chunk block entities (see ChunkSchema.BlockEntity) but a separate
    /// instance since the two contexts may end up diverging (e.g. position fields only in chunks).</summary>
    public static readonly CompoundSchema BlockEntityTag = new("BlockEntityTag");

    /// <summary>Goat horn (or similar instrument item) tuning reference.</summary>
    public static readonly CompoundSchema TuningEntry = new("TuningEntry");

    static ItemSchemas()
    {
        EnchantmentEntry
            .PassThrough("lvl")
            .Defer("id", "enchantment ID needs target-existence check (§6.3.4) -- data-driven, moddable");

        MobEffectEntry
            .PassThrough("Amplifier", "Duration", "Ambient", "ShowParticles", "ShowIcon")
            .Defer("Id", "legacy numeric effect id (pre-Flattening); prefer quilt:id when present (§6.3.4)")
            .Defer("quilt:id", "potion/effect ID needs target-existence check (§6.3.4)");

        // Armor trim: another data-driven, moddable registry pair, same treatment as enchantments/potions.
        TrimEntry
            .Defer("material", "trim material ID needs target-existence check (data-driven registry)")
            .Defer("pattern", "trim pattern ID needs target-existence check (data-driven registry)");

        TuningEntry
            .Defer("id", "instrument/tuning ID needs target-existence check (data-driven registry, like enchantments/potions)");

        SizedItemsWrapper
            .PassThrough("Size")
            .RecurseList("Items", ItemStack);

        ItemStack
            .PassThrough("Count", "Slot")
            .Defer("id", "item ID needs target-existence check (§6.3, §4a)")
            .Recurse("tag", ItemTag)
            // Some mods (Inmis backpacks?) wrap the stack one level deeper: Items[] -> { Stack: {id, Count, tag} }
            // rather than Items[] holding the stack fields directly. Registering it on ItemStack itself is
            // harmless for plain stacks (the key just never appears there) and covers both shapes uniformly.
            .Recurse("Stack", ItemStack)
            // Create's "TransportedItemStack" (belt/funnel/mechanical-arm item-in-transit tracking)
            // wraps the real stack one level deeper under "Item" instead of holding id/Count/tag
            // directly, alongside its own position-tracking fields. Same self-tolerant trick as
            // "Stack" above -- registering both shapes on one schema object, since a given compound
            // will only ever have one shape's keys present.
            .Recurse("Item", ItemStack)
            .PassThrough("InDirection", "Angle", "Offset", "PrevPos", "PrevOffset", "InSegment", "Pos", "Locked");

        ItemTag
            .RecurseList("Enchantments", EnchantmentEntry)
            .RecurseList("StoredEnchantments", EnchantmentEntry)
            .Defer("Potion", "potion type ID needs target-existence check (§6.3.4) -- data-driven, moddable")
            .RecurseList("CustomPotionEffects", MobEffectEntry)
            .Recurse("Trim", TrimEntry)
            // "Items" means different things for different mods -- see RecurseListOrCompound's doc.
            .RecurseListOrCompound("Items", ItemStack, SizedItemsWrapper)
            .RecurseList("Inventory", ItemStack) // backpack-style mods nest their own inventory here
            .RecurseList("ChargedProjectiles", ItemStack) // loaded crossbow ammo
            .Recurse("BlockEntityTag", BlockEntityTag)
            .Recurse("tuning", TuningEntry) // goat horn / instrument item tuning reference
            .Recurse("target", ItemStack) // nested item-stack reference (e.g. a filter's remembered target item)
            .PassThrough("index") // paired with "target" above
            .Defer("sherds", "decorated pot shard IDs need target-existence check (data-driven since 1.20)")
            .Defer("block", "looks like a cached block reference or lang key (e.g. compass/waystone tracking); origin not yet confirmed")
            .Defer("instrument", "instrument ID; likely vanilla goat horn, verify if moddable")
            .Defer("Contraption",
                "Create's moving-contraption snapshot -- CLAUDE.md's largest documented research task " +
                "(§4a, §6.3.3 category 3). A real example exists on a create:minecart_contraption item: " +
                "Type/Blocks/FluidStorage/SubContraptions/CapturedMultiblocks/DisabledActors/Actors/Superglue. " +
                "Needs a dedicated schema, not a blanket defer, once we get to Create's contraption format.")
            .PassThrough(
                "Damage", "RepairCost", "Unbreakable", "display", "HideFlags", "CustomModelData",
                "AttributeModifiers", "SkullOwner", "Fireworks", "Charged", "charged", "blockPos",
                // written book fields -- cosmetic text, no game-content IDs
                "pages", "author", "title", "resolved", "generation",
                // bucket-of-mob items hoist partial entity state directly into the item tag
                "Air", "glide", "nether_upgrade", "struck", "copper_upgrade",
                // Immersive Melodies (note-block/record mod) state -- config data, no IDs
                "enabled_tracks", "melody", "playing", "start_time", "music_url",
                // Create minecart contraption / misc small flags and book-like variants, no IDs
                "linked", "Type", "Readonly", "Pages", "PreviouslyOpenedPage",
                // Create Display Link / lectern-style block position reference; filtered search title
                "SelectedConductor", "filtered_title",
                // Create "filter" item's own matching flags
                "RespectNBT", "Blacklist");

        BlockEntityTag
            .Defer("id", "block entity ID needs target-existence check (§6.3)")
            .RecurseList("Items", ItemStack)
            .Defer("note_block_sound", "sound event ID needs target-existence check")
            .Defer("sherds", "decorated pot shard IDs need target-existence check (data-driven since 1.20)")
            .PassThrough("CustomName", "Patterns", "LootTableSeed", "Options", "Base") // Base: banner base color (Int)
            .Defer("LootTable", "loot table ID needs target-existence check (a modded table may not exist on target)");
    }
}
