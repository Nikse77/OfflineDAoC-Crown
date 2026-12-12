using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OfflineDaoc.ArmorSets;

/// <summary>An RGB picture, 3 bytes a pixel, rows from the top.</summary>
public sealed class RgbImage
{
    public RgbImage(int width, int height, byte[]? pixels = null)
    {
        if (width < 1 || height < 1) throw new ArgumentException("An image has at least one pixel.");
        Width = width;
        Height = height;
        Pixels = pixels ?? new byte[width * height * 3];
        if (Pixels.Length != width * height * 3) throw new ArgumentException("Pixel buffer size does not match the image.");
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public (byte R, byte G, byte B) this[int x, int y]
    {
        get { int i = (y * Width + x) * 3; return (Pixels[i], Pixels[i + 1], Pixels[i + 2]); }
        set { int i = (y * Width + x) * 3; Pixels[i] = value.R; Pixels[i + 1] = value.G; Pixels[i + 2] = value.B; }
    }

    /// <summary>Half the size (at least 1x1), each pixel the rounded average of the pixels it covers: the next mip level.</summary>
    public RgbImage HalfSize()
    {
        int w = Math.Max(1, Width / 2), h = Math.Max(1, Height / 2);
        int sx = Width / w, sy = Height / h;
        var half = new RgbImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int j = 0; j < sy; j++)
                        for (int i = 0; i < sx; i++)
                            sum += Pixels[((y * sy + j) * Width + x * sx + i) * 3 + c];
                    int n = sx * sy;
                    half.Pixels[(y * w + x) * 3 + c] = (byte)((sum + n / 2) / n);
                }
        return half;
    }

    /// <summary>A Lanczos-3 resize (separable), for a painting made at another size than the game's texture.</summary>
    public RgbImage Resize(int width, int height)
    {
        if (width == Width && height == Height) return new RgbImage(width, height, (byte[])Pixels.Clone());
        double[] horizontal = Resample(Pixels.Select(b => (double)b).ToArray(), Width, Height, width, true);
        double[] both = Resample(horizontal, width, Height, height, false);
        return new RgbImage(width, height, both.Select(v => (byte)Math.Clamp((int)Math.Round(v), 0, 255)).ToArray());
    }

    private static double[] Resample(double[] source, int width, int height, int size, bool alongX)
    {
        int from = alongX ? width : height;
        int outW = alongX ? size : width, outH = alongX ? height : size;
        var result = new double[outW * outH * 3];
        double scale = (double)from / size;
        double support = 3 * Math.Max(1, scale);
        for (int o = 0; o < size; o++)
        {
            double center = (o + 0.5) * scale;
            int first = Math.Max(0, (int)Math.Floor(center - support)), last = Math.Min(from - 1, (int)Math.Ceiling(center + support));
            var weights = new double[last - first + 1];
            double total = 0;
            for (int k = first; k <= last; k++)
            {
                double t = (k + 0.5 - center) / Math.Max(1, scale);
                total += weights[k - first] = Lanczos(t);
            }
            for (int line = 0; line < (alongX ? height : width); line++)
                for (int c = 0; c < 3; c++)
                {
                    double v = 0;
                    for (int k = first; k <= last; k++)
                    {
                        int src = alongX ? (line * width + k) * 3 + c : (k * width + line) * 3 + c;
                        v += source[src] * weights[k - first];
                    }
                    int dst = alongX ? (line * outW + o) * 3 + c : (o * outW + line) * 3 + c;
                    result[dst] = total == 0 ? 0 : v / total;
                }
        }
        return result;
    }

    private static double Lanczos(double t)
    {
        t = Math.Abs(t);
        if (t < 1e-9) return 1;
        if (t >= 3) return 0;
        double p = Math.PI * t;
        return 3 * Math.Sin(p) * Math.Sin(p / 3) / (p * p);
    }
}

/// <summary>PNG files in and out (WPF codecs). The alpha channel of a painting is dropped, as the Python tools did.</summary>
public static class Png
{
    public static RgbImage Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Load(stream);
    }

    public static RgbImage Load(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var raw = new byte[w * h * 4];
        bgra.CopyPixels(raw, w * 4, 0);
        var image = new RgbImage(w, h);
        for (int i = 0, o = 0; i < raw.Length; i += 4, o += 3)
        {
            image.Pixels[o] = raw[i + 2];
            image.Pixels[o + 1] = raw[i + 1];
            image.Pixels[o + 2] = raw[i];
        }
        return image;
    }

    public static void Save(RgbImage image, string path)
    {
        using var stream = File.Create(path);
        Save(image, stream);
    }

    public static void Save(RgbImage image, Stream stream)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Rgb24, null, image.Pixels, image.Width * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        // Owner 2026-12-12: the encoder seeks in its stream; a new zip entry cannot ("Specified method is not supported" on
        // Download template). The PNG is made in memory and then copied, so any stream will do.
        using var memory = new MemoryStream();
        encoder.Save(memory);
        memory.Position = 0;
        memory.CopyTo(stream);
    }
}
