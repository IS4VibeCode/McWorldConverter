using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// Schemas for the small <c>world/data/*.dat</c> files besides <c>create_tracks.dat</c> (its own
/// dedicated <see cref="CreateTracksSchema"/>) -- previously entirely unvalidated (CLAUDE.md
/// §6.5/§6.5.21's audit). Surveyed one by one via <c>dump-file</c>: none of them hold any item-stack
/// content (unlike keg-style block entities or player inventories), but several carry namespaced/
/// data-driven ids that need the same target-existence-check discipline as everywhere else in this
/// project, so each gets a real schema rather than a blind copy.
/// </summary>
public static class WorldDataSchemas
{
    public static readonly CompoundSchema AccumulativeData = new("AccumulativeData");
    public static readonly CompoundSchema AccumulativeDataEntry = new("AccumulativeDataEntry");
    public static readonly CompoundSchema CardinalWorldComponents = new("CardinalWorldComponents");
    public static readonly CompoundSchema Chunks = new("Chunks");
    public static readonly CompoundSchema ForgeForcedEntry = new("ForgeForcedEntry");
    public static readonly CompoundSchema ModForcedEntry = new("ModForcedEntry");
    public static readonly CompoundSchema TickingBlockEntry = new("TickingBlockEntry");
    public static readonly CompoundSchema CustomPortalApi = new("CustomPortalApi");
    public static readonly CompoundSchema PortalLink = new("PortalLink");
    public static readonly CompoundSchema PortalLinkTarget = new("PortalLinkTarget");
    public static readonly CompoundSchema IdCounts = new("IdCounts");
    public static readonly CompoundSchema MfixStrongholds = new("MfixStrongholds");
    public static readonly CompoundSchema NiftyCarts = new("NiftyCarts");
    public static readonly CompoundSchema Raids = new("Raids");
    public static readonly CompoundSchema RaidEntry = new("RaidEntry");
    public static readonly CompoundSchema RitchiesProjectileLibChunkManager = new("RitchiesProjectileLibChunkManager");
    public static readonly CompoundSchema Scoreboard = new("Scoreboard");
    public static readonly CompoundSchema ScoreboardTeam = new("ScoreboardTeam");
    public static readonly CompoundSchema ScoreboardObjective = new("ScoreboardObjective");
    public static readonly CompoundSchema PlayerScoreEntry = new("PlayerScoreEntry");
    public static readonly CompoundSchema RandomSequenceEntry = new("RandomSequenceEntry");
    public static readonly CompoundSchema CommandStorage = new("CommandStorage");

