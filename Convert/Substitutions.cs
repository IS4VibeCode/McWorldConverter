namespace McWorldConverter.Convert;

/// <summary>
/// CLAUDE.md §4a's "substitute" rule: curated 1:1 ID replacements for content confirmed absent from
/// the target, each justified against direct evidence (jar decompilation, real-world NBT inspection)
/// rather than memory, per CLAUDE.md §9. Applied wherever a block/item id needs a target-existence
/// check (<see cref="Schemas.ChunkSchema.BlockPaletteEntry"/>, <see cref="Schemas.ChunkSchema.BlockEntity"/>,
/// <see cref="Schemas.ItemSchemas.ItemStack"/>, <see cref="Schemas.ItemSchemas.BlockEntityTag"/>):
/// a hit rewrites the id in place, a miss falls back to the existing defer-pending-oracle behavior.
/// </summary>
public static class Substitutions
{
    /// <summary>
    /// create_enchantment_industry:disenchanter was removed by the mod's own 2.4.2 NeoForge port
    /// (confirmed: no disenchanter blockstate/lang entry in create-enchantment-industry-2.4.2.jar).
    /// Its own ponder/tutorial text says to use Create's own generic "Item Drain"
    /// (<c>create:item_drain</c>, confirmed present in create-1.21.1-6.0.10.jar's assets -- NOT a
    /// create_enchantment_industry-namespaced block) to pour Liquid Experience out of items, paired
    /// with a Mechanical Grindstone ("Grinder", <c>create_enchantment_industry:mechanical_grindstone</c>)
    /// for the reconstructed mechanic. This substitution only rewrites the single existing block/item
    /// id 1:1 to create:item_drain -- placing a second block (the Grinder) at a new position is out
    /// of scope for Phase 1 (no new-position block-placement infrastructure exists), so a human still
    /// has to place the Mechanical Grindstone by hand. That's deliberate, matching the user's own
    /// framing: "it will not work, because the mechanism is different, but it will be obvious what to
    /// do with it" -- an Item Drain sitting where the Disenchanter was is exactly that "obvious" cue.
    ///
    /// Confirmed against real disenchanter block entities (world/region/r.1.-1.mca, chunks (21,17)
    /// and (20,18)): their state is a Create-standard fluid tank list (Tanks[].TankContent, holding
    /// create_enchantment_industry:experience -- the actual stored Liquid XP) plus, in one case, a
    /// HeldItem (a real create:experience_nugget riding a belt into the machine). Both fields are
    /// already recursed/passed-through unchanged by ChunkSchema.BlockEntity, so this id rewrite alone
    /// should carry them forward into the new block entity instead of the whole thing being silently
    /// discarded as an unrecognized block entity id on load -- which is also the most likely root
    /// cause of the user's separately-reported "fluid tanks that were empty (had XP before)".
    ///
    /// Whether create:item_drain's real (compiled) block entity class actually accepts "Tanks" /
    /// "HeldItem" in this exact shape is NOT confirmed (no decompile of the compiled BE class was
    /// done, only its blockstate/lang existence) -- per CLAUDE.md §9 this is a hypothesis until the
    /// next real server test log confirms or refutes it.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BlockAndItemIds = new Dictionary<string, string>
    {
        ["create_enchantment_industry:disenchanter"] = "create:item_drain",
    };

    /// <summary>
    /// The source world actually uses <c>niftycarts</c> (confirmed: minecraft/mods/niftycarts-20.1.3.jar,
    /// and world/data/niftycarts.dat per CLAUDE.md §2), not astikorcartsredux -- the user's "AstikorCarts
    /// Redux" download is a different fork/rename of the same mod lineage being used as its designated
    /// NeoForge-side substitute (confirmed via jar decompile: both register the same five-ish cart
    /// entity types under different modids). Four of five map cleanly by local name; the fifth
    /// (<c>niftycarts:postilion</c> -- a mounted-rider/coachman entity) has no
    /// <c>astikorcartsredux</c> counterpart (its lang file has "reaper"/"seed_drill" instead) and is
    /// deliberately left unmapped so it falls through to the existing "defer, needs a human decision"
    /// path rather than being silently guessed at.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> EntityIds = new Dictionary<string, string>
    {
        ["niftycarts:supply_cart"] = "astikorcartsredux:supply_cart",
        ["niftycarts:hand_cart"] = "astikorcartsredux:hand_cart",
        ["niftycarts:plow"] = "astikorcartsredux:plow",
        ["niftycarts:animal_cart"] = "astikorcartsredux:animal_cart",
        // niftycarts:postilion intentionally omitted -- no target counterpart, see doc comment above.
    };
}
