using System.IO;
using System.Text;
using NUnit.Framework;

namespace OfflineDaoc.ArmorSets.Tests;

/// <summary>Owner 2026-12-12: the core's pure parts, on made-up data (no client needed).</summary>
public class CoreTests
{
    [Test]
    public void TheCrcIsZlibs() => Assert.That(Crc32.Of(Encoding.ASCII.GetBytes("123456789")), Is.EqualTo(0xCBF43926u));

    [Test]
    public void AnArchiveReadsBackWhatWasWritten()
    {
        var archive = new Mpk("MPAK\u0002"u8.ToArray(), "test.mpk",
            [new MpkEntry("a.dds", 7, 4, [1, 2, 3]), new MpkEntry("b.csv", 7, 4, Encoding.ASCII.GetBytes("1,x\r\n"))]);
        Mpk read = Mpk.Read(archive.Write());
        Assert.Multiple(() =>
        {
            Assert.That(read.ArchiveName, Is.EqualTo("test.mpk"));
            Assert.That(read.Entries.Select(e => e.Name), Is.EqualTo(new[] { "a.dds", "b.csv" }));
            Assert.That(read.Entries[0].Data, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(read.Entries[1].Field0, Is.EqualTo(7u));
            Assert.That(read.Entries[1].Field1, Is.EqualTo(4u));
            // A rewrite keeps a file's compressed bytes as they were read.
            Assert.That(Mpk.Read(read.Write()).Entries[1].Compressed, Is.EqualTo(read.Entries[1].Compressed));
        });
    }

    [Test]
    public void AnArchiveIsSortedByNameCaseIgnored()
    {
        var archive = new Mpk("MPAK\u0002"u8.ToArray(), "t.mpk",
            [new MpkEntry("cata_b.dds", 0, 0, [1]), new MpkEntry("Cata_A.dds", 0, 0, [1]), new MpkEntry("cata_c.dds", 0, 0, [1])]);
        Assert.That(archive.IsSortedAndUnique(), Is.False);
        archive.SortByName();
        Assert.That(archive.Entries.Select(e => e.Name), Is.EqualTo(new[] { "Cata_A.dds", "cata_b.dds", "cata_c.dds" }));
        Assert.That(archive.IsSortedAndUnique(), Is.True);
    }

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
    public void RowsAreOnlyAddedAtTheEnd()
    {
        byte[] original = Encoding.Latin1.GetBytes("Information,,Skin\r\n5,a,b\r\n7,c,d\r\n");
        var table = new GameTable("pskins.csv", original);
        Assert.That(table.MaxId, Is.EqualTo(7));
        Assert.Throws<InvalidOperationException>(() => table.Add(["5", "x", "y"]));
        Assert.Throws<ArgumentException>(() => table.Add(["8", "x,y", "z"]));
        table.Add(["8", "x", "y"]);
        Assert.That(table.Bytes(), Is.EqualTo(original.Concat(Encoding.Latin1.GetBytes("8,x,y\r\n")).ToArray()));
    }

    [Test]
    public void ARowIsReplacedInPlaceAndTheOthersKeepTheirBytes()
    {
        byte[] original = Encoding.Latin1.GetBytes("Information,,Skin\r\n5,a,b\r\n7,c,d\r\n");
        var table = new GameTable("pskins.csv", original);
        Assert.Throws<InvalidOperationException>(() => table.Replace(["6", "x", "y"]));
        Assert.Throws<ArgumentException>(() => table.Replace(["5", "x,y", "z"]));
        table.Replace(["5", "renamed", "b"]);
        table.Add(["8", "x", "y"]);
        Assert.That(table.Changed, Is.True);
        Assert.That(Encoding.Latin1.GetString(table.Bytes()), Is.EqualTo("Information,,Skin\r\n5,renamed,b\r\n7,c,d\r\n8,x,y\r\n"));
        Assert.Throws<InvalidOperationException>(() => table.Replace(["8", "z", "z"]), "an added row is not an original one");
    }

    [Test]
    public void AnIdOnTwoLinesIsNotReplaced()
    {
        var table = new GameTable("pskins.csv", Encoding.Latin1.GetBytes("5,a\r\n5,b\r\n"));
        Assert.Throws<InvalidOperationException>(() => table.Replace(["5", "c"]));
    }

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
