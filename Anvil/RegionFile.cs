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
}
