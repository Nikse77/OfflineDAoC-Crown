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
    }
}
