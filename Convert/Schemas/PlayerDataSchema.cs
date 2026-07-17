using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>A <c>playerdata/*.dat</c> file's root compound (also used for level.dat's singleplayer
/// <c>Player</c> field, which shares this shape). Field list from CLAUDE.md §2's direct inspection.</summary>
public static class PlayerDataSchema
{
    public static readonly CompoundSchema AttributeEntry = new("AttributeEntry");
    public static readonly CompoundSchema RecipeBook = new("RecipeBook");
    public static readonly CompoundSchema Root = new("PlayerData");

    /// <summary>vc_gliders' Cardinal Components payload: just a transient "is currently gliding"
    /// flag. Confirmed via decompiling both the source Fabric jar and the user-provided NeoForge
    /// port (minecraft/mods_neoforge/gliders-1.21.1-neoforge-1.1.8.jar).</summary>
    public static readonly CompoundSchema VcGlidersPlayerData = new("VcGlidersPlayerData");

    static PlayerDataSchema()
    {
        // 1.20.1 shape: Name (attribute id) + Base + Modifiers. Modifiers are UUID/amount/operation
        // triples with no namespaced IDs to remap, so pass through untouched.
        AttributeEntry
            .Defer("Name", "attribute ID -- container itself renames Attributes->attributes, " +
                           "Name->id, Base->base on target (§6.3.1); confirm same ID survives")
            .PassThrough("Base", "Modifiers");

        RecipeBook
            .PassThrough(
                "recipes", "toBeDisplayed", "isFilteringCraftable", "isGuiOpen",
                "isFurnaceFilteringCraftable", "isFurnaceGuiOpen",
                "isBlastingFurnaceFilteringCraftable", "isBlastingFurnaceGuiOpen",
                "isSmokerFilteringCraftable", "isSmokerGuiOpen",
                "isFarmersDelightCookingFilteringCraftable", "isFarmersDelightCookingGuiOpen");
            // "recipes" is itself a list of recipe IDs (some modded, e.g. create:*, createdeco:*)
            // that could be missing on target -- deferred as a single blob for now rather than
            // per-entry, since an unlocked-but-nonexistent recipe is cosmetic, not an item-loss risk.

        // Confirmed via decompiling the source Fabric jar and the user-provided NeoForge port
        // (minecraft/mods_neoforge/gliders-1.21.1-neoforge-1.1.8.jar):
        //  - Namespace UNCHANGED: still "vc_gliders" on both sides (the mod's display name changed
        //    to "Gliders", but its modid/registered content namespace did not). No item/block rename
        //    needed for e.g. vc_gliders:paraglider_diamond -- it already resolves on target as-is.
        //  - Storage mechanism DID change: Cardinal Components (Fabric) key "vc_gliders:player_data"
        //    -> a NeoForge Attachment registered in net.venturecraft.gliders.data.neoforge.VCAttachments
        //    (fields IS_GLIDING / LIGHTNING_TIMER visible in the class's constant pool). The exact
        //    registered attachment key(s) are not yet confirmed (would need either deeper
        //    decompilation or a populated target-side reference, same method as the Contraption
        //    finding in §6.3.1) -- deferred pending that. Low priority regardless: this is transient
        //    "currently gliding" state, not persistent item/equipment data, so losing it on
        //    conversion is a cosmetic reset (not gliding on first load), not an item-loss concern.
        VcGlidersPlayerData
            .PassThrough("is_gliding", "lightningTimer");

        Root
            .PassThrough(
                "DeathTime", "foodTickTimer", "XpTotal", "OnGround", "AbsorptionAmount", "playerGameType",
                "Invulnerable", "Dimension", "Score", "Rotation", "HurtByTimestamp", "foodSaturationLevel",
                "cpaCooldown", "Air", "foodLevel", "XpSeed", "XpLevel", "UUID", "FireType", "Motion",
                "FallDistance", "SleepTimer", "XpP", "Pos", "AABB", "Health", "HurtTime", "FallFlying",
                "Fire", "cpadidTP", "PortalCooldown", "foodExhaustionLevel", "SelectedItemSlot",
                "seenCredits", "abilities", "Brain", "warden_spawn_tracker", "DataVersion", "ShoulderEntityLeft",
                "ShoulderEntityRight", "recipeBookStates", "enteredNetherPosition", "LastDeathLocation",
                "SpawnX", "SpawnY", "SpawnZ", "SpawnAngle", "SpawnDimension", "SpawnForced",
                "Railways_DataVersion",
                // scoreboard tags; a weapon-mod's own numeric state (mod/origin not researched, no ID content)
                "Tags", "MachineGunState")
            .RecurseList("Attributes", AttributeEntry)
            .RecurseList("Inventory", ItemSchemas.ItemStack)
            .RecurseList("EnderItems", ItemSchemas.ItemStack)
            .RecurseList("ActiveEffects", ItemSchemas.MobEffectEntry)
            .Recurse("recipeBook", RecipeBook)
            // NOT a sibling of cardinal_components -- confirmed by direct inspection that
            // "trinkets:trinkets" is always nested *inside* cardinal_components (Trinkets stores its
            // inventory via the Cardinal Components API, alongside vc_gliders/showmeyourskin's own
            // component keys). A prior version of this schema wrongly registered it as a top-level
            // Root key, which meant it silently never fired.
            // Transform (not Handle) since migrating trinkets:trinkets to Curios needs to write a new
            // sibling "NeoForgeData" key on the player root, not just report on cardinal_components
            // itself -- see TrinketsToCuriosMigration.
            .Transform("cardinal_components", TrinketsToCuriosMigration.HandleCardinalComponents)
            .Defer("pehkui:scale_data_types", "another Fabric-only side-data attachment (Pehkui), same migration concern as cardinal_components")
            .Defer("ForgeData", "legacy Forge compatibility data present in a Quilt world (unexpected -- needs research on origin/necessity)")
            .Defer("RootVehicle", "player was riding an entity when saved; contains a nested entity (no EntitySchema built yet)");
    }
}
