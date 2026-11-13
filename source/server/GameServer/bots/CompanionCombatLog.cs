using System;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-13: "non voglio vedere nessun log riguardante i companion". The combat messages of a controlled NPC (a pet) go to its
    /// owner: what it hits, what hits it, its damage adds and shields. A companion is a GameBot with that same kind of brain, so its
    /// blows and its wounds came to the owner's combat log, some of them (the critical hit, a proc's damage over time) worded as
    /// the owner's own. Those messages are no longer forwarded for a companion or for the pet of a companion; real pets keep them.
    /// </summary>
    public static class CompanionCombatLog
    {
        /// <summary>True when <paramref name="living"/> is a companion, or a pet (of a pet...) that belongs to one.</summary>
        public static bool IsCompanionOrItsPet(GameLiving living) =>
            Contains(living, current => current is GameBot,
                current => current is GameNPC { Brain: AI.Brain.IControlledBrain brain } ? brain.GetLivingOwner() : null);

        /// <summary>Pure walk up the chain of owners: true when the start or one of its owners satisfies the test (at most sixteen steps).</summary>
        public static bool Contains<T>(T start, Func<T, bool> isCompanion, Func<T, T> ownerOf) where T : class
        {
            T current = start;
            for (int depth = 0; depth < 16 && current != null; depth++)
            {
                if (isCompanion(current))
                    return true;
                current = ownerOf(current);
            }
            return false;
        }
    }
}
