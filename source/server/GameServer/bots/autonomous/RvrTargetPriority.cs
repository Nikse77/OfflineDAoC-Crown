using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.ServerProperties;

namespace DOL.GS;

// Adapted from DAoC - Living Server (chris4aker/OfflineDAoC-LivingServer, GPL-3.0),
// source/server/GameServer/bots/autonomous/RvrTargetPriority.cs: the kill-order table, the realm variants and the
// wound bonus (their +5 for an enemy fighting us became the EngagedFloor). Left out: the rising bonus (Mastery of Concentration, just resurrected), skill tiers, wrong
// calls on tanks and the crowd-control/root/interrupt scores, which belong to their group fight plan.

/// <summary>
/// Where an enemy class stands in the 2003 kill order: "casters, healers, PBT casters, CC classes, tanks last"
/// ("anything that wears a dress and moves their arms about").
/// </summary>
public enum RvrKillRole : byte
{
    /// <summary>A cloth caster, whatever its line.</summary>
    Caster,
    /// <summary>A main healer: Cleric, Druid, Healer.</summary>
    Healer,
    /// <summary>A bladeturn caster that is not a cloth caster: the Warden.</summary>
    Bladeturn,
    /// <summary>A hybrid whose job is crowd control: Minstrel, Bard, Skald, Shaman.</summary>
    CrowdControl,
    /// <summary>Other hybrid support: Friar.</summary>
    Support,
    /// <summary>Scout, Hunter, Ranger.</summary>
    Archer,
    /// <summary>Infiltrator, Shadowblade, Nightshade.</summary>
    Stealther,
    /// <summary>Melee damage: Mercenary, Berserker, Savage, Blademaster, Valewalker and the like.</summary>
    Melee,
    /// <summary>Shield and heavy tanks (BotPartyRoles.For == Tank): "tanks last".</summary>
    Tank,
    /// <summary>A pet.</summary>
    Pet,
    /// <summary>No class known (an NPC that is neither a player, a bot nor a pet).</summary>
    Unknown,
}

/// <summary>What the target pick knows about one candidate. <paramref name="FightingUs"/>: it is attacking the picker's realm.</summary>
public readonly record struct RvrTargetFacts(eCharacterClass Class, eRealm Realm, bool IsPet, bool FightingUs, int HealthPercent);

/// <summary>
/// Owner 2026-12-10: the RvR target pick by a kill-order heuristic after the 2003 advice. A bot scores each candidate (kill order, realm variant,
/// a floor for one fighting us, wounds) with a fixed per bot and target wobble of about 20%, and takes the best one: most of a group
/// lands on the same healer or caster, not all of it. Every number is a design value (no 2003 source gives weights).
/// </summary>
public static class RvrTargetPriority
{
    /// <summary>
    /// Owner 2026-12-10: on (the default) bots pick by this heuristic in the open-field threat scan; off, the old spread
    /// over the nearest enemies (SelectDistributedRvrTarget) comes back unchanged.
    /// </summary>
    [ServerProperty("autonomous_rvr", "rvr_target_priority_enabled", "RvR: bots pick their target by the kill-order heuristic (casters and healers first, whoever fights us at least 70). False: the old spread over the nearest enemies. Restart after a change.", true)]
    public static bool RVR_TARGET_PRIORITY_ENABLED;

    /// <summary>
    /// Owner 2026-12-10 (review): an enemy that is attacking the picker's realm scores at least this, before wounds.
    /// It lifts tanks, melee, archers, stealthers and support above the rest, and stays below the Warden, healers and
    /// casters. A floor, not a bonus: +50 would have put an archer (105) above a caster. Not for pets.
    /// </summary>
    public const double EngagedFloor = 70;
    /// <summary>Per point of missing health: a wounded enemy is a little more attractive (at most +15).</summary>
    public const double WoundBonusPerPoint = 0.15;
    /// <summary>How far a bot's scores wobble either way.</summary>
    public const double Wobble = 0.20;

