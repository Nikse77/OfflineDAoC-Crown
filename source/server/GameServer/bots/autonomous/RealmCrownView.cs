namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: immutable lock-free view of the realm crowns. RealmCrownTracker publishes
    /// a new instance under its lock on every change; equipment packets and map markers only read
    /// this reference. A null High King means the office is vacant (or its session is being cleared
    /// by Quit or the one-second tracker timer).
    /// </summary>
    public sealed record RealmCrownView(
        GameBot AlbionKing,
        GameBot MidgardKing,
        GameBot HiberniaKing,
        GamePlayer AlbionHighKing,
        GamePlayer MidgardHighKing,
        GamePlayer HiberniaHighKing)
    {
        public static readonly RealmCrownView Empty = new(null, null, null, null, null, null);

        public static RealmCrownView Create(GameBot albionKing, GameBot midgardKing, GameBot hiberniaKing,
            GamePlayer albionHighKing, GamePlayer midgardHighKing, GamePlayer hiberniaHighKing) =>
            new(albionKing, midgardKing, hiberniaKing, albionHighKing, midgardHighKing, hiberniaHighKing);

        public bool IsKing(GameBot bot) =>
            bot != null &&
            (ReferenceEquals(bot, AlbionKing) ||
             ReferenceEquals(bot, MidgardKing) ||
             ReferenceEquals(bot, HiberniaKing));

        public bool HasHighKing(eRealm realm) => HighKing(realm) != null;

        public GameBot King(eRealm realm) => realm switch
        {
            eRealm.Midgard => MidgardKing,
            eRealm.Hibernia => HiberniaKing,
            eRealm.Albion => AlbionKing,
            _ => null,
        };

        public GamePlayer HighKing(eRealm realm) => realm switch
        {
            eRealm.Midgard => MidgardHighKing,
            eRealm.Hibernia => HiberniaHighKing,
            eRealm.Albion => AlbionHighKing,
            _ => null,
        };
    }
}
