using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// <c>data/map_&lt;N&gt;.dat</c> -- previously entirely unwalked (CLAUDE.md §6.5.30's own note: "the
/// data/map_0.dat save file itself... copies through byte-identical -- nothing for our converter to
/// touch"). That was true only because the item's own reference to the map (<c>tag.map</c> ->
/// <c>minecraft:map_id</c>) was the only thing checked; the map's OWN saved-data file has a real,
/// version-dependent shape change too, confirmed via <c>BlockPosFormatAndRenamesFix.fixMapSavedData</c>
/// + the earlier <c>MapBannerBlockPosFormatFix</c> (both real DFU fixers, read from source): each
/// <c>frames[]</c> entry (an item frame holding this map) renames+reshapes its own <c>Pos</c>
/// (<c>{X,Y,Z}</c> -&gt; packed <c>IntArray[3]</c>, same as every other BlockPos field in this project)
/// and renames <c>Rotation</c>/<c>EntityId</c> to lowercase; each <c>banners[]</c> entry gets the
/// identical <c>Pos</c> reshape+rename plus <c>Color</c>/<c>Name</c> -&gt; lowercase. Confirmed real,
/// substantial content for <c>frames</c> (119 real map files scanned; every one has real item-frame
/// entries, e.g. <c>{EntityId: 1137, Rotation: -90, Pos: {X:167,Y:119,Z:-207}}</c>); <c>banners</c> is
/// confirmed empty in every real map file checked, but implemented with the identical rigor rather than
/// assumed safe (this project's own standing "empty ≠ proven safe" discipline).
/// </summary>
public static class MapDataSchema
{
    public static readonly CompoundSchema Data = new("MapData");
    public static readonly CompoundSchema Root = new("MapDataRoot");

    static MapDataSchema()
    {
        Data
            .PassThrough("unlimitedTracking", "trackingPosition", "zCenter", "locked", "xCenter", "scale", "colors")
            .Defer("dimension", "dimension ID needs target-existence check (same concern as ChunkSchema.BoundDimension)")
            .Transform("frames", DispatchFrames)
            .Transform("banners", DispatchBanners)
            // Neither confirmed real vanilla fields -- likely mod-added (a navigation mod's own marker
            // list; Create's own map-station tracking, matching the "create:stations" key already seen
            // as a sibling field in real map dumps). Deferred rather than reviewed in depth: out of scope
            // for this pass, whose job was the confirmed real DFU gap (frames/banners), not auditing
            // every mod's own map-file extension.
            .Defer("customMarkers", "mod-added map marker list (origin not yet identified), not reviewed for ID content")
            .Defer("create:stations", "Create's own map station-tracking list, not reviewed for ID content");

        Root.PassThrough("DataVersion").Recurse("data", Data);
    }

    private static void DispatchFrames(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not ListTag frames) { ctx.ReportUnknown(path, parent[key]); return; }
        if (frames.Count == 0) { ctx.MarkHandled(); return; }

        var newFrames = new ListTag(null, NbtTagType.Compound);
        int i = 0;
        foreach (NbtTag entry in frames)
        {
            string entryPath = $"{path}[{i}]";
            if (entry is CompoundTag frame) newFrames.Add(MigrateFrame(frame, entryPath, ctx));
            else ctx.ReportUnknown(entryPath, entry);
            i++;
        }
        parent[key] = newFrames;
        ctx.ReportSubstituted(path, "frames[].{Pos,Rotation,EntityId} (1.20.1 shape)", "frames[].{pos,rotation,entity_id} (1.21.1 shape)");
    }

    private static CompoundTag MigrateFrame(CompoundTag frame, string path, ConversionContext ctx)
    {
        var result = new CompoundTag(null);
        if (frame.Get<CompoundTag>("Pos") is { } pos &&
            pos.Get<IntTag>("X") is { } x && pos.Get<IntTag>("Y") is { } y && pos.Get<IntTag>("Z") is { } z)
        {
            result["pos"] = new IntArrayTag(null, [x.Value, y.Value, z.Value]);
        }
        else if (frame.ContainsKey("Pos"))
        {
            ctx.ReportUnknown($"{path}/Pos", frame["Pos"]);
        }
        if (frame.Get<NbtTag>("Rotation") is { } rotation) result["rotation"] = rotation;
        if (frame.Get<NbtTag>("EntityId") is { } entityId) result["entity_id"] = entityId;

        foreach ((string k, NbtTag v) in frame)
        {
            if (k is "Pos" or "Rotation" or "EntityId") continue;
            ctx.ReportUnknown($"{path}/{k}", v);
        }
        return result;
    }

    private static void DispatchBanners(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not ListTag banners) { ctx.ReportUnknown(path, parent[key]); return; }
        if (banners.Count == 0) { ctx.MarkHandled(); return; }

        var newBanners = new ListTag(null, NbtTagType.Compound);
        int i = 0;
        foreach (NbtTag entry in banners)
        {
            string entryPath = $"{path}[{i}]";
            if (entry is CompoundTag banner) newBanners.Add(MigrateBanner(banner, entryPath, ctx));
            else ctx.ReportUnknown(entryPath, entry);
            i++;
        }
        parent[key] = newBanners;
        ctx.ReportSubstituted(path, "banners[].{Pos,Color,Name} (1.20.1 shape)", "banners[].{pos,color,name} (1.21.1 shape)");
    }

    private static CompoundTag MigrateBanner(CompoundTag banner, string path, ConversionContext ctx)
    {
        var result = new CompoundTag(null);
        if (banner.Get<CompoundTag>("Pos") is { } pos &&
            pos.Get<IntTag>("X") is { } x && pos.Get<IntTag>("Y") is { } y && pos.Get<IntTag>("Z") is { } z)
        {
            result["pos"] = new IntArrayTag(null, [x.Value, y.Value, z.Value]);
        }
        else if (banner.ContainsKey("Pos"))
        {
            ctx.ReportUnknown($"{path}/Pos", banner["Pos"]);
        }
        if (banner.Get<NbtTag>("Color") is { } color) result["color"] = color;
        if (banner.Get<NbtTag>("Name") is { } name) result["name"] = name;

        foreach ((string k, NbtTag v) in banner)
        {
            if (k is "Pos" or "Color" or "Name") continue;
            ctx.ReportUnknown($"{path}/{k}", v);
        }
        return result;
    }
}
