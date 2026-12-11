using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-11 (dragon raid C4): the dragon raid's muster and lair-front placeholders stand at the owner's coordinates.</summary>
[TestFixture]
public class UT_DragonMusterSites
{
    [TestCase(eRealm.Albion, (ushort)1, 372962f, 678352f, 390975f, 749650f)]
    [TestCase(eRealm.Midgard, (ushort)100, 711526f, 919086f, 712974f, 1017781f)]
    [TestCase(eRealm.Hibernia, (ushort)200, 340953f, 721407f, 412233f, 705038f)]
    public void EachRealmHasItsMusterAndFrontAtTheOwnersPoints(eRealm realm, ushort region, float musterX, float musterY, float frontX, float frontY)
    {
        ArmyMusterPoints.Site muster = ArmyMusterPoints.DragonMusterSite(realm);
        ArmyMusterPoints.Site front = ArmyMusterPoints.DragonFrontSite(realm);
        Assert.Multiple(() =>
        {
            Assert.That(muster, Is.Not.Null);
            Assert.That(front, Is.Not.Null);
            Assert.That(muster.Region, Is.EqualTo(region));
            Assert.That(front.Region, Is.EqualTo(region));
            Assert.That(muster.Realm, Is.EqualTo(realm));
            Assert.That(ArmyMusterPoints.WantedPoint(muster).X, Is.EqualTo(musterX));
            Assert.That(ArmyMusterPoints.WantedPoint(muster).Y, Is.EqualTo(musterY));
            Assert.That(ArmyMusterPoints.WantedPoint(front).X, Is.EqualTo(frontX));
            Assert.That(ArmyMusterPoints.WantedPoint(front).Y, Is.EqualTo(frontY));
            Assert.That(muster.Key, Is.Not.EqualTo(front.Key));
        });
    }

    [Test]
    public void NoRealmHasNoDragonSite() => Assert.Multiple(() =>
    {
        Assert.That(ArmyMusterPoints.DragonMusterSite(eRealm.None), Is.Null);
        Assert.That(ArmyMusterPoints.DragonFrontSite(eRealm.None), Is.Null);
    });

    [Test]
    public void AKeepSiteWithoutAFixedPointKeepsTheGateRule()
    {
        var site = new ArmyMusterPoints.Site("test", "test", 1, eRealm.Albion, new Vector3(1000, 1000, 0), new Vector3(1000, 900, 0));
        Assert.That(ArmyMusterPoints.WantedPoint(site), Is.EqualTo(ArmyMusterPoints.DefaultPoint(site.Center, site.Gate)));
    }
}
