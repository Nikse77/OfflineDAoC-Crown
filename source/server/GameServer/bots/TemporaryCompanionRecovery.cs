using System;
using System.Linq;
using DOL.AI.Brain;
using DOL.Events;

namespace DOL.GS
{
    /// <summary>Ephemeral /spawn helpers only. Never changes persistent character recovery.</summary>
    public static class TemporaryCompanionRecovery
    {
        public const int MaximumLeaderDistance = 3000;
        public const int CheckIntervalMilliseconds = 2000;

        public static bool CanReleaseToOwner(bool temporary, bool active, bool sameGroup,
            bool ownerAlive, bool ownerActive, bool partyInCombat) =>
            temporary && active && sameGroup && ownerAlive && ownerActive && !partyInCombat;

        public static bool CanReleaseToOwner(GameBot companion)
        {
            GamePlayer owner = companion?.Owner;
            bool sameGroup = owner != null && companion.Group != null && companion.Group == owner.Group &&
                companion.Group.IsInTheGroup(companion) && companion.Group.IsInTheGroup(owner);
            return companion != null && CanReleaseToOwner(companion.IsTemporaryGroupHelper,
                companion.ObjectState == GameObject.eObjectState.Active, sameGroup,
                owner?.IsAlive == true, owner?.ObjectState == GameObject.eObjectState.Active,
                HasPartyCombat(companion) || HasCombatNearOwner(owner));
        }

        /// <summary>
        /// Owner 2026-11-12: a dead /spawn helper is released at once - no 20 or 90 second wait, no combat check - when its owner has just
        /// released after dying, and when its owner is far away (another region or beyond <see cref="MaximumLeaderDistance"/>), where no
        /// raise can reach it. The owner must be alive, active and in the helper's group. Pure.
        /// </summary>
        public static bool ReleasesAtOnce(bool temporary, bool active, bool sameGroup, bool ownerAlive, bool ownerActive,
            bool ownerReleased, bool ownerFar) =>
            temporary && active && sameGroup && ownerAlive && ownerActive && (ownerReleased || ownerFar);

        public static bool ReleasesAtOnce(GameBot companion)
        {
            GamePlayer owner = companion?.Owner;
            if (owner == null) return false;
            bool sameGroup = companion.Group != null && companion.Group == owner.Group &&
                companion.Group.IsInTheGroup(companion) && companion.Group.IsInTheGroup(owner);
            bool far = companion.CurrentRegionID != owner.CurrentRegionID || !companion.IsWithinRadius(owner, MaximumLeaderDistance);
            return ReleasesAtOnce(companion.IsTemporaryGroupHelper, companion.ObjectState == GameObject.eObjectState.Active, sameGroup,
                owner.IsAlive, owner.ObjectState == GameObject.eObjectState.Active, companion.OwnerReleasedSinceDeath, far);
        }

        /// <summary>The player released after dying: every dead helper of that player is released now, not at its next check.</summary>
        public static void RegisterOwnerRelease() => GameEventMgr.AddHandlerUnique(GamePlayerEvent.Released, OnOwnerReleased);

        private static void OnOwnerReleased(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer { Group: { } group } owner) return;
            foreach (GameBot helper in group.GetMembersInTheGroup().OfType<GameBot>()
                         .Where(member => member.IsTemporaryGroupHelper && member.Owner == owner && !member.IsAlive).ToArray())
                helper.ReleaseWithOwner();
        }

        // The frontier raid aggro leash: a raid bot chasing an enemy gamebot far from the player (its own part of the
        // raid still busy) is recalled anyway once nothing is fighting near the player, so roamer chases never drag the
        // raid away. PvE fights keep the normal recall rules.
        public static bool FrontierChaseLeash(GameBot companion) =>
            CompanionRaid.IsMember(companion) && CompanionPvpEngagement.FrontierRaidAggro(companion.Owner) &&
            CompanionPvpEngagement.Enemy(companion.Owner, companion.TargetObject as GameLiving) &&
            !HasCombatNearOwner(companion.Owner);

        private static bool HasCombatNearOwner(GamePlayer owner) => owner?.Group != null &&
            owner.Group.GetMembersInTheGroup().Any(member => member.IsAlive &&
                member.CurrentRegionID == owner.CurrentRegionID && owner.IsWithinRadius(member, MaximumLeaderDistance) &&
                (member.InCombat || member.IsAttacking ||
                 member.ControlledBrain?.Body is { IsAlive: true, InCombat: true } ||
                 member is GameBot { Brain: BotBrain { HasAggro: true } }));

        public static bool ShouldRecall(bool temporary, bool alive, bool active, bool sameGroup,
            bool followsOwner, bool riding, bool ownerRiding, bool sameRegion, int distance, bool released) =>
            temporary && alive && active && sameGroup && followsOwner && !riding &&
            (released || !ownerRiding && (!sameRegion || distance > MaximumLeaderDistance));

        public static bool HasPartyCombat(GameBot companion)
        {
            if (companion?.Group == null) return false;
            return companion.Group.GetMembersInTheGroup().Any(member =>
                member.IsAlive && member.CurrentRegionID == companion.CurrentRegionID &&
                companion.IsWithinRadius(member, MaximumLeaderDistance) &&
                (member.InCombat || member.IsAttacking ||
                 member.ControlledBrain?.Body is { IsAlive: true, InCombat: true } ||
                 member is GameBot { Brain: BotBrain { HasAggro: true } }));
        }

        public static bool CanPrioritizeOwnerResurrection(bool temporary, bool companionAlive, bool ownerAlive,
            bool sameGroup, bool followsOwner, bool hasLearnedResurrection, bool partyInCombat) =>
            temporary && companionAlive && !ownerAlive && sameGroup && followsOwner &&
            hasLearnedResurrection && !partyInCombat;
    }
}
