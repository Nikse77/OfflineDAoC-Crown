using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25, Fairplay Mode (server property pvp/fairplay_mode): parties ignore solos, solos ignore parties that are not in
    /// combat, a solo may attack a party in combat and from then on anyone may attack it.
    /// </summary>
    [TestFixture]
    public class UT_Fairplay
    {
        [TestCase(true, 1, false)] [TestCase(true, 0, false)] [TestCase(false, 8, false)] [TestCase(true, 2, true)] [TestCase(true, 8, true)]
        public void APartyIsAGroupOfTwoOrMore(bool hasGroup, int members, bool grouped) =>
            Assert.That(AutonomousFairplay.IsGrouped(hasGroup, members), Is.EqualTo(grouped));

        [TestCase(false, true, false, false, false, true)]   // the mode is off: every target is fair
        [TestCase(true, true, true, false, false, true)]     // party against party
        [TestCase(true, false, false, false, false, true)]   // solo against solo
        [TestCase(true, true, false, false, false, false)]   // a party ignores a solo that minds its own business
        [TestCase(true, true, false, true, false, true)]     // a party answers a solo that is fighting a party
        [TestCase(true, false, true, false, false, false)]   // a solo ignores a party that is not in combat
        [TestCase(true, false, true, false, true, true)]     // a solo may attack a party that is in combat
        public void TheFairplayRule(bool enabled, bool viewerGrouped, bool targetGrouped, bool targetFightsGroup, bool targetPartyInCombat,
            bool mayAttack) =>
            Assert.That(AutonomousFairplay.MayAttack(enabled, viewerGrouped, targetGrouped, targetFightsGroup, targetPartyInCombat),
                Is.EqualTo(mayAttack));

        // Owner 2026-12-19: nobody fights a grey, at every level; for a 50 grey is 35 and below.
        [TestCase(false, 50, 20, true)]  // the mode is off: the level does not matter
        [TestCase(true, 50, 35, false)]  // a 50 leaves a grey alone
        [TestCase(true, 50, 36, true)]   // green to a 50 is fair
        [TestCase(true, 35, 50, false)]  // a grey leaves the 50 alone
        [TestCase(true, 36, 50, true)]
        [TestCase(true, 40, 25, false)]  // the rule holds at every level: for a 40, grey is 25 and below
        [TestCase(true, 40, 26, true)]
        [TestCase(true, 50, 50, true)]
        public void TheGreyRule(bool enabled, int viewerLevel, int targetLevel, bool mayAttack) =>
            Assert.That(AutonomousFairplay.LevelAllows(enabled, viewerLevel, targetLevel), Is.EqualTo(mayAttack));

        [Test]
        public void TheModeIsOnByDefault()
        {
            var field = typeof(AutonomousFairplay).GetField(nameof(AutonomousFairplay.Enabled));
            var attribute = field?.GetCustomAttribute<DOL.GS.ServerProperties.ServerPropertyAttribute>();
            Assert.That(attribute?.DefaultValue, Is.EqualTo(true), "owner 2026-11-25: fairplay mode is on unless the server property says otherwise");
        }

        [Test]
        public void AnEmptyOrAbsentPartyHasNobodyFighting()
        {
            Assert.That(AutonomousFairplay.GroupInCombat(null), Is.False);
            Assert.That(AutonomousFairplay.FightsAGroup(null), Is.False);
        }

        [Test]
        public void ThereIsNoSubjectForNothing() => Assert.That(AutonomousFairplay.SubjectOf(null), Is.Null);
    }
}