    /// <summary>Whether a player-led companion may use this pick: the switch is on, it has a player leader and it is
    /// in RvR. Pure.</summary>
    public static bool CompanionUsesKillOrder(bool enabled, bool playerLed, bool rvr) =>
        enabled && playerLed && rvr;

    /// <summary>Only another player realm is a companion RvR target here; PvE mobs (realm None) stay out. Pure.</summary>
    public static bool IsEnemyRealmTarget(eRealm actor, eRealm target) =>
        target is (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) && target != actor;

    /// <summary>The kill role of a class. Pure.</summary>
    public static RvrKillRole KillRole(eCharacterClass characterClass) => characterClass switch
    {
        eCharacterClass.Unknown => RvrKillRole.Unknown,
        eCharacterClass.Warden => RvrKillRole.Bladeturn,
        eCharacterClass.Minstrel or eCharacterClass.Bard or eCharacterClass.Skald or eCharacterClass.Shaman => RvrKillRole.CrowdControl,
        eCharacterClass.Friar => RvrKillRole.Support,
        eCharacterClass.Cleric or eCharacterClass.Druid or eCharacterClass.Healer => RvrKillRole.Healer,
        eCharacterClass.Infiltrator or eCharacterClass.Shadowblade or eCharacterClass.Nightshade => RvrKillRole.Stealther,
        eCharacterClass.Scout or eCharacterClass.Hunter or eCharacterClass.Ranger => RvrKillRole.Archer,
        eCharacterClass.Wizard or eCharacterClass.Theurgist or eCharacterClass.Cabalist or eCharacterClass.Sorcerer or
            eCharacterClass.Necromancer or eCharacterClass.Heretic or
            eCharacterClass.Runemaster or eCharacterClass.Spiritmaster or eCharacterClass.Bonedancer or eCharacterClass.Warlock or
            eCharacterClass.Eldritch or eCharacterClass.Enchanter or eCharacterClass.Mentalist or eCharacterClass.Animist or
            eCharacterClass.Bainshee or
            eCharacterClass.Elementalist or eCharacterClass.Mage or eCharacterClass.Disciple or eCharacterClass.Mystic or
            eCharacterClass.Magician or eCharacterClass.Forester => RvrKillRole.Caster,
        _ when BotPartyRoles.For(characterClass) == BotPartyRole.Tank => RvrKillRole.Tank,
        _ => RvrKillRole.Melee,
    };

    /// <summary>The general order (versus Albion, and for every class a realm variant does not name). Pure.</summary>
    public static double BaseScore(RvrKillRole role) => role switch
    {
        RvrKillRole.Caster => 100,
        RvrKillRole.Healer => 90,
        RvrKillRole.Bladeturn => 80,
        RvrKillRole.CrowdControl => 70,
        RvrKillRole.Support => 60,
        RvrKillRole.Archer => 55,
        RvrKillRole.Stealther => 50,
        RvrKillRole.Melee => 40,
        RvrKillRole.Unknown => 35,
        RvrKillRole.Tank => 20,
        _ => 5,
    };

    /// <summary>
    /// The score of a class by its realm: versus Midgard "mezz the healers, kill the shaman and then kill the tanks"
    /// (the Shaman first, the Healers below the casters); versus Hibernia the Bard, then the Eldritch, then the Druids;
    /// versus Albion the general order. Pure.
    /// </summary>
    public static double RealmScore(eCharacterClass characterClass, eRealm enemyRealm)
    {
        switch (enemyRealm)
        {
            case eRealm.Midgard when characterClass == eCharacterClass.Shaman:
                return 130;
            case eRealm.Midgard when characterClass == eCharacterClass.Healer:
                return 85;
            case eRealm.Hibernia when characterClass == eCharacterClass.Bard:
                return 130;
            case eRealm.Hibernia when characterClass == eCharacterClass.Eldritch:
                return 120;
            case eRealm.Hibernia when characterClass == eCharacterClass.Druid:
                return 110;
        }
        return BaseScore(KillRole(characterClass));
    }

