namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// <c>world/data/create_tracks.dat</c> -- Steam'n'Rails' (Create's railway addon) global track-graph
/// state (CLAUDE.md §2: <c>RailGraphs</c>, <c>railways:crimson</c>-style track materials). This file
/// was empty in every world this project looked at before, so it never had a schema and is still
/// copied through byte-for-byte unvalidated by <see cref="WorldConverter"/> (see that class's remarks).
/// The user has since populated it with real tracks/stations/trains for testing conversion behavior.
/// <para/>
/// Recognizes the file's real structure (so a shape drift here would surface as <c>Unknown</c> instead
/// of being silently invisible forever) and defers the registry-id-bearing fields -- track material
/// (<c>EdgeData.Material</c>, e.g. <c>"railways:crimson"</c>), point type (<c>Points</c>' own map keys,
/// e.g. <c>"create:station"</c>), and bogey style (<c>FirstBogey.Type</c>/<c>BogeyData.BogeyStyle</c>)
/// -- since no target existence oracle exists yet for Steam'n'Rails' own registries (CLAUDE.md §6.3
/// only covers blocks/items/block-entities/entities/enchantments/potions/trims so far). <c>Points</c>'
/// station-instance content is deliberately left as one blanket defer for now (same incremental-build
/// convention used elsewhere in this project) rather than fully schema'd, since nothing yet needs its
/// <c>Name</c>/<c>CPLData.Attachments</c>/position fields rewritten.
/// <para/>
/// <c>Trains[].Carriages[].Entity</c> is confirmed shaped exactly like a normal entity (its own
/// <c>id</c> -- e.g. <c>"create:carriage_contraption"</c> -- plus standard Pos/Motion/UUID/Air/Fire
/// fields, plus its own nested <c>Contraption</c>), so it reuses <see cref="EntitySchema.Entity"/>
/// directly rather than duplicating entity-shape handling here -- this is also how the id substitution
/// and <see cref="ContraptionSchema"/> wiring already built for normal entities apply to train
/// carriages for free.
/// </summary>
public static class CreateTracksSchema
{
    public static readonly CompoundSchema Root = new("CreateTracks.Root");
    public static readonly CompoundSchema RailGraph = new("CreateTracks.RailGraph");
    public static readonly CompoundSchema Node = new("CreateTracks.Node");
    public static readonly CompoundSchema Connection = new("CreateTracks.Connection");
    public static readonly CompoundSchema EdgeData = new("CreateTracks.EdgeData");
    public static readonly CompoundSchema Signals = new("CreateTracks.Signals");
    public static readonly CompoundSchema SignalPoint = new("CreateTracks.SignalPoint");
    public static readonly CompoundSchema Location = new("CreateTracks.Location");
    public static readonly CompoundSchema VectorWrapper = new("CreateTracks.VectorWrapper");
    public static readonly CompoundSchema SmoothingEntry = new("CreateTracks.SmoothingEntry");
    public static readonly CompoundSchema SignalBlockEntry = new("CreateTracks.SignalBlockEntry");
    public static readonly CompoundSchema DimensionPaletteEntry = new("CreateTracks.DimensionPaletteEntry");
    public static readonly CompoundSchema Train = new("CreateTracks.Train");
    public static readonly CompoundSchema Carriage = new("CreateTracks.Carriage");
    public static readonly CompoundSchema Bogey = new("CreateTracks.Bogey");
    public static readonly CompoundSchema BogeyData = new("CreateTracks.BogeyData");
    public static readonly CompoundSchema BogeyPoint = new("CreateTracks.BogeyPoint");
    public static readonly CompoundSchema EntityPositioningEntry = new("CreateTracks.EntityPositioningEntry");
    public static readonly CompoundSchema CplData = new("CreateTracks.CplData");
    public static readonly CompoundSchema CarriageLoaderEntry = new("CreateTracks.CarriageLoaderEntry");

