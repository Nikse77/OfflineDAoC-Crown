using System.Globalization;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-11: hidden floating combat-text lines for the client (custom skin window). The client hides every
    /// line starting with "@@DMG ". A D line is damage the player himself dealt (never his pets or controlled NPCs),
    /// a T line damage a player took, an H line health a player really gained and a G line health a player really gave
    /// to someone else. Doors, keep components, moving objects and siege engines are left out, and regeneration is not
    /// a heal. Display only: nothing here changes damage, healing, aggro or XP.
    /// </summary>
    public static class CombatTextLines
    {
        /// <summary>On: the server sends the hidden @@DMG lines. Off: none. Read at start-up.</summary>
        [ServerProperty("client", "combat_text_lines_enabled",
            "Hidden floating combat-text lines for the client (@@DMG D/T/H/G). False: none.", true)]
        public static bool ENABLED;

        public const string Prefix = "@@DMG ";

        /// <summary>The exact line the client reads, in invariant culture; a critical hit adds " c". Pure.</summary>
        public static string Format(char kind, int amount, bool critical)
        {
            string number = amount.ToString(CultureInfo.InvariantCulture);
            return critical ? $"{Prefix}{kind} {number} c" : $"{Prefix}{kind} {number}";
        }

        /// <summary>Damage the player dealt himself. Pure.</summary>
        public static bool SendsDealtDamage(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, int amount) =>
            enabled && sourceIsPlayer && !sourceIsTarget && amount > 0;

        /// <summary>Damage a player took, from any source. Pure.</summary>
        public static bool SendsTakenDamage(bool enabled, bool targetIsPlayer, int amount) =>
            enabled && targetIsPlayer && amount > 0;

        /// <summary>Health a player really gained, regeneration excluded. Pure.</summary>
        public static bool SendsReceivedHeal(bool enabled, bool targetIsPlayer, bool regenerated, int healthChanged) =>
            enabled && targetIsPlayer && !regenerated && healthChanged > 0;

        /// <summary>Health a player really gave to another living, regeneration excluded; a pet is not the giver. Pure.</summary>
        public static bool SendsGivenHeal(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, bool regenerated, int healthChanged) =>
            enabled && sourceIsPlayer && !sourceIsTarget && !regenerated && healthChanged > 0;

        /// <summary>Called from GameLiving.TakeDamage with the original source, before pets are credited to their owner.</summary>
        public static void OnDamage(GameLiving target, GameObject source, int damageAmount, int criticalAmount)
        {
            if (target == null || IsExcluded(target) || IsExcluded(source))
                return;

            int amount = damageAmount + criticalAmount;
            bool critical = criticalAmount > 0;

            if (source is GamePlayer attacker && SendsDealtDamage(ENABLED, true, ReferenceEquals(attacker, target), amount))
                Send(attacker, Format('D', amount, critical));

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

        /// <summary>Doors, keep components, moving objects and siege engines: none of their damage or health is shown.</summary>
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
