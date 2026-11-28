using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS.Keeps;

namespace DOL.GS;

public sealed partial class AutonomousWorldBotController
{
    private readonly AutonomousFrontierThreatPolicy _frontierThreat = new();

    // PvP stalemate (run 15: Hibernian bots in Darkness Falls stood "fighting" one Albion raider for 15
    // minutes, 117 watchdog relocations): an enemy-realm target that has not lost health for 90 s while
    // this bot has not moved is dropped and ignored for 5 minutes, like a player giving up on a target
    // they cannot reach or hurt.
    private const long PvpStalemateMilliseconds = 90_000;
    private const long PvpIgnoreMilliseconds = 5 * 60_000;
    private GameLiving _pvpWatch;
    private long _pvpWatchSince;
    private int _pvpWatchHealth;
    private Vector3 _pvpWatchPosition;
    private readonly Dictionary<GameLiving, long> _ignoredPvpTargets = new();

    /// <summary>
    /// Owner 2026-11-12: a group stood under Caer Boldiam for eight minutes. Its casters (ranged defenders keep a target the walking
    /// bots drop as unreachable) fought a wall archer 540-750 units above them that they could not hurt, and the leader was one of
    /// them. A keep guard standing at least <see cref="WallGuardHeight"/> above the bot joins the players and bots this rule covers;
    /// a guard on level ground, and the lord, are not touched. Pure.
    /// </summary>
    public const int WallGuardHeight = 150;

    public static bool CountsForStalemate(bool playerOrBot, bool keepGuard, float heightDifference) =>
        playerOrBot || keepGuard && Math.Abs(heightDifference) >= WallGuardHeight;

    /// <summary>The bot let go of a target: its pets stop fighting it too (they held at a closed door ~100 times a minute).</summary>
    private static void ReleasePetsFrom(GameBot bot, GameLiving target)
    {
        IControlledBrain[] pets = bot.ControlledNpcList;
        if (pets == null) return;
        foreach (IControlledBrain pet in pets)
        {
            if (pet?.Body == null) continue;
            (pet as StandardMobBrain)?.RemoveFromAggroList(target);
            if (pet.Body.TargetObject == target)
            {
                pet.Body.StopAttack();
                pet.Body.TargetObject = null;
            }
        }
    }

    private bool BreakPvpStalemate(BotBrain brain, GameBot bot)
    {
        if (bot.TargetObject is not GameLiving target || !target.IsAlive ||
            !CountsForStalemate(target is GamePlayer or GameBot, target is GameKeepGuard, target.Z - bot.Z) ||
            target.Realm == bot.Realm || target.Realm == eRealm.None)
        {
            _pvpWatch = null;
            return false;
        }
        long now = GameLoop.GameLoopTime;
        Vector3 position = new(bot.X, bot.Y, bot.Z);
        if (_pvpWatch != target || target.Health < _pvpWatchHealth ||
            Vector3.DistanceSquared(position, _pvpWatchPosition) > 150f * 150f)
        {
            _pvpWatch = target;
            _pvpWatchSince = now;
            _pvpWatchHealth = target.Health;
            _pvpWatchPosition = position;
            return false;
        }
        long stalledMilliseconds = now - _pvpWatchSince;
        bool engaged = bot.InCombat || bot.IsAttacking || bot.IsCasting;
        bool switchedRecently = _healerSwitchTarget == target && now - _healerSwitchAt < PvpStalemateMilliseconds;
        if (SwitchesToHealer(stalledMilliseconds, IsHealerBody(target), engaged, switchedRecently, HasHealLines(bot)) &&
            HealerKeepingAlive(target, bot) is { } healerEarly)
        {
            // Owner 2026-11-16: the target is not wearing down, and its group's healer is probably why: the bot goes for the healer
            // at 10 seconds instead of 90, whoever else hits it (the forced target of the brain). The target is not ignored.
            Log.Info($"AUTONOMOUS_PVP_HEALER_SWITCH bot={bot.Name} id={bot.DatabaseID} target=\"{target.Name}\" healer=\"{healerEarly.Name}\" " +
                     $"seconds={stalledMilliseconds / 1000} region={bot.CurrentRegionID} {StalemateState(bot, target)}");
            _healerSwitchTarget = target;
            _healerSwitchAt = now;
            brain.ForceTarget(healerEarly);
            return false;
        }
        if (stalledMilliseconds < PvpStalemateMilliseconds) return false;
        if (_ignoredPvpTargets.Count > 32)
            foreach (GameLiving expired in _ignoredPvpTargets.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
                _ignoredPvpTargets.Remove(expired);
        string state = StalemateState(bot, target); // before the bot lets go of the fight
        // Owner 2026-11-16: a target nobody can wear down is kept alive by its group's healer: the bot goes for the healer, and the
        // target stays on its aggro list (not ignored, its pets keep on) - the healer simply counts for more.
        GameLiving healer = HealerKeepingAlive(target, bot);
        if (healer == null)
        {
            _ignoredPvpTargets[target] = now + PvpIgnoreMilliseconds;
            brain.RemoveFromAggroList(target);
            bot.StopAttack();
            bot.TargetObject = null;
            ReleasePetsFrom(bot, target);
        }
        else
        {
            _healerSwitchTarget = target;
            _healerSwitchAt = now;
            brain.ForceTarget(healer);
        }
        long stalledSeconds = (now - _pvpWatchSince) / 1000;
        _pvpWatch = null;
        Log.Info($"AUTONOMOUS_PVP_STALEMATE bot={bot.Name} id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{target.Name}\" " +
                 $"targetRealm={GlobalConstants.RealmToName(target.Realm)} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} seconds={stalledSeconds} " +
                 $"{state} healer={(healer == null ? "none" : $"\"{healer.Name}\"")}");
        return true;
    }

