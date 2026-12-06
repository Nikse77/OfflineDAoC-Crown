using System.Collections.Generic;
using System.Linq;
using OfflineDaoc.Configuration;
using OfflineDaoc.Launcher;
using DOL.GS;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>The dashboard's models as the answers of the web service.</summary>
internal static class WebMapper
{
    private static string? OrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    public static StatusDto Status(Picture? picture, bool refreshing)
    {
        if (picture == null)
            return new StatusDto(null, refreshing, "Unknown", 0, 0, new(), null);
        DashboardSnapshot snapshot = picture.Snapshot;
        var realms = new Dictionary<string, RealmCountDto>();
        foreach (string realm in new[] { "Albion", "Midgard", "Hibernia" })
            realms[realm] = new RealmCountDto(snapshot.Bots.Count(bot => bot.Realm == realm && bot.IsOnline),
                snapshot.Bots.Count(bot => bot.Realm == realm));
        AiDelayDto? delay = snapshot.BotAiDelay is { } report ? new AiDelayDto(report.AverageMs, report.PeakMs, report.Samples) : null;
        return new StatusDto(picture.UpdatedUtc, refreshing, snapshot.ServerState, snapshot.ServerMemoryMb,
            snapshot.Bots.Count(bot => bot.IsOnline), realms, delay);
    }

    public static TaskDto Task(BotRow bot) => new(OrNull(bot.ObjectiveExpiresUtc), OrNull(bot.GroupTaskExpiresUtc), bot.HasGroupTaskClock,
        bot.TaskTimerPaused, bot.TaskRemainingMilliseconds, OrNull(bot.MeetUpDeadlineUtc));

    public static BotDto Bot(BotRow bot) => new(bot.BotId, bot.Name, bot.Realm, bot.RaceName, bot.Gender, bot.ClassName, bot.Level,
        bot.ZoneName, bot.Activity, bot.State, bot.CanDelete,
        bot.GroupId.Length == 0 ? null : new GroupRefDto(bot.GroupId, bot.GroupPhase, bot.GroupGoal, bot.GroupStatus, bot.GroupLeaderName,
            bot.GroupRendezvousName, bot.GroupPullerName, bot.GroupRole),
        new ObjectiveRefDto(bot.ObjectiveKind, bot.ObjectiveAssignmentId, bot.ObjectiveAssignedUtc, bot.ObjectivePhase), Task(bot));

    /// <summary>A party is an RvR one when its members are on an RvR task.</summary>
    public static string GroupKind(GroupRow group) =>
        group.Members.Any(member => member.ObjectiveKind.Equals("RvR", StringComparison.OrdinalIgnoreCase)) ? "rvr" : "pve";

    public static GroupDto Group(GroupRow group) => new(group.GroupId, group.Realm, GroupKind(group), group.Phase, group.SharedGoal,
        group.Status, group.LeaderName, group.LeaderZone, group.RendezvousName, group.PullerName,
        group.Members.Count > 0 ? Task(group.Members[0]) : new TaskDto(null, null, false, false, 0, null),
        group.Members.Select(member => new GroupMemberDto(member.BotId, member.Name, member.ClassName, member.Level, member.GroupRole,
            member.IsOnline, member.ZoneName)).ToList());

    public static PopulationSummaryDto PopulationSummary(IEnumerable<BotRow> bots) => new(
        PopulationBreakdown.Build(bots.Select(bot =>
                new PopulationBot(bot.Level, bot.ObjectiveKind, bot.IsOnline, bot.IsParked, bot.DeletionQueued)))
            .Select(row => new PopulationSummaryRowDto(row.Band, row.SoloPve, row.GroupPve, row.RvR, row.Battleground,
                row.Parked, row.Offline, row.Other, row.Total, row.IsTotal))
            .ToList());

    public static ObjectiveDto Objective(RvrObjective item) => new(item.Id, item.Kind, item.Name, item.Owner, item.State, item.Phase,
        item.Location, item.Carrier, item.Forces, item.CooldownMilliseconds, item.PhaseRemainingMilliseconds, item.IsCatalogOnly,
        item.IsActiveEvent, item.IsActiveEvent ? item.Attacker : string.Empty);

