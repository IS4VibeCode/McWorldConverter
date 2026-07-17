using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// Phase 3 territory (CLAUDE.md §5): componentizing modded item stacks that DFU never reaches because
/// they sit inside a MODDED container, not a vanilla one (§4: "sits at a path DFU has never seen ->
/// stays in {id, Count, tag} shape -> the 1.21.1 mod's codec rejects it"). Scoped narrowly to two
/// confirmed cases with a real target-side NeoForge jar and a real decompiled/disassembled shape (not
/// guessed): Inmis backpacks/pouches and Scout satchels/pouches. Both were confirmed to store their
/// contents in a real 1.21.1 data component instead of the old tag.Inventory/tag.Items 1.20.1 shape --
/// meaning contents are currently silently dropped on load, not just cosmetically stale.
/// <para/>
/// Everything here is unverified by a live test (no server available in this environment) -- every
/// shape below is bytecode-confirmed against the real target jars, but the *combination* (our written
/// NBT actually round-tripping through each mod's real codec) needs the next live-test round to confirm,
/// same as every other piece of this project.
/// </summary>
public static class ItemComponentization
{
    /// <summary>
    /// Renames Count (Byte, 1.20.1 shape) to count (Int, 1.21.1 shape), preserving the real value
    /// ourselves rather than leaving it to DFU. Originally built only for <see
    /// cref="EntitySchema.EntityItemStack"/> (entity-embedded items -- Sniffer+ chest contents,
    /// AstikorCarts cargo -- confirmed via a live server test to come back with every count reset to 1),
    /// under the assumption that the same rename "evidently works fine elsewhere (region/block-entity
    /// containers, playerdata inventories)". <b>That assumption is now known wrong</b>: a real live
    /// test found a 64-stack of golden apples in an <c>another_furniture:drawer</c> -- an ordinary
    /// block-entity container, not an entity -- also came back reset to <c>count: 1</c> after a real
    /// server load, even though <see cref="Anvil.RegionFile"/>-level output (this converter's own Phase
    /// 1 pass) preserved <c>Count: 64b</c> untouched. Moved here and wired into
    /// <see cref="ItemSchemas.ItemStack"/> too (not just <see cref="EntitySchema.EntityItemStack"/>) so
    /// every item-stack shape in this project gets the same defensive treatment, since there's no longer
    /// a confirmed-safe case to leave this specific field to DFU for.
    /// </summary>
    public static void RenameCountToLowercaseInt(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        // A single real occurrence in the full ~10GB world had "Count" already stored as an Int rather
        // than the expected Byte -- root cause not chased down (one instance out of tens of millions),
        // but the safe, defensible handling either way is the same: the key still needs renaming to
        // lowercase "count", and whatever the real numeric value is should be preserved exactly, not
        // discarded just because the value's own tag type was already modern-shaped.
        int value = parent[key] switch
        {
            ByteTag b => b.Value,
            IntTag i => i.Value,
            _ => -1,
        };
        if (value < 0) { ctx.ReportUnknown(path, parent[key]); return; }
        parent.Remove(key);
        parent["count"] = new IntTag(null, value);
        ctx.ReportSubstituted(path, "Count (Byte or already-Int, 1.20.1-ish shape)", "count (Int, 1.21.1 shape)");
    }

    /// <summary>Inmis (draylar/inmis) container items, all sharing draylar.inmis.item.BackpackItem's
    /// "instanceof" dispatch to a single BACKPACK_COMPONENT (registry id "inmis:backpack", confirmed
    /// via bytecode: DATA_COMPONENTS.register("backpack", ...)). Full item list confirmed via
    /// inmis-2.8.1-2.9.3-1.21.1.jar's own lang file (assets/inmis/lang/en_us.json) -- 9 items, all
    /// under the unchanged "inmis" namespace.</summary>
    private static readonly HashSet<string> InmisContainerItemIds = new()
    {
        "inmis:baby_backpack", "inmis:bejeweled_backpack", "inmis:blazing_backpack", "inmis:ender_pouch",
        "inmis:endless_backpack", "inmis:frayed_backpack", "inmis:gilded_backpack", "inmis:plated_backpack",
        "inmis:withered_backpack",
    };

