using NoNBT;
using NoNBT.Tags;
using McWorldConverter.Nbt;

namespace McWorldConverter.Convert;

public sealed class ConversionResult
{
    public required bool Succeeded { get; init; }
    public required ConversionContext Validation { get; init; }
}

/// <summary>
/// The actual Phase 1 write pass (CLAUDE.md §5): copies a world byte-for-byte into a new directory
/// and applies only the Phase 1 rewrites we're currently certain about. Fail-closed per §4a --
/// refuses to write anything if <see cref="ConversionRunner.RunFull"/> finds an unrecognized shape,
/// since writing a world we don't fully understand is exactly the silent-data-loss risk this
/// project exists to prevent.
/// </summary>
/// <remarks>
/// This is intentionally far short of full Phase 1: no block/item/enchantment/potion/trim ID
/// remapping (needs the target existence oracle, §6.3, which isn't built), no
/// trinkets/cardinal_components/pehkui migration (needs confirmed target shapes, §6.3.1), no
/// DataPacks repacking to pack_format 48. Everything of that kind is copied through completely
/// unchanged. The point right now is to produce something loadable enough to run the real
/// experiment CLAUDE.md §5 has been flagging since the pipeline was first designed: does NeoForge's
/// --forceUpgrade actually leave unregistered modded NBT untouched, and what does it do with unknown
/// IDs? We only find that out by loading a real, honestly-labeled partial conversion on a real server.
/// </remarks>
public static class WorldConverter
{
    public static ConversionResult Convert(string sourcePath, string outputPath)
    {
        ConversionContext validation = ConversionRunner.RunFull(sourcePath);
        if (validation.Unknown.Any())
            return new ConversionResult { Succeeded = false, Validation = validation };

        CopyDirectory(sourcePath, outputPath);
        RewriteLevelDat(outputPath);

        return new ConversionResult { Succeeded = true, Validation = validation };
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string destFile = Path.Combine(dest, Path.GetRelativePath(source, file));
            string? destDir = Path.GetDirectoryName(destFile);
            if (destDir != null) Directory.CreateDirectory(destDir);
            File.Copy(file, destFile, overwrite: true);
        }
    }

    private static void RewriteLevelDat(string worldPath)
    {
        string levelDatPath = Path.Combine(worldPath, "level.dat");
        CompoundTag root = NbtIo.LoadFile(levelDatPath);
        CompoundTag data = root.Get<CompoundTag>("Data")
            ?? throw new InvalidDataException("level.dat has no top-level 'Data' compound.");

        var brands = new ListTag(null, NbtTagType.String) { new StringTag(null, "neoforge") };
        data["ServerBrands"] = brands;

        NbtIo.SaveFile(levelDatPath, root);
    }
}
