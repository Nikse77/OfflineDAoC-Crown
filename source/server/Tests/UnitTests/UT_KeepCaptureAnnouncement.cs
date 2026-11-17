using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_KeepCaptureAnnouncement
{
    [TestCase((ushort)250, false)]
    [TestCase((ushort)251, false)]
    [TestCase((ushort)252, false)]
    [TestCase((ushort)253, false)]
    [TestCase((ushort)163, true)]
    [TestCase((ushort)200, true)]
    [TestCase((ushort)1, true)]
    [TestCase((ushort)100, true)]
    public void OnlyTheFrontierKeepsAreAnnouncedWhenTaken(ushort region, bool announced)
    {
        Assert.That(PlayerMgr.AnnouncesCapture(region), Is.EqualTo(announced));
    }
}
