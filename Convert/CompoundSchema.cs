using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Convert;

public delegate void KeyHandler(NbtTag value, string path, ConversionContext ctx);

/// <summary>
/// A dispatch table for one "kind" of compound (a chunk root, an item stack, an item's tag, ...).
/// Every key present in a real compound must resolve to a registered handler or it is reported as
/// unknown -- there is no silent pass-through by default. This is the fail-closed design from
/// CLAUDE.md §4a applied to the NBT tree itself, not just item IDs.
/// </summary>
public sealed class CompoundSchema
{
    private readonly Dictionary<string, KeyHandler> _handlers = new();
    public string Name { get; }

    public CompoundSchema(string name) => Name = name;

    /// <summary>Known vanilla field(s) Phase 1 does not need to touch -- DFU (Phase 2) owns these.</summary>
    public CompoundSchema PassThrough(params string[] keys)
    {
        foreach (string k in keys) _handlers[k] = (_, _, c) => c.MarkHandled();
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
        foreach (var (key, value) in compound)
        {
            string childPath = $"{path}/{key}";
            if (_handlers.TryGetValue(key, out KeyHandler? handler))
                handler(value, childPath, ctx);
            else
                ctx.ReportUnknown(childPath, value);
        }
    }
}
