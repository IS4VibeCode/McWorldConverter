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
    /// The correct replacement is the mod's own <c>create_enchantment_industry:grindstone_drain</c> --
    /// a single block that already combines Create's generic Item Drain with a grindstone (confirmed
    /// present via jar lang key: "block.create_enchantment_industry.grindstone_drain"), not the two
    /// separate blocks (Item Drain + Mechanical Grindstone) originally guessed at from the mod's
    /// ponder text. User correction: "the grindstone is a part of the Item Drain itself... it is a
    /// different block: create_enchantment_industry:grindstone_drain... we should also use this for
    /// replacement in inventory, not only the block form." Applies identically to both the item and
    /// block cases -- no multi-block placement needed, this is a plain 1:1 id rewrite.
    ///
    /// Confirmed against real disenchanter block entities (world/region/r.1.-1.mca, chunks (21,17)
    /// and (20,18)): their state is a Create-standard fluid tank list (Tanks[].TankContent, holding
    /// create_enchantment_industry:experience -- the actual stored Liquid XP, reshaped to the target
    /// Create 6.x fluid-tank format by FluidTankSchemas.ReshapeTankContent) plus, in one case, a
    /// HeldItem (a real create:experience_nugget riding a belt into the machine). Both fields are
    /// already recursed/reshaped/passed-through by ChunkSchema.BlockEntity, so this id rewrite alone
    /// should carry them forward into the new block entity instead of the whole thing being silently
    /// discarded as an unrecognized block entity id on load.
    ///
    /// Whether create_enchantment_industry:grindstone_drain's real (compiled) block entity class
    /// actually accepts "HeldItem" in this exact shape is NOT confirmed (no decompile of the compiled
    /// BE class was done) -- per CLAUDE.md §9 this is a hypothesis until the next real server test log
    /// confirms or refutes it.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BlockAndItemIds = new Dictionary<string, string>
    {
        ["create_enchantment_industry:disenchanter"] = "create_enchantment_industry:grindstone_drain",

        // easy_npc:easy_npc_wand's function moved to a separate mod in the current target set:
        // confirmed present as easy_npc_config_ui:easy_npc_wand
        // (easy_npc_config_ui-neoforge-1.21.1-6.25.0.jar's lang file: "item.easy_npc_config_ui.easy_npc_wand").
        // User correction: "EasyNPC does have the wand, it is easy_npc_config_ui:easy_npc_wand in a
        // different mod." Plain namespace substitution, item-only (no block form).
        ["easy_npc:easy_npc_wand"] = "easy_npc_config_ui:easy_npc_wand",

        // brewinandchewin's own 4.5.0 NeoForge port renamed this block+item (confirmed via lang-key
        // diff: source 3.0.6 jar has "block.brewinandchewin.item_coaster", target 4.5.0 jar only has
        // "block.brewinandchewin.coaster"). Applies to both the block palette entry and the item id
        // (§6.5.28).
        ["brewinandchewin:item_coaster"] = "brewinandchewin:coaster",

        // CORRECTION to the comment above: "brewinandchewin:tankard itself is unchanged" was WRONG --
        // that was based on a lang-key check alone, which only proves a translation string still exists,
        // not that the block is still registered (the exact same stale-lang-key mistake already caught
        // elsewhere in this project). A real live registry dump (/dumpregistries against both a real
        // 1.20.1 and 1.21.1 server, see java/registry-dumper-*) confirms the target's own BnCBlocks.java
        // has no separate tankard block class at all anymore -- only the generic "coaster" display stand
        // (umpaz's own CoasterBlock, ContainerHelper-backed bare "Items" list, confirmed via source in
        // java/BrewinAndChewin) survives; "tankard" is now purely a drinkable Item. A real placed source
        // tankard block entity's own shape ({id, x, y, z, keepPacked, Items: [{Slot, id, Count}]}) already
        // matches CoasterBlockEntity's real save shape field-for-field (both use vanilla's plain
        // ContainerHelper bare-Items convention, no wrapper) -- so this is a pure id substitution, no
        // reshaping needed, applied uniformly to both the block palette entry and the block entity's own
        // "id" field by the existing generic dispatch. Confirmed real content: multiple real placed
        // tankards found holding a real filled-tankard item (e.g. brewinandchewin:beer).
        ["brewinandchewin:tankard"] = "brewinandchewin:coaster",

        // villager-hats' NeoForge port (1.7.2+1.21) renamed the mod's own namespace from "villager-hats"
        // (with a hyphen) to "villagerhats" (no hyphen) -- confirmed via each jar's own asset path
        // (assets/villager-hats/... vs assets/villagerhats/...). All 7 item ids are otherwise unchanged.
        // This fully explained a live-test report of "all Villager Hats hats are missing" (§6.5.28).
        ["villager-hats:farmer_hat"] = "villagerhats:farmer_hat",
        ["villager-hats:fletcher_hat"] = "villagerhats:fletcher_hat",
        ["villager-hats:fisherman_hat"] = "villagerhats:fisherman_hat",
        ["villager-hats:armorer_hat"] = "villagerhats:armorer_hat",
        ["villager-hats:shepherd_hat"] = "villagerhats:shepherd_hat",
        ["villager-hats:librarian_hat"] = "villagerhats:librarian_hat",
        ["villager-hats:butcher_hat"] = "villagerhats:butcher_hat",

        // sootychimneys' block ids are all unchanged between the source (SootyChimneysFabric-1.1.0.jar)
        // and target (sootychimneys-neoforge-1.3.5.jar) jars -- only the shared block-entity TYPE id
        // changed, confirmed via bytecode disassembly of each side's registration:
        // source (me.otomir23.sootychimneys.setup.ModBlockEntities): registers under the literal string
        // "chimney_block_entity" -> full id "sootychimneys:chimney_block_entity".
        // target (io.github.mortuusars.sootychimneys.SootyChimneys$BlockEntityTypes): registers under
        // "chimney" -> full id "sootychimneys:chimney". A surviving block does not imply a surviving
        // block entity (CLAUDE.md §6.3.2, Create's encased_fluid_pipe) -- this was exactly that case,
        // just a rename rather than a removal. Confirmed safe as a plain id rewrite with no NBT shape
        // migration needed: neither side's ChimneyBlockEntity class overrides saveAdditional/
        // loadAdditional at all -- it holds no persisted per-instance data, purely a client-side smoke-
        // particle emitter driven by the block state (task #60).
        ["sootychimneys:chimney_block_entity"] = "sootychimneys:chimney",

        // farmersrespite's 14 "brew strength" prefix variants (confirmed via lang-key diff, §6.5.28)
        // were replaced by the target port's brew-ADDITIVE suffix system on the plain-named item, not
        // discontinued -- confirmed present in both jars' own lang files
        // (Farmersrespite-Fabric-3.0.8.jar's source ids vs. farmersrespite-1.21.1-3.0.0.jar's target
        // ids). User's explanation, matching vanilla potion brewing conventions: "strong" (like
        // glowstone -- amplifies effect) -> "_with_sugar"; "long" (like redstone -- extends duration,
        // reduces potency) -> "_with_milk". Recipes changed on the target side but the resulting
        // effect is the same, per the user -- a plain 1:1 id rewrite, no data reshape needed (these are
        // ordinary food items, same shape as any other farmersrespite drink).
        ["farmersrespite:strong_green_tea"] = "farmersrespite:green_tea_with_sugar",
        ["farmersrespite:strong_yellow_tea"] = "farmersrespite:yellow_tea_with_sugar",
        ["farmersrespite:strong_black_tea"] = "farmersrespite:black_tea_with_sugar",
        ["farmersrespite:strong_purulent_tea"] = "farmersrespite:purulent_tea_with_sugar",
        ["farmersrespite:strong_rose_hip_tea"] = "farmersrespite:rose_hip_tea_with_sugar",
        ["farmersrespite:strong_coffee"] = "farmersrespite:coffee_with_sugar",
        ["farmersrespite:strong_apple_cider"] = "farmersrespite:apple_cider_with_sugar",
        ["farmersrespite:strong_melon_juice"] = "farmersrespite:melon_juice_with_sugar",
        ["farmersrespite:long_green_tea"] = "farmersrespite:green_tea_with_milk",
        ["farmersrespite:long_yellow_tea"] = "farmersrespite:yellow_tea_with_milk",
        ["farmersrespite:long_black_tea"] = "farmersrespite:black_tea_with_milk",
        ["farmersrespite:long_dandelion_tea"] = "farmersrespite:dandelion_tea_with_milk",
        ["farmersrespite:long_coffee"] = "farmersrespite:coffee_with_milk",
        ["farmersrespite:long_apple_cider"] = "farmersrespite:apple_cider_with_milk",

        // Aurora's Decorations split amethyst/redstone/wall lanterns into a separate mod, Aurora's
        // Lanterns, which ships its own registry-alias backward-compat layer
        // (dev.lambdaurora.auroraslanterns.compat.AurorasDecoDataUpper) covering ground-placed
        // amethyst_lantern/redstone_lantern, the shared wall-lantern block entity type, and
        // wall-mounted vanilla/soul/amethyst lanterns -- none of those need a substitution here, their
        // old ids keep resolving via that alias mechanism as long as Aurora's Lanterns is loaded.
        //
        // aurorasdeco:copper_sulfate_lantern itself did NOT move (still ours) -- but its wall-mounted
        // variant gets swept up by Aurora's Lanterns' own generic "any LanternBlock in the registry"
        // scan and re-registered under a NEW id, auroraslanterns:wall_lantern/aurorasdeco/copper_sulfate
        // (their own id-generation scheme prefixes a foreign lantern's namespace into the path). Their
        // own compat alias for this specific case has a real bug (confirmed via source read and a live
        // world scan: 24 real placed blocks affected) -- it reconstructs the alias source as
        // "aurorasdeco:wall_lantern/aurorasdeco/copper_sulfate" (doubling the namespace) instead of the
        // real old id below, so it never fires. Reported to the mod author with a fix; substituting
        // here too so we don't have to wait on it landing upstream.
        ["aurorasdeco:wall_lantern/copper_sulfate"] = "auroraslanterns:wall_lantern/aurorasdeco/copper_sulfate",

        // VANILLA id renames -- a fundamentally different reason from every entry above (which are all
        // mod-side namespace/id changes). Confirmed via the real DataFixerUpper source itself
        // (net/minecraft/util/datafix/DataFixers.java): every ItemRenameFix/BlockRenameFix registered at
        // a schema whose DataVersion falls strictly between our source (3465) and target (3955) --
        // checked exhaustively across that entire range (schema189/DV3564 through schema225/DV3945, the
        // last schema in the whole file below 3955), not just spot-checked. Only these two exist in
        // range. Normally DFU applies these automatically as part of the real target server's own
        // upgrade -- but for any item we proactively componentize ourselves (ItemComponentization.cs),
        // we write the FINAL 1.21.1 {id, count, components} shape directly, skipping the entire
        // intermediate fixer chain DFU would otherwise walk through -- including these renames. A real
        // user report ("a green shulker box's 61 scutes came back as minecraft:scute, not
        // minecraft:turtle_scute") confirmed this: ItemRenameFix.create(schema199 /* DV 3800 */, "Rename
        // scute item to turtle_scute", ...) never got a chance to run. Safe to apply unconditionally
        // (not just inside componentized paths) since DFU's own fixer is a pure conditional rename --
        // finding the id already renamed, it simply no-ops, so this can't double-apply or conflict.
        ["minecraft:scute"] = "minecraft:turtle_scute",
        // ItemRenameFix.create(schema197 /* DV 3692 */, "Rename grass item to short_grass", ...), paired
        // with the identical BlockRenameFix at the same schema -- applies to both the item and the block
        // palette/block-entity-reference id, both of which this same table is used for.
        ["minecraft:grass"] = "minecraft:short_grass",

        // createdeco (2.0.2 source -> 2.1.3 target) dropped its own copper_door/copper_trapdoor blocks
        // outright -- confirmed via blockstate listing diff: target keeps every other copper_* block
        // (including its own locked_copper_door mechanic) but has no copper_door.json/copper_trapdoor.json
        // at all. Confirmed real reason, not just a silent drop: 1.21.1 vanilla itself added real
        // minecraft:copper_door/minecraft:copper_trapdoor (confirmed via the real mojmap Blocks.java --
        // createdeco's own custom blocks became redundant once vanilla shipped the same feature natively).
        // Both use the identical standard DoorBlock/TrapDoorBlock property set (facing/half/hinge/open/
        // powered), confirmed via createdeco's own blockstate JSON, so this is a pure id substitution --
        // no property reshaping needed. Found via a real live-registry diff (/dumpregistries), 23 + 5
        // real occurrences (placed blocks + held BlockItems) in the world.
        ["createdeco:copper_door"] = "minecraft:copper_door",
        ["createdeco:copper_trapdoor"] = "minecraft:copper_trapdoor",

        // niftycarts:wheel (a crafting-ingredient item, not a cart entity -- see EntityIds' own niftycarts
        // mapping below) was missed by the original cart-entity substitution pass. Confirmed via the
        // target astikorcartsredux jar's own lang file: a direct-named counterpart exists
        // ("item.astikorcartsredux.wheel"). Found via a real live-registry diff (/dumpregistries), 2 real
        // occurrences in the world.
        ["niftycarts:wheel"] = "astikorcartsredux:wheel",

        // niftycarts's 4 plain cart items (supply_cart, hand_cart, plow, animal_cart -- the ENTITY-
        // placing items, distinct from the wheel crafting ingredient above) have no bare counterpart on
        // target at all: astikorcartsredux's own lang file confirms every cart item is wood-species-split
        // (item.astikorcartsredux.oak_animal_cart, spruce_animal_cart, ... 8 species x 5 cart types, no
        // unqualified "animal_cart" item anywhere). Found live: a real niftycarts:animal_cart item was
        // sitting as real cargo inside another cart's own inventory (server log, "Tried to load invalid
        // item"), and confirmed via world_sample: real animal_cart/supply_cart/hand_cart items exist in
        // player inventories (no source-side data to disambiguate wood species, same ambiguity as
        // farmersdelight:basket above). User's explicit decision: use the oak_ variant uniformly.
        ["niftycarts:supply_cart"] = "astikorcartsredux:oak_supply_cart",
        ["niftycarts:hand_cart"] = "astikorcartsredux:oak_hand_cart",
        ["niftycarts:plow"] = "astikorcartsredux:oak_plow",
        ["niftycarts:animal_cart"] = "astikorcartsredux:oak_animal_cart",

        // farmersdelight:basket (2.1.6 source -> 1.3.2 target) was split into two variants,
        // "wooden_basket" and "bamboo_basket" (confirmed via the target jar's own lang file: both
        // "block.farmersdelight.wooden_basket"/"block.farmersdelight.bamboo_basket" exist, source has
        // only the single unqualified "basket"). No source-side data distinguishes which variant a
        // given placement should become -- user's explicit decision: substitute to bamboo_basket
        // uniformly. Plain 1:1 id rewrite; the container's own storage shape (a bare "Items" list via
        // vanilla ContainerHelper on both sides, same convention already confirmed for
        // brewinandchewin's coaster) needs no reshaping.
        ["farmersdelight:basket"] = "farmersdelight:bamboo_basket",

        // copper_golem:copper_pressure_plate (and its 7 oxidation-stage/waxed siblings) has no
        // NeoForge port of copper_golem itself, but the user found and added a different mod,
        // "Copper Pressure Plates" (copper-pressure-plates-1.0.1+1.21.1.jar, a Fabric jar loaded via
        // Connector -- own namespace "great_big_world", confirmed via the jar's own blockstates/lang),
        // that registers the identical set of 8 oxidation-stage variants under its own namespace.
        // Confirmed 1:1 by id, not guessed: the user placed all 8 real target items in
        // world_neoforge_sample's own player inventory specifically to verify this, and every one of
        // copper_golem's 8 ids has a matching great_big_world id with the exact same suffix.
        //
        // Real property-shape difference, NOT reshaped here: source uses a boolean "powered"
        // variant property (vanilla pressure-plate convention); target's own blockstate JSON uses a
        // 3-value "state" enum (up/powered/down) instead. Left as-is per the same reasoning already
        // established for Create's fluid_tank "light_level" property drop (§6.3.2): blockstate
        // deserialization looks up properties by the BLOCK's own registered property list, not by
        // iterating the NBT's Properties compound, so a stray "powered" key the target block doesn't
        // declare is simply never consulted -- cosmetic (the plate may render/default to "up" until
        // next toggled), not a §4a data-loss concern.
        ["copper_golem:copper_pressure_plate"] = "great_big_world:copper_pressure_plate",
        ["copper_golem:exposed_copper_pressure_plate"] = "great_big_world:exposed_copper_pressure_plate",
        ["copper_golem:weathered_copper_pressure_plate"] = "great_big_world:weathered_copper_pressure_plate",
        ["copper_golem:oxidized_copper_pressure_plate"] = "great_big_world:oxidized_copper_pressure_plate",
        ["copper_golem:waxed_copper_pressure_plate"] = "great_big_world:waxed_copper_pressure_plate",
        ["copper_golem:waxed_exposed_copper_pressure_plate"] = "great_big_world:waxed_exposed_copper_pressure_plate",
        ["copper_golem:waxed_weathered_copper_pressure_plate"] = "great_big_world:waxed_weathered_copper_pressure_plate",
        ["copper_golem:waxed_oxidized_copper_pressure_plate"] = "great_big_world:waxed_oxidized_copper_pressure_plate",
    };

    /// <summary>
    /// The other half of the same Aurora's Lanterns compat gap as <see cref="BlockAndItemIds"/>'s
    /// copper_sulfate_lantern entry, for the POI-type registry instead of blocks/items:
    /// AurorasDecoDataUpper only aliases BLOCK/ITEM/BLOCK_ENTITY_TYPE, never POI_TYPE, so
    /// aurorasdeco:amethyst_lantern's POI type (confirmed 48 real occurrences in a live world scan --
    /// villager/zombie AI metadata for the "zombies avoid amethyst lanterns" behavior, not
    /// player-visible content) has no alias at all on the target side.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> PoiTypeIds = new Dictionary<string, string>
    {
        ["aurorasdeco:amethyst_lantern"] = "auroraslanterns:amethyst_lantern",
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

    /// <summary>
    /// Fluid ids stored in Create-style tank content (see <see cref="Schemas.FluidTankSchemas"/>) --
    /// a registry this project had never validated or substituted at all until now (no fluid bucket
    /// exists in the world inventory scanner, and no live registry dump for it either -- Registries.FLUID
    /// was never added to the registry-dumper mods). Confirmed real via direct jar comparison, not
    /// guessed: the target create-enchantment-industry-2.4.2.jar has real fluid textures for
    /// "experience_still"/"experience_flow" (the regular Liquid Experience fluid survives) but NONE at
    /// all for "hyper_experience_still"/"hyper_experience_flow" -- confirmed via the source jar's own
    /// lang file ("fluid.create_enchantment_industry.hyper_experience": "Liquid Hyper Experience") that
    /// this fluid genuinely existed on the source side. The mod's own redesign replaced "Liquid Hyper
    /// Experience" as a fluid concept entirely with "Block of Super Experience" (a solid, lightning-struck
    /// block/item -- see BlockAndItemIds' own hyper_experience_bottle entry), leaving no fluid equivalent
    /// on target at all. User's own domain knowledge: since hyper experience has no liquid form anymore,
    /// converting any stored Liquid Hyper Experience into plain Liquid Experience (which does survive,
    /// same id both sides) is the correct, lossless-in-spirit choice -- the amount itself needs no
    /// rescaling, since both fluids used the identical Create 0.5.1-era internal unit convention already
    /// handled uniformly by FluidTankSchemas' own ÷81 conversion.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> FluidIds = new Dictionary<string, string>
    {
        ["create_enchantment_industry:hyper_experience"] = "create_enchantment_industry:experience",
    };

    /// <summary>
    /// A real, confirmed-live bug (logs/server/debug.log, 19čvc2026 16:13:
    /// "Skipping BlockEntity with id farmersdelight:bamboo_basket"): <see cref="BlockAndItemIds"/>'s
    /// <c>farmersdelight:basket</c> -&gt; <c>bamboo_basket</c> entry is correct for the BLOCK and ITEM,
    /// but wrong for the block ENTITY's own "id" field. Confirmed via bytecode disassembly of the real
    /// target jar's <c>ModBlockEntityTypes.class</c>: the block entity TYPE is registered exactly ONCE,
    /// under the literal string <c>"basket"</c> (full id <c>farmersdelight:basket</c>), with
    /// <c>.validBlocks(WOODEN_BASKET, BAMBOO_BASKET)</c> covering BOTH wood variants -- unlike the block
    /// and item, which really do need the per-variant rename, the block entity type was never split.
    /// Renaming the block entity's own id to "bamboo_basket" (matching the block/item) makes it
    /// reference a block-entity type that doesn't exist on target, causing exactly the
    /// "Skipping BlockEntity"/content-loss failure §4a exists to prevent -- ironically caused by our
    /// OWN substitution being applied somewhere it didn't belong, not by an unmapped id. Checked before
    /// <see cref="BlockAndItemIds"/> for the block entity's own "id" field only (see
    /// <see cref="Schemas.ChunkSchema.DispatchBlockEntityIdSubstitution"/>); blocks/items are unaffected
    /// and still use <see cref="BlockAndItemIds"/> unconditionally.
    /// </summary>
    public static readonly IReadOnlySet<string> BlockEntityIdUnchanged = new HashSet<string>
    {
        "farmersdelight:basket",
    };
}
