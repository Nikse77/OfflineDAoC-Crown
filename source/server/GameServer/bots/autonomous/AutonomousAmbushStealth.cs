using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Spells;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-25: a stealth class on its own (the ambusher) is in stealth the whole time it is inside any of the six ambush
/// rectangles (<see cref="AutonomousRvrAmbushAreas"/>), also in one it only crosses on its way to the rectangle it was given. Outside the
/// rectangles it plays as before: stealth only on the approach to an enemy (BotRvrAmbush). A fight takes it out of stealth, as always;
/// once the fight is over and it is still inside a rectangle it hides again as soon as the rules of Stealth allow it (nothing in its way,
/// no enemy inside the circle where hiding is impossible, <see cref="CompanionStealth.MayHide"/>). The pet rule covers a solo stealth class
/// on an RvR or battleground task.
/// Owner 2026-11-25: while it is hidden it keeps no pet (the Hunter's pet does not stealth and would give the ambush away); the pet is
/// summoned again when the attack breaks the stealth.
/// Owner 2026-11-26: with a bow the pet returns after the first arrow has left the bow, never during the first draw; an enemy on the
/// Hunter in melee gets the pet at once, even if the Hunter is still hidden. A bow that cannot release a shot for a few seconds gets the
/// pet too, so a target out of range or a stuck draw cannot leave the Hunter petless.
/// </summary>
public static class AutonomousAmbushStealth
{
    /// <summary>A stalled bow (out of range, no line of sight, a target that keeps away) gives the pet after this long.</summary>
    private const int FirstArrowFallbackMilliseconds = 6_000;

    /// <summary>True for an autonomous bot with no group, of a stealth class that goes alone, on an RvR or battleground task.</summary>
    public static bool IsAmbusher(GameBot bot)
    {
        if (bot is not { IsAutonomousWorldBot: true, IsAlive: true } || bot.Group != null ||
            bot.CharacterClass == null ||
            !AutonomousRvrFormation.IsAmbusher(false, (eCharacterClass)bot.CharacterClass.ID))
            return false;

        eAutonomousObjectiveKind kind = AutonomousObjectiveAssignments.KindFor(bot);
        return kind is eAutonomousObjectiveKind.RvR or eAutonomousObjectiveKind.Battleground;
    }

    /// <summary>
    /// True for an ambusher alive, on foot, standing in a rectangle. Not while it rides a stable-master horse (going into stealth gets a
    /// bot off its horse, which would leave the ride half done).
    /// </summary>
    public static bool IsAmbusherInside(GameBot bot) =>
        bot is { IsOnStableMasterRoute: false, IsOnHorse: false } && IsAmbusher(bot) &&
        AutonomousRvrAmbushAreas.IsInside(bot.CurrentRegionID, bot.X, bot.Y);

    /// <summary>The bot is hidden and must stay so: the idle rule that takes a bot out of stealth leaves it alone.</summary>
    public static bool Holds(GameBot bot) => bot != null && bot.IsStealthed && IsAmbusherInside(bot);

    /// <summary>An ambusher does not summon its pet while it is hidden; the pet would be visible beside it. Pure.</summary>
    public static bool MaySummonPet(bool ambusher, bool stealthed) => !ambusher || !stealthed;

    /// <summary>
    /// Owner 2026-11-26: the pet sequence of a solo Hunter ambusher. Hidden: no pet. Opening with the bow: the pet waits for the first
    /// released arrow, unless the bow has been unable to release one for long enough (waitingTimedOut). Melee pressure: the pet comes at
    /// once, even while hidden. Pure.
    /// </summary>
    public static bool MaySummonPetAfterAmbush(
        bool ambusher,
        bool petMissing,
        bool stealthed,
        bool meleePressure,
        bool fightsAtRange,
        bool firstShotReleased,
        bool waitingTimedOut) =>
        ambusher && petMissing &&
        (meleePressure || !stealthed) &&
        (meleePressure || !fightsAtRange || firstShotReleased || waitingTimedOut);

    /// <summary>A new ranged WeaponAction is created when the arrow is released. Pure.</summary>
    public static bool RangedShotReleased(bool actionChanged, eActiveWeaponSlot actionSlot) =>
        actionChanged && actionSlot == eActiveWeaponSlot.Distance;

    private sealed class PetSequence
    {
        public bool Armed;
        public WeaponAction Baseline;
        public long WaitingSince;
        public long BlockCheckTick = -1;
        public bool Blocked;
    }

    private static readonly ConditionalWeakTable<GameBot, PetSequence> PetSequences = new();

    /// <summary>Starts a hidden phase: every released arrow of the coming fight is compared with this action.</summary>
    public static void NoteAmbushStarted(GameBot bot, WeaponAction actionAtHide)
    {
        if (bot?.CharacterClass?.ID != (int)eCharacterClass.Hunter)
            return;

        PetSequence sequence = PetSequences.GetOrCreateValue(bot);
        sequence.Armed = true;
        sequence.Baseline = actionAtHide;
        sequence.WaitingSince = 0;
        sequence.BlockCheckTick = -1;
    }

    public static void ForgetPetSequence(GameBot bot)
    {
        if (bot != null && PetSequences.TryGetValue(bot, out PetSequence sequence))
        {
            sequence.Armed = false;
            sequence.Baseline = null;
            sequence.WaitingSince = 0;
            sequence.BlockCheckTick = -1;
        }
    }

    /// <summary>True when the bow has released an action after the baseline (the first arrow of the fight).</summary>
    public static bool FirstShotReleased(WeaponAction baseline, WeaponAction current) =>
        current != null && RangedShotReleased(!ReferenceEquals(current, baseline), current.ActiveWeaponSlot);