    // The healer is the bot's forced target (BotBrain.ForceTarget): it goes before its aggro list and whoever attacks it, because the
    // healer heals the most dangerous of its enemies (owner 2026-11-16). It has no time limit: it ends with the healer's death, or
    // when this bot drops the healer as unreachable or stalemated like any other target.
    private GameLiving _healerSwitchTarget;
    private long _healerSwitchAt;

    /// <summary>Seconds without the target's health falling after which the bot goes for the target's healer (the stalemate is 90).</summary>
    public const long HealerSwitchMilliseconds = 10_000;

    /// <summary>
    /// Whether the bot goes for the healer now: the target has not lost health for 10 seconds, the 90 of the stalemate are not up, the
    /// bot is in a fight (not only holding a target), it has not done so for this target already in the last 90 seconds, the bot is
    /// not a class with heal lines (it heals instead of doing damage, so a target that does not lose health says nothing about it:
    /// a third of the first 767 switches were such bots', owner 2026-11-16), and the target is not itself a healer (a bot already on a
    /// healer does not hop to the next one). Pure.
    /// </summary>
    public static bool SwitchesToHealer(long stalledMilliseconds, bool targetIsHealer, bool engaged, bool switchedRecently, bool botIsSupport) =>
        !targetIsHealer && engaged && !switchedRecently && !botIsSupport &&
        stalledMilliseconds >= HealerSwitchMilliseconds && stalledMilliseconds < PvpStalemateMilliseconds;

    /// <summary>A class with heal lines (owner 2026-11-16): Cleric, Friar, Druid, Warden, Healer, Shaman and Bard.</summary>
    private static bool HasHealLines(GameLiving living) =>
        living is IGamePlayer { CharacterClass: { } cls } &&
        (AutonomousRvrRoster.IsHealerClass((eCharacterClass)cls.ID) || (eCharacterClass)cls.ID == eCharacterClass.Bard);

    private static bool IsHealerBody(GameLiving living) =>
        living is IGamePlayer { CharacterClass: { } cls } && AutonomousRvrRoster.IsHealerClass((eCharacterClass)cls.ID);

    /// <summary>How far from the bot a healer of the target's group is still looked for.</summary>
    public const int HealerSearchRadius = 2000;

    /// <summary>Whether a member of the target's group is the healer to go for. Pure.</summary>
    public static bool IsHealerToGoFor(bool isTarget, bool alive, bool sameRealmAsTarget, bool healerClass, bool ignored, int distance) =>
        !isTarget && alive && sameRealmAsTarget && healerClass && !ignored && distance <= HealerSearchRadius;

    /// <summary>The nearest healer of the target's group that this bot can go for, or null.</summary>
    private GameLiving HealerKeepingAlive(GameLiving target, GameBot bot)
    {
        Group group = target.Group;
        if (group == null)
            return null;

        return group.GetMembersInTheGroup()
            .Where(member => member.ObjectState == GameObject.eObjectState.Active && member.CurrentRegionID == bot.CurrentRegionID &&
                             IsHealerToGoFor(member == target, member.IsAlive, member.Realm == target.Realm,
                                 IsHealerBody(member),
                                 IsIgnoredPvpTarget(member), bot.GetDistanceTo(member)))
            .OrderBy(member => bot.GetDistanceTo(member))
            .FirstOrDefault();
    }

