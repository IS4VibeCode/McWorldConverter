using NoNBT.Tags;

namespace McWorldConverter.Convert.Schemas;

/// <summary>
/// Create's fluid-tank NBT shape changed between the 0.5.1-era source and the 6.0.10 target,
/// independent of any block rename. Confirmed on three stable, unrenamed blocks: <c>create:spout</c>
/// and <c>create:creative_fluid_tank</c> in <c>world_sample</c> (source) both use the old shape;
/// <c>create:item_drain</c> in <c>world_neoforge_sample</c> (target) -- a real reference the user
/// populated with fluid specifically to test this -- uses the new shape. Blind pass-through of the
/// old shape is why "fluid tanks were empty" after conversion: the new codec doesn't recognize
/// <c>Variant</c>/<c>Amount</c> at all, so it just defaults to no fluid.
/// </summary>
public static class FluidTankSchemas
{
    /// <summary>One element of a "Tanks" list: <c>{ Level, TankContent }</c>.</summary>
    public static readonly CompoundSchema TankEntry = new("TankEntry");

    static FluidTankSchemas()
    {
        TankEntry
            .PassThrough("Level")
            .Transform("TankContent", ReshapeTankContent);
    }

    /// <summary>
    /// <c>old: { Amount: Long, Variant: { fluid: String }, Capacity: Long }</c><br/>
    /// <c>new: { Fluid: { id: String, amount: Int } }</c><br/>
    /// <c>Capacity</c> is dropped entirely in the new shape (likely derived from the block type in
    /// code now, rather than stored per-instance) -- confirmed absent on the one real reference
    /// sample, not yet proven for every Create fluid block on target.
    /// </summary>
    public static void ReshapeTankContent(CompoundTag parent, string key, string path, ConversionContext ctx)
    {
        if (parent[key] is not CompoundTag old) { ctx.ReportUnknown(path, parent[key]); return; }

        // Already in the new shape (e.g. re-walking already-converted output, or a tank that never
        // held anything and was written empty) -- nothing to reshape.
        if (old.ContainsKey("Fluid")) { ctx.MarkHandled(); return; }

        if (old.Get<CompoundTag>("Variant")?.Get<StringTag>("fluid")?.Value is not { } fluidId ||
            old.Get<LongTag>("Amount") is not { } amount)
        {
            ctx.ReportUnknown(path, old);
            return;
        }

        var newFluid = new CompoundTag(null)
        {
            ["id"] = new StringTag(null, fluidId),
            ["amount"] = new IntTag(null, checked((int)amount.Value)),
        };
        var newTankContent = new CompoundTag(key) { ["Fluid"] = newFluid };
        parent[key] = newTankContent;
        ctx.ReportSubstituted(path, "Variant.fluid+Amount (Create 0.5.1 shape)", "Fluid.id+Fluid.amount (Create 6.x shape)");
    }
}
