namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-13: the client's /hidenames players should hide players and gamebots, not guards and merchants.
    /// The client sees every gamebot as an NPC, so the NPC create packet marks gamebots (autonomous bots and companions)
    /// with bit 0x80 of its third flags byte, a bit the stock client never reads. The client patch
    /// patch_name_categories.py keeps own-realm gamebots in the "players" name category and moves the other own-realm
    /// NPCs to "monsters"; a client without the patch ignores the bit.
    /// </summary>
    public static class BotNameCategory
    {
        public const byte Flags3Bit = 0x80;

        public static byte Flags3(byte flags3, bool isGameBot) => isGameBot ? (byte)(flags3 | Flags3Bit) : flags3;
    }
}
