using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Unlocks;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Exercises the real Rest Site option with controlled selection results; this is not a visual UI test.</summary>
internal static class RelicForgeRestStress
{
	private const string HarmonyId = "UnlimitedGameplayLab.RelicForgeRest";
	private static int _selection = -2;
	private static IReadOnlyList<RelicModel>? _offered;

	public static async Task<bool> RunAll()
	{
		List<string> failures = [];
		int checks = 0;
		Harmony harmony = new(HarmonyId);
		try
		{
			harmony.Patch(AccessTools.Method(typeof(RelicSelectCmd), nameof(RelicSelectCmd.FromChooseARelicScreen)),
				prefix: new HarmonyMethod(typeof(RelicForgeRestStress), nameof(SelectRelic)));
			Player player = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.none, 918273);
			foreach (RelicModel relic in player.Relics.ToList())
			{
				player.RemoveRelicInternal(relic, silent: true);
			}

			ForgeRestSiteOption option = OnlyForge(player, failures, ref checks);
			Check(!option.IsEnabled, "option starts disabled without eligible relics");
			Check(option.Title.GetRawText() == "Forge Relic", "localized option title");
			Check(option.Description.GetRawText() == "You have no relics with an available Forge upgrade.", "localized disabled explanation");
			Check(!await option.OnSelect(), "disabled selection does not consume the Rest action");

			RelicModel happy = ModelDb.Relic<HappyFlower>().ToMutable();
			RelicModel anchor = ModelDb.Relic<Anchor>().ToMutable();
			player.AddRelicInternal(happy, silent: true);
			player.AddRelicInternal(anchor, silent: true);
			option = OnlyForge(player, failures, ref checks);
			Check(option.IsEnabled, "option enables when an eligible relic is owned");
			Check(option.Description.GetRawText().Contains("tailored Forge path", StringComparison.Ordinal), "localized enabled explanation");

			_selection = -1;
			Check(!await option.OnSelect(), "cancel returns false and leaves the Rest action available");
			Check(RelicForgeState.GetLevel(happy) == 0, "cancel leaves the relic unchanged");
			Check(_offered != null && _offered.Count == 1 && _offered[0] == happy, "selection filters out excluded Anchor");

			_selection = 0;
			Check(await option.OnSelect(), "first valid selection consumes the Rest action");
			Check(RelicForgeState.GetLevel(happy) == 1 && happy.DynamicVars["Turns"].BaseValue == 2m, "first Happy Flower Forge applies its exact path");
			Check(happy.Title.GetFormattedText().Contains("+1", StringComparison.Ordinal), "forged title displays its level");
			Check(happy.DynamicDescription.GetFormattedText().Contains("Forge 1", StringComparison.Ordinal), "description displays current Forge level");
			Check(happy.DynamicDescription.GetFormattedText().Contains("2 energy every 2 turns", StringComparison.Ordinal), "description displays the next path step");

			option = OnlyForge(player, failures, ref checks);
			_selection = 0;
			Check(await option.OnSelect(), "second valid selection succeeds");
			Check(RelicForgeState.GetLevel(happy) == 2 && happy.DynamicVars.Energy.BaseValue == 2m, "second Happy Flower Forge reaches its exact cap");
			Check(!option.IsEnabled, "capped relic no longer enables Forge");
			_selection = -1;
			Check(!await option.OnSelect(), "capped selection returns false without an extra upgrade");
			Check(RelicForgeState.GetLevel(happy) == 2, "capped selection cannot exceed the path");
			Check(RelicForgeState.GetLevel(anchor) == 0 && RelicForgeRules.GetMaxLevel(anchor) == 0, "excluded relic remains untouched");
			Check(RelicForgeState.GetLevel(ModelDb.Relic<HappyFlower>()) == 0, "Rest Site upgrades never mutate the canonical relic");

			RelicModel watch = ModelDb.Relic<Pocketwatch>().ToMutable();
			player.AddRelicInternal(watch, silent: true);
			option = OnlyForge(player, failures, ref checks);
			_selection = -1;
			Check(!await option.OnSelect(), "cancel works with capped and eligible relics together");
			Check(_offered != null && _offered.Count == 1 && _offered[0] == watch, "capped relics are filtered from later selections");
			_selection = 0;
			Check(await option.OnSelect() && RelicForgeState.GetLevel(watch) == 1, "another relic can be forged at a later Rest action");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			harmony.UnpatchAll(HarmonyId);
			_selection = -2;
			_offered = null;
		}

		if (failures.Count > 0)
		{
			foreach (string failure in failures)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Rest Site Forge: {failure}");
			}
			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] REST-SITE-FORGE-STRESS-PASS checks={checks} selectionOverride=True visualUiTested=False");
		return true;

		void Check(bool condition, string description)
		{
			checks++;
			if (!condition)
			{
				failures.Add(description);
			}
		}

		static ForgeRestSiteOption OnlyForge(Player player, List<string> errors, ref int checkCount)
		{
			List<RestSiteOption> generated = RestSiteOption.Generate(player);
			checkCount++;
			if (generated.Count(option => option is ForgeRestSiteOption) != 1)
			{
				errors.Add("RestSiteOption.Generate did not add exactly one Forge option");
			}
			return generated.OfType<ForgeRestSiteOption>().Single();
		}
	}

	private static bool SelectRelic(IReadOnlyList<RelicModel> relics, ref Task<RelicModel?> __result)
	{
		if (_selection == -2)
		{
			return true;
		}

		_offered = relics;
		RelicModel? selected = _selection >= 0 && _selection < relics.Count ? relics[_selection] : null;
		__result = Task.FromResult(selected);
		return false;
	}
}
