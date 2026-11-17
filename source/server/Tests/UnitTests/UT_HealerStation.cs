using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_HealerStation
{
    [Test]
    public void TheMeasureIsTakenEveryThirtySeconds()
    {
        Assert.That(AutonomousHealerStation.Due(29_999, 30_000), Is.False);
        Assert.That(AutonomousHealerStation.Due(30_000, 30_000), Is.True);
    }

    [Test]
    public void TheLineHasTheDistancesAndTheMostHurtMember()
    {
        string line = AutonomousHealerStation.Format("Druid", 76, 900, 650, 1, "Wilaishelm", 42, 1800, false, 80, false, false);
        Assert.That(line, Does.Contain("class=Druid enemy=76 leader=900 partyCenter=650 outOfReach=1"));
        Assert.That(line, Does.Contain("mostHurt=\"Wilaishelm\" 42% distance=1800 inSight=False"));
        Assert.That(line, Does.EndWith("mana=80% casting=False attacking=False"));
    }

    [Test]
    public void ANoOneHurtPartyIsReportedAsNone()
    {
        Assert.That(AutonomousHealerStation.Format("Cleric", -1, 0, 0, 0, null, 0, 0, false, 100, false, false), Does.Contain("mostHurt=none"));
    }
}
