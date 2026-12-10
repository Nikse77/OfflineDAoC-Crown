using System;
using System.Threading.Tasks;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.UnitTests
{
    /// <summary>
    /// The shutdown watchdog exists because WPF can stay blocked in the Text Services Framework after
    /// the main window has closed (owner report 2026-12-10). These tests use an injected termination
    /// action: they never terminate the test process.
    /// </summary>
    [TestFixture]
    public class UT_ShutdownWatchdog
    {
        [Test]
        public async Task TheWatchdogRunsTheTerminationAfterTheGracePeriod()
        {
            var fired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ShutdownWatchdog.Arm(TimeSpan.FromMilliseconds(50), () => fired.TrySetResult(true));

            Task completed = await Task.WhenAny(fired.Task, Task.Delay(TimeSpan.FromSeconds(5)));

            Assert.That(completed, Is.SameAs(fired.Task));
        }
    }
}
