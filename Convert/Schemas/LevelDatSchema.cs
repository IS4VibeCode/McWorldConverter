namespace McWorldConverter.Convert.Schemas;

/// <summary>The <c>Data</c> compound inside level.dat. Field list from CLAUDE.md §2's direct
/// inspection of this world's level.dat.</summary>
public static class LevelDatSchema
{
    public static readonly CompoundSchema WorldGenSettings = new("WorldGenSettings");
    public static readonly CompoundSchema Version = new("Version");
    public static readonly CompoundSchema Data = new("LevelDat.Data");

    static LevelDatSchema()
    {
        WorldGenSettings
            .PassThrough("seed", "generate_features", "bonus_chest")
            .Defer("dimensions", "per-dimension registry/generator entries need review -- this is where " +
                                 "deeperdarker:otherside's inline dimension declaration lives (§2)");

        Version
            .PassThrough("Id", "Name", "Series", "Snapshot");

        Data
            // Plain vanilla world state Phase 1 does not touch -- DFU (Phase 2) owns these.
            .PassThrough(
                "Difficulty", "DifficultyLocked", "thunderTime", "LastPlayed", "allowCommands",
                "BorderCenterX", "BorderCenterZ", "initialized", "BorderWarningBlocks", "hardcore",
                "SpawnX", "SpawnY", "SpawnZ", "GameType", "BorderSafeZone", "SpawnAngle", "LevelName",
                "Time", "clearWeatherTime", "WanderingTraderId", "BorderDamagePerBlock",
                "WanderingTraderSpawnDelay", "thundering", "WanderingTraderSpawnChance",
                "BorderSizeLerpTime", "raining", "rainTime", "BorderSize", "BorderSizeLerpTarget",
                "DayTime", "BorderWarningTime", "GameRules", "CustomBossEvents", "DragonFight",
                "version", "confirmedExperimentalSettings", "forgeLifecycle",
                "neoDayTimeFraction", "neoDayTimePerTick")
            .Recurse("Version", Version)
            .Handle("ServerBrands", (v, p, c) => c.Defer(p, v, "must rewrite to [\"neoforge\"] for target (§5)"))
            .PassThrough("WasModded", "DataVersion")
            .Recurse("WorldGenSettings", WorldGenSettings)
            .Defer("DataPacks", "must rewrite Enabled/Disabled and repack to pack_format 48 (§5)")
            .Defer("ScheduledEvents", "references datapack function IDs that may not exist on target (§2)")
            .Defer("Player", "singleplayer-only; same shape as playerdata/*.dat (not present in this dedicated-server world)");
    }
}
