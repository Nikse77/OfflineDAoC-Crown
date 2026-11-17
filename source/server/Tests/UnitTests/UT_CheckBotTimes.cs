using System;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-17: the times of /checkbot are in the local time.</summary>
    [TestFixture]
    public class UT_CheckBotTimes
    {
        private static readonly TimeZoneInfo PlusOne = TimeZoneInfo.CreateCustomTimeZone("plus-one", TimeSpan.FromHours(1), "plus-one", "plus-one");

        [Test]
        public void AUtcTimeIsShownInTheGivenZone() =>
            Assert.That(AutonomousBotCheck.LocalTime("2026-11-17T09:03:29.4069729Z", PlusOne), Is.EqualTo("2026-11-17 10:03:29"));

        [TestCase("")]
        [TestCase(null)]
        [TestCase("   ")]
        public void AnEmptyTimeIsADash(string text) => Assert.That(AutonomousBotCheck.LocalTime(text, PlusOne), Is.EqualTo("-"));

        [Test]
        public void AnUnreadableTextIsShownAsItIs() => Assert.That(AutonomousBotCheck.LocalTime("soon", PlusOne), Is.EqualTo("soon"));
    }
}
