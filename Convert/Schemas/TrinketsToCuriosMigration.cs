using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// Migrates player-equipped Trinkets items (playerdata's cardinal_components/trinkets:trinkets, a
/// Fabric-only Cardinal Components payload) into Curios' real NeoForge attachment shape -- the target
/// modpack runs Curios natively, not Connector-hosted Trinkets (confirmed live: "Curios API/: cape is
/// not a registered slot type!" in a real server log means Curios genuinely loaded and is genuinely
/// being asked about slots).
/// <para/>
/// The first version of this migration was built from bytecode disassembly alone and got three things
/// wrong, all corrected after the user added real Curios-equipped items to
/// <c>world_neoforge_sample</c> specifically to test this (the same "get a real target-side reference"
/// method used throughout this project) and a direct NBT dump (<c>dump-player</c>) was compared
/// against what this code had been writing:
/// <list type="bullet">
/// <item><b>Wrong top-level attachment key.</b> Assumed the pre-existing empty "NeoForgeData" field
/// (CLAUDE.md §6.3.1) was where NeoForge attachments live. It isn't -- "NeoForgeData" is a genuinely
/// separate, still-always-empty field; every real attachment (curios:inventory, vc_gliders:*,
/// flightlib:settings) lives under a *different* top-level compound, <b>"neoforge:attachments"</b>.
/// Writing to the wrong key meant Curios never read any of the migrated data at all -- the exact
/// "items disappeared" symptom the user reported.</item>
/// <item><b>Wrong Inmis backpack shape.</b> Assumed components["inmis:backpack"] was
/// { stacks: [...] } (a named field, matching how the rest of this project's componentization works).
/// The real shape is the bare list itself, with no wrapper -- confirmed by the real dump showing
/// components.inmis:backpack as a plain indexed list. Matches BackpackComponent.CODEC being a plain
/// Codec&lt;List&lt;ItemStack&gt;&gt; via .xmap(...), not a record codec with a named field.</item>
/// <item><b>Wrong Stacks/Cosmetics/Renders/ActiveStates/SavedBaseSize "Size".</b> Assumed this should
/// be however many real items were migrated. The real dump shows it's the slot's REAL DECLARED
/// CAPACITY instead (confirmed real values for this exact modpack: back=1, satchel=1, head=2, pouch=2
/// -- head and pouch both hold 2 real slots even when only 1 item is actually equipped). Writing too
/// small a Size risks real item loss on load: CurioInventory.init() copies old->new stacks handlers up
/// to min(oldSlots, newSlots), so an undersized saved Size can truncate away a real item during that
/// copy, not just render the slot with the wrong count.</item>
/// </list>
/// Everything else below (attachment registration, CurioInventory/CurioStacksHandler shape, bare slot
/// identifiers) was already correct, confirmed via direct bytecode disassembly of the real
/// curios-neoforge-9.5.1+1.21.1.jar, cross-checked against the real NeoForge ItemStackHandler source
/// (java/neoforge-1.21.1-mojmap-sources) and now also against the real dump:
/// <list type="bullet">
/// <item>The attachment itself: NeoForgeRegistries.Keys.ATTACHMENT_TYPES.register("inventory", ...)
/// under the "curios" DeferredRegister namespace -> registry id "curios:inventory", stored as a
/// compound key on the player's own "neoforge:attachments" (not "NeoForgeData", see above).</item>
/// <item>CurioInventory.serializeNBT(): { Curios: [ { Identifier: String, StacksHandler: {...} }, ... ] }.</item>
/// <item>CurioStacksHandler.serializeNBT(): { SavedBaseSize, Stacks, Cosmetics, Renders: {Renders:
/// [{Slot,Render}], Size}, ActiveStates: {ActiveStates: [{Slot,ActiveState}], Size}, HasCosmetic,
/// Visible, RenderToggle, DropRule }.</item>
/// <item>"Stacks"/"Cosmetics" reuse vanilla NeoForge's own ItemStackHandler shape verbatim (confirmed:
/// DynamicStackHandler extends ItemStackHandler with no serialization override) -- real source:
/// { Items: [{Slot:Int, ...stack.save(...)}], Size: Int }, sparse (empty stacks omitted).</item>
/// <item>Slot identifiers are always BARE strings, never namespaced, regardless of which mod's
/// data/&lt;namespace&gt;/curios/slots/ folder registered them -- confirmed via bytecode disassembly
/// of CuriosSlotManager.apply() and now the real dump (Identifier: "back"/"head"/"pouch"/"satchel",
/// no namespace prefix on any of them). Inmis's own data/inmis/curios/slots/back.json merely ADDS an
/// extra validator onto Curios' own plain "back" slot; Scout's satchel.json/pouch.json create
/// brand-new but still bare-named "satchel"/"pouch" slots.</item>
/// </list>
/// Real slot occupancy (item id -> target Curios slot) confirmed by scanning the whole world's
/// cardinal_components/trinkets:trinkets data (McWorldConverter.exe scan-trinkets), then
/// cross-checking each item's mod jar for its own Curios slot/tag registration (Inmis's
/// data/inmis/curios/slots/back.json validator, Scout's data/scout/curios/slots/{satchel,pouch}.json,
/// Create's/Villager Hats' data/curios/tags/item/head.json extending the base "head" slot). The one
/// real gap -- chest/cape (minecraft:elytra, vc_gliders paragliders, deeperdarker:soul_elytra) -- is
/// deliberately left unmapped. A generated-datapack approach (registering a dedicated Curios "cape"
/// slot, §6.5.18/§6.5.19) was tried and reverted (§6.5.20): the slot could hold an elytra, but a bare
/// Curios slot registration doesn't grant the actual gliding behavior real elytra needs (that requires
/// mod code hooking into Curios, which a datapack can't provide) -- confirmed by the user's own live
/// test. The user's chosen fix instead is adapting a real elytraslot NeoForge/Curios port.
/// <para/>
/// Booleans/enums with no confirmed per-slot value observed in the real dump (HasCosmetic, Visible,
/// RenderToggle, DropRule) all matched the widely-typical Curios defaults already used here (no
/// cosmetic variant, slot visible/toggleable, "DEFAULT" drop rule) -- these affect cosmetic/behavioral
/// polish, not whether the item data itself survives, and are now confirmed correct for every slot
/// actually observed, not just assumed.
/// </summary>
public static class TrinketsToCuriosMigration
{
    /// <summary>Real declared capacity per Curios slot, confirmed directly against a real
    /// world_neoforge_sample dump rather than derived from each slot's own JSON (which doesn't declare
    /// "size" for any of these -- the base curios "back"/"head" slots' JSON has no "size" field at all,
    /// and the observed real capacity doesn't obviously follow from the JSON alone). Governs
    /// Stacks/Cosmetics/Renders/ActiveStates/SavedBaseSize -- writing a too-small Size risks real item
    /// loss on load (see the class doc comment).</summary>
    private static readonly Dictionary<string, int> CuriosSlotCapacity = new()
    {
        ["back"] = 1,
        ["satchel"] = 1,
        ["head"] = 2,
        ["pouch"] = 2,
    };

