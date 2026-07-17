using NoNBT.Tags;

namespace McWorldConverter.Convert;

/// <summary>
/// Shared structural test for "does this compound look like a 1.20.1-shaped item stack": a
/// <see cref="CompoundTag"/> with a string "id" and a byte "Count" (DataVersion 3465 predates the
/// 1.20.5 componentized "count"/"components" rename -- see CLAUDE.md §4). This is the exact heuristic
/// <see cref="Inventory.WorldInventoryScanner"/> has used from the start to find items regardless of
/// container type -- extracted here so it has one single definition shared by the scanner and
/// <see cref="ConversionContext"/>'s PassThrough/Defer item-hiding guard, rather than two copies that
/// could quietly drift apart.
/// </summary>
public static class ItemShapeDetection
{
    public static bool LooksLikeItemStack(CompoundTag compound, out string id, out byte count)
    {
        if (compound.Get<StringTag>("id")?.Value is { } itemId &&
            compound.Get<ByteTag>("Count")?.Value is { } c)
        {
            id = itemId;
            count = c;
            return true;
        }

        id = "";
        count = 0;
        return false;
    }
}
