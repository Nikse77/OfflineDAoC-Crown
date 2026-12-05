using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_NpcMovementFollow
    {
        private static readonly IObjectDatabase Empty =
            DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

        private sealed class Server : GameServer
        {
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private GameServer _previousServer;

        [SetUp]
        public void SetUp()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
        }

        [TearDown]
        public void TearDown() => GameServer.LoadTestDouble(_previousServer);

        [Test]
        public void FollowTickWithAClearedTargetEndsTheFollowWithoutThrowing()
        {
            var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            var movement = new NpcMovementComponent(npc);
            MethodInfo method = typeof(NpcMovementComponent).GetMethod("FollowTick",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);

            object first = null;
            Assert.DoesNotThrow(() => first = method.Invoke(movement, null));
            Assert.That(first, Is.EqualTo(0));
            Assert.DoesNotThrow(() => method.Invoke(movement, null));
        }
    }
}
