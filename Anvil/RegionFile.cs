using System.IO.Compression;
using NoNBT;
using NoNBT.Tags;

namespace McWorldConverter.Anvil;

internal enum ChunkCompression : byte
{
    GZip = 1,
    Zlib = 2,
    None = 3,
    Lz4 = 4,
}

/// <summary>
/// Reads chunks from a single Anvil ".mca" region file (a 32x32 grid of chunks).
/// </summary>
public sealed class RegionFile : IDisposable
{
    private const int SectorSize = 4096;
    private const int ChunksPerSide = 32;

    private readonly FileStream _stream;
    private readonly string _directory;
    private readonly uint[] _locations = new uint[ChunksPerSide * ChunksPerSide]; // (sectorOffset << 8) | sectorCount
    private readonly uint[] _timestamps = new uint[ChunksPerSide * ChunksPerSide];

    public int RegionX { get; }
    public int RegionZ { get; }

    public RegionFile(string path)
    {
        // Filenames follow "r.<x>.<z>.mca".
        string name = Path.GetFileNameWithoutExtension(path);
        string[] parts = name.Split('.');
        if (parts.Length != 3 || parts[0] != "r" || !int.TryParse(parts[1], out int regionX) || !int.TryParse(parts[2], out int regionZ))
            throw new ArgumentException($"'{path}' is not a valid region file name (expected r.<x>.<z>.mca).", nameof(path));
        RegionX = regionX;
        RegionZ = regionZ;

        _directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        if (_stream.Length == 0)
            return; // empty placeholder region file: no chunks present

        if (_stream.Length < SectorSize * 2)
            throw new InvalidDataException($"'{path}' ({_stream.Length} bytes) is smaller than the minimum Anvil header size.");

        Span<byte> header = stackalloc byte[SectorSize * 2];
        _stream.ReadExactly(header);

        for (var i = 0; i < _locations.Length; i++)
        {
            int off = i * 4;
            _locations[i] = ReadUInt32BigEndian(header[off..]);
        }
        for (var i = 0; i < _timestamps.Length; i++)
        {
            int off = SectorSize + i * 4;
            _timestamps[i] = ReadUInt32BigEndian(header[off..]);
        }
    }

