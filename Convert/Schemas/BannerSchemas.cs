using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// morebannerfeatures (source-only Fabric mod, minecraft/mods/morebannerfeatures-1.2.0-1.20.jar) mixes
/// a non-vanilla "hanging" blockstate property into vanilla's own banner block, letting a standing
/// banner be placed on the underside of a block (a "ceiling banner"). It has no NeoForge port anywhere
/// in mods_neoforge, including Connector's jar-in-jar cache, so vanilla's own banner block on the
/// target simply doesn't recognize "hanging" and silently drops it on load -- every ceiling banner
/// reverts to a normal standing orientation (task #58).
///
/// The user found the real replacement: "amendments" (already added to mods_neoforge for
/// amendments:skull_pile, task #59) ships its own dedicated ceiling banner block,
/// "amendments:ceiling_banner_&lt;color&gt;" -- one block per vanilla DyeColor, confirmed via the jar's
/// own blockstate/tag assets -- sharing a single block-entity type "amendments:ceiling_banner"
/// (confirmed via bytecode: CeilingBannerBlockTile extends vanilla's own BannerBlockEntity directly
/// with no save/load override, registered under regTile("ceiling_banner", ...) -- same Patterns/etc.
/// shape as any other banner, no componentization needed).
///
/// This needs two coordinated rewrites rather than a plain Substitutions.BlockAndItemIds entry:
/// <list type="bullet">
/// <item>The mapping is CONDITIONAL -- only a standing banner with Properties.hanging == "true"
/// converts; hanging == "false" (the overwhelming majority, since the mixin stamps this property onto
/// every banner) stays an ordinary standing banner.</item>
/// <item>The block entity's own "id" field carries no color/hanging information at all -- it has to be
/// cross-referenced against the actual block at its own x/y/z (via <see cref="ChunkBlockLookup"/>),
/// which the generic <see cref="ChunkSchema.BlockEntity"/> schema (reused for contraption-captured
/// blocks, Create machines, etc. with no chunk context at all) can't do on its own.</item>
/// </list>
///
/// Confirmed via decompile of CeilingBannerBlock.class: the target block's own blockstate has FACING
/// (a 4-way horizontal DirectionProperty) and ATTACHED (a Boolean, recomputed from the block above at
/// placement/shape-update time), NOT vanilla's 16-way "rotation" property. Source rotation is mapped to
/// the nearest of the 4 cardinal directions -- an inherently lossy, best-effort conversion (rotation 0 =
/// due south, matching vanilla's own sign/banner rotation convention). ATTACHED is left at the block's
/// registered default (false) since correctly deriving it needs the actual neighbor block, not
/// available from a banner's own palette entry in isolation -- matches how Minecraft itself recomputes
/// update-shape-dependent properties from live world state rather than trusting a stored value in
/// similar cases.
/// </summary>
public static class BannerSchemas
{
    /// <summary>Vanilla's 16 DyeColor names, in the exact string form both the source
    /// "minecraft:&lt;color&gt;_banner" id and the target "amendments:ceiling_banner_&lt;color&gt;" id use.</summary>
    private static readonly string[] DyeColors =
    {
        "white", "orange", "magenta", "light_blue", "yellow", "lime", "pink", "gray",
        "light_gray", "cyan", "purple", "blue", "brown", "green", "red", "black",
    };

    private const string CeilingBannerBlockEntityId = "amendments:ceiling_banner";

