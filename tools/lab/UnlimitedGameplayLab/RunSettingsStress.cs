using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>
/// Pre-run settings: defaults reproduce v1.2.0, non-default values take effect, and the run snapshot survives save
/// and packet round-trips (including saves from before v1.3.0). Multiplayer sync is checked by the two-client lab.
/// </summary>
internal static class RunSettingsStress
{
	private const string HarmonyId = "UnlimitedGameplayLab.RunSettings";
	private static int _relicPick = -2;

	public static async Task<bool> RunAll()
	{
		List<string> failures = [];
		int checks = 0;
		Harmony harmony = new(HarmonyId);
		try
		{
			// ---- Defaults are v1.2.0 -----------------------------------------------------------------------------
			RunSettings d = RunSettings.Default;
			Check(d.GambleEnabled && d.GambleWeights.SequenceEqual([10, 20, 25, 25, 15, 5]) && d.JackpotUpgrades == 6, "default Gamble table");
			Check(d.ForgeEnabled && d.ForgeGoldCost == 0, "default Forge is free");
			Check(d.UnlimitedUpgrades && d.MaxUpgradeLevel == 0, "default upgrades are unlimited with no extra cap");
			Check(d.ScalingMode == EnemyScalingMode.Linear && d.StartHpPercent == 100 && d.StartDamagePercent == 100, "default scaling is linear at 100%");
			Check(d.SlotsEnabled && d.SlotCost == 50 && d.SlotSpins == 3 && d.SlotShopSpins == 3 && d.SlotWeights.SequenceEqual([5, 10, 5, 12, 8, 10, 10, 5, 15, 8, 5, 7]) && d.SlotWeightTotal == 100, "default Slot Machine table");
			Check(RunSettingsSync.CreateSnapshot(d) == null, "default settings add no run modifier");
			Check(EndlessConfig.LocalRunSettings.IsDefault, "fresh profile config holds the defaults");

			for (int loop = 0; loop <= 6; loop++)
			{
				EndlessRunModifier m = Modifier(d, loop, 50, 75);
				decimal oldDamage = 1m + 0.5m * loop, oldToughness = 1m + 0.75m * loop;
				Check(m.DamageMultiplier == oldDamage && m.HpMultiplier == oldToughness && m.ToughnessMultiplier == oldToughness,
					$"default loop {loop} multipliers match v1.2.0 ({m.DamageMultiplier}/{m.HpMultiplier}/{m.ToughnessMultiplier})");
			}

			// ---- Non-default scaling ---------------------------------------------------------------------------------
			RunSettings hard = d with { ScalingMode = EnemyScalingMode.Exponential, StartHpPercent = 150, StartDamagePercent = 120 };
			EndlessRunModifier start = Modifier(hard, 0, 50, 75);
			Check(start.HpMultiplier == 1.5m && start.DamageMultiplier == 1.2m && start.ToughnessMultiplier == 1m, $"starting difficulty applies before any loop ({start.HpMultiplier}/{start.DamageMultiplier}/{start.ToughnessMultiplier})");
			EndlessRunModifier exp2 = Modifier(hard, 2, 50, 75);
			Check(exp2.DamageMultiplier == 1.2m * 2.25m && exp2.ToughnessMultiplier == 3.0625m && exp2.HpMultiplier == 1.5m * 3.0625m,
				$"exponential loop 2 = (1+p)^2 × start ({exp2.DamageMultiplier}/{exp2.HpMultiplier}/{exp2.ToughnessMultiplier})");
			Check(Modifier(hard, 500, 300, 300).HpMultiplier == EndlessRunModifier.MaxMultiplier, "exponential scaling is capped instead of overflowing");
			Check(ModEntry.GetEnemyEndlessScalingMultiplier(null) == 1m, "HextechRunes interop still returns 1 outside a run");

			// ---- Normalization ----------------------------------------------------------------------------------------
			RunSettings wild = new() { GambleDestroyWeight = -5, GambleJackpotWeight = 500, JackpotUpgrades = 99, ForgeGoldCost = 9999, MaxUpgradeLevel = -1, StartHpPercent = 10, StartDamagePercent = 1000, ScalingMode = (EnemyScalingMode)7, SlotCost = -4, SlotSpins = 40, SlotShopSpins = 40, SlotCurseWeight = 101, SlotGrandPrizeTenths = 5000, EliteHpPercent = 9000, BossHpPercent = 1, MasteryRetainLevel = 400, MasteryCostLevel1 = -3 };
			RunSettings tame = wild.Normalized();
			Check(tame.GambleDestroyWeight == 0 && tame.GambleJackpotWeight == 100 && tame.JackpotUpgrades == 20 && tame.ForgeGoldCost == 300
				&& tame.MaxUpgradeLevel == 0 && tame.StartHpPercent == 50 && tame.StartDamagePercent == 500 && tame.ScalingMode == EnemyScalingMode.Linear
				&& tame.SlotCost == 0 && tame.SlotSpins == 10 && tame.SlotShopSpins == 10 && tame.SlotCurseWeight == 100
				&& tame.SlotGrandPrizeTenths == RunSettings.MaxGrandPrizeTenths && tame.EliteHpPercent == 500 && tame.BossHpPercent == 50 && tame.MasteryRetainLevel == 100 && tame.MasteryCostLevel1 == 0, $"out-of-range values are clamped ({tame})");

			// ---- Grand prize, elite/boss HP and presets -------------------------------------------------------------
			Check(d.SlotGrandPrizeTenths == 5 && d.SlotRollTotal == 1005 && d.SlotRollWeights.Length == 13 && d.SlotRollWeights[12] == 5,
				$"default grand prize is 0.5 against 100 ({d.SlotRollTotal})");
			Check(d.EliteHpPercent == 100 && d.BossHpPercent == 100, "elites and bosses get no extra HP by default");
			Check(DifficultyPresets.Detect(d, EndlessSettings.DefaultSpearPercent, EndlessSettings.DefaultShieldPercent) == DifficultyPreset.Normal,
				"the defaults are the Normal preset");
			Check(DifficultyPresets.For(DifficultyPreset.Normal).Run == d, "Normal is exactly the defaults");
			foreach (DifficultyPreset preset in DifficultyPresets.Named)
			{
				DifficultyPresets.Values v = DifficultyPresets.For(preset);
				Check(v.Run.Normalized() == v.Run && EndlessSettings.ClampPercent(v.SpearPercent) == v.SpearPercent && EndlessSettings.ClampPercent(v.ShieldPercent) == v.ShieldPercent,
					$"{preset} values are inside every range ({v.Run})");
				Check(DifficultyPresets.Detect(v.Run, v.SpearPercent, v.ShieldPercent) == preset, $"{preset} is detected from its own values");
				Check(DifficultyPresets.Detect(v.Run with { SlotCost = v.Run.SlotCost + 1 }, v.SpearPercent, v.ShieldPercent) == DifficultyPreset.Custom
					&& DifficultyPresets.Detect(v.Run, v.SpearPercent + 5, v.ShieldPercent) == DifficultyPreset.Custom, $"editing {preset} makes it Custom");
				EndlessRunModifier start0 = Modifier(v.Run, 0, v.SpearPercent, v.ShieldPercent);
				Check(start0.HpMultiplier == v.Run.StartHpPercent / 100m && start0.DamageMultiplier == v.Run.StartDamagePercent / 100m,
					$"{preset} applies from Act 1 (hp x{start0.HpMultiplier}, damage x{start0.DamageMultiplier})");
				Check(Modifier(v.Run, 60, 500, 500).HpMultiplier <= EndlessRunModifier.MaxMultiplier, $"{preset} cannot overflow at loop 60");
				Log.Info($"[UnlimitedGameplayLab] PRESET {preset} spear={v.SpearPercent}% shield={v.ShieldPercent}% {v.Run}");
			}

			DifficultyPresets.Values hardValues = DifficultyPresets.For(DifficultyPreset.Hard);
			DifficultyPresets.Values nightmareValues = DifficultyPresets.For(DifficultyPreset.Nightmare);
			Check(hardValues.Run.StartHpPercent > d.StartHpPercent && nightmareValues.Run.StartHpPercent > hardValues.Run.StartHpPercent
				&& DifficultyPresets.For(DifficultyPreset.Easy).Run.StartHpPercent < d.StartHpPercent, "presets get harder in order");

			// ---- Snapshot save / packet round-trip ------------------------------------------------------------------
			RunSettings custom = new()
			{
				GambleEnabled = false, GambleDestroyWeight = 3, GambleLoseWeight = 0, GamblePlus2Weight = 40, GamblePlus3Weight = 7, GamblePlus4Weight = 1, GambleJackpotWeight = 99,
				JackpotUpgrades = 13, ForgeEnabled = false, ForgeGoldCost = 125, UnlimitedUpgrades = false, MaxUpgradeLevel = 42,
				ScalingMode = EnemyScalingMode.Exponential, StartHpPercent = 175, StartDamagePercent = 65,
				SlotsEnabled = false, SlotCost = 35, SlotSpins = 7, SlotShopSpins = 5, SlotJackpotWeight = 1, SlotDoubleWeight = 2, SlotRelicWeight = 3, SlotPotionWeight = 4,
				SlotRareCardWeight = 6, SlotUpgradeWeight = 7, SlotHealWeight = 8, SlotMaxHpWeight = 9, SlotNothingWeight = 0, SlotLoseHpWeight = 11, SlotCurseWeight = 12, SlotLoseGoldWeight = 13,
				SlotGrandPrizeTenths = 17, EliteHpPercent = 135, BossHpPercent = 240, MasteryEnabled = false, MasteryCostLevel1 = 2, MasteryInnateLevel = 0, MasteryBonusLevel2 = 77,
			};
			EndlessRunModifier snapshot = RunSettingsSync.CreateSnapshot(custom)!;
			Check(snapshot != null && snapshot.RunSettings == custom && snapshot.Loop == 0, "non-default settings create a loop-0 snapshot");
			SerializableModifier save = snapshot!.ToSerializable();
			EndlessRunModifier loaded = (EndlessRunModifier)ModifierModel.FromSerializable(save);
			Check(loaded.RunSettings == custom, $"save round-trip keeps every setting ({loaded.RunSettings})");
			PacketWriter writer = new();
			writer.Write(save);
			writer.ZeroByteRemainder();
			PacketReader reader = new();
			reader.Reset(writer.Buffer.Take(writer.BytePosition).ToArray());
			EndlessRunModifier networked = (EndlessRunModifier)ModifierModel.FromSerializable(reader.Read<SerializableModifier>());
			Check(networked.RunSettings == custom, $"packet round-trip (lobby begin-run message) keeps every setting ({networked.RunSettings})");

			// A v1.2.0 save only has the loop properties: it must load with the defaults.
			SerializableModifier old = Modifier(d, 3, 60, 80).ToSerializable();
			string[] oldNames = ["Loop", "SpearPercent", "ShieldPercent", "RewardFlags", "FloorsBeforeLoop"];
			old.Props!.ints = old.Props.ints?.Where(p => oldNames.Contains(p.name)).ToList();
			old.Props.bools = null;
			EndlessRunModifier legacy = (EndlessRunModifier)ModifierModel.FromSerializable(old);
			Check(legacy.RunSettings.IsDefault && legacy.Loop == 3 && legacy.SpearPercent == 60 && legacy.HpMultiplier == 1m + 0.8m * 3, $"pre-v1.3.0 save loads with default settings ({legacy.RunSettings})");

			// ---- Card upgrade caps -------------------------------------------------------------------------------------
			CardModel strike = ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.StrikeIronclad>().ToMutable();
			CardModel demon = ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.DemonForm>().ToMutable();
			Check(strike.MaxUpgradeLevel > 999 && demon.MaxUpgradeLevel > 999, "defaults: Strike and Demon Form are unlimited");
			RunSettings.LabOverride = d with { MaxUpgradeLevel = 3 };
			Check(strike.MaxUpgradeLevel == 3 && ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.Havoc>().ToMutable().MaxUpgradeLevel == 1, "max level 3 caps unlimited cards and keeps lower per-card caps");
			for (int i = 0; i < 5 && strike.IsUpgradable; i++)
			{
				CardCmd.Upgrade(strike, CardPreviewStyle.None);
			}

			Check(strike.CurrentUpgradeLevel == 3 && !strike.IsUpgradable, $"upgrading stops at the cap (level {strike.CurrentUpgradeLevel})");
			RunSettings.LabOverride = d with { UnlimitedUpgrades = false };
			CardModel vanillaDemon = ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.DemonForm>().ToMutable();
			decimal baseStrength = vanillaDemon.DynamicVars["StrengthPower"].BaseValue;
			CardCmd.Upgrade(vanillaDemon, CardPreviewStyle.None);
			decimal vanillaGain = vanillaDemon.DynamicVars["StrengthPower"].BaseValue - baseStrength;
			Check(vanillaDemon.MaxUpgradeLevel == 1 && !vanillaDemon.IsUpgradable, "unlimited off restores the vanilla cap");
			RunSettings.LabOverride = null;
			CardModel moddedDemon = ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.DemonForm>().ToMutable();
			CardCmd.Upgrade(moddedDemon, CardPreviewStyle.None);
			decimal moddedGain = moddedDemon.DynamicVars["StrengthPower"].BaseValue - baseStrength;
			Check(moddedGain == vanillaGain + 1m, $"unlimited off also drops the mod's extra per-level effects (vanilla +{vanillaGain}, modded +{moddedGain})");

			// ---- Forge enable / cost ----------------------------------------------------------------------------------
			harmony.Patch(AccessTools.Method(typeof(RelicSelectCmd), nameof(RelicSelectCmd.FromChooseARelicScreen)),
				prefix: new HarmonyMethod(typeof(RunSettingsStress), nameof(SelectRelic)));
			Player player = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.none, 5151);
			RelicModel flower = ModelDb.Relic<HappyFlower>().ToMutable();
			player.AddRelicInternal(flower, silent: true);
			RunSettings.LabOverride = d with { ForgeEnabled = false };
			Check(!RestSiteOption.Generate(player).Any(o => o is ForgeRestSiteOption), "disabled Forge is not offered");
			RunSettings.LabOverride = d with { ForgeGoldCost = 25 };
			ForgeRestSiteOption forge = RestSiteOption.Generate(player).OfType<ForgeRestSiteOption>().Single();
			player.Gold = 24;
			Check(!forge.IsEnabled, "Forge is unavailable when the player can't pay");
			Check(forge.Description.GetFormattedText().Contains("25", StringComparison.Ordinal), $"Forge text shows the cost: {forge.Description.GetFormattedText()}");
			_relicPick = 0;
			Check(!await forge.OnSelect() && RelicForgeState.GetLevel(flower) == 0 && player.Gold == 24, "Forge without enough gold does nothing");
			player.Gold = 100;
			Check(forge.IsEnabled && await forge.OnSelect(), "Forge with enough gold succeeds");
			Check(player.Gold == 75 && RelicForgeState.GetLevel(flower) == 1, $"Forge cost is deducted once (gold {player.Gold}, level {RelicForgeState.GetLevel(flower)})");
			_relicPick = -1;
			Check(!await forge.OnSelect() && player.Gold == 75, "cancelling Forge costs nothing");
			RunSettings.LabOverride = null;
			Check(RestSiteOption.Generate(player).OfType<ForgeRestSiteOption>().Single().Description.GetRawText() == "Upgrade one eligible relic using its tailored Forge path.", "free Forge keeps the v1.2.0 text");
			// Neow: a settings snapshot is a run modifier, but Neow must still offer its vanilla blessings (AutoSlay skips
			// Neow, so this is checked directly). Same seed with and without the snapshot gives the same options; a real
			// custom-run modifier changes them, proving the comparison can fail.
			harmony.Patch(AccessTools.Method(typeof(Neow), "GenerateInitialOptions"), prefix: new HarmonyMethod(typeof(RunSettingsStress), nameof(NeowProbe)) { priority = Priority.Last });
			var plain = NeowView([]);
			var withSnapshot = NeowView([RunSettingsSync.CreateSnapshot(d with { StartHpPercent = 150 })!]);
			var customNeow = NeowView([ModelDb.Modifier<MegaCrit.Sts2.Core.Models.Modifiers.Hoarder>().ToMutable()]);
			Log.Info($"[UnlimitedGameplayLab] NEOW-CHECK plain={plain} snapshot={withSnapshot} custom={customNeow}");
			Check(withSnapshot.Seen == 0 && withSnapshot.Description == plain.Description && withSnapshot.After == 1,
				$"Neow doesn't see the settings snapshot and the run keeps it ({withSnapshot} vs plain {plain})");
			Check(customNeow.Seen == 1 && customNeow.Description != plain.Description, $"Neow still sees a real custom-run modifier ({customNeow})");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			harmony.UnpatchAll(HarmonyId);
			RunSettings.LabOverride = null;
			_relicPick = -2;
		}

