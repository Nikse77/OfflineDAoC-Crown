using System.Linq;
using System.Reflection;
using DOL.GS;
using DOL.GS.Commands;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_Level50Command
    {
        [Test]
        public void TheCommandIsRegisteredForEveryPlayerAsLevel50()
        {
            var attribute = typeof(Level50CommandHandler).GetCustomAttributes<CmdAttribute>().Single();
            Assert.Multiple(() =>
            {
                Assert.That(attribute.Cmd, Is.EqualTo("&level50"));
                Assert.That(attribute.Level, Is.EqualTo((uint)ePrivLevel.Player));
                Assert.That(Level50CommandHandler.TargetLevel, Is.EqualTo(50));
            });
        }
    }
}
