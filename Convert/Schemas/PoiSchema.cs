namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// <c>poi/*.mca</c> chunk root -- never validated before (CLAUDE.md §6.5's WorldConverter remarks:
/// byte-copied blind alongside every <c>world/data/*.dat</c> file except <c>create_tracks.dat</c>).
/// Vanilla's own POI (point-of-interest) format, keyed by chunk section Y: each section holds a list
/// of records, one per POI-bearing block (villager workstations, beds, bells, etc.), each with a
/// position and a <b>data-driven POI type id</b> -- modded workstation blocks (Farmer's Delight's
/// basket, etc.) register their own POI types the same way blocks/items are data-driven, so <c>type</c>
/// needs the same target-existence-check treatment as anywhere else (CLAUDE.md §6.3). No item content
/// anywhere in this shape -- POI records are pure position + type + a free-ticket count.
/// </summary>
public static class PoiSchema
{
    public static readonly CompoundSchema Root = new("PoiChunkRoot");
    public static readonly CompoundSchema Section = new("PoiSection");
    public static readonly CompoundSchema Record = new("PoiRecord");

    static PoiSchema()
    {
        Root
            // Railways_DataVersion: Steam'n'Rails stamps its own mini-DataVersion onto every chunk
            // root it touches, same convention already confirmed on entities/ chunk roots
            // (EntitySchema.Root).
            .PassThrough("DataVersion", "Railways_DataVersion")
            .RecurseMap("Sections", Section);

        Section
            .PassThrough("Valid")
            .RecurseList("Records", Record);

        Record
            .PassThrough("pos", "free_tickets")
            .Substitute("type", Substitutions.PoiTypeIds, "POI type id -- data-driven since 1.14 (modded workstation blocks register their own), needs target-existence check (§6.3)");
    }
}
