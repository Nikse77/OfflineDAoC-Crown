using System.Linq;
using DOL.Database;
using DOL.GS.Styles;

namespace DOL.GS
{
    /// <summary>Shared companion/world-bot selection; native openings and costs remain authoritative.</summary>
    public static class BotMeleeStylePolicy
    {
        /// <summary>
        /// A style the normal selector may pick. Owner 2026-12-18 ("stili posizionali"): positional styles (back, side,
        /// front) are eligible too; StyleProcessor.CanUseStyle still checks the bot's real angle to the target at the
        /// swing, so a bot uses one only when it actually stands there. Stealth styles stay with BotStealthOpeners.
        /// </summary>
        public static bool IsEligible(Style style) => style != null && !style.StealthRequirement;

        public static bool Better(Style candidate, Style current) => current == null ||
            candidate.GrowthRate > current.GrowthRate ||
            candidate.GrowthRate == current.GrowthRate && candidate.Level > current.Level;

        public static DbInventoryItem Weapon(GameBot bot, Style style) =>
            style?.WeaponTypeRequirement == (int)eObjectType.Shield && bot.ActiveWeaponSlot == eActiveWeaponSlot.Standard
                ? bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon) : bot.ActiveWeapon;

        public static bool Usable(GameBot bot, Style style, AttackData lastAttack) =>
            IsEligible(style) && style.Level <= bot.Level &&
            MatchesWeapon(style, bot.ActiveWeapon, bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon), bot.ActiveWeaponSlot) &&
            StyleProcessor.CheckEnduranceCost(bot, Weapon(bot, style), style) &&
            bot.CheckStyleStun(style) &&
            StyleProcessor.CanUseStyle(lastAttack, bot, style, Weapon(bot, style));

        /// <summary>A style whose proc is a stun (owner 2026-11-25: a melee stun on a pet that attacks a healer is allowed).</summary>
        public static bool IsStunStyle(Style style) =>
            style?.Procs.Any(proc => IsStunSpell(proc.Spell)) == true;

        private static bool IsStunSpell(Spell spell) =>
            spell?.SpellType is eSpellType.StyleStun or eSpellType.Stun;

        /// <summary>A stun that already landed grants an immunity (StyleStun returns five times its duration); retrying is pointless.</summary>
        public static bool StunImmune(GameLiving target) =>
            target?.effectListComponent?.ContainsEffectForEffectType(eEffect.StunImmunity) == true ||
            target?.effectListComponent?.ContainsEffectForEffectType(eEffect.NPCStunImmunity) == true;

        /// <summary>
        /// The best stun style this bot can use now on this target, or null. A positional stun counts only where the bot stands
        /// (CanUseStyle); stealth openings are left to BotStealthOpeners; a target already stunned or under stun immunity is not
        /// worth another hit.
        /// </summary>
        public static Style SelectStun(GameBot bot, AttackData lastAttack, GameLiving target)
        {
            if (bot?.Styles == null || target == null || AutonomousPetTargeting.IsControlled(target) || StunImmune(target))
                return null;
            Style best = null;
            foreach (Style style in bot.Styles)
            {
                if (!IsStunStyle(style) || !UsableFor(bot, style, lastAttack, target)) continue;
                if (Better(style, best)) best = style;
            }
            return best;
        }

        public static bool HasUsableStunStyle(GameBot bot, GameLiving target) =>
            SelectStun(bot, bot?.attackComponent?.attackAction?.LastAttackData, target) != null;

        public static bool UsableFor(GameBot bot, Style style, AttackData lastAttack, GameLiving target) =>
            target != null && IsEligible(style) && style.Level <= bot.Level &&
            MatchesWeapon(style, bot.ActiveWeapon, bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon), bot.ActiveWeaponSlot) &&
            StyleProcessor.CheckEnduranceCost(bot, Weapon(bot, style), style) &&
            !HasStunEffect(style, target) &&
            StyleProcessor.CanUseStyle(lastAttack, bot, style, Weapon(bot, style));

        private static bool HasStunEffect(Style style, GameLiving target) =>
            style.Procs.Any(proc => IsStunSpell(proc.Spell) && target.HasEffect(proc.Spell));

        public static bool MatchesWeapon(Style style, DbInventoryItem primary, DbInventoryItem left, eActiveWeaponSlot slot)
        {
            if (style == null || primary == null || slot == eActiveWeaponSlot.Distance) return false;
            if (style.WeaponTypeRequirement == Style.SpecialWeaponType.DualWield)
            {
                if (slot != eActiveWeaponSlot.Standard || left == null ||
                    primary.Item_Type is not Slot.RIGHTHAND and not Slot.LEFTHAND ||
                    left.Object_Type == (int)eObjectType.Shield) return false;
                if (style.Spec == Specs.HandToHand)
                    return primary.Object_Type == (int)eObjectType.HandToHand && left.Object_Type == (int)eObjectType.HandToHand;
                if (style.Spec == Specs.Left_Axe) return left.Object_Type is (int)eObjectType.LeftAxe or (int)eObjectType.Axe;
                return GlobalConstants.IsWeapon(left.Object_Type);
            }
            if (style.WeaponTypeRequirement == Style.SpecialWeaponType.AnyWeapon)
                return GlobalConstants.IsWeapon(primary.Object_Type) && primary.Object_Type != (int)eObjectType.Shield;
            if (style.WeaponTypeRequirement == (int)eObjectType.Shield)
                return slot == eActiveWeaponSlot.Standard && left?.Object_Type == (int)eObjectType.Shield;
            eObjectType type = primary.Object_Type == (int)eObjectType.LeftAxe ? eObjectType.Axe : (eObjectType)primary.Object_Type;
            return GameServer.ServerRules.IsObjectTypesEqual((eObjectType)style.WeaponTypeRequirement, type);
        }

        /// <summary>Owner 2026-12-07: a temporary companion that is not a tank does not use an aggro (taunt) style.</summary>
        public static bool AvoidsTauntStyles(GameBot bot) =>
            bot?.IsTemporaryGroupHelper == true && !BotPartyRoles.IsTank(bot);

        private static bool IsTauntStyle(GameBot bot, Style style) =>
            style != null && bot?.StylesTaunt?.Contains(style) == true;

        public static bool IsStealthOpenerStyle(Style style) =>
            BotStealthOpeners.IsAssassinOpenerStyle(style);

        public static bool OpenerUsable(GameBot bot, Style style) =>
            bot?.Inventory != null && bot.ActiveWeapon != null &&
            IsStealthOpenerStyle(style) && style.Level <= bot.Level &&
            MatchesWeapon(style, bot.ActiveWeapon, bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon), bot.ActiveWeaponSlot) &&
            StyleProcessor.CheckEnduranceCost(bot, Weapon(bot, style), style) && bot.CheckStyleStun(style);

        /// <summary>The stealth opener the bot can execute right now (inside the native arc), or null.</summary>
        public static Style StealthOpenerNow(GameBot bot, GameLiving target, AttackData lastAttack)
        {
            if (target == null || !BotStealthOpeners.MayOpen(bot, target))
                return null;
            Style opener = BotStealthOpeners.OpenerStyle(bot, target);
            if (opener == null || !OpenerUsable(bot, opener))
                return null;
            return StyleProcessor.CanUseStyle(lastAttack, bot, opener, Weapon(bot, opener)) ? opener : null;
        }

        /// <summary>Queues the stealth opener and its anytime backup before the first swing; true when one is ready now.</summary>
        public static bool TryQueueStealthOpener(GameBot bot, GameLiving target, AttackData lastAttack)
        {
            if (bot?.styleComponent == null)
                return false;
            Style opener = StealthOpenerNow(bot, target, lastAttack);
            if (opener == null)
                return false;
            bot.styleComponent.NextCombatStyle = opener;
            bot.styleComponent.NextCombatBackupStyle = SelectAnytime(bot, lastAttack);
            bot.styleComponent.NextCombatStyleTime = GameLoop.GameLoopTime;
            return true;
        }

        public static bool HasQueuedStealthOpener(GameBot bot) =>
            bot?.styleComponent?.NextCombatStyle is { } style && IsStealthOpenerStyle(style);

        private static Style SelectAnytime(GameBot bot, AttackData lastAttack)
        {
            bool avoidsTaunt = AvoidsTauntStyles(bot);
            Style anytime = null;
            foreach (Style style in bot.Styles)
            {
                if (avoidsTaunt && IsTauntStyle(bot, style)) continue;
                if (Usable(bot, style, lastAttack) && SavageBotCombatPolicy.IsReliableAnytimeStyle(style) && Better(style, anytime))
                    anytime = style;
            }
            return anytime;
        }

        public static Style Select(GameBot bot, AttackData lastAttack, bool preserveQueued = true)
        {
            if (bot?.Styles == null || !BotWeaponStats.FitsConfiguredSlot(bot, bot.ActiveWeapon,
                    bot.ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded ? eInventorySlot.TwoHandWeapon : eInventorySlot.RightHandWeapon) ||
                bot.ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                return null;
            bool avoidsTaunt = AvoidsTauntStyles(bot);
            // Preserve a deliberate tank taunt or a stealth opener, but revalidate at the actual swing.
            Style queued = bot.styleComponent.NextCombatStyle;
            if (preserveQueued && IsStealthOpenerStyle(queued) && OpenerUsable(bot, queued) &&
                BotStealthOpeners.MayOpen(bot, bot.TargetObject as GameLiving) &&
                StyleProcessor.CanUseStyle(lastAttack, bot, queued, Weapon(bot, queued)))
            {
                bot.styleComponent.NextCombatBackupStyle = SelectAnytime(bot, lastAttack);
                return queued;
            }
            if (preserveQueued && Usable(bot, queued, lastAttack) && !(avoidsTaunt && IsTauntStyle(bot, queued))) return queued;
            Style best = null;
            Style anytime = null;
            foreach (Style style in bot.Styles)
            {
                if (avoidsTaunt && IsTauntStyle(bot, style)) continue;
                if (!Usable(bot, style, lastAttack)) continue;
                if (Better(style, best)) best = style;
                if (SavageBotCombatPolicy.IsReliableAnytimeStyle(style) && Better(style, anytime)) anytime = style;
            }
            bot.styleComponent.NextCombatBackupStyle = anytime;
            Style opener = StealthOpenerNow(bot, bot.TargetObject as GameLiving, lastAttack);
            return opener ?? best;
        }
    }
}
