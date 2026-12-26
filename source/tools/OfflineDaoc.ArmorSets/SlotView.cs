using System.IO;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OfflineDaoc.ArmorSets.Studio;

/// <summary>One of the six Catacombs textures of the set on screen: what the game has now and the owner's new painting.</summary>
public sealed class SlotView : INotifyPropertyChanged
{
    private string _texture = "";
    private ImageSource? _newImage;
    private string _note = "";

    public SlotView(int column, string stockTexture, (int Width, int Height) gameSize, ImageSource? currentImage, string currentLabel)
    {
        Column = column;
        StockTexture = stockTexture;
        GameSize = gameSize;
        CurrentImage = currentImage;
        CurrentLabel = currentLabel;
    }

    public int Column { get; }
    public string StockTexture { get; }
    public (int Width, int Height) GameSize { get; }
    public string ColumnName => ArmorCatalog.ColumnName(Column);
    public ImageSource? CurrentImage { get; }
    public string CurrentLabel { get; }

    /// <summary>The texture's name in the game (cata_&lt;look&gt;_&lt;stock&gt;); empty while a new set has no valid name.</summary>
    public string Texture
    {
        get => _texture;
        set { _texture = value; Changed(); Changed(nameof(FileName)); }
    }

    public string FileName => Texture.Length > 0 ? $"{Texture}.png" : $"(name the set first) ...{StockTexture}.png";

    /// <summary>The owner's PNG as painted (kept in runtime\armor-sets\paintings) and its picture.</summary>
    public byte[]? PngBytes { get; private set; }
    public RgbImage? Painting { get; private set; }

    public ImageSource? NewImage
    {
        get => _newImage;
        private set { _newImage = value; Changed(); }
    }

    public string Note
    {
        get => _note;
        set { _note = value; Changed(); }
    }

    public void SetPainting(byte[] png, string source)
    {
        RgbImage painting = Png.Load(new MemoryStream(png));
        RgbImage sized = painting.Width == GameSize.Width && painting.Height == GameSize.Height
            ? painting
            : painting.Resize(GameSize.Width, GameSize.Height);
        PngBytes = png;
        Painting = painting;
        NewImage = Images.ToBitmap(Dds.DecodeTopLevel(Dds.EncodeDxt1(sized)));
        Note = painting.Width == GameSize.Width && painting.Height == GameSize.Height
            ? $"{source}: {painting.Width}x{painting.Height}, the game's size."
            : $"{source}: {painting.Width}x{painting.Height}, will be resized to {GameSize.Width}x{GameSize.Height}.";
    }

    public void Clear()
    {
        PngBytes = null;
        Painting = null;
        NewImage = null;
        Note = "";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class Images
{
    public static BitmapSource ToBitmap(RgbImage image)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Rgb24, null, image.Pixels, image.Width * 3);
        bitmap.Freeze();
        return bitmap;
    }
}