    public static ParticipantDto Participant(EventParticipant item) => new(item.EventId, item.GroupId, item.Name, item.Realm,
        item.Location, item.Activity, item.X, item.Y, item.Z);

    public static BattlegroundDto Battleground(BattlegroundStatus item) => new(item.Name, item.MinLevel, item.MaxLevel, item.CentralKeep,
        item.Owner, new RealmCountsDto(item.AlbionInside, item.MidgardInside, item.HiberniaInside),
        new RealmCountsDto(item.AlbionTravelling, item.MidgardTravelling, item.HiberniaTravelling), item.Monsters);

    public static KeepDto Keep(KeepRow item) => new(item.Name, item.Location, item.Realm, item.OriginalRealm, item.Level, item.ClaimedBy);

    public static LeaderDto Leader(LeaderRow item) => new(item.Position, item.Name, item.Realm, item.Kind, item.ClassName, item.Level,
        item.RealmRank, item.RealmPoints, item.RealmPosition);

    public static RulerDto Ruler(RulerRow item) => new(item.Realm, item.Role, item.Name, item.Kind, item.ClassName, item.Level,
        item.ZoneName, item.RealmPoints, item.AppointedUtc.ToUniversalTime().ToString("O"));

    public static List<RulerDto> Rulers(IEnumerable<RulerRow>? rows) =>
        (rows ?? []).Select(Ruler).ToList();

    public static WantedDto Wanted(WantedRow item) => new(item.Position, item.Name, item.Realm, item.Kind, item.ClassName, item.Streak,
        item.Value, item.State, item.Zone, item.RealmPosition);

    public static StreakRecordDto StreakRecord(StreakRecordRow item) => new(item.Position, item.Name, item.Realm, item.Kind, item.ClassName,
        item.Streak, item.When, item.State, item.RealmPosition);

    public static ListingDto Listing(AuctionRow item) => new(item.ItemName, item.Seller, item.ItemLevel, item.Quantity, item.CurrentBid,
        item.Buyout, item.BuyoutCopper, item.Expires, item.State);

    public static SaleDto Sale(SaleRow item) => new(item.Sold, item.Realm, item.ItemName, item.Quantity, item.Seller, item.Buyer, item.Price);

    public static RecordDto Record(RealmEventRecord item) => new(item.Id, item.EventId, item.Name, item.Kind, item.Realm,
        OrNull(item.StartedUtc), OrNull(item.EndedUtc), item.Phase, item.Outcome, item.Details, item.Assigned, item.Present);

    public static PopulationSettingsDto AutoPopulation(PopulationSettings settings) => new(settings.Enabled,
        settings.TargetPerRealm, settings.Cap36To49, settings.Cap50, settings.TotalCap,
        settings.CreationMinutes, settings.CreationBatch, settings.CapMinutes);

    public static OptionsDto Options(DashboardSnapshot snapshot) => new(snapshot.PlayerXpRate, snapshot.BotXpRate, snapshot.MakeMeGm,
        snapshot.RvrAnnouncements, snapshot.PveAnnouncements, snapshot.LoginMinimumLevel, snapshot.LoginMaximumLevel,
        snapshot.StartupRampMinutes, snapshot.PopulationEnabled, snapshot.AutoFace, snapshot.ManaRegenModifier,
        snapshot.EnduranceRegenModifier, snapshot.FairplayMode, snapshot.SendAlliedBots, snapshot.SendEnemyBots,
        snapshot.ClientVisibilityDistance, snapshot.YuleHelmets, snapshot.BotRr3RpRate);

    private static GoalWeightsDto Weights(BotGoalWeights weights) =>
        new(weights.SoloPve, weights.GroupPve, weights.RvR, weights.Battlegrounds);

    public static GoalsDto Goals(BotGoalSettings settings) =>
        new(Weights(settings.Levels1To14), Weights(settings.Levels15To19), Weights(settings.Levels20To24),
            Weights(settings.Levels25To29), Weights(settings.Levels30To35), Weights(settings.Levels36To49),
            Weights(settings.Level50));
}
