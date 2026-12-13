using System;

namespace DOL.GS
{
    /// <summary>Population-independent event timing. Actual world combat decides outcomes.</summary>
    public static class RealmEventPolicy
    {
        // Original dragon spells are 1500/2000/2400. Owner 2026-12-13: the cap is a server property, default 900,
        // so it can be tuned from either dashboard. 0 disables the cap.
        [DOL.GS.ServerProperties.ServerProperty("autonomous_rvr", "dragon_attack_damage_cap",
            "Dragon raid: maximum damage a dragon deals per hit, after the target's resistances and absorption, criticals included. 0: no cap.", 900)]
        public static int DragonAttackDamageCap = 900;

        // Include criticals and resistance debuffs; never raise weaker hits.
        public static void CapDragonDamage(AttackData attack)
        {
            if (attack == null) return;
            int cap = DragonAttackDamageCap;
            if (cap <= 0) return;
            attack.Damage = Math.Clamp(attack.Damage, 0, cap);
            attack.CriticalDamage = Math.Clamp(attack.CriticalDamage, 0, cap - attack.Damage);
        }
        public const long EarliestAssaultMilliseconds = 3 * 60_000L;

        /// <summary>How long an assault or a defense stays open for recruitment before it expires: an hour for both sides.</summary>
        public const long RecruitmentMilliseconds = 60 * 60_000L;

        public static bool CanRecruitRealm(bool defender, bool attackObserved, int attackers, int defenders, int cap) =>
            attackObserved || (defender ? attackers >= Math.Max(8, cap / 8) :
                attackers >= cap / 4 && defenders >= cap / 4);

        // Dynamic sieges (owner, 2026-10-07): defenders rally once the attack actually lands; a third realm
        // intervenes only sometimes, a few minutes into the battle. Owner 2026-12-03: set to 32%.
        public const double ThirdRealmChance = 0.32;
        public const long ThirdRealmDelayMilliseconds = 5 * 60_000L;

        public static bool CanRespond(bool defender, bool attackObserved, bool battleStarted, bool thirdRealmIntervenes,
            long sinceBattleMilliseconds) =>
            defender ? attackObserved || battleStarted
                : thirdRealmIntervenes && battleStarted && sinceBattleMilliseconds >= ThirdRealmDelayMilliseconds;

        /// <summary>
        /// Dynamic siege sizes: a bot keep siege is up to 40 attackers against 16, 24 or 32 defenders (55%, 25% and
        /// 20%, rolled once per siege; third realm 8), a relic siege 240 against 120. Attackers start with the edge
        /// (walls, doors and keep guards are the defenders' extra); the defenders gather as one quick rally and go in
        /// together instead of trickling. The third realm interferes 32% of the time, with 8 bots for a keep siege and
        /// at most half the attackers (120) for a relic siege.
        /// </summary>
        public const int KeepAttackers = 40;
        /// <summary>Owner 2026-12-03: a bot keep siege is up to 40 attackers against 16, 24 or 32 defenders, with 8 of the
        /// third realm. Owner 2026-12-13: the cap is rolled once per siege (55% 16, 25% 24, 20% 32).</summary>
        public const int KeepDefenders = 16;
        public const int KeepDefendersUncommon = 24;
        public const int KeepDefendersRare = 32;
        public const int KeepThirdRealm = 8;
        public const int RelicAttackers = 240;

        [DOL.GS.ServerProperties.ServerProperty("autonomous", "rvr_siege_defense_ratio",
            "Bot relic defenders a siege may draw, as a share of its 240-attacker cap; keep sieges use a per-siege 16/24/32 defender cap (55/25/20%). Walls, doors and keep guards are extra.", 0.5)]
        public static double DefenseRatio = 0.5;

        public static int AttackerCap(bool relic) => relic ? RelicAttackers : KeepAttackers;

        /// <summary>Pure: the defender cap rolled for a bot keep siege. 55% 16, 25% 24, 20% 32.</summary>
        public static int KeepDefenderCount(double roll) =>
            roll < 0.55 ? KeepDefenders :
            roll < 0.80 ? KeepDefendersUncommon :
            KeepDefendersRare;

        /// <summary>The defender cap for one bot keep siege, chosen once when the event is created.</summary>
        public static int RollKeepDefenders() => KeepDefenderCount(Random.Shared.NextDouble());

        public static int DefenderCap(bool relic, int keepDefenderCap) => relic
            ? Math.Max(8, (int)Math.Round(AttackerCap(relic) * Math.Clamp(DefenseRatio, 0.25, 2.0))) : keepDefenderCap;
        public static int ThirdRealmCap(bool relic) => relic ? AttackerCap(relic) / 2 : KeepThirdRealm;

        /// <summary>Attackers needed to start the battle: 85% of the cap at the posts, half of it on a strike or at the deadline.</summary>
        public static int DynamicStartThreshold(bool relic, bool deadline) =>
            deadline ? AttackerCap(relic) / 2 : AttackerCap(relic) * 85 / 100;

        public static bool SiegeReady(bool relic, bool deadline, int attackers, int defenders) =>
            attackers >= (deadline ? relic ? 48 : 20 : relic ? 170 : 34);

        public static bool AttackersReady(long started, long now, int assigned, int present) =>
            now >= started && now - started >= EarliestAssaultMilliseconds &&
            assigned > 0 && present >= assigned;

        public static bool CanReact(bool actualAttackObserved) => actualAttackObserved;
    }
}
