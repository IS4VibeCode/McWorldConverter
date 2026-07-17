using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// <c>brewinandchewin:keg</c>'s <c>Inventory</c> slot layout shrank between the source (Fabric 3.0.6,
/// <c>dev.sterner.brewinandchewin</c>) and target (NeoForge 4.5.0, <c>umpaz.brewinandchewin</c> — a
/// different maintainer's rewrite, not a mechanical port) jars. Confirmed exactly via
/// <c>javap -constants</c> plus disassembling both jars' real slot-adding bytecode
/// (<c>KegBlockScreenHandler</c>/<c>KegMenu</c>'s constructors) rather than guessing from the
/// constants alone:
/// <code>
/// source (9 slots): 0-3 = 2x2 ingredient grid; 4 = extra input slot, position (80,18) -- the
///                    topmost slot in the GUI, matching the user's "no top input slot" report;
///                    5 = MEAL_DISPLAY_SLOT (a Farmer's-Delight-style CookingPotMealSlot);
///                    6 = the tankard/mug slot (own empty-slot icon, EMPTY_CONTAINER_SLOT_MUG) --
///                    a plain input Slot subclass, unlike 7/8 below;
///                    7 = "CONTAINER_SLOT" by constant name, but confirmed via disassembling
///                    KegResultSlot.mayPlace() (returns false unconditionally) that it is actually a
///                    second OUTPUT-only slot, not an input -- the name is misleading;
///                    8 = OUTPUT_SLOT, same KegResultSlot class as 7
/// target (6 slots): 0-3 = 2x2 ingredient grid (identical loop/positions to source);
///                    4 = CONTAINER_SLOT (confirmed via the user's own test: a create:creative_motor
///                    item placed in world_neoforge_sample's slot 4 is what the user calls "the
///                    tankard slot" -- i.e. target's single real input slot is source's slot 6, NOT
///                    source's slot 7 despite the matching constant name, an initial wrong guess
///                    corrected by the user);
///                    5 = OUTPUT_SLOT
/// </code>
/// Slots 4 and 5 have no target equivalent at all -- genuinely gone (unconfirmed either way by the
/// user, kept as originally found). Slot 6 renumbers to target's single input slot (4). Slots 7 and 8
/// -- both real output-only slots on source -- are inferred (not yet confirmed against real content
/// in either slot) to both consolidate into target's single output slot (5), matching the GUI itself
/// shrinking from two result-slot icons to one; a real keg with items in *both* 7 and 8 simultaneously
/// would collide on the same target slot, handled by relocating whichever is processed second (see
/// <see cref="DispatchInventory"/>) rather than silently overwriting one.
/// <para/>
/// A real item in a genuinely-removed slot (4 or 5) is componentized in place and queued for
/// <see cref="SalvageVault"/> (CLAUDE.md §4a's "relocate" rule), then removed from this now-nonexistent
/// slot -- writing it out unresolved at a slot index the target container no longer has would silently
/// lose it on load, and the vault is a known-safe destination now that one exists.
/// </summary>
public static class BrewinAndChewinSchemas
{
    private const string KegId = "brewinandchewin:keg";
    private const string CoasterId = "brewinandchewin:coaster";

    /// <summary>Confirmed via bytecode plus the user's own real-content test (see class doc): the
    /// source slots that still exist on target, needing renumbering. 6 is the real tankard/mug input;
    /// 7 and 8 are both output-only slots inferred (not yet confirmed by real content in either) to
    /// consolidate into the target's single output slot.</summary>
    private static readonly IReadOnlyDictionary<int, int> KegSlotRemap = new Dictionary<int, int>
    {
        [6] = 4, // tankard/mug input -> target's CONTAINER_SLOT
        [7] = 5, // output-only (mayPlace() always false) -> target's OUTPUT_SLOT
        [8] = 5, // output-only, same target slot as 7 -- see class doc's collision note
    };

    /// <summary>Confirmed via bytecode (see class doc): source slots with no target equivalent at all
    /// -- just the mystery top-of-GUI extra input (4) and the meal display (5). Slot 6 was wrongly
    /// included here in an earlier version, corrected after the user confirmed it survives on target.</summary>
    private static readonly IReadOnlySet<int> KegRemovedSlots = new HashSet<int> { 4, 5 };

    /// <summary>Target's real <c>INVENTORY_SIZE</c> (confirmed via <c>javap -constants</c> on the real
    /// target <c>KegBlockEntity.class</c>), replacing the source's <c>9</c>.</summary>
    private const int TargetInventorySize = 6;