    // Every world/data/*.dat file wraps its real content in {DataVersion, data: <...>} (CLAUDE.md
    // §6.3.1) -- these are the actual per-file root schemas ConversionRunner/WorldConverter apply,
    // each just PassThrough(DataVersion) + Recurse("data", the corresponding schema above).
    public static readonly CompoundSchema AccumulativeDataRoot = WrapDataFile("AccumulativeDataRoot", AccumulativeData);
    public static readonly CompoundSchema CardinalWorldComponentsRoot = WrapDataFile("CardinalWorldComponentsRoot", CardinalWorldComponents);
    public static readonly CompoundSchema ChunksRoot = WrapDataFile("ChunksRoot", Chunks);
    public static readonly CompoundSchema CustomPortalApiRoot = WrapDataFile("CustomPortalApiRoot", CustomPortalApi);
    public static readonly CompoundSchema IdCountsRoot = WrapDataFile("IdCountsRoot", IdCounts);
    public static readonly CompoundSchema MfixStrongholdsRoot = WrapDataFile("MfixStrongholdsRoot", MfixStrongholds);
    public static readonly CompoundSchema NiftyCartsRoot = WrapDataFile("NiftyCartsRoot", NiftyCarts);
    public static readonly CompoundSchema RaidsRoot = WrapDataFile("RaidsRoot", Raids);
    public static readonly CompoundSchema RitchiesProjectileLibChunkManagerRoot = WrapDataFile("RitchiesProjectileLibChunkManagerRoot", RitchiesProjectileLibChunkManager);
    public static readonly CompoundSchema ScoreboardRoot = WrapDataFile("ScoreboardRoot", Scoreboard);
    // random_sequences.dat, immersive_melodies.dat, and immersive_melodies_settings.dat all have a
    // "data" field whose OWN keys are 100% dynamic (no fixed intermediate field name the way e.g.
    // cardinal_world_components.dat's "cardinal_components" is) -- RecurseMap/Recurse both dispatch by
    // a known parent key, so a compound whose every key is itself dynamic can't be expressed through
    // either primitive chained naively (confirmed the hard way: an earlier version of this file wrote
    // ImmersiveMelodies.Handle("data", ...) as if wrapping via Recurse("data", ImmersiveMelodies) left
    // "data" to be looked up AGAIN inside the unwrapped compound -- it doesn't, Recurse already handed
    // the unwrapped compound to ImmersiveMelodies.Apply, whose real keys are song names, not "data", so
    // every real entry silently fell through to Unknown until a full-world run caught it). All three
    // are built as standalone root schemas with the dynamic-key handling written by hand instead.
    public static readonly CompoundSchema RandomSequencesRoot = BuildRandomSequencesRoot();
    public static readonly CompoundSchema ImmersiveMelodiesRoot = BuildImmersiveMelodiesRoot();
    public static readonly CompoundSchema ImmersiveMelodiesSettingsRoot = BuildImmersiveMelodiesSettingsRoot();
    public static readonly CompoundSchema CommandStorageRoot = WrapDataFile("CommandStorageRoot", CommandStorage);

    private static CompoundSchema BuildRandomSequencesRoot()
    {
        var root = new CompoundSchema("RandomSequencesRoot");
        root.PassThrough("DataVersion")
            .RecurseMap("data", RandomSequenceEntry,
                onEachKey: (v, p, c) => c.Defer(p, v, "random-sequence context id (block/entity/gameplay reference) -- orphaned harmlessly if absent on target, not a hard existence-check gate"));
        return root;
    }

    // immersive_melodies.dat: song name -> raw ByteArray (a hash/thumbnail), matching the .bin files
    // under world/data/melodies/ -- no ids at all, just opaque binary data keyed by name.
    private static CompoundSchema BuildImmersiveMelodiesRoot()
    {
        var root = new CompoundSchema("ImmersiveMelodiesRoot");
        root.PassThrough("DataVersion").Handle("data", (v, p, c) =>
        {
            if (v is not CompoundTag songs) { c.ReportUnknown(p, v); return; }
            foreach ((string songKey, NbtTag songValue) in songs)
            {
                if (songValue is ByteArrayTag) c.MarkHandled();
                else c.ReportUnknown($"{p}/<{songKey}>", songValue);
            }
        });
        return root;
    }

    // immersive_melodies_settings.dat: per-player per-song instrument volume prefs, two levels of
    // data-driven keys ("player:<name>/<song>" -> instrument id -> {instrument id: volume}) with no
    // fixed field name at either level. The instrument id (e.g. "immersive_melodies:piano") is
    // data-driven/moddable, so it's deferred; the player/song key strings are just references into
    // melodies/ (opaque .bin files), not registry ids.
    private static CompoundSchema BuildImmersiveMelodiesSettingsRoot()
    {
        var root = new CompoundSchema("ImmersiveMelodiesSettingsRoot");
        root.PassThrough("DataVersion").Handle("data", (v, p, c) =>
        {
            if (v is not CompoundTag perSong) { c.ReportUnknown(p, v); return; }
            foreach ((string songKey, NbtTag songValue) in perSong)
            {
                string songPath = $"{p}/<{songKey}>";
                if (songValue is not CompoundTag perInstrument) { c.ReportUnknown(songPath, songValue); continue; }
                foreach ((string instrumentKey, NbtTag instrumentValue) in perInstrument)
                    c.Defer($"{songPath}/<{instrumentKey}>", instrumentValue,
                        "instrument id is data-driven/moddable, needs target-existence check (§6.3)");
            }
        });
        return root;
    }

