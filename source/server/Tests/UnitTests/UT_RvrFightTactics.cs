using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-17/18: the rules of the RvR fight module (RvrFightTactics).</summary>
    [TestFixture]
    public class UT_RvrFightTactics
    {
        [Test]
        public void AutonomousBotsAndCompanionsFightByTheRvrRules()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.FightsByRvrRules(true, false, true), Is.True, "an autonomous bot in RvR");
                Assert.That(RvrFightTactics.FightsByRvrRules(true, true, true), Is.True, "an autonomous bot in a player's group");
                Assert.That(RvrFightTactics.FightsByRvrRules(false, true, true), Is.True, "a temporary helper in a player's group");
                Assert.That(RvrFightTactics.FightsByRvrRules(false, false, true), Is.False, "a bot with neither");
                Assert.That(RvrFightTactics.FightsByRvrRules(true, true, false), Is.False, "outside RvR");
            });
        }

        [Test]
        public void OnlyCastersHealersAndPlayersAreProtected()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.IsProtectedVictim(true, false, false), Is.True, "a player");
                Assert.That(RvrFightTactics.IsProtectedVictim(false, true, false), Is.True, "a healer");
                Assert.That(RvrFightTactics.IsProtectedVictim(false, false, true), Is.True, "a caster");
                Assert.That(RvrFightTactics.IsProtectedVictim(false, false, false), Is.False, "another melee member is not");
            });
        }

        [Test]
        public void MeleeContactComesBeforeClosingAndRanged()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.ThreatRank(200, 250, 1800), Is.EqualTo(0), "in melee reach, however far from the tank");
                Assert.That(RvrFightTactics.ThreatRank(450, 250, 1800), Is.EqualTo(1), "closing within 500");
                Assert.That(RvrFightTactics.ThreatRank(1200, 250, 900), Is.EqualTo(2), "ranged, near the tank");
                Assert.That(RvrFightTactics.ThreatRank(1200, 250, 1100), Is.EqualTo(RvrFightTactics.NoThreat),
                    "ranged and far from the tank: not peeled");
            });
        }

        [Test]
        public void AssistTakesTheTargetMostAttackersAreOn()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.PickAssistIndex(new (int, float)[] { (1, 100), (3, 900), (2, 50) }), Is.EqualTo(1),
                    "most attackers");
                Assert.That(RvrFightTactics.PickAssistIndex(new (int, float)[] { (2, 700), (2, 300) }), Is.EqualTo(1),
                    "nearest on a tie");
                Assert.That(RvrFightTactics.PickAssistIndex(new (int, float)[0]), Is.EqualTo(-1), "nothing to assist");
            });
        }

        [Test]
        public void DoorsAndGuardsOnlyWhenNoEnemyCharacterIsNear()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.ChooseAssistPool(true, true, true), Is.EqualTo(RvrFightTactics.AssistPool.EnemyCharacters),
                    "an enemy player or bot the attackers are on comes first");
                Assert.That(RvrFightTactics.ChooseAssistPool(false, true, false), Is.EqualTo(RvrFightTactics.AssistPool.Others),
                    "no enemy near: the door is fine");
                Assert.That(RvrFightTactics.ChooseAssistPool(false, true, true), Is.EqualTo(RvrFightTactics.AssistPool.None),
                    "an enemy near and the attackers on the door: no assist");
                Assert.That(RvrFightTactics.ChooseAssistPool(false, false, false), Is.EqualTo(RvrFightTactics.AssistPool.None),
                    "the attackers fight nothing");
            });
        }

        [Test]
        public void ShamansAndBardsAlsoKeepAwayFromMeleeInRvr()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.KeepsDistance(true, eCharacterClass.Cleric), Is.True, "the epic boss classes");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Shaman), Is.True, "a Shaman");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Bard), Is.True, "a Bard, grouped or not");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Friar), Is.False, "a Friar keeps its rules");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Warden), Is.False, "a Warden keeps its rules");
            });
        }

        [Test]
        public void OnlyAnEnemyFightingInMeleeStartsAnEscape()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.FightsInMelee(true, false, false), Is.True, "attacking with a melee weapon");
                Assert.That(RvrFightTactics.FightsInMelee(false, false, false), Is.False, "attack off: a caster standing near");
                Assert.That(RvrFightTactics.FightsInMelee(true, true, false), Is.False, "casting");
                Assert.That(RvrFightTactics.FightsInMelee(true, false, true), Is.False, "an archer");
            });
        }

        [Test]
        public void QuickcastOnlyForAControlSpellAnInterruptionWouldStop()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, false, true, true), Is.True, "interrupted, ready, power");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(false, true, false, true, true), Is.False, "instant: no need");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, false, false, true, true), Is.False, "not interrupted");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, true, true, true), Is.False, "uninterruptible anyway");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, false, false, true), Is.False, "Quickcast waiting or missing");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, false, true, false), Is.False, "not the power for twice");
            });
        }

        [Test]
        public void AnEnemyWithinItsMeleeReachPlusTheMarginIsOnTheBot()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.IsMeleeContact(350, 200), Is.True, "reach 200 + margin 150");
                Assert.That(RvrFightTactics.IsMeleeContact(351, 200), Is.False, "just beyond");
            });
        }

        [Test]
        public void AHealerHealsBeforeOrDuringAnEscapeOnlyForAnEmergency()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.HealsDuringEscape(39), Is.True, "below 40%");
                Assert.That(RvrFightTactics.HealsDuringEscape(40), Is.False, "40% and above: escape first");
            });
        }

        [Test]
        public void TheThirdEscapeInTheWindowStartsAHold()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.StartsEscapeHold(2), Is.False, "two escapes so far: one more");
                Assert.That(RvrFightTactics.StartsEscapeHold(3), Is.True, "three escapes so far: fight back instead");
            });
        }

        [Test]
        public void OnlyABotWithAGroupMateEscapes()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.EscapesFromMelee(0), Is.False, "no group: fights");
                Assert.That(RvrFightTactics.EscapesFromMelee(1), Is.False, "alone in its group: fights");
                Assert.That(RvrFightTactics.EscapesFromMelee(2), Is.True, "a group-mate: escapes");
            });
        }

        [Test]
        public void TheEscapeGoesStraightAwayFromTheEnemy()
        {
            Vector2 away = RvrFightTactics.AwayPoint(new Vector2(0, 0), new Vector2(-100, 0));
            Assert.Multiple(() =>
            {
                Assert.That(away.X, Is.EqualTo(RvrFightMode.EscapeAwayDistance).Within(0.01), "500 straight away from the enemy");
                Assert.That(away.Y, Is.EqualTo(0).Within(0.01));
                Assert.That(RvrFightTactics.AwayPoint(new Vector2(5, 5), new Vector2(5, 5)).X, Is.EqualTo(5 + RvrFightMode.EscapeAwayDistance).Within(0.01),
                    "enemy on the same spot: a fixed direction, never NaN");
            });
        }

        [Test]
        public void TheEscapeTurnsAndStretchesAtRandomWithinItsLimits()
        {
            Vector2 turned = RvrFightTactics.TurnedAwayPoint(new Vector2(0, 0), new Vector2(-100, 0), 60, 500);
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.EscapeTurn(0, 60), Is.EqualTo(-60).Within(1e-9), "lowest roll: full turn one way");
                Assert.That(RvrFightTactics.EscapeTurn(0.5, 60), Is.EqualTo(0).Within(1e-9), "middle roll: straight");
                Assert.That(RvrFightTactics.EscapeTurn(1, 60), Is.EqualTo(60).Within(1e-9), "highest roll: full turn the other way");
                Assert.That(RvrFightTactics.EscapeTurn(7, 60), Is.EqualTo(60).Within(1e-9), "a roll out of range is clamped");
                Assert.That(RvrFightTactics.EscapeDistance(0, 400, 600), Is.EqualTo(400).Within(0.01));
                Assert.That(RvrFightTactics.EscapeDistance(1, 400, 600), Is.EqualTo(600).Within(0.01));
                Assert.That(turned.X, Is.EqualTo(250).Within(0.01), "60 degrees off straight away");
                Assert.That(turned.Y, Is.EqualTo(433.01).Within(0.01));
                Assert.That(RvrFightTactics.TurnedAwayPoint(new Vector2(0, 0), new Vector2(-100, 0), 0, RvrFightMode.EscapeAwayDistance),
                    Is.EqualTo(RvrFightTactics.AwayPoint(new Vector2(0, 0), new Vector2(-100, 0))), "no turn: the straight spot");
            });
        }

        [Test]
        public void TheEscapeNeverGoesTowardsTheAttacker()
        {
            // The attacker comes from the west: every escape spot lies in the eastern half, within 90 degrees of straight away.
            Vector2 bot = new(0, 0), enemy = new(-100, 0);
            Assert.Multiple(() =>
            {
                foreach (double roll in new[] { 0d, 0.1, 0.25, 0.5, 0.75, 0.9, 1d })
                {
                    double turn = RvrFightTactics.EscapeTurn(roll, RvrFightMode.EscapeAwayMaxTurnDegrees);
                    Vector2 spot = RvrFightTactics.TurnedAwayPoint(bot, enemy, turn, RvrFightMode.EscapeAwayMaxDistance);
                    Assert.That(System.Math.Abs(turn), Is.LessThanOrEqualTo(90 + 1e-9), $"roll {roll}: within 90 degrees");
                    Assert.That(spot.X, Is.GreaterThanOrEqualTo(-0.01), $"roll {roll}: never towards the attacker");
                    Assert.That(Vector2.Distance(spot, enemy), Is.GreaterThanOrEqualTo(Vector2.Distance(bot, enemy) - 0.01),
                        $"roll {roll}: never closer to the attacker");
                }
            });
        }

        [Test]
        public void AMeleeAttackerFlanksOnlyAnEnemyBusyElsewhere()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.NeedsFlank(true, false, true, 0, true, true), Is.True, "in front, enemy busy: go round");
                Assert.That(RvrFightTactics.NeedsFlank(true, false, true, 180, true, true), Is.False, "already behind");
                Assert.That(RvrFightTactics.NeedsFlank(true, false, true, 100, true, true), Is.True, "beside with a back style: go behind");
                Assert.That(RvrFightTactics.NeedsFlank(true, false, true, 100, false, true), Is.False, "beside with only side styles");
                Assert.That(RvrFightTactics.NeedsFlank(true, false, true, 0, false, false), Is.False, "no positional style");
                Assert.That(RvrFightTactics.NeedsFlank(false, false, true, 0, true, true), Is.False, "the enemy fights this bot");
                Assert.That(RvrFightTactics.NeedsFlank(true, true, true, 0, true, true), Is.False, "the enemy is moving");
                Assert.That(RvrFightTactics.NeedsFlank(true, false, false, 0, true, true), Is.False, "not in melee yet");
            });
        }

        [Test]
        public void BotsAndCompanionsFlankMonstersEverywhereButEnemyCharactersOnlyByTheRvrRules()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.FlankMode(true, true, true, false), Is.EqualTo("rvr"), "enemy character in RvR");
                Assert.That(RvrFightTactics.FlankMode(false, true, true, false), Is.Null, "enemy character outside the RvR rules");
                Assert.That(RvrFightTactics.FlankMode(false, true, false, true), Is.EqualTo("pve"), "monster in PvE, epic bosses included");
                Assert.That(RvrFightTactics.FlankMode(true, true, false, true), Is.EqualTo("pve"), "monster in the frontier");
                Assert.That(RvrFightTactics.FlankMode(false, false, false, true), Is.Null, "neither autonomous nor a companion");
                Assert.That(RvrFightTactics.FlankMode(true, true, false, false), Is.Null, "a pet or a door");
            });
        }

        [Test]
        public void TheFlankPassesByTheNearSideBeforeTheBack()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.FlankHeadingOffset(true, 20), Is.EqualTo(1024), "front right: the right side first");
                Assert.That(RvrFightTactics.FlankHeadingOffset(true, 340), Is.EqualTo(3072), "front left: the left side first");
                Assert.That(RvrFightTactics.FlankHeadingOffset(true, 100), Is.EqualTo(2048), "beside: then the back");
                Assert.That(RvrFightTactics.FlankHeadingOffset(false, 20), Is.EqualTo(1024), "side styles only: the near side");
                Assert.That(RvrFightTactics.InBackArc(180) && !RvrFightTactics.InBackArc(150), Is.True, "the back arc of CanUseStyle");
                Assert.That(RvrFightTactics.InSideArc(45) && RvrFightTactics.InSideArc(315) && !RvrFightTactics.InSideArc(30), Is.True,
                    "the side arc of CanUseStyle");
            });
        }

        [Test]
        public void AtTheStartOfAnIncTheGroupOpensAcrossTheEnemysLine()
        {
            // The enemy comes from the south (y = -1000) towards the group's middle at the origin.
            Vector2 enemy = new(0, -1000), middle = new(0, 0), me = new(10, 0);
            Vector2 right = RvrFightTactics.IncSpreadPoint(me, middle, enemy, RvrFightTactics.IncSpreadSide(0), 300);
            Vector2 left = RvrFightTactics.IncSpreadPoint(me, middle, enemy, RvrFightTactics.IncSpreadSide(1), 300);
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.IncSpreadSide(0), Is.EqualTo(1));
                Assert.That(RvrFightTactics.IncSpreadSide(1), Is.EqualTo(-1), "neighbours in the group go to opposite sides");
                Assert.That(right.Y, Is.EqualTo(0).Within(0.01), "across the line: no step towards or away from the enemy");
                Assert.That(left.Y, Is.EqualTo(0).Within(0.01));
                Assert.That(System.Math.Abs(right.X - left.X), Is.EqualTo(600).Within(0.01), "the two sides open 300 each way");
                Assert.That(Vector2.Distance(right, me), Is.EqualTo(300).Within(0.01));
            });
        }

        [Test]
        public void TheGroupOpensOnlyWhileTheEnemyIsOutOfControlRange()
        {
            int range = RvrFightMode.IncSpreadDefaultCastRange;
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.SpreadsBeforeCastRange(4000, range), Is.True, "seen from far: open up first");
                Assert.That(RvrFightTactics.SpreadsBeforeCastRange(range + RvrFightMode.IncSpreadRangeMargin + 1, range), Is.True);
                Assert.That(RvrFightTactics.SpreadsBeforeCastRange(range + RvrFightMode.IncSpreadRangeMargin, range), Is.False,
                    "at the edge of the margin: cast first");
                Assert.That(RvrFightTactics.SpreadsBeforeCastRange(1200, range), Is.False, "already in range: no step, mezz and root first");
                Assert.That(RvrFightMode.IncSpreadEnemyReach, Is.EqualTo(5000), "the bots' frontier enemy search radius");
            });
        }

        [Test]
        public void APositionalStyleIsLoggedByItsOpeningPosition()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.PositionName((int)DOL.GS.Styles.Style.eOpeningPosition.Back), Is.EqualTo("back"));
                Assert.That(RvrFightTactics.PositionName((int)DOL.GS.Styles.Style.eOpeningPosition.Side), Is.EqualTo("side"));
                Assert.That(RvrFightTactics.PositionName((int)DOL.GS.Styles.Style.eOpeningPosition.Front), Is.EqualTo("front"));
                Assert.That(RvrFightTactics.PositionName(-1), Is.EqualTo("other"));
            });
        }

        [Test]
        public void AnEscapingBotSprintsOnlyWithEnduranceToSpare()
        {
            Assert.Multiple(() =>
            {
                int enough = RvrFightMode.EscapeSprintAboveEndurancePercent + 1;
                Assert.That(RvrFightTactics.SprintsOnEscape(enough, 0), Is.True, "lowest roll sprints");
                Assert.That(RvrFightTactics.SprintsOnEscape(enough, 0.64), Is.True, "below 65%");
                Assert.That(RvrFightTactics.SprintsOnEscape(enough, 0.65), Is.False, "at 65% and above: no sprint");
                Assert.That(RvrFightTactics.SprintsOnEscape(enough, 0.99), Is.False);
                Assert.That(RvrFightTactics.SprintsOnEscape(RvrFightMode.EscapeSprintAboveEndurancePercent, 0), Is.False,
                    "too little endurance: never");
            });
        }
    }
}
