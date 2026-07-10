using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// entities/*.mca root and per-entity shape. A confirmed architectural gap until now: entities/ was
/// entirely unvalidated and copied through byte-for-byte (CLAUDE.md §6.5's WorldConverter remarks).
/// Built to investigate two real user reports at once -- Sniffer+ chest contents living directly on
/// a <c>minecraft:sniffer</c> entity's own "Items" list (confirmed via world_sample: Chested=1,
/// Items holding real snifferplus:stripped_stone_pine_log stacks), and AstikorCarts Redux cart
/// entities (confirmed: the source world actually used **niftycarts**, not astikorcartsredux --
/// same mod lineage, different fork/rename between Fabric and the NeoForge port the user is using as
/// the designated substitute, per CLAUDE.md §4a).
/// </summary>
public static class EntitySchema
{
    public static readonly CompoundSchema Root = new("EntityFileRoot");
    public static readonly CompoundSchema Entity = new("Entity");

    /// <summary>Villager/wanderer "VillagerData": biome-flavor type + profession, both data-driven
    /// registries (moddable since 1.14), plus a plain trade level.</summary>
    public static readonly CompoundSchema VillagerData = new("VillagerData");

    /// <summary>The top-level "Offers" field on a merchant entity: <c>{ Inventory, Recipes }</c>,
    /// where "Recipes" is itself a wrapper compound (see <see cref="MerchantOfferList"/>) rather than
    /// the trade list directly. Confirmed against a real easy_npc:humanoid trader
    /// (world/entities/r.0.1.mca, chunk (28,9)).</summary>
    public static readonly CompoundSchema Offers = new("VillagerOffers");

    /// <summary>Wrapper holding the actual trade list under its own "Recipes" key -- i.e. the trade
    /// list is nested two levels below the entity ("Offers" -> "Recipes" -> "Recipes").</summary>
    public static readonly CompoundSchema MerchantOfferList = new("MerchantOfferList");

    /// <summary>One trade: buy/buyB/sell item stacks plus vanilla MerchantOffer bookkeeping fields.</summary>
    public static readonly CompoundSchema TradeOffer = new("TradeOffer");

    /// <summary>
    /// Same shape as <see cref="ItemSchemas.ItemStack"/>, but for item stacks embedded directly in
    /// entity NBT (Items/ArmorItems/HandItems/Inventory/Item on <see cref="Entity"/>, and villager
    /// trade offers). Confirmed via a real server test: DFU does not reliably convert <c>Count</c>
    /// (Byte, 1.20.1 shape) to <c>count</c> (Int, 1.21.1 shape) for these entity-embedded paths --
    /// Sniffer+ chest contents and AstikorCarts cargo both came back with every stack's count reset
    /// to 1 on a live server, while the SAME rename evidently works fine for item stacks elsewhere
    /// (region/block-entity containers, playerdata inventories), which the user has not reported this
    /// problem for. So Phase 1 proactively performs just this one rename itself here, rather than
    /// leaving it to DFU as usual. Confirmed real target shape directly (world_neoforge_sample, a
    /// real astikorcartsredux:supply_cart's Items list): <c>{ count: Int, Slot: Byte, id: String }</c>
    /// -- lowercase "count", nothing else renamed.
    /// </summary>
    public static readonly CompoundSchema EntityItemStack = new("EntityItemStack");

