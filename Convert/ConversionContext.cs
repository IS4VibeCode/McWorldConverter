using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert;

public enum ReportKind
{
    /// <summary>Recognized as needing real logic we haven't wired up yet (e.g. an ID existence check
    /// against a target oracle that doesn't exist yet). Not the same as "unknown" -- we know exactly
    /// what this is, we just haven't built the part that acts on it.</summary>
    Deferred,

    /// <summary>Genuinely not recognized by any schema. The thing this project's fail-closed design
    /// exists to catch -- must be looked at by a human before the real converter can touch this path.</summary>
    Unknown,
}

/// <summary>An ID that does not exist on target was rewritten to an explicit, human-declared
/// replacement (CLAUDE.md §4a's "substitute" rule) and the NBT tree was actually mutated in place --
/// not just detected and deferred.</summary>
public sealed class SubstitutionEntry
{
    public required string NormalizedPath { get; init; }
    public required string From { get; init; }
    public required string To { get; init; }
    public long Count { get; set; }
}

/// <summary>A real item stack whose container is gone on target (CLAUDE.md §4a's "relocate" rule) --
/// queued for <see cref="SalvageVault"/> rather than reported as Unknown/blocking, since there IS a
/// known-safe destination for it once the vault has room. Kept as full instances (not
/// count-collapsed like <see cref="ReportEntry"/>) since each one is real, distinct item data the vault
/// needs to actually place, not just a sample.</summary>
public sealed class RelocationCandidate
{
    public required string OriginPath { get; init; }
    public required NoNBT.Tags.CompoundTag Item { get; init; }
    public required string Reason { get; init; }
}

public sealed class ReportEntry
{
    public required string NormalizedPath { get; init; }
    public required ReportKind Kind { get; init; }
    public required NbtTagType TagType { get; init; }
    public string? Sample { get; set; }
    public string? Reason { get; set; }
    public long Count { get; set; }
}

/// <summary>
/// Accumulates the outcome of walking a tree of NBT through a <see cref="CompoundSchema"/>: how much
/// was recognized and passed/transformed, and everything that was deferred or genuinely unknown.
/// Entries are grouped by path with array indices stripped, so 10,000 inventory slots collapse into
/// one entry with a count rather than 10,000 near-identical lines.
/// </summary>
public sealed class ConversionContext
{
    private readonly Dictionary<(string Path, ReportKind Kind, NbtTagType Type), ReportEntry> _reports = new();
    private readonly Dictionary<(string Path, string From, string To), SubstitutionEntry> _substitutions = new();
    private readonly List<RelocationCandidate> _relocations = new();

    public long HandledCount { get; private set; }

    public void MarkHandled() => HandledCount++;

    public void Defer(string path, NbtTag tag, string reason)
    {
        Report(path, tag, ReportKind.Deferred, reason);
        ScanForHiddenItems(tag, path);
    }

    public void ReportUnknown(string path, NbtTag tag) => Report(path, tag, ReportKind.Unknown, null);

    private void ReportUnknown(string path, NbtTag tag, string reason) => Report(path, tag, ReportKind.Unknown, reason);

    /// <summary>
    /// Marks a PassThrough'd field as handled, same as a bare <see cref="MarkHandled"/>, but first
    /// recursively checks its value for anything shaped like a hidden item stack -- see
    /// <see cref="ScanForHiddenItems"/>'s doc comment for why PassThrough needs this too, not just
    /// Defer.
    /// </summary>
    public void MarkHandledAndScan(NbtTag value, string path)
    {
        ScanForHiddenItems(value, path);
        MarkHandled();
    }

