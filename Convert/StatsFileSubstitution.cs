using System.Text.Json.Nodes;

namespace McWorldConverter.Convert;

/// <summary>
/// <c>world/stats/&lt;uuid&gt;.json</c> -- per-player stat counters -- was, until now, byte-copied
/// through completely untouched by <see cref="WorldConverter"/> (CLAUDE.md §6.5.28): every §4a
/// substitution this project has ever made (disenchanter, easy_npc_wand, niftycarts, brewinandchewin,
/// villager-hats, sootychimneys, farmersrespite's brew-strength renames, ...) left the OLD id sitting
/// in every player's stats file as a stray "Don't know what X is" WARN on load. Cosmetic (a stat
/// counter, not a real item -- nothing here can be lost the way an ItemStack in a container can), but
/// the user asked for it to be ported too, not just left stale.
/// <para/>
/// Plain JSON, not NBT -- a genuinely different file format from everything else this project touches,
/// confirmed via direct inspection: <c>{ "stats": { "&lt;category&gt;": { "&lt;id&gt;": count, ... },
/// ... }, "DataVersion": ... }</c>. The category keys match vanilla's own <c>net.minecraft.stats.Stats</c>
/// registry constants exactly (confirmed against a real stats file): "minecraft:mined"/"broken"/
/// "crafted"/"used"/"picked_up"/"dropped" hold block/item ids, "minecraft:killed"/"killed_by" hold
/// entity ids, and "minecraft:custom" holds fixed stat-type keys (e.g. "minecraft:play_time") that are
/// NOT registry references at all -- left completely untouched, both because substituting them would be
/// wrong and because nothing in <see cref="Substitutions"/> could ever collide with one of those names.
/// <para/>
/// No fail-closed abort gate here, unlike every NBT schema in this project: an id with no known
/// substitution simply stays as-is (the target will just not recognize that one stat key, the same
/// harmless noise already characterized in CLAUDE.md §6.5.2/§6.5.28) rather than blocking the whole
/// conversion -- there is no item/block here that could be silently lost, only a counter that might
/// read zero for a renamed id until the substitution below teaches it the new name.
/// </summary>
public static class StatsFileSubstitution
{
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> MappingByCategory = new()
    {
        ["minecraft:mined"] = Substitutions.BlockAndItemIds,
        ["minecraft:broken"] = Substitutions.BlockAndItemIds,
        ["minecraft:crafted"] = Substitutions.BlockAndItemIds,
        ["minecraft:used"] = Substitutions.BlockAndItemIds,
        ["minecraft:picked_up"] = Substitutions.BlockAndItemIds,
        ["minecraft:dropped"] = Substitutions.BlockAndItemIds,
        ["minecraft:killed"] = Substitutions.EntityIds,
        ["minecraft:killed_by"] = Substitutions.EntityIds,
        // "minecraft:custom" deliberately absent -- not a registry-id category, see class doc comment.
    };

    /// <summary>Rewrites every stat category's known-stale ids in place. Returns true if anything
    /// changed, so the caller can skip rewriting an already-byte-copied, untouched file.</summary>
    public static bool Substitute(JsonNode root, string path, ConversionContext ctx)
    {
        if (root["stats"] is not JsonObject stats) return false;

        bool changed = false;
        foreach ((string category, JsonNode? categoryNode) in stats.ToArray())
        {
            if (categoryNode is not JsonObject categoryObj) continue;
            if (!MappingByCategory.TryGetValue(category, out IReadOnlyDictionary<string, string>? mapping)) continue;

            foreach ((string id, JsonNode? countNode) in categoryObj.ToArray())
            {
                if (countNode is null || !mapping.TryGetValue(id, out string? replacement)) continue;

                long count = countNode.GetValue<long>();
                categoryObj.Remove(id);
                long existing = categoryObj.TryGetPropertyValue(replacement, out JsonNode? existingNode) && existingNode is not null
                    ? existingNode.GetValue<long>() : 0;
                categoryObj[replacement] = existing + count;

                changed = true;
                ctx.ReportSubstituted($"{path}/stats/{category}", id, replacement);
            }
        }

        return changed;
    }
}
