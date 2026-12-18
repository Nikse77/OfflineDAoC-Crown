using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class QuickCastECSGameEffect : ECSGameAbilityEffect
    {
        public QuickCastECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            EffectType = eEffect.QuickCast;
        }

        public const int DURATION = 3000;

        public override ushort Icon => 0x0190;
        // A bot can hold the effect too (RvrQuickCast): no client to translate for.
        public override string Name => Owner is GamePlayer player
            ? LanguageMgr.GetTranslation(player.Client, "Effects.QuickCastEffect.Name")
            : "Quickcast";
        public override bool HasPositiveEffect => true;

        public override long GetRemainingTimeForClient()
        {
            return 0;
        }

        public override void OnStartEffect()
        {
            if (Owner is GamePlayer player)
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client, "Effects.QuickCastEffect.YouActivatedQC"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            Owner.TempProperties.RemoveProperty(Spells.SpellHandler.INTERRUPT_TIMEOUT_PROPERTY);
        }

        public override void OnStopEffect() { }

        public void Cancel(bool playerCancel)
        {
            if (playerCancel)
            {
                if (Owner is GamePlayer player)
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client, "Effects.QuickCastEffect.YourNextSpellNoQCed"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            End(playerCancel);
        }
    }
}