    /// <summary>
    /// Owner 2026-11-26: the forced stealth release puts the Hunter's own summon ranks on their two-minute recast. Clear only those
    /// ranks on this bot while the ambusher hides, so the pet can return after the first arrow. Other classes and real players are not
    /// touched.
    /// </summary>
    public static void ClearHunterSummonCooldowns(GameBot bot)
    {
        if (bot?.Spells == null)
            return;

        for (int i = 0; i < bot.Spells.Count; i++)
        {
            Spell spell = bot.Spells[i];
            if (spell?.SpellType == eSpellType.SummonHunterPet)
                bot.DisableSkill(spell, 0);
        }
    }

    /// <summary>
    /// True when this Hunter ambusher may summon its missing pet now: after the first released arrow, at once under melee pressure, or
    /// after the bow has been unable to release a shot for the fallback window. The ordinary upkeep and the spell selector use
    /// <see cref="BlocksSummon"/> to wait for the sequence.
    /// </summary>
    public static bool MaySummonPetNow(GameBot bot, GameLiving directAttacker)
    {
        if (bot == null || bot.CharacterClass == null || bot.CharacterClass.ID != (int)eCharacterClass.Hunter)
            return false;
        if (bot.ControlledBrain?.Body is { IsAlive: true })
            return false; // a live pet stays with the ordinary upkeep; a dead one is replaced through this sequence
        if (!IsAmbusher(bot))
        {
            ForgetPetSequence(bot);
            return false;
        }

        bool fighting = directAttacker != null || bot.InCombat || bot.IsAttacking ||
            bot.Brain is BotBrain { HasAggro: true };
        if (!fighting && !bot.IsStealthed)
        {
            // No fight and not hidden: the next fight starts a fresh sequence.
            ForgetPetSequence(bot);
            return true;
        }

        PetSequence sequence = PetSequences.GetOrCreateValue(bot);
        if (!sequence.Armed)
        {
            sequence.Armed = true;
            sequence.Baseline = bot.attackComponent?.weaponAction;
            sequence.WaitingSince = 0;
            sequence.BlockCheckTick = -1;
        }

        bool fightsAtRange = FightsAtRange(bot);
        bool firstShot = FirstShotReleased(sequence.Baseline, bot.attackComponent?.weaponAction);

        if (!fightsAtRange || firstShot)
            sequence.WaitingSince = 0;
        else if (fighting && sequence.WaitingSince == 0)
            sequence.WaitingSince = GameLoop.GameLoopTime;

        bool waitingTimedOut = sequence.WaitingSince != 0 &&
            GameLoop.GameLoopTime - sequence.WaitingSince >= FirstArrowFallbackMilliseconds;

        bool meleePressure = directAttacker != null && bot.IsWithinRadius(directAttacker, bot.MeleeAttackRange + 200) ||
            bot.IsAttacking && bot.ActiveWeaponSlot is not eActiveWeaponSlot.Distance;

        return MaySummonPetAfterAmbush(true, true, bot.IsStealthed, meleePressure,
            fightsAtRange, firstShot, waitingTimedOut);
    }

    /// <summary>The ordinary summon paths wait until the first arrow (or the melee/fallback answer) instead of anticipating the pet.</summary>
    public static bool BlocksSummon(GameBot bot)
    {
        if (bot == null || bot.CharacterClass == null || bot.CharacterClass.ID != (int)eCharacterClass.Hunter ||
            bot.ControlledBrain?.Body is { IsAlive: true } || !IsAmbusher(bot))
            return false;

        PetSequence sequence = PetSequences.GetOrCreateValue(bot);
        long now = GameLoop.GameLoopTime;
        if (sequence.BlockCheckTick == now)
            return sequence.Blocked;

        sequence.Blocked = !MaySummonPetNow(bot, null);
        sequence.BlockCheckTick = now;
        return sequence.Blocked;
    }

    /// <summary>True for a dedicated archer with a usable bow and the endurance for a shot.</summary>
    private static bool FightsAtRange(GameBot bot)
    {
        if (bot.Inventory == null || bot.CharacterClass == null ||
            !BotRangedCombat.IsDedicatedArcher((eCharacterClass)bot.CharacterClass.ID))
            return false;

        DbInventoryItem bow = bot.Inventory.GetItem(eInventorySlot.DistanceWeapon);
        return BotRangedCombat.CanUse(bot, bow) &&
            bot.Endurance >= bot.rangeAttackComponent.ShotEnduranceCost;
    }

    /// <summary>Releases the pet of an ambusher that is hidden (or about to hide): the pet does not stealth with it.</summary>
    public static void ReleasePet(GameBot bot)
    {
        if (bot == null || !IsAmbusher(bot))
            return;

        // A new hidden phase starts here: the next released arrow is the first arrow of the fight.
        if (bot.CharacterClass?.ID == (int)eCharacterClass.Hunter)
        {
            NoteAmbushStarted(bot, bot.attackComponent?.weaponAction);
            ClearHunterSummonCooldowns(bot);
        }
        if (bot.ControlledBrain?.Body != null)
            bot.CommandNpcRelease();
    }

    /// <summary>Hides an ambusher that stands in a rectangle and is not hidden yet, and keeps its pet out of sight. Called on every think.</summary>
    public static void Maintain(GameBot bot)
    {
        if (bot == null || !IsAmbusher(bot))
            return;
        if (bot.IsStealthed)
        {
            ReleasePet(bot);
            return;
        }
        if (!IsAmbusherInside(bot))
            return;
        if (!CompanionStealth.CanStealth(bot) || !CompanionStealth.MayHide(bot))
            return;
        bot.Stealth(true);
    }
}