    private static uint ReadUInt32BigEndian(ReadOnlySpan<byte> b) =>
        (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]);

    private static int IndexOf(int localX, int localZ)
    {
        if ((uint)localX >= ChunksPerSide || (uint)localZ >= ChunksPerSide)
            throw new ArgumentOutOfRangeException(
                localX < 0 || localX >= ChunksPerSide ? nameof(localX) : nameof(localZ),
                "Local chunk coordinates must be in [0, 31].");
        return localX + localZ * ChunksPerSide;
    }

    /// <summary>True if the chunk at the given LOCAL (0..31) coordinates has data in this region file.</summary>
    public bool HasChunk(int localX, int localZ) => _locations[IndexOf(localX, localZ)] != 0;

    public DateTimeOffset GetTimestamp(int localX, int localZ) =>
        DateTimeOffset.FromUnixTimeSeconds(_timestamps[IndexOf(localX, localZ)]);

    /// <summary>Enumerates the local (x, z) coordinates (0..31) of every chunk present in this file.</summary>
    public IEnumerable<(int LocalX, int LocalZ)> EnumeratePresentChunks()
    {
        for (var z = 0; z < ChunksPerSide; z++)
        for (var x = 0; x < ChunksPerSide; x++)
            if (HasChunk(x, z))
                yield return (x, z);
    }

    /// <summary>Reads and decompresses the chunk at the given local (0..31) coordinates.</summary>
    public CompoundTag ReadChunk(int localX, int localZ)
    {
        uint entry = _locations[IndexOf(localX, localZ)];
        if (entry == 0)
            throw new InvalidOperationException($"No chunk present at local ({localX},{localZ}) in r.{RegionX}.{RegionZ}.mca.");

        long sectorOffset = entry >> 8;
        var sectorCount = (int)(entry & 0xFF);
        long byteOffset = sectorOffset * SectorSize;
        long allocatedBytes = (long)sectorCount * SectorSize;

        if (byteOffset + 5 > _stream.Length)
            throw new InvalidDataException($"Chunk ({localX},{localZ}) in r.{RegionX}.{RegionZ}.mca points past the end of the file.");

        _stream.Position = byteOffset;
        Span<byte> lengthAndType = stackalloc byte[5];
        _stream.ReadExactly(lengthAndType);
        int length = (lengthAndType[0] << 24) | (lengthAndType[1] << 16) | (lengthAndType[2] << 8) | lengthAndType[3];
        byte typeByte = lengthAndType[4];
        bool external = (typeByte & 0x80) != 0;
        var compression = (ChunkCompression)(typeByte & 0x7F);

        if (external)
        {
            int absoluteX = RegionX * ChunksPerSide + localX;
            int absoluteZ = RegionZ * ChunksPerSide + localZ;
            string mccPath = Path.Combine(_directory, $"c.{absoluteX}.{absoluteZ}.mcc");
            throw new NotSupportedException(
                $"Chunk ({localX},{localZ}) in r.{RegionX}.{RegionZ}.mca is an oversized chunk stored externally " +
                $"at '{mccPath}'. External-chunk support is unimplemented and unverified against the spec " +
                "-- confirm the .mcc framing before trusting this path.");
        }

        int payloadLength = length - 1; // 'length' includes the compression-type byte already read
        if (payloadLength < 0 || 5 + payloadLength > allocatedBytes)
            throw new InvalidDataException(
                $"Chunk ({localX},{localZ}) in r.{RegionX}.{RegionZ}.mca declares length {length}, which does not fit its {sectorCount} allocated sector(s).");

        var payload = new byte[payloadLength];
        _stream.ReadExactly(payload);

        using Stream decompressed = compression switch
        {
            ChunkCompression.GZip => new GZipStream(new MemoryStream(payload, writable: false), CompressionMode.Decompress),
            ChunkCompression.Zlib => new ZLibStream(new MemoryStream(payload, writable: false), CompressionMode.Decompress),
            ChunkCompression.None => new MemoryStream(payload, writable: false),
            ChunkCompression.Lz4 => throw new NotSupportedException(
                $"Chunk ({localX},{localZ}) in r.{RegionX}.{RegionZ}.mca uses LZ4 compression, which is unimplemented " +
                "and unverified against Minecraft's LZ4 framing -- confirm before trusting this path."),
            _ => throw new InvalidDataException(
                $"Chunk ({localX},{localZ}) in r.{RegionX}.{RegionZ}.mca has unknown compression type {(byte)compression}."),
        };

        using var reader = new NbtReader(decompressed, leaveOpen: true);
        NbtTag? tag = reader.ReadTag();
        return tag as CompoundTag
            ?? throw new InvalidDataException($"Chunk ({localX},{localZ}) root NBT tag was {tag?.TagType.ToString() ?? "null"}, expected Compound.");
    }

    public void Dispose() => _stream.Dispose();

    /// <summary>
    /// Writes a brand-new region file at <paramref name="path"/> containing exactly the given chunks,
    /// freshly sector-packed from scratch. There is no in-place incremental update here -- consistent
    /// with this project's "never convert in place" convention (CLAUDE.md §9), every write is a full
    /// region file built from whatever chunk set the caller supplies.
    /// </summary>
    /// <remarks>
    /// Always writes zlib (compression type 2), matching every chunk observed in the real sample
    /// world (CLAUDE.md §2: "all chunks compression type 2 (zlib). No .mcc external chunks."). A
    /// chunk that compresses to more than 255 sectors (~1MB) would need external .mcc storage, which
    /// this writer does not support -- same fail-closed stance as the reader's external-chunk path.
    /// </remarks>
    public static void WriteRegion(string path, IEnumerable<(int LocalX, int LocalZ, CompoundTag Chunk, uint Timestamp)> chunks)
    {
        var locations = new uint[ChunksPerSide * ChunksPerSide];
        var timestamps = new uint[ChunksPerSide * ChunksPerSide];

        using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            fs.SetLength(SectorSize * 2); // reserve header space, filled in properly below
            fs.Position = SectorSize * 2;

            var nextSector = 2;
            Span<byte> lengthAndType = stackalloc byte[5];
            foreach (var (localX, localZ, chunk, timestamp) in chunks)
            {
                try
                {
                    byte[] compressed;
                    using (var compMs = new MemoryStream())
                    {
                        using (var zlib = new ZLibStream(compMs, CompressionLevel.Optimal, leaveOpen: true))
                        using (var writer = new NbtWriter(zlib, leaveOpen: true))
                            writer.WriteTag(chunk);
                        compressed = compMs.ToArray();
                    }

                    int totalBytes = 5 + compressed.Length; // length(4) + compression type(1) + payload
                    int sectorCount = (totalBytes + SectorSize - 1) / SectorSize;
                    if (sectorCount > 255)
                        throw new NotSupportedException(
                            $"Chunk ({localX},{localZ}) destined for '{path}' compresses to {sectorCount} sectors " +
                            "(>255), which would require external .mcc storage -- unsupported by this writer.");

                    WriteUInt32BigEndian(lengthAndType, (uint)(compressed.Length + 1));
                    lengthAndType[4] = (byte)ChunkCompression.Zlib;
                    fs.Write(lengthAndType);
                    fs.Write(compressed);

                    int padding = sectorCount * SectorSize - totalBytes;
                    if (padding > 0) fs.Write(new byte[padding]);

                    int index = IndexOf(localX, localZ);
                    locations[index] = ((uint)nextSector << 8) | (uint)sectorCount;
                    timestamps[index] = timestamp;
                    nextSector += sectorCount;
                }
                catch (Exception ex) when (ex is not NotSupportedException)
                {
                    // Diagnostic context only -- re-thrown as-is otherwise (CLAUDE.md §9's own
                    // fail-closed stance: never swallow a write-path error, just say where it happened).
                    throw new InvalidOperationException(
                        $"Failed writing chunk ({localX},{localZ}) to '{path}' (compressed size attempt " +
                        $"in progress, timestamp {timestamp}): {ex.GetType().Name}: {ex.Message}", ex);
                }
            }

            Span<byte> header = new byte[SectorSize * 2];
            for (var i = 0; i < locations.Length; i++) WriteUInt32BigEndian(header[(i * 4)..], locations[i]);
            for (var i = 0; i < timestamps.Length; i++) WriteUInt32BigEndian(header[(SectorSize + i * 4)..], timestamps[i]);
            fs.Position = 0;
            fs.Write(header);
        }
    }

    private static void WriteUInt32BigEndian(Span<byte> b, uint value)
    {
        b[0] = (byte)(value >> 24);
        b[1] = (byte)(value >> 16);
        b[2] = (byte)(value >> 8);
        b[3] = (byte)value;
    }
}
