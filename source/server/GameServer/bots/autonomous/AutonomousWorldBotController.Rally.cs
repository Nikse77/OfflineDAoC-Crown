using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS.Keeps;

namespace DOL.GS;

public sealed partial class AutonomousWorldBotController
{
    private string _physicalRallyKey;
    private Vector3? _physicalRallyPost;
    private long _nextRallyProjection;

    private string _musterKey;
    // Owner 2026-12-08: the group's place on the spiral of a raid leg's muster, for the leg it was computed for.
    private string _raidLegPostKey;
    private Vector3 _raidLegPost;
    // A group this near a raid leg's muster heads for its own place on the spiral instead of the muster's centre.
    private const float RaidLegPostApproach = 4000f;
    private const float RaidLegPostReached = 120f;
    private Vector3? _musterPost;

    /// <summary>
    /// Staged assault, first stage: an attacker gathers at a reserved post around its realm's portal
    /// outpost in the target frontier (else its border keep) until the army's march order. Warbands used to walk
    /// into the enemy frontier one at a time and were picked off before the siege camp filled.
    /// </summary>
    /// <summary>The shortest time between two muster posts being resolved, across all bots.</summary>
    public const long MusterPostSpacingMilliseconds = 1_000;

    private static long _nextMusterPostResolve;