    private static CompoundSchema WrapDataFile(string name, CompoundSchema dataSchema)
    {
        var root = new CompoundSchema(name);
        root.PassThrough("DataVersion").Recurse("data", dataSchema);
        return root;
    }

    static WorldDataSchemas()
    {
        // accumulative_data.dat: per-player counters against a Create Enchantment Industry trigger id.
        AccumulativeData.RecurseList("AccumulativeData", AccumulativeDataEntry);
        AccumulativeDataEntry
            .PassThrough("PlayerId", "Count")
            .Defer("TriggerId", "create_enchantment_industry accumulation-trigger id, data-driven, needs target-existence check (§6.3)");

        // cardinal_world_components.dat: world-level Cardinal Components payloads, keyed by mod-owned
        // component id -- same dynamic-map concept as PlayerDataSchema's cardinal_components, but every
        // real value here is deferred wholesale (not recursed into) since we don't yet have per-mod
        // handling for any world-level component. Every real key observed so far is
        // "timeclock:time_component" (CLAUDE.md §2/§8 decision #3: timeclock has no NeoForge port, an
        // already-accepted gap) -- handled generically by key rather than name-checked, so any other
        // mod's world component is caught the same way.
        CardinalWorldComponents.Handle("cardinal_components", (v, p, c) =>
        {
            if (v is not CompoundTag components) { c.ReportUnknown(p, v); return; }
            foreach ((string componentKey, NbtTag componentValue) in components)
                c.Defer($"{p}/<{componentKey}>", componentValue,
                    "world-level cardinal component -- needs a per-mod decision the same way player-level cardinal_components does (CLAUDE.md §8)");
        });

        // chunks.dat: NeoForge/Forge's own force-loaded-chunk registry. "Mod" is a real modid
        // reference (e.g. "create_power_loader") -- needs confirming the target's real modid still
        // matches, same existence-check concern as anywhere else, not merely cosmetic: a mismatched
        // modid means the force-load registration is silently orphaned on load.
        Chunks
            .RecurseList("ForgeForced", ForgeForcedEntry)
            .PassThrough("Forced");
        ForgeForcedEntry
            .RecurseList("ModForced", ModForcedEntry)
            .Defer("Mod", "modid reference for a force-loaded-chunk registration -- needs target-existence check, a mismatch silently orphans the registration");
        ModForcedEntry
            .RecurseList("TickingBlocks", TickingBlockEntry)
            .PassThrough("Chunk");
        TickingBlockEntry.PassThrough("X", "Y", "Z");

        // customportalapi.dat: overworld <-> deeperdarker:otherside portal link cache (CLAUDE.md §2).
        // Dimension ids need the same existence check as ChunkSchema's BoundDimension/
        // CreateTracksSchema's DimensionPaletteEntry.
        CustomPortalApi.RecurseList("portalLinks", PortalLink);
        PortalLink
            .PassThrough("fromPos")
            .Defer("fromDimID", "dimension id needs target-existence check, same concern as ChunkSchema's BoundDimension")
            .Recurse("to", PortalLinkTarget);
        PortalLinkTarget
            .PassThrough("pos")
            .Defer("dimID", "dimension id needs target-existence check, same concern as ChunkSchema's BoundDimension");

        // idcounts.dat: just the next-map-id counter (matches the real map_*.dat file count) -- no ids.
        IdCounts.PassThrough("map");

        // mfix_strongholds.dat: ModernFix's own stronghold-position cache -- pure positions, no ids.
        MfixStrongholds.PassThrough("Positions");

        // niftycarts.dat: empty in every sample seen so far; deferred rather than assumed safe, since
        // a populated "drawnList" could plausibly reference cart/entity ids (niftycarts entities
        // themselves are already substituted to astikorcartsredux elsewhere, ChunkSchema/EntitySchema).
        NiftyCarts.Defer("drawnList", "empty in every sample seen so far -- if populated, may reference cart-related ids, not yet reviewed");

        // raids.dat: vanilla raid state, DFU-owned. "Status" is a plain vanilla enum string
        // ("ongoing"/"stopped"/"success"/"loss"), not a data-driven id.
        Raids
            .PassThrough("Tick", "NextAvailableID")
            .RecurseList("Raids", RaidEntry);
        RaidEntry.PassThrough(
            "PreRaidTicks", "Started", "CY", "NumGroups", "GroupsSpawned", "PostRaidTicks", "Id",
            "Status", "CZ", "TicksActive", "BadOmenLevel", "Active", "CX", "HeroesOfTheVillage", "TotalHealth");

        // ritchiesprojectilelib_chunk_manager.dat: loaded-chunk position cache, no ids.
        RitchiesProjectileLibChunkManager.PassThrough("LoadedChunks");

        // scoreboard.dat: vanilla teams/objectives/scores. Team fields are all cosmetic (colors, JSON
        // text components, plain vanilla enum strings) or player name strings -- no content ids.
        // "PlayerScores[].Objective" is just an objective NAME (datapack-defined, e.g. "cusNetPor",
        // "nc_inOverworld" -- matches the known VanillaTweaks/custom-datapack objectives from CLAUDE.md
        // §2), not itself a namespaced registry id. "Objectives[].CriteriaName" IS a real vanilla
        // stat-criteria reference (confirmed real content: "trigger", "dummy",
        // "minecraft.used:minecraft.warped_fungus_on_a_stick") -- data-driven since 1.13, deferred.
        Scoreboard
            .RecurseList("Teams", ScoreboardTeam)
            .RecurseList("Objectives", ScoreboardObjective)
            .RecurseList("PlayerScores", PlayerScoreEntry);
        ScoreboardTeam.PassThrough(
            "TeamColor", "SeeFriendlyInvisibles", "Players", "AllowFriendlyFire", "MemberNamePrefix",
            "NameTagVisibility", "Name", "DeathMessageVisibility", "CollisionRule", "MemberNameSuffix", "DisplayName");
        ScoreboardObjective
            .PassThrough("Name", "DisplayName", "RenderType")
            .Defer("CriteriaName", "vanilla stat-criteria reference, data-driven since 1.13 (e.g. \"minecraft.used:<item>\") -- needs target-existence check");
        PlayerScoreEntry.PassThrough("Name", "Objective", "Score", "Locked");

        // random_sequences.dat: vanilla's per-context deterministic-RNG seed cache (since 1.20), keyed
        // by a namespaced sequence id (e.g. "create:blocks/shaft", "copycats:blocks/copycat_board",
        // "minecraft:entities/cow") -- a real block/entity/gameplay-context reference, but low-stakes:
        // an entry for removed content is simply orphaned dead weight (vanilla regenerates sequences on
        // demand), not a crash or data-loss risk, unlike an item/block palette reference. See
        // BuildRandomSequencesRoot for why this needs its own root builder rather than WrapDataFile.
        RandomSequenceEntry.PassThrough("source");

        // command_storage_<namespace>.dat: vanilla's "/data storage <namespace:path>" mechanism --
        // "contents" is explicitly arbitrary, datapack-defined NBT (that's the feature), so it can't be
        // meaningfully schema'd. Empty in every real sample seen so far; deferred rather than assumed
        // permanently safe, since a datapack could in principle store anything in there, including
        // item-shaped data.
        CommandStorage.Defer("contents", "arbitrary datapack-defined NBT (vanilla's own \"/data storage\" feature) -- empty in every sample seen so far, not reviewed for what a populated instance could hold");
    }
}