    static CreateTracksSchema()
    {
        Root
            .PassThrough("DataVersion")
            // Every world/data/*.dat file wraps its real content in a "data" compound alongside
            // DataVersion (CLAUDE.md §6.3.1) -- this one's "data" holds RailGraphs/Trains/etc. directly.
            .Recurse("data", DataHolder);

        DataHolder
            .RecurseList("RailGraphs", RailGraph)
            .RecurseList("SignalBlocks", SignalBlockEntry)
            .RecurseList("DimensionPalette", DimensionPaletteEntry)
            .RecurseList("Trains", Train);

        RailGraph
            .PassThrough("Color", "Id")
            .RecurseList("Nodes", Node)
            .Defer("Points", "map keyed by point-type id (e.g. \"create:station\", \"railways:buffer\") " +
                              "-- needs a Steam'n'Rails existence oracle before real handling; station " +
                              "instance content (Name/TilePos/CPLData.Attachments/Edge) not yet schema'd");

        Node
            .PassThrough("Normal")
            .Recurse("Location", Location)
            .RecurseList("Connections", Connection);

        Connection
            .PassThrough("To")
            .Recurse("EdgeData", EdgeData);

        EdgeData
            .Defer("Material", "track material id (e.g. \"railways:crimson\") -- needs a Steam'n'Rails " +
                                "existence oracle before real handling")
            .Recurse("Signals", Signals)
            // Curve/slope geometry for this track segment -- pure numeric descriptors (positions,
            // normal/axis vectors, boolean flags), no registry IDs. This is the shape behind the
            // curved/sloped track content the user is separately investigating (CLAUDE.md).
            .PassThrough("Girder", "ShiftDown", "Primary")
            .RecurseList("Starts", VectorWrapper)
            .RecurseList("Normals", VectorWrapper)
            .RecurseList("Axes", VectorWrapper)
            // Same shape, same confirmed 100% target-side migration failure, as create:track's own
            // per-block Connections[].Positions[] (CLAUDE.md §6.5.39) -- this is the world-level
            // RailGraph's own independent copy of the same geometry, not shared storage with the block
            // entity, so it needs the identical proactive fix.
            .Transform("Positions", TrackGeometrySchemas.MigratePositionsList)
            .RecurseList("Smoothing", SmoothingEntry)
            // Casing: the cosmetic block used to visually clad this track segment -- a real block id,
            // same treatment as any other block palette reference.
            .Substitute("Casing", Substitutions.BlockAndItemIds, "track casing block id needs target-existence check (§6.3)");

        Signals
            .PassThrough("PassiveGroup", "SignalGroup") // SignalGroup: internal grouping reference (IntArray), not a registry id
            .RecurseList("Points", SignalPoint);

        SignalPoint
            .PassThrough("Id")
            .Defer("Type", "point type id (e.g. \"create:station\") -- same oracle gap as RailGraph.Points");

        Location
            .PassThrough("D", "X", "Y", "Z", "YO"); // YO: fractional Y offset for sloped track pieces

        VectorWrapper
            .PassThrough("V");

        // Smoothing[].V is a bare Int (a smoothing radius/segment-count?), unlike VectorWrapper's V
        // (a 3-element double list) -- confirmed via real content, different shape despite same key name.
        SmoothingEntry.PassThrough("V");

        SignalBlockEntry
            .PassThrough("Connected", "Id", "Fallback")
            // Just an enum-like display color (e.g. "YELLOW"), not a namespaced/data-driven ID.
            .PassThrough("Color");

        DimensionPaletteEntry
            .Defer("Id", "dimension ID needs target-existence check, same concern as ChunkSchema's BoundDimension");

        Train
            .PassThrough("Derailed", "UpdateSignals", "CarriageSpacing", "Fuel",
                         // Internal reference keys scoped to this file (a RailGraph/station's own "Id"),
                         // not target-side registry IDs -- nothing to substitute even once an oracle exists.
                         "Id", "Graph", "Station",
                         // Cosmetic/bookkeeping -- name is a JSON text component, Owner a player UUID.
                         "Name", "Owner", "ScheduleHolderIndex",
                         "TargetSpeed", "Throttle", "Speed", "IsHandcar", "Backwards", "DoubleEnded")
            .RecurseList("Carriages", Carriage)
            .RecurseList("SignalBlocks", SignalBlockEntry)
            .Recurse("CPLData", CplData)
            .Defer("IconType", "train UI icon style id (e.g. \"create:traditional\") -- cosmetic only, but data-driven; same oracle gap as Bogey.Type")
            // Runtime/scheduling bookkeeping not yet reviewed for ID content -- deferred rather than
            // assumed safe, same discipline as ContraptionSchema's empty-in-every-sample fields.
            .Defer("ConditionContext", "train schedule condition state -- may reference station names/conditions, not yet reviewed")
            .Defer("Navigation", "train pathfinding state -- may reference station/point IDs, not yet reviewed")
            .Defer("Runtime", "train schedule runtime state, not yet reviewed")
            .Defer("OccupiedCouplers", "not yet reviewed for ID content")
            .Defer("OccupiedObservers", "not yet reviewed for ID content")
            .Defer("ReservedSignalBlocks", "list of signal block IDs (IntArray) -- likely safe pass-through once confirmed, not yet reviewed")
            .Defer("MigratingPoints", "not yet reviewed for ID content")
            .Defer("WorkingPos", "not yet reviewed for ID content")
            .Defer("Parts", "not yet reviewed for ID content");

        Carriage
            .PassThrough("LeadingBufferDistance", "Stalled", "BackConductor", "FrontConductor",
                         "TrailingBufferDistance", "Spacing")
            .Recurse("FirstBogey", Bogey)
            .RecurseList("EntityPositioning", EntityPositioningEntry)
            .Recurse("Entity", EntitySchema.Entity)
            // Empty in every sample checked so far -- deferred rather than assumed safe, same
            // discipline as ContraptionSchema's empty-field handling.
            .Defer("Passengers", "empty in every sample checked so far -- if populated, likely a nested entity (rider), same shape as EntitySchema's own Passengers handling")
            .Defer("ControllingConductors", "empty in every sample checked so far, likely player UUID references");

        Bogey
            .Defer("Type", "bogey type id (e.g. \"railways:narrow_small_bogey\") -- needs a Steam'n'Rails existence oracle before real handling")
            .PassThrough("UpsideDown")
            .Recurse("BogeyData", BogeyData)
            .RecurseList("Points", BogeyPoint);

        BogeyData
            .Defer("BogeyStyle", "bogey cosmetic style id (e.g. \"railways:narrow_default\") -- same oracle gap as Bogey.Type")
            .PassThrough("UpsideDown");

        BogeyPoint
            .PassThrough("Position", "UpsideDown")
            .RecurseList("Nodes", Location);

        EntityPositioningEntry
            .PassThrough("Dim", "PositionAnchor", "Cutoff", "DiscardTicks", "TicksSinceLastExchange")
            .RecurseList("RotationAnchors", VectorWrapper)
            // Empty in every sample checked so far -- same fluid/storage concern as ContraptionSchema.
            .Defer("FluidStorage", "empty in every sample checked so far -- same Create fluid tank concern as ContraptionSchema.FluidStorage")
            .Defer("FluidFuelStorage", "empty in every sample checked so far, same concern as ContraptionSchema.FluidFuelStorage")
            .RecurseList("Storage", ContraptionSchema.StorageEntry); // real carriage cargo, same shape as ContraptionSchema.Contraption's own Storage

        CplData
            .RecurseList("CarriageLoaders", CarriageLoaderEntry);

        // Data-driven per-material toggle flags, not IDs themselves -- confirmed via real content
        // ("andesite", "brass"). More material names will surface as Unknown on future runs; add them
        // here by name (or upgrade to a RecurseMap-style treatment if the key set turns out large).
        CarriageLoaderEntry
            .PassThrough("andesite", "brass");
    }

    // A tiny holder schema purely so "data" -> {RailGraphs, SignalBlocks, DimensionPalette, Trains} can
    // reuse the same CompoundSchema wiring as everything else, rather than hand-rolling those cases.
    private static readonly CompoundSchema DataHolder = new("CreateTracks.data");
}
