using System.Globalization;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-11: hidden floating combat-text lines for the client (custom skin window). The client hides every
    /// line starting with "@@DMG ". A D line is damage the player himself dealt, a P line damage a pet the player himself
    /// owns dealt (a pet of a companion bot is not his own), a T line damage a player took, an H line health a player
    /// really gained, a G line health a player really gave to someone else, an O line a negated attack the player himself
    /// made (never his pets) and an I line a negated attack on the player. Doors, keep components, moving objects and
    /// siege engines are left out, and regeneration is not a heal. Display only: nothing here changes damage, healing,
    /// aggro or XP.
    /// </summary>
    public static class CombatTextLines
    {
        /// <summary>On: the server sends the hidden @@DMG lines. Off: none. Read at start-up.</summary>
        [ServerProperty("client", "combat_text_lines_enabled",
            "Hidden floating combat-text lines for the client (@@DMG D/P/T/H/G/O/I). False: none.", true)]
        public static bool ENABLED;

        public const string Prefix = "@@DMG ";

        /// <summary>The exact line the client reads, in invariant culture; a critical hit adds " c". Pure.</summary>
        public static string Format(char kind, int amount, bool critical)
        {
            string number = amount.ToString(CultureInfo.InvariantCulture);
            return critical ? $"{Prefix}{kind} {number} c" : $"{Prefix}{kind} {number}";
        }

        /// <summary>The exact word line for a negated attack. Pure.</summary>
        public static string Format(char kind, string word) => $"{Prefix}{kind} {word}";

        /// <summary>Damage the player dealt himself. Pure.</summary>
        public static bool SendsDealtDamage(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, int amount) =>
            enabled && sourceIsPlayer && !sourceIsTarget && amount > 0;

        /// <summary>Damage a player's pet dealt, credited to the player. Pure.</summary>
        public static bool SendsPetDealtDamage(bool enabled, bool hasPlayerOwner, bool ownerIsTarget, int amount) =>
            enabled && hasPlayerOwner && !ownerIsTarget && amount > 0;

        /// <summary>Damage a player took, from any source. Pure.</summary>
        public static bool SendsTakenDamage(bool enabled, bool targetIsPlayer, int amount) =>
            enabled && targetIsPlayer && amount > 0;

        /// <summary>Health a player really gained, regeneration excluded. Pure.</summary>
        public static bool SendsReceivedHeal(bool enabled, bool targetIsPlayer, bool regenerated, int healthChanged) =>
            enabled && targetIsPlayer && !regenerated && healthChanged > 0;

        /// <summary>Health a player really gave to another living, regeneration excluded; a pet is not the giver. Pure.</summary>
        public static bool SendsGivenHeal(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, bool regenerated, int healthChanged) =>
            enabled && sourceIsPlayer && !sourceIsTarget && !regenerated && healthChanged > 0;

        /// <summary>
        /// Owner 2026-12-11: the word the client reads for a negated attack result, or null for a hit, a hit style or a
        /// result that is not a negation. The words are the owner's exact spellings. Pure.
        /// </summary>
        public static string NegatedWord(eAttackResult result, bool spellResisted) => result switch
        {
            eAttackResult.Missed => spellResisted ? "Resist" : "Miss",
            eAttackResult.Evaded => "Evade",
            eAttackResult.Blocked => "Block",
            eAttackResult.Parried => "Parry",
            eAttackResult.Fumbled => "Fumble",
            eAttackResult.Bodyguarded => "Guard",
            eAttackResult.Phaseshift => "Phase",
            eAttackResult.Grappled => "Grapple",
            _ => null,
        };

        /// <summary>A player attacked and the attack was negated; never a pet or controlled NPC. Pure.</summary>
        public static bool SendsOutgoingNegated(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, string word) =>
            enabled && sourceIsPlayer && !sourceIsTarget && !string.IsNullOrEmpty(word);

        /// <summary>A player was the target of a negated attack, from any source. Pure.</summary>
        public static bool SendsIncomingNegated(bool enabled, bool targetIsPlayer, string word) =>
            enabled && targetIsPlayer && !string.IsNullOrEmpty(word);

        /// <summary>Called from GameLiving.TakeDamage with the original source, before pets are credited to their owner.</summary>
        public static void OnDamage(GameLiving target, GameObject source, int damageAmount, int criticalAmount)
        {
            if (target == null || IsExcluded(target) || IsExcluded(source))
                return;

            int amount = damageAmount + criticalAmount;
            bool critical = criticalAmount > 0;

            if (source is GamePlayer attacker)
            {
                if (SendsDealtDamage(ENABLED, true, ReferenceEquals(attacker, target), amount))
                    Send(attacker, Format('D', amount, critical));
            }
            else if (PlayerOwnerOfPet(source) is GamePlayer petOwner &&
                     SendsPetDealtDamage(ENABLED, true, ReferenceEquals(petOwner, target), amount))
            {
                Send(petOwner, Format('P', amount, critical));
            }

            if (target is GamePlayer victim && SendsTakenDamage(ENABLED, true, amount))
                Send(victim, Format('T', amount, critical));
        }

        /// <summary>Called from GameLiving.ChangeHealth with the health really gained.</summary>
        public static void OnHealthChanged(GameLiving target, GameObject changeSource, eHealthChangeType healthChangeType, int healthChanged)
        {
            if (target == null || IsExcluded(target))
                return;

            bool regenerated = healthChangeType == eHealthChangeType.Regenerate;

            if (target is GamePlayer healed && SendsReceivedHeal(ENABLED, true, regenerated, healthChanged))
                Send(healed, Format('H', healthChanged, false));

            if (changeSource is GamePlayer healer && SendsGivenHeal(ENABLED, true, ReferenceEquals(healer, target), regenerated, healthChanged))
                Send(healer, Format('G', healthChanged, false));
        }

        /// <summary>
        /// Owner 2026-12-11: called from the weapon, spell and special attack dispatch sites with the original source.
        /// One O line to a player attacker (never his pets or controlled NPCs) and one I line to a player target.
        /// </summary>
        public static void OnNegated(GameLiving target, GameObject source, eAttackResult result, bool spellResisted)
        {
            if (target == null || IsExcluded(target) || IsExcluded(source))
                return;

            string word = NegatedWord(result, spellResisted);
            if (word == null)
                return;

            if (source is GamePlayer attacker && SendsOutgoingNegated(ENABLED, true, ReferenceEquals(attacker, target), word))
                Send(attacker, Format('O', word));

            if (target is GamePlayer victim && SendsIncomingNegated(ENABLED, true, word))
                Send(victim, Format('I', word));
        }

        /// <summary>
        /// The player who owns this source as a pet, or null for a player, a companion bot, a pet of a companion, or an
        /// NPC pet. Walks the raw owner chain (IControlledBrain.Owner): a player's pet and a pet of a player's pet
        /// (Bonedancer minion) both answer; a companion bot's pet, or a sub-pet of a companion bot's commander, hits the
        /// GameBot and returns null. GetLivingOwner() is not used: it resolves a temporary companion's pets to its player.
        /// </summary>
        public static GamePlayer PlayerOwnerOfPet(GameObject source)
        {
            if (source is null or GamePlayer or GameBot || source is not GameNPC { Brain: IControlledBrain brain })
                return null;
            GameLiving owner = brain.Owner;
            for (int depth = 0; depth < 16 && owner != null; depth++)
            {
                if (owner is GamePlayer player)
                    return player;
                if (owner is GameBot)
                    return null;
                owner = owner is GameNPC { Brain: IControlledBrain next } ? next.Owner : null;
            }
            return null;
        }

        /// <summary>Doors, keep components, moving objects and siege engines: none of their damage, health or attacks is shown.</summary>
        private static bool IsExcluded(GameObject living) =>
            living is GameDoorBase or GameKeepComponent or GameMovingObject;

        private static void Send(GamePlayer player, string line)
        {
            if (player?.Client == null)
                return;
            player.Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
