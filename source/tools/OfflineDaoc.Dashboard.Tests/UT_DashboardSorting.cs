using System;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>The sort of the web dashboard's paged lists (owner 2026-11-18): it runs on the whole list, before the pages are cut.</summary>
    [TestFixture]
    public class UT_DashboardSorting
    {
        private static BotDto Bot(string name, int level = 1, string state = "Online", string? objectiveEnd = null, string? groupEnd = null, bool groupClock = false) =>
            new(1, name, "Albion", "Briton", "Male", "Cleric", level, "Camelot Hills", "Idle", state, false, null,
                new ObjectiveRefDto("PvE", "x", "", "Leveling"), new TaskDto(objectiveEnd, groupEnd, groupClock, false, 0, null));

        private static string[] Names(System.Collections.Generic.IEnumerable<BotDto> bots) => bots.Select(bot => bot.Name).ToArray();

        [Test] public void TheSortRunsOnTheWholeListNotOnThePageOnScreen()
        {
            // 300 bots by name from A to Z; the one with the lowest level is the last by name.
            var bots = Enumerable.Range(0, 300).Select(i => Bot($"Bot{i:000}", level: i == 299 ? 1 : 20)).ToList();
            var firstPage = WebPaging.Slice(WebPaging.Order(bots, "level", false, WebSorting.Bots, bot => bot.Name), 1, 200);
            Assert.That(firstPage.Items[0].Name, Is.EqualTo("Bot299"), "the lowest level of every page comes first");
            Assert.That(firstPage.Total, Is.EqualTo(300));
        }

        [Test] public void DescendingReversesAndATieKeepsTheNameAscending()
        {
            var bots = new[] { Bot("Cora", 5), Bot("Abel", 5), Bot("Dina", 9), Bot("Beth", 1) };
            Assert.That(Names(WebPaging.Order(bots, "level", false, WebSorting.Bots, bot => bot.Name)), Is.EqualTo(new[] { "Beth", "Abel", "Cora", "Dina" }));
            Assert.That(Names(WebPaging.Order(bots, "level", true, WebSorting.Bots, bot => bot.Name)), Is.EqualTo(new[] { "Dina", "Abel", "Cora", "Beth" }));
        }

        [TestCase(null)] [TestCase("")] [TestCase("nothing")] [TestCase("Level; DROP TABLE")]
        public void AnUnknownColumnKeepsTheOrderByName(string? sort)
        {
            var bots = new[] { Bot("cora"), Bot("Abel"), Bot("Beth") };
            Assert.That(Names(WebPaging.Order(bots, sort, true, WebSorting.Bots, bot => bot.Name)), Is.EqualTo(new[] { "Abel", "Beth", "cora" }));
        }

        [Test] public void NumbersInTextCompareByValue()
        {
            var bots = new[] { Bot("A"), Bot("B"), Bot("C") };
            var grouped = bots.Select((bot, i) => bot with { Group = new GroupRefDto("g" + new[] { 10, 2, 33 }[i], "", "", "", "", "", "", "") }).ToArray();
            Assert.That(Names(WebPaging.Order(grouped, "formation", false, WebSorting.Bots, bot => bot.Name)), Is.EqualTo(new[] { "B", "A", "C" }));
        }

        [Test] public void TaskLeftSortsByTheEndOfTheClockAndABotNotOnlineGoesLast()
        {
            var bots = new[]
            {
                Bot("Late", objectiveEnd: "2026-11-18T18:00:00Z"),
                Bot("Group", objectiveEnd: "2026-11-18T19:00:00Z", groupEnd: "2026-11-18T16:00:00Z", groupClock: true),
                Bot("Off", state: "Offline", objectiveEnd: "2026-11-18T10:00:00Z"),
                Bot("None"),
            };
            Assert.That(Names(WebPaging.Order(bots, "task", false, WebSorting.Bots, bot => bot.Name)), Is.EqualTo(new[] { "Group", "Late", "None", "Off" }));
        }

        [Test] public void TheExchangeListingsSortByPriceInCopperNotByItsText()
        {
            var listings = new[]
            {
                new ListingDto("Sword", "A", 10, 1, "", "9s", 900, "1d", "Albion"),
                new ListingDto("Axe", "B", 10, 1, "", "1g", 10000, "2d", "Albion"),
                new ListingDto("Bow", "C", 10, 1, "", "50c", 50, "3d", "Albion"),
            };
            Assert.That(WebPaging.Order(listings, "price", false, WebSorting.Listings, l => l.ItemName).Select(l => l.ItemName), Is.EqualTo(new[] { "Bow", "Sword", "Axe" }));
        }
    }
}
