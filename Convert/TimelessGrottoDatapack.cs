namespace McWorldConverter.Convert;

/// <summary>
/// Restores <c>snifferplus:timeless_grotto</c> -- a real, data-driven-only biome that has 704 real
/// occurrences in the source world (confirmed via a full <c>find-block</c> scan: all
/// <c>axis=x</c>/<c>axis=z</c> otherside_portal-adjacent caves aside, this is a completely separate,
/// unrelated finding) but is absent from the target's own <c>snifferplus-Fabric-1.21.1-1.0.0.jar</c>.
///
/// Root-caused via <c>java/Hellions-Sniffer-Plus</c>'s own git history (branch <c>origin/1.21</c>):
/// commit <c>4bbae0c</c> ("Game launches, registry crash on world create") was followed immediately by
/// <c>ecaea71</c> ("Fix world create crash, remove Timeless Grotto"), which deleted the biome's JSON
/// files, its registration class, AND <c>MixinOverworldBiomeBuilder</c> -- a Java mixin injecting the
/// biome into vanilla's <c>OverworldBiomeBuilder.addUndergroundBiomes</c> for climate-parameter-based
/// placement into brand-new chunks. That mixin is what crashed on 1.21 (the same
/// <c>OverworldBiomeBuilder</c>/<c>OverworldBiomeParameters</c> class already found heavily
/// restructured during the Aurora's Decorations port, java/CLAUDE.md §3e) -- rather than fix the mixin,
/// the developer just deleted the whole biome. The target jar's lang file still ships
/// <c>"biome.snifferplus.timeless_grotto": "Timeless Grotto"</c>, confirming this was a rushed cleanup,
/// not a deliberate feature removal.
///
/// That mixin only matters for placing the biome into NEW chunks -- irrelevant to us, since every
/// Timeless Grotto chunk in the source world is already fully generated. We only need the biome ID to
/// resolve to a real registered biome so already-generated chunks referencing it load correctly
/// (fog/sky/water color, ambient sound, mob spawning) -- which a plain datapack CAN do, entirely via
/// data, without touching the crash-causing mixin at all. New Timeless Grotto chunks won't generate at
/// the edges of the map without the mixin's climate-placement logic, but "no new chunks of this biome"
/// is a strictly better outcome than "existing chunks fail to resolve their own biome ID."
///
/// Extracted directly from <c>java/Hellions-Sniffer-Plus</c>'s <c>Common/src/main/resources/data/
/// snifferplus/worldgen/</c> (the last commit before <c>ecaea71</c> deleted them) -- 1 biome + 3 of 4
/// configured/placed feature pairs the biome references (the 4th, <c>stone_pine_tree</c>'s own
/// <c>configured_feature</c>, already ships in the target jar; only its <c>placed_feature</c> is
/// missing). Confirmed every block referenced (<c>ivy_body</c>/<c>ivy_head</c>,
/// <c>fiddlefern</c>/<c>tall_fiddlefern</c>, <c>stone_pine_sapling</c>/<c>log</c>/<c>leaves</c>) exists
/// on target via its blockstates/loot tables, and every feature TYPE used (<c>block_column</c>,
/// <c>simple_block</c>, <c>vegetation_patch</c>, <c>tree</c>, <c>weighted_state_provider</c>, etc.) is
/// pure vanilla mechanics -- no custom Java feature code needed anywhere.
///
/// One real porting fix applied while copying: the source files are 1.20.1-shaped
/// <c>IntProvider</c>s (<c>{"type": "minecraft:uniform", "value": {"min_inclusive": X,
/// "max_inclusive": Y}}</c>) -- confirmed via the real <c>UniformInt</c>/<c>WeightedListInt</c> codecs
/// (<c>java/neoforge-1.21.1-mojmap-sources</c>) that 1.21.1 flattens these fields directly onto the
/// type object, no <c>"value"</c> wrapper (the exact same shape change already documented for More
/// Geodes, java/CLAUDE.md §1b). <c>HeightProvider</c> fields (the placed features' own "height" key)
/// were already flat in the source and needed no change. Fixed in 6 places across 2 files
/// (<c>ivy.json</c>'s 3 weighted_list distribution entries + its own "values" field,
/// <c>timeless_grotto_moss_patch.json</c>'s "xz_radius", <c>placed_feature/stone_pine_tree.json</c>'s
/// "count").
///
/// A second real bug, caught on the first live world-load attempt (a hard, world-load-aborting
/// registry error, not a recoverable per-chunk warning -- <c>IllegalStateException: Unbound values in
/// registry ... [snifferplus:timeless_grotto_vegetation]</c>, cascading from
/// <c>configured_feature/timeless_grotto_vegetation.json</c> failing to parse at all):
/// <c>timeless_grotto_vegetation</c>'s own <c>weighted_state_provider</c> still referenced the source
/// mod's own 1.20.1-era <c>"minecraft:grass"</c> block id verbatim -- exactly the real vanilla block
/// rename this project's own <see cref="Substitutions.BlockAndItemIds"/> table already knows about
/// (<c>minecraft:grass</c> -&gt; <c>minecraft:short_grass</c>, DFU's own <c>ItemRenameFix</c>/
/// <c>BlockRenameFix</c> at schema197/DV 3692) -- just missed here because this file's content was
/// copied from the mod's own source JSON rather than routed through that substitution table. Fixed
/// directly (no cross-reference to the table needed, since this is a fixed literal, not something a
/// converted world could ever reference under the old id). Cross-checked every other block/entity id
/// this datapack references against the real target registry dump
/// (<c>logs/registry_dump_1211.txt</c>) before considering this done, not just the one id that
/// happened to crash first.
/// </summary>
public static class TimelessGrottoDatapack
{
    private const string PackName = "mcworldconverter_timeless_grotto";

