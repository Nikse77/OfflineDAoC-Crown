using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		 "&duel",
		 ePrivLevel.Player,
		 "Duel another player or bot",
		 "/duel challenge|accept|decline|cancel|surrender")]
	public class DuelCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private const string DUEL_STARTER_WEAK = "DuelStarter";
		private const string CHALLENGE_TARGET_WEAK = "DuelTarget";

		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "duel"))
				return;

			switch (client.Player.CurrentRegionID)
			{
				case 10:
				case 101:
				case 201:
					DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Duel.SafeZone"), new object[] { });
					return;
			}

			if (args.Length > 1)
			{
				switch (args[1].ToLower())
				{
					case "challenge":
						Challenge(client);
						return;
					case "accept":
						Accept(client);
						return;
					case "decline":
						Decline(client);
						return;
					case "cancel":
						Cancel(client);
						return;
					case "surrender":
						Surrender(client);
						return;
				}
			}

			client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Duel.DuelOptions"), eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
		}

		private static void Challenge(GameClient client)
		{
			GameLiving target = client.Player.TargetObject as GameLiving;

			if (target == null || target == client.Player ||
				(target is not GamePlayer && target is not GameBot))
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.NeedTarget");
				return;
			}

			if (!CheckDuelStart(client.Player, target))
				return;

			if (target is GameBot bot)
			{
				if (!BotDuelEligibility.CanAccept(bot, client.Player, out string reason))
				{
					DuelMessage(client.Player, "Scripts.Players.Duel.TargetDeclines", bot.Name);
					client.Out.SendMessage($"That bot will not duel now ({reason}).", eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
					return;
				}

				GameDuel duel = new(client.Player, bot);
				duel.Start();
				DuelMessage(client.Player, "Scripts.Players.Duel.TargetAccept", bot.Name);
				DuelMessage(client.Player, "Scripts.Players.Duel.YouAccept");
				DuelMessage(bot, "Scripts.Players.Duel.ChallengesYou", client.Player.Name);
				return;
			}

			GamePlayer targetPlayer = (GamePlayer)target;

			WeakRef weak = client.Player.TempProperties.GetProperty<WeakRef>(CHALLENGE_TARGET_WEAK);
			if (weak != null && weak.Target is GamePlayer outstanding)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.YouAlreadyChallenging", outstanding.Name);
				return;
			}

			weak = client.Player.TempProperties.GetProperty<WeakRef>(DUEL_STARTER_WEAK);
			if (weak != null && weak.Target is GamePlayer starter)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.YouAlreadyConsidering", starter.Name);
				return;
			}

			if (targetPlayer.TempProperties.GetProperty<WeakRef>(DUEL_STARTER_WEAK) != null)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.TargetAlreadyConsidering", targetPlayer.Name);
				return;
			}

			if (targetPlayer.TempProperties.GetProperty<WeakRef>(CHALLENGE_TARGET_WEAK) != null)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.TargetAlreadyChallenging", targetPlayer.Name);
				return;
			}

			targetPlayer.TempProperties.SetProperty(DUEL_STARTER_WEAK, new WeakRef(client.Player));
			client.Player.TempProperties.SetProperty(CHALLENGE_TARGET_WEAK, new WeakRef(targetPlayer));
			DuelMessage(client.Player, "Scripts.Players.Duel.YouChallenge", targetPlayer.Name);
			DuelMessage(targetPlayer, "Scripts.Players.Duel.ChallengesYou", client.Player.Name);
		}

		private static void Accept(GameClient client)
		{
			WeakRef weak = client.Player.TempProperties.GetProperty<WeakRef>(DUEL_STARTER_WEAK);

			if (weak == null || weak.Target is not GamePlayer starter)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.ConsideringDuel");
				return;
			}

			if (!CheckDuelStart(client.Player, starter))
				return;

			GameDuel duel = new(starter, client.Player);
			duel.Start();
			DuelMessage(starter, "Scripts.Players.Duel.TargetAccept", client.Player.Name);
			DuelMessage(client.Player, "Scripts.Players.Duel.YouAccept");
			client.Player.TempProperties.RemoveProperty(DUEL_STARTER_WEAK);
			starter.TempProperties.RemoveProperty(CHALLENGE_TARGET_WEAK);
		}

		private static void Decline(GameClient client)
		{
			WeakRef weak = client.Player.TempProperties.GetProperty<WeakRef>(DUEL_STARTER_WEAK);
			client.Player.TempProperties.RemoveProperty(DUEL_STARTER_WEAK);

			if (weak == null || weak.Target is not GamePlayer starter)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.NotInDuel");
				return;
			}

			starter.TempProperties.RemoveProperty(CHALLENGE_TARGET_WEAK);
			DuelMessage(starter, "Scripts.Players.Duel.TargetDeclines", client.Player.Name);
			DuelMessage(client.Player, "Scripts.Players.Duel.YouDecline", starter.Name);
		}

		private static void Cancel(GameClient client)
		{
			WeakRef weak = client.Player.TempProperties.GetProperty<WeakRef>(CHALLENGE_TARGET_WEAK);
			client.Player.TempProperties.RemoveProperty(CHALLENGE_TARGET_WEAK);

			if (weak == null || weak.Target is not GamePlayer target)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.YouHaventChallenged");
				return;
			}

			target.TempProperties.RemoveProperty(DUEL_STARTER_WEAK);
			DuelMessage(target, "Scripts.Players.Duel.TargetCancel", client.Player.Name);
			DuelMessage(client.Player, "Scripts.Players.Duel.YouCancel");
		}

		private static void Surrender(GameClient client)
		{
			GameLiving target = client.Player.DuelPartner;

			if (target == null)
			{
				DuelMessage(client.Player, "Scripts.Players.Duel.NotInDuel");
				return;
			}

			client.Player.Duel?.Stop();
			DuelMessage(client.Player, "Scripts.Players.Duel.YouSurrender", target.Name);
			DuelMessage(target, "Scripts.Players.Duel.TargetSurrender", client.Player.Name);
			Message.SystemToArea(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Duel.PlayerVsPlayer", client.Player.Name, target.Name), eChatType.CT_Emote, client.Player, target);
		}

		private static bool CheckDuelStart(GameLiving source, GameLiving target)
		{
			if (!GameServer.ServerRules.IsSameRealm(source, target, true))
			{
				DuelMessage(source, "Scripts.Players.Duel.EnemyRealm");
				return false;
			}

			if (InDuel(source))
			{
				DuelMessage(source, "Scripts.Players.Duel.YouInDuel");
				return false;
			}

			if (InDuel(target))
			{
				DuelMessage(source, "Scripts.Players.Duel.TargetInDuel", target.Name);
				return false;
			}

			if (target.InCombat)
			{
				DuelMessage(source, "Scripts.Players.Duel.TargetInCombat", target.Name);
				return false;
			}

			if (source.InCombat)
			{
				DuelMessage(source, "Scripts.Players.Duel.YouInCombat");
				return false;
			}

			// Owner 2026-12-02: a player may duel their own companion when the group is
			// exactly the two of them. Every other grouped target keeps the old refusal.
			bool companionDuo = target is GameBot bot && source is GamePlayer player &&
				BotDuelEligibility.IsCompanionDuo(bot, player);

			if (target.Group != null && !companionDuo)
			{
				DuelMessage(source, "Scripts.Players.Duel.TargetInGroup", target.Name);
				return false;
			}

			if (source.Group != null && !companionDuo)
			{
				DuelMessage(source, "Scripts.Players.Duel.YouInGroup");
				return false;
			}

			if (source.Health < source.MaxHealth)
			{
				DuelMessage(source, "Scripts.Players.Duel.YouHealth");
				return false;
			}

			if (target.Health < target.MaxHealth)
			{
				DuelMessage(source, "Scripts.Players.Duel.TargetHealth", target.Name);
				return false;
			}

			return true;
		}

		private static bool InDuel(GameLiving living) =>
			GameDuel.DuelPartnerOf(living) != null;

		private static void DuelMessage(GameLiving living, string key, params object[] args)
		{
			// Real players do not implement IGamePlayer (only GameBot does).
			// A bot's dummy GameClient has no Out packet lib; use the living's
			// Out directly so a challenge to a bot cannot throw.
			IPacketLib output;
			string language;

			switch (living)
			{
				case GamePlayer player:
					output = player.Client?.Out;
					language = player.Client?.Account?.Language ?? "EN";
					break;
				case IGamePlayer bot:
					output = bot.Out;
					language = bot.Client?.Account?.Language ?? "EN";
					break;
				default:
					return;
			}

			string text = args.Length switch
			{
				0 => LanguageMgr.GetTranslation(language, key),
				1 => LanguageMgr.GetTranslation(language, key, args[0]),
				_ => LanguageMgr.GetTranslation(language, key, args[0], args[1])
			};
			output?.SendMessage(text, eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
		}
	}
}