    static EntitySchema()
    {
        Root
            .PassThrough("DataVersion", "Position", "Railways_DataVersion")
            .RecurseList("Entities", Entity);

        VillagerData
            .Defer("type", "villager biome-flavor type is a data-driven registry id (moddable since 1.14)")
            .Defer("profession", "villager profession is a data-driven registry id (moddable since 1.14)")
            .PassThrough("level");

        TradeOffer
            .Recurse("buy", EntityItemStack)
            .Recurse("buyB", EntityItemStack)
            .Recurse("sell", EntityItemStack)
            .PassThrough("uses", "maxUses", "xp", "priceMultiplier", "rewardExp", "demand", "specialPrice", "ignoreDiscounts");

        EntityItemStack
            .Transform("Count", RenameCountToLowercaseInt)
            .PassThrough("Slot")
            .Substitute("id", Substitutions.BlockAndItemIds, "item ID needs target-existence check (§6.3, §4a)")
            .Recurse("tag", ItemSchemas.ItemTag)
            .Recurse("Stack", EntityItemStack)
            .Recurse("Item", EntityItemStack)
            .PassThrough("InDirection", "Angle", "Offset", "PrevPos", "PrevOffset", "InSegment", "Pos", "Locked");

        MerchantOfferList
            .RecurseList("Recipes", TradeOffer);

        Offers
            .Defer("Inventory", "merchant offer-generation inventory; observed empty in every sample so far, shape not confirmed with real content")
            // Vanilla villagers/wandering traders store "Recipes" as the trade list directly; easy_npc
            // wraps it one level deeper as { Recipes: [...] } (see MerchantOfferList) -- same
            // "same key, different shape" pattern as ItemSchemas' Items/Stack findings.
            .RecurseListOrCompound("Recipes", TradeOffer, MerchantOfferList);

        Entity
            .Substitute("id", Substitutions.EntityIds, "entity ID needs target-existence check (§6.3)")
            .PassThrough(
                // position/motion/physics -- no content IDs
                "Pos", "Motion", "Rotation", "AABB", "FallDistance", "OnGround", "Invulnerable",
                "PortalCooldown", "UUID", "Air", "Fire", "PersistenceRequired", "FallFlying",
                // mob base stats/behavior flags
                "Health", "DeathTime", "HurtTime", "HurtByTimestamp", "LeftHanded",
                "AbsorptionAmount", "CanPickUpLoot", "Age", "ForcedAge", "InLove",
                "HandDropChances", "ArmorDropChances",
                // Cardinal Components / porting_lib side-data, same fields seen on player data
                "cpaCooldown", "cpadidTP", "puzzleslib:spawn_type",
                // sniffer-specific behavior flag (the inventory itself is "Items", handled below)
                "Chested",
                "FireType",
                // villager/trader numeric/timing bookkeeping -- no content IDs
                "RestocksToday", "Xp", "FoodLevel", "LastRestock", "AssignProfessionWhenSpawned",
                "TimeInOverworld", "LastGossipDecay",
                // tameable/hostile mob behavior flags and cosmetic state
                "AngerTime", "CannotHunt", "CannotBeHunted", "Sitting", "CollarColor", "Temper",
                "Tame", "Bred", "EatingHaystack", "NoGravity",
                // bee-specific
                "HasStung", "TicksSincePollination", "CropsGrownSincePollination",
                "CannotEnterHiveTicks", "HasNectar", "FlowerPos", "HivePos",
                // item frame / armor stand cosmetic and placement state -- no content IDs
                "ShowBottom", "Invisible", "ItemDropChance", "ItemRotation", "Fixed", "Facing",
                "TileX", "TileY", "TileZ",
                // chicken/sheep breeding and cosmetic state
                "IsChickenJockey", "EggLayTime", "Sheared", "Color",
                // allay duplication cooldown
                "DuplicationCooldown", "CanDuplicate",
                // copper golem oxidation / waxing (vanilla 1.21+)
                "waxed", "oxidation",
                // Create contraption entity kinematics -- no content IDs (the actual block/item
                // snapshot lives in "Contraption", deferred separately below)
                "Angle", "Stalled", "Initialized", "ControllerRelative",
                // generic animation/position/misc state, no content IDs
                "posing", "target", "color", "PlayerCreated",
                // saddled-mount flag; Create rope/pulley-style two-point tracking (To/From); hanging
                // sign/cart axis; zombie/drowned conversion & pathing state (appear on Passengers too)
                "Saddle", "To", "From", "Axis", "IsBaby", "CanBreakDoors", "InWaterTime", "DrownedConversionTime",
                // dropped minecraft:item entity's pickup cooldown and thrower UUID -- no content ID
                "PickupDelay", "Thrower",
                // NeoForge's generic per-entity attachment container (target-side artifact --
                // confirmed empty on the world_neoforge_sample reference cart; won't appear on
                // source-side Quilt entities, kept for when the output is inspected/re-walked)
                "NeoForgeData")
            .Defer("Brain", "mob brain memories -- observed carrying sniffer_explored_positions " +
                            "(dimension + block pos refs, not a content ID), but not reviewed for every mob's memory shape")
            .Defer("Gossips", "villager reputation records; observed empty in every sample so far, shape not confirmed with real content")
            .Defer("variant", "cat/wolf/frog visual variant id -- data-driven registry since 1.20's variant system")
            .Defer("NaturalVariant", "same data-driven variant concern as \"variant\"")
            .Handle("Variant", (v, p, c) =>
            {
                switch (v)
                {
                    // easy_npc:* skin variant identifier (e.g. "STEVE") -- cosmetic, and EasyNPC is
                    // an explicitly deferred mod per the user's own decision (CLAUDE.md §8: "let's
                    // ignore this for now").
                    case NoNBT.Tags.StringTag: c.Defer(p, v, "easy_npc skin variant identifier -- cosmetic, EasyNPC handling deferred (CLAUDE.md §8)"); break;
                    // vanilla horse coat/marking bitmask -- pure vanilla encoding, no target-existence concern.
                    case NoNBT.Tags.IntTag: c.MarkHandled(); break;
                    default: c.ReportUnknown(p, v); break;
                }
            })
            .Recurse("VillagerData", VillagerData)
            .Recurse("Offers", Offers)
            .RecurseList("Attributes", PlayerDataSchema.AttributeEntry)
            .RecurseList("ArmorItems", EntityItemStack)
            .RecurseList("HandItems", EntityItemStack)
            .RecurseList("Items", EntityItemStack) // sniffer chest inventory, cart cargo, chest minecart/boat, etc.
            .RecurseList("Inventory", EntityItemStack) // horse/llama/villager chest inventory
            .Recurse("Item", EntityItemStack) // single-stack entities: dropped minecraft:item, item frames
            .RecurseList("ActiveEffects", ItemSchemas.MobEffectEntry) // same shape as CustomPotionEffects, just entity-level
            .RecurseList("Passengers", Entity) // a rider is a full nested entity (self-recursive, depth-bounded by real nesting)
            // AstikorCarts/NiftyCarts cart cosmetic wood choice -- data-driven since custom wood types exist
            .Defer("WoodType", "wood species reference; data-driven since custom wood types can add new variants (same concern as ChunkSchema.SignFace)")
            .Defer("Type", "boat wood species reference; same data-driven concern as WoodType")
            .Defer("Contraption",
                "Create's moving-contraption snapshot on the actual contraption entity (not just an " +
                "item referencing one, see ItemSchemas.ItemTag's Contraption doc) -- this is the more " +
                "common real occurrence CLAUDE.md §4a warns about: 'a moving contraption entity " +
                "serialises a full snapshot of blocks, block entities and their contained items into " +
                "its own NBT'. Confirmed keys: Type, DisabledActors, FluidStorage, SubContraptions, " +
                "CapturedMultiblocks, Blocks, Stalled, Superglue. Needs a dedicated schema, not a " +
                "blanket defer, once we get to Create's contraption format.")
            .Defer("Controller", "empty in every sample so far (Compound[0]); likely a position/entity reference once populated, not reviewed")
            .Defer("listener", "sculk-sensor-like listener state -- \"selector\" may reference a game event id, not reviewed")
            .Defer("interactionMemories", "dynamic map keyed by an item id (\"minecraft:air\" observed) -- origin/purpose not confirmed")
            .Defer("job", "custom villager-like job enum (\"SPY\" observed) -- origin/purpose not confirmed, treat as data-driven until proven otherwise")
            .Defer("frequencies", "boolean movement-input flags of unconfirmed origin -- not reviewed for content-ID risk")
            .Defer("ScaleData", "compound shaped like a position (Y/Z/X) despite the name suggesting Pehkui scale data -- origin not confirmed, do not assume")
            .Defer("ForgeData", "legacy Forge compatibility data present in a Quilt world (unexpected -- needs research on origin/necessity, same concern as PlayerDataSchema's ForgeData)")
            // EasyNPC fields -- explicitly deferred per the user's own decision (CLAUDE.md §8: "As
            // for EasyNPC, let's ignore this for now"). Grouped here rather than researched in depth.
            .Defer("SkinData", "EasyNPC skin reference -- deferred, EasyNPC handling postponed per user decision")
            .Defer("Navigation", "EasyNPC navigation state -- deferred, EasyNPC handling postponed per user decision")
            .Defer("ObjectiveData", "EasyNPC scoreboard-objective config -- deferred, EasyNPC handling postponed per user decision")
            .Defer("DisplayAttributeSet", "EasyNPC display config -- deferred, EasyNPC handling postponed per user decision")
            .Defer("ModelData", "EasyNPC model/pose config -- deferred, EasyNPC handling postponed per user decision")
            .Defer("ActionData", "EasyNPC action config -- deferred, EasyNPC handling postponed per user decision")
            .Defer("RenderData", "EasyNPC render config (EntityType may be a nested entity type reference) -- deferred, EasyNPC handling postponed per user decision")
            .Defer("DialogData", "EasyNPC dialog config -- deferred, EasyNPC handling postponed per user decision")
            .Defer("SoundData", "EasyNPC sound config (may reference sound event ids) -- deferred, EasyNPC handling postponed per user decision")
            .Defer("CustomAttributes", "EasyNPC custom attributes -- deferred, EasyNPC handling postponed per user decision")
            .Defer("TradingData", "EasyNPC trading config (actual trades live in \"Offers\", handled above; this is metadata) -- deferred, EasyNPC handling postponed per user decision")
            .Defer("Profession", "EasyNPC profession label (distinct from VillagerData's \"profession\") -- deferred, EasyNPC handling postponed per user decision")
            .Defer("EntityAttribute", "EasyNPC boolean capability flags -- deferred, EasyNPC handling postponed per user decision")
            .PassThrough("EasyNPCVersion", "Owner", "CustomName"); // Owner: plain UUID ref, no content id; CustomName: cosmetic display text (may be a JSON text component, not a content ID)
    }

    /// <summary>See <see cref="EntityItemStack"/>'s doc comment for why this rename is needed here
    /// but not on <see cref="ItemSchemas.ItemStack"/>.</summary>
    private static void RenameCountToLowercaseInt(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not ByteTag old) { ctx.ReportUnknown(path, parent[key]); return; }
        parent.Remove(key);
        parent["count"] = new IntTag(null, old.Value);
        ctx.ReportSubstituted(path, "Count (Byte, 1.20.1 shape)", "count (Int, 1.21.1 shape)");
    }
}
