using System;
using System.Collections.Generic;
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
                if (BetterStun(style, best)) best = style;
            }
            return best;
        }

        /// <summary>The shield style Slam: the anytime shield stun (9 seconds), the first shield stun to use (owner 2026-12-19).</summary>
        public const int SlamStyleId = 228;

        /// <summary>A shield style (Shields line: every one of them carries a stun).</summary>
        public static bool IsShieldStyle(Style style) => style?.WeaponTypeRequirement == (int)eObjectType.Shield;

        /// <summary>The longest stun the style's procs apply, in milliseconds; 0 without one. Pure.</summary>
        public static int StunMilliseconds(Style style) =>
            style?.Procs.Where(proc => IsStunSpell(proc.Spell)).Select(proc => proc.Spell.Duration).DefaultIfEmpty(0).Max() ?? 0;

        /// <summary>
        /// Owner 2026-12-19: which stun style to use: Slam first, then the longest stun, then the ordinary rule (growth, level).
        /// Pure.
        /// </summary>
        public static bool BetterStun(Style candidate, Style current)
        {
            if (current == null)
                return true;
            bool candidateSlam = candidate.ID == SlamStyleId, currentSlam = current.ID == SlamStyleId;
            if (candidateSlam != currentSlam)
                return candidateSlam;
            int candidateStun = StunMilliseconds(candidate), currentStun = StunMilliseconds(current);
            if (candidateStun != currentStun)
                return candidateStun > currentStun;
            return Better(candidate, current);
        }

        /// <summary>
        /// Owner 2026-12-19: a target a shield stun is worth on: not stunned, not mezzed (the hit would break the group's mezz), no
        /// stun immunity.
        /// </summary>
        public static bool Stunnable(GameLiving target) =>
            target != null && !target.IsStunned && !target.IsMezzed && !StunImmune(target);

        /// <summary>
        /// Owner 2026-12-19 ("vanno usati gli stili scudo per applicare lo stun con priorità a slam"): the shield style to swing now
        /// to stun the target, or null. Shield styles serve only to stun; Slam first, then the longest stun usable now.
        /// </summary>
        public static Style SelectShieldStun(GameBot bot, AttackData lastAttack, GameLiving target)
        {
            if (bot?.Styles == null || !Stunnable(target))
                return null;
            bool avoidsTaunt = AvoidsTauntStyles(bot);
            Style best = null;
            foreach (Style style in bot.Styles)
            {
                if (!IsShieldStyle(style) || !IsStunStyle(style) || avoidsTaunt && IsTauntStyle(bot, style) ||
                    !UsableFor(bot, style, lastAttack, target)) continue;
                if (BetterStun(style, best)) best = style;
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

        /// <summary>
        /// Owner 2026-12-07: a temporary companion that is not a tank does not use an aggro (taunt) style. Owner 2026-12-19: nor
        /// does any other bot that is not a tank while it is in a group, so it does not pull the enemies off the group's tanks;
        /// alone it still may (the enemies are its own anyway).
        /// </summary>
        public static bool AvoidsTauntStyles(GameBot bot) =>
            bot != null && (bot.IsTemporaryGroupHelper || bot.Group != null) && !BotPartyRoles.IsTank(bot);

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
                if (avoidsTaunt && IsTauntStyle(bot, style) || IsShieldStyle(style)) continue;
                if (Usable(bot, style, lastAttack) && SavageBotCombatPolicy.IsReliableAnytimeStyle(style) && Better(style, anytime))
                    anytime = style;
            }
            return anytime;
        }

        /// <summary>
        /// Owner 2026-12-19: a style that needs a moment: the follow-up of a combo (the style just landed, or a hit) or a reaction
        /// (after the bot's own parry, block or evade, or the enemy's attack). Neither an anytime nor a positional style. Pure.
        /// </summary>
        public static bool IsComboOrReaction(Style style) =>
            style != null && !SavageBotCombatPolicy.IsReliableAnytimeStyle(style) &&
            style.OpeningRequirementType != Style.eOpening.Positional;

        /// <summary>Owner 2026-12-19: a positional style (back, side, front). Pure.</summary>
        public static bool IsPositional(Style style) => style?.OpeningRequirementType == Style.eOpening.Positional;

        /// <summary>
        /// Owner 2026-12-19 ("tra diversi stili possibili scelgo a caso con maggiore probabilità all'aumento danno"): one of the
        /// styles at random from <paramref name="roll"/> in [0, 1), each as likely as its growth rate (the damage it adds); a style
        /// with no growth only when none has any. Null for none. Pure.
        /// </summary>
        public static Style PickWeighted(IReadOnlyList<Style> styles, double roll)
        {
            if (styles == null || styles.Count == 0)
                return null;
            roll = Math.Clamp(roll, 0, 1);
            double total = styles.Sum(style => Math.Max(0, style.GrowthRate));
            if (total <= 0)
                return styles[Math.Min(styles.Count - 1, (int)(roll * styles.Count))];
            double point = roll * total, sum = 0;
            Style last = null;
            foreach (Style style in styles)
            {
                double weight = Math.Max(0, style.GrowthRate);
                if (weight <= 0)
                    continue;
                last = style;
                sum += weight;
                if (point < sum)
                    return style;
            }
            return last;
        }

        public static Style Select(GameBot bot, AttackData lastAttack, bool preserveQueued = true) =>
            Select(bot, lastAttack, preserveQueued, Util.RandomDouble());

        /// <summary>
        /// Owner 2026-12-19: the style of the next swing. A combo follow-up or a reaction usable now comes first; then a positional
        /// style the bot is placed for; then an anytime style (combo openers included, so combos start). Within each group the
        /// pick is random, weighted by growth rate (<see cref="PickWeighted"/>), at every swing. Before all of them, a shield stun
        /// on a target it is worth on (<see cref="SelectShieldStun"/>); shield styles are never picked for damage. Only a deliberate queued style keeps
        /// its place, even over a combo: a stealth opener, a taunt, a stun (the melee pet control, the PvP stun) on a target it
        /// can still stun; a taunt or stun for one swing only. Any other queued style is ignored.
        /// </summary>
        public static Style Select(GameBot bot, AttackData lastAttack, bool preserveQueued, double roll)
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
            var combos = new List<Style>();
            var positionals = new List<Style>();
            var anytimes = new List<Style>();
            Style anytime = null;
            foreach (Style style in bot.Styles)
            {
                if (avoidsTaunt && IsTauntStyle(bot, style) || IsShieldStyle(style)) continue;
                if (!Usable(bot, style, lastAttack)) continue;
                if (IsComboOrReaction(style)) combos.Add(style);
                else if (IsPositional(style)) positionals.Add(style);
                else anytimes.Add(style);
                if (SavageBotCombatPolicy.IsReliableAnytimeStyle(style) && Better(style, anytime)) anytime = style;
            }
            // Owner 2026-12-19: a queued taunt or stun is good for one swing (a bot's queue is not cleared after the swing, and a
            // taunt kept there was swung for the rest of the fight); the brain queues it again while it is still needed. A
            // queued stun is used only on a target it can still stun. Any other queued style (but a stealth opener) is dropped.
            if (preserveQueued && queued != null && !IsStealthOpenerStyle(queued))
            {
                bot.styleComponent.NextCombatStyle = null;
                if ((IsTauntStyle(bot, queued) || IsStunStyle(queued) && Stunnable(bot.TargetObject as GameLiving)) &&
                    Usable(bot, queued, lastAttack) && !(avoidsTaunt && IsTauntStyle(bot, queued)))
                    return queued;
            }
            bot.styleComponent.NextCombatBackupStyle = anytime;
            Style opener = StealthOpenerNow(bot, bot.TargetObject as GameLiving, lastAttack);
            return opener ?? SelectShieldStun(bot, lastAttack, bot.TargetObject as GameLiving) ??
                PickWeighted(combos.Count > 0 ? combos : positionals.Count > 0 ? positionals : anytimes, roll);
        }
    }
}
