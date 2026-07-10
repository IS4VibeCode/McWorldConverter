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

    public long HandledCount { get; private set; }

    public void MarkHandled() => HandledCount++;

    public void Defer(string path, NbtTag tag, string reason) => Report(path, tag, ReportKind.Deferred, reason);

    public void ReportUnknown(string path, NbtTag tag) => Report(path, tag, ReportKind.Unknown, null);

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
