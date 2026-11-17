using System.Linq;
using System.Text;
using DOL.GS.Commands;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_EmoteMenuCatalog
    {
        [Test] public void TheCatalogListsTheServersEmotes()
        {
            Assert.That(EmoteMenuCatalog.Names, Does.Contain("cheer").And.Contain("cower").And.Contain("bang"));
            Assert.That(EmoteMenuCatalog.Names.Count, Is.GreaterThanOrEqualTo(55));
            Assert.That(EmoteMenuCatalog.Names, Is.Unique);
            Assert.That(EmoteMenuCatalog.Names, Is.Ordered);
            Assert.That(EmoteMenuCatalog.Names.Any(name => name.StartsWith('&') || name.Contains(' ')), Is.False);
        }

        [Test] public void EveryPageFitsOnePacketAndEveryEmoteIsOnExactlyOnePage()
        {
            var pages = EmoteMenuCatalog.Paginate(EmoteMenuCatalog.Names);
            Assert.That(pages.Count, Is.GreaterThan(1));
            Assert.That(pages.SelectMany(page => page).ToArray(), Is.EqualTo(EmoteMenuCatalog.Names.ToArray()));
            for (int i = 0; i < pages.Count; i++)
                Assert.That(Encoding.UTF8.GetByteCount(EmoteMenuCatalog.PageText(pages, i)), Is.LessThan(2048 - 64), $"page {i}");
        }

        [Test] public void TheFirstAndLastPagesOfferOnlyTheirOwnPageLink()
        {
            var pages = EmoteMenuCatalog.Paginate(EmoteMenuCatalog.Names);
            string first = EmoteMenuCatalog.PageText(pages, 0), last = EmoteMenuCatalog.PageText(pages, pages.Count - 1);
            Assert.That(first, Does.Contain("[next page]").And.Not.Contain("[previous page]"));
            Assert.That(last, Does.Contain("[previous page]").And.Not.Contain("[next page]"));
        }

        [Test] public void AClickIsReadAsAnEmoteOrAsTheMacroLine()
        {
            Assert.That(EmoteMenuCatalog.TryReadEmote("cheer", EmoteMenuCatalog.Names, out string name, out bool macro), Is.True);
            Assert.That((name, macro), Is.EqualTo(("cheer", false)));
            Assert.That(EmoteMenuCatalog.TryReadEmote("[/macro cheer /cheer]", EmoteMenuCatalog.Names, out name, out macro), Is.True);
            Assert.That((name, macro), Is.EqualTo(("cheer", true)));
            Assert.That(EmoteMenuCatalog.TryReadEmote("/macro cheer /bow", EmoteMenuCatalog.Names, out _, out _), Is.False);
            Assert.That(EmoteMenuCatalog.TryReadEmote("fireball", EmoteMenuCatalog.Names, out _, out _), Is.False);
            Assert.That(EmoteMenuCatalog.TryReadEmote("  ", EmoteMenuCatalog.Names, out _, out _), Is.False);
        }
    }
}
