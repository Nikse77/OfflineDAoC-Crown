using System.IO;
namespace OfflineDaoc.ArmorSets;

/// <summary>
/// The game's DDS textures. The owner's textures are DXT1 with a full mip chain, encoded as the Python tool
/// build_crown_royal.py did (same block encoder, so a painting gives the same top level), with the same 128-byte header.
/// </summary>
public static class Dds
{
    // The header of the owner's textures in mskin097.mpk (originally the stock crown texture's): height, width, top level size
    // and mip count are written per texture. The last 8 bytes ("DDSX" area, all 0xFF) are kept as the stock header has them.
    private const string HeaderHex =
        "444453207c00000007100a00000200000001000000000100000000000a000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000002000000004000000445854310000000000000000" +
        "000000000000000000000000081040000000000044445358ffffffffffffffff";

    private static readonly byte[] HeaderTemplate = Convert.FromHexString(HeaderHex);

    public const int HeaderBytes = 128;

    /// <summary>A DXT1 texture with every mip level down to 1x1.</summary>
    public static byte[] EncodeDxt1(RgbImage image)
    {
        var levels = new List<byte[]>();
        RgbImage current = image;
        while (true)
        {
            levels.Add(Dxt.EncodeDxt1(current));
            if (current.Width == 1 && current.Height == 1) break;
            current = current.HalfSize();
        }
        var header = (byte[])HeaderTemplate.Clone();
        BitConverter.TryWriteBytes(header.AsSpan(12, 4), (uint)image.Height);
        BitConverter.TryWriteBytes(header.AsSpan(16, 4), (uint)image.Width);
        BitConverter.TryWriteBytes(header.AsSpan(20, 4), (uint)levels[0].Length);
        BitConverter.TryWriteBytes(header.AsSpan(28, 4), (uint)levels.Count);
        return [.. header, .. levels.SelectMany(level => level)];
    }

    public static int Width(byte[] dds) => (int)BitConverter.ToUInt32(dds, 16);

    public static int Height(byte[] dds) => (int)BitConverter.ToUInt32(dds, 12);

    /// <summary>"DXT1", "DXT3" or "DXT5".</summary>
    public static string FourCc(byte[] dds) => System.Text.Encoding.ASCII.GetString(dds, 84, 4);

    /// <summary>The top level of a DXT1, DXT3 or DXT5 texture as an RGB picture (alpha dropped): the templates for the owner.</summary>
    public static RgbImage DecodeTopLevel(byte[] dds)
    {
        if (dds.Length < HeaderBytes || dds[0] != 'D' || dds[1] != 'D' || dds[2] != 'S')
            throw new InvalidDataException("Not a DDS texture.");
        int w = Width(dds), h = Height(dds);
        string format = FourCc(dds);
        int blockBytes = format switch
        {
            "DXT1" => 8,
            "DXT3" or "DXT5" => 16,
            _ => throw new InvalidDataException($"Unsupported DDS format {format}."),
        };
        var image = new RgbImage(w, h);
        int position = HeaderBytes;
        for (int by = 0; by < Math.Max(h, 4); by += 4)
            for (int bx = 0; bx < Math.Max(w, 4); bx += 4)
            {
                int colour = position + blockBytes - 8;
                var palette = Dxt.Palette(BitConverter.ToUInt16(dds, colour), BitConverter.ToUInt16(dds, colour + 2), format == "DXT1");
                uint bits = BitConverter.ToUInt32(dds, colour + 4);
                for (int k = 0; k < 16; k++)
                {
                    int x = bx + k % 4, y = by + k / 4;
                    if (x < w && y < h) image[x, y] = palette[(bits >> (2 * k)) & 3];
                }
                position += blockBytes;
            }
        return image;
    }
}

/// <summary>The DXT1 block encoder of build_crown_royal.py (principal axis by power iteration, end points on that axis).</summary>
public static class Dxt
{
    public static byte[] EncodeDxt1(RgbImage image)
    {
        int w = image.Width, h = image.Height;
        var output = new List<byte>();
        var block = new (int R, int G, int B)[16];
        for (int by = 0; by < Math.Max(h, 4); by += 4)
            for (int bx = 0; bx < Math.Max(w, 4); bx += 4)
            {
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                    {
                        var p = image[Math.Min(bx + i, w - 1), Math.Min(by + j, h - 1)];
                        block[j * 4 + i] = (p.R, p.G, p.B);
                    }
                output.AddRange(EncodeBlock(block));
            }
        return output.ToArray();
    }

