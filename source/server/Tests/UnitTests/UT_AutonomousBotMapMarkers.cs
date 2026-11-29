using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public sealed class UT_AutonomousBotMapMarkers
{
    [Test]
    public void VerticalFloorTransitionsRefreshEvenWithoutHorizontalMovement()
    {
        Assert.That(AutonomousBotMapMarkers.HasChangedFloorHeight(16202, 16000), Is.True);
        Assert.That(AutonomousBotMapMarkers.HasChangedFloorHeight(16202, 16202), Is.False);
    }

    [Test]
    public void StationaryInteriorMarkersReceiveBoundedRefreshes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.ShouldRefreshStationaryInterior(true, 11_999), Is.False);
            Assert.That(AutonomousBotMapMarkers.ShouldRefreshStationaryInterior(true, 12_000), Is.True);
            Assert.That(AutonomousBotMapMarkers.ShouldRefreshStationaryInterior(false, 60_000), Is.False);
        });
    }

    [Test]
    public void InteriorMarkersUseTheClientVisibleRegionSkin()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.ClientMapRegion(20001, 100), Is.EqualTo(100));
            Assert.That(AutonomousBotMapMarkers.ClientMapRegion(100, 0), Is.EqualTo(100));
        });
    }

    [Test]
    public void DungeonMarkersUseActualRegionAndGlobalCoordinatesOnEveryFloor()
    {
        var marker = AutonomousBotMapMarkers.ResolveClientMapPosition(
            true, 129, 129, 129, 8192, 8192, 33486, 32889, 16202);
        Assert.Multiple(() =>
        {
            Assert.That(marker.MapId, Is.EqualTo(129));
            Assert.That(marker.X, Is.EqualTo(33486));
            Assert.That(marker.Y, Is.EqualTo(32889));
            Assert.That(marker.Z, Is.EqualTo(16202));
        });
    }

    [Test]
    public void CapitalMarkersUseActualRegionAndGlobalCoordinates()
    {
        var jordheim = AutonomousBotMapMarkers.ResolveClientMapPosition(
            true, 101, 101, 120, 8192, 8192, 30000, 28000, 9000);
        Assert.Multiple(() =>
        {
            Assert.That(jordheim.MapId, Is.EqualTo(101));
            Assert.That(jordheim.X, Is.EqualTo(30000));
            Assert.That(jordheim.Y, Is.EqualTo(28000));
        });
    }

    [Test]
    public void OutdoorMarkersRetainExistingRegionGlobalCoordinateContract()
    {
        var marker = AutonomousBotMapMarkers.ResolveClientMapPosition(
            false, 100, 100, 101, 655360, 655360, 712480, 783994, 4798);
        Assert.Multiple(() =>
        {
            Assert.That(marker.MapId, Is.EqualTo(100));
            Assert.That(marker.X, Is.EqualTo(712480));
            Assert.That(marker.Y, Is.EqualTo(783994));
        });
    }

    [Test]
    public void MarkerIdAlwaysCarriesTheBotRealmInTheHighNibble()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.MarkerId(1, 0x01234567L), Is.EqualTo(0x91234567u),
                "Albion, friendly or hostile, is 0x9");
            Assert.That(AutonomousBotMapMarkers.MarkerId(2, 0x01234567L), Is.EqualTo(0xA1234567u),
                "Midgard, friendly or hostile, is 0xA");
            Assert.That(AutonomousBotMapMarkers.MarkerId(3, 0x01234567L), Is.EqualTo(0xB1234567u),
                "Hibernia, friendly or hostile, is 0xB");
            Assert.That(AutonomousBotMapMarkers.MarkerId(1, 0xFFFFFFFFL), Is.EqualTo(0x9FFFFFFFu),
                "only the low 28 bits of DatabaseID are used");
            Assert.That(AutonomousBotMapMarkers.MarkerId(2, 0L) & 0x80000000u, Is.EqualTo(0x80000000u),
                "bit 31 stays on for the client patch");
            Assert.That(AutonomousBotMapMarkers.MarkerId(3, 1L) & 0xF0000000u, Is.EqualTo(0xB0000000u),
                "the old 0x8 ally form is no longer used");
        });
    }

    [Test]
    public void VisibilityAcceptsEveryPlayerRealmInTheSameZoneOrInteriorRegion()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 1, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.True, "Albion outdoors");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 2, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.True, "Midgard outdoors");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 3, interior: true, playerRegion: (ushort)200, botRegion: (ushort)200,
                playerZone: 0, botZone: 0), Is.True, "Hibernia in the same interior region");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 1, interior: false, playerRegion: (ushort)1, botRegion: (ushort)1,
                playerZone: 0, botZone: 0), Is.True, "zone 0 is Camelot Hills, not a missing zone");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 1, interior: false, playerRegion: (ushort)1, botRegion: (ushort)1,
                playerZone: null, botZone: null), Is.False, "two missing zones are not the same zone");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 2, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 102), Is.False, "outdoors requires the same zone");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 2, interior: true, playerRegion: (ushort)100, botRegion: (ushort)200,
                playerZone: 0, botZone: 0), Is.False, "interiors require the same region");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 0, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.False, "realm 0 is not a player realm");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 4, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.False, "realm 4 is invalid");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: true, autonomous: true, temporaryGroupHelper: true,
                botRealm: 1, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.False, "temporary group helpers are never marked");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: false, botActive: true, autonomous: true, temporaryGroupHelper: false,
                botRealm: 1, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.False, "inactive players see nothing");
            Assert.That(AutonomousBotMapMarkers.IsVisibleTo(
                playerActive: true, botActive: false, autonomous: true, temporaryGroupHelper: false,
                botRealm: 1, interior: false, playerRegion: (ushort)100, botRegion: (ushort)100,
                playerZone: 101, botZone: 101), Is.False, "inactive bots are not marked");
        });
    }

    [Test]
    public void AlliedAndEnemyBotsHaveSeparateSendSettings()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarkers(1, 1, alliedBots: true, enemyBots: false), Is.True,
                "allied bots are sent by default");
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarkers(1, 1, alliedBots: false, enemyBots: true), Is.False,
                "allied bots can be turned off");
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarkers(1, 2, alliedBots: true, enemyBots: false), Is.False,
                "enemy bots are not sent by default");
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarkers(1, 2, alliedBots: true, enemyBots: true), Is.True,
                "enemy bots can be turned on");
        });
    }
}
