using System.IO;
using System.IO.Compression;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>One file inside an MPK archive, decompressed on first use.</summary>
public sealed class MpkEntry
{
    private readonly byte[] _compressed;
    private readonly int _size;
    private byte[]? _data;

    internal MpkEntry(string name, int size, byte[] compressed)
    {
        Name = name;
        _size = size;
        _compressed = compressed;
    }

    /// <summary>The file name inside the archive.</summary>
    public string Name { get; }

    public byte[] Data => _data ??= Mpk.Inflate(_compressed, _size);
}

/// <summary>
/// The original client's MPK archive (gamedata.mpk, figures/Mskins/mskinNNN.mpk), only read. Layout:
/// "MPAK" and a version byte; four little-endian uints XOR-ed with their byte index (CRC32 of the compressed directory, its size,
/// the size of the compressed archive name, the file count); the zlib-compressed archive name; the zlib-compressed directory of
/// 284 bytes per file (a 256-byte name, then 7 uints: two kept fields, the offset in the uncompressed data, the size, the offset
/// in the compressed data, the compressed size, the CRC32 of the compressed bytes); then every file's zlib stream.
/// </summary>
public sealed class Mpk
{
    private const int NameBytes = 256;
    private const int DirectoryEntryBytes = NameBytes + 7 * 4;

    private Mpk(IReadOnlyList<MpkEntry> entries) => Entries = entries;

    public IReadOnlyList<MpkEntry> Entries { get; }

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
            entries.Add(new MpkEntry(name, size, bytes.AsSpan(position + offset, compressedSize).ToArray()));
        }
        return new Mpk(entries);
    }

    internal static byte[] Inflate(byte[] compressed, int expectedSize)
    {
        using var input = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        var output = new MemoryStream(expectedSize);
        input.CopyTo(output);
        byte[] result = output.ToArray();
        if (result.Length != expectedSize)
            throw new InvalidDataException($"An MPK stream inflated to {result.Length} bytes, {expectedSize} expected.");
        return result;
    }

    private static string ReadName(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? field : field[..end]);
    }
}
