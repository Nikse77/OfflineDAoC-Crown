using DOL.GS.Spells;
using NUnit.Framework;
using Rank = DOL.GS.Spells.ResurrectionAutoTarget.Rank;

namespace DOL.UnitTests
{
	/// <summary>Owner 2026-12-21: players first, then the player's companions, then the group, then the realm; nearest first.</summary>
	[TestFixture]
	public class UT_ResurrectionAutoTarget
	{
		[TestCase(true, false, false, Rank.Player)]
		[TestCase(true, false, true, Rank.Player)]
		[TestCase(false, true, true, Rank.Companion)]
		[TestCase(false, true, false, Rank.Realm)]
		[TestCase(false, false, true, Rank.Group)]
		[TestCase(false, false, false, Rank.Realm)]
		public void RankFollowsTheOwnersOrder(bool isPlayer, bool isCompanion, bool sameGroup, Rank expected) =>
			Assert.That(ResurrectionAutoTarget.RankOf(isPlayer, isCompanion, sameGroup), Is.EqualTo(expected));

		[Test]
		public void APlayerComesBeforeANearerCompanionAndTheNearestWinsWithinARank()
		{
			var picked = ResurrectionAutoTarget.Pick(new (string, Rank, long)[]
			{
				("realm bot", Rank.Realm, 1),
				("far companion", Rank.Companion, 900),
				("group bot", Rank.Group, 4),
				("far player", Rank.Player, 1_000_000),
				("near player", Rank.Player, 250_000),
			});
			Assert.That(picked.item, Is.EqualTo("near player"));
		}

		[Test]
		public void CompanionsBeforeTheGroupAndTheGroupBeforeTheRealm()
		{
			Assert.That(ResurrectionAutoTarget.Pick(new (string, Rank, long)[]
				{ ("group bot", Rank.Group, 1), ("companion", Rank.Companion, 100) }).item, Is.EqualTo("companion"));
			Assert.That(ResurrectionAutoTarget.Pick(new (string, Rank, long)[]
				{ ("realm bot", Rank.Realm, 1), ("group bot", Rank.Group, 100) }).item, Is.EqualTo("group bot"));
		}

		[Test]
		public void NobodyInRangeMeansNoTarget() =>
			Assert.That(ResurrectionAutoTarget.Pick(new (string, Rank, long)[] { (null, Rank.Player, 1) }).item, Is.Null);
	}
}
