using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert;

public delegate void KeyHandler(NbtTag value, string path, ConversionContext ctx);

/// <summary>Like <see cref="KeyHandler"/> but also given the enclosing compound and the key itself,
/// so the handler can rewrite the value in place -- needed for CLAUDE.md §4a's "substitute" rule,
/// which actually mutates the tree rather than just reporting on it.</summary>
public delegate void MutatingKeyHandler(CompoundTag parent, string key, string path, ConversionContext ctx);

/// <summary>
/// A dispatch table for one "kind" of compound (a chunk root, an item stack, an item's tag, ...).
/// Every key present in a real compound must resolve to a registered handler or it is reported as
/// unknown -- there is no silent pass-through by default. This is the fail-closed design from
/// CLAUDE.md §4a applied to the NBT tree itself, not just item IDs.
/// </summary>
public sealed class CompoundSchema
{
    private readonly Dictionary<string, KeyHandler> _handlers = new();
    private readonly Dictionary<string, MutatingKeyHandler> _mutators = new();
    public string Name { get; }

    public CompoundSchema(string name) => Name = name;

    /// <summary>Known vanilla field(s) Phase 1 does not need to touch -- DFU (Phase 2) owns these.
    /// Still recursively checked for a hidden item stack (see
    /// <see cref="ConversionContext.MarkHandledAndScan"/>) -- "DFU handles this" is a claim about the
    /// field, not a guarantee nothing item-shaped could ever be nested inside it.</summary>
    public CompoundSchema PassThrough(params string[] keys)
    {
        foreach (string k in keys) _handlers[k] = (v, p, c) => c.MarkHandledAndScan(v, p);
        return this;
    }

    /// <summary>A key whose shape we recognize but whose real logic isn't wired up yet (e.g. an ID
    /// existence check against a target oracle that doesn't exist yet).</summary>
    public CompoundSchema Defer(string key, string reason)
    {
        _handlers[key] = (v, p, c) => c.Defer(p, v, reason);
        return this;
    }

    /// <summary>A key needing real Phase 1 logic (namespace remap, migration, rewrite).</summary>
    public CompoundSchema Handle(string key, KeyHandler handler)
    {
        _handlers[key] = handler;
        return this;
    }

    /// <summary>
    /// A key whose value needs an arbitrary in-place rewrite (reshaping a subtree, not just renaming
    /// an id string -- see <see cref="Substitute"/> for that narrower case). The handler is given the
    /// parent compound and key so it can replace <c>parent[key]</c> with a differently-shaped tag.
    /// </summary>
    public CompoundSchema Transform(string key, MutatingKeyHandler handler)
    {
        _mutators[key] = handler;
        return this;
    }

    /// <summary>
    /// A key holding a namespaced string ID that may need CLAUDE.md §4a's "substitute" rule: if the
    /// value is a known entry in <paramref name="mapping"/>, rewrite it in place and report the
    /// substitution (<see cref="ConversionContext.ReportSubstituted"/>); otherwise fall back to the
    /// same "recognized shape, existence check still pending the target oracle" treatment as
    /// <see cref="Defer"/>. This is the only schema primitive that actually mutates the tree --
    /// everything else here is detection/reporting only.
    /// </summary>
    public CompoundSchema Substitute(string key, IReadOnlyDictionary<string, string> mapping, string deferReason)
    {
        _mutators[key] = (parent, k, p, c) =>
        {
            NbtTag value = parent[k];
            if (value is StringTag st && mapping.TryGetValue(st.Value, out string? replacement))
            {
                parent[k] = new StringTag(k, replacement);
                c.ReportSubstituted(p, st.Value, replacement);
            }
            else
            {
                c.Defer(p, value, deferReason);
            }
        };
        return this;
    }

    /// <summary>A key whose value is itself a compound with its own known shape.</summary>
    public CompoundSchema Recurse(string key, CompoundSchema child)
    {
        _handlers[key] = (v, p, c) =>
        {
            c.MarkHandled();
            if (v is CompoundTag ct) child.Apply(ct, p, c);
            else c.ReportUnknown(p, v);
        };
        return this;
    }

