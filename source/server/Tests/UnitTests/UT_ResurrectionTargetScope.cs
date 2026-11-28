using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-28: the group's "no raise under attack" rule applies only to a group member's
    /// corpse; an army raise of a realm-mate outside the party is left to its own rules.
    /// </summary>
    [TestFixture]
    public class UT_ResurrectionTargetScope
    {
        private sealed class Owner : GamePlayer
        {
            private Owner() : base(null, null) { }
            public override byte Level { get => 50; set { } }
        }

        [Test]
        public void TheGroupRaiseRuleAppliesOnlyToGroupCorpses()
        {
            var owner = (Owner)RuntimeHelpers.GetUninitializedObject(typeof(Owner));
            var outsider = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            var group = new Group(owner);
            var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(group);
            members.Add(owner);

            Assert.Multiple(() =>
            {
                Assert.That(BotGroupSupport.IsGroupResurrectionTarget(group, owner), Is.True);
                Assert.That(BotGroupSupport.IsGroupResurrectionTarget(group, outsider), Is.False);
                Assert.That(BotGroupSupport.IsGroupResurrectionTarget(null, owner), Is.False);
                Assert.That(BotGroupSupport.IsGroupResurrectionTarget(group, null), Is.False);
            });
        }
    }
}
