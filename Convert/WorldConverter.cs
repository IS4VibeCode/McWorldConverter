using NoNBT;
using NoNBT.Tags;
using McWorldConverter.Anvil;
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
/// This is intentionally far short of full Phase 1: no general block/item/enchantment/potion/trim ID
/// remapping beyond the curated <see cref="Substitutions"/> table (needs the target existence
/// oracle, §6.3, which isn't built), no trinkets/cardinal_components/pehkui migration (needs
/// confirmed target shapes, §6.3.1), no DataPacks repacking to pack_format 48. Everything of that
/// kind is copied through completely unchanged. entities/ region files ARE now walked and validated
/// (see <see cref="Schemas.EntitySchema"/>) alongside chunk region files; poi/ and world/data/*.dat
/// are still copied through unvalidated -- no schema exists for those shapes yet. The point right
/// now is to produce something loadable enough to run the real experiment CLAUDE.md §5 has been
/// flagging since the pipeline was first designed: does NeoForge's --forceUpgrade actually leave
/// unregistered modded NBT untouched, and what does it do with unknown IDs? We only find that out by
/// loading a real, honestly-labeled partial conversion on a real server.
/// </remarks>
public static class WorldConverter
{
    public static ConversionResult Convert(string sourcePath, string outputPath)
    {
        FullWalkResult walk = ConversionRunner.RunFullCollecting(sourcePath);
        if (walk.Context.Unknown.Any())
            return new ConversionResult { Succeeded = false, Validation = walk.Context };

        // Byte-copy everything first (entities/, poi/, world/data/*.dat, datapacks, playerdata/*_old,
        // etc. -- anything with no schema yet), then overwrite the files we actually walked with
        // their mutated trees. Simpler than excluding those files from the copy, and correctness
        // matters far more than the extra I/O for the world sizes this pass targets.
        CopyDirectory(sourcePath, outputPath);
        WriteLevelDat(outputPath, walk.LevelDatRoot);
        WritePlayerFiles(outputPath, walk.PlayerFiles);
        WriteRegions(sourcePath, outputPath, walk.Regions);
        WriteRegions(sourcePath, outputPath, walk.EntityRegions);

        return new ConversionResult { Succeeded = true, Validation = walk.Context };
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

    private static void WriteLevelDat(string outputPath, CompoundTag root)
    {
        CompoundTag data = root.Get<CompoundTag>("Data")
            ?? throw new InvalidDataException("level.dat has no top-level 'Data' compound.");

        var brands = new ListTag(null, NbtTagType.String) { new StringTag(null, "neoforge") };
        data["ServerBrands"] = brands;

        NbtIo.SaveFile(Path.Combine(outputPath, "level.dat"), root);
    }

    private static void WritePlayerFiles(string outputPath, List<(string RelativePath, CompoundTag Tree)> playerFiles)
    {
        foreach ((string relativePath, CompoundTag tree) in playerFiles)
            NbtIo.SaveFile(Path.Combine(outputPath, relativePath), tree);
    }

    private static void WriteRegions(string sourcePath, string outputPath, List<RegionWalkResult> regions)
    {
        foreach (RegionWalkResult region in regions)
        {
            string relativeDimRoot = Path.GetRelativePath(sourcePath, region.DimensionRoot);
            string outputRegionPath = Path.Combine(outputPath, relativeDimRoot, region.SubdirName, region.RegionFileName);
            RegionFile.WriteRegion(outputRegionPath, region.Chunks);
        }
    }
}
