using System;
using DOL.GS.Scripts.Midwinter;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-11: the Midwinter festival starts on 8 December in this fork (upstream: 15 December)
    /// and runs to 6 January, crossing the new year.
    /// </summary>
    [TestFixture]
    public class UT_MidwinterCalendar
    {
        [TearDown]
        public void ClearTestDate() => MidwinterCalendar.DateOverride = null;

        [Test]
        public void StartsOnEightDecember()
        {
            Assert.That(MidwinterConfig.StartDay, Is.EqualTo(8));
            Assert.That(MidwinterCalendar.TryGetSeason(new DateTime(2026, 12, 7), out _, out _), Is.False);
            Assert.That(MidwinterCalendar.TryGetSeason(new DateTime(2026, 12, 8), out DateTime start, out DateTime end), Is.True);
            Assert.That(start, Is.EqualTo(new DateTime(2026, 12, 8)));
            Assert.That(end, Is.EqualTo(new DateTime(2027, 1, 6)));
        }

        [Test]
        public void RunsThroughTheNewYearToSixJanuary()
        {
            Assert.That(MidwinterCalendar.TryGetSeason(new DateTime(2026, 12, 31), out DateTime start, out _), Is.True);
            Assert.That(start, Is.EqualTo(new DateTime(2026, 12, 8)));
            Assert.That(MidwinterCalendar.TryGetSeason(new DateTime(2027, 1, 1), out _, out _), Is.True);
            Assert.That(MidwinterCalendar.TryGetSeason(new DateTime(2027, 1, 6), out _, out _), Is.True);
            Assert.That(MidwinterCalendar.TryGetSeason(new DateTime(2027, 1, 7), out _, out _), Is.False);
        }

        [Test]
        public void CountsThirtyDaysFromEightDecember()
        {
            MidwinterCalendar.DateOverride = new DateTime(2026, 12, 8);
            Assert.That(MidwinterCalendar.TryGetDay(out int year, out int day, out int lastDay), Is.True);
            Assert.That(year, Is.EqualTo(2026));
            Assert.That(day, Is.EqualTo(0));
            Assert.That(lastDay, Is.EqualTo(29));

            MidwinterCalendar.DateOverride = new DateTime(2027, 1, 6);
            Assert.That(MidwinterCalendar.TryGetDay(out year, out day, out lastDay), Is.True);
            Assert.That(year, Is.EqualTo(2026));
            Assert.That(day, Is.EqualTo(29));
        }
    }
}
