/*
 * Midwinter festival for OpenDAoC.
 *
 * A drop-in server script: copy this file into the server's scripts folder and restart. No SQL is
 * needed; the item templates are created on first start and the GM places the decorations in game.
 *
 * During the season (8 December to 6 January by default) each capital gets a realm tree with
 * presents, a Yule fire and banners, and a gift giver standing beside it. Every player can collect
 * one Midwinter Gift a day (per account by default). A gift is an ordinary item: keep it, trade it,
 * or use it to open it. A player who collects a gift on every day the server was up during the
 * season gets a gold ornament with the last one.
 *
 * Nothing here runs per tick or per player: one timer checks the date once a minute, the claim
 * state is kept in memory, and database writes go to a background thread.
 *
 * This program is free software; you can redistribute it and/or modify it under the terms of the
 * GNU General Public License as published by the Free Software Foundation; either version 2 of the
 * License, or (at your option) any later version.
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Scripts.Midwinter
{
	/// <summary>
	/// Settings. Change them here and restart the server.
	/// </summary>
	public static class MidwinterConfig
	{
		// Owner 2026-12-12: one switch disables the whole event, as if the date were outside the season.
		[ServerProperty("world", "disable_winter_event",
			"Disable the whole Midwinter event (trees, Jack Frost, gifts and Yule helmets) as if the date were outside 8 December - 6 January. Default false.", false)]
		public static bool DisableWinterEvent;

		// Season, inclusive, in server-local time. The season may cross the new year.
		public const int StartMonth = 12;
		public const int StartDay = 8;
		public const int EndMonth = 1;
		public const int EndDay = 6;

		// true: one gift a day per account (stops alt farming). false: one a day per character.
		public static readonly bool PerAccount = true;

		// Money a gift can hold, in copper. 10000 copper = 1 gold. MoneyCap is a hard limit.
		public const long MoneyMin = 5000;
		public const long MoneyMax = 20000;
		public const long MoneyCap = 50000;

		// Relative weights of what a gift holds. Set one to 0 to leave it out.
		public const int WeightDecoration = 45;
		public const int WeightOrnament = 35;
		public const int WeightMoney = 20;

		// Minimum time between two interactions with the gift giver, or two gift openings, per player.
		public const int InteractCooldownMs = 1500;

		// The gift giver.
		public const string GiverName = "Jack Frost";
		public const string GiverGuild = "Midwinter";
		// NPC models are monsters.csv rows: 2349 is retail's Jack Frost (Winter_JackFrost),
		// 2348 and 2350 are the Winterlords. All three are in the 1.127 and 1.130 clients.
		public const ushort GiverModelAlb = 2349;
		public const ushort GiverModelMid = 2349;
		public const ushort GiverModelHib = 2349;

		// Where the tree stands when no GM has placed one (region, x, y, z, heading).
		// These are next to the capitals' entrances; use /midwinter tree here to move them.
		public static readonly MidwinterPlacement DefaultAlb = new(eRealm.Albion, 10, 36337, 30745, 7991, 0);
		// Jordheim: the open lawn north of the market stalls. Tir na Nog: clear of the cavern wall.
		// Both were placed by a GM on a test server and checked in game.
		public static readonly MidwinterPlacement DefaultMid = new(eRealm.Midgard, 101, 34122, 31560, 7915, 2048);
		public static readonly MidwinterPlacement DefaultHib = new(eRealm.Hibernia, 201, 31154, 37483, 7716, 1060);

		// File (under the server's config folder) that keeps the GM placements and the days the
		// server was up during the season.
		public const string StateFileName = "midwinter-state.txt";
	}

	public sealed class MidwinterPlacement
	{
		public eRealm Realm;
		public ushort Region;
		public int X;
		public int Y;
		public int Z;
		public ushort Heading;

		public MidwinterPlacement(eRealm realm, ushort region, int x, int y, int z, ushort heading)
		{
			Realm = realm;
			Region = region;
			X = x;
			Y = y;
			Z = z;
			Heading = heading;
		}
	}

	/// <summary>
	/// Season dates, day numbers and the test date override.
	/// </summary>
	public static class MidwinterCalendar
	{
		// Set by /midwinter date, for testing. Not saved.
		private static DateTime? _dateOverride;

		public static DateTime? DateOverride
		{
			get => _dateOverride;
			set => _dateOverride = value?.Date;
		}

		public static DateTime Today => _dateOverride ?? DateTime.Now.Date;

		/// <summary>
		/// The season that contains this date, or false out of season.
		/// </summary>
		public static bool TryGetSeason(DateTime date, out DateTime start, out DateTime end)
		{
			if (MidwinterConfig.DisableWinterEvent)
			{
				start = end = default;
				return false;
			}

			date = date.Date;
			DateTime startThisYear = new(date.Year, MidwinterConfig.StartMonth, MidwinterConfig.StartDay);
			bool crossesYear = MidwinterConfig.EndMonth < MidwinterConfig.StartMonth;

			if (date >= startThisYear)
				start = startThisYear;
			else if (crossesYear)
				start = startThisYear.AddYears(-1);
			else
			{
				start = end = default;
				return false;
			}

			end = new DateTime(start.Year + (crossesYear ? 1 : 0), MidwinterConfig.EndMonth, MidwinterConfig.EndDay);

			if (date > end)
			{
				start = end = default;
				return false;
			}

			return true;
		}

		public static bool InSeason => TryGetSeason(Today, out _, out _);

		/// <summary>
		/// The season's year (the year it starts in) and today's day number in it, from 0.
		/// </summary>
		public static bool TryGetDay(out int seasonYear, out int dayIndex, out int lastDayIndex)
		{
			if (!TryGetSeason(Today, out DateTime start, out DateTime end))
			{
				seasonYear = dayIndex = lastDayIndex = 0;
				return false;
			}

			seasonYear = start.Year;
			dayIndex = (Today - start).Days;
			lastDayIndex = (end - start).Days;
			return true;
		}
	}

	/// <summary>
	/// Item templates. Created on first start if missing, then kept in memory.
	/// Templates are never deleted, so players keep their items if the script is removed.
	/// </summary>
	public static class MidwinterItems
	{
		// Item and object models are objects.csv rows (not the model file numbers in its third column).
		public const int ModelTreeAlb = 4116, ModelTreeMid = 4117, ModelTreeHib = 4118;
		public const int ModelPresentTall = 4119, ModelPresentSmall = 4120;
		public const int ModelBannerAlb = 4122, ModelBannerHib = 4123, ModelBannerMid = 4124;
		public const int ModelYuleFire = 4135;
		public const int ModelOrnament = 4134, ModelGoldOrnament = 4131;

		// The gift's model row also sets its inventory icon. Row 4120 (Winter Present Small) has the
		// client's placeholder icon, a skull, and no row has a present icon, so the gift uses the
		// wooden box (row 602). It has no ground model: a dropped gift isn't drawn.
		public const int ModelGift = 602;

		public const string GiftId = "midwinter_gift";
		public const string OrnamentPrefix = "midwinter_ornament_";
		public const string GoldOrnamentPrefix = "midwinter_ornament_gold_";

		// Housing decorations a gift can hold: id, name, model, object type, realm (None: any realm).
		// Indoor items go on a floor or wall inside the house. Garden items go in the yard, through
		// the house's Garden window (Shift + right-click the house, then Garden).
		// There's no Midwinter Light: its row (4140) draws the same model as the Albion tree (4141).
		private static readonly (string Id, string Name, int Model, eObjectType Type, eRealm Realm)[] _decorationDefs =
		{
			("midwinter_wreath_snow", "Snowy Midwinter Wreath", 4128, eObjectType.HouseWallObject, eRealm.None),
			("midwinter_wreath_spray", "Midwinter Spray", 4129, eObjectType.HouseWallObject, eRealm.None),
			("midwinter_wreath_swag", "Midwinter Swag", 4130, eObjectType.HouseWallObject, eRealm.None),
			("midwinter_wreath_knot", "Midwinter Knot", 4132, eObjectType.HouseWallObject, eRealm.None),
			("midwinter_wreath_red", "Red Midwinter Wreath", 4133, eObjectType.HouseWallObject, eRealm.None),
			("midwinter_brazier", "Midwinter Brazier", 4138, eObjectType.HouseFloorObject, eRealm.None),
			("midwinter_candle_stand", "Midwinter Candle Stand", 4139, eObjectType.HouseFloorObject, eRealm.None),
			("midwinter_tree_alb_small", "Small Midwinter Tree (Albion)", 4141, eObjectType.HouseFloorObject, eRealm.Albion),
			("midwinter_tree_hib_small", "Small Midwinter Tree (Hibernia)", 4142, eObjectType.HouseFloorObject, eRealm.Hibernia),
			("midwinter_tree_mid_small", "Small Midwinter Tree (Midgard)", 4143, eObjectType.HouseFloorObject, eRealm.Midgard),
			("midwinter_garden_candle_stand", "Midwinter Garden Candle Stand", 4154, eObjectType.GardenObject, eRealm.None),
			("midwinter_garden_presents_large", "Large Midwinter Presents", 4155, eObjectType.GardenObject, eRealm.None),
			("midwinter_garden_presents_small", "Small Midwinter Presents", 4156, eObjectType.GardenObject, eRealm.None),
			("midwinter_garden_sleigh", "Midwinter Sleigh", 4157, eObjectType.GardenObject, eRealm.None),
			("midwinter_garden_banner_alb", "Midwinter Banner (Albion)", 4151, eObjectType.GardenObject, eRealm.Albion),
			("midwinter_garden_banner_hib", "Midwinter Banner (Hibernia)", 4152, eObjectType.GardenObject, eRealm.Hibernia),
			("midwinter_garden_banner_mid", "Midwinter Banner (Midgard)", 4153, eObjectType.GardenObject, eRealm.Midgard),
			("midwinter_garden_tree_alb", "Midwinter Yard Tree (Albion)", 4158, eObjectType.GardenObject, eRealm.Albion),
			("midwinter_garden_tree_hib", "Midwinter Yard Tree (Hibernia)", 4159, eObjectType.GardenObject, eRealm.Hibernia),
			("midwinter_garden_tree_mid", "Midwinter Yard Tree (Midgard)", 4160, eObjectType.GardenObject, eRealm.Midgard),
		};

		public static DbItemTemplate Gift { get; private set; }

		// The decorations a player of each realm can find: those for any realm plus their own realm's.
		private static Dictionary<eRealm, DbItemTemplate[]> _decorationsByRealm = new();

		public static DbItemTemplate[] DecorationsFor(eRealm realm)
		{
			return _decorationsByRealm.TryGetValue(realm, out DbItemTemplate[] list) ? list : Array.Empty<DbItemTemplate>();
		}

		// Ornaments are per season year; looked up or created when the season is known.
		private static readonly Dictionary<int, DbItemTemplate> _ornaments = new();
		private static readonly Dictionary<int, DbItemTemplate> _goldOrnaments = new();
		private static readonly object _ornamentLock = new();

		public static void Load()
		{
			Gift = GetOrCreate(GiftId, "Midwinter Gift", ModelGift, eObjectType.GenericItem, t =>
			{
				t.ClassType = typeof(MidwinterGiftItem).FullName;
				t.Description = "A wrapped Midwinter gift. Use it to open it, or give it to a friend.";
			});

			List<DbItemTemplate> shared = new();
			Dictionary<eRealm, List<DbItemTemplate>> own = new()
			{
				[eRealm.Albion] = new(),
				[eRealm.Midgard] = new(),
				[eRealm.Hibernia] = new(),
			};

			foreach (var def in _decorationDefs)
			{
				DbItemTemplate template = GetOrCreate(def.Id, def.Name, def.Model, def.Type, t => t.Item_Type = 14);

				if (def.Realm == eRealm.None)
					shared.Add(template);
				else
					own[def.Realm].Add(template);
			}

			Dictionary<eRealm, DbItemTemplate[]> byRealm = new();

			foreach (var pair in own)
			{
				List<DbItemTemplate> list = new(shared);
				list.AddRange(pair.Value);
				byRealm[pair.Key] = list.ToArray();
			}

			_decorationsByRealm = byRealm;

			if (MidwinterCalendar.TryGetDay(out int year, out _, out _))
			{
				GetOrnament(year, false);
				GetOrnament(year, true);
			}
		}

		/// <summary>
		/// The keepsake ornament for a season year. Cached; created the first time a year is used.
		/// </summary>
		public static DbItemTemplate GetOrnament(int seasonYear, bool gold)
		{
			Dictionary<int, DbItemTemplate> cache = gold ? _goldOrnaments : _ornaments;

			lock (_ornamentLock)
			{
				if (cache.TryGetValue(seasonYear, out DbItemTemplate template))
					return template;

				string id = (gold ? GoldOrnamentPrefix : OrnamentPrefix) + seasonYear.ToString(CultureInfo.InvariantCulture);
				string name = gold ? $"Midwinter Ornament {seasonYear}, Gold" : $"Midwinter Ornament {seasonYear}";

				template = GetOrCreate(id, name, gold ? ModelGoldOrnament : ModelOrnament, eObjectType.GenericItem, t =>
				{
					t.Description = gold
						? $"Given to those who came for their gift every day of Midwinter {seasonYear}."
						: $"A keepsake from Midwinter {seasonYear}.";
				});

				cache[seasonYear] = template;
				return template;
			}
		}

		private static DbItemTemplate GetOrCreate(string id, string name, int model, eObjectType type, Action<DbItemTemplate> setup)
		{
			DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(id);

			if (template != null)
				return template;

			template = new DbItemTemplate
			{
				Id_nb = id,
				Name = name,
				Model = model,
				Object_Type = (int) type,
				Item_Type = 0,
				Level = 1,
				Weight = 1,
				Price = 0,
				Quality = 100,
				Condition = 50000,
				MaxCondition = 50000,
				Durability = 50000,
				MaxDurability = 50000,
				IsTradable = true,
				IsDropable = true,
				IsPickable = true,
				CanDropAsLoot = false,
				MaxCount = 1,
				PackSize = 1,
				Realm = 0,
			};

			setup?.Invoke(template);
			bool added = GameServer.Database.AddObject(template);
			Midwinter.Log.Info($"Midwinter: created item template {id}, saved: {added}");
			return template;
		}
	}

	/// <summary>
	/// Who has collected which days. Kept in memory; read once per account (or character) from the
	/// custom params that the server already loaded with it, and written on a background thread.
	/// </summary>
	public static class MidwinterClaims
	{
		// One bit per season day; bit 63 marks the gold ornament as given.
		private const int RewardBit = 63;

		private sealed class Entry
		{
			public ulong Mask;
			public DataObject Row;
		}

		private static readonly ConcurrentDictionary<string, Entry> _entries = new();
		private static readonly BlockingCollection<DataObject> _writes = new();
		private static Thread _writer;

		public static void Start()
		{
			if (_writer != null)
				return;

			_writer = new Thread(WriteLoop) { IsBackground = true, Name = "Midwinter DB writer" };
			_writer.Start();
		}

		public static void Stop()
		{
			_writes.CompleteAdding();
		}

		private static void WriteLoop()
		{
			foreach (DataObject row in _writes.GetConsumingEnumerable())
			{
				try
				{
					if (row.IsPersisted)
						GameServer.Database.SaveObject(row);
					else
						GameServer.Database.AddObject(row);
				}
				catch (Exception e)
				{
					Midwinter.Log.Error($"Midwinter: could not save a claim: {e.Message}");
				}
			}
		}

		private static string KeyName(int seasonYear) => "midwinter_" + seasonYear.ToString(CultureInfo.InvariantCulture);

		// GamePlayer.DBCharacter was internal until OpenDAoC-Core 2026-07 (763dfd1), so a script can't
		// name it on older servers. One cached reflection lookup works on both, and runs only once per
		// player and season (the result is cached in _entries).
		private static readonly PropertyInfo _dbCharacter = typeof(GamePlayer).GetProperty(
			"DBCharacter", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

		private static DbCoreCharacter CharacterRecord(GamePlayer player) => _dbCharacter?.GetValue(player) as DbCoreCharacter;

		private static string Owner(GamePlayer player) => MidwinterConfig.PerAccount ? player.Client.Account.Name : player.InternalID;

		private static Entry GetEntry(GamePlayer player, int seasonYear)
		{
			string owner = Owner(player);
			string cacheKey = owner + "|" + seasonYear.ToString(CultureInfo.InvariantCulture);

			return _entries.GetOrAdd(cacheKey, _ =>
			{
				string keyName = KeyName(seasonYear);
				Entry entry = new();

				// The custom params were loaded with the account or character: no query here.
				if (MidwinterConfig.PerAccount)
				{
					DbAccountXCustomParam[] rows = player.Client.Account.CustomParams;

					if (rows != null)
					{
						foreach (DbAccountXCustomParam row in rows)
						{
							if (row.KeyName == keyName)
							{
								entry.Row = row;
								entry.Mask = ParseMask(row.Value);
								break;
							}
						}
					}

					entry.Row ??= new DbAccountXCustomParam(owner, keyName, "0");
				}
				else
				{
					DbCoreCharacterXCustomParam[] rows = CharacterRecord(player)?.CustomParams;

					if (rows != null)
					{
						foreach (DbCoreCharacterXCustomParam row in rows)
						{
							if (row.KeyName == keyName)
							{
								entry.Row = row;
								entry.Mask = ParseMask(row.Value);
								break;
							}
						}
					}

					entry.Row ??= new DbCoreCharacterXCustomParam(owner, keyName, "0");
				}

				return entry;
			});
		}

		private static ulong ParseMask(string value)
		{
			return ulong.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong mask) ? mask : 0;
		}

		public enum ClaimResult
		{
			Claimed,
			AlreadyClaimed,
			OutOfSeason,
		}

		/// <summary>
		/// Marks today as claimed. goldReward is true when this claim completes the season.
		/// </summary>
		public static ClaimResult TryClaim(GamePlayer player, out int seasonYear, out bool goldReward)
		{
			goldReward = false;

			if (!MidwinterCalendar.TryGetDay(out seasonYear, out int day, out int lastDay))
				return ClaimResult.OutOfSeason;

			Entry entry = GetEntry(player, seasonYear);
			ulong dayBit = 1UL << day;

			lock (entry)
			{
				if ((entry.Mask & dayBit) != 0)
					return ClaimResult.AlreadyClaimed;

				entry.Mask |= dayBit;

				// The gold ornament comes with the last day's gift, if every day the server was up
				// has been claimed.
				ulong upDays = MidwinterState.UpDays(seasonYear) | dayBit;
				ulong rewardBit = 1UL << RewardBit;

				if (day == lastDay && (entry.Mask & rewardBit) == 0 && (entry.Mask & upDays) == upDays)
				{
					entry.Mask |= rewardBit;
					goldReward = true;
				}

				string value = entry.Mask.ToString("x", CultureInfo.InvariantCulture);

				if (entry.Row is CustomParam param)
					param.Value = value;
			}

			_writes.Add(entry.Row);
			return ClaimResult.Claimed;
		}

		public static int ClaimedDays(GamePlayer player, int seasonYear)
		{
			ulong mask = GetEntry(player, seasonYear).Mask & ~(1UL << RewardBit);
			return BitOperations.PopCount(mask);
		}

		/// <summary>
		/// For testing: forget a player's claims for this season (memory and database).
		/// </summary>
		public static void Reset(GamePlayer player, int seasonYear)
		{
			Entry entry = GetEntry(player, seasonYear);

			lock (entry)
			{
				entry.Mask = 0;

				if (entry.Row is CustomParam param)
					param.Value = "0";
			}

			_writes.Add(entry.Row);
		}
	}

	/// <summary>
	/// GM placements and the days the server was up, saved in a small text file.
	/// </summary>
	public static class MidwinterState
	{
		private static readonly object _lock = new();
		private static readonly Dictionary<eRealm, MidwinterPlacement> _placements = new();
		private static readonly Dictionary<int, ulong> _upDays = new();
		private static string _path;

		public static void Load()
		{
			_path = Path.Combine(GameServer.Instance.Configuration.RootDirectory, "config", MidwinterConfig.StateFileName);

			lock (_lock)
			{
				_placements[eRealm.Albion] = MidwinterConfig.DefaultAlb;
				_placements[eRealm.Midgard] = MidwinterConfig.DefaultMid;
				_placements[eRealm.Hibernia] = MidwinterConfig.DefaultHib;

				if (!File.Exists(_path))
					return;

				foreach (string raw in File.ReadAllLines(_path))
				{
					string line = raw.Trim();

					if (line.Length == 0 || line[0] == '#')
						continue;

					string[] f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

					try
					{
						// tree <realm> <region> <x> <y> <z> <heading>
						if (f[0] == "tree" && f.Length == 7)
						{
							eRealm realm = (eRealm) byte.Parse(f[1], CultureInfo.InvariantCulture);
							_placements[realm] = new MidwinterPlacement(realm,
								ushort.Parse(f[2], CultureInfo.InvariantCulture),
								int.Parse(f[3], CultureInfo.InvariantCulture),
								int.Parse(f[4], CultureInfo.InvariantCulture),
								int.Parse(f[5], CultureInfo.InvariantCulture),
								ushort.Parse(f[6], CultureInfo.InvariantCulture));
						}
						// up <seasonYear> <hex mask>
						else if (f[0] == "up" && f.Length == 3)
							_upDays[int.Parse(f[1], CultureInfo.InvariantCulture)] = ulong.Parse(f[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
					}
					catch (Exception)
					{
						Midwinter.Log.Warn($"Midwinter: ignoring a bad line in {_path}: {line}");
					}
				}
			}
		}

		public static MidwinterPlacement GetPlacement(eRealm realm)
		{
			lock (_lock)
				return _placements.TryGetValue(realm, out MidwinterPlacement p) ? p : null;
		}

		public static void SetPlacement(MidwinterPlacement placement)
		{
			lock (_lock)
				_placements[placement.Realm] = placement;

			SaveInBackground();
		}

		public static void RemovePlacement(eRealm realm)
		{
			lock (_lock)
				_placements.Remove(realm);

			SaveInBackground();
		}

		public static ulong UpDays(int seasonYear)
		{
			lock (_lock)
				return _upDays.TryGetValue(seasonYear, out ulong mask) ? mask : 0;
		}

		/// <summary>
		/// Records that the server is up today. Returns true if today was not yet recorded.
		/// </summary>
		public static bool MarkUp(int seasonYear, int day)
		{
			ulong bit = 1UL << day;

			lock (_lock)
			{
				_upDays.TryGetValue(seasonYear, out ulong mask);

				if ((mask & bit) != 0)
					return false;

				_upDays[seasonYear] = mask | bit;
			}

			SaveInBackground();
			return true;
		}

		private static void SaveInBackground()
		{
			string text;

			lock (_lock)
			{
				StringBuilder sb = new();
				sb.AppendLine("# Midwinter state, written by the Midwinter script. Safe to delete out of season.");
				sb.AppendLine("# tree <realm> <region> <x> <y> <z> <heading>");

				foreach (MidwinterPlacement p in _placements.Values)
					sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"tree {(byte) p.Realm} {p.Region} {p.X} {p.Y} {p.Z} {p.Heading}"));

				sb.AppendLine("# up <season year> <days the server was up, hex bit mask>");

				foreach (KeyValuePair<int, ulong> pair in _upDays)
					sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"up {pair.Key} {pair.Value:x}"));

				text = sb.ToString();
			}

			string path = _path;

			Task.Run(() =>
			{
				try
				{
					File.WriteAllText(path, text);
				}
				catch (Exception e)
				{
					Midwinter.Log.Error($"Midwinter: could not write {path}: {e.Message}");
				}
			});
		}
	}

	/// <summary>
	/// Per-player cooldown for the gift giver and gift opening. Spam costs a dictionary lookup.
	/// </summary>
	public static class MidwinterCooldown
	{
		private static readonly ConcurrentDictionary<string, long> _last = new();

		public static bool Allow(GamePlayer player)
		{
			long now = GameLoop.GameLoopTime;
			string key = player.InternalID;

			if (_last.TryGetValue(key, out long last) && now - last < MidwinterConfig.InteractCooldownMs)
				return false;

			_last[key] = now;
			return true;
		}
	}

	/// <summary>
	/// The gift item. Using it opens it.
	/// </summary>
	public class MidwinterGiftItem : GameInventoryItem
	{
		public MidwinterGiftItem() : base() { }
		public MidwinterGiftItem(DbItemTemplate template) : base(template) { }
		public MidwinterGiftItem(DbItemUnique template) : base(template) { }
		public MidwinterGiftItem(DbInventoryItem item) : base(item) { }

		public override bool Use(GamePlayer player)
		{
			if (!MidwinterCooldown.Allow(player))
				return true;

			long started = Stopwatch.GetTimestamp();
			Open(player);
			Midwinter.Measure("open", started);
			return true;
		}

		private void Open(GamePlayer player)
		{
			int total = MidwinterConfig.WeightDecoration + MidwinterConfig.WeightOrnament + MidwinterConfig.WeightMoney;

			if (total <= 0)
				return;

			int roll = Util.Random(total - 1);
			int seasonYear = MidwinterCalendar.TryGetDay(out int year, out _, out _) ? year : DateTime.Now.Year;
			DbItemTemplate content = null;
			long money = 0;

			DbItemTemplate[] decorations = MidwinterItems.DecorationsFor(player.Realm);

			if (roll < MidwinterConfig.WeightDecoration && decorations.Length > 0)
				content = decorations[Util.Random(decorations.Length - 1)];
			else if (roll < MidwinterConfig.WeightDecoration + MidwinterConfig.WeightOrnament)
				content = MidwinterItems.GetOrnament(seasonYear, false);
			else
				money = Math.Min(MidwinterConfig.MoneyCap, Util.Random((int) MidwinterConfig.MoneyMin, (int) MidwinterConfig.MoneyMax));

			if (content != null)
			{
				if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage("Make room in your backpack before you open the gift.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!player.Inventory.RemoveCountFromStack(this, 1))
					return;

				InventoryLogging.LogInventoryAction(player, "(midwinter)", eInventoryActionType.Other, Template, 1);
				player.Inventory.AddTemplate(GameInventoryItem.Create(content), 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
				InventoryLogging.LogInventoryAction("(midwinter)", player, eInventoryActionType.Other, content, 1);
				player.Out.SendMessage($"You open the gift and find {content.GetName(1, false)}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.Inventory.RemoveCountFromStack(this, 1))
				return;

			InventoryLogging.LogInventoryAction(player, "(midwinter)", eInventoryActionType.Other, Template, 1);
			player.AddMoney(money, "You open the gift and find {0}.");
			InventoryLogging.LogInventoryAction("(midwinter)", player, eInventoryActionType.Other, money);
		}
	}

	/// <summary>
	/// The gift giver beside the tree.
	/// </summary>
	public class MidwinterGiver : GameNPC
	{
		public MidwinterGiver() : base()
		{
			SetOwnBrain(new BlankBrain());
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (!MidwinterCooldown.Allow(player))
				return true;

			long started = Stopwatch.GetTimestamp();
			GiveGift(player);
			Midwinter.Measure("claim", started);
			return true;
		}

		private void GiveGift(GamePlayer player)
		{
			TurnTo(player, 5000);

			if (!player.Inventory.IsSlotsFree(2, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
			{
				SayTo(player, "Your pack is full! Make some room and come back for your gift.");
				return;
			}

			switch (MidwinterClaims.TryClaim(player, out int seasonYear, out bool goldReward))
			{
				case MidwinterClaims.ClaimResult.OutOfSeason:
					SayTo(player, "Midwinter is over. Until next year!");
					return;
				case MidwinterClaims.ClaimResult.AlreadyClaimed:
					SayTo(player, "You've had your gift for today. Come back tomorrow!");
					return;
			}

			player.Inventory.AddTemplate(GameInventoryItem.Create(MidwinterItems.Gift), 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
			InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Other, MidwinterItems.Gift, 1);
			SayTo(player, "Happy Midwinter! Here's a gift for you. Open it, or give it to a friend.");

			if (goldReward)
			{
				DbItemTemplate gold = MidwinterItems.GetOrnament(seasonYear, true);
				player.Inventory.AddTemplate(GameInventoryItem.Create(gold), 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Other, gold, 1);
				SayTo(player, "You came for your gift every day of Midwinter. This golden ornament is for you!");
			}
		}
	}

	/// <summary>
	/// Startup, the season timer and the decorations.
	/// </summary>
	public static class Midwinter
	{
		public static readonly Logging.Logger Log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		private static readonly Dictionary<eRealm, List<GameObject>> _spawned = new();
		private static readonly object _spawnLock = new();
		private static ECSGameTimer _timer;

		[GameServerStartedEvent]
		public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
		{
			try
			{
				MidwinterItems.Load();
				MidwinterState.Load();
				MidwinterClaims.Start();
				_timer = new ECSGameTimer(null, CheckSeason, 1000);
				Log.Info("Midwinter: loaded");
			}
			catch (Exception ex)
			{
				Log.Error($"Midwinter: failed to start: {ex}");
			}
		}

		[ScriptUnloadedEvent]
		public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
		{
			_timer?.Stop();
			DespawnAll();
			MidwinterClaims.Stop();
		}

		/// <summary>
		/// Runs once a minute: spawns or removes the decorations and records the day as an up day.
		/// </summary>
		private static int CheckSeason(ECSGameTimer timer)
		{
			if (MidwinterCalendar.TryGetDay(out int year, out int day, out _))
			{
				MidwinterState.MarkUp(year, day);
				SpawnAll();
			}
			else
				DespawnAll();

			return 60000;
		}

		/// <summary>
		/// Re-checks the season now (after a GM command).
		/// </summary>
		public static void Refresh()
		{
			DespawnAll();
			CheckSeason(null);
		}

		public static int SpawnedRealms
		{
			get
			{
				lock (_spawnLock)
					return _spawned.Count;
			}
		}

		private static void SpawnAll()
		{
			foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
			{
				lock (_spawnLock)
				{
					if (_spawned.ContainsKey(realm))
						continue;
				}

				MidwinterPlacement placement = MidwinterState.GetPlacement(realm);

				if (placement != null)
					Spawn(placement);
			}
		}

		public static void DespawnAll()
		{
			lock (_spawnLock)
			{
				foreach (List<GameObject> objects in _spawned.Values)
				{
					foreach (GameObject obj in objects)
						obj.Delete();
				}

				_spawned.Clear();
			}
		}

		public static void Despawn(eRealm realm)
		{
			lock (_spawnLock)
			{
				if (!_spawned.Remove(realm, out List<GameObject> objects))
					return;

				foreach (GameObject obj in objects)
					obj.Delete();
			}
		}

		private static void Spawn(MidwinterPlacement p)
		{
			if (WorldMgr.GetRegion(p.Region) == null)
			{
				Log.Warn($"Midwinter: region {p.Region} for {p.Realm} isn't loaded, no tree there");
				return;
			}

			List<GameObject> objects = new();
			(ushort tree, ushort banner) = p.Realm switch
			{
				eRealm.Albion => ((ushort) MidwinterItems.ModelTreeAlb, (ushort) MidwinterItems.ModelBannerAlb),
				eRealm.Midgard => ((ushort) MidwinterItems.ModelTreeMid, (ushort) MidwinterItems.ModelBannerMid),
				_ => ((ushort) MidwinterItems.ModelTreeHib, (ushort) MidwinterItems.ModelBannerHib),
			};

			// Offsets are relative to the tree, turned to its heading: (right, forward).
			objects.Add(Static(p, "Midwinter Tree", tree, 0, 0));
			objects.Add(Static(p, "Midwinter Presents", MidwinterItems.ModelPresentTall, -90, 70));
			objects.Add(Static(p, "Midwinter Presents", MidwinterItems.ModelPresentSmall, 80, 90));
			objects.Add(Static(p, "Yule Fire", MidwinterItems.ModelYuleFire, 0, 320));
			objects.Add(Static(p, "Midwinter Banner", banner, -260, 0));
			objects.Add(Static(p, "Midwinter Banner", banner, 260, 0));

			MidwinterGiver giver = new()
			{
				Name = MidwinterConfig.GiverName,
				GuildName = MidwinterConfig.GiverGuild,
				Realm = p.Realm,
				Model = p.Realm switch
				{
					eRealm.Albion => MidwinterConfig.GiverModelAlb,
					eRealm.Midgard => MidwinterConfig.GiverModelMid,
					_ => MidwinterConfig.GiverModelHib,
				},
				Level = 50,
				Size = 50,
				CurrentRegionID = p.Region,
				// Owner 2026-12-11: face 180 degrees away from the tree's heading; he still turns to the player when clicked.
				Heading = (ushort)((p.Heading + 2048) & 0xFFF),
			};

			giver.Flags |= GameNPC.eFlags.PEACE;
			Place(giver, p, 150, 160);
			giver.AddToWorld();
			objects.Add(giver);

			lock (_spawnLock)
				_spawned[p.Realm] = objects;
		}

		private static GameStaticItem Static(MidwinterPlacement p, string name, int model, int right, int forward)
		{
			GameStaticItem item = new()
			{
				Name = name,
				Model = (ushort) model,
				Realm = p.Realm,
				CurrentRegionID = p.Region,
				Heading = p.Heading,
			};

			Place(item, p, right, forward);
			item.AddToWorld();
			return item;
		}

		/// <summary>
		/// Puts obj at an offset from the tree, turned to the tree's heading.
		/// OpenDAoC headings: 0 = +Y, 4096 = a full turn.
		/// </summary>
		private static void Place(GameObject obj, MidwinterPlacement p, int right, int forward)
		{
			double a = p.Heading * 2 * Math.PI / 4096.0;
			double fx = -Math.Sin(a), fy = Math.Cos(a);
			double rx = -fy, ry = fx;
			obj.X = p.X + (int) Math.Round(fx * forward + rx * right);
			obj.Y = p.Y + (int) Math.Round(fy * forward + ry * right);
			obj.Z = p.Z;
		}

		// Timing of claims and gift openings, written to the log at Debug level for measurements.
		private static readonly double _ticksPerMicrosecond = Stopwatch.Frequency / 1_000_000.0;

		public static void Measure(string what, long startedTimestamp)
		{
			if (!Log.IsDebugEnabled)
				return;

			double us = (Stopwatch.GetTimestamp() - startedTimestamp) / _ticksPerMicrosecond;
			Log.Debug($"Midwinter timing: {what} {us:F1} us");
		}
	}

	/// <summary>
	/// GM command.
	/// </summary>
	[CmdAttribute(
		"&midwinter",
		ePrivLevel.GM,
		"Midwinter festival",
		"/midwinter status",
		"/midwinter tree here [alb|mid|hib] - put a realm's tree where you stand, facing your way",
		"/midwinter remove <alb|mid|hib> - take a realm's tree away",
		"/midwinter date <yyyy-mm-dd|clear> - pretend it is another day (testing, not saved)",
		"/midwinter reset - forget your own claims this season (testing)")]
	public class MidwinterCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			GamePlayer player = client.Player;

			if (player == null)
				return;

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			switch (args[1].ToLowerInvariant())
			{
				case "status":
					Status(client, player);
					break;
				case "tree":
					if (args.Length < 3 || args[2].ToLowerInvariant() != "here")
					{
						DisplaySyntax(client);
						return;
					}

					eRealm realm = args.Length >= 4 ? ParseRealm(args[3]) : player.Realm;

					if (realm == eRealm.None)
					{
						DisplaySyntax(client);
						return;
					}

					MidwinterState.SetPlacement(new MidwinterPlacement(realm, player.CurrentRegionID, player.X, player.Y, player.Z, player.Heading));
					Midwinter.Despawn(realm);
					Midwinter.Refresh();
					DisplayMessage(client, $"The {realm} tree now stands here.");
					break;
				case "remove":
					eRealm removeRealm = args.Length >= 3 ? ParseRealm(args[2]) : eRealm.None;

					if (removeRealm == eRealm.None)
					{
						DisplaySyntax(client);
						return;
					}

					MidwinterState.RemovePlacement(removeRealm);
					Midwinter.Despawn(removeRealm);
					DisplayMessage(client, $"The {removeRealm} tree is gone until a GM places it again.");
					break;
				case "date":
					if (args.Length < 3)
					{
						DisplaySyntax(client);
						return;
					}

					if (args[2].ToLowerInvariant() == "clear")
						MidwinterCalendar.DateOverride = null;
					else if (DateTime.TryParseExact(args[2], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
						MidwinterCalendar.DateOverride = date;
					else
					{
						DisplaySyntax(client);
						return;
					}

					Midwinter.Refresh();
					Status(client, player);
					break;
				case "reset":
					if (MidwinterCalendar.TryGetDay(out int year, out _, out _))
					{
						MidwinterClaims.Reset(player, year);
						DisplayMessage(client, "Your claims for this season are forgotten.");
					}
					else
						DisplayMessage(client, "It isn't Midwinter.");

					break;
				default:
					DisplaySyntax(client);
					break;
			}
		}

		private void Status(GameClient client, GamePlayer player)
		{
			string date = MidwinterCalendar.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
			string over = MidwinterCalendar.DateOverride.HasValue ? " (test date)" : string.Empty;

			if (MidwinterCalendar.TryGetDay(out int year, out int day, out int lastDay))
			{
				int up = BitOperations.PopCount(MidwinterState.UpDays(year));
				DisplayMessage(client, $"Midwinter {year}: day {day + 1} of {lastDay + 1}, {date}{over}. Server up on {up} days. Trees out: {Midwinter.SpawnedRealms}. You've claimed {MidwinterClaims.ClaimedDays(player, year)} days.");
			}
			else
				DisplayMessage(client, $"Not Midwinter: {date}{over}. The season runs {MidwinterConfig.StartDay}/{MidwinterConfig.StartMonth} to {MidwinterConfig.EndDay}/{MidwinterConfig.EndMonth}.");

			foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
			{
				MidwinterPlacement p = MidwinterState.GetPlacement(realm);
				DisplayMessage(client, p == null ? $"{realm}: no tree" : $"{realm}: region {p.Region} at {p.X}, {p.Y}, {p.Z}, heading {p.Heading}");
			}
		}

		private static eRealm ParseRealm(string text)
		{
			return text.ToLowerInvariant() switch
			{
				"alb" or "albion" => eRealm.Albion,
				"mid" or "midgard" => eRealm.Midgard,
				"hib" or "hibernia" => eRealm.Hibernia,
				_ => eRealm.None,
			};
		}
	}
}
