using System.IO;
using System.IO.Compression;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// One file inside an MPK archive. An entry read from an archive keeps its compressed bytes, so a rewrite stores the files
/// nobody changed exactly as they were; only a changed or new file is compressed again.
/// </summary>
public sealed class MpkEntry
{
    private byte[]? _data;

    public MpkEntry(string name, uint field0, uint field1, byte[] data)
    {
        Name = name;
        Field0 = field0;
        Field1 = field1;
        _data = data;
    }

    internal MpkEntry(string name, uint field0, uint field1, int size, byte[] compressed)
    {
        Name = name;
        Field0 = field0;
        Field1 = field1;
        Size = size;
        Compressed = compressed;
    }

    /// <summary>The file name inside the archive (ASCII, at most 255 characters).</summary>
    public string Name { get; }

    /// <summary>The first two directory fields (a time stamp and a flag in the stock archives), kept as they were.</summary>
    public uint Field0 { get; }

    public uint Field1 { get; }

    /// <summary>The compressed bytes as read from the archive; null for a file made in memory.</summary>
    internal byte[]? Compressed { get; }

    internal int Size { get; }

    /// <summary>The file's bytes (decompressed on first use).</summary>
    public byte[] Data => _data ??= Mpk.Inflate(Compressed!, Size);
}

/// <summary>
/// The client's MPK archive (gamedata.mpk, figures/Mskins/mskinNNN.mpk). Layout, as the client and the old Python tools read it:
/// "MPAK" and a version byte; four little-endian uints XOR-ed with their byte index (CRC32 of the compressed directory, its size,
/// the size of the compressed archive name, the file count); the zlib-compressed archive name; the zlib-compressed directory of
/// 284 bytes per file (a 256-byte name, then 7 uints: two kept fields, the offset in the uncompressed data, the size, the offset
/// in the compressed data, the compressed size, the CRC32 of the compressed bytes); then every file's zlib stream.
/// </summary>
public sealed class Mpk
{
    private const int NameBytes = 256;
    private const int DirectoryEntryBytes = NameBytes + 7 * 4;

    public Mpk(byte[] head, string archiveName, IEnumerable<MpkEntry> entries)
    {
        if (head.Length != 5) throw new ArgumentException("The MPK head has 5 bytes.", nameof(head));
        Head = head;
        ArchiveName = archiveName;
        Entries = entries.ToList();
    }

    /// <summary>"MPAK" and the version byte.</summary>
    public byte[] Head { get; }

    /// <summary>The name stored in the archive (e.g. "mskin097.mpk").</summary>
    public string ArchiveName { get; }

    public List<MpkEntry> Entries { get; }

