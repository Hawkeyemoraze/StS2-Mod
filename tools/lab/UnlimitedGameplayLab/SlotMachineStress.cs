using MegaCrit.Sts2.Core.Models.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>
/// Slot Machine: every outcome forced once on a test run (gold, HP, deck, relics, potions), the gold cost, the spin
/// limit, that spinning never uses the rest action, determinism of the natural rolls, and that each outcome's sounds
/// exist in the game. Real-room spins run in the full AutoSlay lab; multiplayer agreement in the two-client lab.
/// </summary>
internal static class SlotMachineStress
{
	private const string HarmonyId = "UnlimitedGameplayLab.Slots";
	private static bool _skipCard;

	/// <summary>FMOD events the base game itself plays (from its decompiled code); a mod event must be one of these.</summary>
	internal static readonly HashSet<string> KnownGameEvents =
	[
		"event:/sfx/ui/gold/gold_1", "event:/sfx/ui/gold/gold_2", "event:/sfx/ui/gold/gold_3", "event:/sfx/heal",
	];

	public static async Task<bool> RunAll()
	{
		List<string> failures = [];
		int checks = 0;
		Harmony harmony = new(HarmonyId);
		try
		{
			// ---- Table, text and sounds ------------------------------------------------------------------------------
			int[] counts = new int[12];
			for (int roll = 0; roll < 100; roll++)
			{
				counts[(int)SlotMachineRestSiteOption.FromRoll(roll, RunSettings.Default.SlotWeights)]++;
			}

			Check(counts.SequenceEqual([5, 10, 5, 12, 8, 10, 10, 5, 15, 8, 5, 7]), $"default odds table (got {string.Join("/", counts)})");
			int[] rollCounts = new int[13];
			for (int roll = 0; roll < RunSettings.Default.SlotRollTotal; roll++)
			{
				rollCounts[(int)SlotMachineRestSiteOption.FromRoll(roll, RunSettings.Default.SlotRollWeights)]++;
			}

			Check(rollCounts[(int)SlotMachineRestSiteOption.Outcome.GrandPrize] == 5 && rollCounts[(int)SlotMachineRestSiteOption.Outcome.Jackpot] == 50,
				$"grand prize is 5 in 1005 rolls, about 0.5% (got {string.Join("/", rollCounts)})");
			Check(SlotMachineRestSiteOption.FromRoll(0, (RunSettings.Default with { SlotJackpotWeight = 0, SlotDoubleWeight = 0, SlotRelicWeight = 0, SlotPotionWeight = 0, SlotRareCardWeight = 0,
				SlotUpgradeWeight = 0, SlotHealWeight = 0, SlotMaxHpWeight = 0, SlotNothingWeight = 0, SlotLoseHpWeight = 0, SlotCurseWeight = 0, SlotLoseGoldWeight = 0 }).SlotRollWeights)
				== SlotMachineRestSiteOption.Outcome.GrandPrize, "grand prize at 100% of the weight always hits");
			foreach (string key in new[] { "name", "description", "descriptionDisabled" })
			{
				Check(LocString.Exists("rest_site_ui", "OPTION_SLOTS." + key), $"text OPTION_SLOTS.{key} exists");
			}

			foreach (SlotMachineRestSiteOption.Outcome outcome in Enum.GetValues<SlotMachineRestSiteOption.Outcome>())
			{
				string[] sounds = SlotMachineRestSiteOption.SoundsFor(outcome);
				Check(sounds.Length > 0 && sounds.All(SoundExists), $"slot {outcome} sounds exist ({string.Join(", ", sounds)})");
				Log.Info($"[UnlimitedGameplayLab] SFX slot outcome={outcome} sounds=[{string.Join(", ", sounds.Select(Describe))}]");
			}

			Check(SlotMachineRestSiteOption.ReelSounds.All(SoundExists), "reel sounds exist");
			foreach (GambleRestSiteOption.Outcome outcome in Enum.GetValues<GambleRestSiteOption.Outcome>())
			{
				string[] sounds = GambleRestSiteOption.SoundsFor(outcome);
				Check(sounds.Length > 0 && sounds.All(SoundExists), $"gamble {outcome} sounds exist ({string.Join(", ", sounds)})");
				Log.Info($"[UnlimitedGameplayLab] SFX gamble outcome={outcome} sounds=[{string.Join(", ", sounds.Select(Describe))}]");
			}

			ModSfx.Play("missing_sound_for_lab.mp3");
			ModSfx.Play("event:/sfx/does/not/exist");
			Check(true, "a missing sound does not throw");

			harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen)),
				prefix: new HarmonyMethod(typeof(SlotMachineStress), nameof(ChooseCard)));

			// ---- Every outcome, forced ---------------------------------------------------------------------------------
			RunSettings.LabOverride = RunSettings.Default with { SlotSpins = 10 };
			foreach (SlotMachineRestSiteOption.Outcome outcome in Enum.GetValues<SlotMachineRestSiteOption.Outcome>())
			{
				try
				{
					await ForcedSpin(outcome);
				}
				catch (Exception ex)
				{
					failures.Add($"forced {outcome}: {ex}");
				}
			}

			// Rare card skipped: nothing is added.
			{
				(Player p, SlotMachineRestSiteOption o) = Fresh(7001);
				int deck = p.Deck.Cards.Count();
				_skipCard = true;
				SlotMachineRestSiteOption.ForcedOutcome = SlotMachineRestSiteOption.Outcome.RareCard;
				await o.OnSelect();
				_skipCard = false;
				Check(p.Deck.Cards.Count() == deck && p.Gold == 450, "skipping the rare card adds nothing and keeps the spin's cost");
			}

			SlotMachineRestSiteOption.ForcedOutcome = null;

			// ---- Spin limit, cost, rest action ------------------------------------------------------------------------
			RunSettings.LabOverride = RunSettings.Default with { SlotCost = 30, SlotSpins = 2 };
			{
				(Player p, SlotMachineRestSiteOption o) = Fresh(7002);
				SlotMachineRestSiteOption.ForcedOutcome = SlotMachineRestSiteOption.Outcome.Nothing;
				Check(!await o.OnSelect() && p.Gold == 470, $"spin 1 costs 30 and doesn't use the rest action (gold {p.Gold})");
				Check(!await o.OnSelect() && p.Gold == 440 && o.SpinsUsed == 2, "spin 2 costs 30");
				Check(!o.IsEnabled && !await o.OnSelect() && p.Gold == 440 && o.SpinsUsed == 2, "a third spin is refused once the spins run out");
				Check(o.Description.GetFormattedText().Contains("0 left", StringComparison.Ordinal), $"spent machine says so: {o.Description.GetFormattedText()}");
				(Player poor, SlotMachineRestSiteOption po) = Fresh(7003);
				poor.Gold = 29;
				Check(!po.IsEnabled && !await po.OnSelect() && poor.Gold == 29 && po.SpinsUsed == 0, "a player who can't pay can't spin");
			}

			// ---- The shop's machine ------------------------------------------------------------------------------------
			RunSettings.LabOverride = RunSettings.Default with { SlotCost = 25, SlotShopSpins = 2 };
			{
				(Player p, _) = Fresh(7010);
				SlotMachineShopEntry shop = new(p);
				SlotMachineRestSiteOption.ForcedOutcome = SlotMachineRestSiteOption.Outcome.Nothing;
				Check(shop.IsStocked && shop.Cost == 25 && shop.SpinsLeft == 2, $"shop machine is stocked at the configured cost ({shop.Cost}, {shop.SpinsLeft} spins)");
				Check(await shop.SpinForLab() && p.Gold == 475 && shop.SpinsUsed == 1, $"a shop spin charges 25 (gold {p.Gold})");
				SlotMachineRestSiteOption.ForcedOutcome = SlotMachineRestSiteOption.Outcome.Jackpot;
				Check(await shop.SpinForLab() && p.Gold == 475 - 25 + 75 && shop.LastOutcome == SlotMachineRestSiteOption.Outcome.Jackpot, $"shop jackpot pays 3x (gold {p.Gold})");
				Check(!shop.IsStocked && !await shop.SpinForLab() && p.Gold == 525 && shop.SpinsUsed == 2, "a third shop spin is refused and free");
				(Player poor, _) = Fresh(7011);
				poor.Gold = 24;
				SlotMachineShopEntry poorShop = new(poor);
				Check(!poorShop.EnoughGold && !await poorShop.SpinForLab() && poor.Gold == 24, "a player who can't pay can't spin in the shop");
				SlotMachineRestSiteOption.ForcedOutcome = SlotMachineRestSiteOption.Outcome.RareCard;
				(Player cardPlayer, _) = Fresh(7012);
				int deck = cardPlayer.Deck.Cards.Count();
				SlotMachineShopEntry cardShop = new(cardPlayer);
				Check(await cardShop.SpinForLab() && cardPlayer.Deck.Cards.Count() == deck + 1, "the rare-card choice works in the shop");
			}

			SlotMachineRestSiteOption.ForcedOutcome = null;
			RunSettings.LabOverride = RunSettings.Default with { SlotCost = 0, SlotShopSpins = 10, SlotRelicWeight = 0, SlotPotionWeight = 0, SlotRareCardWeight = 0, SlotCurseWeight = 0 };
			{
				async Task<string> ShopSequence(ulong netId)
				{
					(Player p, _) = Fresh(netId);
					SlotMachineShopEntry shop = new(p);
					List<string> seq = [];
					for (int i = 0; i < 10; i++)
					{
						await shop.SpinForLab();
						seq.Add(shop.LastOutcome?.ToString() ?? "-");
					}

					return string.Join(",", seq);
				}

				string s1 = await ShopSequence(9002), s2 = await ShopSequence(9002);
				Log.Info($"[UnlimitedGameplayLab] SHOP-SEQUENCE {s1}");
				Check(s1 == s2 && s1.Split(',').Distinct().Count() > 1, $"shop rolls are deterministic and vary ({s1})");
			}

			RunSettings.LabOverride = RunSettings.Default with { SlotShopSpins = 0 };
			Check(!new SlotMachineShopEntry(Fresh(7013).Player).IsStocked, "0 shop spins means no shop machine");
			RunSettings.LabOverride = RunSettings.Default with { SlotsEnabled = false };
			Check(!new SlotMachineShopEntry(Fresh(7014).Player).IsStocked, "disabled slots means no shop machine");

			// ---- Reel symbols and banner text cover every outcome --------------------------------------------------------
			foreach (SlotMachineRestSiteOption.Outcome outcome in Enum.GetValues<SlotMachineRestSiteOption.Outcome>())
			{
				string[] symbols = SlotReels.For(outcome);
				Check(symbols.Length == 3 && symbols.All(sym => SlotReels.SymbolArt(sym) != null) && SlotMachineRestSiteOption.Headline(outcome) != "SLOTS",
					$"{outcome} has reel art and a headline");
			}

			foreach (GambleRestSiteOption.Outcome outcome in Enum.GetValues<GambleRestSiteOption.Outcome>())
			{
				Check(SlotReels.For(outcome).All(sym => RestSiteUi.Texture("reels", sym + ".png") != null), $"Gamble {outcome} has reel art");
			}

			Check(RestSiteUi.Icon(RestSiteUi.GambleIcon) != null && RestSiteUi.Icon(RestSiteUi.SlotsIcon) != null && RestSiteUi.Icon(RestSiteUi.ForgeIcon) != null, "the mod's option icons load");
			Check(RestSiteUi.Texture("reels", "missing.png") == null, "missing art returns null (callers fall back to Smith's icon)");

			// ---- Natural rolls are deterministic -------------------------------------------------------------------
			SlotMachineRestSiteOption.ForcedOutcome = null;
			RunSettings.LabOverride = RunSettings.Default with { SlotCost = 0, SlotSpins = 10, SlotRelicWeight = 0, SlotPotionWeight = 0, SlotRareCardWeight = 0, SlotCurseWeight = 0 };
			async Task<string> Sequence(ulong netId)
			{
				(Player p, SlotMachineRestSiteOption o) = Fresh(netId);
				List<string> seq = [];
				for (int i = 0; i < 10; i++)
				{
					await o.OnSelect();
					seq.Add(o.LastOutcome?.ToString() ?? "-");
				}

				return string.Join(",", seq) + $" gold={p.Gold} hp={p.Creature.CurrentHp}/{p.Creature.MaxHp}";
			}

			string a = await Sequence(9001), b = await Sequence(9001);
			Log.Info($"[UnlimitedGameplayLab] SLOT-SEQUENCE {a}");
			Check(a == b, $"same seed, floor, player and spin give the same results ({a} vs {b})");
			Check(a.Split(' ')[0].Split(',').Distinct().Count() > 1, "natural rolls vary between spins");

			// ---- Settings -----------------------------------------------------------------------------------------------
			RunSettings.LabOverride = RunSettings.Default with { SlotsEnabled = false };
			Check(!RestSiteOption.Generate(Fresh(7004).Player).Any(o => o is SlotMachineRestSiteOption), "disabled Slot Machine is not offered");
			RunSettings.LabOverride = RunSettings.Default with { SlotJackpotWeight = 100, SlotDoubleWeight = 0, SlotRelicWeight = 0, SlotPotionWeight = 0, SlotRareCardWeight = 0, SlotUpgradeWeight = 0, SlotHealWeight = 0, SlotMaxHpWeight = 0, SlotNothingWeight = 0, SlotLoseHpWeight = 0, SlotCurseWeight = 0, SlotLoseGoldWeight = 0, SlotGrandPrizeTenths = 0 };
			{
				(Player p, SlotMachineRestSiteOption o) = Fresh(7005);
				await o.OnSelect();
				Check(o.LastOutcome == SlotMachineRestSiteOption.Outcome.Jackpot && p.Gold == 600, $"100% jackpot weight always pays (got {o.LastOutcome}, gold {p.Gold})");
				Check(o.Description.GetFormattedText().Contains("100% jackpot", StringComparison.Ordinal), $"description shows live odds: {o.Description.GetFormattedText()}");
			}
			RunSettings.LabOverride = null;
			Check(RestSiteOption.Generate(Fresh(7006).Player).Count(o => o is SlotMachineRestSiteOption) == 1, "default settings offer exactly one Slot Machine");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			harmony.UnpatchAll(HarmonyId);
			SlotMachineRestSiteOption.ForcedOutcome = null;
			RunSettings.LabOverride = null;
			_skipCard = false;
		}

		if (failures.Count > 0)
		{
			foreach (string failure in failures)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Slot Machine: {failure}");
			}

			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] SLOT-MACHINE-STRESS-PASS checks={checks}");
		return true;

		void Check(bool condition, string description)
		{
			checks++;
			if (!condition)
			{
				failures.Add(description);
			}
		}

		async Task ForcedSpin(SlotMachineRestSiteOption.Outcome outcome)
		{
			(Player p, SlotMachineRestSiteOption o) = Fresh(8000 + (ulong)outcome);
			p.Creature.SetCurrentHpInternal(20);
			int gold = p.Gold, hp = p.Creature.CurrentHp, maxHp = p.Creature.MaxHp;
			int deck = p.Deck.Cards.Count(), relics = p.Relics.Count, potions = p.Potions.Count();
			int levels = p.Deck.Cards.Sum(c => c.CurrentUpgradeLevel);
			int curses = p.Deck.Cards.Count(c => c.Type == CardType.Curse);
			SlotMachineRestSiteOption.ForcedOutcome = outcome;
			bool used = await o.OnSelect();
			int spent = gold - 50;
			string state = $"gold {gold}->{p.Gold} hp {hp}->{p.Creature.CurrentHp} max {maxHp}->{p.Creature.MaxHp} deck {deck}->{p.Deck.Cards.Count()} relics {relics}->{p.Relics.Count} potions {potions}->{p.Potions.Count()} \"{o.LastText}\"";
			Log.Info($"[UnlimitedGameplayLab] SLOT-OUTCOME {outcome}: {state}");
			Check(!used, $"{outcome}: spinning doesn't use the rest action");
			Check(o.LastOutcome == outcome && o.SpinsUsed == 1, $"{outcome}: one spin recorded");
			bool ok = outcome switch
			{
				SlotMachineRestSiteOption.Outcome.Jackpot => p.Gold == spent + 150,
				SlotMachineRestSiteOption.Outcome.DoubleCoin => p.Gold == spent + 100,
				SlotMachineRestSiteOption.Outcome.Relic => p.Gold == spent && p.Relics.Count == relics + 1,
				SlotMachineRestSiteOption.Outcome.Potion => p.Gold == spent && p.Potions.Count() == potions + 1,
				SlotMachineRestSiteOption.Outcome.RareCard => p.Gold == spent && p.Deck.Cards.Count() == deck + 1 && p.Deck.Cards.Last().Rarity == CardRarity.Rare,
				SlotMachineRestSiteOption.Outcome.Upgrade => p.Gold == spent && p.Deck.Cards.Sum(c => c.CurrentUpgradeLevel) == levels + 1,
				SlotMachineRestSiteOption.Outcome.Heal => p.Gold == spent && p.Creature.CurrentHp == hp + (int)Math.Ceiling(maxHp * 0.15m),
				SlotMachineRestSiteOption.Outcome.MaxHp => p.Gold == spent && p.Creature.MaxHp == maxHp + 3,
				SlotMachineRestSiteOption.Outcome.Nothing => p.Gold == spent && p.Creature.CurrentHp == hp && p.Deck.Cards.Count() == deck,
				SlotMachineRestSiteOption.Outcome.LoseHp => p.Gold == spent && p.Creature.CurrentHp == hp - 6,
				SlotMachineRestSiteOption.Outcome.Curse => p.Gold == spent && p.Deck.Cards.Count(c => c.Type == CardType.Curse) == curses + 1,
				SlotMachineRestSiteOption.Outcome.LoseGold => p.Gold == spent - 50,
				SlotMachineRestSiteOption.Outcome.GrandPrize => p.Gold == spent && p.Relics.Count == relics + 1 && p.Relics.Count(r => r is MiniatureTent) == 1,
				_ => false,
			};
			Check(ok, $"{outcome}: {state}");
			if (outcome == SlotMachineRestSiteOption.Outcome.GrandPrize)
			{
				// Owned already: the prize pays gold instead, and never grants a second tent.
				int before = p.Gold;
				await o.OnSelect();
				int prize = Math.Max(50 * SlotMachineRestSiteOption.GrandPrizeGoldMultiplier, 250);
				Check(p.Relics.Count(r => r is MiniatureTent) == 1 && p.Gold == before - 50 + prize && o.LastText.Contains("already own", StringComparison.Ordinal),
					$"grand prize when owned pays {prize} gold instead (gold {before}->{p.Gold}, tents {p.Relics.Count(r => r is MiniatureTent)}, \"{o.LastText}\")");
			}
			if (outcome == SlotMachineRestSiteOption.Outcome.LoseHp)
			{
				p.Creature.SetCurrentHpInternal(3);
				await o.OnSelect();
				Check(p.Creature.CurrentHp == 1, $"losing HP never kills (hp {p.Creature.CurrentHp})");
			}
		}
	}

	private static (Player Player, SlotMachineRestSiteOption Option) Fresh(ulong netId)
	{
		Player player = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.all, netId);
		RunState.CreateForTest([player], seed: "SLOTLAB");
		foreach (CardModel card in player.Deck.Cards)
		{
			card.Owner ??= player;
		}

		player.Gold = 500;
		SlotMachineRestSiteOption option = RestSiteOption.Generate(player).OfType<SlotMachineRestSiteOption>().SingleOrDefault()!;
		return (player, option);
	}

	internal static bool SoundExists(string sound) =>
		ModSfx.IsEvent(sound) ? KnownGameEvents.Contains(sound) : ResourceLoader.Exists(ModSfx.PathOf(sound));

	private static string Describe(string sound) =>
		ModSfx.IsEvent(sound) ? $"{sound} (game FMOD event)" : $"{ModSfx.PathOf(sound)} (exists={ResourceLoader.Exists(ModSfx.PathOf(sound))})";

	private static bool ChooseCard(IReadOnlyList<CardModel> cards, ref Task<CardModel?> __result)
	{
		__result = Task.FromResult(_skipCard ? null : cards.FirstOrDefault());
		return false;
	}
}
