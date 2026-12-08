using System.Numerics;
using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-12-08 (first relic raid, march on Dun Lamfhota): after the detour round Dun Bolg the march leader kept the
/// shorter leg of its old route and walked the army back east to it. A fresh keep route drops that leg.
/// </summary>
[TestFixture]
public class UT_KeepTravelReset
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void AFreshKeepRouteDropsTheOldShorterLeg()
    {
        var controller = new AutonomousWorldBotController();
        FieldInfo hop = typeof(AutonomousWorldBotController).GetField("_keepHop", Private);
        FieldInfo points = typeof(AutonomousWorldBotController).GetField("_keepTravelPoints", Private);
        hop.SetValue(controller, (Vector3?)new Vector3(417300, 358400, 5070));
        points.SetValue(controller, new[] { new Vector3(385088, 362208, 3703) });

        typeof(AutonomousWorldBotController).GetMethod("ResetKeepTravelPlan", Private).Invoke(controller, null);

        Assert.That(hop.GetValue(controller), Is.Null);
        Assert.That(points.GetValue(controller), Is.Null);
    }
}
