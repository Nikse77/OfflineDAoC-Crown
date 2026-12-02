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

    /// <summary>Pure rule: the necromancer's servant is its body, so its fight is the bot's fight.</summary>
    public static bool NecromancerServantIsFighting(bool necromancerServant, bool petInCombat,
        bool petAttacking, bool petHasTarget) =>
        necromancerServant && (petInCombat || petAttacking || petHasTarget);

    public static bool NecromancerServantIsFighting(GameBot bot)
    {
        if (bot?.ControlledBrain?.Body is not GameNPC pet || !IsNecromancerServant(pet))
            return false;

        return NecromancerServantIsFighting(
            necromancerServant: true,
            petInCombat: pet.InCombat,
            petAttacking: pet.IsAttacking,
            petHasTarget: pet.TargetObject is GameLiving { IsAlive: true });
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