    /// <summary>Item id -> target Curios slot, for items with their own dedicated/extended slot
    /// (confirmed per-item via each mod's own Curios slot/tag registration, not guessed from the
    /// Trinkets group name alone -- Inmis backpacks and Scout satchels both lived under Trinkets'
    /// single "chest/back" group, but route to two different Curios slots).</summary>
    private static readonly Dictionary<string, string> ContainerItemToCuriosSlot = new()
    {
        ["inmis:baby_backpack"] = "back",
        ["inmis:bejeweled_backpack"] = "back",
        ["inmis:blazing_backpack"] = "back",
        ["inmis:ender_pouch"] = "back",
        ["inmis:endless_backpack"] = "back",
        ["inmis:frayed_backpack"] = "back",
        ["inmis:gilded_backpack"] = "back",
        ["inmis:plated_backpack"] = "back",
        ["inmis:withered_backpack"] = "back",
        ["scout:pouch"] = "pouch",
        ["scout:upgraded_pouch"] = "pouch",
        ["scout:satchel"] = "satchel",
        ["scout:upgraded_satchel"] = "satchel",
    };

    /// <summary>(Trinkets group, Trinkets slot) -> Curios slot, for Trinkets slots where every real
    /// occupant routes uniformly regardless of the specific item id (confirmed: head/face's
    /// create:goggles and head/hat's villager-hats:* both extend Curios' base "head" slot tag, per
    /// those mods' own data/curios/tags/item/head.json).</summary>
    private static readonly Dictionary<(string Group, string Slot), string> GroupToCuriosSlot = new()
    {
        [("head", "face")] = "head",
        [("head", "hat")] = "head",
        // chest/cape deliberately NOT mapped here -- see the class doc comment (§6.5.20): the
        // generated-datapack "cape" slot approach was reverted after a real live test showed a bare
        // Curios slot registration doesn't grant actual elytra gliding behavior. Revisit once the user
        // has adapted a real elytraslot NeoForge/Curios port and can confirm its real target slot id.
    };

