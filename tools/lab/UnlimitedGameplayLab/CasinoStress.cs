using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using UnlimitedGameplay;
using Slot = UnlimitedGameplay.SlotMachineRestSiteOption.Outcome;
using Gamble = UnlimitedGameplay.GambleRestSiteOption.Outcome;

namespace UnlimitedGameplayLab;

/// <summary>The Casino event: registered in every act's pool, its text, prices and odds (the event itself runs in the MP lab).</summary>
internal static class CasinoStress
{
	public static bool Run()
	{
		int checks = 0;
		List<string> failures = new();
		void Check(bool ok, string what)
		{
			checks++;
			if (!ok)
			{
				failures.Add(what);
			}
		}

		try
		{
			UnlimitedCasino casino = ModelDb.Event<UnlimitedCasino>();
			Check(casino.Id.Entry == UnlimitedCasino.Key, $"id {casino.Id.Entry}");
			Check(ModelDb.AllSharedEvents.Count(e => e is UnlimitedCasino) == 1, "not in the shared event pool exactly once");
			Check(ModelDb.AllEvents.Any(e => e is UnlimitedCasino), "not in ModelDb.AllEvents (console command)");
			Check(casino.Title.GetFormattedText() == "The Casino", $"title {casino.Title.GetFormattedText()}");
			foreach (string key in new[]
			{
				"pages.INITIAL.description", "pages.RESULT.description", "pages.LEAVE.description",
				"pages.INITIAL.options.SLOTS.title", "pages.INITIAL.options.SLOTS.description", "pages.INITIAL.options.GAMBLE.title",
				"pages.INITIAL.options.GAMBLE.description", "pages.INITIAL.options.LEAVE.title", "pages.INITIAL.options.LEAVE.description",
				"pages.ALL.options.SLOTS_LOCKED.title", "pages.ALL.options.SLOTS_LOCKED.description",
				"pages.ALL.options.GAMBLE_LOCKED.title", "pages.ALL.options.GAMBLE_LOCKED.description",
			})
			{
				Check(LocString.Exists("events", $"{UnlimitedCasino.Key}.{key}"), $"text {key} missing");
			}

			RunSettings d = RunSettings.Default;
			Check(d.CasinoCost == 25 && d.CasinoAvailable, $"default price {d.CasinoCost}");
			int[] normal = d.SlotRollWeights, lucky = UnlimitedCasino.SlotWeights(d);
			Check(lucky[(int)Slot.LoseHp] * 2 == normal[(int)Slot.LoseHp] && lucky[(int)Slot.Curse] * 2 == normal[(int)Slot.Curse]
				&& lucky[(int)Slot.LoseGold] * 2 == normal[(int)Slot.LoseGold] && lucky[(int)Slot.Nothing] * 2 == normal[(int)Slot.Nothing], "slot bad luck not halved");
			Check(lucky[(int)Slot.Jackpot] * 2 == normal[(int)Slot.Jackpot] * 3 && lucky[(int)Slot.Relic] == normal[(int)Slot.Relic], "slot jackpot not x1.5 or good results changed");
			Check(Bad(lucky) < Bad(normal) && Share(lucky, Slot.Jackpot) > Share(normal, Slot.Jackpot), "slot odds are not better");
			int[] g = UnlimitedCasino.GambleWeights(d), gn = d.GambleWeights;
			Check(g[(int)Gamble.Destroyed] == 5 && g[(int)Gamble.LostUpgrades] == 10 && g[(int)Gamble.Jackpot] == 7 && g[(int)Gamble.Plus2] == gn[(int)Gamble.Plus2],
				$"gamble odds {string.Join("/", g)}");
			Check(!d.GambleWeights.SequenceEqual(g) && d.GambleWeights.SequenceEqual(gn), "casino weights changed the normal table");

			RunSettings never = d with { CasinoBadOddsPercent = 0 };
			Check(Bad(UnlimitedCasino.SlotWeights(never)) == 0 && UnlimitedCasino.GambleWeights(never)[(int)Gamble.Destroyed] == 0, "0% bad luck still has bad results");
			Check(UnlimitedCasino.SlotWeights(d with { CasinoBadOddsPercent = 100 }).SequenceEqual(normal), "100% bad luck differs from the normal machine");
			Check((d with { SlotCost = 60, CasinoPricePercent = 40 }).CasinoCost == 24 && (d with { CasinoPricePercent = 0 }).CasinoCost == 0, "price math");
			Check(!(d with { CasinoEnabled = false }).CasinoAvailable && !(d with { CasinoSpins = 0, CasinoGambles = 0 }).CasinoAvailable
				&& (d with { SlotsEnabled = false }).CasinoAvailable, "availability");
			Check(casino.IsAllowed(null!) == ModEntry.UpgradesReady, "IsAllowed with default settings");
			RunSettings.LabOverride = d with { CasinoEnabled = false };
			Check(!casino.IsAllowed(null!), "disabled casino still allowed");
			RunSettings.LabOverride = null;

			Log.Info($"[UnlimitedGameplayLab] CASINO odds normal: jackpot {Share(normal, Slot.Jackpot):0.#}% bad {Bad(normal) * 100m / normal.Sum():0.#}%; casino: jackpot {Share(lucky, Slot.Jackpot):0.#}% bad {Bad(lucky) * 100m / lucky.Sum():0.#}%");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			RunSettings.LabOverride = null;
		}

		if (failures.Count == 0)
		{
			Log.Info($"[UnlimitedGameplayLab] CASINO-STRESS-PASS checks={checks}");
			return true;
		}

		Log.Error($"[UnlimitedGameplayLab] LAB-FAIL CASINO: {string.Join(" | ", failures)}");
		return false;
	}

	private static int Bad(int[] w) => w[(int)Slot.LoseHp] + w[(int)Slot.Curse] + w[(int)Slot.LoseGold];

	private static decimal Share(int[] w, Slot s) => w[(int)s] * 100m / w.Sum();
}