    /// <summary>Owner 2026-11-16: what the bot and its target were doing when the stalemate was called (Necromancers gave up most often).</summary>
    private static string StalemateState(GameBot bot, GameLiving target)
    {
        GameNPC pet = bot.ControlledBrain?.Body;
        return $"class={bot.CharacterClass?.Name} distance={bot.GetDistanceTo(target)} botHealth={bot.HealthPercent}% botMana={bot.ManaPercent}% " +
               $"targetHealth={target.HealthPercent}% targetClass={(target as GameBot)?.CharacterClass?.Name} casting={bot.IsCasting} attacking={bot.IsAttacking} " +
               $"shade={(bot.CharacterClass?.ID == (int)eCharacterClass.Necromancer ? bot.IsShade.ToString() : "n/a")} pet={(pet == null ? "none" : pet.IsAlive ? $"alive {pet.HealthPercent}%" : "dead")}";
    }

    private bool IsIgnoredPvpTarget(GameLiving target) =>
        _ignoredPvpTargets.TryGetValue(target, out long until) && until > GameLoop.GameLoopTime;

    /// <summary>A target this bot dropped as unreachable or stalemated; its hits do not pull the bot back in.</summary>
    internal bool IgnoresTarget(GameLiving target) => target != null && IsIgnoredPvpTarget(target);

    // Owner 2026-10-07: a melee bot shot at from a keep wall (an archer guard, or an enemy bot up on the wall) must
    // not run around below it for ever. A target with no walkable route (closed enemy doors block the way) is dropped
    // for two minutes after two failed checks four seconds apart, and left to the ranged bots, who shoot back at
    // anything firing on their realm (TryEngageFrontierThreat).
    private const long UnreachableCheckMilliseconds = 4_000;
    private const long UnreachableIgnoreMilliseconds = 2 * 60_000;
    private GameLiving _reachWatch;
    private int _reachFailures;
    private long _nextReachCheck;

    /// <summary>
    /// Owner 2026-11-21: the drop of an unreachable target is for the keep walls (the reason of 2026-10-07), not for the open field:
    /// in the frontier zones 70% of the 1,900 drops of a night were on slopes and ridges 18,000 to 24,000 units from any keep.
    /// A target counts as at a keep inside its area (3,000 units, a tower 1,500), in the plane. Pure.
    /// </summary>
    public static bool IsInsideAKeepArea(int x, int y, IEnumerable<(int X, int Y, int Radius)> keepAreas) =>
        keepAreas.Any(area => (long)(x - area.X) * (x - area.X) + (long)(y - area.Y) * (y - area.Y) <= (long)area.Radius * area.Radius);

    private static bool AtAKeep(GameLiving target) =>
        IsInsideAKeepArea(target.X, target.Y, GameServer.KeepManager.GetKeepsOfRegion(target.CurrentRegionID)
            .Where(keep => keep.Area != null).Select(keep => (keep.X, keep.Y, keep.Area.Radius)));