    /// <summary>
    /// Recursively scans an arbitrary NBT subtree for anything shaped like a 1.20.1 item stack
    /// (<see cref="ItemShapeDetection.LooksLikeItemStack"/>) and reports it as Unknown (aborting the
    /// run, per §4a) if found. Both <c>PassThrough</c> ("DFU handles this, nothing to check") and
    /// <c>Defer</c> ("recognized shape, real logic not built yet") used to be terminal actions that
    /// never looked inside their own value at all -- neither is actually a proof that no item is
    /// hiding inside, and this project has already found real bugs in exactly this blind spot (a
    /// sculk transmitter's <c>linked_pos</c>, a backpack's own dye color, a golden-apple stack's real
    /// count -- all previously "handled" fields that turned out to need real logic). Deliberately does
    /// NOT stop recursing once one match is found -- a container holding an unhandled item may itself
    /// be nested arbitrarily deep inside another one, and each distinct path is worth surfacing on its
    /// own, same as every other report kind in this class.
    /// </summary>
    private void ScanForHiddenItems(NbtTag tag, string path)
    {
        switch (tag)
        {
            case CompoundTag compound:
                if (ItemShapeDetection.LooksLikeItemStack(compound, out _, out _))
                {
                    ReportUnknown(path, compound,
                        "item-shaped compound found nested inside a PassThrough/Defer'd field -- needs an explicit schema entry, not a free pass");
                }

                foreach ((string key, NbtTag value) in compound)
                    ScanForHiddenItems(value, $"{path}/{key}");
                break;

            case ListTag list:
            {
                int i = 0;
                foreach (NbtTag element in list) { ScanForHiddenItems(element, $"{path}[{i}]"); i++; }
                break;
            }
        }
    }

    /// <summary>Queues a real item stack for the salvage vault rather than reporting it as Unknown --
    /// marks handled since there IS a known-safe destination for it (once the vault has room, checked
    /// separately by <see cref="SalvageVault"/> against the total count across the whole world).</summary>
    public void Relocate(string path, NoNBT.Tags.CompoundTag item, string reason)
    {
        MarkHandled();
        _relocations.Add(new RelocationCandidate { OriginPath = path, Item = item, Reason = reason });
    }

    public IReadOnlyList<RelocationCandidate> Relocations => _relocations;

    /// <summary>An ID was actually rewritten in place per CLAUDE.md §4a's "substitute" rule.</summary>
    public void ReportSubstituted(string path, string from, string to)
    {
        MarkHandled();
        string normalized = NormalizePath(path);
        var key = (normalized, from, to);
        if (!_substitutions.TryGetValue(key, out SubstitutionEntry? entry))
        {
            entry = new SubstitutionEntry { NormalizedPath = normalized, From = from, To = to };
            _substitutions[key] = entry;
        }
        entry.Count++;
    }

    private void Report(string path, NbtTag tag, ReportKind kind, string? reason)
    {
        string normalized = NormalizePath(path);
        var key = (normalized, kind, tag.TagType);
        if (!_reports.TryGetValue(key, out ReportEntry? entry))
        {
            entry = new ReportEntry
            {
                NormalizedPath = normalized,
                Kind = kind,
                TagType = tag.TagType,
                Sample = Describe(tag),
                Reason = reason,
            };
            _reports[key] = entry;
        }
        entry.Count++;
    }

    public IEnumerable<ReportEntry> Deferred => _reports.Values.Where(e => e.Kind == ReportKind.Deferred).OrderByDescending(e => e.Count);
    public IEnumerable<ReportEntry> Unknown => _reports.Values.Where(e => e.Kind == ReportKind.Unknown).OrderByDescending(e => e.Count);
    public IEnumerable<SubstitutionEntry> Substituted => _substitutions.Values.OrderByDescending(e => e.Count);

    private static string NormalizePath(string path) =>
        System.Text.RegularExpressions.Regex.Replace(path, @"\[\d+\]", "[]");

    private static string Describe(NbtTag tag) => tag switch
    {
        StringTag s => $"\"{Truncate(s.Value)}\"",
        ByteTag b => b.Value.ToString(),
        ShortTag sh => sh.Value.ToString(),
        IntTag i => i.Value.ToString(),
        LongTag l => l.Value.ToString(),
        FloatTag f => f.Value.ToString(),
        DoubleTag d => d.Value.ToString(),
        CompoundTag c => $"Compound[{c.Count}]" + (c.Count > 0 ? $" keys={string.Join(",", c.Keys.Take(8))}" : ""),
        ListTag lt => $"List<{lt.ListType}>[{lt.Count}]",
        ByteArrayTag ba => $"ByteArray[{ba.Value.Length}]",
        IntArrayTag ia => $"IntArray[{ia.Value.Length}]",
        LongArrayTag la => $"LongArray[{la.Value.Length}]",
        _ => tag.ToString() ?? "",
    };

    private static string Truncate(string s) => s.Length > 60 ? s[..60] + "..." : s;
}
