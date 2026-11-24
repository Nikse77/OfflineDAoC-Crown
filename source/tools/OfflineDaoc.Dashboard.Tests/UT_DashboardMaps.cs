using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>The realm maps of the web dashboard (owner 2026-11-18): the client's DDS images as PNG, and which map a bot or player is on.</summary>
    [TestFixture]
    public class UT_DashboardMaps
    {
        private static byte[] Header(int width, int height, string fourCc, int bits = 0, uint red = 0, uint green = 0, uint blue = 0, uint alpha = 0)
        {
            var dds = new byte[128];
            "DDS "u8.CopyTo(dds);
            BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(12), height);
            BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(16), width);
            System.Text.Encoding.ASCII.GetBytes(fourCc).CopyTo(dds, 84);
            BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(88), bits);
            BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(92), red);
            BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(96), green);
            BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(100), blue);
            BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(104), alpha);
            return dds;
        }

        /// <summary>The size and the decoded pixels (RGBA) of a PNG made by MapImage, checking its signature and every CRC.</summary>
        private static (int Width, int Height, byte[] Rgba) Read(byte[] png)
        {
            Assert.That(png.Take(8).ToArray(), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
            int width = 0, height = 0, position = 8;
            using var idat = new MemoryStream();
            while (position < png.Length)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position));
                string type = System.Text.Encoding.ASCII.GetString(png, position + 4, 4);
                ReadOnlySpan<byte> data = png.AsSpan(position + 8, length);
                uint expected = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position + 8 + length));
                uint crc = 0xFFFFFFFF;
                foreach (byte b in System.Text.Encoding.ASCII.GetBytes(type).Concat(data.ToArray()))
                {
                    crc ^= b;
                    for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
                }
                Assert.That(crc ^ 0xFFFFFFFF, Is.EqualTo(expected), $"CRC of {type}");
                if (type == "IHDR") { width = BinaryPrimitives.ReadInt32BigEndian(data); height = BinaryPrimitives.ReadInt32BigEndian(data[4..]); }
                if (type == "IDAT") idat.Write(data);
                position += 12 + length;
            }
            idat.Position = 0;
            using var inflated = new MemoryStream();
            using (var zlib = new ZLibStream(idat, CompressionMode.Decompress)) zlib.CopyTo(inflated);
            byte[] rows = inflated.ToArray();
            Assert.That(rows.Length, Is.EqualTo(height * (1 + width * 4)));
            var rgba = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                Array.Copy(rows, y * (1 + width * 4) + 1, rgba, y * width * 4, width * 4);
            return (width, height, rgba);
        }

        [Test] public void AFourByFourDxt1ImageBecomesAPng()
        {
            byte[] dds = Header(4, 4, "DXT1").Concat(new byte[] { 0x00, 0xF8, 0x00, 0x00, 0, 0, 0, 0 }).ToArray(); // c0 red, c1 black, every index 0
            (int width, int height, byte[] rgba) = Read(MapImage.DdsToPng(dds)!);
            Assert.That((width, height), Is.EqualTo((4, 4)));
            Assert.That(rgba.Take(4).ToArray(), Is.EqualTo(new byte[] { 255, 0, 0, 255 }));
            Assert.That(rgba.Skip(60).Take(4).ToArray(), Is.EqualTo(new byte[] { 255, 0, 0, 255 }));
        }

        [Test] public void Dxt1IndexesPickTheBlocksFourColors()
        {
            // c0 = pure green 0x07E0, c1 = pure blue 0x001F (c0 > c1: four colours); indexes 0,1,2,3 on the first row
            byte[] dds = Header(4, 4, "DXT1").Concat(new byte[] { 0xE0, 0x07, 0x1F, 0x00, 0b11_10_01_00, 0, 0, 0 }).ToArray();
            byte[] rgba = Read(MapImage.DdsToPng(dds)!).Rgba;
            Assert.That(rgba.Take(4).ToArray(), Is.EqualTo(new byte[] { 0, 255, 0, 255 }));
            Assert.That(rgba.Skip(4).Take(4).ToArray(), Is.EqualTo(new byte[] { 0, 0, 255, 255 }));
            Assert.That(rgba.Skip(8).Take(4).ToArray(), Is.EqualTo(new byte[] { 0, 170, 85, 255 }));
            Assert.That(rgba.Skip(12).Take(4).ToArray(), Is.EqualTo(new byte[] { 0, 85, 170, 255 }));
        }

        [Test] public void AnUncompressed32BitImageKeepsItsPixels()
        {
            // BGRA masks, two pixels: opaque red then half transparent blue
            byte[] dds = Header(2, 1, "\0\0\0\0", 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)
                .Concat(new byte[] { 0, 0, 255, 255, 255, 0, 0, 128 }).ToArray();
            (int width, int height, byte[] rgba) = Read(MapImage.DdsToPng(dds)!);
            Assert.That((width, height), Is.EqualTo((2, 1)));
            Assert.That(rgba, Is.EqualTo(new byte[] { 255, 0, 0, 255, 0, 0, 255, 128 }));
        }

        [Test] public void WhatIsNotAUsableDdsGivesNothing()
        {
            Assert.That(MapImage.DdsToPng([]), Is.Null);
            Assert.That(MapImage.DdsToPng(new byte[200]), Is.Null, "no DDS marker");
            Assert.That(MapImage.DdsToPng(Header(4, 4, "DXT1")), Is.Null, "no pixel data");
            Assert.That(MapImage.DdsToPng(Header(0, 4, "DXT1").Concat(new byte[8]).ToArray()), Is.Null, "no width");
            Assert.That(MapImage.DdsToPng(Header(8000, 8000, "DXT1").Concat(new byte[8]).ToArray()), Is.Null, "absurd size");
            Assert.That(MapImage.DdsToPng(Header(4, 4, "ATI2", 16).Concat(new byte[64]).ToArray()), Is.Null, "a format the maps do not use");
        }

        private static readonly ZoneInfo[] AlbionZones =
        [
            new(0, 1, "Camelot Hills", 67, 59, 8, 8), new(1, 1, "Salisbury Plains", 67, 67, 8, 8), new(15, 1, "Hadrian's Wall", 73, 35, 8, 8),
            new(14, 1, "Pennine Mountains", 69, 43, 8, 8), new(51, 51, "Isle of Glass", 28, 44, 8, 8), new(21, 21, "Tomb of Mithra", 10, 10, 8, 8),
        ];

        private static readonly KeepSpot[] Keeps = [new(1, 612480, 328100), new(1, 580000, 360000)]; // Hadrian's Wall, Pennine Mountains

        [Test] public void AMapIsMadeForEachFrontierClassicAndShroudedIslesThatHasZones()
        {
            var maps = WorldMaps.Realm(AlbionZones, Keeps);
            Assert.That(maps.Select(map => map.Id), Is.EqualTo(new[] { "albion-frontier", "albion-classic", "albion-si" }));
            Assert.That(maps[0].Zones.Select(zone => zone.ZoneId), Is.EqualTo(new[] { 14, 15 }), "the zones that hold keeps");
            Assert.That(maps[1].Zones.Select(zone => zone.ZoneId), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(maps[2].Zones.Select(zone => zone.ZoneId), Is.EqualTo(new[] { 51 }));
        }

        [Test] public void TheDrawingsCornerAndSizeAreInBlocks()
        {
            WorldMap frontier = WorldMaps.Realm(AlbionZones, Keeps)[0];
            Assert.That((frontier.OriginX, frontier.OriginY), Is.EqualTo((69, 35)));
            Assert.That((frontier.Columns, frontier.Rows), Is.EqualTo((12, 16)));
        }

        [Test] public void ABotIsOnTheMapOfTheZoneItStandsIn()
        {
            var maps = WorldMaps.Realm(AlbionZones, Keeps);
            var inHadrian = new PlacedThing("bot", "Wilaishelm", "Albion", "Armsman", 50, true, 1, 612480, 328100);
            (double column, double row) = WorldMaps.Position(maps[0], inHadrian)!.Value;
            Assert.That(column, Is.EqualTo(612480 / 8192.0 - 69).Within(1e-9));
            Assert.That(row, Is.EqualTo(328100 / 8192.0 - 35).Within(1e-9));
            Assert.That(WorldMaps.Position(maps[1], inHadrian), Is.Null, "not on the classic map");
            var inCamelotHills = new PlacedThing("player", "Me", "Albion", "Cleric", 10, true, 1, 67 * 8192 + 100, 59 * 8192 + 100);
            Assert.That(WorldMaps.Position(maps[1], inCamelotHills), Is.Not.Null);
            Assert.That(WorldMaps.Position(maps[0], inCamelotHills), Is.Null);
        }

        [Test] public void TheSameCoordinatesInAnotherRegionAreNotTheSamePlace()
        {
            WorldMap frontier = WorldMaps.Realm(AlbionZones, Keeps)[0];
            Assert.That(WorldMaps.Position(frontier, new PlacedThing("bot", "X", "Midgard", "Thane", 50, true, 100, 612480, 328100)), Is.Null);
        }

        [Test] public void OnlyThePlacesWithSomebodyInThemGetAMap()
        {
            var things = new[]
            {
                new PlacedThing("bot", "A", "Albion", "Cleric", 20, true, 21, 10 * 8192 + 5, 10 * 8192 + 5),
                new PlacedThing("bot", "B", "Albion", "Cleric", 20, true, 1, 67 * 8192, 59 * 8192),   // a realm region: no place map
                new PlacedThing("bot", "C", "Albion", "Cleric", 20, true, 999, 1, 1),                  // a region with no zones
            };
            var places = WorldMaps.Places(AlbionZones, things);
            Assert.That(places.Select(map => map.Id), Is.EqualTo(new[] { "place-21" }));
            Assert.That(places[0].Title, Is.EqualTo("Tomb of Mithra"));
            Assert.That(places[0].Kind, Is.EqualTo("place"));
        }

        [Test] public void NoOneInAPlaceMeansNoPlaceMap() => Assert.That(WorldMaps.Places(AlbionZones, []), Is.Empty);
    }
}