    /// <summary>A key whose value is a list, each element sharing one known compound shape.</summary>
    public CompoundSchema RecurseList(string key, CompoundSchema element)
    {
        _handlers[key] = (v, p, c) =>
        {
            c.MarkHandled();
            if (v is not ListTag lt) { c.ReportUnknown(p, v); return; }
            var i = 0;
            foreach (NbtTag item in lt)
            {
                if (item is CompoundTag ct) element.Apply(ct, $"{p}[{i}]", c);
                else c.ReportUnknown($"{p}[{i}]", item);
                i++;
            }
        };
        return this;
    }

    /// <summary>
    /// A key that means different things for different mods: usually a list of item-stack-shaped
    /// compounds (vanilla chests/shulker boxes), but sometimes a wrapper compound instead (observed:
    /// a backpack mod storing <c>{ Size: Int, Items: [...] }</c> where vanilla would just have the
    /// list directly). Dispatches on the value's actual runtime shape rather than assuming one.
    /// </summary>
    public CompoundSchema RecurseListOrCompound(string key, CompoundSchema listElement, CompoundSchema whenCompound)
    {
        _handlers[key] = (v, p, c) =>
        {
            c.MarkHandled();
            switch (v)
            {
                case ListTag lt:
                {
                    var i = 0;
                    foreach (NbtTag item in lt)
                    {
                        if (item is CompoundTag ct) listElement.Apply(ct, $"{p}[{i}]", c);
                        else c.ReportUnknown($"{p}[{i}]", item);
                        i++;
                    }
                    break;
                }
                case CompoundTag ct2:
                    whenCompound.Apply(ct2, p, c);
                    break;
                default:
                    c.ReportUnknown(p, v);
                    break;
            }
        };
        return this;
    }

    /// <summary>A key whose value is a list of non-compound elements (e.g. bare-string biome
    /// palettes), each handled individually rather than recursed into.</summary>
    public CompoundSchema HandleEachListElement(string key, KeyHandler perElement)
    {
        _handlers[key] = (v, p, c) =>
        {
            c.MarkHandled();
            if (v is not ListTag lt) { c.ReportUnknown(p, v); return; }
            var i = 0;
            foreach (NbtTag item in lt) { perElement(item, $"{p}[{i}]", c); i++; }
        };
        return this;
    }

    /// <summary>
    /// A key whose value is a compound acting as a map with *data-driven* keys (e.g.
    /// <c>structures.starts</c>, keyed by structure ID) rather than a fixed field name set. Every
    /// entry's value is run through <paramref name="valueSchema"/>; the key itself is reported via
    /// <paramref name="onEachKey"/> if given (e.g. to flag it as an ID needing an existence check).
    /// </summary>
    public CompoundSchema RecurseMap(string key, CompoundSchema valueSchema, KeyHandler? onEachKey = null)
    {
        _handlers[key] = (v, p, c) =>
        {
            c.MarkHandled();
            if (v is not CompoundTag ct) { c.ReportUnknown(p, v); return; }
            foreach (var (mapKey, mapValue) in ct)
            {
                string childPath = $"{p}/<{mapKey}>";
                onEachKey?.Invoke(new StringTag(null, mapKey), childPath, c);
                if (mapValue is CompoundTag mvc) valueSchema.Apply(mvc, childPath, c);
                else c.ReportUnknown(childPath, mapValue);
            }
        };
        return this;
    }

    public void Apply(CompoundTag compound, string path, ConversionContext ctx)
    {
        // Snapshot the keys: a mutator below replaces compound[key]'s VALUE (safe to do mid-iteration
        // on a Dictionary, since that doesn't change entry count/structure), but iterating a live key
        // list while a MutatingKeyHandler runs arbitrary code is fragile to reason about, so don't.
        foreach (string key in compound.Keys.ToArray())
        {
            string childPath = $"{path}/{key}";
            if (_mutators.TryGetValue(key, out MutatingKeyHandler? mutator))
                mutator(compound, key, childPath, ctx);
            else if (_handlers.TryGetValue(key, out KeyHandler? handler))
                handler(compound[key], childPath, ctx);
            else
                ctx.ReportUnknown(childPath, compound[key]);
        }
    }
}
