using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Unlocks;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Exercises the real Gamble Rest Site option with controlled card selection and forced rolls; not a visual UI test.</summary>
internal static class GambleRestStress
{
	private const string HarmonyId = "UnlimitedGameplayLab.GambleRest";
	private static CardModel? _pick;
	private static bool _overrideSelect;
	private static int _forcedRoll = -1;

	public static async Task<bool> RunAll()
	{
		List<string> failures = [];
		int checks = 0;
		Harmony harmony = new(HarmonyId);
		try
		{
			// Odds table: rolls 0-99 must split 10/20/25/25/15/5.
			int[] counts = new int[6];
			for (int roll = 0; roll < 100; roll++)
			{
				counts[(int)GambleRestSiteOption.FromRoll(roll)]++;
			}
			Check(counts.SequenceEqual([10, 20, 25, 25, 15, 5]), $"odds table is 10/20/25/25/15/5 (got {string.Join("/", counts)})");
			Check(GambleRestSiteOption.UpgradesFor(GambleRestSiteOption.Outcome.Jackpot) == 6, "jackpot gives +6");

			foreach (string key in new[] { "name", "description", "descriptionDisabled", "prompt" })
			{
				Check(LocString.Exists("rest_site_ui", "OPTION_GAMBLE." + key), $"text OPTION_GAMBLE.{key} exists");
			}

			harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForUpgrade)),
				prefix: new HarmonyMethod(typeof(GambleRestStress), nameof(SelectCard)));
			harmony.Patch(AccessTools.Method(typeof(GambleRestSiteOption), "Roll", [typeof(CardModel), typeof(int)]),
				prefix: new HarmonyMethod(typeof(GambleRestStress), nameof(ForceRoll)));
			// The removal preview animates on NRun's UI, which doesn't exist outside a run (the game's Cook option has the same call).
			harmony.Patch(AccessTools.Method(typeof(CardPileCmd), nameof(CardPileCmd.RemoveFromDeck), [typeof(IReadOnlyList<CardModel>), typeof(bool)]),
				prefix: new HarmonyMethod(typeof(GambleRestStress), nameof(NoRemovePreview)));

			Player player = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.none, 4242);
			GambleRestSiteOption option = OnlyGamble(player);
			Check(option.IsEnabled, "option is enabled with a starter deck");
			Check(option.Title.GetRawText() == "Gamble Upgrade", "option title");

			CardModel card = player.Deck.Cards.First(c => c.IsUpgradable && c.IsRemovable);
			int deckSize = player.Deck.Cards.Count();
			// A real run assigns owners as it starts; this bare test player has none, and card removal needs one.
			card.Owner ??= player;

			// Real (unforced) roll is deterministic for the same card/state.
			_forcedRoll = -1;
			int r1 = InvokeRoll(option, card);
			int r2 = InvokeRoll(OnlyGamble(player), card);
			Check(r1 == r2 && r1 is >= 0 and < 100, $"real roll is deterministic and in range ({r1}, {r2})");

			_overrideSelect = true;
			_pick = null;
			Check(!await OnlyGamble(player).OnSelect(), "cancel returns false");
			Check(card.CurrentUpgradeLevel == 0 && player.Deck.Cards.Count() == deckSize, "cancel leaves deck unchanged");

			_pick = card;
			_forcedRoll = 60; // Plus3
			GambleRestSiteOption g3 = OnlyGamble(player);
			Check(await g3.OnSelect(), "+3 roll consumes the Rest action");
			Check(card.CurrentUpgradeLevel == 3, $"+3 roll gives three upgrades (level {card.CurrentUpgradeLevel})");
			Check(g3.LastBanner.StartsWith("+3 UPGRADES | ", StringComparison.Ordinal) && g3.LastBanner.EndsWith("level 0 -> 3", StringComparison.Ordinal), $"+3 banner says so ({g3.LastBanner})");

			_forcedRoll = 97; // Jackpot
			GambleRestSiteOption gj = OnlyGamble(player);
			Check(await gj.OnSelect(), "jackpot roll consumes the Rest action");
			Check(card.CurrentUpgradeLevel == 9, $"jackpot stacks +6 on top (level {card.CurrentUpgradeLevel})");
			Check(gj.LastBanner.StartsWith("JACKPOT! +6 UPGRADES | ", StringComparison.Ordinal) && gj.LastBanner.EndsWith("level 3 -> 9", StringComparison.Ordinal), $"jackpot banner says so ({gj.LastBanner})");

			_forcedRoll = 15; // LostUpgrades
			GambleRestSiteOption gl = OnlyGamble(player);
			Check(await gl.OnSelect(), "lose-upgrades roll consumes the Rest action");
			Check(gl.LastBanner.StartsWith("UPGRADES LOST | ", StringComparison.Ordinal) && gl.LastBanner.EndsWith("level 9 -> 0", StringComparison.Ordinal), $"lost-upgrades banner says so ({gl.LastBanner})");
			Check(card.CurrentUpgradeLevel == 0, $"lose-upgrades roll resets to level 0 (level {card.CurrentUpgradeLevel})");
			Check(player.Deck.Cards.Contains(card), "lose-upgrades roll keeps the card");

			_forcedRoll = 40; // Plus2
			Check(await OnlyGamble(player).OnSelect() && card.CurrentUpgradeLevel == 2, "+2 roll gives two upgrades");

			_forcedRoll = 5; // Destroyed
			GambleRestSiteOption gd = OnlyGamble(player);
			Check(await gd.OnSelect(), "destroy roll consumes the Rest action");
			Check(gd.LastBanner.StartsWith("DESTROYED | ", StringComparison.Ordinal), $"destroy banner says so ({gd.LastBanner})");
			Check(!player.Deck.Cards.Contains(card) && player.Deck.Cards.Count() == deckSize - 1, "destroy roll removes the card from the deck");
			Check(ModelDb.AllCards.First(c => c.Id == card.Id).CurrentUpgradeLevel == 0, "canonical card is never mutated");
			Check(OnlyGamble(player).Description.GetFormattedText().Contains("25%: +2 upgrades", StringComparison.Ordinal)
				&& OnlyGamble(player).Description.GetFormattedText().Contains("+6", StringComparison.Ordinal), "default description shows v1.2.0 odds");

			// Non-default run settings: an unforced roll with only the jackpot weighted always hits, with the set size.
			_forcedRoll = -1;
			RunSettings.LabOverride = RunSettings.Default with { GambleDestroyWeight = 0, GambleLoseWeight = 0, GamblePlus2Weight = 0, GamblePlus3Weight = 0, GamblePlus4Weight = 0, GambleJackpotWeight = 100, JackpotUpgrades = 8 };
			CardModel jackpotCard = player.Deck.Cards.First(c => c.IsUpgradable && c.IsRemovable);
			jackpotCard.Owner ??= player;
			_pick = jackpotCard;
			Check(await OnlyGamble(player).OnSelect() && jackpotCard.CurrentUpgradeLevel == 8, $"100% jackpot weight with size 8 gives +8 (level {jackpotCard.CurrentUpgradeLevel})");
			Check(OnlyGamble(player).Description.GetFormattedText().Contains("100%: Jackpot, +8", StringComparison.Ordinal), $"description shows live odds: {OnlyGamble(player).Description.GetFormattedText()}");
			RunSettings.LabOverride = RunSettings.Default with { GambleDestroyWeight = 0, GambleLoseWeight = 0, GamblePlus2Weight = 0, GamblePlus3Weight = 0, GamblePlus4Weight = 0, GambleJackpotWeight = 0 };
			Check(!RestSiteOption.Generate(player).Any(o => o is GambleRestSiteOption), "all-zero weights remove Gamble");
			RunSettings.LabOverride = RunSettings.Default with { GambleEnabled = false };
			Check(!RestSiteOption.Generate(player).Any(o => o is GambleRestSiteOption), "disabled Gamble is not offered");
			RunSettings.LabOverride = null;
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			harmony.UnpatchAll(HarmonyId);
			_overrideSelect = false;
			_pick = null;
			_forcedRoll = -1;
			RunSettings.LabOverride = null;
		}

		if (failures.Count > 0)
		{
			foreach (string failure in failures)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Rest Site Gamble: {failure}");
			}
			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] REST-SITE-GAMBLE-STRESS-PASS checks={checks} selectionOverride=True visualUiTested=False");
		return true;

		void Check(bool condition, string description)
		{
			checks++;
			if (!condition)
			{
				failures.Add(description);
			}
		}

		GambleRestSiteOption OnlyGamble(Player p)
		{
			List<RestSiteOption> generated = RestSiteOption.Generate(p);
			Check(generated.Count(o => o is GambleRestSiteOption) == 1, "RestSiteOption.Generate adds exactly one Gamble option");
			return generated.OfType<GambleRestSiteOption>().Single();
		}
	}

	private static int InvokeRoll(GambleRestSiteOption option, CardModel card) =>
		(int)AccessTools.Method(typeof(GambleRestSiteOption), "Roll", [typeof(CardModel), typeof(int)]).Invoke(option, [card, 100])!;

	private static bool SelectCard(Player player, CardSelectorPrefs prefs, ref Task<IEnumerable<CardModel>> __result)
	{
		if (!_overrideSelect)
		{
			return true;
		}

		__result = Task.FromResult<IEnumerable<CardModel>>(_pick == null ? [] : [_pick]);
		return false;
	}

	private static void NoRemovePreview(ref bool showPreview) => showPreview = false;

	private static bool ForceRoll(ref int __result)
	{
		if (_forcedRoll < 0)
		{
			return true;
		}

		__result = _forcedRoll;
		return false;
	}
}