    internal static bool IsStandingBannerName(string name, out string color)
    {
        color = "";
        const string prefix = "minecraft:";
        const string suffix = "_banner";
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal))
            return false;
        string candidate = name[prefix.Length..^suffix.Length];
        if (Array.IndexOf(DyeColors, candidate) < 0) return false;
        color = candidate;
        return true;
    }

    private static bool IsCeilingBannerName(string name) =>
        name.StartsWith("amendments:ceiling_banner_", StringComparison.Ordinal);

    /// <summary>
    /// Vanilla's own legacy 2/3-letter banner pattern code -&gt; namespaced 1.21.1 pattern id map,
    /// extracted verbatim from the real DataFixerUpper fixer
    /// (<c>net.minecraft.util.datafix.fixes.BannerPatternFormatFix</c>, decompiled from
    /// <c>java/elytraslot/neoforge/build/moddev/artifacts/neoforge-21.1.1-minecraft-merged.jar</c>).
    /// That fixer is a <c>NamedEntityFix</c> keyed to <c>References.BLOCK_ENTITY, "minecraft:banner"</c>
    /// -- it only fires for a block entity whose id is still exactly "minecraft:banner" at the point
    /// DFU runs (Phase 2). Since we rewrite ceiling banners to "amendments:ceiling_banner" in Phase 1
    /// (before DFU ever sees them), that fixer would never apply to them -- so this project has to
    /// perform the identical conversion itself, proactively, for ceiling banners specifically. Ordinary
    /// standing/wall banners keep the id "minecraft:banner" and are correctly left to DFU unchanged
    /// (their "Patterns" field is still PassThrough'd in <see cref="ChunkSchema.BlockEntity"/>).
    /// </summary>
    internal static readonly Dictionary<string, string> PatternIdMap = new()
    {
        ["b"] = "minecraft:base",
        ["bl"] = "minecraft:square_bottom_left",
        ["br"] = "minecraft:square_bottom_right",
        ["tl"] = "minecraft:square_top_left",
        ["tr"] = "minecraft:square_top_right",
        ["bs"] = "minecraft:stripe_bottom",
        ["ts"] = "minecraft:stripe_top",
        ["ls"] = "minecraft:stripe_left",
        ["rs"] = "minecraft:stripe_right",
        ["cs"] = "minecraft:stripe_center",
        ["ms"] = "minecraft:stripe_middle",
        ["drs"] = "minecraft:stripe_downright",
        ["dls"] = "minecraft:stripe_downleft",
        ["ss"] = "minecraft:small_stripes",
        ["cr"] = "minecraft:cross",
        ["sc"] = "minecraft:straight_cross",
        ["bt"] = "minecraft:triangle_bottom",
        ["tt"] = "minecraft:triangle_top",
        ["bts"] = "minecraft:triangles_bottom",
        ["tts"] = "minecraft:triangles_top",
        ["ld"] = "minecraft:diagonal_left",
        ["rd"] = "minecraft:diagonal_up_right",
        ["lud"] = "minecraft:diagonal_up_left",
        ["rud"] = "minecraft:diagonal_right",
        ["mc"] = "minecraft:circle",
        ["mr"] = "minecraft:rhombus",
        ["vh"] = "minecraft:half_vertical",
        ["hh"] = "minecraft:half_horizontal",
        ["vhr"] = "minecraft:half_vertical_right",
        ["hhb"] = "minecraft:half_horizontal_bottom",
        ["bo"] = "minecraft:border",
        ["cbo"] = "minecraft:curly_border",
        ["gra"] = "minecraft:gradient",
        ["gru"] = "minecraft:gradient_up",
        ["bri"] = "minecraft:bricks",
        ["glb"] = "minecraft:globe",
        ["cre"] = "minecraft:creeper",
        ["sku"] = "minecraft:skull",
        ["flo"] = "minecraft:flower",
        ["moj"] = "minecraft:mojang",
        ["pig"] = "minecraft:piglin",
    };

    /// <summary>Vanilla's legacy numeric dye-color id (0-15) -&gt; lowercase DyeColor name, extracted
    /// verbatim from the real <c>BannerPatternFormatFix.fixColor</c> (same source as
    /// <see cref="PatternIdMap"/>).</summary>
    internal static string FixColor(int color) => color switch
    {
        1 => "orange",
        2 => "magenta",
        3 => "light_blue",
        4 => "yellow",
        5 => "lime",
        6 => "pink",
        7 => "gray",
        8 => "light_gray",
        9 => "cyan",
        10 => "purple",
        11 => "blue",
        12 => "brown",
        13 => "green",
        14 => "red",
        15 => "black",
        _ => "white",
    };

    /// <summary>
    /// Proactively performs the exact conversion <c>BannerPatternFormatFix</c> would have (see
    /// <see cref="PatternIdMap"/>'s doc comment for why DFU itself won't): old
    /// <c>Patterns: [{Color: Int, Pattern: String}]</c> -&gt; new
    /// <c>patterns: [{color: String, pattern: String}]</c>, with a legacy pattern code mapped through
    /// <see cref="PatternIdMap"/> (falling back to the raw string unchanged if not found, matching the
    /// real fixer's own <c>getOrDefault</c> fallback -- e.g. an already-namespaced id from a datapack-
    /// registered custom pattern). No-ops if "Patterns" isn't present (an unpatterned banner).
    /// </summary>
    private static void ConvertPatterns(CompoundTag entity, string path, ConversionContext ctx)
    {
        if (entity.Get<ListTag>("Patterns") is not { } oldPatterns) return;

        var newPatterns = new ListTag(null, NbtTagType.Compound);
        foreach (NbtTag item in oldPatterns)
        {
            if (item is not CompoundTag layer) { ctx.ReportUnknown($"{path}/Patterns[]", item); continue; }

            string oldPattern = layer.Get<StringTag>("Pattern")?.Value ?? "";
            string newPattern = PatternIdMap.GetValueOrDefault(oldPattern, oldPattern);
            int color = layer.Get<IntTag>("Color")?.Value ?? 0;

            newPatterns.Add(new CompoundTag(null)
            {
                ["pattern"] = new StringTag("pattern", newPattern),
                ["color"] = new StringTag("color", FixColor(color)),
            });
        }

        entity["patterns"] = newPatterns;
        entity.Remove("Patterns");
        ctx.ReportSubstituted($"{path}/Patterns", "Patterns[]{Color,Pattern} (1.20.1 shape)", "patterns[]{color,pattern} (1.21.1 shape)");
    }

    /// <summary>Nearest of the 4 horizontal directions to a vanilla 0-15 banner "rotation" value.
    /// Rotation 0 = due south, each unit = 22.5 degrees clockwise (vanilla convention).</summary>
    private static string RotationToFacing(int rotation) =>
        ((rotation + 2) / 4 % 4) switch
        {
            0 => "south",
            1 => "west",
            2 => "north",
            _ => "east",
        };

    /// <summary>
    /// Registered on <see cref="ChunkSchema.BlockPaletteEntry"/>'s "Name" key in place of a plain
    /// <c>Substitute(..., Substitutions.BlockAndItemIds, ...)</c>: a standing banner with
    /// Properties.hanging == "true" gets the full ceiling-banner rewrite (Name + Properties, in place,
    /// since a palette entry is a shared object for every position using that exact blockstate); every
    /// other block id -- including a standing banner with hanging == "false" -- falls through to the
    /// same generic dictionary-substitution behavior CompoundSchema.Substitute already provides.
    /// </summary>
    public static void DispatchBlockPaletteEntryName(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is StringTag banner &&
            IsStandingBannerName(banner.Value, out string color) &&
            parent.Get<CompoundTag>("Properties") is { } properties &&
            properties.Get<StringTag>("hanging")?.Value == "true")
        {
            string oldName = banner.Value;
            string newName = $"amendments:ceiling_banner_{color}";
            parent[key] = new StringTag(key, newName);

            int rotation = int.TryParse(properties.Get<StringTag>("rotation")?.Value, out int r) ? r : 0;
            properties.Remove("hanging");
            properties.Remove("rotation");
            properties["facing"] = new StringTag("facing", RotationToFacing(rotation));

            ctx.ReportSubstituted(path, oldName, newName);
            return;
        }

        if (parent[key] is StringTag st && Substitutions.BlockAndItemIds.TryGetValue(st.Value, out string? replacement))
        {
            parent[key] = new StringTag(key, replacement);
            ctx.ReportSubstituted(path, st.Value, replacement);
        }
        else
        {
            ctx.Defer(path, parent[key], "block ID needs target-existence check (§6.3)");
        }
    }

    /// <summary>
    /// Registered on <see cref="ChunkSchema"/>'s Root in place of a plain
    /// <c>RecurseList("block_entities", BlockEntity)</c>: runs the ordinary per-entity walk first (every
    /// existing substitution/item-handling behavior is unaffected), then for any block entity whose id
    /// is a banner, cross-references its own x/y/z against the chunk's decoded block palette
    /// (<see cref="ChunkBlockLookup"/>) to find the ACTUAL block there. Checked against both the
    /// pre-rewrite shape (Name + hanging == "true", in case "sections" hasn't been walked yet by this
    /// point in Root's own key iteration) and the post-rewrite shape (Name starts with
    /// "amendments:ceiling_banner_", in case it has already run) -- CompoundSchema.Apply's key
    /// iteration order isn't something this code should depend on either way.
    /// </summary>
    public static void DispatchBlockEntities(CompoundTag chunkRoot, string key, string path, ConversionContext ctx)
    {
        if (chunkRoot[key] is not ListTag list) { ctx.ReportUnknown(path, chunkRoot[key]); return; }

        var entities = new List<CompoundTag>();
        int i = 0;
        foreach (NbtTag item in list)
        {
            if (item is CompoundTag ct) { ChunkSchema.BlockEntity.Apply(ct, $"{path}[{i}]", ctx); entities.Add(ct); }
            else ctx.ReportUnknown($"{path}[{i}]", item);
            i++;
        }
        ctx.MarkHandled();

        if (!entities.Any(e => e.Get<StringTag>("id")?.Value == "minecraft:banner")) return;

        Dictionary<(int X, int Y, int Z), (string Name, CompoundTag? Properties)>? blocks = null;
        foreach (CompoundTag entity in entities)
        {
            if (entity.Get<StringTag>("id")?.Value != "minecraft:banner") continue;

            blocks ??= ChunkBlockLookup.Decode(chunkRoot);
            int x = entity.Get<IntTag>("x")?.Value ?? 0;
            int y = entity.Get<IntTag>("y")?.Value ?? 0;
            int z = entity.Get<IntTag>("z")?.Value ?? 0;
            if (!blocks.TryGetValue((x, y, z), out var block)) continue;

            bool isCeiling = IsCeilingBannerName(block.Name) ||
                              (IsStandingBannerName(block.Name, out _) &&
                               block.Properties?.Get<StringTag>("hanging")?.Value == "true");
            if (!isCeiling) continue;

            string oldId = entity.Get<StringTag>("id")!.Value;
            entity["id"] = new StringTag("id", CeilingBannerBlockEntityId);
            ctx.ReportSubstituted($"{path}[]/id", oldId, CeilingBannerBlockEntityId);
            ConvertPatterns(entity, $"{path}[]", ctx);
        }
    }
}
