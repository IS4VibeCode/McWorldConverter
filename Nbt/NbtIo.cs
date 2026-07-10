using System.IO.Compression;
using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Nbt;

/// <summary>
/// Loads and saves standalone compressed NBT files: level.dat, playerdata/*.dat, data/*.dat, etc.
/// Chunk payloads inside Anvil region files have their own framing and are handled by
/// <see cref="Anvil.RegionFile"/> instead.
/// </summary>
public static class NbtIo
{
    public static CompoundTag LoadFile(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        return Load(raw);
    }

    public static CompoundTag Load(byte[] raw)
    {
        using Stream decompressed = Decompress(raw);
        using var reader = new NbtReader(decompressed, leaveOpen: true);
        NbtTag? tag = reader.ReadTag();
        return tag as CompoundTag
            ?? throw new InvalidDataException($"Root NBT tag was {tag?.TagType.ToString() ?? "null"}, expected Compound.");
    }

    /// <summary>Saves gzip-compressed, matching the format vanilla uses for its own standalone files.</summary>
    public static void SaveFile(string path, CompoundTag root)
    {
        using FileStream fs = File.Create(path);
        using var gzip = new GZipStream(fs, CompressionLevel.Optimal);
        using var writer = new NbtWriter(gzip, leaveOpen: true);
        writer.WriteTag(root);
    }

    private static Stream Decompress(byte[] raw)
    {
        var source = new MemoryStream(raw, writable: false);
        if (raw.Length >= 2 && raw[0] == 0x1f && raw[1] == 0x8b)
            return new GZipStream(source, CompressionMode.Decompress);
        if (raw.Length >= 2 && raw[0] == 0x78) // zlib header (0x78 0x01 / 0x78 0x9c / 0x78 0xda, ...)
            return new ZLibStream(source, CompressionMode.Decompress);
        return source; // assume already-raw, uncompressed NBT
    }
}