    /// <summary>Scout (pm/c7/scout) container items, all sharing pm.c7.scout.item.BaseBagItem's use of
    /// VANILLA's own DataComponents.CONTAINER ("minecraft:container") directly -- confirmed via bytecode
    /// disassembly of BaseBagItem.class (reads/writes DataComponents.CONTAINER/ItemContainerContents.EMPTY,
    /// no Scout-specific component type at all). Full item list from scout-1.21.1-NeoForge-2.0.9.jar's
    /// lang file, filtered to the 4 that are actual containers (satchel_strap/tanned_leather are
    /// crafting materials).</summary>
    private static readonly HashSet<string> ScoutContainerItemIds = new()
    {
        "scout:pouch", "scout:satchel", "scout:upgraded_pouch", "scout:upgraded_satchel",
    };

    /// <summary>
    /// Registered as the "tag" handler on <see cref="ItemSchemas.ItemStack"/> and
    /// <see cref="EntitySchema.EntityItemStack"/> in place of a plain <c>Recurse</c>: for the two
    /// confirmed container mods above, replaces "tag" with a real "components" compound; for every
    /// other item, falls through to the ordinary <see cref="ItemSchemas.ItemTag"/> walk unchanged.
    /// </summary>
    public static void DispatchItemTag(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not CompoundTag tag)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        string? id = parent.Get<StringTag>("id")?.Value;

        if (id is not null && TryComponentizeSpecialCase(id, tag, parent, path, ctx)) return;