    /// <summary>A proven muster post is reused by every bot with the same keep, realm and slot for this long.</summary>
    public const long MusterPostMemoryMilliseconds = 10 * 60_000;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ushort, int, int, eRealm, int), (Vector3? Post, long Tick)>
        MusterPosts = new();

    public static void RememberMusterPost((ushort, int, int, eRealm, int) key, Vector3? post, long now) => MusterPosts[key] = (post, now);

    /// <summary>The group's post when it was remembered (or renewed) within the memory window.</summary>
    public static bool TryRecallMusterPost((ushort, int, int, eRealm, int) key, long now, out (Vector3? Post, long Tick) known) =>
        MusterPosts.TryGetValue(key, out known) && now - known.Tick < MusterPostMemoryMilliseconds;

    private static bool MayResolveMusterPost(long now)
    {
        long next = System.Threading.Interlocked.Read(ref _nextMusterPostResolve);
        return now >= next &&
            System.Threading.Interlocked.CompareExchange(ref _nextMusterPostResolve, now + MusterPostSpacingMilliseconds, next) == next;
    }

    /// <summary>A member counts as present at the muster when its leader stands on the group's post and it is this near its leader.</summary>
    public const int MusterFollowerRadius = 600;

    /// <summary>
    /// Owner 2026-11-09: a leader that has not come closer to its group's muster post for this long is put on the post (MoveTo), so
    /// the group, which follows it, can be counted.
    /// </summary>
    public const long MusterSnapAfterMilliseconds = 90_000;

    /// <summary>Progress toward the post that restarts the stall clock.</summary>
    public const int MusterProgressUnits = 48;

    /// <summary>Whether a leader that is not on its muster post has stalled long enough to be put there. Pure.</summary>
    public static bool ShouldSnapToMusterPost(float distanceToPost, long stalledMilliseconds, bool inCombat) =>
        !inCombat && distanceToPost > 160 && stalledMilliseconds >= MusterSnapAfterMilliseconds;

    /// <summary>
    /// The snap is a local recovery, not a travel shortcut: a leader 100,000 units away is simply travelling, and
    /// moving it alone would split the group (owner 2026-11-23, the Tadelron muster: the leader at the post, seven
    /// members left 100,000 units away in Mount Collory). The leader must be within this distance of the post and
    /// the living members within <see cref="MusterSnapGroupRadius"/> of it, all out of combat.
    /// </summary>
    public const float MusterSnapMaxDistance = 2_500f;
    public const float MusterSnapGroupRadius = 1_500f;

    /// <summary>
    /// The complete snap decision: the base stall, a short distance to the post, and a group that is together and
    /// free to be moved. When this is false the leader keeps walking; the route recovery, the member stall and the
    /// muster extension own the problem.
    /// </summary>
    public static bool ShouldSnapGroupToMusterPost(float distanceToPost, float groupSpread, bool groupFree,
        long stalledMilliseconds, bool inCombat) =>
        ShouldSnapToMusterPost(distanceToPost, stalledMilliseconds, inCombat) &&
        distanceToPost <= MusterSnapMaxDistance &&
        groupSpread <= MusterSnapGroupRadius &&
        groupFree;

    /// <summary>
    /// The distance a bot reports toward its muster post, so the straggler sweep sees it arrive or approach: infinity while it is in
    /// another region (coordinates of different maps cannot be compared).
    /// </summary>
    public static double MusterDistance(bool inMusterRegion, Vector3 position, Vector3 post) =>
        inMusterRegion ? Vector3.Distance(position, post) : double.PositiveInfinity;

    private float _musterBestDistance = float.MaxValue;
    private long _musterProgressTick;

    private bool TrySnapToMusterPost(GameBot bot, Vector3 post, float distance, string keepName)
    {
        _musterProgressTick = GameLoop.GameLoopTime; // one attempt per stall period, whatever the outcome
        int oldX = bot.X, oldY = bot.Y, oldZ = bot.Z;
        bot.StopMovingOnPath();
        bot.StopMoving();
        if (!bot.MoveTo(bot.CurrentRegionID, (int)Math.Round(post.X), (int)Math.Round(post.Y), (int)Math.Round(post.Z), bot.Heading))
            return false;
        bot.TryConsumeAutonomousPathFailure(out _, out _);
        bot.ForcePathReplot();
        ResetRouteOrderState();
        _musterBestDistance = float.MaxValue;
        AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);

        // Owner 2026-11-23: the snap moves the whole group. Moving only the leader split Tadelron's party: the
        // leader stood on the post and seven members stayed 100,000 units away in Mount Collory (1/8 at the muster).
        int moved = 1;
        int failed = 0;
        if (bot.Group != null)
        {
            foreach (GameBot member in bot.Group.GetMembersInTheGroup().OfType<GameBot>()
                         .Where(member => member != bot && member.IsAutonomousWorldBot && member.IsAlive).ToArray())
            {
                if (member.CurrentRegionID != bot.CurrentRegionID ||
                    member.InCombat || member.IsAttacking || member.IsCasting ||
                    (member.Brain as BotBrain)?.HasAggro == true)
                {
                    failed++;
                    continue;
                }

                member.StopMovingOnPath();
                member.StopMoving();
                if (!member.MoveTo(member.CurrentRegionID, (int)Math.Round(post.X), (int)Math.Round(post.Y),
                        (int)Math.Round(post.Z), member.Heading))
                {
                    failed++;
                    continue;
                }

                member.TryConsumeAutonomousPathFailure(out _, out _);
                AutonomousStuckWatchdog.MarkProgress(member, eAutonomousProgressKind.Recovery);
                member.MarkAutonomousStateDirty();
                AutonomousBotStatusPersistence.Queue(member);
                moved++;
            }
        }

        Log.Info($"AUTONOMOUS_MUSTER_SNAP bot=\"{bot.Name}\" id={bot.DatabaseID} keep=\"{keepName}\" group=\"{bot.Group?.LivingLeader?.Name ?? bot.Name}\" " +
                 $"region={bot.CurrentRegionID} from={oldX},{oldY},{oldZ} to={bot.X},{bot.Y},{bot.Z} distance={(int)distance} " +
                 $"membersMoved={moved} membersFailed={failed} activity=\"{bot.PersistentRecord?.CurrentGoal}\"");
        return true;
    }

    private bool HandleSiegeMuster(GameBot bot, string forceId, AutonomousRvrEventLayer.RallyOrder order)
    {
        if (bot.Realm != order.Attacker) return false;
        // Owner 2026-12-08: the army musters around its placeholder outside the portal keep (or the border keep at home).
        // Owner 2026-12-11 (dragon raid, C3): a raid on a boss names its own muster site.
        ArmyMusterPoints.Site site = order.MusterSite ?? ArmyMusterPoints.OpeningSite(bot.Realm, _rvrDestination.RegionId);
        if (site == null) return false;
        var home = new AutonomousRvrStaging.BorderKeep(site.Region, ArmyMusterPoints.Position(site), site.Name);
        var members = bot.Group?.GetMembersInTheGroup().OfType<GameBot>().OrderBy(member => member.DatabaseID).ToArray() ?? [bot];
        int memberIndex = Array.IndexOf(members, bot);
        if (memberIndex < 0 || memberIndex >= order.Slots.Length) return true;
        // Owner 2026-11-09: one post per GROUP (the post of its first slot), proven once and reused by every bot with the same keep,
        // realm and slot for ten minutes. Only the leader (or a bot without a leader here) walks to it; the members follow their
        // leader, and count as present when the leader stands on the post and they are near it - not each on a point of its own.
        // Owner 2026-12-08: the group's place on the tight muster spiral (0, 1, 2, ...), no longer the first slot of its block.
        int groupSlot = order.MusterIndex;
        string key = $"{order.TargetId}:{forceId}:{groupSlot}";
        if (_musterKey != key)
        {
            _musterKey = key;
            _musterPost = null;
            _musterBestDistance = float.MaxValue;
            _musterProgressTick = GameLoop.GameLoopTime;
        }
        Region region = WorldMgr.GetRegion(home.RegionId);
        long now = GameLoop.GameLoopTime;
        (ushort, int, int, eRealm, int) postKey = (home.RegionId, (int)home.Position.X, (int)home.Position.Y, bot.Realm, groupSlot);
        bool postKnown = TryRecallMusterPost(postKey, now, out var knownPost);

        GameBot leader = _groupDirective?.Leader;
        // Owner 2026-11-26: every member of a dynamic party follows its living leader to the muster, also when the two are still in
        // different regions. Only the leader takes the group post on its own; the member's attendance is reported when it is there.
        bool follower = _groupDirective?.IsDynamic == true && leader != null && leader != bot && leader.IsAlive;
        if (follower)
        {
            Vector3 groupPost = postKnown ? knownPost.Post ?? home.Position : home.Position;
            bool leaderOnPost = postKnown &&
                Vector3.DistanceSquared(new(leader.X, leader.Y, leader.Z), groupPost) <= 160 * 160;
            bool beside = Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), new(leader.X, leader.Y, leader.Z)) <=
                          MusterFollowerRadius * MusterFollowerRadius;
            bool present = leaderOnPost && beside;
            AutonomousRvrEventLayer.ReportTravel(order.TargetId, forceId, bot.DatabaseID,
                MusterDistance(bot.CurrentRegionID == home.RegionId, new(bot.X, bot.Y, bot.Z), groupPost), present, now, bot);
            AutonomousRvrEventLayer.ReportMusterAttendance(order.TargetId, forceId, bot.DatabaseID,
                present && bot.IsAlive && !bot.InCombat && (bot.Brain as BotBrain)?.HasAggro != true, now, bot, groupPost);
            FollowDynamicGroupLeader(bot, _groupDirective);
            if (present)
            {
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
                SetRvrStatus(bot, $"Mustering at {home.Name}", order.TargetId,
                    "With its leader at the realm's army muster; it marches on the keep together once enough have assembled");
            }
            else
                SetRvrStatus(bot, $"Joining the muster at {home.Name}", order.TargetId,
                    "Following its leader to the army's muster at the border keep before the march on the siege target");
            return true;
        }

        // Owner 2026-11-26: the group leader holds for its members on the way to the muster with the same 600/300 rule as every
        // group travel; the members follow it instead of arriving one by one.
        if (_groupDirective?.IsDynamic == true && _groupDirective.Leader == bot &&
            HoldForOwnGroup(bot, home.Name, order.TargetId, eAutonomousObjectiveKind.RvR, "the realm muster"))
            return true;
        // Owner 2026-11-09: a muster post costs 0.5-1.7 s to prove, and a delay of up to a minute is fine: one post is resolved per
        // second across the server; until its turn the bot walks to the keep and is not counted.
        bool postDeferred = false;
        if (!_musterPost.HasValue && region != null && postKnown)
            _musterPost = knownPost.Post;
        else if (!_musterPost.HasValue && region != null && !MayResolveMusterPost(now))
            postDeferred = true;
        else if (!_musterPost.HasValue && region != null)
        {
            // Owner 2026-12-08: a tight spiral round the muster placeholder; posts at least 208 units apart, so groups never overlap.
            var raw = ArmyMusterPoints.SpiralPost(home.Position, groupSlot);
            Zone zone = region.GetZone((int)raw.X, (int)raw.Y);
            var nav = PathfindingProvider.Instance;
            Vector3? floor = zone != null && nav.IsAvailable && nav.HasNavmesh(zone)
                ? nav.GetClosestPoint(zone, raw, 64, 64, 800, nav.DefaultFilters) : raw;
            // Owner 2026-11-04: the nearest floor may be a piece of mesh with no way in; keep only a post the army can reach.
            Vector3 wanted = floor ?? home.Position;
            Zone homeZone = region.GetZone((int)home.Position.X, (int)home.Position.Y);
            string previousScope = NavQueryProfile.Enter("MusterPost"); // diagnostics only (2026-11-09)
            try { _musterPost = AutonomousReachablePost.ResolveFromBorders(nav, region, homeZone, bot.Realm, home.Position, wanted); }
            finally { NavQueryProfile.Leave(previousScope); }
        }
        // The walking leader keeps its post remembered every turn: its members count as present only while the post is known, and
        // a muster that takes longer than the memory (groups arrive one by one through the frontier transport) lost them all.
        if (region != null && !postDeferred) RememberMusterPost(postKey, _musterPost, now);
        Vector3 post = _musterPost ?? home.Position;
        bool atPost = !postDeferred && bot.CurrentRegionID == home.RegionId &&
            Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), post) <= 160 * 160;
        AutonomousRvrEventLayer.ReportTravel(order.TargetId, forceId, bot.DatabaseID,
            MusterDistance(bot.CurrentRegionID == home.RegionId, new(bot.X, bot.Y, bot.Z), post), atPost, now, bot);
        AutonomousRvrEventLayer.ReportMusterAttendance(order.TargetId, forceId, bot.DatabaseID,
            atPost && bot.IsAlive && !bot.InCombat && (bot.Brain as BotBrain)?.HasAggro != true, now, bot, post);
        if (!postDeferred && _musterPost.HasValue && bot.IsAlive && bot.CurrentRegionID == home.RegionId)
        {
            float distanceToPost = Vector3.Distance(new(bot.X, bot.Y, bot.Z), post);
            if (atPost || distanceToPost < _musterBestDistance - MusterProgressUnits)
            {
                _musterBestDistance = distanceToPost;
                _musterProgressTick = now;
            }
            bool leaderInCombat = bot.InCombat || (bot.Brain as BotBrain)?.HasAggro == true;
            if (!atPost && ShouldSnapToMusterPost(distanceToPost, now - _musterProgressTick, leaderInCombat))
            {
                // Owner 2026-11-23: the snap is a local recovery of the whole group, never a lone leader pulled
                // from 100,000 units away. A far or separated group keeps travelling; the member stall, the route
                // recovery and the muster extension own it.
                bool playerLed = bot.IsPlayerLedGroup || bot.Group?.GetPlayersInTheGroup().Count > 0;
                var groupMembers = bot.Group?.GetMembersInTheGroup().OfType<GameBot>()
                    .Where(member => member.IsAutonomousWorldBot && member.IsAlive).ToList() ?? new List<GameBot>();
                if (!groupMembers.Contains(bot))
                    groupMembers.Add(bot);
                bool sameRegion = groupMembers.All(member => member.CurrentRegionID == bot.CurrentRegionID);
                float groupSpread = groupMembers.Where(member => member != bot)
                    .Select(member => Vector3.Distance(new(member.X, member.Y, member.Z),
                        new(bot.X, bot.Y, bot.Z))).DefaultIfEmpty(0f).Max();
                bool groupFree = groupMembers.All(member => !member.InCombat && !member.IsAttacking &&
                    !member.IsCasting && (member.Brain as BotBrain)?.HasAggro != true);
                if (!playerLed && ShouldSnapGroupToMusterPost(distanceToPost, groupSpread,
                        groupFree && sameRegion, now - _musterProgressTick, leaderInCombat) &&
                    TrySnapToMusterPost(bot, post, distanceToPost, home.Name))
                    return true;
            }
        }
        if (atPost)
        {
            bot.StopMovingOnPath();
            bot.StopMoving();
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
            SetRvrStatus(bot, $"Mustering at {home.Name}", order.TargetId,
                "Gathering with the realm's army; it marches on the keep together once enough have assembled");
            return true;
        }
        // Owner 2026-12-11 (dragon raid C3b, every muster): in the muster's region a group leader (or a bot alone) takes a town
        // teleporter or a border-keep apprentice when that clearly beats walking; before, the walk inside one region never tried
        // one (Castle Sauvage to Yarley's Farm is about 295,000 units). Another region already tries them (TravelAcrossRegions).
        if (TryTownTeleportToMuster(bot, home, post)) return true;
        // A plain point, not the target keep's id: with "rvr-keep-N" the walk took the keep-assault
        // approach planner (gates of a keep in another region) and nobody reached the muster (run 10).
        TravelRvrObjective(bot, _rvrDestination with { Id = $"rvr-muster-{home.RegionId}", RegionId = home.RegionId,
            X = (int)post.X, Y = (int)post.Y, Z = (int)post.Z });
        // Abroad, the frontier transport's own status (medallion, boarding) stays visible.
        if (bot.CurrentRegionID == home.RegionId)
            SetRvrStatus(bot, $"Joining the muster at {home.Name}", order.TargetId,
                "Walking to the army's muster at the border keep before the march on the siege target");
        return true;
    }

    /// <summary>
    /// Owner 2026-12-11 (dragon raid C3b): the town-teleporter try on the way to a muster in the bot's own region. The usual rules
    /// apply (TryTownTeleport: own realm, the leader of an assembled group only, never in combat or with a relic, a clear saving).
    /// </summary>
    private bool TryTownTeleportToMuster(GameBot bot, AutonomousRvrStaging.BorderKeep home, Vector3 post)
    {
        if (!MusterTriesTownTeleport(bot.CurrentRegionID == home.RegionId))
            return false;
        float distance = Vector3.Distance(new(bot.X, bot.Y, bot.Z), post);
        return TryTownTeleport(bot, home.RegionId, post, MusterWalkSeconds(distance, (int)bot.MaxSpeed));
    }

    /// <summary>A muster in the bot's own region tries the town teleporters here; one in another region tries them on the region crossing. Pure.</summary>
    public static bool MusterTriesTownTeleport(bool sameRegion) => sameRegion;

    /// <summary>The on-foot estimate to the muster post, as the stable routes count it (at least 150 units a second). Pure.</summary>
    public static double MusterWalkSeconds(float distance, int maxSpeed) => distance / (double)Math.Max(150, maxSpeed);

    private bool HandleSiegeRally(GameBot bot, string forceId, AutonomousRvrEventLayer.RallyOrder order)
    {
        // Only an attacking army receives a rally order; defenders and the third realm are patrol plans now.
        if (bot.Realm != order.Attacker) return true;
        // Owner 2026-12-08: before the army marches, the leader of an event group fetches its released members waiting at a
        // frontier keep, with the party behind it, as an ordinary RvR party does (TryFetchReleasedMember). Event groups never
        // reached that step: on 2026-12-08 Rosoislyn waited 3,000 units from her leader Cederisred, the leader's frontier
        // transport was refused for her ("released-member-waiting") and the relic raid failed its muster at 10 of 11 groups.
        // Once the march order is given, nobody leaves the army.
        if (IsLivingLeader(bot) && !AutonomousRvrEventLayer.ArmyHasMarched(order.TargetId) &&
            !AutonomousGroupCombat.AnyHoldsGroup(bot.Group.GetMembersInTheGroup().OfType<GameBot>(), bot, GameLoop.GameLoopTime) &&
            TryFetchReleasedMember(bot, out CampDestination musterFetch, waitingOnly: true))
        {
            SetRvrStatus(bot, "Fetching a released comrade before the march", musterFetch.MonsterName,
                "The army has not marched yet; the party goes for its comrade waiting at the frontier keep");
            if (TryRvrGroupTravel(bot, musterFetch)) return true;
            return TravelRvrObjective(bot, musterFetch);
        }
        // Owner 2026-12-07: a raid leg (a march or a muster at any point) replaces the siege camp.
        if (order.Leg != null) return HandleRaidLeg(bot, forceId, order);
        // The muster is the realm's portal outpost inside the target's frontier, so roamers already
        // there gather with the army too (see AutonomousRvrStaging.TryGetSiegeMuster).
        if (order.HomeMuster && HandleSiegeMuster(bot, forceId, order)) return true;
        var keep = GetRallyKeep(order.TargetId);
        if (keep == null) return true;

        // A rally order can arrive before KeepPlan has committed a destination to
        // _rvrDestination. The order carries the keep id, so resolve it directly
        // instead of dereferencing a null patrol destination (2026-12-03 NRE).
        if (_rvrDestination?.Id != order.TargetId)
        {
            _rvrDestination = new CampDestination(order.TargetId, keep.Name, keep.Name, keep.Region,
                keep.X, keep.Y, keep.Z, 1, false, true);
            _rvrSharedEvent = true;
        }
        if (TryMarchWithArmy(bot, MarchPoint.Of(keep, order.RaidId != null), order.TargetId)) return true;
        // A distant responder must use the same bounded, retained keep route.
        // Do not run a fresh full-country reachability test for every rally slot.
        if (bot.CurrentRegionID == keep.Region &&
            Vector2.DistanceSquared(new(bot.X,bot.Y),new(keep.X,keep.Y)) > 11_500 * 11_500)
        {
            // Owner 2026-11-26: any follower of a dynamic party (attacker, defender or third realm) follows its group leader; only
            // the leader, or a solo responder, owns the direct keep road.
            if (_groupDirective?.IsDynamic == true && _groupDirective.Leader is { IsAlive: true } distantLeader && distantLeader != bot)
                return FollowDynamicGroupLeader(bot, _groupDirective);
            FollowKeepTravel(bot, _rvrDestination);
            return true;
        }
        bool operatorBot = _groupDirective?.IsDynamic != true || _groupDirective.Leader == bot;
        // Equipment procurement belongs to the bounded per-keep job pool.
        // Do not send every arriving leader (and their followers) shopping.
        bot.TempProperties.RemoveProperty("RvrSupplying");
        if (operatorBot && bot.CurrentRegionID != keep.Region && TryFrontierTransport(bot,_rvrDestination)) return true;
        GameBot leader = _groupDirective?.Leader;
        if (leader != null && leader != bot && leader.IsAlive)
        {
            if (bot.CurrentRegionID != keep.Region && TryFrontierTransport(bot,_rvrDestination)) return true;
            if (leader.CurrentRegionID != keep.Region ||
                Vector2.Distance(new(leader.X,leader.Y),new(keep.X,keep.Y)) > AutonomousRvrRally.CampRadius+2500)
                return FollowDynamicGroupLeader(bot,_groupDirective);
        }
        if (operatorBot && _groupDirective?.IsDynamic == true &&
            (bot.CurrentRegionID != keep.Region || Vector2.Distance(new(bot.X,bot.Y),new(keep.X,keep.Y)) > AutonomousRvrRally.CampRadius+2500) &&
            !AutonomousBotGroupCoordinator.IsCohesive(_groupDirective))
        {
            bot.StopMovingOnPath(); bot.StopMoving();
            SetRvrStatus(bot,"Regrouping en route to rally",keep.Name,"Waiting for nearby warband members before continuing together");
            return true;
        }
        var members = bot.Group?.GetMembersInTheGroup().OfType<GameBot>().OrderBy(member => member.DatabaseID).ToArray() ?? [bot];
        int memberIndex = Array.IndexOf(members, bot);
        if (memberIndex < 0 || memberIndex >= order.Slots.Length) return true;
        string key = $"{order.TargetId}:{forceId}:{order.Slots[memberIndex]}";
        if (_physicalRallyKey != key)
        {
            _physicalRallyKey = key;
            _physicalRallyPost = null;
            _nextRallyProjection = 0;
        }
        long now = GameLoop.GameLoopTime;
        if (!_physicalRallyPost.HasValue && now >= _nextRallyProjection)
        {
            _nextRallyProjection = now + 15_000;
            if (AutonomousRvrRally.TryPost(bot, keep, order, memberIndex, out Vector3 point))
                _physicalRallyPost = point;
        }
        if (!_physicalRallyPost.HasValue)
        {
            // Run 19: 27 of 64 Hibernian attackers stood still at Odin's Gate, beside the marching column on the same
            // navmesh, because the full corridor check to a post 10-11k away failed. Keep closing in on the keep's
            // retained route (as distant responders do) and retry the post every 15 s; never stand idle.
            // Owner 2026-11-26: any follower of a dynamic party follows its group leader here; only the leader, or a solo
            // responder, walks the keep road.
            if (_groupDirective?.IsDynamic == true && _groupDirective.Leader is { IsAlive: true } noPostLeader && noPostLeader != bot)
                return FollowDynamicGroupLeader(bot, _groupDirective);
            FollowKeepTravel(bot, _rvrDestination);
            SetRvrStatus(bot, "Closing on the rally", keep.Name,
                "No validated rally post yet; walking the keep route and retrying (not counted as present)");
            return true;
        }
        Vector3 post = _physicalRallyPost.Value;
        bool atPost = bot.CurrentRegionID == keep.Region &&
            Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), post) <= AutonomousRvrRally.ArrivalRadius * AutonomousRvrRally.ArrivalRadius;
        // Different regions have unrelated coordinates; use a large sentinel
        // until the actual approach starts instead of rewarding a wrong map.
        AutonomousRvrEventLayer.ReportTravel(order.TargetId, forceId, bot.DatabaseID,
            bot.CurrentRegionID == keep.Region ? Vector3.Distance(new(bot.X, bot.Y, bot.Z), post) : double.PositiveInfinity,
            atPost, now, bot);
        if (atPost)
        {
            bot.StopMovingOnPath();
            bot.StopMoving();
        }
        AutonomousRvrEventLayer.ReportAttendance(order.TargetId, forceId, bot.Realm, bot.DatabaseID,
            atPost && bot.IsAlive && !bot.InCombat && (bot.Brain as BotBrain)?.HasAggro != true, now, bot, post);
        if (atPost)
        {
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
            SetRvrStatus(bot, "Holding siege rally", keep.Name,
                $"Holding the realm's separated defensive camp; attackers advance when their recruited force is ready after at least three minutes; " +
                $"no enemy attendance requirement; preparation deadline in {Math.Max(0, (int)Math.Ceiling(TimeSpan.FromMilliseconds(order.RemainingMilliseconds).TotalMinutes))}m " +
                $"({(keep.IsRelic ? 192 : 128)} cap per realm; actual fighting can start the battle earlier)");
            return true;
        }

        var destination = _rvrDestination with { X = (int)post.X, Y = (int)post.Y, Z = (int)post.Z };
        if (bot.CurrentRegionID != keep.Region)
            TravelRvrObjective(bot, destination);
        else
        {
            // Keep the outbound warband around its leader until close to the
            // siege camp, then let each member settle into its reserved post.
            if (leader != null && leader != bot && leader.IsAlive && leader.CurrentRegionID == bot.CurrentRegionID &&
                Vector3.DistanceSquared(new(leader.X, leader.Y, leader.Z), post) > 2200 * 2200)
                FollowDynamicGroupLeader(bot, _groupDirective);
            else IssueVariedRvrPath(bot, post);
        }
        SetRvrStatus(bot, "Traveling to siege rally", keep.Name,
            "Joining this realm's separate rally camp outside the keep");
        return true;
    }

    /// <summary>
    /// Owner 2026-12-07 (relic raid, C4d): a raid leg. A march leg walks in the army column behind the march leader; a muster
    /// leg (or a march with no column here yet) brings the group to the point, where its members wait and report attendance.
    /// </summary>
    /// <summary>
    /// Owner 2026-12-08: at a raid leg's muster (outside the relic keep, at home) each group stands at its own place on the tight
    /// spiral round the muster placeholder: the leader walks to it, the members keep with their leader. Before, every bot stopped
    /// wherever it came within 600 units of the centre.
    /// </summary>
    private bool HandleRaidLegPost(GameBot bot, AutonomousRvrEventLayer.RaidLeg leg, string legId, int musterIndex)
    {
        if (_groupDirective?.IsDynamic == true && _groupDirective.Leader is { IsAlive: true } groupLeader && groupLeader != bot)
        {
            FollowDynamicGroupLeader(bot, _groupDirective);
            SetRvrStatus(bot, "Raid muster", leg.Name, "With its leader at the group's place round the raid muster");
            return true;
        }
        string key = $"{legId}:{musterIndex}:{leg.Region}:{leg.X},{leg.Y}";
        if (_raidLegPostKey != key)
        {
            _raidLegPostKey = key;
            Vector3 center = new(leg.X, leg.Y, leg.Z);
            Vector3 raw = ArmyMusterPoints.SpiralPost(center, musterIndex);
            Zone zone = bot.CurrentRegion?.GetZone((int)raw.X, (int)raw.Y);
            var nav = PathfindingProvider.Instance;
            Vector3 floor = zone != null && nav.IsAvailable && nav.HasNavmesh(zone)
                ? nav.GetClosestPoint(zone, raw, 64, 64, 800, nav.DefaultFilters) ?? raw : raw;
            _raidLegPost = AutonomousReachablePost.Resolve(nav, zone, center, floor);
        }
        if (Vector2.Distance(new(bot.X, bot.Y), new(_raidLegPost.X, _raidLegPost.Y)) <= RaidLegPostReached)
        {
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetRvrStatus(bot, "Raid muster", leg.Name, "At the group's place round the raid muster; waiting for the raid's next order");
            return true;
        }
        IssuePath(bot, _raidLegPost);
        SetRvrStatus(bot, "Raid: going to the group's place at the muster", leg.Name,
            $"{(int)Vector2.Distance(new(bot.X, bot.Y), new(_raidLegPost.X, _raidLegPost.Y))} units to go");
        return true;
    }

    /// <summary>The id of the current raid leg that is walked to its exact point, or null (owner 2026-12-12).</summary>
    private string _raidLegExactPoint;

    /// <summary>The leg whose unreachable point was already logged by this bot (one line per leg).</summary>
    private string _raidLegPointLogged;

    /// <summary>Owner 2026-12-13: the current exact leg must go to its point, never to the keep rings (dragon lair).</summary>
    private bool _raidLegNoKeepApproach;

    private bool HandleRaidLeg(GameBot bot, string forceId, AutonomousRvrEventLayer.RallyOrder order)
    {
        AutonomousRvrEventLayer.RaidLeg leg = order.Leg;
        // Owner 2026-12-08: a fallen relic is taken by the first bot of the raid to reach it (any within 600 units goes for it).
        if (RelicRaid.FallenRelic(bot) is { } fallen && fallen.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(fallen, 600))
        {
            if (!bot.IsWithinRadius(fallen, WorldMgr.INTERACT_DISTANCE))
                IssuePath(bot, new(fallen.X, fallen.Y, fallen.Z));
            else
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                fallen.TryPickup(bot);
            }
            SetRvrStatus(bot, "Taking up the relic", fallen.Name, "Chosen by the raid to carry it");
            return true;
        }
        string legId = $"raid-leg-{order.TargetId}-{leg.Sequence}";
        if (_rvrDestination?.Id != legId || _rvrDestination.RegionId != leg.Region || _rvrDestination.X != leg.X || _rvrDestination.Y != leg.Y)
        {
            _rvrDestination = new CampDestination(legId, leg.Name, leg.Name, leg.Region, leg.X, leg.Y, leg.Z, 1, false, true);
            _rvrSharedEvent = true;
        }
        // Owner 2026-12-12: a leg that does not end at a keep is walked to its placeholder's own point (TryResolveKeepTravelApproach).
        _raidLegExactPoint = AutonomousRvrEventLayer.GoesToExactPoint(leg) ? legId : null;
        _raidLegNoKeepApproach = leg.NoKeepApproach;
        // Owner 2026-12-11 (dragon raid, C3): on an engage leg the army attacks the boss; away from it, it travels as on any leg.
        if (leg.Kind == AutonomousRvrEventLayer.RaidLegKind.Engage && TryEngageRaidBoss(bot, leg)) return true;
        var point = new MarchPoint(leg.Name, leg.Region, leg.X, leg.Y, leg.Z, null,
            leg.ArrivalRadius, true);
        // Owner 2026-12-13: an engage leg far from the boss walks with the army to the boss point;
        // near it, TryEngageRaidBoss above takes over. Relic raid legs are March/Muster, so they are unchanged.
        if ((leg.Kind == AutonomousRvrEventLayer.RaidLegKind.March ||
             leg.Kind == AutonomousRvrEventLayer.RaidLegKind.Engage) &&
            TryMarchWithArmy(bot, point, order.TargetId)) return true;
        bool sameRegion = bot.CurrentRegionID == leg.Region;
        float distance = sameRegion ? Vector2.Distance(new(bot.X, bot.Y), new(leg.X, leg.Y)) : float.MaxValue;
        // Owner 2026-12-07 (C5a): on the leg to the home shrine the relic carrier walks onto the pad itself.
        // Owner 2026-12-09: height included, as the deposit measures it (a pad above the stairs).
        float padDistance = sameRegion ? Vector3.Distance(new(bot.X, bot.Y, bot.Z), new(leg.X, leg.Y, leg.Z)) : float.MaxValue;
        if (leg.CarrierToPoint && AutonomousRvrEventLayer.CarrierWalksOnToPad(sameRegion, padDistance) && GameRelic.IsPlayerCarryingRelic(bot))
        {
            IssuePath(bot, new(leg.X, leg.Y, leg.Z));
            SetRvrStatus(bot, "Carrying the relic to the home shrine", leg.Name, $"{(int)padDistance} units to go");
            return true;
        }
        bool atPoint = AutonomousRvrEventLayer.IsAtRaidLeg(sameRegion, distance, leg.Kind, leg.ArrivalRadius);
        if (leg.Kind == AutonomousRvrEventLayer.RaidLegKind.Muster)
            AutonomousRvrEventLayer.ReportRaidLegAttendance(order.TargetId, forceId, bot, atPoint, GameLoop.GameLoopTime);
        if (leg.Kind == AutonomousRvrEventLayer.RaidLegKind.Muster && sameRegion && distance <= RaidLegPostApproach)
            return HandleRaidLegPost(bot, leg, legId, order.MusterIndex);
        if (atPoint)
        {
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetRvrStatus(bot, leg.Kind == AutonomousRvrEventLayer.RaidLegKind.Muster ? "Raid muster" : "Raid march: arrived",
                leg.Name, "Waiting for the raid's next order");
            return true;
        }
        if (_groupDirective?.IsDynamic == true && _groupDirective.Leader is { IsAlive: true } groupLeader && groupLeader != bot)
            return FollowDynamicGroupLeader(bot, _groupDirective);
        if (!sameRegion && TryFrontierTransport(bot, _rvrDestination)) return true;
        FollowKeepTravel(bot, _rvrDestination);
        SetRvrStatus(bot, "Raid: travelling to the next point", leg.Name, $"{(sameRegion ? (int)distance : 0)} units to go");
        return true;
    }

    /// <summary>
    /// Owner 2026-12-11 (dragon raid, C3): a raid bot near the engage leg's boss takes it as its target when it fights nothing
    /// else (as a marcher helps the column), or holds there while it fights; true when the turn is used. Far from the boss it
    /// returns false and travels with the leg.
    /// </summary>
    private bool TryEngageRaidBoss(GameBot bot, AutonomousRvrEventLayer.RaidLeg leg)
    {
        GameLiving boss = leg.Follow;
        if (boss == null || !boss.IsAlive || boss.ObjectState != GameObject.eObjectState.Active)
        {
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetRvrStatus(bot, "Raid: the target is gone", leg.Name, "Waiting for the raid's next order");
            return true;
        }
        bool sameRegion = bot.CurrentRegionID == boss.CurrentRegionID;
        float distance = sameRegion ? Vector2.Distance(new(bot.X, bot.Y), new(boss.X, boss.Y)) : float.MaxValue;
        if (!sameRegion || distance > AutonomousRvrEventLayer.RaidEngageRadius || bot.Brain is not BotBrain brain)
            return false;
        // Owner 2026-12-14 (BossFightMode): a caster or healer first walks to its place around the boss (at most 20 s),
        // then fights from there.
        if (BossFightMode.PlaceToWalk(bot, GameLoop.GameLoopTime) is { } place)
        {
            IssuePath(bot, place);
            SetRvrStatus(bot, "Raid: taking position", boss.Name, "Spreading out around the target before fighting");
            return true;
        }
        // Owner 2026-12-15: in the 17:24 dragon raid the melee attacked while the casters and healers were still walking to their places,
        // and the dragon struck them on the way. Nobody attacks before they stand in their places (at most 20 s), unless the boss fights.
        if (BossFightMode.StillPositioning(boss as GameNPC, GameLoop.GameLoopTime))
        {
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetRvrStatus(bot, "Raid: waiting for the casters to take position", boss.Name,
                "The army attacks once its casters and healers stand in their places");
            return true;
        }
        if (AutonomousRvrEventLayer.EngagesRaidBoss(sameRegion, distance, GameServer.ServerRules.IsAllowedToAttack(bot, boss, true),
                brain.HasAggro))
        {
            bot.TargetObject = boss;
            brain.AddToAggroList(boss, Math.Max(100, boss.EffectiveLevel * 12));
            // Owner 2026-12-15: SetCurrentState runs the aggro exit even for the same state, which clears the target just set.
            // A pet owner whose pet fights alone stays in the aggro state (its aggro list holds the pet's enemy, HasAggro is
            // false), so the engage would be cleared on every tick.
            if (brain.FSM.GetCurrentState()?.StateType != eFSMStateType.AGGRO)
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            SetRvrStatus(bot, "Raid: attacking", boss.Name, "The raid's army fights its target");
            return true;
        }
        SetRvrStatus(bot, "Raid: at the target", boss.Name, brain.HasAggro
            ? "Fighting what stands in the way first"
            : "The target cannot be attacked now; waiting beside it");
        return true;
    }

    private static AbstractGameKeep GetRallyKeep(string targetId)
    {
        const string prefix = "rvr-keep-";

        if (targetId == null || !targetId.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(targetId.AsSpan(prefix.Length), out int keepId))
        {
            return null;
        }

        return GameServer.KeepManager?.GetKeepByID(keepId);
    }

    public const int ArmyAssistRadius = 2500;
    public const int ArmyCombatHoldRadius = 8000;
    /// <summary>How far a marcher helps a fighting member of the army: the march leader as far as it holds for a fight, the others near.</summary>
    public static int ArmyHelpRadius(bool isMarchLeader) => isMarchLeader ? ArmyCombatHoldRadius : ArmyAssistRadius;
    public const int ArmyKeepUpDistance = 900;
    public const int ArmyArrivalRadius = 3000;
    // Owner 2026-12-05: from this distance to an enemy assault keep the ordinary march hold is
    // replaced by the keep-approach post, so the group does not stop and restart at the gate.
    private const int SiegeHoldRadius = 3_500;
    // Run 10 (2026-10-15): Dun Dagda's siege opened with 11 of the army present after five minutes; the leader now waits
    // up to twelve minutes at the camp edge for the column.
    public const long ArmyArrivalHoldMilliseconds = 12 * 60_000;
    private long _armyArrivalHoldSince;
    private long _nextMarchCatchupLog;
    private long _nextMarchFollowLog;
    private bool _marchGroupWaiting;
    private long _nextMarchGroupHoldLog;
    private long _nextMarchGroupHelpLog;

    /// <summary>
    /// Owner 2026-11-14: a group leader on the army march (the march leader included) walks to the keep as a party on patrol does,
    /// with the same rules (WalkWithThePartyToThePorter, AutonomousGroupPace): it waits when a member of its own group is more than
    /// 600 units behind, goes on when all are within 300, and, when a member fights, goes to help it instead of waiting. Without it the member fell out of
    /// the 2,000 units of the group speed song, ran at 195 against the leader's 488 and never caught up. As on patrol there is no
    /// time limit: a member that makes no progress is released by AutonomousGroupMemberStall, and members that are dead, in another
    /// region or waiting at their frontier keep do not count.
    /// </summary>
    private bool HoldForOwnGroup(GameBot bot, AbstractGameKeep keep, string targetId) =>
        HoldForOwnGroup(bot, keep.Name, targetId);

    /// <summary>The same hold for a travel that has no keep (PvE camp, patrol, relic, battleground, stable).</summary>
    private bool HoldForOwnGroup(GameBot bot, string place, string targetId,
        eAutonomousObjectiveKind? objective = null, string goal = null)
    {
        if (bot.Group == null || bot.Group.LivingLeader != bot)
        {
            _marchGroupWaiting = false;
            return false;
        }
        long now = GameLoop.GameLoopTime;
        // Owner 2026-11-25: PvE, RvR and battleground share the method but never the log or the status.
        eAutonomousObjectiveKind kind = objective ?? _groupDirective?.ObjectiveKind ?? eAutonomousObjectiveKind.GroupPve;
        bool rvr = kind == eAutonomousObjectiveKind.RvR;
        // Owner 2026-11-27: a battleground member waiting at the portal keep must not hold the party that is coming
        // to fetch it. The frontier already excludes its waiting casualties; BG uses the same shared helper.
        bool waitingDoesNotCount = rvr || kind == eAutonomousObjectiveKind.Battleground;
        GameBot[] members = bot.Group.GetMembersInTheGroup().OfType<GameBot>().ToArray();
        float farthest = 0;
        bool carrierLeads = RelicRaid.CarrierLeadsMarch(bot);
        foreach (GameBot member in members)
        {
            if (member == bot || !member.IsAlive || member.CurrentRegionID != bot.CurrentRegionID) continue;
            if (AutonomousSiegeJobs.IsSiegeOperator(member)) continue;
            if (!AutonomousBotGroupCoordinator.CountsForPull(waitingDoesNotCount, member.IsAlive, member.WaitingAtFrontierKeep)) continue;
            float distance = member.GetDistanceTo(bot);
            // Owner 2026-12-09: a member that crossed the porter after the relic carrier chases it; the carrier does not stop for
            // it. The mark ends once the member is back beside the carrier.
            // Owner 2026-12-09 (later): the mark also ends once the carrier no longer leads (the relic is mounted, or the raid ended).
            bool lateCrossing = member.TempProperties.GetProperty<bool>(RelicRaid.LateCrossingKey);
            if (lateCrossing && (!carrierLeads || distance <= AutonomousGroupPace.StallRadius(compact: true)))
                member.TempProperties.RemoveProperty(RelicRaid.LateCrossingKey);
            else if (!RelicRaid.HoldsTheCarrier(lateCrossing, carrierLeads)) continue;
            if (AutonomousGroupMemberStall.Release(member, bot, distance, AutonomousGroupPace.StallRadius(compact: true), now)) continue;
            farthest = Math.Max(farthest, distance);
        }
        if (TryHelpGroupFighter(bot, place, targetId, kind, goal))
        {
            _marchGroupWaiting = false;
            return true;
        }
        if (rvr && AtAssaultKeep(bot, targetId))
        {
            // Owner 2026-12-05: the keep-approach post owns the halt. Do not let the 600/300
            // march rule stop and restart the group in front of a working ram.
            _marchGroupWaiting = false;
            return false;
        }
        bool wasWaiting = _marchGroupWaiting;
        bool wouldHold = AutonomousGroupPace.Decide(farthest, _marchGroupWaiting, compact: true) ==
                         AutonomousGroupPace.Decision.Wait;
        bool hold = wouldHold;
        // Owner 2026-11-26: the PvE hold is evaluated after the crossing exceptions, so a leader entering
        // the dungeon staging area (or whose crossing has already begun) does not stop at the zone line first.
        if (wouldHold && kind == eAutonomousObjectiveKind.GroupPve && _camp != null &&
            bot.CurrentRegionID != _camp.RegionId)
        {
            var next = FindNextCrossing(bot, _camp.RegionId, _camp.X, _camp.Y);
            bool enteringStagingArea = next != null && _camp.IsDungeon && next.TargetRegion == _camp.RegionId &&
                Distance(bot.X, bot.Y, next.SourceX, next.SourceY) <=
                AutonomousDungeonPolicy.DungeonEntranceStagingRadius;
            bool crossingStarted = next != null && bot.Group.GetMembersInTheGroup()
                .Any(member => member.IsAlive && member.CurrentRegionID == next.TargetRegion);
            hold = AutonomousGroupTravelPolicy.HoldsAtPveCrossing(wouldHold, enteringStagingArea, crossingStarted);
        }
        _marchGroupWaiting = hold;
        string logTag = AutonomousGroupStatusText.HoldLog(kind);
        string objectiveName = AutonomousGroupStatusText.ObjectiveName(kind);
        if (hold != wasWaiting || hold && now >= _nextMarchGroupHoldLog)
        {
            _nextMarchGroupHoldLog = now + 30_000;
            Log.Info($"{logTag} objective={objectiveName} target={targetId} leader=\"{bot.Name}\" id={bot.DatabaseID} " +
                     $"state={(hold ? "waiting" : "going on")} farthest={(int)farthest} members={members.Length - 1}");
        }
        if (!hold) return false;
        bot.StopMovingOnPath(); bot.StopMoving();
        string activity = AutonomousGroupStatusText.HoldActivity(kind);
        string detail = $"The farthest member of the group is {(int)farthest} units behind";
        SetGroupTravelStatus(bot, kind, activity, place, detail, targetId, goal);
        return true;
    }

    /// <summary>
    /// Owner 2026-12-05: true when the group is close to the enemy keep it is assaulting. The
    /// ordinary march hold is skipped there; the keep approach and its final post take over.
    /// </summary>
    private static bool AtAssaultKeep(GameBot bot, string targetId)
    {
        if (bot == null || !AutonomousGroupTravelPolicy.IsKeepDestination(targetId))
            return false;
        AbstractGameKeep keep = GetRallyKeep(targetId);
        return AutonomousGroupTravelPolicy.SkipsMarchHoldAtAssaultKeep(
            rvr: true, enemyKeep: keep != null && keep.Realm != bot.Realm,
            sameRegion: keep != null && keep.Region == bot.CurrentRegionID,
            withinObjectiveRadius: keep != null &&
                Vector2.Distance(new(bot.X, bot.Y), new(keep.X, keep.Y)) <= SiegeHoldRadius);
    }

    /// <summary>Owner 2026-11-25: a shared travel status never writes an RvR line for a PvE or battleground group.</summary>
    private void SetGroupTravelStatus(GameBot bot, eAutonomousObjectiveKind kind, string activity, string place,
        string detail, string targetId, string goal = null)
    {
        if (kind == eAutonomousObjectiveKind.RvR)
            SetRvrStatus(bot, activity, place, detail);
        else
            SetStatus(bot, activity, goal ?? GoalText(), detail, _camp?.MonsterName ?? targetId);
    }

    /// <summary>
    /// Owner 2026-11-14: a group is all in a fight or all out of it, never one member fighting while the others wait or walk. A
    /// member of the group that is fighting is helped by every other member (the leader included): at once when its enemy is
    /// within assist range, otherwise by walking to it first. A Hibernian leader stood three and a half minutes beside its Hero's
    /// fight until the army push left the Hero alone, 46,000 units behind.
    /// </summary>
    /// <summary>Owner 2026-12-14: at most one HELP_TARGET_TOO_FAR line a minute per bot.</summary>
    private long _nextFarHelpTargetLog;

    private bool TryHelpGroupFighter(GameBot bot, AbstractGameKeep keep, string targetId) =>
        TryHelpGroupFighter(bot, keep.Name, targetId);

    private bool TryHelpGroupFighter(GameBot bot, MarchPoint keep, string targetId) =>
        TryHelpGroupFighter(bot, keep.Name, targetId);

    /// <summary>The same help for a travel that has no keep (PvE camp, patrol, relic, battleground, stable).</summary>
    private bool TryHelpGroupFighter(GameBot bot, string place, string targetId,
        eAutonomousObjectiveKind? objective = null, string goal = null)
    {
        if (bot.Group == null || bot.InCombat || bot.IsAttacking) return false;
        long now = GameLoop.GameLoopTime;
        eAutonomousObjectiveKind kind = objective ?? _groupDirective?.ObjectiveKind ?? eAutonomousObjectiveKind.GroupPve;
        GameBot fighter = bot.Group.GetMembersInTheGroup().OfType<GameBot>()
            .Where(member => member != bot && member.IsAlive && member.CurrentRegionID == bot.CurrentRegionID &&
                             AutonomousGroupCombat.IsFighting(member, now))
            .OrderBy(member => member.GetDistanceTo(bot)).FirstOrDefault();
        if (fighter == null) return false;
        // Owner 2026-12-14: only an enemy the fighter really faces (same region, near it) is copied; a target left over
        // from an earlier fight, far away, made the whole raid army "help" against Dagunulf for fifteen minutes.
        if (fighter.TargetObject is GameLiving staleFoe &&
            !AutonomousGroupCombat.FoeWorthHelping(staleFoe.IsAlive, staleFoe.CurrentRegionID == fighter.CurrentRegionID,
                staleFoe.CurrentRegionID == fighter.CurrentRegionID ? fighter.GetDistanceTo(staleFoe) : double.MaxValue) &&
            now >= _nextFarHelpTargetLog)
        {
            _nextFarHelpTargetLog = now + 60_000;
            Log.Info($"HELP_TARGET_TOO_FAR bot=\"{bot.Name}\" id={bot.DatabaseID} fighter=\"{fighter.Name}\" foe=\"{staleFoe.Name}\" " +
                     $"foeAlive={staleFoe.IsAlive} foeRegion={staleFoe.CurrentRegionID} fighterRegion={fighter.CurrentRegionID} " +
                     $"distance={(staleFoe.CurrentRegionID == fighter.CurrentRegionID ? ((int)fighter.GetDistanceTo(staleFoe)).ToString() : "other-region")}");
        }
        if (fighter.TargetObject is GameLiving foe && foe.IsAlive && foe.Realm != bot.Realm && !IgnoresTarget(foe) &&
            AutonomousGroupCombat.FoeWorthHelping(foe.IsAlive, foe.CurrentRegionID == fighter.CurrentRegionID,
                foe.CurrentRegionID == fighter.CurrentRegionID ? fighter.GetDistanceTo(foe) : double.MaxValue) &&
            bot.IsWithinRadius(fighter, ArmyAssistRadius) && bot.Brain is BotBrain helper &&
            GameServer.ServerRules.IsAllowedToAttack(bot, foe, true))
        {
            bot.TargetObject = foe;
            helper.AddToAggroList(foe, Math.Max(100, foe.EffectiveLevel * 12));
            helper.FSM.SetCurrentState(eFSMStateType.AGGRO);
            SetGroupTravelStatus(bot, kind, AutonomousGroupStatusText.HelpFightActivity(kind), place,
                $"Helping {fighter.Name} against {foe.Name}", targetId, goal);
        }
        else
        {
            float toFighter = fighter.GetDistanceTo(bot);
            if (toFighter <= 400)
            {
                // Beside the fighter but not able to attack its enemy (out of reach, ignored): stand with the group, no route work.
                bot.StopMovingOnPath(); bot.StopMoving();
            }
            else if (AutonomousMarchRepath.ShouldReplan(bot.IsMoving, now, _nextMarchRepath))
            {
                _nextMarchRepath = now + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
                IssuePath(bot, new(fighter.X, fighter.Y, fighter.Z), retargetWhileMoving: true);
            }
            SetGroupTravelStatus(bot, kind, AutonomousGroupStatusText.HelpWalkActivity(kind), place,
                $"{fighter.Name} is fighting {(int)fighter.GetDistanceTo(bot)} units away; the whole group goes to help", targetId, goal);
        }
        if (now >= _nextMarchGroupHelpLog)
        {
            _nextMarchGroupHelpLog = now + 30_000;
            Log.Info($"{AutonomousGroupStatusText.HelpLog(kind)} objective={AutonomousGroupStatusText.ObjectiveName(kind)} " +
                     $"target={targetId} bot=\"{bot.Name}\" id={bot.DatabaseID} leader={bot.Group.LivingLeader == bot} " +
                     $"fighter=\"{fighter.Name}\" distance={(int)fighter.GetDistanceTo(bot)} foe=\"{(fighter.TargetObject as GameLiving)?.Name}\"");
        }
        return true;
    }

    private long _nextMarchLeaderLog;

    /// <summary>
    /// Diagnostics (owner 2026-11-14: bots of a group walked the march alone, far behind): what the march leader is doing and how
    /// the column stands. One line per minute for the leader.
    /// </summary>
    private void LogMarchLeader(GameBot bot, MarchPoint keep, string targetId, string state, int near, int marching, int columnSize)
    {
        long now = GameLoop.GameLoopTime;
        if (now < _nextMarchLeaderLog) return;
        _nextMarchLeaderLog = now + 60_000;
        GameBot[] column = AutonomousRvrEventLayer.ArmyMembers(targetId).Where(member => member.CurrentRegionID == bot.CurrentRegionID).ToArray();
        int own = bot.Group?.GetMembersInTheGroup().OfType<GameBot>().Count(member => member != bot && member.IsAlive &&
            member.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(member, ArmyAssistRadius)) ?? 0;
        Log.Info($"RVR_MARCH_LEADER_STATE target={targetId} leader=\"{bot.Name}\" id={bot.DatabaseID} state=\"{state}\" " +
                 $"near={near} marching={marching} column={columnSize} ownGroupNear={own}/{(bot.Group?.MemberCount ?? 1) - 1} " +
                 $"farthestMember={(column.Length == 0 ? 0 : (int)column.Max(member => Vector2.Distance(new(bot.X, bot.Y), new(member.X, member.Y))))} " +
                 $"at={(int)bot.X},{(int)bot.Y} toKeep={(int)Vector2.Distance(new(bot.X, bot.Y), new(keep.X, keep.Y))} " +
                 $"moving={bot.IsMoving} speed={bot.movementComponent?.CurrentSpeed} maxSpeed={bot.MaxSpeed} inCombat={bot.InCombat} hp={bot.HealthPercent} " +
                 $"ownGroupLowestHp={(bot.Group?.GetMembersInTheGroup().OfType<GameBot>().Where(member => member.IsAlive).Select(member => (int)member.HealthPercent).DefaultIfEmpty(100).Min() ?? 100)}");
    }

    /// <summary>Diagnostics: the harmful effects on a marcher (what slows it), as name(type, caster, seconds left).</summary>
    private static string DescribeHarmfulEffects(GameBot bot) =>
        string.Join(", ", bot.effectListComponent.GetEffects().Where(effect => effect.SpellHandler is { HasPositiveEffect: false }).Take(6)
            .Select(effect => $"{effect.SpellHandler.Spell?.Name}({effect.EffectType}, {effect.SpellHandler.Caster?.Name}, {effect.GetRemainingTimeForClient() / 1000}s)"));


    // Owner 2026-11-04: a marching follower far from its place replans its route at most every few seconds while it walks.
    private long _nextMarchRepath;
    private Vector3? _marchDetour;
    private const string ArmyDetourProperty = "ArmyMarchDetour";
    private const string ArmyPushProperty = "ArmyMarchPush";
    private AutonomousArmyPush.State _armyPush;
    private long _marchDetourUntil, _nextMarchDetourCheck;

    /// <summary>The march leader's way around the first enemy keep ahead (AutonomousArmyDetour). True when it walks the detour.</summary>
    private bool TryArmyDetour(GameBot bot, MarchPoint keep, string targetId)
    {
        // Owner 2026-12-07: a raid leg has no target keep to measure the hazards against; its march walks straight.
        if (keep.Keep == null) return false;
        long now = GameLoop.GameLoopTime;
        Vector2 here = new(bot.X, bot.Y);
        if (_marchDetour is Vector3 detour)
        {
            if (Vector2.Distance(here, new(detour.X, detour.Y)) <= AutonomousArmyDetour.ReachedRadius || now > _marchDetourUntil)
            {
                _marchDetour = null;
                _nextMarchDetourCheck = 0;
            }
            else
            {
                TravelRvrObjective(bot, _rvrDestination with { Id = $"rvr-detour-{targetId}", X = (int)detour.X, Y = (int)detour.Y, Z = (int)detour.Z });
                return true;
            }
        }
        if (now < _nextMarchDetourCheck) return false;
        _nextMarchDetourCheck = now + 20_000;
        Vector2? point = AutonomousArmyDetour.FirstDetour(here, new(keep.X, keep.Y),
            AutonomousArmyDetour.HazardsFor(bot.CurrentRegionID, bot.Realm, keep.Keep));
        if (point == null) return false;
        Zone zone = bot.CurrentRegion?.GetZone((int)point.Value.X, (int)point.Value.Y);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return false;
        // Owner 2026-11-20: searched at the target keep's height, not the leader's: a leader high on a mountain (Z 9000-12000)
        // found no ground within the vertical range for half of the detour points and the detour was silently skipped.
        Vector3? floor = nav.GetClosestPoint(zone, new(point.Value.X, point.Value.Y, keep.Z), 2_000, 2_000, 4_000, nav.DefaultFilters);
        if (floor == null) return false;
        _marchDetour = floor;
        _marchDetourUntil = now + 10 * 60_000;
        Log.Info($"RVR_MARCH_DETOUR target={targetId} leader={bot.Name} from={(int)bot.X},{(int)bot.Y} " +
                 $"via={(int)floor.Value.X},{(int)floor.Value.Y},{(int)floor.Value.Z}");
        TravelRvrObjective(bot, _rvrDestination with { Id = $"rvr-detour-{targetId}", X = (int)floor.Value.X, Y = (int)floor.Value.Y, Z = (int)floor.Value.Z });
        return true;
    }

    // The march leader's road this bot walks (AutonomousMarchRoad), the point it walks to, the point last ordered and its shorter leg.
    private Vector3[] _marchRoadPoints;
    private int _marchRoadIndex = -1, _marchRoadOrdered = -1;
    private Vector3? _marchRoadHop;
    private long _nextMarchRoadLog, _marchRoadBlockedUntil, _marchRoadAnchorSince, _marchRoadLastTurn;
    private Vector3 _marchRoadAnchor;
    private int _marchRoadAnchorIndex = -1;

    /// <summary>
    /// Walks the march leader's road up to the last point the leader passed: the next point inside this zone by path, a proved seam
    /// pair across a border by a straight step (as FollowKeepTravel does). False when there is no fresh road, the bot is not on
    /// it, it has caught up with that point, or a leg cannot be walked: the caller keeps its own way (its place beside the leader).
    /// </summary>
    private bool TryWalkArmyRoad(GameBot bot, string targetId, long now)
    {
        if (now < _marchRoadBlockedUntil ||
            !AutonomousMarchRoad.TryGet(targetId, bot.CurrentRegionID, now, out Vector3[] points, out int leaderIndex))
            return false;
        if (!ReferenceEquals(points, _marchRoadPoints))
        {
            _marchRoadPoints = points;
            _marchRoadIndex = _marchRoadOrdered = -1;
            _marchRoadHop = null;
        }
        Vector3 here = new(bot.X, bot.Y, bot.Z);
        int index = AutonomousMarchRoad.NextIndex(points, leaderIndex, here, _marchRoadIndex);
        _marchRoadIndex = index;
        if (index < 0) return false;
        Vector3 next = points[index];
        if (index >= AutonomousMarchRoad.LastPoint(points.Length, leaderIndex) &&
            Vector3.DistanceSquared(here, next) <= AutonomousMarchRoad.ReachedRadius * AutonomousMarchRoad.ReachedRadius)
            return false;
        if (now >= _nextMarchRoadLog)
        {
            _nextMarchRoadLog = now + 60_000;
            Log.Info($"RVR_MARCH_ROAD bot=\"{bot.Name}\" id={bot.DatabaseID} target={targetId} point={index + 1}/{points.Length} " +
                     $"leaderPoint={leaderIndex + 1} at={(int)bot.X},{(int)bot.Y} next={(int)next.X},{(int)next.Y} " +
                     $"toNext={(int)Vector3.Distance(here, next)} moving={bot.IsMoving}");
        }
        Zone zone = bot.CurrentZone;
        Zone nextZone = bot.CurrentRegion?.GetZone((int)next.X, (int)next.Y);
        if (zone == null || nextZone == null) return false;
        if (nextZone != zone)
        {
            // Only the inside/outside pair of a seam the road proved; anything farther would go back to the zone-step planner.
            if (Vector3.DistanceSquared(here, next) > 256 * 256) return false;
            // A path of its own the bot was still walking (its place beside the leader) gives way to the proved step.
            if (_marchRoadOrdered != index)
            {
                bot.StopMovingOnPath();
                bot.WalkTo(next, bot.MaxSpeed);
            }
            else if (!bot.IsMoving)
                bot.WalkTo(next, bot.MaxSpeed);
            _marchRoadOrdered = index;
            return true;
        }
        // No progress toward the point for 40 seconds (its ground does not join the bot's: run of 2026-11-14, two members at
        // 333887,419085 could not reach the slope of Druim Ligen): the road is left for 90 seconds and the bot keeps its place
        // beside the leader as before.
        if (_marchRoadAnchorIndex != index || now - _marchRoadLastTurn > 10_000 ||
            Vector3.DistanceSquared(here, _marchRoadAnchor) > 100 * 100)
        {
            _marchRoadAnchor = here;
            _marchRoadAnchorIndex = index;
            _marchRoadAnchorSince = now;
        }
        else if (now - _marchRoadAnchorSince >= 40_000)
        {
            _marchRoadBlockedUntil = now + 90_000;
            _marchRoadAnchorIndex = -1;
            _marchRoadOrdered = -1;
            Log.Info($"RVR_MARCH_ROAD_BLOCKED bot=\"{bot.Name}\" id={bot.DatabaseID} target={targetId} point={index + 1}/{points.Length} " +
                     $"at={(int)bot.X},{(int)bot.Y},{(int)bot.Z} next={(int)next.X},{(int)next.Y},{(int)next.Z}");
            return false;
        }
        _marchRoadLastTurn = now;
        if (_marchRoadOrdered == index && !AutonomousMarchRepath.ShouldReplan(bot.IsMoving, now, _nextMarchRepath))
            return true;
        _nextMarchRepath = now + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
        if (_marchRoadOrdered != index ||
            _marchRoadHop is Vector3 reachedHop && Vector3.DistanceSquared(here, reachedHop) <= 300 * 300)
            _marchRoadHop = null;
        if (_marchRoadHop == null && KeepTravelStallPolicy.NeedsShorterLeg(here, next) &&
            KeepTravelStallPolicy.TryShorterLeg(PathfindingProvider.Instance, zone, here, next, out Vector3 hop))
            _marchRoadHop = hop;
        _marchRoadOrdered = index;
        if (IssuePath(bot, _marchRoadHop ?? next, preciseArrival: _marchRoadHop == null, retargetWhileMoving: true))
            return true;
        _marchRoadBlockedUntil = now + 90_000;
        return false;
    }

    /// <summary>
    /// The march from the muster to the siege camp as one column: the leader walks the keep route and holds briefly
    /// when most of the army has fallen behind; everyone else keeps within reach of the leader; a marcher who is not
    /// fighting joins the fight of any army member under attack nearby. Run 17: Midgard's 64 on Caer Sursbrooke and
    /// Albion's 64 on Blendrake Faste each walked 50,000+ units one by one and lost half their strength to roaming
    /// enemies before either reached its camp. Only for the long march; inside the camp radius each bot takes its post.
    /// </summary>
    // The column slot this bot was last ordered to, so a terminal route failure can mark it (AutonomousMarchSlotMemory).
    private Vector3? _marchSlotOrdered;

    /// <summary>
    /// Owner 2026-12-07 (relic raid, C4d): where an army marches. A keep (the siege camp, arrival within the camp radius) or a
    /// raid leg (any point; arrival close to it, reported to the raid core instead of opening a battle).
    /// </summary>
    private sealed record MarchPoint(string Name, ushort Region, int X, int Y, int Z, AbstractGameKeep Keep, int ArrivalRadius, bool RaidLeg,
        bool RaidSiege = false)
    {
        public static MarchPoint Of(AbstractGameKeep keep, bool raidSiege = false)
        {
            // Owner 2026-12-08: a relic raid's army marches to the relic keep's army muster point (ArmyMusterPoints.MarchArrival);
            // before, it "arrived" 11,500 units from the keep's centre and the siege opened there with nobody at the keep.
            Vector3? marker = raidSiege && keep.IsRelic && ArmyMusterPoints.TryPlaced(ArmyMusterPoints.RelicKeepSite(keep), out Vector3 at)
                ? at : null;
            var (point, radius) = ArmyMusterPoints.MarchArrival(raidSiege && keep.IsRelic, marker, new(keep.X, keep.Y, keep.Z),
                AutonomousRvrRally.CampRadius + 2500);
            return new(keep.Name, keep.Region, (int)point.X, (int)point.Y, (int)point.Z, keep, radius, false, raidSiege);
        }
    }

    private bool TryMarchWithArmy(GameBot bot, MarchPoint keep, string targetId)
    {
        // Any march turn counts as leading, also while the leader is still travelling to the keep's region (run 3:
        // reporting only inside that region replaced every leader of a cross-realm march every 30 seconds).
        AutonomousRvrEventLayer.ReportMarchLeading(targetId, bot);
        if (bot.CurrentRegionID != keep.Region) return false;
        Vector2 here = new(bot.X, bot.Y);
        // Owner 2026-12-08: on the relic raid's marches after the pickup the carrier leads without the raid column hold (60%), the
        // detours to help or defend the column and the wait at the arrival. Its own group's wait and the hold for a fighting column
        // came back the same evening (its minstrel stayed behind and the carrier walked without speed). Its own defence stays.
        bool carrierLeads = RelicRaid.CarrierLeadsMarch(bot);
        // Owner 2026-12-08: no buffs between departure and arrival on an army's march, the speed spell excepted (BotBrain upkeep).
        // Owner 2026-12-09: the mark stands for the whole march and ends at the camp (AutonomousGroupMarchRoster.IsArmyMarching).
        if (AutonomousGroupMarchRoster.OnArmyMarch(Vector2.Distance(here, new(keep.X, keep.Y)), keep.ArrivalRadius))
            AutonomousGroupMarchRoster.MarkArmyMarching(bot, targetId, GameLoop.GameLoopTime);
        else
            AutonomousGroupMarchRoster.EndArmyMarching(bot);
        // Owner 2026-12-08: a raid's army stays with its leader at the camp edge until the siege battle starts; only the leader
        // runs the arrival (its wait for the column, then the battle). Ordinary sieges hand over to their camp posts here.
        GameBot raidLeader = keep.RaidSiege ? AutonomousRvrEventLayer.MarchLeader(targetId) : null;
        bool staysWithLeader = AutonomousRvrEventLayer.RaidArmyStaysWithLeader(keep.RaidSiege,
            raidLeader != null && raidLeader != bot && raidLeader.CurrentRegionID == bot.CurrentRegionID);
        if (!staysWithLeader && Vector2.Distance(here, new(keep.X, keep.Y)) <= keep.ArrivalRadius)
        {
            // Run 19: the march ended here and handed over to rally posts the bots could not validate, so the army
            // stood still 11k from Bledmeer. The army's arrival opens the battle (owner: start once the threshold is
            // met, no waiting at the keep); the bots then go straight to the assault and their siege jobs.
            if (AutonomousRvrEventLayer.MarchLeader(targetId) == bot)
            {
                AutonomousRvrEventLayer.ReportMarchLeading(targetId, bot);
                // Run 2026-10-13: the leader reached Dun Lamfhota alone and opened the relic siege with one attacker
                // present while its column trailed 6,000-30,000 units behind. The leader now waits at the camp edge
                // (at most five minutes) until most of the column has closed up, then the army attacks together.
                GameBot[] column = AutonomousRvrEventLayer.ArmyMembers(targetId)
                    .Where(member => member.CurrentRegionID == bot.CurrentRegionID).ToArray();
                int closed = column.Count(member => bot.IsWithinRadius(member, ArmyArrivalRadius) ||
                    Vector2.Distance(new(member.X, member.Y), new(keep.X, keep.Y)) <= keep.ArrivalRadius);
                long tick = GameLoop.GameLoopTime;
                if (_armyArrivalHoldSince == 0) _armyArrivalHoldSince = tick;
                if (!carrierLeads && column.Length >= 8 && closed < column.Length * 6 / 10 && tick - _armyArrivalHoldSince < ArmyArrivalHoldMilliseconds)
                {
                    bot.StopMovingOnPath(); bot.StopMoving();
                    SetRvrStatus(bot, "Army closing up before the assault", keep.Name, $"{closed} of {column.Length} at the camp");
                    return true;
                }
                _armyArrivalHoldSince = 0;
                // Owner 2026-12-07: a raid leg's arrival goes to the raid core; a keep's arrival opens the battle.
                if (keep.RaidLeg) AutonomousRvrEventLayer.ReportRaidLegArrived(targetId, tick);
                else AutonomousRvrEventLayer.ReportArmyArrived(targetId, tick);
            }
            return false;
        }
        GameBot leader = AutonomousRvrEventLayer.MarchLeader(targetId);
        if (leader == null || leader.CurrentRegionID != bot.CurrentRegionID) return false;
        GameBot[] army = AutonomousRvrEventLayer.ArmyMembers(targetId);
        long now = GameLoop.GameLoopTime;

        // A column stuck in a fight it cannot finish pushes on (AutonomousArmyPush). The push is kept as the time it ends, so the
        // push of a leader that stopped leading (fallen, replaced) runs out by itself.
        GameBot groupLeader = bot.Group?.LivingLeader as GameBot;
        bool raidMarch = keep.RaidSiege || keep.RaidLeg;
        if (leader == bot)
        {
            // Only a stuck fight can start a push (owner 2026-11-14): the leader or the column near it is fighting.
            // Owner 2026-12-08: a raid's march leader measures progress toward the target (AutonomousArmyPush.UpdateTowardTarget); the
            // fight counted is still the one near it, so a leader waiting for a group fighting far away never pushes (owner 2026-11-14).
            bool fightingNow = bot.InCombat || bot.IsAttacking || army.Any(member => member != bot && member.CurrentRegionID == bot.CurrentRegionID &&
                (member.InCombat || member.IsAttacking) && bot.IsWithinRadius(member, ArmyCombatHoldRadius));
            bool started;
            if (raidMarch)
                AutonomousArmyPush.UpdateTowardTarget(ref _armyPush, Vector2.Distance(here, new(keep.X, keep.Y)), now, fightingNow, out started);
            else
                AutonomousArmyPush.Update(ref _armyPush, here, now, fightingNow, out started);
            bot.TempProperties.SetProperty(ArmyPushProperty, _armyPush.PushUntil);
            if (started)
                Log.Info($"RVR_MARCH_PUSH target={targetId} leader={bot.Name} at={(int)bot.X},{(int)bot.Y} " +
                         $"stalledSeconds={AutonomousArmyPush.StallMilliseconds / 1000} column={army.Length} " +
                         $"toTarget={(int)Vector2.Distance(here, new(keep.X, keep.Y))} raid={raidMarch}");
        }
        else if (groupLeader == bot)
        {
            // The same rule for a group's own fight (AutonomousArmyPush.DropsFight), only where the army's push does not look: a member
            // fighting beyond ArmyCombatHoldRadius of the march leader. Nearer, the army fights and pushes as one.
            bool groupFighting = bot.Group.GetMembersInTheGroup().OfType<GameBot>().Any(member => member.IsAlive &&
                member.CurrentRegionID == bot.CurrentRegionID && !member.IsWithinRadius(leader, ArmyCombatHoldRadius) &&
                AutonomousGroupCombat.IsFighting(member, now));
            AutonomousArmyPush.Update(ref _armyPush, here, now, groupFighting, out bool started);
            bot.TempProperties.SetProperty(ArmyPushProperty, _armyPush.PushUntil);
            if (started)
                Log.Info($"RVR_MARCH_GROUP_PUSH target={targetId} leader=\"{bot.Name}\" id={bot.DatabaseID} at={(int)bot.X},{(int)bot.Y} " +
                         $"stalledSeconds={AutonomousArmyPush.StallMilliseconds / 1000} toMarchLeader={(int)Vector2.Distance(here, new(leader.X, leader.Y))}");
        }
        bool armyPushing = now < leader.TempProperties.GetProperty<long>(ArmyPushProperty);
        bool groupPushing = groupLeader != null && groupLeader != leader &&
                            now < groupLeader.TempProperties.GetProperty<long>(ArmyPushProperty);
        bool pushing = armyPushing || groupPushing;
        if (bot.TargetObject is GameLiving engaged && engaged.Realm != bot.Realm &&
            AutonomousArmyPush.DropsFight(armyPushing, groupPushing, leader == bot, groupLeader == bot, engaged.TargetObject == bot))
        {
            if (bot.Brain is BotBrain pushBrain) pushBrain.ClearAggroList();
            bot.StopAttack();
            bot.TargetObject = null;
        }

        // Help a member under attack nearby before anything else (not while pushing on, and not against an enemy this
        // bot already gave up on as unreachable).
        // Owner 2026-11-15: the march leader helps as far as it holds for a fight (ArmyCombatHoldRadius); beyond ArmyAssistRadius it walks
        // to the fighter first, the others help within ArmyAssistRadius only.
        int helpRadius = ArmyHelpRadius(leader == bot);
        // Owner 2026-12-08: a raid's march leader holds for and helps a fight of its column anywhere in the region.
        bool regionWide = AutonomousRvrEventLayer.RaidLeaderWatchesWholeColumn(raidMarch, leader == bot);
        GameBot fighting = pushing || carrierLeads ? null : army.Where(member => member != bot && member.CurrentRegionID == bot.CurrentRegionID &&
            (member.InCombat || member.IsAttacking) && member.TargetObject is GameLiving foe && foe.IsAlive &&
            foe.Realm != bot.Realm && !IgnoresTarget(foe) && (regionWide || bot.IsWithinRadius(member, helpRadius)))
            .OrderBy(member => member.GetDistanceTo(bot)).FirstOrDefault();
        bool farFight = fighting != null && !bot.IsWithinRadius(fighting, ArmyAssistRadius);
        if (farFight && leader == bot && !bot.InCombat && !bot.IsAttacking)
        {
            long walkNow = GameLoop.GameLoopTime;
            AutonomousRvrEventLayer.ReportMarchLeading(targetId, bot);
            if (AutonomousMarchRepath.ShouldReplan(bot.IsMoving, walkNow, _nextMarchRepath))
            {
                _nextMarchRepath = walkNow + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
                IssuePath(bot, new(fighting.X, fighting.Y, fighting.Z), retargetWhileMoving: true);
            }
            LogMarchLeader(bot, keep, targetId, "going to help the column", 0, army.Length, army.Length);
            SetRvrStatus(bot, "Going to help the army column", keep.Name, $"{fighting.Name} is fighting {(int)fighting.GetDistanceTo(bot)} units away");
            return true;
        }
        if (!farFight && fighting?.TargetObject is GameLiving enemy && bot.Brain is BotBrain brain &&
            GameServer.ServerRules.IsAllowedToAttack(bot, enemy, true))
        {
            bot.TargetObject = enemy;
            brain.AddToAggroList(enemy, Math.Max(100, enemy.EffectiveLevel * 12));
            brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            SetRvrStatus(bot, "Defending the army column", keep.Name, $"Helping {fighting.Name} against {enemy.Name}");
            return true;
        }

        if (leader == bot)
        {
            AutonomousRvrEventLayer.ReportMarchLeading(targetId, bot);
            // Every leading turn, holds included, so the road stays fresh while the leader waits (AutonomousMarchRoad).
            // Only the road to this keep (not a muster walk or a detour left in the same fields).
            if (_keepTravelPoints != null && _keepTravelKey?.Contains($":{targetId}:", StringComparison.Ordinal) == true)
                AutonomousMarchRoad.Publish(targetId, bot.CurrentRegionID, _keepTravelPoints, _keepTravelIndex, now);
            int near =army.Count(member => member.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(member, ArmyAssistRadius));
            int marching = army.Count(member => member.CurrentRegionID == bot.CurrentRegionID); // the fallen who released (at their keep or home) are not in the column (CountsInTheColumn)
            // Run 18: 13 of 50 marchers fought a hunter's avatar 10k behind while the leader walked on, and
            // the column stretched to 10k before they caught up. Owner 2026-11-15: the leader holds for as long as a quarter of the
            // column is fighting nearby, with no time limit; a fight that cannot be finished ends through the push
            // (AutonomousArmyPush, six minutes without progress). There is no other wait on the way: the stretched column
            // closes up through the members' own rules, and the leader waits for it at the keep (ArmyArrivalHoldMilliseconds).
            int fightingBehind = army.Count(member => member.CurrentRegionID == bot.CurrentRegionID &&
                (member.InCombat || member.IsAttacking) && (regionWide || bot.IsWithinRadius(member, ArmyCombatHoldRadius)));
            // Owner 2026-12-08 (later): the carrier holds again for a fighting column (a quarter of it) and for its own group.
            if (!pushing && marching >= 8 && fightingBehind >= Math.Max(3, marching / 4))
            {
                bot.StopMovingOnPath(); bot.StopMoving();
                LogMarchLeader(bot, keep, targetId, "holding (column fighting)", near, marching, army.Length);
                SetRvrStatus(bot, "Army holding for the column", keep.Name, $"{fightingBehind} of {marching} fighting behind the leader");
                return true;
            }
            // Owner 2026-12-08 (first relic raid: the leader ran 28,000 units in a minute while the other groups buffed at the
            // muster, then fought Midgard 90,000 units behind): a raid's leader does not walk on until 60% of the column is
            // around it. Stuck fights still end through the push; the raid's own march deadline ends a march that never closes up.
            if (!pushing && !carrierLeads && AutonomousRvrEventLayer.RaidColumnHolds(raidMarch, near, marching))
            {
                bot.StopMovingOnPath(); bot.StopMoving();
                LogMarchLeader(bot, keep, targetId, "holding (raid column closing up)", near, marching, army.Length);
                SetRvrStatus(bot, "Raid holding for the column", keep.Name, $"{near} of {marching} around the leader; 60% needed");
                return true;
            }
            if (!pushing && TryRvrMarchGroupTravel(bot, keep, targetId)) return true;
            // Owner 2026-12-08: no wait for buffs on an army's march (AutonomousGroupMarchRoster.MarkArmyMarching); a wait begun
            // before the march is closed.
            EndBuffHold(bot);
            bool detouring = TryArmyDetour(bot, keep, targetId);
            bot.TempProperties.SetProperty(ArmyDetourProperty, detouring);
            if (detouring)
            {
                LogMarchLeader(bot, keep, targetId, "detouring", near, marching, army.Length);
                SetRvrStatus(bot, "Leading the army around an enemy keep", keep.Name, $"{near} of {marching} marching with the leader");
                return true;
            }
            // Owner 2026-12-08: near the portal keep the relic carrier walks the ordinary path to its porter (RelicRaid.WalksToPorter).
            // Owner 2026-12-09: near the home shrine it walks the ordinary path to the pad (the leg's point) the same way.
            var porter = RelicRaid.CarrierMarchesToPortal(bot) ? AutonomousFrontierTransport.NearestPorter(bot) : null;
            Vector3? straight = porter != null ? new Vector3(porter.X, porter.Y, porter.Z)
                : RelicRaid.CarrierMarchesHome(bot) ? new Vector3(keep.X, keep.Y, keep.Z) : null;
            if (straight is { } point && RelicRaid.WalksToPorter(Vector3.Distance(new(bot.X, bot.Y, bot.Z), point)))
            {
                IssuePath(bot, point);
                string to = porter != null ? "the porter" : "the home shrine";
                LogMarchLeader(bot, keep, targetId, $"walking to {to}", near, marching, army.Length);
                SetRvrStatus(bot, $"Leading the army to {to}", keep.Name, $"{near} of {marching} marching with the leader");
                return true;
            }
            FollowKeepTravel(bot, _rvrDestination);
            LogMarchLeader(bot, keep, targetId, pushing ? "walking (pushing on)" : "walking", near, marching, army.Length);
            SetRvrStatus(bot, "Leading the army", keep.Name, $"{near} of {marching} marching with the leader");
            return true;
        }

        // A group is all in a fight or all out of it: a member whose groupmate fights goes to help (not while the column pushes on).
        if (!pushing && TryHelpGroupFighter(bot, keep, targetId)) return true;

        // Owner 2026-11-14: a member stalled where it stands (a pocket of the navigation mesh) is brought beside its own leader after
        // 45 seconds (AutonomousGroupMemberStall). Only FollowDynamicGroupLeader asked for it, which the members of the march
        // leader's own group never run: Rianelordan, the march leader on rvr-keep-100, waited five minutes (the last-resort release)
        // for two members stuck at 333887,419085 while the whole army stood at the muster.
        if (groupLeader != null && groupLeader != bot && AutonomousGroupMemberStall.TryRecoverToLeader(bot, groupLeader))
        {
            ResetRouteOrderState();
            return true;
        }

        // Siege rework phase 3 (owner 2026-11-03: "non si muovono in formazione come nelle pattuglie, si muovono in fila
        // indiana"): the march walks in formation as a patrol does. A member follows its own group leader with the patrol
        // formation follow; the leaders of the groups follow the march leader in formation, each group standing apart on
        // its own side of it. Nobody holds because a leader's IsMoving flickers, and nobody is sent to the leader's exact
        // spot along the road (the single file of the old march).
        // Owner 2026-11-14: a group never walks as lone bots. The own leader needs no place in the muster list (a group that
        // joined after the march began, or came back from a wipe, is never in it): taking march turns is enough. Albion's
        // groups 029, 043 and 019 chased the column one by one, 76,000-99,000 units behind their leaders.
        GameBot ownLeader = bot.Group?.LivingLeader as GameBot;
        // Owner 2026-11-27: a group member never takes an army formation slot. While its own group leader is
        // alive and the group directive is that leader's, the member follows the own leader through the shared
        // group travel helper, even when the leader is waiting, buffing or in another region. A leaderless
        // member (successor election pending) or a member whose directive is not aligned yet holds with the
        // party instead of falling into the army column. Player-led groups keep their own path.
        bool autonomousGroup = bot.Group != null && !bot.IsPlayerLedGroup;
        OwnGroupLeaderDecision ownLeaderDecision = DecideOwnGroupLeader(autonomousGroup, ownLeader == bot,
            ownLeader?.IsAlive == true, _groupDirective?.IsDynamic == true && _groupDirective.Leader == ownLeader);
        if (ownLeaderDecision == OwnGroupLeaderDecision.Follow)
        {
            if (now >= _nextMarchFollowLog)
            {
                _nextMarchFollowLog = now + 60_000;
                Log.Info($"RVR_MARCH_GROUP_FOLLOW bot=\"{bot.Name}\" id={bot.DatabaseID} target={targetId} ownLeader=\"{ownLeader.Name}\" " +
                         $"marchLeader=\"{leader.Name}\" toOwnLeader={(int)Vector2.Distance(new(bot.X, bot.Y), new(ownLeader.X, ownLeader.Y))} " +
                         $"toMarchLeader={(int)Vector2.Distance(new(bot.X, bot.Y), new(leader.X, leader.Y))} moving={bot.IsMoving}");
            }
            // A member follows its own group leader through the same helper.
            if (TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(keep.Name, targetId, false, null)))
                return true;
            WaitForOwnGroupLeader(bot, keep, targetId, "The group leader route is not available");
            return true;
        }
        if (ownLeaderDecision is OwnGroupLeaderDecision.WaitForSuccessor or OwnGroupLeaderDecision.WaitForDirective)
        {
            WaitForOwnGroupLeader(bot, keep, targetId, ownLeaderDecision == OwnGroupLeaderDecision.WaitForSuccessor
                ? "The previous leader died; the party is electing a successor"
                : "Holding with the party until the group leader alignment is visible");
            return true;
        }

        /// <summary>Owner 2026-11-27: a group member with no living leader or an unaligned directive waits with
        /// the party instead of taking an army slot. The log repeats at most once a minute.</summary>
        void WaitForOwnGroupLeader(GameBot member, MarchPoint targetKeep, string id, string why)
        {
            member.StopMovingOnPath();
            member.StopMoving();
            SetRvrStatus(member, "Waiting for the group leader", targetKeep.Name, why);
            long waitNow = GameLoop.GameLoopTime;
            if (waitNow < _nextMarchFollowLog)
                return;
            _nextMarchFollowLog = waitNow + 60_000;
            Log.Info($"RVR_MARCH_GROUP_LEADER_WAIT bot=\"{member.Name}\" id={member.DatabaseID} target={id} " +
                     $"ownLeader=\"{member.Group?.LivingLeader?.Name}\" detail=\"{why}\"");
        }

        // A group leader that is not the march leader waits for its own members too, through the same helper.
        if (!pushing && TryRvrMarchGroupTravel(bot, keep, targetId)) return true;
        // Owner 2026-12-08: no wait for buffs on an army's march either for a group leader.
        EndBuffHold(bot);

        Vector3 center = leader.IsMoving ? AutonomousGroupMotion.PredictLeader(leader) : new(leader.X, leader.Y, leader.Z);
        int side = (int)((uint)(bot.Group?.GetHashCode() ?? (int)bot.DatabaseID) % 6U);
        double angle = Math.PI + side * Math.PI / 3;   // behind and around the march leader, one side per group
        Vector3 groupCenter = bot == leader ? center
            : center + new Vector3((float)Math.Cos(angle) * ArmyGroupSpacing, (float)Math.Sin(angle) * ArmyGroupSpacing, 0);
        Vector3 formation = AutonomousBotGroupCoordinator.FormationPoint(bot, groupCenter, false);
        AutonomousGroupMarchRoster.MarkMarching(bot, now);
        if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), formation) < FormationFollowReach * FormationFollowReach)
            AutonomousGroupFormationFollow.Ensure(bot, leader, groupCenter, formation, false);
        else
        {
            // Diagnostics only (2026-11-04): who is far from its place in the column, and why? Every such turn replans the
            // route (about 170 ms), 1,425 long ticks in 105 minutes. One line per bot per minute.
            if (now >= _nextMarchCatchupLog)
            {
                _nextMarchCatchupLog = now + 60_000;
                Log.Info($"RVR_MARCH_CATCHUP bot=\"{bot.Name}\" id={bot.DatabaseID} target={targetId} " +
                         $"toSlot={(int)Vector3.Distance(new(bot.X, bot.Y, bot.Z), formation)} " +
                         $"toLeader={(int)Vector2.Distance(new(bot.X, bot.Y), new(leader.X, leader.Y))} " +
                         $"toKeep={(int)Vector2.Distance(new(bot.X, bot.Y), new(keep.X, keep.Y))} " +
                         $"groupLeader={bot.Group?.LivingLeader == bot} groupSize={bot.Group?.MemberCount ?? 1} " +
                         $"ownLeaderRegion={(bot.Group?.LivingLeader as GameBot)?.CurrentRegionID} region={bot.CurrentRegionID} " +
                         $"returningAfterRelease={bot.IsReturningAfterRelease} waitingAtKeep={bot.WaitingAtFrontierKeep} " +
                         $"deaths={bot.PersistentRecord?.DeathCount} moving={bot.IsMoving} " +
                         // Why the group's own leader was not followed (the bot chases the march leader's slot instead).
                         $"marchLeader=\"{leader.Name}\" ownLeader=\"{(bot.Group?.LivingLeader as GameBot)?.Name}\" " +
                         $"ownLeaderIsMarchLeader={ownLeader == leader} ownLeaderMarching={ownLeader != null && AutonomousRvrEventLayer.IsMarching(targetId, ownLeader)} " +
                         $"ownLeaderToMarchLeader={(ownLeader == null ? -1 : (int)Vector2.Distance(new(ownLeader.X, ownLeader.Y), new(leader.X, leader.Y)))} " +
                         $"directiveDynamic={_groupDirective?.IsDynamic} directiveLeader=\"{_groupDirective?.Leader?.Name}\" " +
                         $"speed={bot.movementComponent?.CurrentSpeed} maxSpeed={bot.MaxSpeed} inCombat={bot.InCombat} " +
                         $"casting={bot.IsCasting} crowdControlled={bot.IsCrowdControlled} resting={bot.IsRecoveryResting} " +
                         $"fsm={(bot.Brain as BotBrain)?.FSM?.GetCurrentState()?.StateType} slotUnreachable={AutonomousMarchSlotMemory.IsUnreachable(bot.CurrentRegionID, formation.X, formation.Y, now)} " +
                         $"columnAlive={army.Length} hp={bot.HealthPercent} power={bot.ManaPercent} end={bot.EndurancePercent} " +
                         $"ownLeaderHp={ownLeader?.HealthPercent} speedMultiplier={bot.BuffBonusMultCategory1.Get((int)eProperty.MaxSpeed):0.00} " +
                         $"harmfulEffects=[{DescribeHarmfulEffects(bot)}] ownLeaderSpeed={ownLeader?.movementComponent?.CurrentSpeed}/{ownLeader?.MaxSpeed} " +
                         // Where the bot is and where it is being sent (a group walked 40,000 units away from the keep with no event logged).
                         $"at={(int)bot.X},{(int)bot.Y} slot={(int)formation.X},{(int)formation.Y} marchLeaderAt={(int)leader.X},{(int)leader.Y} " +
                         $"leaderToKeep={(int)Vector2.Distance(new(leader.X, leader.Y), new(keep.X, keep.Y))} destination=\"{_rvrDestination?.Id}\" " +
                         $"mode={(AutonomousMarchSlotMemory.IsUnreachable(bot.CurrentRegionID, formation.X, formation.Y, now) ? "keepTravel (slot unreachable)" : "slot")} " +
                         $"roadPoint={_marchRoadIndex + 1}/{_marchRoadPoints?.Length ?? 0} " +
                         $"step=\"{bot.PersistentRecord?.Activity}\" lastPathCaller=\"{_lastIssuePathCaller}\" issued={(_issuedRouteDestination.HasValue ? $"{(int)_issuedRouteDestination.Value.X},{(int)_issuedRouteDestination.Value.Y}" : "none")}");
            }
            // Owner 2026-11-14: far from its place, a marcher walks the march leader's own road (AutonomousMarchRoad).
            if (TryWalkArmyRoad(bot, targetId, now))
            {
                SetRvrStatus(bot, "Marching with the army", keep.Name, $"On the army's road behind {leader.Name}");
                return true;
            }
            // Owner 2026-11-04: it replanned on every turn (about 170 ms each; 213 of 235 long ticks in an hour were marching
            // bots). A bot already walking keeps its route for a few seconds; one that stands replans at once.
            if (AutonomousMarchSlotMemory.IsUnreachable(bot.CurrentRegionID, formation.X, formation.Y, now))
            {
                // Owner 2026-11-25: a plain member never plans the keep route; it follows its own group leader.
                // Only a group leader (or a solo marcher) keeps the direct keep road.
                if (_groupDirective?.IsDynamic == true && _groupDirective.Leader != bot)
                {
                    FollowDynamicGroupLeader(bot, _groupDirective);
                    SetRvrStatus(bot, "Marching with the army", keep.Name,
                        "The place beside the leader is out of reach; following its group leader");
                    return true;
                }
                // Owner 2026-12-08: a raid's group leader walks to the march leader itself and never passes it on the keep route
                // (AutonomousRvrEventLayer.RaidUnreachableSlotGoesToLeader). The leader's own spot is not a column slot, so a failed
                // route there marks nothing (AutonomousMarchSlotMemory).
                Vector2 keepAt = new(keep.X, keep.Y);
                if (AutonomousRvrEventLayer.RaidUnreachableSlotGoesToLeader(raidMarch,
                        bot.CurrentZone != null && bot.CurrentZone == leader.CurrentZone,
                        Vector2.Distance(new(bot.X, bot.Y), keepAt), Vector2.Distance(new(leader.X, leader.Y), keepAt)))
                {
                    if (AutonomousMarchRepath.ShouldReplan(bot.IsMoving, now, _nextMarchRepath))
                    {
                        _nextMarchRepath = now + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
                        _marchSlotOrdered = null;
                        IssuePath(bot, new(leader.X, leader.Y, leader.Z), retargetWhileMoving: true);
                    }
                    SetRvrStatus(bot, "Marching with the army", keep.Name, $"The place beside {leader.Name} is out of reach; walking to the leader");
                    return true;
                }
                FollowKeepTravel(bot, _rvrDestination);
                SetRvrStatus(bot, "Marching with the army", keep.Name, "The place beside the leader is out of reach; walking to the keep");
                return true;
            }
            if (AutonomousMarchRepath.ShouldReplan(bot.IsMoving, now, _nextMarchRepath))
            {
                _nextMarchRepath = now + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
                _marchSlotOrdered = formation;
                IssuePath(bot, formation, retargetWhileMoving: true);
            }
        }
        SetRvrStatus(bot, "Marching with the army", keep.Name, $"In formation behind {leader.Name}");
        return true;
    }

    /// <summary>Distance between the march leader and the formation centre of each other group of the army.</summary>
    public const int ArmyGroupSpacing = 450;
}
