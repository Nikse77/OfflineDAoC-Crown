using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Who can hurt a scripted named monster. Many named-monster scripts accepted damage only from a
    /// player or a summoned pet, so gamebots (NPCs) hit for nothing: Summoner's Hall's summoners and
    /// Grand Summoner Govannon, Legion, and named monsters in Hall of the Corrupt, Marfach Caverns,
    /// Tur Suil and elsewhere could never be killed by bots. Bots count like players.
    /// </summary>
    public static class NamedMobDamage
    {
        public static bool CountsAsAttacker(GameObject source) =>
            source is GamePlayer || source is GameSummonedPet || source is GameBot;
    }

    /// <summary>
    /// Owner 2026-12-19 ("i bot ... non devono prendere target inutili"): a scripted monster no bot gains anything by fighting,
    /// such as one immune to its damage. Bots neither pick nor keep it as a target and spend no crowd control on it
    /// (<c>BotBrain.IsUselessTarget</c>); a player still may.
    /// </summary>
    public interface IUselessBotTarget { }

    /// <summary>
    /// Owner 2026-12-19 ("i bot vanno equiparati ai player in questi casi"): whom a named monster's mechanic picks, bots like
    /// players: a live human player (privilege level 1) or a live gamebot, in the world.
    /// </summary>
    public static class NamedMobVictims
    {
        /// <summary>Pure.</summary>
        public static bool Counts(bool alive, bool active, bool humanPlayer, bool bot) => alive && active && (humanPlayer || bot);

        public static bool Counts(GameLiving living) => living != null &&
            Counts(living.IsAlive, living.ObjectState == GameObject.eObjectState.Active,
                living is GamePlayer player && player.Client?.Account?.PrivLevel == 1, living is GameBot);

        public static IEnumerable<GameLiving> InRadius(GameObject origin, ushort radius) =>
            origin.GetPlayersInRadius(radius).Cast<GameLiving>()
                .Concat(origin.GetNPCsInRadius(radius).OfType<GameBot>())
                .Where(Counts);

        /// <summary>
        /// Owner 2026-12-19 (one shared pick instead of a copy in every script): a victim picked at random now among
        /// <see cref="InRadius"/>, other than <paramref name="exclude"/> (usually the monster's current target) and passing
        /// <paramref name="filter"/>; null when there is none. Looked up afresh at every call: no list kept between picks.
        /// </summary>
        public static GameLiving PickRandom(GameObject origin, ushort radius, GameObject exclude = null, Func<GameLiving, bool> filter = null)
        {
            List<GameLiving> victims = InRadius(origin, radius)
                .Where(victim => victim != exclude && (filter == null || filter(victim)))
                .ToList();
            return victims.Count == 0 ? null : victims[PickIndex(victims.Count, Util.RandomDouble())];
        }

        /// <summary>The index a roll in [0, 1) picks among <paramref name="count"/> victims. Pure.</summary>
        public static int PickIndex(int count, double roll) => Math.Clamp((int)(roll * count), 0, count - 1);

        /// <summary>A victim's class id, for a player as for a bot (0 for neither).</summary>
        public static int ClassId(GameLiving living) => living switch
        {
            GamePlayer player => player.CharacterClass?.ID ?? 0,
            GameBot bot => bot.CharacterClass?.ID ?? 0,
            _ => 0,
        };

        /// <summary>A victim's race id, for a player as for a bot (a bot keeps it in RaceId; 0 for neither).</summary>
        public static int RaceId(GameLiving living) => living switch
        {
            GamePlayer player => player.Race,
            GameBot bot => bot.RaceId,
            _ => 0,
        };

        /// <summary>A victim's race name: the player's own, the race's name for a bot.</summary>
        public static string RaceName(GameLiving living) => living is GamePlayer player ? player.RaceName : ((eRace)RaceId(living)).ToString();
    }
}
