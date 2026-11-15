using System.Linq;
using System.Reflection;
using DOL.GS;
using DOL.GS.Commands;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_SetLevelCommand
    {
        [Test]
        public void TheCommandIsRegisteredForEveryPlayerAsSetlevel()
        {
            var attribute = typeof(SetLevelCommandHandler).GetCustomAttributes<CmdAttribute>().Single();
            Assert.Multiple(() =>
            {
                Assert.That(attribute.Cmd, Is.EqualTo("&setlevel"));
                Assert.That(attribute.Level, Is.EqualTo((uint)ePrivLevel.Player));
            });
        }

        [TestCase("12", true, 12)]
        [TestCase("1", true, 1)]
        [TestCase("50", true, 50)]
        [TestCase("0", false, 0)]
        [TestCase("51", false, 51)]
        [TestCase("-3", false, -3)]
        [TestCase("twelve", false, 0)]
        public void OnlyALevelFromOneToFiftyIsAccepted(string text, bool accepted, int level)
        {
            Assert.That(SetLevelCommandHandler.TryParseLevel(text, out int parsed), Is.EqualTo(accepted));
            if (accepted)
                Assert.That(parsed, Is.EqualTo(level));
        }
    }
}
