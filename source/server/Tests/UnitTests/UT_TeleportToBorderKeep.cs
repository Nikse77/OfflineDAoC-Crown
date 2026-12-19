using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_TeleportToBorderKeep
    {
        [TestCase(eRealm.Albion, "Castle Sauvage", 1)]
        [TestCase(eRealm.Midgard, "Svasud Faste", 100)]
        [TestCase(eRealm.Hibernia, "Druim Ligen", 200)]
        public void SelectsTheRealmBorderKeep(eRealm realm, string teleportId, int region)
        {
            var destination = TeleportToBorderKeepCommandHandler.BorderKeep(realm);
            Assert.That(destination, Is.Not.Null);
            Assert.That(destination.TeleportId, Is.EqualTo(teleportId));
            Assert.That(destination.Region, Is.EqualTo((ushort)region));
            Assert.That(destination.Name, Is.EqualTo(teleportId));
        }

        [Test]
        public void NoBorderKeepForMissingRealm()
        {
            Assert.That(TeleportToBorderKeepCommandHandler.BorderKeep(eRealm.None), Is.Null);
        }

        [Test]
        public void FindsOnlyTheTeleportOfThatKeepAndRegion()
        {
            var destination = TeleportToBorderKeepCommandHandler.BorderKeep(eRealm.Midgard);
            var other = new DbTeleport { TeleportID = "Castle Sauvage", RegionID = 1, X = 1, Y = 2, Z = 3, Heading = 4 };
            var wrongRegion = new DbTeleport { TeleportID = "Svasud Faste", RegionID = 1, X = 9, Y = 9, Z = 9, Heading = 9 };
            var right = new DbTeleport { TeleportID = "Svasud Faste", RegionID = 100, X = 767242, Y = 669591, Z = 5736, Heading = 1198 };

            DbTeleport found = TeleportToBorderKeepCommandHandler.FindTeleport(destination, new[] { other, wrongRegion, right });
            Assert.That(found, Is.SameAs(right));
            Assert.That(TeleportToBorderKeepCommandHandler.FindTeleport(destination, new[] { other, wrongRegion }), Is.Null);
            Assert.That(TeleportToBorderKeepCommandHandler.FindTeleport(destination, null), Is.Null);
            Assert.That(TeleportToBorderKeepCommandHandler.FindTeleport(null, new[] { right }), Is.Null);
        }
    }
}
