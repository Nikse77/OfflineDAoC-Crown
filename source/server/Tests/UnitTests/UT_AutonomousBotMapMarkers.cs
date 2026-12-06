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

    [Test]
    public void CrownMarkerIdUsesReservedHighNibbles()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.CrownMarkerId(true, 0x01234567L),
                Is.EqualTo(0xC1234567u), "High King is 0xC");
            Assert.That(AutonomousBotMapMarkers.CrownMarkerId(false, 0x01234567L),
                Is.EqualTo(0xD1234567u), "King is 0xD");
            Assert.That(AutonomousBotMapMarkers.CrownMarkerId(true, 0xFFFFFFFFL),
                Is.EqualTo(0xCFFFFFFFu), "only the low 28 bits of the id are used");
            Assert.That(AutonomousBotMapMarkers.CrownMarkerId(false, 42L),
                Is.EqualTo(0xD000002Au));
        });
    }

    [Test]
    public void CrownsIgnoreTheBotMapSettings()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarker(
                crown: true, playerRealm: 1, targetRealm: 2, alliedBots: false, enemyBots: false), Is.True,
                "a crown is sent even with both bot maps off");
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarker(
                crown: false, playerRealm: 1, targetRealm: 2, alliedBots: false, enemyBots: false), Is.False,
                "an ordinary enemy dot keeps its setting");
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarker(
                crown: false, playerRealm: 1, targetRealm: 1, alliedBots: true, enemyBots: false), Is.True,
                "an ordinary allied dot keeps its setting");
        });
    }

    [Test]
    public void ViewerNeverReceivesOwnHighKingCrown()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.ShouldShowHighKingCrown(true, true), Is.False);
            Assert.That(AutonomousBotMapMarkers.ShouldShowHighKingCrown(false, true), Is.True);
            Assert.That(AutonomousBotMapMarkers.ShouldShowHighKingCrown(false, false), Is.False);
        });
    }

    [Test]
    public void KingNeverGetsTheNormalDotAndTheCrownTogether()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.ShouldSendNormalBotMarker(
                isKing: true, playerRealm: 1, botRealm: 1, alliedBots: true, enemyBots: true), Is.False);
            Assert.That(AutonomousBotMapMarkers.ShouldSendMarker(
                crown: true, playerRealm: 1, targetRealm: 1, alliedBots: true, enemyBots: true), Is.True);
            Assert.That(AutonomousBotMapMarkers.ShouldSendNormalBotMarker(
                isKing: false, playerRealm: 1, botRealm: 1, alliedBots: true, enemyBots: true), Is.True);
        });
    }

    [Test]
    public void HighKingVisibilityUsesTheSameZoneOrInteriorRule()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotMapMarkers.IsVisibleToPlayer(
                true, true, 1, false, 100, 100, 101, 101), Is.True, "same outdoor zone");
            Assert.That(AutonomousBotMapMarkers.IsVisibleToPlayer(
                true, true, 1, false, 100, 100, 101, 102), Is.False, "different outdoor zone");
            Assert.That(AutonomousBotMapMarkers.IsVisibleToPlayer(
                true, true, 1, true, 200, 200, 0, 0), Is.True, "same interior region");
            Assert.That(AutonomousBotMapMarkers.IsVisibleToPlayer(
                true, true, 1, true, 200, 201, 0, 0), Is.False, "different interior region");
            Assert.That(AutonomousBotMapMarkers.IsVisibleToPlayer(
                true, true, 0, false, 100, 100, 101, 101), Is.False, "invalid target realm");
        });
    }
}
