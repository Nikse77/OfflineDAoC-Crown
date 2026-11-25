using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>A raid party that lost members takes replacements up to its size when it joined.</summary>
    [TestFixture]
    public class UT_RaidRefillOct6
    {
        [TestCase(8, 7, ExpectedResult = true, TestName = "A party of eight that lost one is refilled")]
        [TestCase(8, 6, ExpectedResult = true, TestName = "A party of eight that lost two is refilled")]
        [TestCase(4, 3, ExpectedResult = true, TestName = "The final four is refilled too")]
        [TestCase(8, 8, ExpectedResult = false, TestName = "A full party takes nobody")]
        [TestCase(4, 4, ExpectedResult = false, TestName = "A full final four takes nobody")]
        [TestCase(8, 0, ExpectedResult = false, TestName = "A party with nobody left is not rebuilt")]
        [TestCase(0, 5, ExpectedResult = false, TestName = "A party with no recorded size is left alone")]
        public bool OnlyShortPartiesAreRefilled(int target, int members) =>
            RealmRaidRecruitmentPolicy.NeedsReplacement(target, members);

        [TestCase(false, false, ExpectedResult = true, TestName = "A raid still at its hub may refill")]
        [TestCase(true, false, ExpectedResult = false, TestName = "A raid that left the hub takes no replacement")]
        [TestCase(false, true, ExpectedResult = false, TestName = "A started raid takes no replacement")]
        [TestCase(true, true, ExpectedResult = false, TestName = "A departed and started raid takes no replacement")]
        public bool NoReplacementAfterDeparture(bool hubDeparted, bool started) =>
            RealmRaidRecruitmentPolicy.MayReplace(hubDeparted, started);

        [TestCase(2, 2, ExpectedResult = true, TestName = "A pair shares one ticket")]
        [TestCase(8, 8, ExpectedResult = true, TestName = "A full party shares one ticket")]
        [TestCase(1, 1, ExpectedResult = false, TestName = "A solo bot does not take a group ticket")]
        [TestCase(9, 9, ExpectedResult = false, TestName = "A party larger than eight does not take one ticket")]
        [TestCase(3, 4, ExpectedResult = false, TestName = "A non-bot member keeps the group off the ticket")]
        public bool OnlyWholePartiesOfTwoToEightShareATicket(int members, int roster) =>
            RealmRaidRecruitmentPolicy.CanShareTicket(members, roster);
    }
}