		if (failures.Count > 0)
		{
			foreach (string failure in failures)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Run settings: {failure}");
			}

			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] RUN-SETTINGS-STRESS-PASS checks={checks}");
		return true;

		void Check(bool condition, string description)
		{
			checks++;
			if (!condition)
			{
				failures.Add(description);
			}
		}
	}

	private static EndlessRunModifier Modifier(RunSettings settings, int loop, int spear, int shield)
	{
		EndlessRunModifier m = (EndlessRunModifier)ModelDb.Modifier<EndlessRunModifier>().ToMutable();
		m.RunSettings = settings;
		m.Loop = loop;
		m.SpearPercent = spear;
		m.ShieldPercent = shield;
		return m;
	}

	private static int _neowSawModifiers = -1;

	/// <summary>Runs after the mod's Neow prefix: records what Neow sees, and skips the body (it needs a live event RNG).</summary>
	private static bool NeowProbe(Neow __instance, ref IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
	{
		_neowSawModifiers = __instance.Owner!.RunState.Modifiers.Count;
		__result = [];
		return false;
	}

	/// <summary>(modifiers Neow's option generation sees, description key, modifiers after) for a test run.</summary>
	private static (int Seen, string Description, int After) NeowView(IReadOnlyList<ModifierModel> modifiers)
	{
		Player p = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.all, 1);
		var state = MegaCrit.Sts2.Core.Runs.RunState.CreateForTest([p], modifiers: modifiers, seed: "NEOWLAB");
		var neow = (Neow)ModelDb.Event<Neow>().ToMutable();
		AccessTools.PropertySetter(typeof(EventModel), nameof(EventModel.Owner)).Invoke(neow, [p]);
		_neowSawModifiers = -1;
		AccessTools.Method(typeof(Neow), "GenerateInitialOptions").Invoke(neow, null);
		return (_neowSawModifiers, neow.InitialDescription.LocEntryKey, state.Modifiers.Count);
	}

	private static bool SelectRelic(IReadOnlyList<RelicModel> relics, ref Task<RelicModel?> __result)
	{
		if (_relicPick == -2)
		{
			return true;
		}

		__result = Task.FromResult(_relicPick >= 0 && _relicPick < relics.Count ? relics[_relicPick] : null);
		return false;
	}
}
