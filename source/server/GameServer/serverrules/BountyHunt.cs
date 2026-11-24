using System;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: the bounty points of a kill and the kill streak that makes a victim worth more. Only a level 50 who
    /// gives the deathblow to a level 50 of another realm earns them (outside the battlegrounds), they go whole to who gave the
    /// deathblow, and the victim is worth the base value, or, from a streak of 2, the base plus the base for each kill of the streak.
    /// The streak grows with each valid deathblow, is cleared by the death of its owner and is saved with the character or the
    /// bot. A victim killed again within the realm point window is worth nothing and does not grow the streak. Players and
    /// gamebots earn alike from their own deathblows; a pet or a companion gives its owner the realm points, not the
    /// bounty points or the streak.
    /// </summary>
    public static partial class BountyHunt
    {
        internal const string LastDeathTickProperty = "bounty.hunt.last.death.tick";

        /// <summary>Whether a deathblow earns bounty points: both level 50, of two realms, not in a battleground.</summary>
        public static bool Qualifies(int killerLevel, int victimLevel, eRealm killerRealm, eRealm victimRealm, bool inBattleground) =>
            !inBattleground && killerLevel == RequiredLevel && victimLevel == RequiredLevel &&
            killerRealm != eRealm.None && victimRealm != eRealm.None && killerRealm != victimRealm;

        /// <summary>
        /// The keep outposts' bounty point bonus of the killer's realm (+5%, else +3%), cut to whole points like the old payment did:
        /// 33 points with the 5% bonus are 34, 11 are still 11.
        /// </summary>
        public static long WithKeepBonus(long value, bool hasFivePercent, bool hasThreePercent) =>
            hasFivePercent ? value + (long)(value / 100.0 * 5) : hasThreePercent ? value + (long)(value / 100.0 * 3) : value;

        /// <summary>False when the victim died less than the window ago (the repeat-kill window of the realm points).</summary>
        public static bool IsWorthKilling(long previousDeathTick, long nowTick, long windowMilliseconds) =>
            previousDeathTick < 0 || nowTick - previousDeathTick >= windowMilliseconds;

        private static int StreakOf(GameLiving living) => living switch
        {
            GamePlayer player => player.KillStreak,
            GameBot { PersistentRecord: { } record } => record.KillStreak,
            _ => 0,
        };

        private static void SetStreak(GameLiving living, int streak)
        {
            switch (living)
            {
                case GamePlayer player:
                    player.KillStreak = streak;
                    break;
                case GameBot { PersistentRecord: { } record } bot when record.KillStreak != streak:
                    record.KillStreak = streak;
                    bot.MarkAutonomousStateDirty();
                    AutonomousBotStatusPersistence.Queue(bot);
                    break;
            }
        }

        /// <summary>Keeps the streak if it is the longest the character ever had, with the moment it first was (the caller saves).</summary>
        private static void NoteRecord(GameLiving living, int streak)
        {
            string now = DateTime.UtcNow.ToString("O");
            switch (living)
            {
                case GamePlayer player when IsNewRecord(streak, player.BestKillStreak):
                    player.BestKillStreak = streak;
                    player.BestKillStreakUtc = now;
                    break;
                case GameBot { PersistentRecord: { } record } when IsNewRecord(streak, record.BestKillStreak):
                    record.BestKillStreak = streak;
                    record.BestKillStreakUtc = now;
                    break;
            }
        }

        /// <summary>
        /// Called for the death of a player or of a persistent gamebot, whoever killed it. The victim's streak is read, then
        /// cleared; the killer, if it counts, is paid and its own streak grows.
        /// </summary>
        public static void OnKilled(GameLiving victim, GameObject killer)
        {
            if (victim == null)
                return;

            long now = GameLoop.GameLoopTime;
            long previousDeath = victim.TempProperties.GetProperty<long>(LastDeathTickProperty, -1);
            victim.TempProperties.SetProperty(LastDeathTickProperty, now);

            int streak = StreakOf(victim);
            // A streak that ended with this death may not have been noted yet (one that was running before the records existed).
            NoteRecord(victim, streak);
            SetStreak(victim, 0);

            GameLiving killerLiving = killer as GameLiving;
            GameLiving credited = AutonomousBotRealmPointRewards.ResolveRootRewardOwner(killerLiving);
            // Owner 2026-11-24: a pet or a companion gives its owner the realm points, not the bounty points or the streak.
            if (killerLiving == null || !ReferenceEquals(credited, killerLiving))
                return;
            if (credited is not (GamePlayer or GameBot { IsAutonomousWorldBot: true, IsTemporaryGroupHelper: false }) ||
                !Qualifies(credited.Level, victim.Level, credited.Realm, victim.Realm, victim.CurrentZone?.IsBG == true) ||
                !IsWorthKilling(previousDeath, now, Math.Max(0, Properties.RP_WORTH_SECONDS) * 1000L))
                return;

            long value = WithKeepBonus(ValueOf(victim.Level, streak),
                KeepBonusMgr.RealmHasBonus(eKeepBonusType.Bounty_Points_5, credited.Realm),
                KeepBonusMgr.RealmHasBonus(eKeepBonusType.Bounty_Points_3, credited.Realm));
            switch (credited)
            {
                case GamePlayer player:
                    lock (player.AwardLock)
                    {
                        player.GainBountyPoints(value, false, false, true);
                        player.KillStreak++;
                        NoteRecord(player, player.KillStreak);
                        player.Out.SendMessage(
                            $"{AutonomousNameMask.NameFor(player, victim, 0, true)} was worth {value} bounty points" +
                            (streak >= StreakThatRaisesTheValue ? $" (a streak of {streak} kills)." : "."),
                            PacketHandler.eChatType.CT_Important, PacketHandler.eChatLoc.CL_SystemWindow);
                    }
                    break;
                case GameBot { PersistentRecord: { } record } bot:
                    record.BountyPoints += value;
                    record.KillStreak++;
                    NoteRecord(bot, record.KillStreak);
                    bot.MarkAutonomousStateDirty();
                    AutonomousBotStatusPersistence.Queue(bot);
                    break;
            }
        }
    }
}