    private bool BreakUnreachableTarget(BotBrain brain, GameBot bot)
    {
        long now = GameLoop.GameLoopTime;
        if (now < _nextReachCheck) return false;
        _nextReachCheck = now + UnreachableCheckMilliseconds;
        if (AutonomousRvrDefense.IsRangedDefender(bot) || bot.TargetObject is not GameLiving target || !target.IsAlive ||
            target.Realm == bot.Realm || target is GameSiegeWeapon or GameKeepDoor || bot.IsWithinRadius(target, 250) ||
            // Only a target up on a wall or cliff (run 20 also dropped level-ground PvP targets 2-72 units apart).
            Math.Abs(target.Z - bot.Z) < 150 || !AtAKeep(target))
        {
            _reachWatch = null;
            return false;
        }
        var nav = AutonomousKeepApproachNavigation.ForRealm(PathfindingProvider.Instance, bot.CurrentRegion, bot.Realm);
        if (!nav.IsAvailable || !nav.HasNavmesh(bot.CurrentZone)) return false;
        Vector3? floor = nav.GetClosestPoint(bot.CurrentZone, new(target.X, target.Y, target.Z), 64, 64, 96, nav.DefaultFilters);
        bool reachable = floor.HasValue && Math.Abs(floor.Value.Z - target.Z) <= 96 &&
            AutonomousZoneItinerary.HasCompleteCorridor(nav, bot.CurrentZone, new(bot.X, bot.Y, bot.Z), floor.Value);
        if (reachable || _reachWatch != target)
        {
            _reachWatch = reachable ? null : target;
            _reachFailures = reachable ? 0 : 1;
            return false;
        }
        if (++_reachFailures < 2) return false;
        _ignoredPvpTargets[target] = now + UnreachableIgnoreMilliseconds;
        brain.RemoveFromAggroList(target);
        bot.StopAttack();
        bot.StopMovingOnPath();
        bot.TargetObject = null;
        ReleasePetsFrom(bot, target);
        _reachWatch = null;
        Log.Info($"AUTONOMOUS_UNREACHABLE_TARGET bot={bot.Name} id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{target.Name}\" " +
                 $"targetRealm={GlobalConstants.RealmToName(target.Realm)} heightAbove={target.Z - bot.Z} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z}");
        return true;
    }

    /// <summary>An enemy attacking this bot or a friend near it: it has a line of fire, so it can be fired back at
    /// (wall archers stand where the navmesh ray cannot reach).</summary>
    private static bool FiringOnRealm(GameBot bot, GameLiving target) =>
        (target.IsAttacking || target.IsCasting) && target.TargetObject is GameLiving victim &&
        victim.Realm == bot.Realm && (victim == bot || bot.IsWithinRadius(victim, 1000));

    // The frontier, plus the neutral raid dungeons (Darkness Falls, Summoner's Hall and the
    // dungeons leading to it), where realms meet and fight on sight.
    internal static bool IsBattleground(GameLiving living) =>
        IsInFrontier(living) || living != null && (RealmRaidNeutralEvents.IsBattleRegion(living.CurrentRegionID) ||
            BattlegroundBrackets.IsBattlegroundRegion(living.CurrentRegionID));

    // Owner 2026-10-27: during its realm's assault call a battleground bot goes for the keep instead of the field fights
    // (at Caledonia 34 of 56 bots were fighting in the field, half of them over 8,800 from the keep, and no call ever took
    // it). It still fights an enemy attacking it or a realm-mate near it, and one standing in its way.
    public const int AssaultFocusRadius = 700;

