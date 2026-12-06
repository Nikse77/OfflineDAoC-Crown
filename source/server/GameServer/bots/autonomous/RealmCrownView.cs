namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: immutable lock-free view of the realm crowns. RealmCrownTracker publishes
    /// a new instance under its lock on every change; equipment packets only read this reference.
    /// </summary>
    public sealed record RealmCrownView(
        GameBot AlbionKing,
        GameBot MidgardKing,
        GameBot HiberniaKing,
        bool AlbionHighKing,
        bool MidgardHighKing,
        bool HiberniaHighKing)
    {
        public static readonly RealmCrownView Empty = new(null, null, null, false, false, false);

        public static RealmCrownView Create(GameBot albionKing, GameBot midgardKing, GameBot hiberniaKing,
            bool albionHighKing, bool midgardHighKing, bool hiberniaHighKing) =>
            new(albionKing, midgardKing, hiberniaKing, albionHighKing, midgardHighKing, hiberniaHighKing);

        public bool IsKing(GameBot bot)
        {
            if (bot == null)
                return false;

            return bot.Realm switch
            {
                eRealm.Midgard => ReferenceEquals(bot, MidgardKing),
                eRealm.Hibernia => ReferenceEquals(bot, HiberniaKing),
                eRealm.Albion => ReferenceEquals(bot, AlbionKing),
                _ => false,
            };
        }

        public bool HasHighKing(eRealm realm) => realm switch
        {
            eRealm.Midgard => MidgardHighKing,
            eRealm.Hibernia => HiberniaHighKing,
            eRealm.Albion => AlbionHighKing,
            _ => false,
        };
    }
}
