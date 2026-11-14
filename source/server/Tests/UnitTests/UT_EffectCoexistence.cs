using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_EffectCoexistence
{
    // Owner 2026-11-14: the Strong Elixir of Invigoration of a charge vanished when the Bard sang a regeneration song.
    [Test]
    public void PotionsAndItemChargesCoexistWithTheCastersOwnBuffsAndNothingElseDoes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EffectListComponent.CoexistsWithOwnBuffs(GlobalSpellsLines.Potions_Effects), Is.True);
            Assert.That(EffectListComponent.CoexistsWithOwnBuffs(GlobalSpellsLines.Item_Effects), Is.True, "a charge, like a potion");
            Assert.That(EffectListComponent.CoexistsWithOwnBuffs("Minstrel Songs"), Is.False);
            Assert.That(EffectListComponent.CoexistsWithOwnBuffs(null), Is.False);
        });
    }
}
