using System.Collections.Generic;
using System.Linq;
using DOL.Logging;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Owner 2026-12-21: the order in which a player's resurrection chooses a dead target it was not given (a dead gamebot
	/// cannot be targeted in the client): players, then the player's companions, then the group, then the rest of the
	/// realm; the nearest first within each rank. Pure apart from <see cref="Log"/>.
	/// </summary>
	public static class ResurrectionAutoTarget
	{
		private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		public enum Rank { Player = 0, Companion = 1, Group = 2, Realm = 3 }

		/// <summary>A companion counts as the player's only when it is in the player's group.</summary>
		public static Rank RankOf(bool isPlayer, bool isCompanion, bool sameGroup) =>
			isPlayer ? Rank.Player : !sameGroup ? Rank.Realm : isCompanion ? Rank.Companion : Rank.Group;

		public static (T item, Rank rank, long distanceSquared) Pick<T>(IEnumerable<(T item, Rank rank, long distanceSquared)> candidates)
			where T : class =>
			candidates.Where(c => c.item != null).OrderBy(c => c.rank).ThenBy(c => c.distanceSquared).FirstOrDefault();

		public static void Log(GamePlayer caster, GameLiving target, Rank rank, int distance, int candidates)
		{
			if (log.IsInfoEnabled)
				log.Info($"PLAYER_RESURRECT_AUTO_TARGET player=\"{caster.Name}\" target=\"{target.Name}\" rank={rank} " +
					$"distance={distance} candidates={candidates} region={caster.CurrentRegionID}");
		}

		/// <summary>
		/// Owner 2026-12-21: why a player's resurrection did not raise anyone (stage begin, end or interrupt), or that it was
		/// cast. A failed check's message already reached the player; this line keeps it for the log check.
		/// </summary>
		public static void LogOutcome(GamePlayer caster, GameLiving target, string stage, string detail)
		{
			if (log.IsInfoEnabled)
				log.Info($"PLAYER_RESURRECT_{stage} player=\"{caster.Name}\" target=\"{target?.Name ?? "none"}\" {detail} " +
					$"region={caster.CurrentRegionID}");
		}
	}
}