    /// <summary>
    /// Registered in place of a plain Handle for "cardinal_components" -- needs to mutate the PLAYER
    /// ROOT (a sibling of cardinal_components), not just cardinal_components itself, to write the new
    /// NeoForgeData."curios:inventory" structure. Otherwise identical to the previous plain-Handle
    /// version for every other cardinal component key.
    /// </summary>
    public static void HandleCardinalComponents(CompoundTag playerRoot, string key, string path, ConversionContext ctx)
    {
        ctx.MarkHandled();
        if (playerRoot[key] is not CompoundTag components) { ctx.ReportUnknown(path, playerRoot[key]); return; }

        foreach (string componentKey in components.Keys.ToArray())
        {
            NbtTag componentValue = components[componentKey];
            string childPath = $"{path}/<{componentKey}>";
            switch (componentKey)
            {
                case "vc_gliders:player_data":
                    ctx.MarkHandled();
                    if (componentValue is CompoundTag vc) PlayerDataSchema.VcGlidersPlayerData.Apply(vc, childPath, ctx);
                    else ctx.ReportUnknown(childPath, componentValue);
                    break;

                case "trinkets:trinkets":
                    ctx.MarkHandled();
                    if (componentValue is CompoundTag trinkets) MigrateTrinketsToCurios(playerRoot, components, trinkets, childPath, ctx);
                    else ctx.ReportUnknown(childPath, componentValue);
                    break;

                default:
                    ctx.Defer(childPath, componentValue,
                        "cardinal component side-data for a mod not yet researched -- either needs " +
                        "migration to neoforge:attachments, or the mod is simply absent on target " +
                        "(confirmed for showmeyourskin:armor_config via real server load, §6.5.2)");
                    break;
            }
        }
    }

    private static void MigrateTrinketsToCurios(CompoundTag playerRoot, CompoundTag cardinalComponents, CompoundTag trinkets, string path, ConversionContext ctx)
    {
        // Curios slot identifier -> item stacks (already componentized) migrated into it, aggregated
        // across every Trinkets group/slot that maps somewhere on Curios.
        var curiosSlots = new Dictionary<string, List<CompoundTag>>();
        var anyGroupLeftUnmigrated = false;

        foreach (string groupName in trinkets.Keys.ToArray())
        {
            NbtTag groupValue = trinkets[groupName];
            string groupPath = $"{path}/<{groupName}>";
            if (groupValue is not CompoundTag slots) { ctx.ReportUnknown(groupPath, groupValue); continue; }

            var groupHasLeftovers = false;
            foreach (string slotName in slots.Keys.ToArray())
            {
                NbtTag slotValue = slots[slotName];
                string slotPath = $"{groupPath}/<{slotName}>";
                if (slotValue is not CompoundTag slotCompound || slotCompound.Get<ListTag>("Items") is not { } items)
                {
                    ctx.ReportUnknown(slotPath, slotValue);
                    groupHasLeftovers = true;
                    continue;
                }

                bool slotFullyMigrated = true;
                var i = 0;
                foreach (NbtTag item in items)
                {
                    string itemPath = $"{slotPath}/Items[{i}]";
                    if (item is not CompoundTag itemCompound) { ctx.ReportUnknown(itemPath, item); i++; slotFullyMigrated = false; continue; }

                    string? id = itemCompound.Get<StringTag>("id")?.Value;
                    i++;
                    if (id is null or "minecraft:air") continue;

                    string? curiosSlot = ContainerItemToCuriosSlot.TryGetValue(id, out string? s1) ? s1
                        : GroupToCuriosSlot.TryGetValue((groupName, slotName), out string? s2) ? s2 : null;

                    if (curiosSlot is null)
                    {
                        // No confirmed Curios mapping yet (chest/cape and anything else unrecognized) --
                        // still validate the item itself (id substitution, item-conservation) so a real
                        // problem elsewhere in it doesn't go unnoticed, but leave it in place rather than
                        // guessing at a target slot.
                        ItemSchemas.ItemStack.Apply(itemCompound, itemPath, ctx);
                        slotFullyMigrated = false;
                        continue;
                    }

                    CompoundTag componentized = ItemComponentization.ComponentizeNestedItemStack(itemCompound, itemPath, ctx);
                    if (!curiosSlots.TryGetValue(curiosSlot, out List<CompoundTag>? list))
                        curiosSlots[curiosSlot] = list = new List<CompoundTag>();
                    list.Add(componentized);
                    ctx.ReportSubstituted(itemPath, $"trinkets:{groupName}/{slotName}", $"curios:{curiosSlot}");
                }

                if (slotFullyMigrated) slots.Remove(slotName);
                else groupHasLeftovers = true;
            }

            if (!groupHasLeftovers) trinkets.Remove(groupName);
            else anyGroupLeftUnmigrated = true;
        }

        if (curiosSlots.Count > 0)
        {
            // "neoforge:attachments", NOT "NeoForgeData" -- see the class doc comment for how this was
            // confirmed wrong the first time (a real dump showed "NeoForgeData" stays genuinely empty;
            // every real attachment, Curios included, lives under this different top-level key).
            if (playerRoot.Get<CompoundTag>("neoforge:attachments") is not { } attachments)
            {
                attachments = new CompoundTag("neoforge:attachments");
                playerRoot["neoforge:attachments"] = attachments;
            }

            var curiosList = new ListTag(null, NbtTagType.Compound);
            foreach ((string slotId, List<CompoundTag> stacks) in curiosSlots)
                curiosList.Add(BuildStacksHandlerEntry(slotId, stacks));

            attachments["curios:inventory"] = new CompoundTag(null) { ["Curios"] = curiosList };
        }

        if (anyGroupLeftUnmigrated)
        {
            ctx.Defer(path, trinkets,
                "some Trinkets slot(s) have no confirmed Curios mapping yet (anything not in " +
                "ContainerItemToCuriosSlot/GroupToCuriosSlot) -- items themselves were still " +
                "walked/validated above, just left in place under cardinal_components rather than " +
                "migrated, so nothing is lost while this is worked out");
        }
        else
        {
            cardinalComponents.Remove("trinkets:trinkets");
        }
    }

