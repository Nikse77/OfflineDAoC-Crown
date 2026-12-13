using System;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>The rules of the dashboard's web actions (owner 2026-11-18, phase 2) that need no window or server.</summary>
    [TestFixture]
    public class UT_DashboardWebActions
    {
        [Test] public void AGeneratedKeyIsLongRandomAndUrlSafe()
        {
            string[] keys = Enumerable.Range(0, 20).Select(_ => WebAdmin.NewKey()).ToArray();
            Assert.That(keys, Is.Unique);
            Assert.That(keys.All(key => key.Length == 43), Is.True);
            Assert.That(keys.All(key => key.All(c => char.IsLetterOrDigit(c) || c is '-' or '_')), Is.True);
            Assert.That(keys.All(key => key.Length >= WebAdmin.MinimumKeyLength), Is.True);
        }

        [Test] public void OnlyTheExactKeyOpensTheActions()
        {
            string key = WebAdmin.NewKey();
            Assert.That(WebAdmin.KeyMatches(key, key), Is.True);
            Assert.That(WebAdmin.KeyMatches(key + "x", key), Is.False);
            Assert.That(WebAdmin.KeyMatches(key[..^1], key), Is.False);
            Assert.That(WebAdmin.KeyMatches(key.ToUpperInvariant(), key), Is.False);
            Assert.That(WebAdmin.KeyMatches(null, key), Is.False);
            Assert.That(WebAdmin.KeyMatches(string.Empty, key), Is.False);
        }

        [Test] public void NoKeyOrAShortKeyIsNeverAMatch()
        {
            Assert.That(WebAdmin.KeyMatches(string.Empty, string.Empty), Is.False);
            Assert.That(WebAdmin.KeyMatches(null, null), Is.False);
            Assert.That(WebAdmin.KeyMatches("secret", "secret"), Is.False, "a short key is refused even when equal");
        }

        [TestCase(true, true, 43, true)] [TestCase(true, true, 31, false)] [TestCase(true, false, 43, false)]
        [TestCase(false, true, 43, false, TestName = "Actions never work with the service off")]
        [TestCase(true, true, 0, false)]
        public void TheActionsNeedTheServiceTheSwitchAndAKey(bool service, bool actions, int keyLength, bool expected) =>
            Assert.That(WebAdmin.ActionsAllowed(service, actions, new string('k', keyLength)), Is.EqualTo(expected));

        [Test] public void ANullKeyDoesNotAllowTheActions() => Assert.That(WebAdmin.ActionsAllowed(true, true, null), Is.False);

        [TestCase("DELETE-ALL-BOTS", "DELETE-ALL-BOTS", true)] [TestCase(" DELETE-ALL-BOTS ", "DELETE-ALL-BOTS", true)]
        [TestCase("delete-all-bots", "DELETE-ALL-BOTS", false)] [TestCase("DELETE-ALL", "DELETE-ALL-BOTS", false)]
        [TestCase(null, "DELETE-ALL-BOTS", false)] [TestCase("", "DELETE-ALL-BOTS", false)]
        public void AConfirmTextMustBeExact(string supplied, string expected, bool ok) =>
            Assert.That(WebAdmin.ConfirmOk(supplied, expected), Is.EqualTo(ok));

        [Test] public void EveryDestructiveActionHasItsOwnConfirmText()
        {
            string[] texts = [WebAdmin.ConfirmStopServer, WebAdmin.ConfirmForceClose, WebAdmin.ConfirmDeleteAllBots,
                WebAdmin.ConfirmDeleteMatchingBots, WebAdmin.ConfirmResetKeeps, WebAdmin.ConfirmDeleteRecords, WebAdmin.ConfirmStopEvent,
                WebAdmin.ConfirmResetCooldown, WebAdmin.ConfirmForceExpedition, WebAdmin.ConfirmRelicRaid, WebAdmin.ConfirmDragonRaid];
            Assert.That(texts, Is.Unique);
            Assert.That(texts.All(text => text == text.ToUpperInvariant() && text.Length > 6), Is.True);
        }

        [TestCase("Albion", 1)] [TestCase("midgard", 2)] [TestCase("HIBERNIA", 3)] [TestCase("Mordor", 0)] [TestCase("", 0)] [TestCase(null, 0)]
        public void TheRealmNumberIsTheGamesOwn(string realm, int expected) => Assert.That(WebAdmin.RealmId(realm), Is.EqualTo(expected));

        [TestCase("Albion", 8, 1, true)] [TestCase("Midgard", 80, 50, true)] [TestCase("Hibernia", 8, 50, true)]
        [TestCase("Albion", 5, 1, false)] [TestCase("Albion", 10, 1, false)] [TestCase("Albion", 100, 1, false)] [TestCase("Albion", 0, 1, false)]
        [TestCase("Albion", 8, 2, false)] [TestCase("Albion", 8, 0, false)] [TestCase("Albion", 8, 51, false)] [TestCase("Nowhere", 8, 1, false)]
        public void OnlyTheDashboardsOwnBatchesAreMade(string realm, int count, int level, bool ok) =>
            Assert.That(WebAdmin.ValidateCreate(realm, count, level) == null, Is.EqualTo(ok));

        [TestCase("stop", "Dragon", "STOP-EVENT")] [TestCase("reset-cooldown", "Keep", "RESET-COOLDOWN")]
        [TestCase("start", "Dragon", "DRAGON-RAID")] [TestCase("start", "Epic dungeon", "FORCE-EXPEDITION")]
        [TestCase("start", "Neutral raid", "FORCE-EXPEDITION")] [TestCase("start", "Keep", "")] [TestCase("start", "Relic", "")]
        [TestCase("start", "Relic keep", "RELIC-RAID")]
        public void AnEventActionAsksForTheTextTheDashboardAsksAQuestionFor(string action, string kind, string expected) =>
            Assert.That(WebAdmin.EventConfirmation(action, kind), Is.EqualTo(expected));

        [TestCase("Albion", 1, 1, 1, true)]
        [TestCase("Albion", 21, 1, 50, false, TestName = "A Midgard class is refused for Albion")]
        [TestCase("Midgard", 21, 8, 50, true)]
        [TestCase("Hibernia", 47, 80, 1, true)]
        [TestCase("Albion", null, 1, 1, false)]
        [TestCase("Albion", 999, 1, 1, false)]
        [TestCase("Albion", 1, 0, 1, false)]
        [TestCase("Albion", 1, 81, 1, false)]
        [TestCase("Albion", 1, 1, 0, false)]
        [TestCase("Albion", 1, 1, 51, false)]
        [TestCase("Nowhere", 1, 1, 1, false)]
        public void ASpecificClassMustBelongToTheRealmAndStayInTheDashboardsLimits(string realm, int? classId, int count, int level, bool ok) =>
            Assert.That(WebAdmin.ValidateCreateSpecific(realm, classId, count, level) == null, Is.EqualTo(ok));

        [TestCase(null, null, false)] [TestCase(50, null, true)] [TestCase(null, 1, true)] [TestCase(1, 1, true)]
        [TestCase(0, null, false)] [TestCase(51, null, false)] [TestCase(null, 999, false)]
        public void DeleteMatchingNeedsAFilterAndTheDashboardsLimits(int? level, int? classId, bool ok) =>
            Assert.That(WebAdmin.ValidateDeleteMatching(level, classId) == null, Is.EqualTo(ok));

        private static OptionsDto Valid() => new(2, 3, false, true, true, 1, 0, 20, true, true, 2, 2, false, true, false, 12000, false, 0.25,
            80, 32, 0, 2, 80, 15);

        [Test] public void TheDashboardsOwnOptionsAreAccepted() => Assert.That(WebAdmin.ValidateOptions(Valid()), Is.Null);

        [Test] public void OptionsOutsideTheDashboardsLimitsAreRefused()
        {
            Assert.That(WebAdmin.ValidateOptions(Valid() with { PlayerXpRate = 4 }), Is.Not.Null, "XP rates are 1, 2, 3, 5, 10");
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotXpRate = 2.5 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { LoginMinimumLevel = 0 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { LoginMinimumLevel = 51 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { LoginMaximumLevel = 51 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { LoginMinimumLevel = 30, LoginMaximumLevel = 20 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { LoginMinimumLevel = 30, LoginMaximumLevel = 0 }), Is.Null, "0 is no upper limit");
            Assert.That(WebAdmin.ValidateOptions(Valid() with { StartupRampMinutes = 61 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { StartupRampMinutes = -1 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { ClientVisibilityDistance = 5999 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { ClientVisibilityDistance = 24001 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { ClientVisibilityDistance = null }), Is.Null, "omitted means unchanged");
            Assert.That(WebAdmin.ValidateOptions(Valid() with { ManaRegenModifier = 0.05 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { EnduranceRegenModifier = 51 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { ManaRegenModifier = double.NaN }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotRr3RpRate = 0 }), Is.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotRr3RpRate = 1 }), Is.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotRr3RpRate = null }), Is.Null, "omitted means unchanged");
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotRr3RpRate = -0.1 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotRr3RpRate = 1.1 }), Is.Not.Null);
            Assert.That(WebAdmin.ValidateOptions(Valid() with { BotRr3RpRate = double.NaN }), Is.Not.Null);
        }

        [Test]
        public void TheRealmRaidNumbersHaveTheDashboardsLimits()
        {
            Assert.Multiple(() =>
            {
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidAttackers = 7 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidAttackers = 241 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidAttackers = 8 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidAttackers = 240 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidDefenders = -1 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidDefenders = 241 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidDefenders = 0 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidThirdRealm = -1 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidThirdRealm = 241 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidThirdRealm = 240 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidMusterMissingGroups = -1 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidMusterMissingGroups = 11 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidMusterMissingGroups = 0 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidMusterMissingGroups = 10 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { DragonRaidAttackers = 7 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { DragonRaidAttackers = 241 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { DragonRaidAttackers = 240 }), Is.Null);
                Assert.That(WebAdmin.ValidateOptions(Valid() with { RelicRaidAttackers = null }), Is.Not.Null,
                    "the five raid numbers are sent together or not at all");
                Assert.That(WebAdmin.ValidateOptions(Valid() with
                {
                    RelicRaidAttackers = null, RelicRaidDefenders = null, RelicRaidThirdRealm = null,
                    RelicRaidMusterMissingGroups = null, DragonRaidAttackers = null
                }), Is.Null, "an older page that sends none leaves them unchanged");
            });
        }

        [TestCase(0, true)] [TestCase(15, true)] [TestCase(100, true)] [TestCase(-1, false)] [TestCase(101, false)]
        public void TheMarchLeaderSpeedSongReductionIsAPercentage(int percent, bool ok) =>
            Assert.That(WebAdmin.ValidateOptions(Valid() with { RaidMarchLeaderSpeedSongReduction = percent }) == null, Is.EqualTo(ok));

        [Test] public void AnOmittedMarchLeaderSpeedSongReductionIsLeftUnchanged() =>
            Assert.That(WebAdmin.ValidateOptions(Valid() with { RaidMarchLeaderSpeedSongReduction = null }), Is.Null);

        [TestCase(0, true)] [TestCase(900, true)] [TestCase(10_000, true)] [TestCase(-1, false)] [TestCase(10_001, false)]
        public void TheDragonDamageCapIsPerHit(int cap, bool ok) =>
            Assert.That(WebAdmin.ValidateOptions(Valid() with { DragonAttackDamageCap = cap }) == null, Is.EqualTo(ok));

        [Test] public void AnOmittedDragonDamageCapIsLeftUnchanged() =>
            Assert.That(WebAdmin.ValidateOptions(Valid() with { DragonAttackDamageCap = null }), Is.Null);

        private static PopulationSettingsDto ValidPopulation() => new(true, 40, 80, 302, 50_000, 30, 8, 5);

        [Test] public void TheDashboardsOwnAutoPopulationIsAccepted() =>
            Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation()), Is.Null);

        [Test]
        public void AutoPopulationOutsideTheDashboardsLimitsIsRefused()
        {
            Assert.Multiple(() =>
            {
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { TargetPerRealm = -1 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { TargetPerRealm = 1001 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { Cap36To49 = 10_001 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { Cap50 = -1 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { TotalCap = 1_000_001 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { CreationMinutes = 0 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { CreationBatch = 81 }), Is.Not.Null);
                Assert.That(WebAdmin.ValidatePopulationSettings(ValidPopulation() with { CapMinutes = 61 }), Is.Not.Null);
            });
        }

        [Test] public void TheKeyIsMadeOnceAndSurvivesASaveAndALoad()
        {
            var settings = new WebSettings { ServiceEnabled = true, ActionsEnabled = true };
            Assert.That(settings.EnsureKey(), Is.True, "made the first time");
            string key = settings.AdminKey;
            Assert.That(key.Length, Is.GreaterThanOrEqualTo(WebAdmin.MinimumKeyLength));
            Assert.That(settings.EnsureKey(), Is.False, "not again");
            Assert.That(settings.AdminKey, Is.EqualTo(key));

            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dashboard-web-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                settings.Save(folder);
                WebSettings loaded = WebSettings.Load(folder);
                Assert.That((loaded.ServiceEnabled, loaded.ActionsEnabled, loaded.AdminKey), Is.EqualTo((true, true, key)));
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        [Test] public void AShortKeyIsReplacedWhenTheActionsAreTurnedOn()
        {
            var settings = new WebSettings { AdminKey = "short" };
            Assert.That(settings.EnsureKey(), Is.True);
            Assert.That(settings.AdminKey.Length, Is.EqualTo(43));
        }

        [Test] public void FiveWrongKeysFromOneAddressBlockItForFiveMinutes()
        {
            var throttle = new FailureThrottle();
            for (int i = 0; i < FailureThrottle.MaximumFailures - 1; i++)
            {
                throttle.Failed("10.0.0.7", 1_000 + i);
                Assert.That(throttle.IsBlocked("10.0.0.7", 2_000), Is.False);
            }
            throttle.Failed("10.0.0.7", 1_100);
            Assert.That(throttle.IsBlocked("10.0.0.7", 2_000), Is.True);
            Assert.That(throttle.IsBlocked("10.0.0.8", 2_000), Is.False, "another address is not blocked");
            Assert.That(throttle.IsBlocked("10.0.0.7", 1_100 + FailureThrottle.WindowMilliseconds), Is.False, "the window ends");
        }

        [Test] public void ARightKeyClearsTheCount()
        {
            var throttle = new FailureThrottle();
            for (int i = 0; i < 4; i++) throttle.Failed("a", 1_000);
            throttle.Succeeded("a");
            throttle.Failed("a", 1_001);
            Assert.That(throttle.IsBlocked("a", 1_002), Is.False);
        }

        [Test] public void AJobGoesFromRunningToDoneOrFailedAndTheRegistryKeepsTheNewest()
        {
            var registry = new JobRegistry();
            Job first = registry.Start("bots.create", total: 8);
            Assert.That((first.State, first.Done, first.Total), Is.EqualTo(("running", 0, 8)));
            registry.Finish(first, true, "Created 8 bots.");
            Assert.That((first.State, first.Done, first.Message), Is.EqualTo(("done", 8, "Created 8 bots.")));
            Assert.That(first.FinishedUtc, Is.Not.Null);
            Job second = registry.Start("keeps.reset");
            registry.Finish(second, false, "Stop the server completely first.");
            Assert.That(registry.Find(second.Id)!.State, Is.EqualTo("failed"));
            Assert.That(registry.Find("nothing"), Is.Null);
            for (int i = 0; i < JobRegistry.Keep + 10; i++) registry.Start("x");
            Assert.That(registry.Count, Is.EqualTo(JobRegistry.Keep));
            Assert.That(registry.Find(first.Id), Is.Null, "the oldest are dropped");
        }

        [TestCase("", "server", "server")]
        [TestCase("  client  ", "server", "client")]
        [TestCase(null, " server ", "server")]
        [TestCase("  ", "", "")]
        public void TheGmAccountIsTheConfiguredOneOrTheServerAccount(string? configured, string? server, string expected) =>
            Assert.That(WebAdmin.ResolveGmAccount(configured, server), Is.EqualTo(expected));

        [TestCase("Client", "client", true)]
        [TestCase(" client ", "CLIENT", true)]
        [TestCase("other", "client", false)]
        [TestCase("", "client", false)]
        [TestCase(null, "client", false)]
        [TestCase("client", "", false)]
        public void OnlyTheConfiguredGmAccountMatches(string? account, string? allowed, bool expected) =>
            Assert.That(WebAdmin.IsGmAccount(account, allowed), Is.EqualTo(expected));
    }
}
