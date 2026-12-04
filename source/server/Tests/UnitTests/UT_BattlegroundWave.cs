using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-04: one wave per battleground, one realm at a time, alternating realms when possible.</summary>
[TestFixture]
public class UT_BattlegroundWave
{
    [Test]
    public void AlternatesToTheNextRealmInAlbionMidgardHiberniaOrder()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.None, _ => true), Is.EqualTo(eRealm.Albion));
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.Albion, _ => true), Is.EqualTo(eRealm.Midgard));
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.Midgard, _ => true), Is.EqualTo(eRealm.Hibernia));
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.Hibernia, _ => true), Is.EqualTo(eRealm.Albion));
        });
    }

    [Test]
    public void CathalHasOneFixedStagingPointForAllRealms()
    {
        Assert.That(AutonomousBattlegroundWave.TryFixedStaging(165, out Vector3 point), Is.True);
        Assert.That(point, Is.EqualTo(new Vector3(578488f, 557481f, 3941f)));
        Assert.That(AutonomousBattlegroundWave.TryFixedStaging(250, out _), Is.False);
    }

    [Test]
    public void SkipsIneligibleRealmsAndReturnsNoneWhenNobodyIsEligible()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.Albion, realm => realm == eRealm.Hibernia),
                Is.EqualTo(eRealm.Hibernia));
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.Albion, realm => realm == eRealm.Albion),
                Is.EqualTo(eRealm.Albion), "the only eligible realm is the one after a full turn");
            Assert.That(AutonomousBattlegroundWave.NextRealm(eRealm.Hibernia, _ => false),
                Is.EqualTo(eRealm.None));
        });
    }
}