    /// <summary>
    /// Builds one Curios "Curios" list entry: {Identifier, StacksHandler}. See the class doc comment
    /// for exactly which parts of this shape are bytecode/source-confirmed vs. best-effort defaults.
    /// </summary>
    private static CompoundTag BuildStacksHandlerEntry(string slotId, List<CompoundTag> stacks)
    {
        // Real declared capacity, not "however many items we have" -- see CuriosSlotCapacity's doc
        // comment for why an undersized Size here risks real item loss on load, not just a wrong count.
        int capacity = CuriosSlotCapacity.GetValueOrDefault(slotId, stacks.Count);

        var itemsList = new ListTag(null, NbtTagType.Compound);
        for (int i = 0; i < stacks.Count; i++)
        {
            var entry = new CompoundTag(null) { ["Slot"] = new IntTag(null, i) };
            foreach ((string k, NbtTag v) in stacks[i]) entry[k] = v;
            itemsList.Add(entry);
        }

        var rendersList = new ListTag(null, NbtTagType.Compound);
        var activeStatesList = new ListTag(null, NbtTagType.Compound);
        for (int i = 0; i < capacity; i++)
        {
            rendersList.Add(new CompoundTag(null) { ["Slot"] = new IntTag(null, i), ["Render"] = new ByteTag(null, 1) });
            activeStatesList.Add(new CompoundTag(null) { ["Slot"] = new IntTag(null, i), ["ActiveState"] = new ByteTag(null, 1) });
        }

        var stacksHandler = new CompoundTag(null)
        {
            ["SavedBaseSize"] = new IntTag(null, capacity),
            ["Stacks"] = new CompoundTag(null) { ["Items"] = itemsList, ["Size"] = new IntTag(null, capacity) },
            ["Cosmetics"] = new CompoundTag(null) { ["Items"] = new ListTag(null, NbtTagType.Compound), ["Size"] = new IntTag(null, capacity) },
            ["Renders"] = new CompoundTag(null) { ["Renders"] = rendersList, ["Size"] = new IntTag(null, capacity) },
            ["ActiveStates"] = new CompoundTag(null) { ["ActiveStates"] = activeStatesList, ["Size"] = new IntTag(null, capacity) },
            ["HasCosmetic"] = new ByteTag(null, 0),
            ["Visible"] = new ByteTag(null, 1),
            ["RenderToggle"] = new ByteTag(null, 1),
            ["DropRule"] = new StringTag(null, "DEFAULT"),
        };

        return new CompoundTag(null) { ["Identifier"] = new StringTag(null, slotId), ["StacksHandler"] = stacksHandler };
    }
}
