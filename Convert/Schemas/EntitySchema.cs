using NoNBT;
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
    /// to 1 on a live server. So Phase 1 proactively performs just this one rename itself here, rather
    /// than leaving it to DFU as usual (see <see cref="ItemComponentization.RenameCountToLowercaseInt"/>
    /// for why <see cref="ItemSchemas.ItemStack"/> now does the exact same thing -- the "works fine for
    /// block-entity containers" half of this comment turned out to be wrong). Confirmed real target
    /// shape directly (world_neoforge_sample, a real astikorcartsredux:supply_cart's Items list):
    /// <c>{ count: Int, Slot: Byte, id: String }</c> -- lowercase "count", nothing else renamed.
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
            .Transform("Count", ItemComponentization.RenameCountToLowercaseInt)
            .PassThrough("Slot")
            // Real §4a substitute-or-defer for every other id, plus the one confirmed id+quantity
            // conversion (hyper_experience_bottle -> super_experience_nugget/block) -- see
            // DispatchItemIdSubstitution's own doc comment.
            .Transform("id", ItemComponentization.DispatchItemIdSubstitution)
            // Unlike ItemSchemas.ItemStack (which leaves an ordinary item's "tag" to DFU except for the
            // confirmed Inmis/Scout/etc. special cases), entity-embedded items always get fully
            // componentized here -- confirmed real DFU gap specifically for this context: a boat's
            // carried banner (MoreBannerFeatures) keeps tag.BlockEntityTag.Patterns in 1.20.1 shape
            // after our own Phase 1 pass, and the patterns are lost on load per a live-test report. See
            // DispatchEntityItemTag's own doc comment.
            .Transform("tag", ItemComponentization.DispatchEntityItemTag)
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
            .Transform("id", MigrateHumanoidToDopplerOrSubstitute)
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
                // bee-specific -- FlowerPos/HivePos handled separately below (Transform), not
                // PassThrough (real BlockPosFormatAndRenamesFix rename+reshape, see MigratePositionField)
                "HasStung", "TicksSincePollination", "CropsGrownSincePollination",
                "CannotEnterHiveTicks", "HasNectar",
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
                "NeoForgeData",
                // scoreboard tags -- plain string labels, not content IDs
                "Tags",
                // falling_block entity kinematics/behavior flags (the carried block ID itself is
                // "BlockState", recursed into ChunkSchema.BlockPaletteEntry below)
                "FallHurtAmount", "FallHurtMax", "CancelDrop", "DropItem", "HurtEntities", "Time",
                // rabbit
                "MoreCarrotTicks", "RabbitType",
                // generic silence flag
                "Silent",
                // bee
                "HoneyCooldown", "MemorizedHome",
                // minecart chest loot table -- LootTable itself is a content ID, deferred below
                "LootTableSeed",
                // llama caravan / turtle home&travel tracking -- coordinates + flags, no content IDs
                "TravelPosX", "TravelPosY", "TravelPosZ", "HasEgg", "HomePosX", "HomePosY", "HomePosZ",
                // TNT
                "TNTFuse", "Fuse", "ignited", "ExplosionRadius", "ExplosionPower",
                // fox
                "Crouching", "Sleeping", "Trusted", "Trusting",
                // horse/llama chest flag; breeding cause UUID (as int array)
                "ChestedHorse", "LoveCause",
                // husk/stray/zombie-villager conversion timers
                "StrayConversionTime", "ConversionTime",
                // armor stand pose/config
                "Pose", "NoBasePlate", "DisabledSlots", "ShowArms", "Small", "Marker", "saveToItem",
                // goat
                "IsScreamingGoat", "HasRightHorn", "HasLeftHorn",
                // shulker peek amount; generic attach face byte
                "Peek", "AttachFace", "facing",
                // witch/illusioner/warden-adjacent strength & spell state
                "Strength", "SpellTicks",
                // arrow/projectile flight & impact state (SoundEvent is a content ID, deferred below)
                "HasBeenShot", "LeftOwner", "crit", "shake", "ShotFromCrossbow", "life", "damage",
                "pickup", "PierceLevel", "inGround", "ShotAtAngle",
                // bat
                "BatFlags",
                // experience orb value; generic bare numeric field seen elsewhere (see Count defer below)
                "Value",
                // player/villager sleeping position
                "SleepingX", "SleepingY", "SleepingZ",
                // bucketed-mob flag
                "FromBucket",
                // mob targeting UUID (as int array); slime/magma-cube/phantom size
                "AngryAt", "Target", "Size",
                // generic physics tracking
                "wasOnGround",
                // raid/illager state
                "Patrolling", "CanJoinRaid", "PatrolLeader", "Wave", "RaidId",
                // trident impact flag
                "DealtDamage",
                // warden darkness effect
                "DarkTicksRemaining",
                // Nyf's Spiders wall/ceiling attachment tracking -- config data, no content IDs
                "nyfsspiders.AttachmentNormalX", "nyfsspiders.AttachmentNormalY", "nyfsspiders.AttachmentNormalZ",
                "nyfsspiders.AttachedTicks",
                // item/mob despawn delay
                "DespawnDelay",
                // warden anger tracking (list of suspect UUIDs, not content IDs)
                "anger",
                // fishing hook
                "TreasurePosX", "TreasurePosY", "TreasurePosZ", "Moistness", "GotFish",
                // Create-ish boss/attack tick bookkeeping (mod/origin not confirmed, plain numeric state)
                "StunTick", "AttackTick", "RoarTick",
                // skeleton horse trap
                "SkeletonTrapTime", "SkeletonTrap",
                // snow golem pumpkin flag
                "Pumpkin",
                // secondary position ints of unconfirmed origin -- plain coordinates, no content IDs
                "AZ", "AY", "AX",
                // trajectory/force deltas (Create cannon or similar -- plain numeric vectors)
                "TYD", "TXD", "TZD", "power",
                // climbing/movement step counter; direction enum
                "Steps", "Dir",
                // pufferfish puff state
                "PuffState",
                // firework/particle lifetime; damage amount
                "LifeTime", "Life", "Damage",
                // Create vehicle wheel rotation state (cosmetic, numeric only)
                "WheelState", "CannonRider",
                // knockback/hurt direction enum
                "HurtDir",
                // vanilla display entity (ItemDisplay/BlockDisplay/TextDisplay) transform/render config
                "transformation", "height", "width", "interpolation_duration", "shadow_strength",
                "shadow_radius", "view_range", "glow_color_override", "item_display", "billboard",
                // animation tick bookkeeping (armor stand / display entities)
                "LastPoseTick",
                // generic enabled flag; vanilla powder-snow freezing
                "Enabled", "TicksFrozen",
                // "Leash"/"WanderTarget"/"PatrolTarget"/"HivePos"/"FlowerPos"/"BeamTarget" all handled
                // separately below (Transform), not PassThrough -- see MigratePositionField's own doc
                // comment (real BlockPosFormatAndRenamesFix rename+reshape).
                // minecart furnace fuel level and push force
                "Fuel", "PushZ", "PushX",
                // Create contraption seat/passenger tracking -- numeric/boolean state, no content IDs
                // (appear on Passengers, which recurses back into this same Entity schema)
                "UpdatesOwnRotation", "Placed", "Pitch", "Yaw", "InitialOrientation", "CachedMotion",
                // train carriage entity (create:carriage_contraption, reached via CreateTracksSchema's
                // Trains[].Carriages[].Entity) -- index into the train's carriage list, train's own ID,
                // and a forced-yaw override for the carriage's visual rotation -- numeric, no content ID
                "CarriageIndex", "TrainId", "ForceYaw")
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
            // sniffer chest inventory, cart cargo, chest minecart/boat, etc. -- entity-id-gated inside
            // the handler for the chested-horse-family slot shift, see MigrateItemsList's own doc
            // comment (real vanilla ChestedHorsesInventoryZeroIndexingFix, confirmed via source).
            .Transform("Items", MigrateItemsList)
            .RecurseList("Inventory", EntityItemStack) // horse/llama/villager chest inventory
            .Recurse("Item", EntityItemStack) // single-stack entities: dropped minecraft:item, item frames
            .Recurse("item", EntityItemStack) // lowercase variant, same as ItemSchemas.ItemStack's own lowercase tolerance
            // A stuck/flying tipped arrow's own top-level Potion field -- see MigrateArrowPotionToItem's
            // own doc comment. Real vanilla TippedArrowPotionToItemFix, confirmed via source.
            .Transform("Potion", MigrateArrowPotionToItem)
            .Recurse("SaddleItem", EntityItemStack) // pig/strider saddle
            // DecorItem/ArmorItem are shared field names across unrelated mob families: llama/
            // trader_llama's carpet ("DecorItem") and horse's own equipped armor ("ArmorItem") both
            // rename to a new shared "body_armor_item" field on 1.21.1 (real HorseBodyArmorItemFix,
            // confirmed via source -- see MigrateBodyArmorItem's own doc comment), but a wither
            // skeleton's own "ArmorItem" or a decorated pot's own "DecorItem" do NOT rename (no such
            // fixer registered for those entity types) -- entity-id-gated inside the shared handler.
            .Transform("DecorItem", MigrateBodyArmorItem)
            .Transform("ArmorItem", MigrateBodyArmorItem)
            .Recurse("Banner", EntityItemStack) // captured banner carried by an illager/raid captain
            .Recurse("Trident", EntityItemStack) // thrown trident's own item stack
            .Recurse("FireworksItem", EntityItemStack) // firework rocket entity's own item stack
            .Recurse("BlockState", ChunkSchema.BlockPaletteEntry) // falling_block's carried block reference
            .Recurse("carriedBlockState", ChunkSchema.BlockPaletteEntry) // enderman-style carried block reference
            .Recurse("inBlockState", ChunkSchema.BlockPaletteEntry) // arrow stuck-in-block reference
            .RecurseList("ActiveEffects", ItemSchemas.MobEffectEntry) // same shape as CustomPotionEffects, just entity-level
            .RecurseList("CustomPotionEffects", ItemSchemas.MobEffectEntry) // same MobEffectEntry shape, on non-player entities (e.g. tipped arrow/area effect cloud)
            .RecurseList("Passengers", Entity) // a rider is a full nested entity (self-recursive, depth-bounded by real nesting)
            // AstikorCarts/NiftyCarts cart cosmetic wood choice -- data-driven since custom wood types exist
            .Defer("WoodType", "wood species reference; data-driven since custom wood types can add new variants (same concern as ChunkSchema.SignFace)")
            .Defer("Type", "boat wood species reference; same data-driven concern as WoodType")
            .Defer("TerraformBoat", "terraform-boat-API wood species reference (e.g. \"aurorasdeco:azalea\") -- same data-driven concern as WoodType/Type")
            .Defer("SourceItem", "namespaced item ID reference (e.g. a leash/chain decoration's material) needs target-existence check")
            .Defer("SoundEvent", "sound event ID needs target-existence check, same concern as ChunkSchema's note_block_sound")
            .Defer("LootTable", "loot table ID needs target-existence check (a modded table may not exist on target)")
            .Defer("Chains", "list of compounds of unconfirmed shape (possibly chain/coupling links) -- not yet reviewed for ID content")
            .Defer("Count", "bare numeric field with no adjacent \"id\"/\"tag\" observed at the same depth, unlike a real item stack -- likely a mod's own counter, but not confirmed safe; flagged rather than assumed")
            .Defer("HiddenGene", "genetics-mod trait value (e.g. \"weak\") -- mod/origin not researched, not confirmed to be a data-driven registry id or a plain enum")
            .Defer("MainGene", "same genetics-mod concern as HiddenGene")
            .Transform("Contraption", ContraptionSchema.DispatchContraptionField)
            .Defer("Controller", "empty in every sample so far (Compound[0]); likely a position/entity reference once populated, not reviewed")
            .Defer("listener", "sculk-sensor-like listener state -- \"selector\" may reference a game event id, not reviewed")
            .Defer("interactionMemories", "dynamic map keyed by an item id (\"minecraft:air\" observed) -- origin/purpose not confirmed")
            .Defer("job", "custom villager-like job enum (\"SPY\" observed) -- origin/purpose not confirmed, treat as data-driven until proven otherwise")
            // Confirmed real via ConversionContext's item-hiding guard: a direction-keyed
            // (jump/forward/sneak/left/right/backward) redstone-link-style entity, each direction
            // holding two real linked item stacks -- not "boolean flags" as originally guessed, and not
            // related to Contraption.Actor at all despite living in the same schema file. Reuses
            // ContraptionSchema.FrequencyEntry since it's the identical shape.
            .RecurseMap("frequencies", ContraptionSchema.FrequencyEntry)
            // Confirmed via direct comparison against world_neoforge_sample (a real EasyNPC 6.x NPC the
            // user deliberately scaled non-uniformly to test this): the old sibling "ScaleData" compound
            // ({X,Y,Z}) is gone on target -- per-axis scale now lives at ModelData.Root.Scale, a
            // [X,Y,Z] float list. Left unmigrated, ScaleData is simply unrecognized on target and the
            // NPC silently reverts to its default (1,1,1) scale -- the user's reported symptom.
            .Transform("ScaleData", MigrateScaleDataIntoModelData)
            // Real vanilla Leashable rework -- see MigrateLeash's own doc comment. Confirmed via a real
            // live-test report: some leashed mobs came back unleashed after conversion.
            .Transform("Leash", MigrateLeash)
            // BlockPosFormatAndRenamesFix's real per-entity rename+reshape rules (confirmed via source,
            // java/neoforge-1.21.1-mojmap-sources/.../BlockPosFormatAndRenamesFix.java, addEntityRules):
            // minecraft:wandering_trader's WanderTarget, the six patrolling-mob types' PatrolTarget,
            // minecraft:bee's HivePos/FlowerPos, minecraft:end_crystal's BeamTarget -- all rename+reshape
            // the same way Leash does. Registered generically here (not entity-id-gated) since a field
            // name collision with an unrelated entity type storing the same key differently has never
            // been observed anywhere else in this project, and MigratePositionField reports Unknown
            // rather than guessing if the real shape doesn't match.
            .Transform("WanderTarget", MigratePositionField("wander_target"))
            .Transform("PatrolTarget", MigratePositionField("patrol_target"))
            .Transform("HivePos", MigratePositionField("hive_pos"))
            .Transform("FlowerPos", MigratePositionField("flower_pos"))
            .Transform("BeamTarget", MigratePositionField("beam_target"))
            .Defer("ForgeData", "legacy Forge compatibility data present in a Quilt world (unexpected -- needs research on origin/necessity, same concern as PlayerDataSchema's ForgeData)")
            // EasyNPC fields -- explicitly deferred per the user's own decision (CLAUDE.md §8: "As
            // for EasyNPC, let's ignore this for now"). Grouped here rather than researched in depth.
            .Defer("SkinData", "EasyNPC skin reference -- deferred, EasyNPC handling postponed per user decision")
            .Defer("Navigation", "EasyNPC navigation state -- deferred, EasyNPC handling postponed per user decision")
            .Defer("ObjectiveData", "EasyNPC scoreboard-objective config -- deferred, EasyNPC handling postponed per user decision")
            .Defer("DisplayAttributeSet", "EasyNPC display config -- deferred, EasyNPC handling postponed per user decision")
            // Still deferred/passed-through as-is beyond the Root.Scale key MigrateScaleDataIntoModelData
            // injects (Pose, DefaultPose, Rotation, Position, Visible, SmartAnimations) -- EasyNPC's
            // broader pose/rotation/custom-model system is still out of scope per the user's own decision.
            .Defer("ModelData", "EasyNPC model/pose config -- deferred beyond Root.Scale (see MigrateScaleDataIntoModelData), EasyNPC handling postponed per user decision")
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


    /// <summary>EasyNPC 5.x's sibling "ScaleData" {X,Y,Z} compound needs relocating into
    /// "ModelData".Root.Scale (a [X,Y,Z] float list) for EasyNPC 6.x -- see the call site's comment
    /// for how this was confirmed. Requires ModelData to already be present on the same entity (true
    /// for every real EasyNPC sample seen); reports Unknown rather than inventing one from nothing if
    /// that's ever not the case, per this project's fail-closed default.</summary>
    private static void MigrateScaleDataIntoModelData(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not CompoundTag scaleData ||
            scaleData.Get<FloatTag>("X") is not { } x ||
            scaleData.Get<FloatTag>("Y") is not { } y ||
            scaleData.Get<FloatTag>("Z") is not { } z ||
            parent.Get<CompoundTag>("ModelData") is not { } modelData)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        if (modelData.Get<CompoundTag>("Root") is not { } root)
        {
            root = new CompoundTag("Root");
            modelData["Root"] = root;
        }

        root["Scale"] = new ListTag(null, NbtTagType.Float)
        {
            new FloatTag(null, x.Value), new FloatTag(null, y.Value), new FloatTag(null, z.Value)
        };
        parent.Remove(key);
        ctx.ReportSubstituted(path, "ScaleData {X,Y,Z} (EasyNPC 5.x sibling field)", "ModelData.Root.Scale [X,Y,Z] (EasyNPC 6.x)");
    }

    /// <summary>
    /// Real vanilla <c>Leashable</c> interface rework (confirmed against the real 1.21.1 mojmap source,
    /// <c>Leashable.LEASH_TAG = "leash"</c>): the capital-<c>Leash</c> key is gone entirely, replaced by
    /// lowercase <c>leash</c>, and the fence-post case reshapes from a <c>{X,Y,Z}</c> compound to a plain
    /// <c>IntArrayTag[3]</c> (<c>NbtUtils.readBlockPos</c>'s real shape) -- the leashed-to-another-entity
    /// case (<c>{UUID: &lt;uuid&gt;}</c>) is a pure key rename, no reshape, confirmed present in the real
    /// 1.20.1 source too (<c>MobEntity.LEASH_KEY = "Leash"</c>, <c>putUuid("UUID", ...)</c>). Since the
    /// real target game code checks for the new lowercase key specifically and never falls back to the
    /// old capitalized one, leaving this to DFU (never verified, matching this project's own repeatedly-
    /// confirmed "vanilla ≠ safe to assume" lesson) silently drops the leash on load -- confirmed by a
    /// real live-test report: some leashed mobs came back unleashed after conversion.
    /// </summary>
    private static void MigrateLeash(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not CompoundTag leash)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        parent.Remove(key);

        if (leash.Get<IntArrayTag>("UUID") is { } uuid)
        {
            parent["leash"] = new CompoundTag(null) { ["UUID"] = new IntArrayTag(null, (int[])uuid.Value.Clone()) };
        }
        else if (leash.Get<IntTag>("X") is { } x && leash.Get<IntTag>("Y") is { } y && leash.Get<IntTag>("Z") is { } z)
        {
            parent["leash"] = new IntArrayTag(null, [x.Value, y.Value, z.Value]);
        }
        else
        {
            ctx.ReportUnknown(path, leash);
            return;
        }

        ctx.ReportSubstituted(path, "Leash {X,Y,Z} or {UUID} (1.20.1 shape)", "leash IntArray[3] or {UUID} (1.21.1 shape)");
    }

    /// <summary>
    /// Real vanilla <c>BlockPosFormatAndRenamesFix</c>, confirmed via source: a whole family of plain
    /// <c>{X,Y,Z}</c>-shaped position fields (entity <c>WanderTarget</c> on wandering traders,
    /// <c>PatrolTarget</c> on witch/ravager/pillager/illusioner/evoker/vindicator, <c>HivePos</c>/
    /// <c>FlowerPos</c> on bees, <c>BeamTarget</c> on end crystals; block entity <c>FlowerPos</c> on
    /// beehives, <c>ExitPortal</c> on end gateways) all get the exact same rename-and-reshape treatment
    /// as <see cref="MigrateLeash"/>'s own fence-post case (real <c>ExtraDataFixUtils.fixBlockPos</c>:
    /// <c>{X,Y,Z}</c> -&gt; a real <c>IntArrayTag[3]</c>), just under their own new lowercase-with-
    /// underscores key rather than "leash" -- unlike Leash, none of these have a UUID/entity-target
    /// alternate shape, so this is a strictly simpler, shared, reusable transform. Confirmed real
    /// content for WanderTarget specifically (real wandering traders in the world); the others were
    /// never independently confirmed present but are built from the same real source regardless, same
    /// standing as MigrateLeash's own fence-post case.
    /// </summary>
    public static MutatingKeyHandler MigratePositionField(string newKey) => (parent, key, path, ctx) =>
    {
        if (parent[key] is not CompoundTag pos ||
            pos.Get<IntTag>("X") is not { } x || pos.Get<IntTag>("Y") is not { } y || pos.Get<IntTag>("Z") is not { } z)
        {
            ctx.ReportUnknown(path, parent[key]);
            return;
        }

        parent.Remove(key);
        parent[newKey] = new IntArrayTag(null, [x.Value, y.Value, z.Value]);
        ctx.ReportSubstituted(path, $"{key} {{X,Y,Z}} (1.20.1 shape)", $"{newKey} IntArray[3] (1.21.1 shape)");
    };

    /// <summary>
    /// A stuck/flying tipped-arrow <c>minecraft:arrow</c> entity's own top-level <c>Potion</c>/
    /// <c>custom_potion_effects</c>/<c>Color</c> fields (confirmed via the real
    /// <c>TippedArrowPotionToItemFix</c> source) need folding into a nested <c>item</c> field --
    /// <c>{id: "minecraft:tipped_arrow", Count: 1b, tag: {Potion, custom_potion_effects,
    /// CustomPotionColor}}</c> -- which the existing <c>"item"</c>/EntityItemStack registration on this
    /// same schema then finishes componentizing (Potion is already a known ConvertTagFieldsToComponents
    /// case). Not found in any real occurrence checked so far (10 real minecraft:arrow entities
    /// sampled, all plain, un-tipped) -- built from the confirmed real source, same as MigrateLeash,
    /// not live-verified against real tipped-arrow-entity content. Deliberately narrow: only fires on
    /// "Potion" specifically (the dominant case per the fixer's own name), not on the theoretical
    /// custom_potion_effects-without-Potion edge case.
    /// </summary>
    private static void MigrateArrowPotionToItem(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        var itemTag = new CompoundTag(null) { [key] = parent[key] };
        parent.Remove(key);

        if (parent.Get<ListTag>("custom_potion_effects") is { } effects)
        {
            itemTag["custom_potion_effects"] = effects;
            parent.Remove("custom_potion_effects");
        }
        if (parent.Get<IntTag>("Color") is { } color)
        {
            itemTag["CustomPotionColor"] = color;
            parent.Remove("Color");
        }

        var item = new CompoundTag(null)
        {
            ["id"] = new StringTag(null, "minecraft:tipped_arrow"),
            ["Count"] = new ByteTag(null, 1),
            ["tag"] = itemTag,
        };
        parent["item"] = item;
        EntityItemStack.Apply(item, $"{path}/../item", ctx);

        ctx.ReportSubstituted(path, "Potion/custom_potion_effects/Color (1.20.1 arrow-entity shape)", "item.tag.{Potion,custom_potion_effects,CustomPotionColor} (1.21.1 nested item shape)");
    }

    /// <summary>
    /// Real vanilla <c>HorseBodyArmorItemFix</c>, confirmed via source, registered three times (once
    /// per mob family): <c>minecraft:horse</c>'s own <c>ArmorItem</c> field and
    /// <c>minecraft:llama</c>/<c>minecraft:trader_llama</c>'s own <c>DecorItem</c> field (their carpet)
    /// both rename to a new shared <c>body_armor_item</c> field, gaining a sibling
    /// <c>body_armor_drop_chance: 2.0f</c>. Only for the horse case, the fixer ALSO zeroes
    /// <c>ArmorItems[2]</c>/<c>ArmorDropChances[2]</c> (a real, redundant leftover slot horses
    /// previously duplicated body armor into) -- confirmed the real fixer's own
    /// <c>clearArmorItems</c> flag is true only for horse, not llama/trader_llama.
    /// <para/>
    /// Entity-id-gated because both field names are reused, unrenamed, by unrelated mob families:
    /// a wither skeleton's own "ArmorItem" and a decorated pot's own "DecorItem" have no matching real
    /// DFU fixer and keep their old field name -- only the item's own content still gets processed via
    /// EntityItemStack in that case, matching this schema's previous plain Recurse behavior.
    /// <para/>
    /// Not found in any real occurrence checked so far (10 real horses, 15 real llamas sampled, none
    /// with actual equipped body armor/carpet) -- built from the confirmed real source, not
    /// live-verified against real content, same as MigrateLeash/MigrateArrowPotionToItem.
    /// </summary>
    private static void MigrateBodyArmorItem(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        string? id = parent.Get<StringTag>("id")?.Value;
        bool isHorse = key == "ArmorItem" && id == "minecraft:horse";
        bool isLlama = key == "DecorItem" && (id == "minecraft:llama" || id == "minecraft:trader_llama");

        if (!isHorse && !isLlama)
        {
            // Not a mob family this rename applies to (e.g. wither skeleton's own ArmorItem, a
            // decorated pot's own DecorItem) -- keep the old field name, just process the item's own
            // content, matching this schema's previous plain Recurse("ArmorItem"/"DecorItem", ...).
            if (parent[key] is CompoundTag item) EntityItemStack.Apply(item, path, ctx);
            else ctx.ReportUnknown(path, parent[key]);
            return;
        }

        NbtTag value = parent[key];
        parent.Remove(key);
        if (value is CompoundTag itemCompound) EntityItemStack.Apply(itemCompound, $"{path}/../body_armor_item", ctx);
        parent["body_armor_item"] = value;
        parent["body_armor_drop_chance"] = new FloatTag(null, 2.0f);

        if (isHorse)
        {
            if (parent.Get<ListTag>("ArmorItems") is { Count: > 2 } armorItems) armorItems[2] = new CompoundTag(null);
            if (parent.Get<ListTag>("ArmorDropChances") is { Count: > 2 } armorDropChances) armorDropChances[2] = new FloatTag(null, 0.085f);
        }

        ctx.ReportSubstituted(path, $"{key} (1.20.1 shape)", "body_armor_item + body_armor_drop_chance (1.21.1 shape)");
    }

    private static readonly HashSet<string> ChestedHorseFamilyEntityIds =
    [
        "minecraft:llama", "minecraft:trader_llama", "minecraft:mule", "minecraft:donkey",
    ];

    /// <summary>
    /// Real vanilla <c>ChestedHorsesInventoryZeroIndexingFix</c>, confirmed via source: llama/
    /// trader_llama/mule/donkey's own chest "Items" list used slots starting at 2 in 1.20.1 (slots 0/1
    /// reserved for saddle/equipment), each element's <c>Slot -= 2</c> on 1.21.1 so chest contents start
    /// at 0. Not applying this is a real item-loss risk, not just cosmetic -- a stale too-high Slot
    /// value could land outside the target's real container size. Entity-id-gated: sniffers, chest
    /// minecarts/boats, and every other real user of the shared "Items" key are NOT part of this fixer
    /// (confirmed via source -- only these four entity types) and keep their Slot values unchanged.
    /// <para/>
    /// Not found in any real occurrence checked so far -- built from the confirmed real source, not
    /// live-verified against real content, same as MigrateLeash/MigrateBodyArmorItem.
    /// </summary>
    private static void MigrateItemsList(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not ListTag items) { ctx.ReportUnknown(path, parent[key]); return; }

        bool isChestedHorseFamily = parent.Get<StringTag>("id")?.Value is { } id && ChestedHorseFamilyEntityIds.Contains(id);

        int i = 0;
        foreach (NbtTag entry in items)
        {
            if (isChestedHorseFamily && entry is CompoundTag entryCompound && entryCompound.Get<ByteTag>("Slot") is { } slot)
                entryCompound["Slot"] = new ByteTag(null, (byte)(slot.Value - 2));
            if (entry is CompoundTag itemCompound) EntityItemStack.Apply(itemCompound, $"{path}[{i}]", ctx);
            else ctx.ReportUnknown($"{path}[{i}]", entry);
            i++;
        }

        if (isChestedHorseFamily) ctx.ReportSubstituted(path, "Slot (1.20.1 2-indexed)", "Slot (1.21.1 0-indexed, -2)");
    }

    /// <summary>A humanoid EasyNPC entity disguised via the 5.x "custom model" hack (<c>RenderData:
    /// {Type: "CUSTOM_ENTITY", EntityType: "..."}</c>) needs to become a real <c>easy_npc:doppler</c>
    /// entity on 6.x -- confirmed against a real <c>world_neoforge_sample</c> doppler the user
    /// configured with a stray disguise specifically to test this: <c>RenderData</c> is byte-identical
    /// in shape between humanoid and doppler (same <c>Type</c>/<c>EntityType</c> fields, no rename
    /// needed), but the entity's own <c>id</c> changes and a new <c>"VariantType": "DOPPLER"</c> field
    /// is required (present on every real doppler observed, absent on humanoid). Falls back to the
    /// ordinary entity-id existence substitution for every other entity, including humanoid entities
    /// with no custom render -- those stay out of scope per the user's own "ignore EasyNPC for now"
    /// decision (CLAUDE.md §8).
    /// <para/>
    /// Deliberately narrow: does not attempt to reshape the doppler's other real field renames also
    /// observed in the same reference (<c>Attributes</c> -> lowercase <c>attributes</c>/<c>id</c>/
    /// <c>base</c>/<c>modifiers</c>, with <c>AttributeModifier.Operation</c> int -> string and a
    /// per-modifier <c>UUID</c> -> stable string id; <c>DisplayAttributeSet</c> -> <c>DisplayAttribute</c>
    /// with <c>Boolean</c> -> <c>Bool</c>; <c>ActiveEffects</c> -> <c>active_effects</c>) -- those stay
    /// exactly as blanket-deferred as before. Not confirmed whether the mod's own entity loader
    /// tolerates the old field names gracefully (defaulting cosmetics/stats to sensible values) or
    /// needs them migrated too for a clean load -- the model itself (the reported problem) is what this
    /// fixes; check the next real server load for whether the rest matters.</summary>
    private static void MigrateHumanoidToDopplerOrSubstitute(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is StringTag { Value: "easy_npc:humanoid" } &&
            parent.Get<CompoundTag>("RenderData") is { } renderData &&
            renderData.Get<StringTag>("Type")?.Value == "CUSTOM_ENTITY" &&
            renderData.Get<StringTag>("EntityType") is not null)
        {
            parent["id"] = new StringTag(null, "easy_npc:doppler");
            parent["VariantType"] = new StringTag(null, "DOPPLER");
            ctx.ReportSubstituted(path, "easy_npc:humanoid (5.x custom-render hack)", "easy_npc:doppler (6.x)");
            return;
        }

        NbtTag value = parent[key];
        if (value is StringTag st && Substitutions.EntityIds.TryGetValue(st.Value, out string? replacement))
        {
            parent[key] = new StringTag(key, replacement);
            ctx.ReportSubstituted(path, st.Value, replacement);
        }
        else
        {
            ctx.Defer(path, value, "entity ID needs target-existence check (§6.3)");
        }
    }
}
