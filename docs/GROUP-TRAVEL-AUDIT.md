# Group travel audit (owner 2026-11-25)

One patrol method moves every autonomous group:

- a member follows its leader (`FollowDynamicGroupLeader`) through `TryGroupTravel`;
- the leader holds the group at 600/300 (`HoldForOwnGroup`) and then walks its own road;
- the initial rendezvous and the final posts are the agreed exceptions;
- at the end of an RvR event the whole party returns to the border keep of the event region before a new objective, even when nobody died
  (`ReturnToBorderKeep`); the released wait at the gate and the regroup is complete only when every member is there. The same rule
  applies to defense, assault, third realm and relic events, and to every autonomous RvR party, including the groups of a
  multi-group army/coalition: each of those parties returns to the border keep of its event region and reunites there before a new
  objective. The army's march itself is unchanged: each group follows its own leader and the group leaders follow the march leader.
  The rule does not apply to player-led groups, PvE or BG (for now).

The audit checks that no **follower** directly plans a keep or roam route through
`FollowKeepTravel`, `TravelToDefensivePost` or `IssueVariedRvrPath`. The grep is:

```text
rg -n "FollowKeepTravel\(|TravelToDefensivePost\(|IssueVariedRvrPath\(" source/server/GameServer/bots/autonomous
```

## Allowed call sites

| Call site | Who reaches it | Why it is allowed |
|---|---|---|
| `AutonomousWorldBotController.Battleground.cs` (`FollowKeepTravel`, `TravelToDefensivePost`, `IssueVariedRvrPath`) | The squad leader, or a solo battleground bot | The follower branch returns through `TryBattlegroundGroupTravel` before the leader logic. |
| `AutonomousWorldBotController.Rally.cs` `HandleSiegeRally`, bounded keep route | The attacker leader or a solo responder | An attacker follower is sent through `TryRvrGroupTravel` first and follows its leader. |
| `AutonomousWorldBotController.Rally.cs` `HandleSiegeRally`, no validated rally post / post route | The leader or a solo responder; a follower only at a final post or the initial rendezvous | `TryRvrKeepGroupTravel` handles defender/third-realm followers until the final post; attacker followers are gated through `TryRvrGroupTravel` in both the distant-responder and no-post branches. |
| `AutonomousWorldBotController.Rally.cs` `TryMarchWithArmy`, march leader | The march leader | The leader owns the army road. |
| `AutonomousWorldBotController.Rally.cs` `TryMarchWithArmy`, unreachable slot | A group leader or a solo marcher | A plain member now follows its own group leader; only a group leader keeps the direct keep road. |
| `AutonomousWorldBotController.Rally.cs` `TravelToDefensivePost` -> `FollowKeepTravel` | The leader, or a follower at its final post | The final post is the agreed exception. |
| `AutonomousWorldBotController.cs` defended keep | The leader, or a follower at its final post | `TryRvrKeepGroupTravel` follows first; a follower falls through only for the final post. |
| `AutonomousWorldBotController.cs` keep/roam navigation | The leader, or a follower at a final post / initial rendezvous | The follower gate calls `TryRvrKeepGroupTravel` or `TryRvrGroupTravel` before this block. |
| `AutonomousWorldBotController.cs` `TravelRvrObjective` keep/roam | The leader, or a follower at a final post / initial rendezvous | The helper at the top handles normal follower travel; the direct call is the exception fallback. |

## Tests that pin the method

- `UT_AutonomousGroupTravelPolicy`: follower vs leader decision, initial rendezvous and final post.
- `UT_RvrCombatPace` and `UT_GroupMarchCohesion`: 600/300 hold and resume radii.
- `UT_RealmRaidStableTravel`: the shared group ticket, including a party shorter than eight.
- `UT_GroupStatusText`: PvE, RvR and battleground hold/help names and logs.
