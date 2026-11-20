using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-20: a stealth class in a group plays as an attacker without stealth; it may use its stealth only when every member of
    /// the group can stealth too.
    /// </summary>
    [TestFixture]
    public class UT_GroupStealth
    {
        [Test]
        public void ABotAloneOrWithNoGroupMayStealth()
        {
            Assert.That(BotRvrAmbush.GroupMayStealth((System.Collections.Generic.IReadOnlyCollection<bool>)null), Is.True);
            Assert.That(BotRvrAmbush.GroupMayStealth(new[] { false }), Is.True);
            Assert.That(BotRvrAmbush.GroupMayStealth(System.Array.Empty<bool>()), Is.True);
        }

        [Test]
        public void AGroupOfOnlyStealthClassesMayStealth()
        {
            Assert.That(BotRvrAmbush.GroupMayStealth(new[] { true, true, true, true }), Is.True);
        }

        [Test]
        public void OneMemberThatCannotStealthStopsTheWholeGroup()
        {
            Assert.That(BotRvrAmbush.GroupMayStealth(new[] { true, true, false, true, true, true, true, true }), Is.False);
            Assert.That(BotRvrAmbush.GroupMayStealth(new[] { false, true }), Is.False);
        }
    }
}