    private const string PackMcmeta = """
        {
          "pack": {
            "pack_format": 48,
            "description": "McWorldConverter: restores snifferplus:timeless_grotto biome data missing from the target port (java/Hellions-Sniffer-Plus commit ecaea71)"
          }
        }
        """;

    private const string BiomeTimelessGrotto = """
        {
          "temperature": 0.5,
          "downfall": 0.5,
          "has_precipitation": true,
          "effects": {
            "sky_color": 8103167,
            "fog_color": 12638463,
            "water_color": 4159204,
            "water_fog_color": 329011,
            "grass_color": 277773,
            "mood_sound": {
              "sound": "minecraft:ambient.cave",
              "tick_delay": 6000,
              "block_search_extent": 8,
              "offset": 2
            },
            "music": {
              "sound": "minecraft:music.overworld.lush_caves",
              "min_delay": 12000,
              "max_delay": 24000,
              "replace_current_music": false
            }
          },
          "spawners": {
            "ambient": [
              { "type": "minecraft:bat", "weight": 10, "minCount": 8, "maxCount": 8 }
            ],
            "axolotls": [],
            "creature": [
              { "type": "minecraft:sniffer", "weight": 500, "minCount": 1, "maxCount": 2 }
            ],
            "misc": [],
            "monster": [
              { "type": "minecraft:spider", "weight": 100, "minCount": 4, "maxCount": 4 },
              { "type": "minecraft:zombie", "weight": 95, "minCount": 4, "maxCount": 4 },
              { "type": "minecraft:zombie_villager", "weight": 5, "minCount": 1, "maxCount": 1 },
              { "type": "minecraft:skeleton", "weight": 100, "minCount": 4, "maxCount": 4 },
              { "type": "minecraft:creeper", "weight": 100, "minCount": 4, "maxCount": 4 },
              { "type": "minecraft:slime", "weight": 100, "minCount": 4, "maxCount": 4 },
              { "type": "minecraft:enderman", "weight": 10, "minCount": 1, "maxCount": 4 },
              { "type": "minecraft:witch", "weight": 5, "minCount": 1, "maxCount": 1 }
            ],
            "underground_water_creature": [],
            "water_ambient": [],
            "water_creature": []
          },
          "spawn_costs": {},
          "carvers": {
            "air": ["minecraft:cave", "minecraft:cave_extra_underground", "minecraft:canyon"]
          },
          "features": [
            [],
            ["minecraft:lake_lava_underground", "minecraft:lake_lava_surface"],
            ["minecraft:amethyst_geode"],
            ["minecraft:monster_room", "minecraft:monster_room_deep"],
            [],
            [],
            [
              "minecraft:ore_dirt", "minecraft:ore_gravel", "minecraft:ore_granite_upper",
              "minecraft:ore_granite_lower", "minecraft:ore_diorite_upper", "minecraft:ore_diorite_lower",
              "minecraft:ore_andesite_upper", "minecraft:ore_andesite_lower", "minecraft:ore_tuff",
              "minecraft:ore_coal_upper", "minecraft:ore_coal_lower", "minecraft:ore_iron_upper",
              "minecraft:ore_iron_middle", "minecraft:ore_iron_small", "minecraft:ore_gold",
              "minecraft:ore_gold_lower", "minecraft:ore_redstone", "minecraft:ore_redstone_lower",
              "minecraft:ore_diamond", "minecraft:ore_diamond_large", "minecraft:ore_diamond_buried",
              "minecraft:ore_lapis", "minecraft:ore_lapis_buried", "minecraft:ore_copper",
              "minecraft:underwater_magma", "minecraft:disk_sand", "minecraft:disk_gravel"
            ],
            [],
            ["minecraft:spring_water", "minecraft:spring_lava"],
            [
              "minecraft:glow_lichen", "minecraft:patch_tall_grass_2", "snifferplus:ivy",
              "snifferplus:timeless_grotto_vegetation", "snifferplus:stone_pine_tree",
              "minecraft:classic_vines_cave_feature"
            ],
            ["minecraft:freeze_top_layer"]
          ]
        }
        """;

