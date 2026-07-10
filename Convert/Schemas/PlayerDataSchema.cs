namespace McWorldConverter.Convert.Schemas;

/// <summary>A <c>playerdata/*.dat</c> file's root compound (also used for level.dat's singleplayer
/// <c>Player</c> field, which shares this shape). Field list from CLAUDE.md §2's direct inspection.</summary>
public static class PlayerDataSchema
{
    public static readonly CompoundSchema AttributeEntry = new("AttributeEntry");
    public static readonly CompoundSchema RecipeBook = new("RecipeBook");
    public static readonly CompoundSchema Root = new("PlayerData");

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
                "Railways_DataVersion")
            .RecurseList("Attributes", AttributeEntry)
            .RecurseList("Inventory", ItemSchemas.ItemStack)
            .RecurseList("EnderItems", ItemSchemas.ItemStack)
            .Recurse("recipeBook", RecipeBook)
            .Defer("trinkets:trinkets", "Fabric-only container; needs migration to Curios NBT (§4, §5)")
            .Defer("cardinal_components", "Fabric-only side data; needs migration to neoforge:attachments (§4, §5, §6.3.1)")
            .Defer("pehkui:scale_data_types", "another Fabric-only side-data attachment (Pehkui), same migration concern as cardinal_components")
            .Defer("ForgeData", "legacy Forge compatibility data present in a Quilt world (unexpected -- needs research on origin/necessity)")
            .Defer("RootVehicle", "player was riding an entity when saved; contains a nested entity (no EntitySchema built yet)");
    }
}