    /// <summary>The score of a candidate before the wobble: kill order, realm variant, the floor for one fighting us, then wounds. Pure.</summary>
    public static double Score(in RvrTargetFacts facts)
    {
        double score = facts.IsPet ? BaseScore(RvrKillRole.Pet) : RealmScore(facts.Class, facts.Realm);
        if (facts.FightingUs && !facts.IsPet)
            score = Math.Max(score, EngagedFloor);
        return score + Math.Clamp(100 - facts.HealthPercent, 0, 100) * WoundBonusPerPoint;
    }

    /// <summary>
    /// The wobble factor (1 ± <see cref="Wobble"/>) of one bot for one target. Fixed for the pair, so a bot does not
    /// change its mind at every scan. Pure.
    /// </summary>
    public static double Jitter(long actorKey, long targetKey)
    {
        ulong x = unchecked((ulong)actorKey * 0x9E3779B97F4A7C15UL ^ (ulong)targetKey);
        x = unchecked((x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL);
        x = unchecked((x ^ (x >> 27)) * 0x94D049BB133111EBUL);
        x ^= x >> 31;
        double roll = (x >> 11) * (1.0 / (1UL << 53));
        return 1 + Wobble * (2 * roll - 1);
    }

    /// <summary>
    /// The index of the candidate this bot attacks: the best score × jitter; on a tie the earlier candidate (the
    /// caller's order, nearest first). -1 for no candidate. Pure.
    /// </summary>
    public static int Pick(long actorKey, IReadOnlyList<RvrTargetFacts> facts, IReadOnlyList<long> targetKeys)
    {
        if (facts == null || targetKeys == null || facts.Count == 0 || facts.Count != targetKeys.Count)
            return -1;
        int best = 0;
        double bestValue = double.MinValue;
        for (int i = 0; i < facts.Count; i++)
        {
            double value = Score(facts[i]) * Jitter(actorKey, targetKeys[i]);
            if (value > bestValue)
            {
                bestValue = value;
                best = i;
            }
        }
        return best;
    }

    /// <summary>What the pick knows about a live target, seen by <paramref name="bot"/>. Reads the game.</summary>
    public static RvrTargetFacts FactsOf(GameLiving bot, GameLiving target)
    {
        // Review 2026-12-10: BotBrain is an IControlledBrain, so "has a controlled brain" made every enemy gamebot a pet
        // (score 5). The project's own rule (AutonomousPetTargeting.IsPlayerPet) excludes gamebots and the necromancer's
        // servant, which is fought like its master: it is scored as the Necromancer (owner 2026-11-25 rule).
        GameLiving classHolder = target is NecromancerPet servant ? (servant.Brain as IControlledBrain)?.Owner : target;
        ICharacterClass characterClass = classHolder switch
        {
            GamePlayer player => player.CharacterClass,
            GameBot gameBot => gameBot.CharacterClass,
            _ => null,
        };
        bool isPet = AutonomousPetTargeting.IsPlayerPet(target);
        bool fightingUs = bot != null && target.TargetObject is GameLiving victim && victim.Realm == bot.Realm;
        return new((eCharacterClass)(characterClass?.ID ?? 0), target.Realm, isPet, fightingUs, target.HealthPercent);
    }

    /// <summary>The candidate <paramref name="bot"/> attacks among <paramref name="candidates"/> (null for none). Reads the game.</summary>
    public static GameLiving PickTarget(GameBot bot, IReadOnlyList<GameLiving> candidates)
    {
        if (bot == null || candidates == null || candidates.Count == 0)
            return null;
        var facts = new RvrTargetFacts[candidates.Count];
        var keys = new long[candidates.Count];
        for (int i = 0; i < candidates.Count; i++)
        {
            facts[i] = FactsOf(bot, candidates[i]);
            keys[i] = candidates[i].ObjectID;
        }
        long actorKey = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
        int index = Pick(actorKey, facts, keys);
        return index < 0 ? null : candidates[index];
    }
}