    public MpkEntry? Find(string name) =>
        Entries.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));

    public static Mpk Read(byte[] bytes)
    {
        if (bytes.Length < 21 || bytes[0] != 'M' || bytes[1] != 'P' || bytes[2] != 'A' || bytes[3] != 'K')
            throw new InvalidDataException("Not an MPK archive.");
        var fields = new byte[16];
        for (int i = 0; i < 16; i++) fields[i] = (byte)(bytes[5 + i] ^ i);
        uint directorySize = BitConverter.ToUInt32(fields, 4);
        uint nameSize = BitConverter.ToUInt32(fields, 8);
        int count = (int)BitConverter.ToUInt32(fields, 12);
        int position = 21;
        string archiveName = Encoding.Latin1.GetString(Inflate(bytes.AsSpan(position, (int)nameSize).ToArray(), -1));
        position += (int)nameSize;
        byte[] directory = Inflate(bytes.AsSpan(position, (int)directorySize).ToArray(), count * DirectoryEntryBytes);
        position += (int)directorySize;
        var entries = new List<MpkEntry>(count);
        for (int i = 0; i < count; i++)
        {
            int at = i * DirectoryEntryBytes;
            string name = ReadName(directory.AsSpan(at, NameBytes));
            uint Field(int index) => BitConverter.ToUInt32(directory, at + NameBytes + index * 4);
            int size = (int)Field(3);
            int offset = (int)Field(4);
            int compressedSize = (int)Field(5);
            entries.Add(new MpkEntry(name, Field(0), Field(1), size, bytes.AsSpan(position + offset, compressedSize).ToArray()));
        }
        return new Mpk(bytes[..5], archiveName, entries);
    }

    public byte[] Write()
    {
        var data = new MemoryStream();
        var directory = new byte[Entries.Count * DirectoryEntryBytes];
        uint uncompressedOffset = 0;
        for (int i = 0; i < Entries.Count; i++)
        {
            MpkEntry entry = Entries[i];
            byte[] compressed = entry.Compressed ?? Deflate(entry.Data);
            int size = entry.Compressed != null ? entry.Size : entry.Data.Length;
            int at = i * DirectoryEntryBytes;
            WriteName(directory.AsSpan(at, NameBytes), entry.Name);
            uint[] fields = [entry.Field0, entry.Field1, uncompressedOffset, (uint)size, (uint)data.Length, (uint)compressed.Length, Crc32.Of(compressed)];
            for (int f = 0; f < fields.Length; f++)
                BitConverter.TryWriteBytes(directory.AsSpan(at + NameBytes + f * 4, 4), fields[f]);
            data.Write(compressed);
            uncompressedOffset += (uint)size;
        }
        byte[] name = Deflate(Encoding.Latin1.GetBytes(ArchiveName));
        byte[] compressedDirectory = Deflate(directory);
        var output = new MemoryStream();
        output.Write(Head);
        var header = new byte[16];
        BitConverter.TryWriteBytes(header.AsSpan(0, 4), Crc32.Of(compressedDirectory));
        BitConverter.TryWriteBytes(header.AsSpan(4, 4), (uint)compressedDirectory.Length);
        BitConverter.TryWriteBytes(header.AsSpan(8, 4), (uint)name.Length);
        BitConverter.TryWriteBytes(header.AsSpan(12, 4), (uint)Entries.Count);
        for (int i = 0; i < 16; i++) header[i] ^= (byte)i;
        output.Write(header);
        output.Write(name);
        output.Write(compressedDirectory);
        data.Position = 0;
        data.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>
    /// Sorts the files by name, case ignored, as every stock archive is: the client finds a file by binary search (game.dll
    /// 0x731FC3), and in an unsorted archive most textures are never found and show purple (2026-12-05).
    /// </summary>
    public void SortByName() => Entries.Sort((a, b) => string.CompareOrdinal(a.Name.ToLowerInvariant(), b.Name.ToLowerInvariant()));

    /// <summary>True when the files are sorted by name, case ignored, with no name twice.</summary>
    public bool IsSortedAndUnique()
    {
        for (int i = 1; i < Entries.Count; i++)
            if (string.CompareOrdinal(Entries[i - 1].Name.ToLowerInvariant(), Entries[i].Name.ToLowerInvariant()) >= 0)
                return false;
        return true;
    }

    internal static byte[] Inflate(byte[] compressed, int expectedSize)
    {
        using var input = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        var output = expectedSize > 0 ? new MemoryStream(expectedSize) : new MemoryStream();
        input.CopyTo(output);
        byte[] result = output.ToArray();
        if (expectedSize >= 0 && result.Length != expectedSize)
            throw new InvalidDataException($"An MPK stream inflated to {result.Length} bytes, {expectedSize} expected.");
        return result;
    }

    internal static byte[] Deflate(byte[] data)
    {
        var output = new MemoryStream();
        using (var stream = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            stream.Write(data);
        return output.ToArray();
    }

    private static string ReadName(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? field : field[..end]);
    }

    private static void WriteName(Span<byte> field, string name)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(name);
        if (bytes.Length >= NameBytes || name.Any(c => c > 127))
            throw new ArgumentException($"MPK file name not ASCII or too long: {name}");
        field.Clear();
        bytes.CopyTo(field);
    }
}

/// <summary>The zlib CRC32 (polynomial 0xEDB88320), as the MPK directory stores it.</summary>
public static class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Of(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in bytes) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }
}