    // Real IntProvider fields flattened for 1.21.1 (no "value" wrapper) -- see class doc comment.
    private const string ConfiguredFeatureIvy = """
        {
          "type": "minecraft:block_column",
          "config": {
            "allowed_placement": { "type": "minecraft:matching_blocks", "blocks": "minecraft:air" },
            "direction": "down",
            "layers": [
              {
                "height": {
                  "type": "minecraft:weighted_list",
                  "distribution": [
                    { "data": { "type": "minecraft:uniform", "min_inclusive": 0, "max_inclusive": 19 }, "weight": 2 },
                    { "data": { "type": "minecraft:uniform", "min_inclusive": 0, "max_inclusive": 2 }, "weight": 3 },
                    { "data": { "type": "minecraft:uniform", "min_inclusive": 0, "max_inclusive": 6 }, "weight": 10 }
                  ]
                },
                "provider": {
                  "type": "minecraft:weighted_state_provider",
                  "entries": [
                    { "data": { "Name": "snifferplus:ivy_body" }, "weight": 1 }
                  ]
                }
              },
              {
                "height": 1,
                "provider": {
                  "type": "minecraft:randomized_int_state_provider",
                  "property": "age",
                  "source": {
                    "type": "minecraft:weighted_state_provider",
                    "entries": [
                      { "data": { "Name": "snifferplus:ivy_head", "Properties": { "age": "0" } }, "weight": 1 }
                    ]
                  },
                  "values": { "type": "minecraft:uniform", "min_inclusive": 23, "max_inclusive": 25 }
                }
              }
            ],
            "prioritize_tip": true
          }
        }
        """;

    private const string PlacedFeatureIvy = """
        {
          "feature": "snifferplus:ivy",
          "placement": [
            { "type": "minecraft:count", "count": 188 },
            { "type": "minecraft:in_square" },
            {
              "type": "minecraft:height_range",
              "height": {
                "type": "minecraft:uniform",
                "max_inclusive": { "absolute": 256 },
                "min_inclusive": { "above_bottom": 0 }
              }
            },
            {
              "type": "minecraft:environment_scan",
              "allowed_search_condition": { "type": "minecraft:matching_blocks", "blocks": "minecraft:air" },
              "direction_of_search": "up",
              "max_steps": 12,
              "target_condition": { "type": "minecraft:has_sturdy_face", "direction": "down" }
            },
            { "type": "minecraft:random_offset", "xz_spread": 0, "y_spread": -1 },
            { "type": "minecraft:biome" }
          ]
        }
        """;

    private const string ConfiguredFeatureTimelessGrottoVegetation = """
        {
          "type": "minecraft:simple_block",
          "config": {
            "to_place": {
              "type": "minecraft:weighted_state_provider",
              "entries": [
                { "data": { "Name": "minecraft:short_grass" }, "weight": 360 },
                { "data": { "Name": "minecraft:tall_grass", "Properties": { "half": "lower" } }, "weight": 90 },
                { "data": { "Name": "snifferplus:fiddlefern" }, "weight": 3 },
                { "data": { "Name": "snifferplus:tall_fiddlefern", "Properties": { "half": "lower" } }, "weight": 2 },
                { "data": { "Name": "minecraft:pitcher_plant", "Properties": { "half": "lower" } }, "weight": 1 },
                { "data": { "Name": "minecraft:torchflower" }, "weight": 1 },
                { "data": { "Name": "snifferplus:stone_pine_sapling" }, "weight": 1 }
              ]
            }
          }
        }
        """;