    /// <summary>
    /// Registered in place of <see cref="ChunkSchema.BlockEntity"/>'s generic
    /// <c>RecurseListOrCompound("Inventory", ItemSchemas.ItemStack, OrderedInventory)</c> handling --
    /// dispatches to the keg-specific slot remap only for <c>brewinandchewin:keg</c> (checked via the
    /// enclosing block entity's own sibling <c>id</c> field), replicating the exact same generic
    /// handling for every other block entity's <c>Inventory</c> key (registering a <see
    /// cref="CompoundSchema.Transform"/> for a key replaces any previously-registered plain handler for
    /// that same key, so the generic case has to be reproduced here rather than falling through to it).
    /// </summary>
    public static void DispatchInventory(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        string? blockEntityId = parent.Get<StringTag>("id")?.Value;

        if (blockEntityId == CoasterId)
        {
            MigrateCoasterInventory(parent, key, path, ctx);
            return;
        }

        if (blockEntityId != KegId)
        {
            GenericInventoryHandling(parent[key], path, ctx);
            return;
        }

        if (parent[key] is not CompoundTag inventory || inventory.Get<ListTag>("Items") is not { } items)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        inventory["Size"] = new IntTag("Size", TargetInventorySize);

        // Collect items to relocate separately -- can't remove list elements while a foreach is
        // iterating the same ListTag.
        var toRelocate = new List<CompoundTag>();
        // Tracks which target slots a real item has already claimed this pass -- source slots 7 and 8
        // both map to the same target slot (see class doc), so a real keg with both populated
        // simultaneously would otherwise silently overwrite one with the other.
        var claimedTargetSlots = new HashSet<int>();

        var i = 0;
        foreach (NbtTag item in items)
        {
            string itemPath = $"{path}/Items[{i}]";
            i++;
            if (item is not CompoundTag itemCompound || !TryGetSlotIndex(itemCompound, out int sourceSlot, out NbtTag? slotTagValue))
            {
                ctx.ReportUnknown(itemPath, item);
                continue;
            }

            bool isRealItem = itemCompound.Get<StringTag>("id")?.Value is { } id && id != "minecraft:air";

            if (KegSlotRemap.TryGetValue(sourceSlot, out int targetSlot) && (!isRealItem || claimedTargetSlots.Add(targetSlot)))
            {
                // A surviving slot that needs renumbering -- preserve whichever tag type (Byte or Int)
                // this particular item already used for "Slot".
                itemCompound["Slot"] = slotTagValue is ByteTag
                    ? new ByteTag("Slot", (byte)targetSlot)
                    : new IntTag("Slot", targetSlot);
                ctx.ReportSubstituted(itemPath, $"Slot {sourceSlot} (source keg layout)", $"Slot {targetSlot} (target keg layout)");
                ItemSchemas.ItemStack.Apply(itemCompound, itemPath, ctx);
            }
            else if (isRealItem && (KegRemovedSlots.Contains(sourceSlot) || KegSlotRemap.ContainsKey(sourceSlot)))
            {
                // A real item that either has no target slot at all, or lost a collision for a target
                // slot another real item already claimed this pass (source 7/8 -> the same target
                // output slot). Either way the item itself survives per CLAUDE.md §4a's "relocate" rule:
                // componentize it in place (id substitution etc.) same as any other item, then queue it
                // for the salvage vault and remove it from this slot rather than leave it somewhere the
                // target container doesn't have room for (which would silently lose it on load).
                string reason = KegSlotRemap.ContainsKey(sourceSlot)
                    ? $"real item in keg slot {sourceSlot}, but its target slot was already claimed by another real item in this same keg (source slots 7 and 8 both map to the target's single output slot)"
                    : $"real item in keg slot {sourceSlot} (source-only: extra top input/meal display, neither of which exist in the target's 6-slot layout)";
                ItemSchemas.ItemStack.Apply(itemCompound, itemPath, ctx);
                ctx.Relocate(itemPath, itemCompound, reason);
                toRelocate.Add(itemCompound);
            }
            else
            {
                // Either an unchanged surviving slot (0-3), or an empty placeholder in a removed slot
                // (nothing to lose either way -- the target mod's own container just won't have that
                // slot index at all).
                ItemSchemas.ItemStack.Apply(itemCompound, itemPath, ctx);
            }
        }

        foreach (CompoundTag relocated in toRelocate)
            items.Remove(relocated);
    }

