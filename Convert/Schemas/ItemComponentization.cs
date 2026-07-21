using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
        // A sibling "id" handler that needs to rewrite BOTH id and count together (e.g. a quantity-
        // scaling substitution like hyper_experience_bottle -> nuggets/blocks) may have already removed
        // this key and written the final "count" itself, taking over full responsibility for it --
        // CompoundSchema.Apply still invokes this handler regardless (it snapshots keys before any
        // mutator runs), so this must tolerate the key already being gone rather than crash on the
        // bare indexer. Nothing left to do in that case.
        if (parent.Get<NbtTag>(key) is not { } countTag) { ctx.MarkHandled(); return; }

        // A single real occurrence in the full ~10GB world had "Count" already stored as an Int rather
        // than the expected Byte -- root cause not chased down (one instance out of tens of millions),
        // but the safe, defensible handling either way is the same: the key still needs renaming to
        // lowercase "count", and whatever the real numeric value is should be preserved exactly, not
        // discarded just because the value's own tag type was already modern-shaped.
        int value = countTag switch
        {
            ByteTag b => b.Value,
            IntTag i => i.Value,
            _ => -1,
        };
        if (value < 0) { ctx.ReportUnknown(path, countTag); return; }
        parent.Remove(key);
        parent["count"] = new IntTag(null, value);
        ctx.ReportSubstituted(path, "Count (Byte or already-Int, 1.20.1-ish shape)", "count (Int, 1.21.1 shape)");
    }

    /// <summary>
    /// Registered in place of the plain <c>Substitute("id", Substitutions.BlockAndItemIds, ...)</c> on
    /// every item-stack "id" key (ItemSchemas.ItemStack, EntitySchema.EntityItemStack): intercepts the
    /// one confirmed case needing a QUANTITY conversion alongside the id rewrite
    /// (<see cref="TryConvertHyperExperienceBottle"/>), falling back to the exact same dictionary
    /// substitute-or-defer behavior as <see cref="CompoundSchema.Substitute"/> for everything else.
    /// </summary>
    public static void DispatchItemIdSubstitution(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (TryConvertHyperExperienceBottle(parent, path, ctx)) return;
        if (TryConvertVinurlRecord(parent, path, ctx)) return;

        NbtTag value = parent[key];
        if (value is StringTag st && Substitutions.BlockAndItemIds.TryGetValue(st.Value, out string? replacement))
        {
            parent[key] = new StringTag(key, replacement);
            ctx.ReportSubstituted(path, st.Value, replacement);
        }
        else
        {
            ctx.Defer(path, value, "item ID needs target-existence check (§6.3, §4a)");
        }
    }

    /// <summary>
    /// create_enchantment_industry:hyper_experience_bottle -- confirmed via jar lang-key diff that the
    /// mod's own 2.4.2 target port dropped the whole "throwable hyper XP bottle" mechanic entirely
    /// (neither the item nor its thrown-entity form survive), replacing it with a bucket/cake/nugget/
    /// block-based liquid-XP system. User-confirmed real conversion math (their own domain knowledge of
    /// the mod, cross-checked against the target jar's own real crafting recipes before implementing):
    /// 1 bottle held 10 mB of Liquid Hyper Experience; 1 super_experience_nugget represents 3 mB of
    /// Liquid Experience, and super experience is produced from liquid experience (via a lightning-struck
    /// Block of Experience) at the same 1:1 rate the old hyper-bottle mechanic used -- so nugget count is
    /// a reasonable best-effort approximation, not an exact value (fundamentally lossy: no fractional
    /// nugget can represent leftover mB, and this is an approximation of a game mechanic's own output
    /// rate, not a unit-exact conversion).
    /// <para/>
    /// A 1-bottle-to-many-nuggets conversion can overflow a normal 64-max stack (a full 64-bottle stack
    /// would naively need ~213 nuggets). Per the user's own design: consolidate first into
    /// super_experience_block (confirmed via the target jar's own real crafting recipes,
    /// data/create_enchantment_industry/recipe/crafting/{super_experience_block,super_experience_nugget}.json
    /// -- exactly 9 nuggets &lt;-&gt; 1 block, both directions), which caps the ORIGINAL slot at a worst
    /// case of 23 blocks (well under any stack limit) for a full 64-bottle stack. Only the LEFTOVER
    /// nuggets (always &lt; 9, so at most 8) go to the salvage vault, and only when at least one block
    /// was actually produced -- the common real case (a handful of bottles) never needs the vault at all,
    /// the original slot just becomes that many nuggets directly.
    /// </summary>
    private static bool TryConvertHyperExperienceBottle(CompoundTag parent, string idPath, ConversionContext ctx)
    {
        const string BottleId = "create_enchantment_industry:hyper_experience_bottle";
        const string NuggetId = "create_enchantment_industry:super_experience_nugget";
        const string BlockId = "create_enchantment_industry:super_experience_block";
        const int BottleMilliBucketsHyperExperience = 10;
        const int NuggetMilliBucketsExperience = 3;
        const int NuggetsPerBlock = 9;

        if (parent.Get<StringTag>("id") is not { } idTag || idTag.Value != BottleId) return false;

        int bottleCount = parent.Get<NbtTag>("Count") switch
        {
            ByteTag b => b.Value,
            IntTag i => i.Value,
            _ => parent.Get<IntTag>("count")?.Value ?? -1,
        };
        if (bottleCount <= 0)
        {
            ctx.ReportUnknown(idPath, idTag);
            return true;
        }

        int totalNuggets = bottleCount * BottleMilliBucketsHyperExperience / NuggetMilliBucketsExperience;
        int blocks = totalNuggets / NuggetsPerBlock;
        int remainingNuggets = totalNuggets - blocks * NuggetsPerBlock;

        // Take over full responsibility for both "id" and count -- remove whichever count key shape is
        // present so the sibling Count/count handler (already made tolerant of this, see
        // RenameCountToLowercaseInt's own doc comment) becomes a no-op instead of clobbering this result.
        parent.Remove("Count");
        parent.Remove("count");

        // Generic, count-independent descriptions -- ReportSubstituted groups by the exact (path, from,
        // to) tuple, so embedding the actual bottleCount/blocks/nuggets numbers here would give every
        // distinct stack size its own report entry instead of aggregating cleanly, same convention
        // FluidTankSchemas' own ReshapeTankContent already follows for its own Amount conversion.
        const string FromDescription = $"{BottleId} (10 mB Liquid Hyper Experience each, approximated conversion)";
        if (blocks > 0)
        {
            parent["id"] = new StringTag(null, BlockId);
            parent["count"] = new IntTag(null, blocks);
            if (remainingNuggets > 0)
            {
                var overflowNugget = new CompoundTag(null)
                {
                    ["id"] = new StringTag(null, NuggetId),
                    ["count"] = new IntTag(null, remainingNuggets),
                };
                ctx.Relocate($"{idPath}/overflow", overflowNugget,
                    $"hyper_experience_bottle -> super_experience_block conversion leftover ({remainingNuggets} nugget(s) too few to consolidate into another whole block)");
                ctx.ReportSubstituted(idPath, FromDescription,
                    $"{BlockId} (+ {NuggetId} leftover relocated to salvage vault; 3 mB Liquid Experience each)");
            }
            else
            {
                ctx.ReportSubstituted(idPath, FromDescription, $"{BlockId} (3 mB Liquid Experience each)");
            }
        }
        else
        {
            parent["id"] = new StringTag(null, NuggetId);
            parent["count"] = new IntTag(null, remainingNuggets);
            ctx.ReportSubstituted(idPath, FromDescription, $"{NuggetId} (3 mB Liquid Experience each)");
        }
        return true;
    }

    /// <summary>
    /// vinurl:custom_record (a Fabric mod letting players write an arbitrary streaming URL onto a real
    /// vanilla RecordItem subclass, so it plays in a real jukebox) has no NeoForge port; the user's
    /// chosen replacement is Analog Audio's cassette_tape system, confirmed via decompile to be a
    /// completely different device (a Cassette Deck, not a jukebox) with no jukebox integration at all --
    /// per the user's own explicit instruction, convert the item regardless of which container it's in
    /// (including a real vanilla jukebox's own RecordItem field, already routed through this exact
    /// dispatch since ChunkSchema.BlockEntity recurses into "RecordItem" via ItemSchemas.ItemStack) and
    /// let the user manually deal with any jukebox that can no longer play it afterward.
    /// <para/>
    /// Source shape confirmed via decompile of VinURLDiscItem/JukeboxMixin (vinurl-1.1.2.jar): the item
    /// extends vanilla's own RecordItem directly (jukebox placement/removal needs no custom code at all)
    /// and stores exactly one field, <c>tag.music_url</c> (a plain string) -- JukeboxMixin's own
    /// startPlaying override reads this exact key off the record ItemStack. No title/name field exists
    /// anywhere in the source mod.
    /// <para/>
    /// Target shape confirmed via decompile of Analog-Audio-0.1.0.jar's CassetteData/ModDataComponents:
    /// a real component, <c>analogaudio:cassette_data</c> (registered "cassette_data" under the
    /// "analogaudio" namespace), holding a record with 4 REQUIRED fields (uuid, url, name, color -- all
    /// via plain <c>fieldOf</c>, no default) and 3 optional fields with confirmed real defaults (volume
    /// -1.0f, duration 0L, authorUuid "" -- all via <c>optionalFieldOf(key, default)</c>, so they're
    /// simply omitted here rather than guessed at). The item itself is <c>analogaudio:cassette_tape</c>
    /// (ModItems, registered "cassette_tape"). Of the 4 required fields, only "url" has a real source
    /// value:
    /// - "url": the original music_url, unchanged.
    /// - "name": no source-side title data exists at all -- reusing the URL itself (rather than
    ///   inventing placeholder text) so nothing the user could use to identify the track is lost.
    /// - "color": confirmed via DirectColoredCassetteRecipe's own dye-mixing bytecode that a fresh/undyed
    ///   cassette's base color is the literal int 16777215 (0xFFFFFF, plain white) -- the value the
    ///   recipe's own color-mixing loop starts from before any dye is applied.
    /// - "uuid": a real required field with no source-side equivalent at all (most likely an internal
    ///   cache/identity key for Analog Audio's own upload/streaming system, unrelated to a Minecraft
    ///   player UUID -- vinurl never tracked "who recorded this"). Rather than a random value (which
    ///   would make this conversion non-reproducible), derived deterministically from the URL itself via
    ///   the same algorithm as Java's <c>UUID.nameUUIDFromBytes</c> (MD5 of the UTF-8 bytes, RFC 4122
    ///   version 3) -- see <see cref="DeterministicUuidFromString"/>. Two source records sharing the same
    ///   URL naturally get the same uuid, which seems like the more correct outcome for a same-track
    ///   identity key than two arbitrary distinct ones.
    /// </summary>
    private static bool TryConvertVinurlRecord(CompoundTag parent, string idPath, ConversionContext ctx)
    {
        const string SourceId = "vinurl:custom_record";
        const string TargetId = "analogaudio:cassette_tape";
        const int DefaultUndyedColor = 16777215; // 0xFFFFFF -- confirmed via DirectColoredCassetteRecipe

        if (parent.Get<StringTag>("id") is not { } idTag || idTag.Value != SourceId) return false;

        string url = parent.Get<CompoundTag>("tag")?.Get<StringTag>("music_url")?.Value ?? "";

        parent["id"] = new StringTag(null, TargetId);
        parent.Remove("tag");
        parent["components"] = new CompoundTag(null)
        {
            ["analogaudio:cassette_data"] = new CompoundTag(null)
            {
                ["uuid"] = new StringTag(null, DeterministicUuidFromString(url)),
                ["url"] = new StringTag(null, url),
                ["name"] = new StringTag(null, url),
                ["color"] = new IntTag(null, DefaultUndyedColor),
            },
        };

        ctx.ReportSubstituted(idPath, "vinurl:custom_record (tag.music_url, 1.20.1 shape)",
            "analogaudio:cassette_tape (components[\"analogaudio:cassette_data\"], 1.21.1 shape -- jukebox playback not supported by target, per user's own instruction)");
        return true;
    }

    /// <summary>
    /// Java's <c>UUID.nameUUIDFromBytes</c> algorithm (MD5 of the input bytes, RFC 4122 version 3,
    /// IETF variant bits) -- reimplemented here (rather than invented) so a deterministic identity key
    /// can be derived from a URL string with no source-side uuid equivalent at all, per
    /// <see cref="TryConvertVinurlRecord"/>'s own doc comment.
    /// </summary>
    private static string DeterministicUuidFromString(string input)
    {
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return string.Join("-",
            System.Convert.ToHexStringLower(hash, 0, 4),
            System.Convert.ToHexStringLower(hash, 4, 2),
            System.Convert.ToHexStringLower(hash, 6, 2),
            System.Convert.ToHexStringLower(hash, 8, 2),
            System.Convert.ToHexStringLower(hash, 10, 6));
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
        // A sibling "id" handler (e.g. TryConvertVinurlRecord) may have already removed this key and
        // written its own "components" directly, taking over full responsibility for it --
        // CompoundSchema.Apply still invokes every snapshotted key's handler regardless of whether the
        // key still exists (same tolerance already established for RenameCountToLowercaseInt). Nothing
        // left to do in that case.
        if (!parent.ContainsKey(key)) { ctx.MarkHandled(); return; }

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
    /// Registered as the "tag" handler on <see cref="EntitySchema.EntityItemStack"/> in place of the
    /// ordinary <see cref="DispatchItemTag"/>: for an entity-embedded item, ALWAYS componentizes "tag"
    /// via <see cref="ConvertTagFieldsToComponents"/> (after checking the same special cases as
    /// everywhere else) instead of falling through to <see cref="ItemSchemas.ItemTag"/>'s
    /// trust-DFU-for-vanilla-items path. Confirmed real, entity-embedded-specific DFU gap, same class as
    /// <see cref="RenameCountToLowercaseInt"/>'s already-fixed Count field: a boat's carried banner
    /// (MoreBannerFeatures' own "Banner" ItemStack field) still has tag.BlockEntityTag.Patterns in
    /// 1.20.1 shape after our own Phase 1 pass (confirmed directly against world_sample), and per a
    /// live-test report the patterns are lost on load. Ordinary (non-entity) items still leave "tag" to
    /// DFU as before via <see cref="DispatchItemTag"/> -- this is scoped to entity-held items
    /// specifically, matching the confirmed failure class rather than broadening it further.
    /// </summary>
    public static void DispatchEntityItemTag(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not CompoundTag tag)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        string id = parent.Get<StringTag>("id")?.Value ?? "minecraft:air";

        if (TryComponentizeSpecialCase(id, tag, parent, path, ctx)) return;

        ConvertTagFieldsToComponents(tag, parent, path, ctx);
        parent.Remove(key);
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
        // display.color -> minecraft:dyed_color for arbitrary item ids (most likely because vanilla's
        // own dye-color fixer is scoped to a fixed list of vanilla dyeable items, not a structural
        // any-item transform). ComponentizeInmisBackpack/ComponentizeScoutBag both tolerate a null list
        // now, correctly omitting the container component entirely when there's genuinely no
        // Inventory/Items field yet (see their own doc comments).
        //
        // CORRECTION, confirmed by a real live-test report: the line this comment used to end with --
        // "...the way it does [convert] Enchantments/Damage/RepairCost for arbitrary item ids" -- was
        // wrong. A plain enchanted item sitting in ORDINARY player inventory (not a modded container,
        // not entity-embedded, the single most standard vanilla path there is) still had
        // tag.StoredEnchantments/tag.Enchantments in 1.20.1 shape after conversion, and the user
        // reported "all enchantments have disappeared, even on items in the inventory" after a real
        // server load. This is the same class of gap as display.color/map/banner_patterns, just for a
        // field this project had assumed (never actually tested) was safe.
        //
        // SECOND CORRECTION, confirmed by another round of real live-test reports: this check used to
        // be scoped to Enchantments/StoredEnchantments only, on the theory that everything else
        // ConvertTagFieldsToComponents knows how to handle (Damage, RepairCost, Potion) was safely
        // DFU-reachable at this same standard, uncontained path -- never actually verified, same mistake
        // as the original Enchantments assumption. A real top-level minecraft:potion in ordinary player
        // EnderItems (not nested in any container) still had tag.Potion in 1.20.1 shape after our own
        // Phase 1 pass; the user separately reported "unenchanted damaged items in a chest lost their
        // damage value" and "potions lost their effect" from a live server. A real player_head nested one
        // level into a shulker box also had tag.SkullOwner swept into custom_data instead of the real
        // minecraft:profile component (see ConvertTagFieldsToComponents' own SkullOwner case) -- since
        // that sweep only happens once full componentization already fires for some OTHER reason, a
        // player head with no other trigger field present (an ordinary named skull, no enchantments) at
        // this same standard, uncontained path would still be fully missed today. Broadened the check to
        // cover every field ConvertTagFieldsToComponents specifically knows how to convert, not just
        // Enchantments -- matching what DispatchEntityItemTag already does unconditionally for
        // entity-held items, just extended to ordinary items too. Anything not listed here still falls
        // through to the ordinary trust-DFU ItemTag.Apply path, same as before.
        // THIRD ADDITION, not (yet) confirmed by a live-test report -- found proactively by reading the
        // real DFU source itself (see Substitutions.cs' own vanilla-rename discovery, same investigation):
        // a lodestone compass's LodestonePos/LodestoneDimension/LodestoneTracked fields are a real,
        // separate DFU fixer (LodestoneCompassComponentFix + ItemStackComponentizationFix's own
        // fixLodestoneTracker) in the same DataVersion range as everything else this gate already covers.
        // Included preemptively rather than waiting for a report, same reasoning as the shulker-box
        // structural-only check's own preemptive extension to banners.
        //
        // FOURTH CORRECTION, confirmed by a real live-test report: "display" (an anvil-renamed item's
        // own custom name, not just the narrow banner/map display-name-override fixers investigated and
        // correctly ruled out separately) was NOT in this list. An item renamed at an anvil with no
        // Enchantments/Damage/RepairCost/Potion/SkullOwner/Lodestone data present -- a genuinely common
        // case, unlike the other trigger fields which all require the item to ALSO be enchanted/damaged/
        // etc. -- fell all the way through to the ordinary trust-DFU path, leaving tag.display.Name
        // unconverted and the custom name invisible on target. Exact same "assumed generically
        // DFU-reachable, never verified" mistake as every other entry in this list, just for the single
        // most commonly-triggered field of all of them (anvil-renaming a plain item is far more common
        // than damaging/enchanting/potion-filling/etc. one with nothing else special about it).
        //
        // FIFTH ADDITION: after the user pointed out that bypassing DFU means we own ALL of its
        // item-level work, read the real dispatch table itself (ItemStackComponentizationFix.
        // fixItemStack, the single authoritative list of every field this fixer touches) instead of
        // continuing to guess field-by-field. Added every remaining generic (not needing the item's own
        // id to interpret) field from that table: CustomModelData, Unbreakable, EntityTag (spawn-egg-
        // style entity data), Trim, AttributeModifiers, and "pages" (writable/written book -- the id
        // itself picks which of the two shapes applies, handled inside ConvertTagFieldsToComponents).
        // Confirmed real, substantial content for books specifically (a player's own hand-written story,
        // multiple pages, author, title -- previously silently left in 1.20.1 shape entirely).
        // Id-gated fields from the same table (bucketed mobs, goat_horn's instrument, crossbow's
        // ChargedProjectiles, firework rocket/star) are dispatched separately, by id, from
        // DispatchItemTag/DispatchEntityItemTag directly -- see TryComponentizeIdGatedSpecialCase.
        //
        // SIXTH CORRECTION, a real bug found while verifying an unrelated fix (map Decorations): this
        // generic gate used to be the FIRST check in this function, ahead of every container/id-specific
        // case below (shulker box, Inmis, Scout, sculk_transmitter, filled_map, banner, minecart
        // contraption, schematic, bucketed mobs, goat_horn, crossbow, firework rocket/star, suspicious
        // stew). Since it matches on "display" alone (the single most common trigger -- any named or
        // dyed item), ANY container/special item that also happens to be named or dyed would short-circuit
        // here and skip its own dedicated handling entirely, silently dumping its real container/component
        // data into minecraft:custom_data instead. Confirmed real and severe: a real, previously-verified
        // inmis:frayed_backpack (dyed, §6.5.29/§6.5.31's own test fixture, holding 4 real sculk
        // transmitters) reproduced exactly this -- dyed_color converted correctly, but the ENTIRE
        // Inventory (with all 4 transmitters, none of which got their own linked_pos treatment either)
        // landed in custom_data instead of components["inmis:backpack"]. This never showed up as
        // "Unknown" (nothing aborts a run over it) and "0 unknown" full-world runs gave false confidence.
        // Moved to run LAST (see the bottom of this function), as the generic fallback for anything not
        // matched by a more specific case first -- exactly the fail-closed-but-most-specific-wins
        // ordering every other dispatch in this project already follows.

        // A shulker-box-shaped item (any of the 17 vanilla shulker box items) -- same DFU gap class as
        // banners: whatever vanilla fixer moves a shulker box's contents into components["minecraft:
        // container"] is (like BannerPatternFormatFix) almost certainly scoped to a real block entity,
        // not an item's own BlockEntityTag copy of the same shape. Confirmed via a real user report:
        // "shulker boxes lost their contents". Checked structurally (an Items list under BlockEntityTag)
        // rather than against all 17 colored item ids, and NOT gated on BlockEntityTag.id ==
        // "minecraft:shulker_box" -- the banner case above turned out to have real-world instances
        // (a MoreBannerFeatures boat's "Banner" field) missing that id field entirely, so the same
        // structural-only check is applied here preemptively rather than waiting for a matching report.
        if (tag.Get<CompoundTag>("BlockEntityTag") is { } shulkerBlockEntityTag &&
            shulkerBlockEntityTag.Get<ListTag>("Items") is { } shulkerItems)
        {
            ComponentizeShulkerBox(target, tag, shulkerBlockEntityTag, shulkerItems, path, ctx);
            return true;
        }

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

        // A patterned banner ITEM (minecraft:<color>_banner) -- vanilla, same class of DFU gap already
        // confirmed for display.color/map: a real banner sitting in ordinary player inventory
        // (world_sample's level.dat/Data/Player/Inventory and the standalone playerdata file both) still
        // had tag.BlockEntityTag.Patterns in 1.20.1 shape after our own Phase 1 pass, confirmed via a
        // user report -- DFU's own BannerPatternFormatFix (see BannerSchemas' own doc comment) is a
        // NamedEntityFix keyed to References.BLOCK_ENTITY, "minecraft:banner", which only fires for an
        // actual block entity, not an item's own BlockEntityTag wrapper copy of the same shape. Gated on
        // Patterns actually being present -- an unpatterned (plain dyed) banner has nothing to convert
        // and safely falls through to the ordinary trust-DFU path.
        //
        // Deliberately NOT gated on BlockEntityTag.id == "minecraft:banner": a real banner picked up
        // from a placed block carries that field (it's the block entity's own self-describing id,
        // preserved verbatim by ItemStack.save()), but a real jacaranda boat's MoreBannerFeatures
        // "Banner" field (a boat entity, not an item in a container) had BlockEntityTag: {Patterns: [...]}
        // with NO id field at all -- confirmed against real world content. Both are unambiguously banner
        // data; Patterns' presence alone is sufficient.
        if (BannerSchemas.IsStandingBannerName(id, out _) &&
            tag.Get<CompoundTag>("BlockEntityTag") is { } bannerBlockEntityTag &&
            bannerBlockEntityTag.Get<ListTag>("Patterns") is { } bannerPatterns)
        {
            ComponentizeBanner(target, tag, bannerPatterns, path, ctx);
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

        // Create's schematic item -- confirmed via bytecode disassembly of the real SchematicItem/
        // AllDataComponents classes that its data moved entirely off "tag" onto Create's own registered
        // components (create:schematic_owner/_file/_anchor/_rotation/_mirror/_bounds/_deployed), the
        // same "modded item's own data adopting the component system, DFU never touches it" class of gap
        // as create:minecart_contraption_data. Confirmed real content: a user report ("schematics lost
        // their tag") plus real Owner/File/Anchor/Bounds/Rotation/Mirror/Deployed data found in the world.
        if (id == "create:schematic" && (tag.ContainsKey("Anchor") || tag.ContainsKey("Owner") || tag.ContainsKey("File")))
        {
            ComponentizeSchematic(target, tag, path, ctx);
            return true;
        }

        // The remaining id-gated cases from the real ItemStackComponentizationFix.fixItemStack
        // dispatch table (see this file's own gate comment above for context) -- each needs the item's
        // own id to know which shape applies, so they're checked here rather than via a generic
        // structural key check.
        if (BucketedMobItemIds.Contains(id) &&
            (tag.ContainsKey("Age") || tag.ContainsKey("Health") || tag.ContainsKey("Variant") ||
             tag.ContainsKey("NoAI") || tag.ContainsKey("HuntingCooldown") || tag.ContainsKey("BucketVariantTag")))
        {
            ComponentizeBucketedMobData(target, tag, path, ctx);
            return true;
        }

        if (id == "minecraft:goat_horn" && tag.Get<StringTag>("instrument") is { } instrument)
        {
            target.Remove("tag");
            target["components"] = new CompoundTag(null) { ["minecraft:instrument"] = new StringTag(null, instrument.Value) };
            ctx.ReportSubstituted(path, "tag.instrument (1.20.1 shape)", "components[\"minecraft:instrument\"] (1.21.1 shape)");
            return true;
        }

        if (id == "minecraft:crossbow" && tag.Get<ListTag>("ChargedProjectiles") is { } chargedProjectiles)
        {
            ComponentizeCrossbowChargedProjectiles(target, tag, chargedProjectiles, path, ctx);
            return true;
        }

        if (id == "minecraft:firework_rocket" && tag.Get<CompoundTag>("Fireworks") is { } fireworks)
        {
            ComponentizeFireworkRocket(target, tag, fireworks, path, ctx);
            return true;
        }

        // Real fixItemStack: "if (is(suspicious_stew)) moveTagToComponent("effects", "minecraft:
        // suspicious_stew_effects")" -- but that's only correct AFTER an earlier fixer
        // (MobEffectIdFix.fixSuspiciousStewTag, confirmed via source) has already renamed the field from
        // "Effects" to "effects" and reshaped {EffectId, EffectDuration} -> {id, duration}. Since our own
        // componentization bypasses the whole DFU chain, both steps have to happen here, not just the
        // move -- confirmed real via a full-world scan finding real suspicious stews still carrying the
        // legacy "Effects"/EffectId/EffectDuration/quilt:effect_id shape (CLAUDE.md §6.3.4's own
        // established finding that quilt:effect_id already gives the portable string id, same pattern as
        // ActiveEffects/CustomPotionEffects elsewhere in this project).
        if (id == "minecraft:suspicious_stew" && tag.Get<ListTag>("Effects") is { } stewEffects)
        {
            ComponentizeSuspiciousStew(target, tag, stewEffects, path, ctx);
            return true;
        }

        if (id == "minecraft:firework_star" && tag.Get<CompoundTag>("Explosion") is { } explosion)
        {
            target.Remove("tag");
            var fireworkComponents = new CompoundTag(null) { ["minecraft:firework_explosion"] = ConvertFireworkExplosion(explosion) };
            var fireworkLeftover = new CompoundTag(null);
            foreach ((string k, NbtTag v) in tag)
            {
                if (k == "Explosion") continue;
                if (k == "display" && v is CompoundTag fireworkDisplay) { ExtractDisplayComponents(fireworkDisplay, fireworkComponents, fireworkLeftover); continue; }
                fireworkLeftover[k] = v;
            }
            if (fireworkLeftover.Count > 0) fireworkComponents["minecraft:custom_data"] = fireworkLeftover;
            target["components"] = fireworkComponents;
            ctx.ReportSubstituted(path, "tag.Explosion (1.20.1 shape)", "components[\"minecraft:firework_explosion\"] (1.21.1 shape)");
            return true;
        }

        // The generic, id-agnostic fallback -- deliberately checked LAST, after every container/id-
        // specific case above, per this function's own "SIXTH CORRECTION" comment. Fires whenever the
        // tag has any field ConvertTagFieldsToComponents specifically knows how to convert, but only once
        // nothing more specific already claimed this item.
        if (tag.ContainsKey("Enchantments") || tag.ContainsKey("StoredEnchantments") ||
            tag.ContainsKey("Damage") || tag.ContainsKey("RepairCost") || tag.ContainsKey("Potion") ||
            tag.ContainsKey("SkullOwner") || tag.ContainsKey("LodestonePos") || tag.ContainsKey("LodestoneDimension") ||
            tag.ContainsKey("display") || tag.ContainsKey("CustomModelData") || tag.ContainsKey("Unbreakable") ||
            tag.ContainsKey("EntityTag") || tag.ContainsKey("Trim") || tag.ContainsKey("AttributeModifiers") ||
            tag.ContainsKey("pages") || tag.ContainsKey("CanDestroy") || tag.ContainsKey("CanPlaceOn") ||
            tag.ContainsKey("HideFlags"))
        {
            ConvertTagFieldsToComponents(tag, target, path, ctx);
            target.Remove("tag");
            return true;
        }

        return false;
    }

    private static readonly HashSet<string> BucketedMobItemIds =
    [
        "minecraft:pufferfish_bucket", "minecraft:salmon_bucket", "minecraft:cod_bucket",
        "minecraft:tropical_fish_bucket", "minecraft:axolotl_bucket", "minecraft:tadpole_bucket",
    ];

    private static readonly string[] BucketedMobTags =
    [
        "NoAI", "Silent", "NoGravity", "Glowing", "Invulnerable", "Health", "Age", "Variant", "HuntingCooldown", "BucketVariantTag",
    ];

    /// <summary>
    /// Real vanilla <c>ItemStackComponentizationFix.fixBucketedMobData</c>, confirmed via source: every
    /// field in <see cref="BucketedMobTags"/> that's present moves, unrenamed, into
    /// <c>minecraft:bucket_entity_data</c> -- a bare move, no reshaping. Confirmed real, substantial
    /// content: a real axolotl bucket with Age/Health/Variant data, previously left in 1.20.1 shape
    /// (tag.Age/Health/Variant) with the target's own bucket-mob rendering/behavior code never reading
    /// it, entirely.
    /// </summary>
    private static void ComponentizeBucketedMobData(CompoundTag parent, CompoundTag tag, string path, ConversionContext ctx)
    {
        var bucketData = new CompoundTag(null);
        foreach (string bucketTag in BucketedMobTags)
        {
            if (tag.Get<NbtTag>(bucketTag) is { } value) bucketData[bucketTag] = value;
        }

        var components = new CompoundTag(null) { ["minecraft:bucket_entity_data"] = bucketData };
        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (BucketedMobTags.Contains(k)) continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }
        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.{Age,Health,Variant,...} (1.20.1 shape)", "components[\"minecraft:bucket_entity_data\"] (1.21.1 shape)");
    }

    /// <summary>
    /// Real vanilla <c>ItemStackComponentizationFix.fixFireworkRocket</c>, confirmed via source:
    /// <c>Fireworks.Flight</c> (Int) -&gt; <c>flight_duration</c> (Byte) and <c>Fireworks.Explosions[]</c>
    /// (each reshaped via <see cref="ConvertFireworkExplosion"/>) -&gt; <c>explosions</c>, both wrapped
    /// in <c>minecraft:fireworks</c>. Confirmed real content: real firework_rocket items with
    /// Fireworks.Flight set, previously left in 1.20.1 shape.
    /// </summary>
    /// <summary>
    /// Real vanilla behavior, but stitched together from TWO separate real fixers rather than one:
    /// <c>MobEffectIdFix.fixSuspiciousStewTag</c> (an EARLIER fixer, confirmed via source) renames
    /// <c>Effects</c> (Byte/Int <c>EffectDuration</c>/<c>EffectId</c> pairs, the legacy pre-1.20.5 shape --
    /// same field names as <see cref="ItemSchemas.AltMobEffectEntry"/>'s existing Defer registration) to
    /// <c>effects</c> with each entry becoming <c>{id, duration}</c>, THEN
    /// <c>ItemStackComponentizationFix.fixItemStack</c> moves that already-renamed field to
    /// <c>minecraft:suspicious_stew_effects</c>. Since our componentization bypasses the whole chain, both
    /// steps happen here. <c>id</c> comes from <c>quilt:effect_id</c> when present (matching this world's
    /// own established pattern, CLAUDE.md §6.3.4 -- Quilt stamps a portable string id alongside the legacy
    /// numeric one on every mob-effect-shaped compound found in this world so far) -- an entry with
    /// neither is reported Unknown rather than guessed at via the legacy numeric ID_MAP table, which this
    /// project has never needed to port.
    /// </summary>
    private static void ComponentizeSuspiciousStew(CompoundTag parent, CompoundTag tag, ListTag oldEffects, string path, ConversionContext ctx)
    {
        var newEffects = new ListTag(null, NbtTagType.Compound);
        foreach (NbtTag effect in oldEffects)
        {
            if (effect is not CompoundTag effectCompound) continue;
            if (effectCompound.Get<StringTag>("quilt:effect_id") is not { } effectId)
            {
                ctx.ReportUnknown($"{path}/tag/Effects[]", effect);
                continue;
            }
            int duration = effectCompound.Get<IntTag>("EffectDuration")?.Value ?? 0;
            newEffects.Add(new CompoundTag(null)
            {
                ["id"] = new StringTag(null, effectId.Value),
                ["duration"] = new IntTag(null, duration),
            });
        }

        var components = new CompoundTag(null) { ["minecraft:suspicious_stew_effects"] = newEffects };
        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k == "Effects") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }
        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.Effects (1.20.1 shape)", "components[\"minecraft:suspicious_stew_effects\"] (1.21.1 shape)");
    }

    private static void ComponentizeFireworkRocket(CompoundTag parent, CompoundTag tag, CompoundTag fireworks, string path, ConversionContext ctx)
    {
        var explosions = new ListTag(null, NbtTagType.Compound);
        if (fireworks.Get<ListTag>("Explosions") is { } oldExplosions)
        {
            foreach (NbtTag explosion in oldExplosions)
            {
                if (explosion is CompoundTag explosionCompound) explosions.Add(ConvertFireworkExplosion(explosionCompound));
            }
        }
        byte flightDuration = fireworks.Get<NbtTag>("Flight") switch
        {
            ByteTag b => b.Value,
            IntTag i => (byte)i.Value,
            _ => 0,
        };

        var components = new CompoundTag(null)
        {
            ["minecraft:fireworks"] = new CompoundTag(null)
            {
                ["explosions"] = explosions,
                ["flight_duration"] = new ByteTag(null, flightDuration),
            },
        };
        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k == "Fireworks") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }
        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.Fireworks (1.20.1 shape)", "components[\"minecraft:fireworks\"] (1.21.1 shape)");
    }

    /// <summary>
    /// Real vanilla <c>ItemStackComponentizationFix.fixFireworkExplosion</c>, confirmed via source:
    /// <c>Type</c> (Int, 0-4) -&gt; <c>shape</c> (String enum), plus straight renames
    /// <c>Colors</c>-&gt;<c>colors</c>, <c>FadeColors</c>-&gt;<c>fade_colors</c>, <c>Trail</c>-&gt;
    /// <c>has_trail</c>, <c>Flicker</c>-&gt;<c>has_twinkle</c>. Shared by both a real firework rocket's
    /// own nested explosions list and a standalone firework_star item.
    /// </summary>
    private static CompoundTag ConvertFireworkExplosion(CompoundTag oldExplosion)
    {
        var newExplosion = new CompoundTag(null);
        int type = oldExplosion.Get<IntTag>("Type")?.Value ?? oldExplosion.Get<ByteTag>("Type")?.Value ?? 0;
        newExplosion["shape"] = new StringTag(null, type switch
        {
            1 => "large_ball",
            2 => "star",
            3 => "creeper",
            4 => "burst",
            _ => "small_ball",
        });
        if (oldExplosion.Get<NbtTag>("Colors") is { } colors) newExplosion["colors"] = colors;
        if (oldExplosion.Get<NbtTag>("FadeColors") is { } fadeColors) newExplosion["fade_colors"] = fadeColors;
        if (oldExplosion.Get<NbtTag>("Trail") is { } trail) newExplosion["has_trail"] = trail;
        if (oldExplosion.Get<NbtTag>("Flicker") is { } flicker) newExplosion["has_twinkle"] = flicker;
        return newExplosion;
    }

    /// <summary>
    /// Real vanilla behavior (crossbow's <c>ChargedProjectiles</c> -&gt;
    /// <c>minecraft:charged_projectiles</c>, confirmed via <c>fixItemStack</c>'s own
    /// <c>moveTagToComponent("ChargedProjectiles", "minecraft:charged_projectiles", ...)</c> call): each
    /// loaded arrow/firework is itself a real item stack needing the same componentization as anything
    /// else DFU would normally reach, so each element is run through
    /// <see cref="ComponentizeNestedItemStack"/> rather than just relocated as-is.
    /// </summary>
    private static void ComponentizeCrossbowChargedProjectiles(CompoundTag parent, CompoundTag tag, ListTag chargedProjectiles, string path, ConversionContext ctx)
    {
        var newProjectiles = new ListTag(null, NbtTagType.Compound);
        var i = 0;
        foreach (NbtTag projectile in chargedProjectiles)
        {
            if (projectile is CompoundTag projectileCompound) newProjectiles.Add(ComponentizeNestedItemStack(projectileCompound, $"{path}/tag/ChargedProjectiles[{i}]", ctx));
            else ctx.ReportUnknown($"{path}/tag/ChargedProjectiles[{i}]", projectile);
            i++;
        }

        var components = new CompoundTag(null) { ["minecraft:charged_projectiles"] = newProjectiles };
        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k is "ChargedProjectiles" or "Charged") continue; // Charged is a derived flag, real target recomputes it from the list itself
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }
        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.ChargedProjectiles (1.20.1 shape)", "components[\"minecraft:charged_projectiles\"] (1.21.1 shape)");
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

    private static readonly IReadOnlyDictionary<string, string> SchematicRotationIds = new Dictionary<string, string>
    {
        ["NONE"] = "none",
        ["CLOCKWISE_90"] = "clockwise_90",
        ["CLOCKWISE_180"] = "180",
        ["COUNTERCLOCKWISE_90"] = "counterclockwise_90",
    };

    private static readonly IReadOnlyDictionary<string, string> SchematicMirrorIds = new Dictionary<string, string>
    {
        ["NONE"] = "none",
        ["LEFT_RIGHT"] = "left_right",
        ["FRONT_BACK"] = "front_back",
    };

    /// <summary>
    /// Create's schematic item -- confirmed via bytecode disassembly of the real target jar
    /// (<c>SchematicItem</c>/<c>AllDataComponents</c>) that every field moved off "tag" onto Create's own
    /// registered components: <c>create:schematic_owner</c>/<c>_file</c> (bare strings, unchanged),
    /// <c>_deployed</c> (bare byte/bool, unchanged), <c>_anchor</c>/<c>_bounds</c> (both
    /// <c>Codec.INT_STREAM</c> -- a real <c>IntArrayTag[3]</c>, not the old compound-with-X/Y/Z shape for
    /// Anchor, and not just a plain ListTag for Bounds), and <c>_rotation</c>/<c>_mirror</c> (vanilla
    /// enums serialized via their real <c>StringRepresentable</c> ids, confirmed against the enums' own
    /// source -- NOT a simple lowercase of the old Java enum name: Rotation.CLOCKWISE_180's real id is
    /// bare <c>"180"</c>). Unrecognized Rotation/Mirror values (should not occur; both are closed
    /// vanilla enums) are reported Unknown rather than guessed at.
    /// </summary>
    private static void ComponentizeSchematic(CompoundTag parent, CompoundTag tag, string path, ConversionContext ctx)
    {
        var components = new CompoundTag(null);

        if (tag.Get<StringTag>("Owner") is { } owner) components["create:schematic_owner"] = new StringTag(null, owner.Value);
        if (tag.Get<StringTag>("File") is { } file) components["create:schematic_file"] = new StringTag(null, file.Value);
        if (tag.Get<ByteTag>("Deployed") is { } deployed) components["create:schematic_deployed"] = new ByteTag(null, deployed.Value);

        if (tag.Get<CompoundTag>("Anchor") is { } anchor &&
            anchor.Get<IntTag>("X") is { } ax && anchor.Get<IntTag>("Y") is { } ay && anchor.Get<IntTag>("Z") is { } az)
        {
            components["create:schematic_anchor"] = new IntArrayTag(null, [ax.Value, ay.Value, az.Value]);
        }

        if (tag.Get<ListTag>("Bounds") is { } bounds && bounds.Count == 3 &&
            bounds[0] is IntTag bx && bounds[1] is IntTag by && bounds[2] is IntTag bz)
        {
            components["create:schematic_bounds"] = new IntArrayTag(null, [bx.Value, by.Value, bz.Value]);
        }

        if (tag.Get<StringTag>("Rotation") is { } rotation)
        {
            if (SchematicRotationIds.TryGetValue(rotation.Value, out string? rotationId))
                components["create:schematic_rotation"] = new StringTag(null, rotationId);
            else
                ctx.ReportUnknown($"{path}/tag/Rotation", rotation);
        }

        if (tag.Get<StringTag>("Mirror") is { } mirror)
        {
            if (SchematicMirrorIds.TryGetValue(mirror.Value, out string? mirrorId))
                components["create:schematic_mirror"] = new StringTag(null, mirrorId);
            else
                ctx.ReportUnknown($"{path}/tag/Mirror", mirror);
        }

        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k is "Owner" or "File" or "Deployed" or "Anchor" or "Bounds" or "Rotation" or "Mirror") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.{Owner,File,Anchor,Bounds,Rotation,Mirror,Deployed} (1.20.1 shape)", "components[\"create:schematic_*\"] (1.21.1 shape)");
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
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover, "minecraft:filled_map"); continue; }
            // Real fixMapDecoration/fixItemStack: Decorations (a list) -> minecraft:map_decorations, a
            // MAP keyed by each decoration's own "id" string (not a list) -- confirmed real content (real
            // explorer-map treasure/village markers found in the world). Gated on non-empty, matching the
            // real fixer's own "if (!map.isEmpty())" check.
            if (k == "Decorations" && v is ListTag decorations)
            {
                CompoundTag mapDecorations = ConvertMapDecorations(decorations);
                if (mapDecorations.Count > 0) components["minecraft:map_decorations"] = mapDecorations;
                continue;
            }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.map (1.20.1 shape)", "components[\"minecraft:map_id\"] (1.21.1 shape)");
    }

    /// <summary>
    /// Real vanilla <c>fixMapDecoration</c>/<c>fixMapDecorationType</c>, confirmed via source: each
    /// decoration's own numeric <c>type</c> becomes a string enum id (a fixed 34-entry table, "player" as
    /// the default/fallback for anything unrecognized -- confirmed this matches vanilla's own default
    /// case, not a gap in this port), <c>rot</c> -&gt; <c>rotation</c>, <c>x</c>/<c>z</c> straight renamed.
    /// The decoration's own <c>id</c> string field (defaulting to "" if absent, matching the real fixer)
    /// becomes the MAP KEY rather than a field inside the value -- real <c>Collectors.toMap</c> keeps the
    /// first entry on a colliding key, matched here by only inserting when the key is not already present.
    /// </summary>
    private static CompoundTag ConvertMapDecorations(ListTag oldDecorations)
    {
        var result = new CompoundTag(null);
        foreach (NbtTag entry in oldDecorations)
        {
            if (entry is not CompoundTag decoration) continue;
            string id = decoration.Get<StringTag>("id")?.Value ?? "";
            if (result.ContainsKey(id)) continue;

            int type = decoration.Get<ByteTag>("type")?.Value ?? decoration.Get<IntTag>("type")?.Value ?? 0;
            double x = decoration.Get<DoubleTag>("x")?.Value ?? 0.0;
            double z = decoration.Get<DoubleTag>("z")?.Value ?? 0.0;
            float rotation = (float)(decoration.Get<DoubleTag>("rot")?.Value ?? 0.0);

            result[id] = new CompoundTag(null)
            {
                ["type"] = new StringTag(null, MapDecorationTypeNames.TryGetValue(type, out string? name) ? name : "player"),
                ["x"] = new DoubleTag(null, x),
                ["z"] = new DoubleTag(null, z),
                ["rotation"] = new FloatTag(null, rotation),
            };
        }
        return result;
    }

    private static readonly IReadOnlyDictionary<int, string> MapDecorationTypeNames = new Dictionary<int, string>
    {
        [1] = "frame", [2] = "red_marker", [3] = "blue_marker", [4] = "target_x", [5] = "target_point",
        [6] = "player_off_map", [7] = "player_off_limits", [8] = "mansion", [9] = "monument",
        [10] = "banner_white", [11] = "banner_orange", [12] = "banner_magenta", [13] = "banner_light_blue",
        [14] = "banner_yellow", [15] = "banner_lime", [16] = "banner_pink", [17] = "banner_gray",
        [18] = "banner_light_gray", [19] = "banner_cyan", [20] = "banner_purple", [21] = "banner_blue",
        [22] = "banner_brown", [23] = "banner_green", [24] = "banner_red", [25] = "banner_black",
        [26] = "red_x", [27] = "village_desert", [28] = "village_plains", [29] = "village_savanna",
        [30] = "village_snowy", [31] = "village_taiga", [32] = "jungle_temple", [33] = "swamp_hut",
    };

    /// <summary>
    /// Converts a legacy <c>Patterns: [{Pattern: String, Color: Int}]</c> list (a banner block entity's
    /// own shape, or an item's copy of it under <c>tag.BlockEntityTag</c>) into the real 1.21.1
    /// <c>minecraft:banner_patterns</c> component shape: a BARE list of <c>{pattern, color}</c>
    /// (<c>BannerPatternLayers</c>'s own codec is <c>Layer.CODEC.listOf()</c>, no wrapper key). Reuses
    /// <see cref="BannerSchemas"/>'s existing legacy pattern-code/color tables (built for the
    /// ceiling-banner block-entity case) rather than duplicating them.
    /// </summary>
    private static ListTag ConvertBannerPatternsList(ListTag oldPatterns, string path, ConversionContext ctx)
    {
        var newPatterns = new ListTag(null, NbtTagType.Compound);
        var i = 0;
        foreach (NbtTag layer in oldPatterns)
        {
            if (layer is CompoundTag layerCompound)
            {
                string oldPattern = layerCompound.Get<StringTag>("Pattern")?.Value ?? "";
                string newPattern = BannerSchemas.PatternIdMap.GetValueOrDefault(oldPattern, oldPattern);
                int color = layerCompound.Get<IntTag>("Color")?.Value ?? 0;
                newPatterns.Add(new CompoundTag(null)
                {
                    ["pattern"] = new StringTag(null, newPattern),
                    ["color"] = new StringTag(null, BannerSchemas.FixColor(color)),
                });
            }
            else
            {
                ctx.ReportUnknown($"{path}/Patterns[{i}]", layer);
            }
            i++;
        }
        return newPatterns;
    }

    /// <summary>
    /// Converts a legacy <c>Enchantments</c>/<c>StoredEnchantments</c>-shaped list
    /// (<c>[{id: String, lvl: Short}]</c>) into the real 1.21.1 <c>ItemEnchantments</c> shape's
    /// "levels" map (<c>{&lt;id&gt;: lvl}</c>) -- confirmed via <c>ItemEnchantments.CODEC</c>'s real
    /// source (<c>FULL_CODEC</c>: <c>{levels: {...}, show_in_tooltip: bool}</c>, the "levels" field
    /// mandatory, "show_in_tooltip" optional and defaulted to true so it's safely omitted). Shared by
    /// the item-component case (wrapped as <c>components["minecraft:enchantments"/"minecraft:
    /// stored_enchantments"] = {levels: ...}</c>) and a modded block entity's own top-level
    /// <c>Enchantments</c> field (confirmed via createenchantablemachinery's real target jar, which
    /// reads/writes <c>ItemEnchantments.CODEC</c> directly under the SAME key name "Enchantments",
    /// unrenamed -- see <see cref="ChunkSchema.DispatchBlockEntityEnchantments"/>). A genuinely empty
    /// compound element (<c>{}</c>) is skipped, not reported -- the same real-world edge case already
    /// found once for item Enchantments (20 occurrences in the full world, never in world_sample).
    /// </summary>
    private static CompoundTag ConvertEnchantmentsList(ListTag oldEnchantments, string path, ConversionContext ctx)
    {
        var levels = new CompoundTag(null);
        var i = 0;
        foreach (NbtTag ench in oldEnchantments)
        {
            if (ench is CompoundTag ec && ec.Get<StringTag>("id")?.Value is { } enchId && ec.Get<ShortTag>("lvl")?.Value is { } lvl)
                levels[enchId] = new IntTag(null, lvl);
            else if (ench is CompoundTag empty && empty.Count == 0)
            {
                // See the doc comment above -- carries zero enchantment data, silently omitted.
            }
            else
                ctx.ReportUnknown($"{path}[{i}]", ench);
            i++;
        }
        return levels;
    }

    /// <summary>
    /// The old <c>SkullOwner: {Id: IntArray[4], Name: String, Properties: {&lt;key&gt;: [{Value, Signature}, ...]}}</c>
    /// shape (vanilla's classic per-item GameProfile serialization) to the real 1.21.1
    /// <c>minecraft:profile</c> component, confirmed against the real mojmap <c>ResolvableProfile</c>
    /// record/codec: <c>{name: Optional&lt;String&gt;, id: Optional&lt;UUID&gt;, properties:
    /// List&lt;Property{name, value, signature}&gt;}</c>. <c>UUIDUtil.CODEC</c> is
    /// <c>Codec.INT_STREAM</c> -- the UUID representation is unchanged from the old <c>Id</c> field, no
    /// value transform needed, just a lowercase rename. Each old <c>Properties</c> key (almost always
    /// just "textures") fans out into one list element per entry under that key, carrying the key itself
    /// as the new element's own "name" field -- this is what makes the map-of-lists shape collapse into
    /// a flat list. Any other sibling field on the old SkullOwner compound (unconfirmed to occur in
    /// practice) is dropped rather than guessed at, since ResolvableProfile has no equivalent slot for it.
    /// </summary>
    /// <summary>
    /// Real vanilla <c>isValidPlayerName</c>: at most 16 chars, and every char must be in (32, 127) --
    /// i.e. no control characters and no non-ASCII. A name failing this check is dropped entirely by the
    /// real fixer (not substituted or preserved elsewhere), matching vanilla's own behavior for
    /// malformed/legacy skull-owner names.
    /// </summary>
    private static bool IsValidPlayerName(string name)
    {
        if (name.Length > 16) return false;
        foreach (char c in name)
        {
            if (c <= 32 || c >= 127) return false;
        }
        return true;
    }

    /// <summary>
    /// Real vanilla <c>fixProfile</c> also handles a bare-string SkullOwner (just the player name, no
    /// Id/Properties) -- confirmed real shape, distinct from the far more common compound form. Produces
    /// <c>{name}</c> if the string passes <see cref="IsValidPlayerName"/>, else an empty profile (vanilla
    /// itself discards an invalid name here, not something this project is choosing to drop).
    /// </summary>
    private static CompoundTag ConvertSkullOwnerToProfile(NbtTag skullOwnerTag)
    {
        if (skullOwnerTag is StringTag bareName)
        {
            return IsValidPlayerName(bareName.Value)
                ? new CompoundTag(null) { ["name"] = new StringTag(null, bareName.Value) }
                : new CompoundTag(null);
        }
        if (skullOwnerTag is not CompoundTag skullOwner) return new CompoundTag(null);

        var profile = new CompoundTag(null);
        if (skullOwner.Get<StringTag>("Name") is { } name && IsValidPlayerName(name.Value)) profile["name"] = new StringTag(null, name.Value);
        if (skullOwner.Get<IntArrayTag>("Id") is { } id) profile["id"] = new IntArrayTag(null, id.Value);

        if (skullOwner.Get<CompoundTag>("Properties") is { } oldProperties)
        {
            var properties = new ListTag(null, NbtTagType.Compound);
            foreach ((string propertyName, NbtTag propertyValues) in oldProperties)
            {
                if (propertyValues is not ListTag entries) continue;
                foreach (NbtTag entry in entries)
                {
                    if (entry is not CompoundTag entryCompound || entryCompound.Get<StringTag>("Value") is not { } entryValue) continue;
                    var property = new CompoundTag(null)
                    {
                        ["name"] = new StringTag(null, propertyName),
                        ["value"] = new StringTag(null, entryValue.Value),
                    };
                    if (entryCompound.Get<StringTag>("Signature") is { } signature) property["signature"] = new StringTag(null, signature.Value);
                    properties.Add(property);
                }
            }
            if (properties.Count > 0) profile["properties"] = properties;
        }

        return profile;
    }

    /// <summary>
    /// Registered on <see cref="ChunkSchema.BlockEntity"/>'s "Enchantments" key in place of the old
    /// <c>RecurseList(..., ItemSchemas.EnchantmentEntry)</c> (which left the field in legacy shape,
    /// trusting DFU): a modded machine block entity's own configured-enchantments field (confirmed real
    /// for createenchantablemachinery's enchantable drill/saw/mixer/press/plough/roller/millstone/
    /// harvester/fan/crusher/spout family, all sharing one delegate class -- see
    /// <see cref="ConvertEnchantmentsList"/>'s doc comment). Not an item at all, so this isn't a DFU gap
    /// in the usual sense -- mods essentially never ship their own DataFixers (CLAUDE.md §4), so a
    /// modded block entity's own legacy-shaped field was never going to be touched by anything but us.
    /// Confirmed real user report: "enchanted mechanical drills... lose their enchantments" both
    /// placed normally and captured inside a Create contraption (the latter for free, since
    /// <see cref="ContraptionSchema"/>'s captured-block Data already reuses this exact schema).
    /// Registered generically (any block entity, any mod) rather than gated to a specific id, matching
    /// how the field was already registered before -- a literal "Enchantments" key on a block entity
    /// has no other plausible meaning, and every real instance found across the whole world (0 unknown
    /// on multiple full-world runs) already had exactly the {id, lvl} shape this expects.
    /// </summary>
    public static void DispatchBlockEntityEnchantments(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not ListTag oldEnchantments)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        parent[key] = new CompoundTag(null) { ["levels"] = ConvertEnchantmentsList(oldEnchantments, path, ctx) };
        ctx.ReportSubstituted(path, "Enchantments[]{id,lvl} (1.20.1 shape)", "Enchantments{levels} (1.21.1 shape, ItemEnchantments.CODEC)");
    }

    /// <summary>
    /// Real vanilla <c>BannerEntityCustomNameToOverrideComponentFix</c>, confirmed via source: a
    /// <b>placed</b> <c>minecraft:banner</c> block entity's own <c>CustomName</c> gets the exact same
    /// ominous-banner treatment as the item case (see <see cref="VanillaGeneratedItemNamesByItemId"/>'s
    /// own doc comment for why this matters beyond cosmetics), but the target shape differs from the
    /// item case: a block entity has no natural "components" field, so this fixer introduces one
    /// specifically for this case, holding BOTH <c>minecraft:item_name</c> AND
    /// <c>minecraft:hide_additional_tooltip</c> (an empty map) -- the item-level fixer never adds the
    /// latter, confirmed by direct comparison of the two real fixers' source. <c>CustomName</c> is
    /// removed entirely (not left alongside), matching the real fixer's own <c>dynamic.remove
    /// ("CustomName")</c>. Every other block entity's CustomName (signs, and a non-ominous banner's own
    /// player-given name) is left completely unchanged, matching this key's previous PassThrough
    /// behavior -- gated on both the block entity's own id ("minecraft:banner") and the translation-key
    /// match, not just the id alone.
    /// </summary>
    public static void DispatchBlockEntityCustomName(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not StringTag customName)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        if (parent.Get<StringTag>("id")?.Value == "minecraft:banner" &&
            TryExtractTranslationKey(customName.Value) is { } translationKey &&
            translationKey == "block.minecraft.ominous_banner")
        {
            parent.Remove(key);
            if (parent.Get<CompoundTag>("components") is not { } components)
            {
                components = new CompoundTag(null);
                parent["components"] = components;
            }
            components["minecraft:item_name"] = new StringTag(null, customName.Value);
            components["minecraft:hide_additional_tooltip"] = new CompoundTag(null);
            ctx.ReportSubstituted(path, "CustomName (1.20.1 shape)", "components.{item_name,hide_additional_tooltip} (1.21.1 ominous banner shape)");
            return;
        }

        ctx.MarkHandled(); // ordinary CustomName (signs, a player-named non-ominous banner) -- unchanged
    }

    /// <summary>
    /// A patterned banner ITEM (<c>minecraft:&lt;color&gt;_banner</c>) sitting anywhere DFU's own
    /// <c>BannerPatternFormatFix</c> doesn't reach: that fixer is a <c>NamedEntityFix</c> keyed to
    /// <c>References.BLOCK_ENTITY, "minecraft:banner"</c>, so it only ever fires for a REAL block
    /// entity, never for an item's own <c>tag.BlockEntityTag</c> copy of the same shape -- confirmed via
    /// a real user report: a banner sitting in ordinary player inventory (not even a modded container or
    /// entity-embedded field) still had its patterns lost after conversion. Same
    /// gate-on-leftover/display-extraction shape as <see cref="ComponentizeMap"/>.
    /// </summary>
    private static void ComponentizeBanner(CompoundTag parent, CompoundTag tag, ListTag patterns, string path, ConversionContext ctx)
    {
        var components = new CompoundTag(null)
        {
            ["minecraft:banner_patterns"] = ConvertBannerPatternsList(patterns, $"{path}/tag/BlockEntityTag", ctx),
        };

        var leftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in tag)
        {
            if (k == "BlockEntityTag") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.BlockEntityTag.Patterns (1.20.1 shape)", "components[\"minecraft:banner_patterns\"] (1.21.1 shape)");
    }

    /// <summary>
    /// A shulker box ITEM's contents (<c>tag.BlockEntityTag.Items</c>, vanilla's own block-entity
    /// convention: each element already <c>{Slot, id, Count, tag}</c> -- the same plain item-stack
    /// shape <see cref="ComponentizeNestedItemStack"/> already handles) -> the real 1.21.1
    /// <c>minecraft:container</c> component: confirmed via <c>ItemContainerContents</c>'s own codec
    /// (<c>Slot.CODEC.sizeLimitedListOf(256).xmap(...)</c>, <c>Slot{slot: Int, item: ItemStack}</c>) --
    /// a bare, sparse list (no wrapper key, empty slots omitted), the exact shape already confirmed for
    /// Scout's own container usage since Scout reuses this same vanilla component directly.
    /// </summary>
    private static void ComponentizeShulkerBox(CompoundTag parent, CompoundTag tag, CompoundTag blockEntityTag, ListTag items, string path, ConversionContext ctx)
    {
        var slots = new ListTag(null, NbtTagType.Compound);
        var i = 0;
        foreach (NbtTag entry in items)
        {
            string entryPath = $"{path}/tag/BlockEntityTag/Items[{i}]";
            if (entry is CompoundTag entryCompound && entryCompound.Get<ByteTag>("Slot") is { } slot)
            {
                slots.Add(new CompoundTag(null)
                {
                    ["slot"] = new IntTag(null, slot.Value),
                    ["item"] = ComponentizeNestedItemStack(entryCompound, entryPath, ctx),
                });
            }
            else if (entry is CompoundTag { Count: 0 })
            {
                // A genuinely empty compound placeholder, not an omitted-slot convention -- confirmed
                // real via a live "minecraft:chest" item worn as a cosmetic hat (a rank/plugin-driven
                // wearable-block feature, marked by a sibling "TsSaRemove" flag): its synthetic
                // BlockEntityTag.Items list held 4 literal {} entries with no Slot/id/Count at all,
                // representing nothing real to preserve (not actual chest inventory content). Nothing
                // to place in the sparse minecraft:container component and nothing lost by skipping it.
                ctx.MarkHandled();
            }
            else if (entry is CompoundTag denseEntryCompound)
            {
                // A real item (has id/Count, sometimes tag) but no Slot field at all -- confirmed real
                // via the same "minecraft:chest" cosmetic-hat item above, this time actually holding
                // equipped armor pieces (golden_boots/leather_leggings/golden_chestplate/player_head).
                // This plugin's synthetic BlockEntityTag.Items list never uses Slot, empty or occupied
                // alike -- it's a dense, position-addressed list (same convention as Inmis's own dense
                // backpack list elsewhere in this file), so the loop index IS the slot.
                slots.Add(new CompoundTag(null)
                {
                    ["slot"] = new IntTag(null, i),
                    ["item"] = ComponentizeNestedItemStack(denseEntryCompound, entryPath, ctx),
                });
            }
            else
            {
                ctx.ReportUnknown(entryPath, entry);
            }
            i++;
        }

        var components = new CompoundTag(null) { ["minecraft:container"] = slots };

        // A shulker box's own BlockEntityTag can carry more than just id/Items (e.g. CustomName,
        // LootTable) -- no confirmed 1.21.1 mapping for those yet, so sweep them into custom_data
        // (nested under their own BlockEntityTag key, to stay distinguishable) rather than drop them.
        var blockEntityLeftover = new CompoundTag(null);
        foreach ((string k, NbtTag v) in blockEntityTag)
        {
            if (k is "id" or "Items") continue;
            blockEntityLeftover[k] = v;
        }

        var leftover = new CompoundTag(null);
        if (blockEntityLeftover.Count > 0) leftover["BlockEntityTag"] = blockEntityLeftover;
        foreach ((string k, NbtTag v) in tag)
        {
            if (k == "BlockEntityTag") continue;
            if (k == "display" && v is CompoundTag display) { ExtractDisplayComponents(display, components, leftover); continue; }
            leftover[k] = v;
        }

        if (leftover.Count > 0) components["minecraft:custom_data"] = leftover;

        parent.Remove("tag");
        parent["components"] = components;
        ctx.ReportSubstituted(path, "tag.BlockEntityTag.Items (1.20.1 shape)", "components[\"minecraft:container\"] (1.21.1 shape)");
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
    /// <summary>
    /// Real vanilla-generated translated names that get an item's <c>minecraft:custom_name</c> upgraded
    /// to <c>minecraft:item_name</c> instead (confirmed via <c>ItemStackCustomNameToOverrideComponentFix</c>):
    /// an "ominous banner" (a real, functional item -- captured from a raid captain or generated at a
    /// Trial Chamber ominous vault -- not just a player-renamed white banner) on
    /// <c>minecraft:white_banner</c>, and 11 cartographer-trade "explorer map" names on
    /// <c>minecraft:filled_map</c>. <c>item_name</c> re-translates dynamically (correct for a
    /// game-generated name whose text should follow the player's language setting); plain
    /// <c>custom_name</c> is static text (correct for a player's own anvil rename) -- landing an item
    /// generated by the game itself in the wrong one of these two states is exactly the "half-consistent
    /// state" this whole DFU-bypass investigation exists to avoid, not merely a cosmetic wording choice.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, ISet<string>> VanillaGeneratedItemNamesByItemId = new Dictionary<string, ISet<string>>
    {
        ["minecraft:white_banner"] = new HashSet<string> { "block.minecraft.ominous_banner" },
        ["minecraft:filled_map"] = new HashSet<string>
        {
            "filled_map.buried_treasure", "filled_map.explorer_jungle", "filled_map.explorer_swamp",
            "filled_map.mansion", "filled_map.monument", "filled_map.trial_chambers",
            "filled_map.village_desert", "filled_map.village_plains", "filled_map.village_savanna",
            "filled_map.village_snowy", "filled_map.village_taiga",
        },
    };

    /// <summary>
    /// Matches the real <c>ComponentDataFixUtils.extractTranslationString</c>: the stored JSON text
    /// component must parse as a JSON object carrying a string "translate" field (other sibling fields,
    /// e.g. formatting, are tolerated and ignored) -- not a bare string match, to avoid a false positive
    /// on a player's own custom name that happens to contain similar text.
    /// </summary>
    private static string? TryExtractTranslationKey(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("translate", out JsonElement translate) &&
                translate.ValueKind == JsonValueKind.String)
            {
                return translate.GetString();
            }
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>
    /// Matches the real <c>ComponentDataFixUtils.createTranslatableComponent</c>: a bare translation-key
    /// string becomes a serialized JSON text component <c>{"translate": "&lt;key&gt;"}</c> -- the same
    /// on-disk shape every other component-stored text (custom_name, item_name, lore entries) already
    /// uses in this codebase (a raw JSON string, not a parsed/typed representation).
    /// </summary>
    private static string SerializeTranslatableComponent(string translationKey)
    {
        var obj = new JsonObject { ["translate"] = translationKey };
        return obj.ToJsonString();
    }

    private static void ExtractDisplayComponents(CompoundTag display, CompoundTag components, CompoundTag leftover, string? itemId = null)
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
                {
                    string componentKey = "minecraft:custom_name";
                    if (itemId is not null &&
                        VanillaGeneratedItemNamesByItemId.TryGetValue(itemId, out ISet<string>? knownNames) &&
                        TryExtractTranslationKey(name.Value) is { } translationKey &&
                        knownNames.Contains(translationKey))
                    {
                        componentKey = "minecraft:item_name";
                    }
                    components[componentKey] = new StringTag(null, name.Value);
                    break;
                }
                case "Lore" when v is ListTag lore:
                    components["minecraft:lore"] = lore;
                    break;
                // Real fixDisplay: LocName (a bare translation-key string) becomes a translatable text
                // component moved to minecraft:item_name -- distinct from the ominous-banner/explorer-map
                // case above, which upgrades an existing serialized-JSON "Name" only for known translation
                // keys. LocName was always a translation key by design (that's the field's whole purpose),
                // so this unconditionally serializes {"translate": <value>} rather than checking against
                // VanillaGeneratedItemNamesByItemId.
                case "LocName" when v is StringTag locName:
                    components["minecraft:item_name"] = new StringTag(null, SerializeTranslatableComponent(locName.Value));
                    break;
                // Real fixDisplay: filled_map's own display.MapColor is a bare move to minecraft:map_color,
                // unconditional on item id match (gated by the caller passing itemId == "minecraft:filled_map").
                case "MapColor" when itemId == "minecraft:filled_map":
                    components["minecraft:map_color"] = v;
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
    /// <summary>
    /// Old raw tag: <c>{LodestonePos: {X,Y,Z}, LodestoneDimension: String, LodestoneTracked: Boolean}</c>
    /// (all optional). Real 1.21.1 <c>minecraft:lodestone_tracker</c> shape, confirmed via the real
    /// <c>LodestoneTracker</c> record/codec: <c>{target: Optional&lt;GlobalPos&gt;, tracked: Boolean
    /// (default true)}</c>, where <c>GlobalPos</c> is <c>{dimension: String, pos: BlockPos}</c> and
    /// <c>BlockPos.CODEC</c> is <c>Codec.INT_STREAM</c> -- a real <c>IntArrayTag[3]</c>, not the old
    /// compound-with-X/Y/Z shape (confirmed this reshape happens via a real DFU fixer,
    /// <c>BlockPosFormatAndRenamesFix</c>'s compass-specific <c>LodestonePos</c> handling, same
    /// <c>{X,Y,Z}</c>-&gt;<c>IntArray[3]</c> transform already confirmed for Anchor/Leash). <c>target</c>
    /// is only written when both Pos and Dimension are present; <c>tracked</c> is only written when
    /// explicitly false, matching the codec's own default-true optional field.
    /// </summary>
    private static CompoundTag ConvertLodestoneTracker(CompoundTag tag)
    {
        var lodestoneTracker = new CompoundTag(null);

        if (tag.Get<CompoundTag>("LodestonePos") is { } pos &&
            pos.Get<IntTag>("X") is { } x && pos.Get<IntTag>("Y") is { } y && pos.Get<IntTag>("Z") is { } z &&
            tag.Get<StringTag>("LodestoneDimension") is { } dimension)
        {
            lodestoneTracker["target"] = new CompoundTag(null)
            {
                ["dimension"] = new StringTag(null, dimension.Value),
                ["pos"] = new IntArrayTag(null, [x.Value, y.Value, z.Value]),
            };
        }

        if (tag.Get<ByteTag>("LodestoneTracked") is { Value: 0 })
            lodestoneTracker["tracked"] = new ByteTag(null, 0);

        return lodestoneTracker;
    }

    /// <summary>
    /// Real vanilla <c>ItemStackComponentizationFix.fixAttributeModifier</c>, confirmed via source:
    /// defaults are set first (<c>name: ""</c>, <c>amount: 0.0</c>, <c>operation: "add_value"</c>), then
    /// each old field overrides its default if present -- matching the real fixer's own
    /// default-then-<c>copyField</c> pattern rather than assuming every old field is always present.
    /// <c>UUID</c>/<c>Slot</c> are copied verbatim (whatever NBT type they already have -- the real
    /// fixer never reshapes them, just relocates), <c>AttributeName</c>-&gt;<c>type</c> is a straight
    /// string rename, and <c>Operation</c> (Int 0/1/2) maps to the real
    /// <c>add_value</c>/<c>add_multiplied_base</c>/<c>add_multiplied_total</c> string enum.
    /// </summary>
    private static CompoundTag ConvertAttributeModifier(CompoundTag old)
    {
        var newModifier = new CompoundTag(null)
        {
            ["name"] = new StringTag(null, ""),
            ["amount"] = new DoubleTag(null, 0.0),
            ["operation"] = new StringTag(null, "add_value"),
        };
        if (old.Get<StringTag>("AttributeName") is { } attributeName) newModifier["type"] = new StringTag(null, attributeName.Value);
        if (old.Get<NbtTag>("Slot") is { } slot) newModifier["slot"] = slot;
        if (old.Get<NbtTag>("UUID") is { } uuid) newModifier["uuid"] = uuid;
        if (old.Get<NbtTag>("Name") is { } name) newModifier["name"] = name;
        if (old.Get<NbtTag>("Amount") is { } amount) newModifier["amount"] = amount;
        if (old.Get<IntTag>("Operation") is { } operation)
        {
            newModifier["operation"] = new StringTag(null, operation.Value switch
            {
                1 => "add_multiplied_base",
                2 => "add_multiplied_total",
                _ => "add_value",
            });
        }
        return newModifier;
    }

    private static ListTag ConvertAttributeModifiersList(ListTag oldModifiers)
    {
        var newModifiers = new ListTag(null, NbtTagType.Compound);
        foreach (NbtTag modifier in oldModifiers)
        {
            if (modifier is CompoundTag old) newModifiers.Add(ConvertAttributeModifier(old));
        }
        return newModifiers;
    }

    /// <summary>
    /// Real vanilla <c>fixBlockStatePredicate</c>, confirmed via source: parses a legacy block-predicate
    /// string of the form <c>"modid:block[prop1=val1,prop2=val2]{nbt...}"</c> (the <c>[...]</c> property
    /// list and the <c>{...}</c> nbt suffix are both optional) into
    /// <c>{blocks: "modid:block", state?: {prop: "val", ...}, nbt?: "{nbt...}"}</c>. Char-code-exact port
    /// of the real algorithm (indices of the first <c>[</c>/<c>{</c>/<c>]</c>/<c>}</c>, not a regex) so
    /// edge cases (e.g. a block id with no properties and no nbt) behave identically.
    /// </summary>
    private static CompoundTag ParseBlockStatePredicate(string predicate)
    {
        int openBracket = predicate.IndexOf('[');
        int openBrace = predicate.IndexOf('{');
        int end = predicate.Length;
        if (openBracket != -1) end = openBracket;
        if (openBrace != -1) end = Math.Min(end, openBrace);

        var result = new CompoundTag(null) { ["blocks"] = new StringTag(null, predicate[..end].Trim()) };

        int closeBracket = predicate.IndexOf(']');
        if (openBracket != -1 && closeBracket != -1)
        {
            var state = new CompoundTag(null);
            foreach (string prop in predicate[(openBracket + 1)..closeBracket].Split(','))
            {
                int eq = prop.IndexOf('=');
                if (eq != -1) state[prop[..eq].Trim()] = new StringTag(null, prop[(eq + 1)..].Trim());
            }
            result["state"] = state;
        }

        int closeBrace = predicate.IndexOf('}');
        if (openBrace != -1 && closeBrace != -1)
        {
            result["nbt"] = new StringTag(null, predicate[openBrace..(closeBrace + 1)]);
        }

        return result;
    }

    /// <summary>
    /// Real vanilla <c>fixBlockStatePredicates</c>: CanDestroy/CanPlaceOn (each a list of legacy
    /// predicate strings) become <c>{predicates: [...], show_in_tooltip?: false}</c> --
    /// <c>minecraft:can_break</c>/<c>minecraft:can_place_on</c> respectively. A non-string list element
    /// (shouldn't occur in practice, but the real fixer tolerates it via <c>DataFixUtils.orElse</c>) is
    /// passed through as-is rather than dropped.
    /// </summary>
    private static CompoundTag ConvertBlockStatePredicates(ListTag oldPredicates, bool hideInTooltip)
    {
        var predicates = new ListTag(null, NbtTagType.Compound);
        foreach (NbtTag entry in oldPredicates)
        {
            predicates.Add(entry is StringTag s ? ParseBlockStatePredicate(s.Value) : entry);
        }
        var result = new CompoundTag(null) { ["predicates"] = predicates };
        if (hideInTooltip) result["show_in_tooltip"] = new ByteTag(null, 0);
        return result;
    }

    /// <summary>
    /// Real vanilla <c>fixWritableBook</c>/<c>fixWrittenBook</c>/<c>fixBookPages</c>, confirmed via
    /// source. Both book types share "pages" (a list of raw JSON text strings), reshaped into a list of
    /// <c>{raw, filtered}</c> compounds -- "filtered" only present when a matching <c>filtered_pages</c>
    /// entry (a map keyed by string page index) exists for that index. <c>minecraft:writable_book</c>
    /// gets just <c>{pages: [...]}</c> under <c>minecraft:writable_book_content</c>;
    /// <c>minecraft:written_book</c> additionally gets <c>title</c> (itself <c>{raw, filtered}</c>
    /// shaped from title/filtered_title), <c>author</c>, <c>resolved</c>, <c>generation</c> under
    /// <c>minecraft:written_book_content</c>. Dispatches on the item's own id (passed in, since
    /// <see cref="ConvertTagFieldsToComponents"/> is a generic per-key switch with no id of its own).
    /// Confirmed real, substantial content: a real hand-written book with 13 real pages, an author, and
    /// a title, previously left entirely in 1.20.1 shape.
    /// </summary>
    private static void ConvertBookContent(CompoundTag tag, CompoundTag components, string? itemId)
    {
        if (tag.Get<ListTag>("pages") is not { } oldPages) return;

        var filteredPagesMap = new Dictionary<int, string>();
        if (tag.Get<CompoundTag>("filtered_pages") is { } filteredPages)
        {
            foreach ((string indexKey, NbtTag filteredValue) in filteredPages)
            {
                if (int.TryParse(indexKey, out int index) && filteredValue is StringTag filteredText)
                    filteredPagesMap[index] = filteredText.Value;
            }
        }

        var newPages = new ListTag(null, NbtTagType.Compound);
        int i = 0;
        foreach (NbtTag page in oldPages)
        {
            if (page is StringTag pageText)
            {
                var pageEntry = new CompoundTag(null) { ["raw"] = new StringTag(null, pageText.Value) };
                if (filteredPagesMap.TryGetValue(i, out string? filtered)) pageEntry["filtered"] = new StringTag(null, filtered);
                newPages.Add(pageEntry);
            }
            i++;
        }

        if (itemId == "minecraft:written_book")
        {
            var writtenBookContent = new CompoundTag(null);
            var titleEntry = new CompoundTag(null) { ["raw"] = new StringTag(null, tag.Get<StringTag>("title")?.Value ?? "") };
            if (tag.Get<StringTag>("filtered_title") is { } filteredTitle) titleEntry["filtered"] = new StringTag(null, filteredTitle.Value);
            writtenBookContent["title"] = titleEntry;
            if (tag.Get<StringTag>("author") is { } author) writtenBookContent["author"] = new StringTag(null, author.Value);
            if (tag.Get<NbtTag>("resolved") is { } resolved) writtenBookContent["resolved"] = resolved;
            if (tag.Get<NbtTag>("generation") is { } generation) writtenBookContent["generation"] = generation;
            writtenBookContent["pages"] = newPages;
            components["minecraft:written_book_content"] = writtenBookContent;
        }
        else
        {
            components["minecraft:writable_book_content"] = new CompoundTag(null) { ["pages"] = newPages };
        }
    }

    private static void ConvertTagFieldsToComponents(CompoundTag tag, CompoundTag result, string path, ConversionContext ctx)
    {
        var components = new CompoundTag(null);
        var leftover = new CompoundTag(null);

        // Real fixItemStack: "int i = p_332167_.removeTag("HideFlags").asInt(0);" -- a single bitmask
        // consumed by several unrelated fields below (each bit controls that field's own
        // show_in_tooltip, PLUS bit 32 independently also adds a standalone hide_additional_tooltip
        // component). Read once here as a pre-pass, same pattern as the Lodestone/Potion pre-passes
        // above, since -- unlike those -- this one doesn't produce its own component at all, only
        // modifies several others'.
        int hideFlags = tag.Get<IntTag>("HideFlags")?.Value ?? 0;
        if ((hideFlags & 32) != 0) components["minecraft:hide_additional_tooltip"] = new CompoundTag(null);

        // A lodestone compass -- confirmed via the real DFU source (ItemStackComponentizationFix.
        // fixLodestoneTracker + BlockPosFormatAndRenamesFix's compass-specific LodestonePos reshape):
        // three sibling top-level tag fields (LodestonePos, LodestoneDimension, LodestoneTracked) fold
        // into one minecraft:lodestone_tracker component. Handled as a pre-pass, not a per-key switch
        // case, since it needs to read multiple sibling keys together -- the switch below just skips
        // these three keys afterward so they don't fall through to the generic leftover sweep.
        if (tag.ContainsKey("LodestonePos") || tag.ContainsKey("LodestoneDimension"))
        {
            components["minecraft:lodestone_tracker"] = ConvertLodestoneTracker(tag);
        }

        // Real vanilla ItemStackComponentizationFix.fixPotionContents, confirmed via source: NOT just
        // "Potion" alone -- CustomPotionColor and custom_potion_effects (a sibling field, confirmed
        // already-lowercased by the time this fixer runs in the real chain) fold into the SAME
        // minecraft:potion_contents compound. Previously only "Potion" was handled here, silently
        // sweeping a real custom-colored or extra-effects potion's color/effects into custom_data
        // instead. custom_potion_effects/CustomPotionEffects (either casing tolerated defensively,
        // since which one is present by the time OUR Phase 1 pass runs was never independently
        // confirmed) is kept in its own existing 1.20.1-ish shape rather than fully re-componentized
        // into a proper MobEffectInstance list -- confirmed vanishingly rare in this world (CLAUDE.md's
        // own earlier full-world scan found exactly 1 occurrence of CustomPotionEffects total), so
        // preserving it losslessly alongside the rest, without perfectly modernizing its own inner
        // shape, is a reasonable proportionate stopping point.
        if (tag.ContainsKey("Potion") || tag.ContainsKey("CustomPotionColor") || tag.ContainsKey("custom_potion_effects") || tag.ContainsKey("CustomPotionEffects"))
        {
            var potionContents = new CompoundTag(null);
            if (tag.Get<StringTag>("Potion") is { } potionId && potionId.Value != "minecraft:empty") potionContents["potion"] = new StringTag(null, potionId.Value);
            if (tag.Get<NbtTag>("CustomPotionColor") is { } customColor) potionContents["custom_color"] = customColor;
            if (tag.Get<NbtTag>("custom_potion_effects") is { } customEffectsLower) potionContents["custom_effects"] = customEffectsLower;
            else if (tag.Get<NbtTag>("CustomPotionEffects") is { } customEffectsUpper) potionContents["custom_effects"] = customEffectsUpper;
            if (potionContents.Count > 0) components["minecraft:potion_contents"] = potionContents;
        }

        foreach ((string key, NbtTag value) in tag)
        {
            switch (key)
            {
                case "LodestonePos" or "LodestoneDimension" or "LodestoneTracked" when components.ContainsKey("minecraft:lodestone_tracker"):
                case "Potion" or "CustomPotionColor" or "custom_potion_effects" or "CustomPotionEffects" when components.ContainsKey("minecraft:potion_contents"):
                case "HideFlags": // consumed into the hideFlags pre-pass above, not stored anywhere itself
                    break; // already folded into the component above
                case "Damage" when value is IntTag damage:
                    components["minecraft:damage"] = new IntTag(null, damage.Value);
                    break;
                case "RepairCost" when value is IntTag repairCost:
                    components["minecraft:repair_cost"] = new IntTag(null, repairCost.Value);
                    break;
                case "CustomModelData" when value is IntTag customModelData:
                    components["minecraft:custom_model_data"] = new IntTag(null, customModelData.Value);
                    break;
                case "Unbreakable":
                {
                    var unbreakable = new CompoundTag(null);
                    if ((hideFlags & 4) != 0) unbreakable["show_in_tooltip"] = new ByteTag(null, 0);
                    components["minecraft:unbreakable"] = unbreakable;
                    break;
                }
                case "EntityTag" when value is CompoundTag entityTag:
                    // Real fixItemStack: a bare move, no reshaping (moveTagToComponent("EntityTag",
                    // "minecraft:entity_data")) -- the entity data inside keeps its own 1.20.1 shape,
                    // same as everything else this project hasn't built a full EntitySchema pass for
                    // yet when reached through this specific path.
                    components["minecraft:entity_data"] = entityTag;
                    break;
                case "Trim" when value is CompoundTag trim:
                    // Real fixItemStack: a bare move (removeTag("Trim")...setComponent("minecraft:trim",
                    // ...)), no reshaping of the material/pattern ids inside -- those still need the
                    // same target-existence check as everywhere else in this project (CLAUDE.md §6.3.4),
                    // unbuilt regardless of which path an item reaches this field through. Real fixItemStack
                    // adds show_in_tooltip:false when HideFlags bit 128 is set.
                    if ((hideFlags & 128) != 0) trim["show_in_tooltip"] = new ByteTag(null, 0);
                    components["minecraft:trim"] = trim;
                    break;
                case "AttributeModifiers" when value is ListTag attributeModifiers:
                {
                    var attributeModifiersComponent = new CompoundTag(null) { ["modifiers"] = ConvertAttributeModifiersList(attributeModifiers) };
                    if ((hideFlags & 2) != 0) attributeModifiersComponent["show_in_tooltip"] = new ByteTag(null, 0);
                    components["minecraft:attribute_modifiers"] = attributeModifiersComponent;
                    break;
                }
                // Real fixAdventureModeChecks/fixBlockStatePredicates/fixBlockStatePredicate: each of
                // CanDestroy/CanPlaceOn is a list of legacy block-predicate strings
                // ("modid:block[prop=val]{nbt}", any part optional) converted to
                // {predicates: [{blocks, state?, nbt?}, ...], show_in_tooltip?} -- HideFlags bit 8 for
                // CanDestroy, bit 16 for CanPlaceOn.
                case "CanDestroy" when value is ListTag canDestroy:
                    components["minecraft:can_break"] = ConvertBlockStatePredicates(canDestroy, (hideFlags & 8) != 0);
                    break;
                case "CanPlaceOn" when value is ListTag canPlaceOn:
                    components["minecraft:can_place_on"] = ConvertBlockStatePredicates(canPlaceOn, (hideFlags & 16) != 0);
                    break;
                case "pages" when value is ListTag:
                    // writable_book vs. written_book both key off this same field name but produce
                    // different component shapes -- see ConvertBookContent's own doc comment.
                    ConvertBookContent(tag, components, result.Get<StringTag>("id")?.Value);
                    break;
                case "author" or "title" or "resolved" or "filtered_title" or "filtered_pages" when tag.ContainsKey("pages"):
                    break; // consumed by ConvertBookContent above, alongside "pages" itself
                case "Enchantments" or "StoredEnchantments" when value is ListTag enchantments:
                {
                    // Same {levels: {<id>: lvl}} shape for both (ItemEnchantmentsComponent, confirmed
                    // via javap), just two different component ids (tools vs. enchanted books).
                    // HideFlags bit 1 gates Enchantments' own show_in_tooltip; bit 32 gates
                    // StoredEnchantments' (the same bit that also independently adds a standalone
                    // hide_additional_tooltip component above -- real fixItemStack applies both).
                    string componentName = key == "Enchantments" ? "minecraft:enchantments" : "minecraft:stored_enchantments";
                    int hideBit = key == "Enchantments" ? 1 : 32;
                    var enchantmentsComponent = new CompoundTag(null) { ["levels"] = ConvertEnchantmentsList(enchantments, $"{path}/tag/{key}", ctx) };
                    if ((hideFlags & hideBit) != 0) enchantmentsComponent["show_in_tooltip"] = new ByteTag(null, 0);
                    components[componentName] = enchantmentsComponent;
                    break;
                }
                case "display" when value is CompoundTag display:
                    // result already has "id" set by every caller of this function before "tag" is
                    // processed -- passed through so ExtractDisplayComponents can catch the ominous
                    // banner / explorer map cases (see VanillaGeneratedItemNamesByItemId's own doc
                    // comment) for whichever item reaches this generic path, not just the ones with
                    // their own dedicated Componentize* function.
                    ExtractDisplayComponents(display, components, leftover, result.Get<StringTag>("id")?.Value);
                    break;
                // Real 1.21.1 shape confirmed against the mojmap ResolvableProfile record/codec:
                // {name: Optional<String>, id: Optional<UUID>, properties: List<Property>}. UUIDUtil.CODEC
                // is Codec.INT_STREAM -- the UUID representation is unchanged from the old IntArray[4]
                // Id field, no value transform needed. The old Properties compound is keyed by property
                // name (almost always just "textures") mapping to a list of {Value, Signature} entries --
                // ExtraCodecs.PROPERTY_MAP's list alternative is {name, value, signature}, so each old
                // Properties.<key>[] entry becomes one {name: <key>, value, signature} list element.
                case "SkullOwner" when value is CompoundTag or StringTag:
                    // Real fixProfile also accepts a bare-string SkullOwner (just the player name, no
                    // Id/Properties) -- see ConvertSkullOwnerToProfile's own doc comment.
                    components["minecraft:profile"] = ConvertSkullOwnerToProfile(value);
                    break;
                // Not gated on blockEntityTag.id == "minecraft:banner" -- see the matching comment in
                // TryComponentizeSpecialCase; a real jacaranda boat's MoreBannerFeatures "Banner" entity
                // field had BlockEntityTag: {Patterns: [...]} with no id field at all.
                case "BlockEntityTag" when value is CompoundTag blockEntityTag &&
                                            blockEntityTag.Get<ListTag>("Patterns") is { } patterns:
                    components["minecraft:banner_patterns"] = ConvertBannerPatternsList(patterns, $"{path}/tag/BlockEntityTag", ctx);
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