    private const string ConfiguredFeatureTimelessGrottoMossPatch = """
        {
          "type": "minecraft:vegetation_patch",
          "config": {
            "depth": 1,
            "extra_bottom_block_chance": 0.0,
            "extra_edge_column_chance": 0.3,
            "ground_state": { "type": "minecraft:simple_state_provider", "state": { "Name": "minecraft:grass_block" } },
            "replaceable": "#minecraft:moss_replaceable",
            "surface": "floor",
            "vegetation_chance": 0.4,
            "vegetation_feature": { "feature": "snifferplus:timeless_grotto_vegetation", "placement": [] },
            "vertical_range": 5,
            "xz_radius": { "type": "minecraft:uniform", "min_inclusive": 4, "max_inclusive": 7 }
          }
        }
        """;

    private const string PlacedFeatureTimelessGrottoVegetation = """
        {
          "feature": "snifferplus:timeless_grotto_moss_patch",
          "placement": [
            { "type": "minecraft:count", "count": 125 },
            { "type": "minecraft:in_square" },
            {
              "type": "minecraft:height_range",
              "height": {
                "type": "minecraft:uniform",
                "max_inclusive": { "absolute": 256 },
                "min_inclusive": { "above_bottom": 0 }
              }
            },
            {
              "type": "minecraft:environment_scan",
              "allowed_search_condition": { "type": "minecraft:matching_blocks", "blocks": "minecraft:air" },
              "direction_of_search": "down",
              "max_steps": 12,
              "target_condition": { "type": "minecraft:solid" }
            },
            { "type": "minecraft:random_offset", "xz_spread": 0, "y_spread": 1 },
            { "type": "minecraft:biome" }
          ]
        }
        """;

    private const string PlacedFeatureStonePineTree = """
        {
          "feature": "snifferplus:stone_pine_tree",
          "placement": [
            { "type": "minecraft:count", "count": { "type": "minecraft:uniform", "min_inclusive": 15, "max_inclusive": 40 } },
            { "type": "minecraft:in_square" },
            {
              "type": "minecraft:height_range",
              "height": {
                "type": "minecraft:uniform",
                "max_inclusive": { "absolute": 256 },
                "min_inclusive": { "above_bottom": 0 }
              }
            },
            {
              "type": "minecraft:environment_scan",
              "allowed_search_condition": { "type": "minecraft:matching_blocks", "blocks": "minecraft:air" },
              "direction_of_search": "down",
              "max_steps": 12,
              "target_condition": { "type": "minecraft:solid" }
            },
            { "type": "minecraft:random_offset", "xz_spread": 0, "y_spread": 1 },
            { "type": "minecraft:biome" }
          ]
        }
        """;

    /// <summary>Folder name recorded in level.dat's DataPacks.Enabled ("file/&lt;name&gt;", matching
    /// this world's own existing folder-based datapack convention).</summary>
    public static string EnabledEntry => $"file/{PackName}";

    public static void WriteTo(string outputWorldPath)
    {
        string root = Path.Combine(outputWorldPath, "datapacks", PackName);
        string worldgen = Path.Combine(root, "data", "snifferplus", "worldgen");

        WriteFile(Path.Combine(root, "pack.mcmeta"), PackMcmeta);
        WriteFile(Path.Combine(worldgen, "biome", "timeless_grotto.json"), BiomeTimelessGrotto);
        WriteFile(Path.Combine(worldgen, "configured_feature", "ivy.json"), ConfiguredFeatureIvy);
        WriteFile(Path.Combine(worldgen, "configured_feature", "timeless_grotto_vegetation.json"), ConfiguredFeatureTimelessGrottoVegetation);
        WriteFile(Path.Combine(worldgen, "configured_feature", "timeless_grotto_moss_patch.json"), ConfiguredFeatureTimelessGrottoMossPatch);
        WriteFile(Path.Combine(worldgen, "placed_feature", "ivy.json"), PlacedFeatureIvy);
        WriteFile(Path.Combine(worldgen, "placed_feature", "timeless_grotto_vegetation.json"), PlacedFeatureTimelessGrottoVegetation);
        WriteFile(Path.Combine(worldgen, "placed_feature", "stone_pine_tree.json"), PlacedFeatureStonePineTree);
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