    internal static byte[] EncodeBlock((int R, int G, int B)[] pix)
    {
        static int C(in (int R, int G, int B) p, int i) => i == 0 ? p.R : i == 1 ? p.G : p.B;
        var mean = new double[3];
        for (int i = 0; i < 3; i++)
        {
            int sum = 0;
            foreach (var p in pix) sum += C(p, i);
            mean[i] = sum / 16.0;
        }
        var cov = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                double acc = 0;
                foreach (var p in pix) acc += (C(p, i) - mean[i]) * (C(p, j) - mean[j]);
                cov[i, j] = acc;
            }
        double[] axis = [1.0, 1.0, 1.0];
        for (int it = 0; it < 8; it++)
        {
            var a = new double[3];
            for (int i = 0; i < 3; i++)
            {
                double acc = 0;
                for (int j = 0; j < 3; j++) acc += cov[i, j] * axis[j];
                a[i] = acc;
            }
            double m = Math.Max(Math.Max(Math.Abs(a[0]), Math.Abs(a[1])), Math.Abs(a[2]));
            if (m < 1e-9) break;
            axis = [a[0] / m, a[1] / m, a[2] / m];
        }
        int hi = 0, lo = 0;
        double best = double.NegativeInfinity, worst = double.PositiveInfinity;
        for (int k = 0; k < 16; k++)
        {
            double acc = 0;
            for (int i = 0; i < 3; i++) acc += (C(pix[k], i) - mean[i]) * axis[i];
            if (acc > best) { best = acc; hi = k; }
            if (acc < worst) { worst = acc; lo = k; }
        }
        int c0 = Rgb565(pix[hi]), c1 = Rgb565(pix[lo]);
        if (c0 < c1) (c0, c1) = (c1, c0);
        uint bits = 0;
        if (c0 != c1)
        {
            var palette = Palette((ushort)c0, (ushort)c1, true);
            for (int k = 0; k < 16; k++)
            {
                int pick = 0, pickDistance = int.MaxValue;
                for (int j = 0; j < 4; j++)
                {
                    int dr = pix[k].R - palette[j].R, dg = pix[k].G - palette[j].G, db = pix[k].B - palette[j].B;
                    int d = dr * dr + dg * dg + db * db;
                    if (d < pickDistance) { pickDistance = d; pick = j; }
                }
                bits |= (uint)pick << (2 * k);
            }
        }
        var result = new byte[8];
        BitConverter.TryWriteBytes(result.AsSpan(0, 2), (ushort)c0);
        BitConverter.TryWriteBytes(result.AsSpan(2, 2), (ushort)c1);
        BitConverter.TryWriteBytes(result.AsSpan(4, 4), bits);
        return result;
    }

    internal static int Rgb565((int R, int G, int B) c) => ((c.R >> 3) << 11) | ((c.G >> 2) << 5) | (c.B >> 3);

    internal static (byte R, byte G, byte B) Unpack565(int v)
    {
        int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
        return ((byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)));
    }

    /// <summary>
    /// The four colours of a block. For DXT1 with c0 &lt;= c1 the third is the midpoint and the fourth transparent (black here);
    /// the encoder never writes that mode except for a flat block, whose indexes are all 0. DXT3/DXT5 always use four colours.
    /// </summary>
    internal static (byte R, byte G, byte B)[] Palette(ushort c0, ushort c1, bool dxt1)
    {
        var a = Unpack565(c0);
        var b = Unpack565(c1);
        if (!dxt1 || c0 > c1)
            return [a, b,
                ((byte)((2 * a.R + b.R) / 3), (byte)((2 * a.G + b.G) / 3), (byte)((2 * a.B + b.B) / 3)),
                ((byte)((a.R + 2 * b.R) / 3), (byte)((a.G + 2 * b.G) / 3), (byte)((a.B + 2 * b.B) / 3))];
        return [a, b, ((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2)), (0, 0, 0)];
    }
}