        ItemSchemas.ItemTag.Apply(tag, path, ctx);
    }

    /// <summary>
    /// The single dispatch point for "does this item id have a confirmed non-DFU-reachable tag shape,
    /// and if so how do we componentize it" -- shared by <see cref="DispatchItemTag"/> (Phase 1's
    /// ordinary top-level item path) and <see cref="ComponentizeNestedItemStack"/> (items nested inside
    /// an already-componentized container, or moving into a Curios slot). Unifying these was itself a
    /// bug fix: <c>deeperdarker:sculk_transmitter</c> had only ever been wired into the top-level path,
    /// so a transmitter stored *inside* a Scout pouch or Inmis backpack silently fell through
    /// <see cref="ComponentizeNestedItemStack"/>'s generic field sweep into
    /// <c>minecraft:custom_data</c> instead of getting its <c>linked_pos</c> component -- exactly the
    /// user's "a stored sculk transmitter got disconnected" report. One shared list of special cases
    /// means adding a new one only has to happen once, instead of needing to remember both call sites.
    /// </summary>
    private static bool TryComponentizeSpecialCase(string id, CompoundTag tag, CompoundTag target, string path, ConversionContext ctx)
    {
        // Deliberately does NOT gate on the Inventory/Items key actually being present (an earlier
        // version did, via `tag.Get<ListTag>("Inventory") is { } inmisInventory`) -- a container item
        // that's been dyed/named but never opened has no Inventory/Items field at all yet still needs
        // its OWN tag (display.color, etc.) componentized. Confirmed via a real live-test miss: a real
        // dyed inmis:frayed_backpack with no Inventory field fell through to the plain ItemTag path
        // (since the old gate failed) and stayed undyed on target -- DFU does not generically convert
        // display.color -> minecraft:dyed_color the way it does Enchantments/Damage/RepairCost for
        // arbitrary item ids (most likely because vanilla's own dye-color fixer is scoped to a fixed
        // list of vanilla dyeable items, not a structural any-item transform). ComponentizeInmisBackpack/
        // ComponentizeScoutBag both tolerate a null list now, correctly omitting the container component
        // entirely when there's genuinely no Inventory/Items field yet (see their own doc comments).
        if (InmisContainerItemIds.Contains(id))
        {
            ComponentizeInmisBackpack(target, tag, tag.Get<ListTag>("Inventory"), path, ctx);
            return true;
        }

        if (ScoutContainerItemIds.Contains(id))
        {
            ComponentizeScoutBag(target, tag, tag.Get<ListTag>("Items"), path, ctx);
            return true;
        }

        if (id == "deeperdarker:sculk_transmitter" && tag.Get<IntArrayTag>("blockPos") is { } blockPos)
        {
            ComponentizeSculkTransmitter(target, tag, blockPos, path, ctx);
            return true;
        }

        // minecraft:filled_map -- vanilla, but "map" -> minecraft:map_id is scoped to this one item id
        // (same class of DFU gap already confirmed for display.color: a fixer keyed to a specific
        // vanilla item, not a structural any-item transform, so leaving it to DFU isn't safe just
        // because the item itself is vanilla). Confirmed via a real world_neoforge_sample player: the
        // target shape is a bare components["minecraft:map_id"] = <the same int>, no wrapper, and the
        // "tag" key is entirely absent afterward -- not left as an empty compound.
        if (id == "minecraft:filled_map" && tag.Get<IntTag>("map") is { } mapId)
        {
            ComponentizeMap(target, tag, mapId, path, ctx);
            return true;
        }

        // Create's minecart-contraption items -- the whole "how do we place a moving structure back
        // down from an item" mechanic breaks entirely if this doesn't move: the target's
        // MinecartContraptionItem reads its blueprint exclusively from the
        // "create:minecart_contraption_data" component (confirmed via bytecode: a raw
        // DataComponentType<CompoundTag>, registered under the string id "minecart_contraption_data"),
        // never falls back to "tag", so leaving Contraption in old-shape tag silently degrades placement
        // to a bare vanilla minecart -- exactly the user's report ("placing it just places a minecart").
        if (ContraptionItemIds.Contains(id) && tag.Get<CompoundTag>("Contraption") is { } contraption)
        {
            ComponentizeMinecartContraption(target, tag, contraption, path, ctx);
            return true;
        }

        return false;
    }

    /// <summary>All three real Create items confirmed (via AllItems' own registration strings) to carry
    /// a MinecartContraptionItem-shaped "Contraption" blueprint.</summary>
    private static readonly HashSet<string> ContraptionItemIds = new()
    {
        "create:minecart_contraption", "create:furnace_minecart_contraption", "create:chest_minecart_contraption",
    };

    /// <summary>
    /// The contraption's own contents (Blocks/Actors/Storage/etc.) are already fully validated by
    /// <see cref="ContraptionSchema.Contraption"/> wherever this shape occurs (a normal entity, a train
    /// carriage, an item in someone's inventory) -- this only needs to move the whole compound from
    /// <c>tag.Contraption</c> to <c>components["create:minecart_contraption_data"]</c>, the same
    /// relocate-not-reshape move already confirmed real for this exact field (a normal entity's own
    /// Contraption doesn't need this, since entities don't have "components" at all -- only the item form
    /// does). No internal restructuring is applied here: the component's own value is a raw NBT compound
    /// (confirmed via bytecode -- DataComponentType&lt;CompoundTag&gt;, not a structured record), so
    /// whatever ContraptionSchema already normalizes (block/item ids, Count→count, etc.) carries straight
    /// across unchanged.
    /// <para/>
    /// <b>Real bug found via live testing, in two rounds</b>: an enchanted book captured inside a
    /// minecart contraption's chest lost its enchantment after conversion, even though the contraption
    /// itself now placed correctly. Root cause: a captured item's own "tag" was left in 1.20.1 shape,
    /// trusting DFU the same way ordinary chunk block-entity items always have -- correctly, for THOSE,
    /// since they stay reachable by DFU. But once the whole Contraption moves into "components" here,
    /// NOTHING inside it is ever touched by DFU again -- exactly the same "Phase 3: sits at a path DFU
    /// has never seen" problem already solved for Inmis/Scout containers, just discovered one level
    /// deeper. The user's *second* live test then found the identical loss inside a `create:contraption`
    /// ENTITY placed directly in the world (not an item at all) -- confirming DFU doesn't reliably reach
    /// this deep into entity-embedded data either. Because of that second finding, the actual item
    /// componentization now lives in <see cref="ContraptionSchema.ApplyFully"/>, shared by every context
    /// a Contraption is reached from (entity, item, nested-in-item), not just this one -- this call site
    /// just needs the ordinary walk-and-componentize before relocating the result into the component.
    /// </summary>
    private static void ComponentizeMinecartContraption(CompoundTag parent, CompoundTag tag, CompoundTag contraption, string path, ConversionContext ctx)
    {
        ContraptionSchema.ApplyFully(contraption, $"{path}/Contraption", ctx);

        var components = new CompoundTag(null) { ["create:minecart_contraption_data"] = contraption };

        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k == "Contraption") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.Contraption (1.20.1 shape)", "components[\"create:minecart_contraption_data\"] (1.21.1 shape)");
    }

    /// <summary>
    /// See the call site's comment: a real live-tested map (this project's own <c>world_sample</c>,
    /// reported by the user as rendering with no map contents at all after conversion despite
    /// <c>data/map_&lt;N&gt;.dat</c> itself copying through byte-identical) confirmed <c>tag.map</c> was
    /// never being converted to <c>components["minecraft:map_id"]</c> on a live server -- leaving the
    /// item in its 1.20.1 shape indefinitely, not just cosmetically stale. Since the shape is a single
    /// bare int with no further structure, this is componentized directly rather than routed through
    /// <see cref="FinishComponentization"/>'s generic leftover-sweep machinery.
    /// </summary>
    private static void ComponentizeMap(CompoundTag parent, CompoundTag tag, IntTag mapId, string path, ConversionContext ctx)
    {
        var components = new CompoundTag(null) { ["minecraft:map_id"] = new IntTag("minecraft:map_id", mapId.Value) };

        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k == "map") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.map (1.20.1 shape)", "components[\"minecraft:map_id\"] (1.21.1 shape)");
    }

    /// <summary>
    /// <c>deeperdarker:sculk_transmitter</c> -- not a container, but the same "modded item outside DFU's
    /// reach" problem: confirmed via bytecode disassembly of the real source item class
    /// (<c>SculkTransmitterItem.class</c>) that the 1.20.1 shape is <c>tag: {block: "&lt;lang key&gt;",
    /// blockPos: IntArray[3]}</c>, and via a real linked transmitter the user placed in
    /// <c>world_neoforge_sample</c> specifically to test this that the target shape is
    /// <c>components["deeperdarker:transmitter"] = {saved_block, linked_pos: {pos, dimension}}</c>.
    /// Leaving this in old-shape <c>tag</c> is exactly why the user reported "the position did not
    /// survive": the target item never reads the old field names at all, so the link is silently inert
    /// on load even though the position bytes are still physically present in the file.
    /// <para/>
    /// <c>dimension</c> has no source-side equivalent at all -- confirmed via the same disassembly that
    /// the source item never tracks which dimension its linked block is in (no such field exists
    /// anywhere in the class). Defaults to <c>"minecraft:overworld"</c>, the overwhelmingly common case;
    /// flagged here rather than silently assumed, since a transmitter someone deliberately linked across
    /// dimensions (e.g. into <c>deeperdarker:otherside</c>) would convert to the wrong target position.
    /// </summary>
    private static void ComponentizeSculkTransmitter(CompoundTag parent, CompoundTag tag, IntArrayTag blockPos, string path, ConversionContext ctx)
    {
        var linkedPos = new CompoundTag(null)
        {
            ["pos"] = new IntArrayTag("pos", (int[])blockPos.Value.Clone()),
            ["dimension"] = new StringTag("dimension", "minecraft:overworld"),
        };
        var transmitter = new CompoundTag(null) { ["linked_pos"] = linkedPos };
        if (tag.Get<StringTag>("block") is { } savedBlock)
            transmitter["saved_block"] = new StringTag("saved_block", savedBlock.Value);

        // Anything else in the old tag beyond block/blockPos has no confirmed mapping -- sweep into
        // minecraft:custom_data rather than drop it, same convention as FinishComponentization. Real
        // named/linked transmitters found in the world (a player's ender chest, 4 of them nested inside
        // an inmis:frayed_backpack) confirmed a real "display": {"Name": "..."} on this item too, so
        // extract it the same way as any other item rather than leaving a real custom name inert in
        // custom_data.
        var components = new CompoundTag(null) { ["deeperdarker:transmitter"] = transmitter };
        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k is "block" or "blockPos") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag {block, blockPos} (1.20.1 shape)",
            "components[\"deeperdarker:transmitter\"] {saved_block, linked_pos: {pos, dimension}} (1.21.1 shape, dimension assumed minecraft:overworld -- no source-side equivalent)");
    }

    /// <summary>
    /// Inmis' 1.20.1 shape: tag.Inventory is a sparse list of { Slot: Int, Stack: {id,Count,tag} }
    /// (confirmed against real world content). Target: components["inmis:backpack"] =
    /// { stacks: [ItemStack, ...] }, a DENSE list where list position IS the slot index (confirmed via
    /// bytecode: BackpackComponent.toContainer()/fromContainer() iterate 0..size linearly with no
    /// separate slot field, and Inmis.getOrCreateComponent(...) itself calls normalizeComponent(...) to
    /// pad/trim to the real tier capacity on read -- so this only needs to preserve the highest slot
    /// index actually used, not know the real tier capacity ourselves).
    /// <para/>
    /// Gaps in the dense list need a real empty-stack encoding rather than being omitted (confirmed via
    /// javap: BackpackComponent.CODEC uses ItemStack.OPTIONAL_CODEC, a decode-leniency variant, not an
    /// Optional-wrapping one -- still Codec&lt;ItemStack&gt;, not Codec&lt;Optional&lt;ItemStack&gt;&gt;).
    /// Confirmed against a real world_neoforge_sample reference (a real inmis:plated_backpack the user
    /// populated specifically to test this): an empty slot is a bare EMPTY compound {} -- no "id"/
    /// "count" fields at all, not {id:"minecraft:air", count:0} as an earlier version of this code
    /// guessed (a reasonable-looking but wrong assumption; ItemStack.OPTIONAL_CODEC's leniency
    /// apparently treats "no id field present" as empty, rather than requiring an explicit air marker).
    /// </summary>
    private static void ComponentizeInmisBackpack(CompoundTag parent, CompoundTag tag, ListTag? sparseInventory, string path, ConversionContext ctx)
    {
        // No "Inventory" field at all (a dyed/named-but-never-opened backpack) -- omit the container
        // component entirely rather than emitting an empty one. Confirmed against the real target
        // reference (world_neoforge_sample): an unopened backpack's item stack has no "inmis:backpack"
        // component key at all, not an empty list -- Inmis synthesizes it lazily on first open.
        if (sparseInventory is null)
        {
            FinishComponentization(parent, tag, "inmis:backpack", null, path, ctx);
            return;
        }

        var bySlot = new Dictionary<int, CompoundTag>();
        int maxSlot = -1;
        int i = 0;
        foreach (NbtTag entry in sparseInventory)
        {
            string entryPath = $"{path}/Inventory[{i}]";
            if (entry is not CompoundTag entryCompound || entryCompound.Get<IntTag>("Slot") is not { } slot ||
                entryCompound.Get<CompoundTag>("Stack") is not { } stack)
            {
                ctx.ReportUnknown(entryPath, entry);
                return;
            }

            bySlot[slot.Value] = ComponentizeNestedItemStack(stack, entryPath, ctx);
            if (slot.Value > maxSlot) maxSlot = slot.Value;
            i++;
        }

        var stacksList = new ListTag(null, NbtTagType.Compound);
        for (int slotIndex = 0; slotIndex <= maxSlot; slotIndex++)
        {
            stacksList.Add(bySlot.TryGetValue(slotIndex, out CompoundTag? stack) ? stack : new CompoundTag(null));
        }

        // Confirmed against a real world_neoforge_sample reference (a real inmis:plated_backpack the
        // user populated specifically to test this): components["inmis:backpack"] is the BARE list
        // itself, with no "stacks" wrapper key -- matches BackpackComponent.CODEC being a plain
        // Codec<List<ItemStack>> built via .xmap(...), not a record codec with a named field. An
        // earlier version of this code wrapped it in {stacks: [...]}, which the real codec doesn't
        // expect and silently failed to parse -- the actual cause of "backpack contents disappeared".
        FinishComponentization(parent, tag, "inmis:backpack", stacksList, path, ctx);
    }

    /// <summary>
    /// Scout's 1.20.1 shape: tag.Items is a sparse list of { Slot: Int, Stack: {id,Count,tag} } (same
    /// shape as Inmis, confirmed against real world content). Target: components["minecraft:container"]
    /// (vanilla's own ContainerComponent, reused as-is by Scout) = a sparse list of
    /// {slot: Int, item: ItemStack} (confirmed via bytecode disassembly of ContainerComponent$Slot's
    /// real field names "slot"/"item", and ContainerComponent.CODEC's own sizeLimitedListOf(256)).
    /// </summary>
    private static void ComponentizeScoutBag(CompoundTag parent, CompoundTag tag, ListTag? sparseItems, string path, ConversionContext ctx)
    {
        // Same reasoning as ComponentizeInmisBackpack's null case above -- no "Items" field yet means
        // omit minecraft:container entirely rather than emitting an empty one.
        if (sparseItems is null)
        {
            FinishComponentization(parent, tag, "minecraft:container", null, path, ctx);
            return;
        }

        var slots = new ListTag(null, NbtTagType.Compound);
        int i = 0;
        foreach (NbtTag entry in sparseItems)
        {
            string entryPath = $"{path}/Items[{i}]";
            if (entry is not CompoundTag entryCompound || entryCompound.Get<IntTag>("Slot") is not { } slot ||
                entryCompound.Get<CompoundTag>("Stack") is not { } stack)
            {
                ctx.ReportUnknown(entryPath, entry);
                return;
            }

            // Empty (air) slots are never recorded by vanilla's ContainerComponent -- omit them, don't
            // encode a placeholder (unlike Inmis's dense list above, this shape is genuinely sparse).
            if (stack.Get<StringTag>("id")?.Value != "minecraft:air")
            {
                slots.Add(new CompoundTag(null)
                {
                    ["slot"] = new IntTag(null, slot.Value),
                    ["item"] = ComponentizeNestedItemStack(stack, entryPath, ctx),
                });
            }
            i++;
        }

        FinishComponentization(parent, tag, "minecraft:container", slots, path, ctx);
    }

    private static void FinishComponentization(CompoundTag parent, CompoundTag oldTag, string componentKey, NbtTag? componentValue, string path, ConversionContext ctx)
    {
        // Anything else in the old tag beyond the container list itself has no confirmed mapping yet --
        // sweep it into minecraft:custom_data rather than drop it, matching DFU's own real fallback for
        // unrecognized tag content on a vanilla-recognized item (CLAUDE.md §4). "display" is handled
        // separately below (ExtractDisplayComponents) since its subfields DO have confirmed 1.21.1
        // component shapes -- e.g. this is what makes a dyeable container (confirmed real for Inmis's
        // "frayed" tier via minecraft/config/inmis.json's "dyeable": true) keep its color instead of the
        // dye data silently becoming inert inside custom_data.
        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in oldTag)
        {
            if (k is "Inventory" or "Items" or "display") continue;
            leftover[k] = v;
        }

        // componentValue is null when the container field (Inventory/Items) was never present at all --
        // omit componentKey entirely rather than emitting an empty container, matching real target
        // behavior (an unopened backpack has no "inmis:backpack" key at all). Still worth running through
        // this method rather than a plain Recurse: display/dye still needs extracting either way.
        var components = new CompoundTag(null);
        if (componentValue is not null) components[componentKey] = componentValue;
        if (oldTag.Get<CompoundTag>("display") is { } display) ExtractDisplayComponents(display, components, leftover);
        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        // If there's genuinely nothing to say (no container, no dye/name/lore, no other leftover data),
        // omit "components" entirely rather than writing an empty compound -- matches the plain
        // {id, count} shape already used throughout this project for a component-less item.
        if (components.Count > 0) parent["components"] = components;
        ctx.ReportSubstituted(path, "tag (1.20.1 shape)", componentValue is not null
            ? $"components[\"{componentKey}\"] (1.21.1 shape)"
            : "components (1.21.1 shape, container component omitted -- no stored contents yet, matching real target behavior)");
    }

    /// <summary>
    /// The 1.20.1 <c>tag.display</c> compound ({Name: json-string, Lore: [json-string, ...], color: Int})
    /// has three subfields with confirmed 1.21.1 component shapes (CLAUDE.md's neoforge-1.21.1-mojmap-sources
    /// checkout: DyedItemColor {rgb, show_in_tooltip}, ItemLore's bare list-of-components codec, and
    /// CUSTOM_NAME's plain DataComponentType&lt;Component&gt;) -- confirmed by reading the real component
    /// classes rather than guessing. Used by both FinishComponentization (a container item's own display,
    /// e.g. a dyed Inmis backpack) and ComponentizeNestedItemStack (an ordinary item nested inside one,
    /// e.g. a dyed/named/lored item stored in a backpack/pouch) so the same fields are recognized either
    /// way. Any display subfield beyond these three (unconfirmed shape) is preserved under
    /// leftover["display"] rather than dropped.
    /// </summary>
    private static void ExtractDisplayComponents(CompoundTag display, CompoundTag components, CompoundTag leftover)
    {
        var displayLeftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in display)
        {
            switch (k)
            {
                case "color" when v is IntTag color:
                    components["minecraft:dyed_color"] = new CompoundTag(null) { ["rgb"] = new IntTag(null, color.Value) };
                    break;
                case "Name" when v is StringTag name:
                    components["minecraft:custom_name"] = new StringTag(null, name.Value);
                    break;
                case "Lore" when v is ListTag lore:
                    components["minecraft:lore"] = lore;
                    break;
                default:
                    displayLeftover[k] = v;
                    break;
            }
        }
        if (displayLeftover.Count > 0) leftover["display"] = displayLeftover;
    }

    /// <summary>
    /// Componentizes one item stack: Count->count, id substitution (same table as
    /// ItemSchemas.ItemStack), and the handful of tag fields with a CONFIRMED 1.21.1 component shape
    /// (CLAUDE.md §6.3.1/§6.3.4, cross-checked against the real DataComponentTypes listing here).
    /// Everything else remaining in tag is swept into components["minecraft:custom_data"] rather than
    /// dropped -- preserves the data losslessly even where we don't yet know the proper modern
    /// component for it, matching DFU's own real behavior for unrecognized tag content. Self-recursive:
    /// a nested Inmis/Scout container inside another one gets the same treatment.
    /// <para/>
    /// Public: also used directly by <see cref="TrinketsToCuriosMigration"/> for every item placed into
    /// a Curios slot, not just Inmis/Scout container contents -- unlike ordinary Phase 1 output (which
    /// deliberately leaves vanilla items in 1.20.1 shape for DFU to upgrade in Phase 2, per
    /// ItemSchemas' own doc comment), items moving into a real NeoForge attachment structure like
    /// Curios sit entirely outside DFU's reach (DFU has no path into cardinal_components/
    /// NeoForgeData.curios:inventory) and so must already be in modern shape or the target mod's own
    /// strict ItemStack codec will fail to parse them.
    /// </summary>
    public static CompoundTag ComponentizeNestedItemStack(CompoundTag old, string path, ConversionContext ctx)
    {
        string id = old.Get<StringTag>("id")?.Value ?? "minecraft:air";
        if (Substitutions.BlockAndItemIds.TryGetValue(id, out string? replacement))
        {
            ctx.ReportSubstituted(path, id, replacement);
            id = replacement;
        }

        var result = new CompoundTag(null)
        {
            ["id"] = new StringTag(null, id),
            ["count"] = new IntTag(null, old.Get<ByteTag>("Count")?.Value ?? 0),
        };

        if (old.Get<CompoundTag>("tag") is not { } tag)
        {
            ctx.MarkHandled();
            return result;
        }

        if (TryComponentizeSpecialCase(id, tag, result, path, ctx)) return result;

        ConvertTagFieldsToComponents(tag, result, path, ctx);
        return result;
    }

    /// <summary>
    /// The field-by-field conversion shared by <see cref="ComponentizeNestedItemStack"/> (a raw,
    /// not-yet-schema-walked item, e.g. inside an Inmis backpack) and
    /// <see cref="ComponentizeAlreadyMigratedItemTag"/> (an item the ordinary <see
    /// cref="ItemSchemas.ItemStack"/> walk has already partially processed -- id substituted, Count
    /// already renamed to count -- but whose "tag" was left untouched because it fell through to the
    /// ordinary <see cref="ItemSchemas.ItemTag"/> path, which only validates and trusts DFU). Writes
    /// straight into <paramref name="result"/>'s own "components" key; everything not recognized sweeps
    /// into <c>minecraft:custom_data</c> rather than being dropped.
    /// </summary>
    private static void ConvertTagFieldsToComponents(CompoundTag tag, CompoundTag result, string path, ConversionContext ctx)
    {
        var components = new CompoundTag(null);
        var leftover = new CompoundTag(null);
        foreach ((string key, NbtTag value) in tag)
        {
            switch (key)
            {
                case "Damage" when value is IntTag damage:
                    components["minecraft:damage"] = new IntTag(null, damage.Value);
                    break;
                case "RepairCost" when value is IntTag repairCost:
                    components["minecraft:repair_cost"] = new IntTag(null, repairCost.Value);
                    break;
                case "Potion" when value is StringTag potion:
                    components["minecraft:potion_contents"] = new CompoundTag(null) { ["potion"] = new StringTag(null, potion.Value) };
                    break;
                case "Enchantments" or "StoredEnchantments" when value is ListTag enchantments:
                {
                    // Same {levels: {<id>: lvl}} shape for both (ItemEnchantmentsComponent, confirmed
                    // via javap), just two different component ids (tools vs. enchanted books).
                    string componentName = key == "Enchantments" ? "minecraft:enchantments" : "minecraft:stored_enchantments";
                    var levels = new CompoundTag(null);
                    var j = 0;
                    foreach (NbtTag ench in enchantments)
                    {
                        if (ench is CompoundTag ec && ec.Get<StringTag>("id")?.Value is { } enchId && ec.Get<ShortTag>("lvl")?.Value is { } lvl)
                            levels[enchId] = new IntTag(null, lvl);
                        else
                            ctx.ReportUnknown($"{path}/tag/{key}[{j}]", ench);
                        j++;
                    }
                    components[componentName] = new CompoundTag(null) { ["levels"] = levels };
                    break;
                }
                case "display" when value is CompoundTag display:
                    ExtractDisplayComponents(display, components, leftover);
                    break;
                default:
                    leftover[key] = value;
                    break;
            }
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;
        if (components.Count > 0) result["components"] = components;

        ctx.ReportSubstituted(path, "tag (1.20.1 shape)", "components (1.21.1 shape, best-effort field mapping)");
    }

    /// <summary>
    /// Componentizes an item stack that the ordinary schema walk has ALREADY partially processed
    /// (id substituted via <see cref="ItemSchemas.ItemStack"/>'s own Substitute, Count already renamed to
    /// count) but whose "tag" was left in 1.20.1 shape because the item didn't match any of
    /// <see cref="TryComponentizeSpecialCase"/>'s known container ids -- the ordinary, correct behavior
    /// for an item that will end up somewhere DFU can still reach. Used by
    /// <see cref="ComponentizeNestedItemsRecursively"/> for items found anywhere inside a subtree that's
    /// about to move into a real component (e.g. Create's <c>create:minecart_contraption_data</c>) where
    /// NOTHING will ever be DFU-upgraded again, so "tag" must already be modern-shaped like Inmis/Scout
    /// contents already are.
    /// </summary>
    private static void ComponentizeAlreadyMigratedItemTag(CompoundTag itemStack, string path, ConversionContext ctx)
    {
        string id = itemStack.Get<StringTag>("id")?.Value ?? "minecraft:air";
        if (itemStack.Get<CompoundTag>("tag") is not { } tag) return;

        if (TryComponentizeSpecialCase(id, tag, itemStack, path, ctx)) return;

        ConvertTagFieldsToComponents(tag, itemStack, path, ctx);
        itemStack.Remove("tag");
    }

    /// <summary>
    /// Recursively finds every item-stack-shaped compound in an already-schema-walked subtree (matched
    /// structurally by "id" + already-renamed "count" + a still-present "tag" -- see
    /// <see cref="ComponentizeAlreadyMigratedItemTag"/>'s own doc comment for why this specific
    /// combination means "needs componentizing now") and converts each one in place. Deliberately keeps
    /// recursing after a match, same discipline as <see cref="ConversionContext"/>'s own hidden-item
    /// scan -- a componentized item's own leftover/custom_data could still hide another nested item
    /// (e.g. a captured chest inside a captured chest).
    /// </summary>
    public static void ComponentizeNestedItemsRecursively(NbtTag node, string path, ConversionContext ctx)
    {
        switch (node)
        {
            case CompoundTag compound:
                if (compound.Get<StringTag>("id") is not null && compound.Get<IntTag>("count") is not null && compound.ContainsKey("tag"))
                    ComponentizeAlreadyMigratedItemTag(compound, path, ctx);

                foreach ((string key, NbtTag value) in compound)
                    ComponentizeNestedItemsRecursively(value, $"{path}/{key}", ctx);
                break;

            case ListTag list:
            {
                var i = 0;
                foreach (NbtTag element in list) { ComponentizeNestedItemsRecursively(element, $"{path}[{i}]", ctx); i++; }
                break;
            }
        }
    }
}
