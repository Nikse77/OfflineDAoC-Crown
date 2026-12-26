using System.IO;
using System.Text;
using NUnit.Framework;

namespace OfflineDaoc.ArmorSets.Tests;

/// <summary>Owner 2026-12-12: the core's pure parts, on made-up data (no client needed).</summary>
public class CoreTests
{
    [Test]
    public void AFlatBlockHasOneColourAndNoIndexes()
    {
        var block = Enumerable.Repeat((200, 100, 50), 16).ToArray();
        byte[] encoded = Dxt.EncodeBlock(block);
        Assert.That(BitConverter.ToUInt16(encoded, 0), Is.EqualTo(BitConverter.ToUInt16(encoded, 2)));
        Assert.That(BitConverter.ToUInt32(encoded, 4), Is.Zero);
    }

    [Test]
    public void TwoColoursOnTheGridComeBackExactly()
    {
        var image = new RgbImage(4, 4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                image[x, y] = x < 2 ? ((byte)255, (byte)255, (byte)0) : ((byte)0, (byte)0, (byte)255);
        byte[] dds = Dds.EncodeDxt1(image);
        RgbImage back = Dds.DecodeTopLevel(dds);
        Assert.That(back.Pixels, Is.EqualTo(image.Pixels));
    }

    [Test]
    public void ATextureCarriesEveryMipLevel()
    {
        byte[] dds = Dds.EncodeDxt1(new RgbImage(8, 4));
        Assert.Multiple(() =>
        {
            Assert.That(Dds.Width(dds), Is.EqualTo(8));
            Assert.That(Dds.Height(dds), Is.EqualTo(4));
            Assert.That(BitConverter.ToUInt32(dds, 28), Is.EqualTo(4), "8x4, 4x2, 2x1, 1x1");
            Assert.That(dds.Length, Is.EqualTo(Dds.HeaderBytes + 16 + 8 + 8 + 8));
            Assert.That(Dds.FourCc(dds), Is.EqualTo("DXT1"));
        });
    }

    [Test]
    public void AMipPixelIsTheRoundedAverage()
    {
        var image = new RgbImage(2, 2, [0, 0, 0, 1, 1, 1, 1, 1, 1, 0, 0, 255]);
        RgbImage half = image.HalfSize();
        Assert.That(half.Pixels, Is.EqualTo(new byte[] { 1, 1, 64 }));
    }

    [Test]
    public void APngGoesIntoAZipAndComesBack()
    {
        var image = new RgbImage(8, 4);
        for (int i = 0; i < image.Pixels.Length; i++) image.Pixels[i] = (byte)(i * 7);
        var zipBytes = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(zipBytes, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        using (Stream entry = zip.CreateEntry("a.png").Open())
            Png.Save(image, entry);   // a new zip entry cannot seek
        zipBytes.Position = 0;
        using var read = new System.IO.Compression.ZipArchive(zipBytes, System.IO.Compression.ZipArchiveMode.Read);
        var copy = new MemoryStream();
        using (Stream entry = read.GetEntry("a.png")!.Open()) entry.CopyTo(copy);
        copy.Position = 0;
        Assert.That(Png.Load(copy).Pixels, Is.EqualTo(image.Pixels));
    }

    [Test]
    public void APaintingOfAnotherSizeIsResized()
    {
        var image = new RgbImage(10, 20);
        Array.Fill(image.Pixels, (byte)120);
        RgbImage resized = image.Resize(4, 8);
        Assert.That(resized.Width, Is.EqualTo(4));
        Assert.That(resized.Pixels.All(b => b == 120), Is.True, "a flat picture stays flat");
    }

    [Test]
    public void ATableGivesItsRowsByNumber()
    {
        var table = new GameTable("pskins.csv", Encoding.Latin1.GetBytes("Information,,Skin\r\n5,a,b\r\n7,c,d\r\n"));
        Assert.That(table.MaxId, Is.EqualTo(7));
        Assert.That(table.Rows.Keys, Is.EquivalentTo(new[] { 5, 7 }));
        Assert.That(table.Rows[7], Is.EqualTo(new[] { "7", "c", "d" }));
    }

    private const string List = "model;like;name;pictures\n4842;46;Royal Armor Breast;man=cata_royal_a woman=cata_royal_b\n" +
                                "4907;63;Red Helm - Cap;helm=helm_red\n";

    [Test]
    public void AListComesBackAsItWasWritten()
    {
        SetList list = SetList.Read(Encoding.ASCII.GetBytes(List));
        Assert.Multiple(() =>
        {
            Assert.That(Encoding.ASCII.GetString(list.Write()), Is.EqualTo(List));
            Assert.That(Encoding.ASCII.GetString(SetList.Read(Encoding.ASCII.GetBytes(List.Replace("\n", "\r\n"))).Write()), Is.EqualTo(List), "line ends of Windows");
            Assert.That(list.MaxModel, Is.EqualTo(4907));
            Assert.That(list.Rows[0].Helm, Is.Null);
            Assert.That(list.Rows[0].Pictures, Is.EqualTo(new[] { ("man", "cata_royal_a"), ("woman", "cata_royal_b") }));
            Assert.That(list.Rows[1].Helm, Is.EqualTo("helm_red"));
        });
    }

    [Test]
    public void AChangeGivesANewListAndLeavesTheOldOne()
    {
        SetList list = SetList.Read(Encoding.ASCII.GetBytes(List));
        SetList more = list.With([new SetRow(4908, 62, "Blue Helm - Hood", [("helm", "helm_blue")])]);
        SetList renamed = more.Renamed(new Dictionary<int, string> { [4907] = "Pink Helm - Cap" });
        Assert.Multiple(() =>
        {
            Assert.That(list.Rows, Has.Count.EqualTo(2));
            Assert.That(more.Rows.Select(r => r.Model), Is.EqualTo(new[] { 4842, 4907, 4908 }));
            Assert.That(renamed.Rows.Select(r => r.Name), Is.EqualTo(new[] { "Royal Armor Breast", "Pink Helm - Cap", "Blue Helm - Hood" }));
            Assert.Throws<InvalidDataException>(() => list.With([new SetRow(4842, 46, "Twice", [("arms", "x")])]), "a number twice");
            Assert.Throws<ArgumentException>(() => list.With([new SetRow(5000, 46, "Semi;colon", [("arms", "x")])]).Write());
        });
    }

    [TestCase("4842;46;No Pictures;")]
    [TestCase("4842;46;Three Fields")]
    [TestCase("x;46;No Number;man=a")]
    [TestCase("4842;46;No Part;man")]
    public void ABrokenLineIsRefused(string line) =>
        Assert.Throws<InvalidDataException>(() => SetList.Read(Encoding.ASCII.GetBytes($"model;like;name;pictures\n{line}\n")));

    [TestCase("Royal Dragon Plate", true)]
    [TestCase("King's Guard-2", true)]
    [TestCase("ab", false)]
    [TestCase("Bad,Name", false)]
    [TestCase("1Plate", false)]
    [TestCase("Plate ", false)]
    [TestCase("Two  Spaces", false)]
    public void SetNames(string name, bool valid) => Assert.That(ArmorCatalog.IsValidName(name), Is.EqualTo(valid));

    [Test]
    public void TheLookIsTheNamesLettersAndDigits() => Assert.That(ArmorCatalog.Look("King's Guard-2"), Is.EqualTo("kingsguard2"));

    [TestCase("cata_royal_pltbody01_03_m", "pltbody01_03_m")]
    [TestCase("cata_guard_chnbody05_02_f", "chnbody05_02_f")]
    [TestCase("pltbody01_03_m", "pltbody01_03_m")]
    public void TheStockLayoutOfAnOwnerTexture(string texture, string stock) => Assert.That(ArmorCatalog.StockOf(texture), Is.EqualTo(stock));
}
