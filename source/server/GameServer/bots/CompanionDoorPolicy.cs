using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-16: companion bots (/spawn and player-led bots, plus their pets) never use
    /// harmful magic on doors. They fight doors with weapons or siege engines instead. Autonomous
    /// world bots that are not led by a player keep their existing rules.
    /// </summary>
    public static class CompanionDoorPolicy
    {
        public static bool IsCompanion(bool temporaryHelper, bool autonomous, bool playerLed, bool hasOwner) =>
            temporaryHelper || playerLed || (!autonomous && hasOwner);

        public static bool IsCompanion(GameBot bot) =>
            bot != null && IsCompanion(bot.IsTemporaryGroupHelper, bot.IsAutonomousWorldBot, bot.IsPlayerLedGroup, bot.Owner != null);

        /// <summary>True for a companion or a pet owned by a companion, following the controlled brain owner chain.</summary>
        public static bool IsCompanionActor(GameLiving actor)
        {
            for (int depth = 0; depth < 8 && actor != null; depth++)
            {
                if (actor is GameBot bot)
                    return IsCompanion(bot);

                if (actor is GameNPC npc && npc.Brain is IControlledBrain brain)
                {
                    actor = brain.Owner;
                    continue;
                }

                return false;
            }

            return false;
        }

        public static bool NeverCastsHarmfulSpellAtDoor(bool casterIsCompanion, bool harmfulSpell, bool targetIsDoor) =>
            casterIsCompanion && harmfulSpell && targetIsDoor;

        /// <summary>True when this companion (or companion pet) must not cast this spell at this target.</summary>
        public static bool BlocksCast(GameLiving caster, Spell spell, GameObject target) =>
            NeverCastsHarmfulSpellAtDoor(IsCompanionActor(caster), spell?.IsHarmful == true, target is GameDoorBase);

        /// <summary>True when the actor is a companion targeting any door, whatever spell it might choose.</summary>
        public static bool NeverCastsMagicAtDoor(GameLiving caster, GameObject target) =>
            target is GameDoorBase && IsCompanionActor(caster);
    }
}
