using System;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-04: the dashboard and the client-only program allow one instance per session.</summary>
    [TestFixture]
    public class UT_SingleInstance
    {
        [Test]
        public void ASecondGuardDoesNotAcquireTheSameName()
        {
            string name = $"OfflineDaoc.Dashboard.Tests.{Guid.NewGuid():N}";

            using SingleInstanceGuard? first = SingleInstanceGuard.TryAcquire(name);
            Assert.That(first, Is.Not.Null, "the first copy owns the name");

            using SingleInstanceGuard? second = SingleInstanceGuard.TryAcquire(name);
            Assert.That(second, Is.Null, "the second copy is refused while the first owns it");
        }

        [Test]
        public void TheNameIsFreeAfterTheGuardIsDisposed()
        {
            string name = $"OfflineDaoc.Dashboard.Tests.{Guid.NewGuid():N}";

            SingleInstanceGuard? first = SingleInstanceGuard.TryAcquire(name);
            Assert.That(first, Is.Not.Null, "the first copy owns the name");
            first!.Dispose();

            using SingleInstanceGuard? second = SingleInstanceGuard.TryAcquire(name);
            Assert.That(second, Is.Not.Null, "a new copy can start after the old one exits");
        }
    }
}