    internal static bool AssaultFocus(GameBot bot) =>
        BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) &&
        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground) &&
        AutonomousBattlegroundWave.IsCalled(bot.CurrentRegionID, bot.Realm);

    /// <summary>Owner 2026-11-28: the keep the assault call is taking, from the battleground destination.</summary>
    private AbstractGameKeep AssaultTargetKeep(GameBot bot)
    {
        string targetId = _rvrDestination?.Id;
        if (string.IsNullOrEmpty(targetId) || !targetId.StartsWith("rvr-keep-", StringComparison.Ordinal))
            return null;
        return GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID)
            .FirstOrDefault(keep => $"rvr-keep-{keep.KeepID}" == targetId);
    }

    /// <summary>
    /// Owner 2026-11-20: a bot of the frontier and of the battlegrounds picks its enemy by the same sight as the battleground hunt
    /// (<see cref="BattlegroundSees"/>: 4,000 units in the 180 degree arc ahead, 1,200 in the rest of the circle), not in a full circle of 5,000.
    /// An enemy firing at a realm-mate near the bot (<see cref="FiringOnRealm"/>) is still seen from anywhere in the search radius. Pure.
    /// </summary>
    public static bool SeesEnemy(float distance, float angleDegrees, bool firingOnRealm, bool insideAssaultKeep = false) =>
        firingOnRealm || insideAssaultKeep || BattlegroundSees(distance, angleDegrees);

    /// <summary>Owner 2026-11-28: during an assault a defender inside the target keep is eligible even beyond the
    /// 700-unit focus (the keep is much larger); outside the keep the old focus stays. Pure.</summary>
    public static bool AssaultTargetEligible(bool assaultFocus, bool insideAssaultKeep, bool firingOnRealm, float distance) =>
        !assaultFocus || insideAssaultKeep || firingOnRealm || distance <= AssaultFocusRadius;

    /// <summary>
    /// Owner 2026-11-25: the same sight, except for a hidden enemy, whose sight is <see cref="BotRvrAmbush.SeesHidden"/> and not the 800 units
    /// of the rest of the circle (a hidden enemy with Detect Hidden is seen at 1,900: the 800 cap would throw that away).
    /// Owner 2026-11-28: inside the keep being assaulted the sight is a full circle.
    /// </summary>
    internal static bool SeesEnemy(GameBot bot, GameLiving target, bool insideAssaultKeep = false) =>
        target.IsStealthed
            ? BotRvrAmbush.SeesHidden(bot, target, bot.GetDistanceTo(target), bot.GetAngle(target))
            : SeesEnemy(bot.GetDistanceTo(target), bot.GetAngle(target), FiringOnRealm(bot, target), insideAssaultKeep);

    // Called before optional upkeep and the world controller's rendezvous,
    // recovery and follow returns. Assignment/level do not restrict defense.
    // It starts real combat without replacing the bot's durable task or event.
    public bool TryEngageFrontierThreat(BotBrain brain)
    {
        using var _section = NavQueryProfile.Section("Brain.FrontierThreat");
        GameBot bot = brain?.BotBody;
        if (bot?.IsAutonomousWorldBot == true && IsBattleground(bot) && (BreakPvpStalemate(brain, bot) || BreakUnreachableTarget(brain, bot))) return false;
        bool defending = AutonomousRvrDefense.IsCommittedDefender(bot);
        bool siegeFighter = AutonomousRvrDefense.IsCommittedSiegeFighter(bot);
        GameLiving previousEngine = defending ? bot.TargetObject as GameSiegeWeapon ?? _siegeWeapon?.TargetObject as GameSiegeWeapon : null;
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup ||
            !bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active || bot.IsReturningAfterRelease ||
            // Owner 2026-11-25: a frontier casualty waiting at the keep does not start a new fight. This
            // threat scan is a brain order, so it bypassed WaitingAtFrontierKeep and a fight on the keep
            // approach pulled Finneunar and Dagenvald out. The leader fetch and CompleteFrontierPickup
            // stay in AutonomousWorldBotController.Tick; when the wait is cleared, the scan resumes.
            bot.WaitingAtFrontierKeep ||
            bot.IsOnStableMasterRoute || !IsBattleground(bot) ||
            (brain.HasAggro || bot.InCombat || bot.IsAttacking) && previousEngine == null ||
            brain.FSM.GetCurrentState()?.StateType == eFSMStateType.PASSIVE ||
            !_frontierThreat.Due(GameLoop.GameLoopTime, bot.DatabaseID) || IsSafeArea(bot)) return false;

        var nav = PathfindingProvider.Instance;
        if (!nav.IsAvailable || !nav.HasNavmesh(bot.CurrentZone)) return false;
        bool assaultFocus = !defending && AssaultFocus(bot);
        AbstractGameKeep assaultKeep = assaultFocus ? AssaultTargetKeep(bot) : null;
        bool InsideAssaultKeep(GameLiving target) =>
            assaultKeep != null && CompanionKeepChase.IsInsideOrOnWalls(assaultKeep, target);
        // Cheap rejections first (most nearby livings are friendly bots); the area lookup last
        // (IsSafeArea/GetAreasOfZone were ~64 MB per 40 s of allocations in run 11).
        // Owner 2026-11-25: a hidden enemy is not invisible: the player rule of sight applies to it (BotRvrAmbush.SeesHidden, full range
        // in the 120 degree arc ahead, half in the rest of the circle), so a stealth class on its own is seen and fought like any other.
        bool SeesHidden(GameLiving target) => BotRvrAmbush.SeesHidden(bot, target, bot.GetDistanceTo(target), bot.GetAngle(target));
        bool Eligible(GameLiving target) => target != bot && AutonomousFairplay.MayAttack(bot, target) && SeesHidden(target) && !IsIgnoredPvpTarget(target) &&
            target.ObjectState == GameObject.eObjectState.Active && target.IsAlive &&
            target.Realm != bot.Realm && target.Realm != eRealm.None && target.CurrentRegionID == bot.CurrentRegionID &&
            AutonomousRvrTargetPolicy.IsEligible(bot.Realm, target.Realm, target.IsAlive,
                target.CurrentRegionID == bot.CurrentRegionID, IsBattleground(target), IsSafeArea(target),
                GameServer.ServerRules.IsAllowedToAttack(bot, target, true));

        GameLiving[] nearby = bot.GetPlayersInRadius(TargetSearchRadius).Where(Eligible).Cast<GameLiving>()
            .Concat(bot.GetNPCsInRadius(TargetSearchRadius)
                .Where(npc => (npc is GameBot or GameSiegeWeapon ||
                    npc is GameKeepGuard && AutonomousRvrDefense.IsRangedDefender(bot) && FiringOnRealm(bot, npc) ||
                    (siegeFighter ? AutonomousRvrDefense.IsCombatant(npc) :
                        npc.Brain is IControlledBrain pet && pet.GetLivingOwner() is IGamePlayer)) && Eligible(npc)))
            .Where(target => bot.GetDistanceTo(target) <= TargetSearchRadius)
            .Where(target => SeesEnemy(bot, target, InsideAssaultKeep(target)))
            .Where(target => defending || !BotSiegeRuntime.Assigned(bot) || bot.IsWithinRadius(target, 450) && target is not GameSiegeWeapon)
            .Where(target => AssaultTargetEligible(assaultFocus, InsideAssaultKeep(target),
                FiringOnRealm(bot, target), bot.GetDistanceTo(target)))
            .OrderBy(target => target.TargetObject is GameBot friendly && friendly.Realm == bot.Realm &&
                bot.IsWithinRadius(friendly, 1000) && BotSiegeRuntime.HoldingPosition(friendly) ? 0 : 1)
            .ThenBy(bot.GetDistanceTo).ToArray();
        bool Visible(GameLiving target) => FiringOnRealm(bot, target) || nav.HasLineOfSight(bot.CurrentZone,
            new(bot.X, bot.Y, bot.Z + 48), new(target.X, target.Y, target.Z + 48), nav.BlockingDoorAvoidanceFilters);
        var visible = siegeFighter
            ? _frontierThreat.VisiblePriority(nearby.Where(AutonomousRvrDefense.IsCombatant).ToArray(),
                nearby.OfType<GameSiegeWeapon>().Cast<GameLiving>().ToArray(), Visible)
            : _frontierThreat.Visible(nearby, target => FiringOnRealm(bot, target) || nav.HasLineOfSight(bot.CurrentZone,
                new(bot.X, bot.Y, bot.Z), new(target.X, target.Y, target.Z), nav.DefaultFilters));
        // A player is always preferred over its pet (owner 2026-10-28): pets are targets only when no player is in view.
        var visibleTargets = AutonomousPetTargeting.WithoutPetsWhenPlayersPresent(visible.ToArray(), AutonomousPetTargeting.IsPlayerPet).ToArray();
        var operatorThreats=visibleTargets.Where(target=>target.IsAttacking && target.TargetObject is GameBot friendly &&
            friendly.Realm==bot.Realm && bot.IsWithinRadius(friendly,1000) && BotSiegeRuntime.HoldingPosition(friendly)).ToArray();
        GameLiving enemy = SelectDistributedRvrTarget(bot, operatorThreats.Length>0 ? operatorThreats : visibleTargets);
        if (enemy == null || !Eligible(enemy)) return false;
        if (previousEngine != null && enemy is GameSiegeWeapon) return false;

        if (defending)
        {
            // Combat wins over buying, deploying or operating a siege engine.
            // Release control without deleting the deployed equipment; normal
            // abandoned-engine reclamation remains available after combat.
            if (BotSiegeRuntime.Assigned(bot) || _siegeJobKeep != null) ReleaseSiegeJob(bot);
            _siegeNextAttempt = GameLoop.GameLoopTime + 10_000;
            if (previousEngine != null)
            {
                bot.StopAttack();
                brain.RemoveFromAggroList(previousEngine);
            }
            SetRvrStatus(bot, "Engaging keep attackers", _rvrDestination?.MonsterName ?? "Keep defense", enemy.Name);
        }

        bot.StopMovingOnPath();
        bot.StopMoving();
        bot.WakeRecoveryRest();
        bot.TargetObject = enemy;
        brain.AddToAggroList(enemy, Math.Max(100, enemy.EffectiveLevel * 12));
        if (!brain.HasAggro) return false;
        AutonomousDefensivePull.OnThreat(bot, enemy);
        if (IsBattleground(bot))
            AutonomousBattlegroundSquads.NoteCombat(bot.Group);
        AutonomousBotGroupCoordinator.MarkCombatObserved(bot.Group);
        brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
        return true;
    }
}
