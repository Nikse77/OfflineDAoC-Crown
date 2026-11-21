using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-21: a bot is equal to a player for the mez: another spell wakes it only when it resists it, not whatever the spell.</summary>
[TestFixture]
public class UT_BotMezBreak
{
    // spellResisted, isWildNpc, isMesmerize
    [TestCase(false, true, false, true, TestName = "any other spell wakes a wild NPC")]
    [TestCase(true, true, false, true, TestName = "a resisted spell wakes a wild NPC")]
    [TestCase(false, false, false, false, TestName = "a player or a bot is not woken by a spell it does not resist")]
    [TestCase(true, false, false, true, TestName = "a player or a bot is woken by a spell it resists")]
    [TestCase(true, true, true, false, TestName = "another mesmerize never breaks the mez")]
    [TestCase(false, true, true, false, TestName = "another mesmerize does not wake a wild NPC")]
    public void OnlyAWildNpcWakesForAnySpell(bool resisted, bool wildNpc, bool mesmerize, bool breaks) =>
        Assert.That(GameLiving.OtherSpellBreaksMez(resisted, wildNpc, mesmerize), Is.EqualTo(breaks));

    // isPlayer, isBot, isKeepGuard
    [TestCase(true, false, false, true, TestName = "the resist shortens a hard CC on a player")]
    [TestCase(false, true, false, true, TestName = "the resist shortens a hard CC on a bot (owner 2026-11-21)")]
    [TestCase(false, false, true, true, TestName = "the resist shortens a hard CC on a realm guard")]
    [TestCase(false, false, false, false, TestName = "a wild monster keeps the full duration")]
    public void TheResistShortensTheHardCcOnAPlayerAndOnABot(bool player, bool bot, bool guard, bool shortens) =>
        Assert.That(DOL.GS.Spells.ImmunityEffectSpellHandler.ResistShortensTheDuration(player, bot, guard), Is.EqualTo(shortens));
}
