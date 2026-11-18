#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// Turns a map image of the game client (a DDS file of <c>ui\custom\Maps</c>) into a PNG a browser can show (owner 2026-11-18). The client's
/// files are only read, never copied into the project: the web service converts a zone map the first time it is asked for.
/// </summary>
internal static class MapImage
{
    private const int HeaderSize = 128;
    private const int MaximumSide = 4096;

    /// <summary>The PNG of the DDS file, or null when it is not a format the client's maps use (DXT1, DXT3, DXT5, 24 and 32 bit).</summary>
    public static byte[]? DdsToPng(ReadOnlySpan<byte> dds)
    {
        if (dds.Length < HeaderSize || dds[0] != 'D' || dds[1] != 'D' || dds[2] != 'S' || dds[3] != ' ')
            return null;
        int height = BinaryPrimitives.ReadInt32LittleEndian(dds[12..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(dds[16..]);
        if (width < 1 || height < 1 || width > MaximumSide || height > MaximumSide)
            return null;
        string fourCc = System.Text.Encoding.ASCII.GetString(dds.Slice(84, 4));
        ReadOnlySpan<byte> data = dds[HeaderSize..];
        byte[]? rgba = fourCc switch
        {
            "DXT1" => Block(data, width, height, 8, alphaBlock: false),
            "DXT3" => Block(data, width, height, 16, alphaBlock: true, interpolatedAlpha: false),
            "DXT5" => Block(data, width, height, 16, alphaBlock: true, interpolatedAlpha: true),
            _ => Raw(dds, data, width, height),
        };
        return rgba == null ? null : Png(rgba, width, height);
    }

    private static byte[]? Raw(ReadOnlySpan<byte> header, ReadOnlySpan<byte> data, int width, int height)
    {
        int bits = BinaryPrimitives.ReadInt32LittleEndian(header[88..]);
        if (bits is not (24 or 32))
            return null;
        int bytes = bits / 8;
        if (data.Length < (long)width * height * bytes)
            return null;
        uint red = BinaryPrimitives.ReadUInt32LittleEndian(header[92..]);
        uint green = BinaryPrimitives.ReadUInt32LittleEndian(header[96..]);
        uint blue = BinaryPrimitives.ReadUInt32LittleEndian(header[100..]);
        uint alpha = BinaryPrimitives.ReadUInt32LittleEndian(header[104..]);
        if (red == 0 && green == 0 && blue == 0) { red = 0x00FF0000; green = 0x0000FF00; blue = 0x000000FF; }
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            uint value = 0;
            for (int b = 0; b < bytes; b++) value |= (uint)data[i * bytes + b] << (8 * b);
            rgba[i * 4] = Channel(value, red);
            rgba[i * 4 + 1] = Channel(value, green);
            rgba[i * 4 + 2] = Channel(value, blue);
            rgba[i * 4 + 3] = alpha == 0 ? (byte)255 : Channel(value, alpha);
        }
        return rgba;
    }

    private static byte Channel(uint value, uint mask)
    {
        if (mask == 0) return 0;
        int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        uint max = mask >> shift;
        return (byte)(((value & mask) >> shift) * 255 / max);
    }

    private static byte[]? Block(ReadOnlySpan<byte> data, int width, int height, int blockBytes, bool alphaBlock, bool interpolatedAlpha = false)
    {
        int blocksX = (width + 3) / 4, blocksY = (height + 3) / 4;
        if (data.Length < (long)blocksX * blocksY * blockBytes)
            return null;
        var rgba = new byte[width * height * 4];
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alphas = stackalloc byte[16];
        int position = 0;
        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                ReadOnlySpan<byte> block = data.Slice(position, blockBytes);
                position += blockBytes;
                if (alphaBlock) Alphas(block[..8], interpolatedAlpha, alphas);
                ReadOnlySpan<byte> color = block[(blockBytes - 8)..];
                ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(color), c1 = BinaryPrimitives.ReadUInt16LittleEndian(color[2..]);
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(color[4..]);
                Palette(c0, c1, alphaBlock, colors);
                for (int i = 0; i < 16; i++)
                {
                    int x = bx * 4 + i % 4, y = by * 4 + i / 4;
                    if (x >= width || y >= height) continue;
                    int index = (int)((bits >> (2 * i)) & 3);
                    int target = (y * width + x) * 4;
                    rgba[target] = colors[index * 4];
                    rgba[target + 1] = colors[index * 4 + 1];
                    rgba[target + 2] = colors[index * 4 + 2];
                    rgba[target + 3] = alphaBlock ? alphas[i] : colors[index * 4 + 3];
                }
            }
        }
        return rgba;
    }

    private static void Palette(ushort c0, ushort c1, bool opaqueOnly, Span<byte> palette)
    {
        (int r0, int g0, int b0) = Unpack(c0);
        (int r1, int g1, int b1) = Unpack(c1);
        Set(palette, 0, r0, g0, b0, 255);
        Set(palette, 1, r1, g1, b1, 255);
        if (c0 > c1 || opaqueOnly)
        {
            Set(palette, 2, (2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3, 255);
            Set(palette, 3, (r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3, 255);
        }
        else
        {
            Set(palette, 2, (r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2, 255);
            Set(palette, 3, 0, 0, 0, 0);
        }
    }

    private static (int, int, int) Unpack(ushort c) => (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);

    private static void Set(Span<byte> palette, int index, int r, int g, int b, int a)
    {
        palette[index * 4] = (byte)r; palette[index * 4 + 1] = (byte)g; palette[index * 4 + 2] = (byte)b; palette[index * 4 + 3] = (byte)a;
    }

    private static void Alphas(ReadOnlySpan<byte> block, bool interpolated, Span<byte> alphas)
    {
        if (!interpolated)
        {
            for (int i = 0; i < 16; i++)
                alphas[i] = (byte)(((block[i / 2] >> (4 * (i % 2))) & 15) * 17);
            return;
        }
        int a0 = block[0], a1 = block[1];
        Span<int> table = stackalloc int[8];
        table[0] = a0; table[1] = a1;
        if (a0 > a1)
            for (int i = 1; i <= 6; i++) table[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        else
        {
            for (int i = 1; i <= 4; i++) table[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            table[6] = 0; table[7] = 255;
        }
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)block[2 + i] << (8 * i);
        for (int i = 0; i < 16; i++) alphas[i] = (byte)table[(int)((bits >> (3 * i)) & 7)];
    }

    /* ---------------- PNG ---------------- */

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static void Chunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length);
        output.Write(number);
        byte[] name = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(name);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(name, data));
        output.Write(number);
    }

    /// <summary>A PNG (8 bit RGBA) of the pixels, rows from the top.</summary>
    public static byte[] Png(byte[] rgba, int width, int height)
    {
        using var output = new MemoryStream();
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; header[9] = 6; header[10] = 0; header[11] = 0; header[12] = 0;
        Chunk(output, "IHDR", header);
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * width * 4, width * 4);
            }
        }
        Chunk(output, "IDAT", raw.ToArray());
        Chunk(output, "IEND", []);
        return output.ToArray();
    }
}
