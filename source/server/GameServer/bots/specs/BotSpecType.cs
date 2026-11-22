namespace DOL.GS
{
    public enum eHand
    {
        None = -1,
        oneHand,
        twoHand,
        leftHand,
    }

    public enum eSpecType
    {
        None = -1,

        MatterCab,
        BodyCab,
        SpiritCab,

        RejuvCleric,
        EnhanceCleric,
        SmiteCleric,

        RejuvFriar,
        EnhanceFriar,
        StaffFriar,

        MatterSorc,
        BodySorc,
        MindSorc,

        EarthTheur,
        IceTheur,
        AirTheur,

        EarthWiz,
        IceWiz,
        FireWiz,

        DeathsightNecro,
        PainworkingNecro,

        RegrowthBard,
        NurtureBard,
        MusicBard,
        BattleBard,

        RegrowthDruid,
        NurtureDruid,
        NatureDruid,

        LightEld,
        ManaEld,
        VoidEld,

        LightEnchanter,
        ManaEnchanter,
        EnchantmentEnchanter,

        LightMenta,
        ManaMenta,
        MentaMenta,

        ArborealAnimist,
        CreepingAnimist,
        VerdantAnimist,

        RegrowthWarden,
        NurtureWarden,
        BattleWarden,

        DarkSpirit,
        SuppSpirit,

        MendShaman,
        AugShaman,
        SubtShaman,

        DarkRune,
        RuneRune,

        AugHealer,

        DarkBone,
        SuppBone,
        ArmyBone,

        OneHanded,
        TwoHanded,
        DualWield,
        LeftAxe,
        Ranged,
        Mid,
        Instrument,
        OneHandAndShield,
        TwoHandAndShield,
        DualWieldAndShield,

        OneHandHybrid,
        TwoHandHybrid,

        // Isolated Sluaghbinder bot plans.  These values are appended so the
        // existing persisted plans for every other class keep their numeric
        // meaning across restarts.
        SluaghbinderBulwark,
        SluaghbinderBane,
        SluaghbinderCovenant,

        // Added builds (owner 2026-10-29, issues 10/18): appended so saved plans keep their numeric meaning.
        DeathServantNecro,
        SoulrendingReaver,
        SpearHunter,

        // Added builds (owner 2026-11-22): appended so saved plans keep their numeric meaning.
        MendHealer,
        HybridSpirit,
        ControllerShaman,
    }
}
