using DOL.AI.Brain;

namespace DOL.GS;

/// <summary>Owner 2026-12-02: a bot and its party are not held by an optional pet's fight.
/// The pet has its own combat state; only the necromancer's servant is the necromancer's body
/// and stays coupled to its owner.</summary>
public static class BotPetState
{
    /// <summary>Pure rule: a pet is in a fight, the bot is not, and the bot has no target of its own.</summary>
    public static bool IsPetOnlyFight(bool hasPet, bool necromancerServant, bool petHasTarget,
        bool botHasTarget, bool botInCombat, bool botAttacking) =>
        hasPet && !necromancerServant && petHasTarget && !botHasTarget && !botInCombat && !botAttacking;

    public static bool IsNecromancerServant(GameLiving pet) =>
        pet is GameNPC npc && npc.Brain is NecromancerPetBrain;

    /// <summary>Pure rule: the necromancer's servant is its body, so its fight is the bot's fight.
    /// A target alone is not a fight: a self-buff leaves the servant targeting itself, and a
    /// friendly target must not freeze the bot (owner 2026-12-03).</summary>
    public static bool NecromancerServantIsFighting(bool necromancerServant, bool petInCombat,
        bool petAttacking, bool petHasEnemyTarget) =>
        necromancerServant && (petInCombat || petAttacking || petHasEnemyTarget);

    /// <summary>Pure rule: a servant target is an enemy only when it is alive, active, in the
    /// servant's region and attackable; itself, its owner and friendly targets are excluded.</summary>
    public static bool IsServantEnemyTarget(bool alive, bool active, bool self, bool owner,
        bool sameRegion, bool allowedToAttack) =>
        alive && active && !self && !owner && sameRegion && allowedToAttack;

    public static bool NecromancerServantIsFighting(GameBot bot)
    {
        if (bot?.ControlledBrain?.Body is not GameNPC pet || !IsNecromancerServant(pet))
            return false;

        bool inCombat = pet.InCombat;
        bool attacking = pet.IsAttacking;
        return NecromancerServantIsFighting(
            necromancerServant: true,
            petInCombat: inCombat,
            petAttacking: attacking,
            petHasEnemyTarget: !inCombat && !attacking && HasEnemyTarget(pet, bot));
    }

    private static bool HasEnemyTarget(GameNPC pet, GameLiving owner)
    {
        if (pet.TargetObject is not GameLiving target)
            return false;

        return IsServantEnemyTarget(
            target.IsAlive,
            target.ObjectState is GameObject.eObjectState.Active,
            target == pet,
            target == owner,
            target.CurrentRegionID == pet.CurrentRegionID,
            GameServer.ServerRules?.IsAllowedToAttack(pet, target, true) == true);
    }

    public static bool IsPetOnlyFight(GameBot bot)
    {
        if (bot?.ControlledBrain?.Body is not GameNPC pet)
            return false;

        return IsPetOnlyFight(
            hasPet: true,
            necromancerServant: IsNecromancerServant(pet),
            petHasTarget: pet.TargetObject is GameLiving { IsAlive: true },
            botHasTarget: bot.TargetObject != null,
            botInCombat: bot.InCombat,
            botAttacking: bot.IsAttacking);
    }
}
