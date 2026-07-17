using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// CLAUDE.md §6.5.36-6.5.39: <c>create:track</c>'s own per-connection "Positions" field (and the
/// identical shape in <c>data/create_tracks.dat</c>'s global RailGraph, see
/// <see cref="CreateTracksSchema.EdgeData"/>) changes shape between versions -- three scalar Int fields
/// <c>{X, Y, Z}</c> (source, DataVersion 3465) become one packed <c>{Pos: IntArray[3]}</c> (target). A
/// full-world <c>compare-tracks</c> run found the target's own migration of this exact field fails
/// **100% of the time**: of 276 real track positions, 264 connections had their Positions values zeroed
/// to <c>[0,0,0]</c> and 78 lost the whole connection entry outright -- zero came through correctly
/// migrated. This is a proactive fix, not a defensive one: there is no confirmed-safe case left to trust
/// DFU/Create's own data fixer for this field, matching (and exceeding in severity) the precedent already
/// set for <c>Count</c>→<c>count</c> (§6.5.30).
/// </summary>
public static class TrackGeometrySchemas
{
    /// <summary>
    /// Migrates one "Positions"-shaped <see cref="ListTag"/> in place: each element with the old
    /// <c>{X, Y, Z}</c> shape becomes <c>{Pos: IntArray[3]}</c>; an element already in the new shape
    /// (re-walking already-converted output) is left untouched. Matches the <see cref="MutatingKeyHandler"/>
    /// signature so it can be wired directly as a <c>Transform</c> target (see
    /// <see cref="CreateTracksSchema.EdgeData"/>'s own "Positions" field) as well as called directly, once
    /// per connection, from <see cref="ChunkSchema.BlockEntity"/>'s "Connections" dispatch.
    /// </summary>
    public static void MigratePositionsList(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not ListTag positions) { ctx.ReportUnknown(path, parent[key]); return; }

        int i = 0;
        foreach (NbtTag posTag in positions)
        {
            string posPath = $"{path}[{i}]";
            if (posTag is not CompoundTag posC) { ctx.ReportUnknown(posPath, posTag); i++; continue; }

            if (posC.ContainsKey("Pos"))
            {
                // Already migrated (re-walking our own output) -- nothing to do.
            }
            else if (posC.Get<IntTag>("X") is { } x && posC.Get<IntTag>("Y") is { } y && posC.Get<IntTag>("Z") is { } z)
            {
                posC.Remove("X");
                posC.Remove("Y");
                posC.Remove("Z");
                posC["Pos"] = new IntArrayTag("Pos", [x.Value, y.Value, z.Value]);
                ctx.ReportSubstituted(posPath, "{X,Y,Z} (1.20.1 shape)", "{Pos: IntArray[3]} (1.21.1 shape)");
            }
            else
            {
                ctx.ReportUnknown(posPath, posTag);
            }
            i++;
        }

        ctx.MarkHandled();
    }

    /// <summary>
    /// Dispatches <see cref="ChunkSchema.BlockEntity"/>'s "Connections" field: only <c>create:track</c>
    /// has the confirmed <c>Positions</c>-bearing shape this migration targets. Every other block entity
    /// with a "Connections" field (kinetic/rope connections -- a different, unreviewed shape) falls back
    /// to the original blanket defer unchanged.
    /// </summary>
    public static void DispatchBlockEntityConnections(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent.Get<StringTag>("id")?.Value != "create:track")
        {
            ctx.Defer(path, parent[key], "kinetic/rope connections -- not yet reviewed for ID content");
            return;
        }

        if (parent[key] is not ListTag connections) { ctx.ReportUnknown(path, parent[key]); return; }

        // Preserves the same hidden-item safety net a blanket Defer would have provided (§6.5.32) for
        // everything in this structure OTHER than Positions (Starts/Normals/Axes/Material/Girder/
        // ShiftDown/Primary) -- none of those are expected to ever hold an item stack, but this is the
        // same defensive discipline used everywhere else in this project rather than assuming so.
        ctx.MarkHandledAndScan(connections, path);

        int i = 0;
        foreach (NbtTag connTag in connections)
        {
            string connPath = $"{path}[{i}]";
            if (connTag is CompoundTag conn)
                MigratePositionsList(conn, "Positions", $"{connPath}/Positions", ctx);
            i++;
        }
    }
}