    /// <summary>A container's per-item "Slot" field is stored as either a Byte or an Int depending on
    /// the container (confirmed real: this keg's own Items use Int, unlike e.g. Curios' Byte -- see
    /// TrinketsToCuriosMigration's Stacks/Cosmetics), so this reads either shape rather than assuming
    /// one.</summary>
    private static bool TryGetSlotIndex(CompoundTag itemCompound, out int slot, out NbtTag? slotTag)
    {
        slotTag = itemCompound["Slot"];
        slot = slotTag switch
        {
            ByteTag b => b.Value,
            IntTag it => it.Value,
            _ => -1
        };
        return slotTag is ByteTag or IntTag;
    }

    /// <summary>
    /// <c>brewinandchewin:coaster</c>'s own storage mechanic was rewritten entirely between source and
    /// target, not just renamed -- source's <c>ItemCoasterBlockEntity</c> wraps a single-slot
    /// <c>ItemStackHandlerContainer</c> in <c>Inventory: {Size, Items}</c> (confirmed via bytecode);
    /// target's <c>CoasterBlockEntity</c> holds a plain <c>NonNullList&lt;ItemStack&gt;</c> (size 4) saved
    /// via vanilla's own <c>ContainerHelper.saveAllItems</c>, which writes a bare top-level <c>Items</c>
    /// list directly on the block entity -- no wrapper at all. Confirmed against a real populated
    /// <c>world_neoforge_sample</c> coaster (a real <c>inmis:frayed_backpack</c> the user placed
    /// specifically to test this): the real block entity has <c>Items</c> as a sibling of <c>id</c>/
    /// <c>x</c>/<c>y</c>/<c>z</c>, no "Inventory" key at all.
    /// <para/>
    /// This unwraps <c>Inventory.Items</c> onto the block entity directly. It does NOT address the
    /// block's own new <c>size</c>/<c>rotation</c>/<c>invisible</c> blockstate properties (confirmed via
    /// the same real reference: a coaster with one real item has blockstate
    /// <c>[size=1,rotation=0,invisible=false]</c>, and the renderer reads <c>size</c> directly off the
    /// blockstate to decide how many item slots to draw) -- our converted output never sets these
    /// (source's blockstate has no equivalent property at all), so a converted coaster's items likely
    /// won't *render* even once the item data itself is in the shape the target expects. Fixing that
    /// would mean cross-referencing this block entity's position against its own chunk's block palette
    /// and repacking the palette if multiple coasters currently share one palette entry with different
    /// real item counts -- real palette repacking, a capability this project has flagged as needed but
    /// never built (§6.3.2, §6.5.6) -- scoped as a separate, larger follow-up rather than guessed at here.
    /// </summary>
    private static void MigrateCoasterInventory(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not CompoundTag inventory || inventory.Get<ListTag>("Items") is not { } items)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        var i = 0;
        foreach (NbtTag item in items)
        {
            if (item is CompoundTag ct) ItemSchemas.ItemStack.Apply(ct, $"{path}/Items[{i}]", ctx);
            else ctx.ReportUnknown($"{path}/Items[{i}]", item);
            i++;
        }

        parent.Remove(key);
        parent["Items"] = items;
        ctx.ReportSubstituted(path, "Inventory: {Size, Items} (1.20.1 shape)", "Items (1.21.1 shape, bare list, no wrapper)");
    }

    /// <summary>Exactly what <c>RecurseListOrCompound("Inventory", ItemSchemas.ItemStack,
    /// OrderedInventory)</c> would have done -- reproduced here since this method's registration as a
    /// <see cref="CompoundSchema.Transform"/> handler replaces that plain handler for the same key.</summary>
    private static void GenericInventoryHandling(NbtTag value, string path, ConversionContext ctx)
    {
        switch (value)
        {
            case ListTag lt:
            {
                var i = 0;
                foreach (NbtTag item in lt)
                {
                    if (item is CompoundTag ct) ItemSchemas.ItemStack.Apply(ct, $"{path}[{i}]", ctx);
                    else ctx.ReportUnknown($"{path}[{i}]", item);
                    i++;
                }
                break;
            }
            case CompoundTag ct2:
                ChunkSchema.OrderedInventory.Apply(ct2, path, ctx);
                break;
            default:
                ctx.ReportUnknown(path, value);
                break;
        }
    }
}
