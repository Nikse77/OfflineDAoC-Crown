using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>
    /// The pure parts of the dashboard's web service (owner 2026-11-18): where it listens, the saved switch, the single
    /// reading and the paging. The Kestrel glue and the pages are checked by hand.
    /// </summary>
    [TestFixture]
    public class UT_DashboardWeb
    {
        [TestCase("10.0.0.5", true)] [TestCase("192.168.1.68", true)] [TestCase("172.16.0.1", true)] [TestCase("172.31.255.1", true)]
        [TestCase("172.15.0.1", false)] [TestCase("172.32.0.1", false)] [TestCase("169.254.3.4", false)]
        [TestCase("8.8.8.8", false)] [TestCase("100.64.0.1", false)] [TestCase("127.0.0.1", false)] [TestCase("fe80::1", false)]
        [TestCase("2001:db8::1", false)]
        public void OnlyThePrivateIpv4AddressesAreTheLocalNetwork(string text, bool expected) =>
            Assert.That(WebPolicy.IsPrivateLan(IPAddress.Parse(text)), Is.EqualTo(expected));

        [Test] public void TheServiceListensOnThisComputerAndItsPrivateAddressesOnly()
        {
            var found = new[] { "192.168.1.68", "169.254.9.9", "8.8.4.4", "fe80::2", "10.1.2.3", "192.168.1.68" }.Select(IPAddress.Parse);
            var listening = WebPolicy.ListenAddresses(found);
            Assert.That(listening.Select(a => a.ToString()), Is.EqualTo(new[] { "127.0.0.1", "192.168.1.68", "10.1.2.3" }));
            Assert.That(listening, Does.Not.Contain(IPAddress.Any), "never every interface");
            Assert.That(WebPolicy.ListenAddresses(Array.Empty<IPAddress>()).Select(a => a.ToString()), Is.EqualTo(new[] { "127.0.0.1" }));
        }

        [Test] public void ThePortIsTenThousandThreeHundredFiftyAndTheBrowserAddressIsThePrivateOne()
        {
            Assert.That(WebPolicy.Port, Is.EqualTo(10350));
            Assert.That(WebPolicy.BrowserAddress(WebPolicy.ListenAddresses(new[] { IPAddress.Parse("192.168.1.68") })),
                Is.EqualTo("http://192.168.1.68:10350/"));
            Assert.That(WebPolicy.BrowserAddress(WebPolicy.ListenAddresses(Array.Empty<IPAddress>())), Is.EqualTo("http://127.0.0.1:10350/"));
        }

        [Test] public void TheSwitchIsOffUntilSavedAndSurvivesADamagedFile()
        {
            string folder = Path.Combine(Path.GetTempPath(), "dashboard-web-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Assert.That(WebSettings.Load(folder).ServiceEnabled, Is.False, "no file: off");
                new WebSettings { ServiceEnabled = true }.Save(folder);
                Assert.That(WebSettings.Load(folder).ServiceEnabled, Is.True);
                File.WriteAllText(WebSettings.PathIn(folder), "{ not json");
                Assert.That(WebSettings.Load(folder).ServiceEnabled, Is.False, "damaged file: off");
                File.WriteAllText(WebSettings.PathIn(folder), string.Empty);
                Assert.That(WebSettings.Load(folder).ServiceEnabled, Is.False, "empty file: off");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test] public void TheClientGmAccountSurvivesSavingAndOlderFilesKeepItEmpty()
        {
            string folder = Path.Combine(Path.GetTempPath(), "dashboard-web-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Assert.That(WebSettings.Load(folder).GmAccount, Is.Empty, "an older file has no GM account");
                new WebSettings { ServiceEnabled = true, GmAccount = "client" }.Save(folder);
                Assert.That(WebSettings.Load(folder).GmAccount, Is.EqualTo("client"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test] public async Task CallsThatArriveDuringAReadingShareItsResult()
        {
            var flight = new SingleFlight<int>();
            var gate = new TaskCompletionSource<int>();
            int runs = 0;
            Task<int> first = flight.RunAsync(() => { runs++; return gate.Task; });
            Assert.That(flight.IsRunning, Is.True);
            Task<int> second = flight.RunAsync(() => { runs++; return Task.FromResult(-1); });
            Assert.That(second, Is.SameAs(first));
            gate.SetResult(7);
            Assert.That(await first, Is.EqualTo(7));
            Assert.That(await second, Is.EqualTo(7));
            Assert.That(runs, Is.EqualTo(1));
            Assert.That(flight.IsRunning, Is.False);
            Assert.That(await flight.RunAsync(() => Task.FromResult(9)), Is.EqualTo(9), "the next call reads again");
            Assert.That(runs, Is.EqualTo(1));
        }

        [Test] public async Task AFailedReadingDoesNotBlockTheNextOne()
        {
            var flight = new SingleFlight<int>();
            Assert.ThrowsAsync<InvalidOperationException>(async () => await flight.RunAsync(() => Task.FromException<int>(new InvalidOperationException())));
            Assert.That(await flight.RunAsync(() => Task.FromResult(3)), Is.EqualTo(3));
        }

        [TestCase(1, 200, 450, 1, 200, 200)] [TestCase(3, 200, 450, 3, 200, 50)] [TestCase(99, 200, 450, 3, 200, 50)]
        [TestCase(null, null, 450, 1, 200, 200)] [TestCase(0, 5000, 450, 1, 1000, 450)] [TestCase(1, 0, 3, 1, 1, 1)]
        public void APageIsClampedToTheListAndTheLimits(int? page, int? size, int total, int expectedPage, int expectedSize, int expectedCount)
        {
            var all = Enumerable.Range(0, total).ToList();
            var slice = WebPaging.Slice(all, page, size);
            Assert.That((slice.Page, slice.PageSize, slice.Items.Count, slice.Total), Is.EqualTo((expectedPage, expectedSize, expectedCount, total)));
        }

        [Test] public void AnEmptyListIsOnePageOfNothing()
        {
            var slice = WebPaging.Slice(Array.Empty<int>(), 5, 10);
            Assert.That((slice.Page, slice.Items.Count, slice.Total), Is.EqualTo((1, 0, 0)));
        }

        [Test] public void ThePagesFollowOneAnotherWithoutGapsOrRepeats()
        {
            var all = Enumerable.Range(0, 23).ToList();
            var seen = Enumerable.Range(1, 3).SelectMany(page => WebPaging.Slice(all, page, 10).Items).ToList();
            Assert.That(seen, Is.EqualTo(all));
        }

        [TestCase(null, true)] [TestCase("", true)] [TestCase("  ", true)] [TestCase("MAGE", true)] [TestCase("wizard", false)]
        [TestCase(" nisse ", true)]
        public void TheSearchLooksInEveryFieldIgnoringCase(string query, bool expected) =>
            Assert.That(WebPaging.Matches(query, "Haldaunbjorn", null, "Mage", "Nisse's Lair"), Is.EqualTo(expected));
    }
}
