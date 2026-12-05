using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: at Caer Sursbrooke the ram crews were pulled into combat and the
    /// groups held on their fights. A crew at the engine is an operator; a bot still
    /// marching to it keeps its personal defense.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_SiegeOperator
    {
        private static readonly IObjectDatabase Empty =
            DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

        private sealed class Server : GameServer
        {
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private sealed class Bot : GameBot
        {
            private Bot() : base((OfflineWorldBotRecord)null) { }
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
            public override Region CurrentRegion { get; set; }
            public override eRealm Realm { get; set; }
            public override bool IsAlive => true;
            public override ICharacterClass CharacterClass => new ClassArmsman();
            public override bool InCombat => Combat;
            public override bool IsAttacking => Attacking;
            public bool Combat { get; set; }
            public bool Attacking { get; set; }
        }

        private sealed class TestDoor : GameKeepDoor
        {
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
            public override bool IsAlive => Alive;
            public override bool IsAttackableDoor => Attackable;
            public override bool IsPostern { get => Postern; set => Postern = value; }
            public override eDoorState State { get; set; } = eDoorState.Closed;
            public bool Alive { get; set; } = true;
            public bool Attackable { get; set; } = true;
            public bool Postern { get; set; }
        }

        private sealed class NoNavigation : PathfindingMgrBase { }

        private GameServer _previousServer;
        private Region _region;
        private GameKeep _keep;
        private DefaultKeepManager _manager;
        private readonly List<Bot> _bots = new();

        [OneTimeSetUp]
        public void SetUp()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
            _region = (Region)RuntimeHelpers.GetUninitializedObject(typeof(Region));
            typeof(Region).GetField("m_regionData", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_region, new RegionData { Id = 1 });
            typeof(Region).GetField("m_zones", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_region, new List<Zone>());
            _keep = new GameKeep
            {
                DBKeep = new DbKeep
                {
                    KeepID = 54, Name = "Caer Sursbrooke", Region = 1,
                    X = 582364, Y = 365512, Z = 5848, Realm = 1, Level = 5, BaseLevel = 50
                }
            };
            _keep.CurrentRegion = _region;
            _manager = new DefaultKeepManager();
            _manager.Keeps[54] = _keep;
            typeof(GameServer).GetField("m_keepManager", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(GameServer.Instance, _manager);
        }

        [OneTimeTearDown]
        public void TearDown() => GameServer.LoadTestDouble(_previousServer);

        [TearDown]
        public void ReleaseJobs()
        {
            foreach (Bot bot in _bots)
                AutonomousSiegeJobs.Release(bot);
            _bots.Clear();
        }

        private Bot NewBot()
        {
            var bot = (Bot)RuntimeHelpers.GetUninitializedObject(typeof(Bot));
            bot.CurrentRegion = _region;
            bot.Realm = eRealm.Midgard;
            bot.X = 0;
            bot.Y = 0;
            bot.Z = 0;
            typeof(GameBot).GetField("<IsAutonomousWorldBot>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bot, true);
            typeof(GameLiving).GetField("<TempProperties>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bot, new PropertyCollection());
            bot.ObjectState = GameObject.eObjectState.Active;
            _bots.Add(bot);
            return bot;
        }

        private static void Acquire(Bot bot) =>
            Assert.That(AutonomousSiegeJobs.TryAcquire(bot, "rvr-keep-54", 8, false, out _, out _), Is.True);

        private static GameSiegeRam Engine(Bot bot) =>
            new() { Owner = bot, ObjectState = GameObject.eObjectState.Active, Health = 1000 };

        private static object NewDestination(string id, int x, int y, int z)
        {
            Type type = typeof(AutonomousWorldBotController).GetNestedType("CampDestination",
                BindingFlags.NonPublic);
            Assert.That(type, Is.Not.Null);
            return Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new object[]
                {
                    id, "Caer Sursbrooke", "Frontier", (ushort)1, x, y, z, 1, false, true, null, 50
                }, null);
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, name);
            field.SetValue(target, value);
        }

        private static T GetField<T>(object target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, name);
            return (T)field.GetValue(target);
        }

        private static AutonomousWorldBotController ExposedLordController()
        {
            var controller = new AutonomousWorldBotController();
            SetField(controller, "_rvrIntent", AutonomousRvrEventLayer.Intent.AssaultKeep);
            SetField(controller, "_rvrDestination",
                NewDestination("rvr-keep-54", 582364, 365512, 5848));
            SetField(controller, "_rvrSharedEvent", false);
            return controller;
        }

        private static bool RunSiegeJob(AutonomousWorldBotController controller, Bot bot)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("TryRunSiegeJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(controller, new object[] { bot });
        }

        [Test]
        public void JobWithoutAnEngineFarFromTheKeepIsNotAnOperator()
        {
            Bot bot = NewBot();
            Acquire(bot);
            Assert.That(AutonomousSiegeJobs.IsSiegeOperator(bot), Is.False);
        }

        [Test]
        public void JobNearTheAssignedKeepWithoutAnApproachIsNotAnOperator()
        {
            Bot bot = NewBot();
            bot.X = 582199;
            bot.Y = 365639;
            bot.Z = 6043;
            Acquire(bot);
            Assert.That(AutonomousSiegeJobs.IsSiegeOperator(bot), Is.False);
        }

        [Test]
        public void JobWalkingToItsVerifiedSpotIsAnOperator()
        {
            Bot bot = NewBot();
            bot.X = 582199;
            bot.Y = 365639;
            bot.Z = 6043;
            Acquire(bot);
            bot.TempProperties.SetProperty(AutonomousSiegeJobs.EnRouteUntilProperty,
                GameLoop.GameLoopTime + 30_000);
            Assert.That(AutonomousSiegeJobs.IsSiegeOperator(bot), Is.True);
        }

        [Test]
        public void ReleasingSiegeJobClearsTheEnRouteMarker()
        {
            Bot bot = NewBot();
            bot.X = 582199;
            bot.Y = 365639;
            bot.Z = 6043;
            Acquire(bot);
            bot.TempProperties.SetProperty(AutonomousSiegeJobs.EnRouteUntilProperty,
                GameLoop.GameLoopTime + 30_000);
            var controller = new AutonomousWorldBotController();
            MethodInfo release = typeof(AutonomousWorldBotController).GetMethod("ReleaseSiegeJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(release, Is.Not.Null);
            release.Invoke(controller, new object[] { bot });
            Assert.That(AutonomousSiegeJobs.IsSiegeOperator(bot), Is.False);
            Assert.That(bot.TempProperties.GetProperty<long>(AutonomousSiegeJobs.EnRouteUntilProperty),
                Is.EqualTo(0));
        }

        [Test]
        public void JobWithoutProgressForAMinuteIsReleased()
        {
            long now = 100_000;
            var controller = new AutonomousWorldBotController();
            Bot bot = NewBot();
            bot.X = 582199;
            bot.Y = 365639;
            bot.Z = 6043;
            Acquire(bot);
            typeof(AutonomousWorldBotController).GetField("_siegeJobActive",
                BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, true);
            typeof(AutonomousWorldBotController).GetField("_siegeJobKeep",
                BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, "rvr-keep-54");
            typeof(AutonomousWorldBotController).GetField("_siegeLastJobProgress",
                BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, now - 61_000);

            MethodInfo stalled = typeof(AutonomousWorldBotController).GetMethod("ReleaseStalledSiegeJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(stalled, Is.Not.Null);
            Assert.That((bool)stalled.Invoke(controller, new object[] { bot, now }), Is.True);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
            Assert.That(GetField<string>(controller, "_siegeJobKeep"), Is.Null,
                "the log is written before the job keep is cleared");
        }

        [Test]
        public void SiegeReleaseLogLineKeepsTheJobKeep()
        {
            Bot bot = NewBot();
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("SiegeLogLine",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            string line = (string)method.Invoke(null, new object[]
            {
                "released", bot, "rvr-keep-54", null, "no progress toward an engine"
            });
            Assert.That(line, Does.Contain("keep=rvr-keep-54"));
        }

        [Test]
        public void AnEngineOwnerIsNeverAbandonedForJobProgress()
        {
            MethodInfo shouldAbandon = typeof(AutonomousWorldBotController).GetMethod("ShouldAbandonSiegeJob",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(shouldAbandon, Is.Not.Null);
            long now = 100_000;
            Assert.That((bool)shouldAbandon.Invoke(null, new object[] { true, true, now - 61_000, now }), Is.False,
                "a bot reloading its engine is making progress");
            Assert.That((bool)shouldAbandon.Invoke(null, new object[] { true, false, now - 61_000, now }), Is.True);
        }

        private static void MarkEnRoute(AutonomousWorldBotController controller, Bot bot, long now,
            Vector3 destination)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("MarkSiegeEnRoute",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(controller, new object[] { bot, now, destination });
        }

        private static bool ReleaseStalled(AutonomousWorldBotController controller, Bot bot, long now)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("ReleaseStalledSiegeJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(controller, new object[] { bot, now });
        }

        private static bool ApproachProgressed(float bestDistance, float currentDistance)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("SiegeApproachProgressed",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(null, new object[] { bestDistance, currentDistance });
        }

        [Test]
        public void AStationaryApproachRenewsTheLeaseButNotTheJobTimer()
        {
            Bot bot = NewBot();
            bot.X = 1000;
            bot.Y = 0;
            bot.Z = 0;
            var controller = new AutonomousWorldBotController();
            MarkEnRoute(controller, bot, 1_000, new Vector3(0, 0, 0));
            SetField(controller, "_siegeLastJobProgress", 1_000L);

            MarkEnRoute(controller, bot, 61_000, new Vector3(0, 0, 0));

            Assert.That(GetField<long>(controller, "_siegeLastJobProgress"), Is.EqualTo(1_000L),
                "a repeated path order from the same spot is not engine progress");
            Assert.That(bot.TempProperties.GetProperty<long>(AutonomousSiegeJobs.EnRouteUntilProperty),
                Is.EqualTo(91_000L), "the en-route lease still renews");
        }

        [Test]
        public void AnApproachThatClosesAHundredUnitsRefreshesTheJobTimer()
        {
            Bot bot = NewBot();
            bot.X = 1000;
            bot.Y = 0;
            bot.Z = 0;
            var controller = new AutonomousWorldBotController();
            MarkEnRoute(controller, bot, 1_000, new Vector3(0, 0, 0));
            SetField(controller, "_siegeLastJobProgress", 1_000L);

            bot.X = 900;
            MarkEnRoute(controller, bot, 5_000, new Vector3(0, 0, 0));

            Assert.That(GetField<long>(controller, "_siegeLastJobProgress"), Is.EqualTo(5_000L));
            Assert.That(GetField<float>(controller, "_siegeApproachBestDistance"), Is.EqualTo(900f));
            Assert.That(ApproachProgressed(1000f, 899f), Is.True);
            Assert.That(ApproachProgressed(1000f, 901f), Is.False);
        }

        [Test]
        public void ANewDestinationResetsTheBestDistanceWithoutCreditingProgress()
        {
            Bot bot = NewBot();
            bot.X = 1000;
            bot.Y = 0;
            bot.Z = 0;
            var controller = new AutonomousWorldBotController();
            MarkEnRoute(controller, bot, 1_000, new Vector3(0, 0, 0));
            SetField(controller, "_siegeLastJobProgress", 2_000L);

            MarkEnRoute(controller, bot, 5_000, new Vector3(2000, 0, 0));

            Assert.That(GetField<float>(controller, "_siegeApproachBestDistance"), Is.EqualTo(1000f),
                "the best distance restarts from the new destination");
            Assert.That(GetField<long>(controller, "_siegeLastJobProgress"), Is.EqualTo(2_000L),
                "changing the destination alone is not progress");
        }

        [Test]
        public void AStationaryApproachLosesTheJobAfterTheLimit()
        {
            long now = 100_000;
            Bot bot = NewBot();
            bot.X = 1000;
            bot.Y = 0;
            bot.Z = 0;
            Acquire(bot);
            var controller = new AutonomousWorldBotController();
            SetField(controller, "_siegeJobActive", true);
            SetField(controller, "_siegeLastJobProgress", 39_000L);
            MarkEnRoute(controller, bot, 40_000, new Vector3(0, 0, 0));
            MarkEnRoute(controller, bot, now, new Vector3(0, 0, 0));

            Assert.That(GetField<long>(controller, "_siegeLastJobProgress"), Is.EqualTo(39_000L));
            Assert.That(ReleaseStalled(controller, bot, now), Is.True);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
        }

        [Test]
        public void RecentProgressKeepsTheJobAlive()
        {
            long now = 100_000;
            Bot bot = NewBot();
            Acquire(bot);
            var controller = new AutonomousWorldBotController();
            SetField(controller, "_siegeJobActive", true);
            SetField(controller, "_siegeLastJobProgress", now - 1_000);

            Assert.That(ReleaseStalled(controller, bot, now), Is.False);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.True);
        }

        [Test]
        public void JobWithAnActiveEngineIsAnOperatorEvenAwayFromTheKeep()
        {
            Bot bot = NewBot();
            Acquire(bot);
            GameSiegeRam ram = Engine(bot);
            try
            {
                Assert.That(AutonomousSiegeJobs.IsSiegeOperator(bot), Is.True);
            }
            finally
            {
                ram.Owner = null;
            }
        }

        [Test]
        public void AnEngineWithoutAJobIsNotAnOperator()
        {
            Bot bot = NewBot();
            GameSiegeRam ram = Engine(bot);
            try
            {
                Assert.That(AutonomousSiegeJobs.IsSiegeOperator(bot), Is.False);
            }
            finally
            {
                ram.Owner = null;
            }
        }

        [Test]
        public void GroupCombatIgnoresAnOperatorButNotTheSameBotAfterRelease()
        {
            Bot bot = NewBot();
            Acquire(bot);
            GameSiegeRam ram = Engine(bot);
            bot.Combat = true;
            bot.Attacking = true;
            try
            {
                Assert.That(AutonomousGroupCombat.IsFighting(bot, GameLoop.GameLoopTime), Is.False);
                Assert.That(AutonomousGroupCombat.NeedsHelp(bot, GameLoop.GameLoopTime), Is.False);

                AutonomousSiegeJobs.Release(bot);
                Assert.That(AutonomousGroupCombat.IsFighting(bot, GameLoop.GameLoopTime), Is.True);
                Assert.That(AutonomousGroupCombat.NeedsHelp(bot, GameLoop.GameLoopTime), Is.True);
            }
            finally
            {
                ram.Owner = null;
            }
        }

        [Test]
        public void GroupLeaderCannotTakeASiegeJob()
        {
            Bot bot = NewBot();
            var group = new Group(bot);
            bot.Group = group;
            Assert.That(AutonomousSiegeJobs.TryAcquire(bot, "rvr-keep-54", 8, false, out _, out _), Is.False);
        }

        [Test]
        public void ChooseLeaderSkipsAnOperatorWhenAnotherMemberIsFree()
        {
            Bot leader = NewBot();
            Bot normal = NewBot();
            var group = new Group(leader);
            leader.Group = group;
            normal.Group = group;
            leader.TempProperties.SetProperty("SiegeJobUntil", GameLoop.GameLoopTime + 60_000);
            GameSiegeRam ram = Engine(leader);
            try
            {
                MethodInfo method = typeof(AutonomousBotGroupCoordinator).GetMethod("ChooseLeader",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(Group), typeof(GameBot[]) }, null);
                Assert.That(method, Is.Not.Null);
                var chosen = (GameBot)method.Invoke(null, new object[] { group, new GameBot[] { leader, normal } });
                Assert.That(chosen, Is.SameAs(normal));
            }
            finally
            {
                ram.Owner = null;
            }
        }

        private static bool StandDown(bool doorMissing, bool jobActive, bool holdsJob, bool ownsEngine)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("ShouldStandDownSiege",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(null, new object[]
            {
                doorMissing, jobActive, holdsJob, ownsEngine
            });
        }

        [Test]
        public void AnUnaffiliatedBotDoesNotStandDownOnAnOpenKeep()
        {
            Assert.That(StandDown(true, false, false, false), Is.False);
        }

        [Test]
        public void AnyEngineCrewStandsDownOnceTheLordIsExposed()
        {
            Assert.That(StandDown(true, true, true, false), Is.True);
            Assert.That(StandDown(true, true, false, true), Is.True);
        }

        [Test]
        public void AnEligibleBotTakesNoJobOnceTheLordIsExposed()
        {
            Bot bot = NewBot();
            bot.X = 582364;
            bot.Y = 365512;
            bot.Z = 5848;
            var controller = ExposedLordController();

            Assert.That(RunSiegeJob(controller, bot), Is.False);
            Assert.That(RunSiegeJob(controller, bot), Is.False);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
            Assert.That(GetField<bool>(controller, "_siegeJobActive"), Is.False);
            Assert.That(AutonomousSiegeOwnership.All(bot), Is.Empty);
        }

        [Test]
        public void AJobHolderIsReleasedOnceAndDoesNotReacquireOnAnExposedKeep()
        {
            Bot bot = NewBot();
            bot.X = 582364;
            bot.Y = 365512;
            bot.Z = 5848;
            Acquire(bot);
            var controller = ExposedLordController();

            Assert.That(RunSiegeJob(controller, bot), Is.False);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
            Assert.That(GetField<bool>(controller, "_siegeJobActive"), Is.False);
            Assert.That(RunSiegeJob(controller, bot), Is.False);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
        }

        [Test]
        public void AnEngineCrewIsReleasedOnceAndDoesNotReacquireOnAnExposedKeep()
        {
            Bot bot = NewBot();
            bot.X = 582364;
            bot.Y = 365512;
            bot.Z = 5848;
            Acquire(bot);
            GameSiegeRam ram = Engine(bot);
            try
            {
                var controller = ExposedLordController();
                Assert.That(RunSiegeJob(controller, bot), Is.False);
                Assert.That(ram.Owner, Is.Null);
                Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
                Assert.That(RunSiegeJob(controller, bot), Is.False);
                Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
            }
            finally
            {
                ram.Owner = null;
            }
        }

        [Test]
        public void AnExposedKeepHasNoSupplyDoor()
        {
            Bot bot = NewBot();
            bot.X = 582364;
            bot.Y = 365512;
            bot.Z = 5848;
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("KeepHasSiegeDoor",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            Assert.That((bool)method.Invoke(null, new object[] { bot, _keep }), Is.False);
        }

        [Test]
        public void ExposedSupplyPreparationTakesNoJob()
        {
            Bot bot = NewBot();
            bot.X = 582364;
            bot.Y = 365512;
            bot.Z = 5848;
            var controller = ExposedLordController();
            SetField(controller, "_rvrSharedEvent", true);
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("PrepareSiegeResponseSupplies",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            Assert.That((bool)method.Invoke(controller, new object[] { bot, 100_000L }), Is.False);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
        }

        [Test]
        public void ReleaseClearsTheJobFlagEvenWhenTheLastKindWasRam()
        {
            var controller = new AutonomousWorldBotController();
            Bot bot = NewBot();
            FieldInfo active = typeof(AutonomousWorldBotController).GetField("_siegeJobActive",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(active, Is.Not.Null);
            active.SetValue(controller, true);
            MethodInfo release = typeof(AutonomousWorldBotController).GetMethod("ReleaseSiegeJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(release, Is.Not.Null);
            release.Invoke(controller, new object[] { bot });
            Assert.That(active.GetValue(controller), Is.False);
            Assert.That(AutonomousSiegeJobs.Holds(bot), Is.False);
        }

        [Test]
        public void DuplicateDoorPositionsDoNotBreakKeepTravelApproach()
        {
            var keep = new GameKeep
            {
                DBKeep = new DbKeep
                {
                    KeepID = 163, Name = "Duplicate doors", Region = 1,
                    X = 518990, Y = 445345, Z = 9080, Realm = 1, Level = 5, BaseLevel = 50
                }
            };
            keep.CurrentRegion = _region;
            keep.Doors.Add("163000401", new TestDoor { DoorId = 163000401, X = 517990, Y = 445345, Z = 9080 });
            keep.Doors.Add("163000402", new TestDoor { DoorId = 163000402, X = 517990, Y = 445345, Z = 9080 });
            _manager.Keeps[163] = keep;
            try
            {
                Bot bot = NewBot();
                bot.X = 517990;
                bot.Y = 445345;
                bot.Z = 9080;
                Type destinationType = typeof(AutonomousWorldBotController)
                    .GetNestedType("CampDestination", BindingFlags.NonPublic);
                Assert.That(destinationType, Is.Not.Null);
                object destination = Activator.CreateInstance(destinationType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new object[]
                    {
                        "rvr-keep-163", "Duplicate doors", "Frontier", (ushort)1, 518990, 445345, 9080, 1, false, true,
                        null, 50
                    }, null);
                MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("TryResolveKeepTravelApproach",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(method, Is.Not.Null);
                object[] arguments =
                {
                    bot, destination, new NoNavigation(), new Vector3(517990, 445345, 9080), null
                };
                Assert.DoesNotThrow(() => method.Invoke(new AutonomousWorldBotController(), arguments));
            }
            finally
            {
                _manager.Keeps.Remove(163);
            }
        }

        private static bool MoveInterrupted(bool weaponAlive, bool ownsWeapon, bool operatorAtEngine,
            bool botInCombat, bool weaponInCombat, long elapsed)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("SiegeMoveInterrupted",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(null, new object[]
            {
                weaponAlive, ownsWeapon, operatorAtEngine, botInCombat, weaponInCombat, elapsed
            });
        }

        [Test]
        public void AnOperatorRelocationIgnoresItsOwnCombatState()
        {
            Assert.That(MoveInterrupted(true, true, true, true, false, 1_000), Is.False);
        }

        [Test]
        public void ANonOperatorRelocationStillStopsOnItsOwnCombatState()
        {
            Assert.That(MoveInterrupted(true, true, false, true, false, 1_000), Is.True);
        }

        [Test]
        public void AnEngineInCombatStillStopsAnOperatorRelocation()
        {
            Assert.That(MoveInterrupted(true, true, true, false, true, 1_000), Is.True);
            Assert.That(MoveInterrupted(true, true, true, false, false, 180_001), Is.True);
        }

        [Test]
        public void FrontierThreatDoesNotEngageAnApproachingOperator()
        {
            Bot bot = NewBot();
            bot.X = 582199;
            bot.Y = 365639;
            bot.Z = 6043;
            Acquire(bot);
            bot.TempProperties.SetProperty(AutonomousSiegeJobs.EnRouteUntilProperty,
                GameLoop.GameLoopTime + 30_000);
            var brain = new BotBrain { Body = bot };
            Assert.That(new AutonomousWorldBotController().TryEngageFrontierThreat(brain), Is.False);
        }
    }
}
