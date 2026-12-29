namespace UnlimitedGameplay;

public enum DifficultyPreset
{
	Easy,
	Normal,
	Hard,
	Brutal,
	Nightmare,
	Custom,
}

/// <summary>
/// One-click values for every synced gameplay setting plus the loop bonuses. Normal is exactly the defaults. A preset is
/// not stored separately: the settings panel shows whichever preset the current values match, or Custom.
/// </summary>
internal static class DifficultyPresets
{
	internal static readonly DifficultyPreset[] Named = [DifficultyPreset.Easy, DifficultyPreset.Normal, DifficultyPreset.Hard, DifficultyPreset.Brutal, DifficultyPreset.Nightmare];

	internal readonly record struct Values(RunSettings Run, int SpearPercent, int ShieldPercent);

	/// <summary>Mastery thresholds doubled (Hard and Brutal unlock bonuses half as fast).</summary>
	private static RunSettings DoubleMastery(RunSettings r) => r with
	{
		MasteryCostLevel1 = r.MasteryCostLevel1 * 2,
		MasteryCostLevel2 = r.MasteryCostLevel2 * 2,
		MasteryCostLevel3 = r.MasteryCostLevel3 * 2,
		MasteryRetainLevel = r.MasteryRetainLevel * 2,
		MasteryEtherealLevel = r.MasteryEtherealLevel * 2,
		MasteryInnateLevel = r.MasteryInnateLevel * 2,
		MasteryExhaustLevel = r.MasteryExhaustLevel * 2,
		MasteryBonusLevel1 = r.MasteryBonusLevel1 * 2,
		MasteryBonusLevel2 = r.MasteryBonusLevel2 * 2,
	};

	internal static Values For(DifficultyPreset preset)
	{
		RunSettings d = RunSettings.Default;
		return preset switch
		{
			DifficultyPreset.Easy => new(d with
			{
				StartHpPercent = 80,
				StartDamagePercent = 80,
				GambleDestroyWeight = 5, GambleLoseWeight = 10, GamblePlus2Weight = 30, GamblePlus3Weight = 30, GamblePlus4Weight = 15, GambleJackpotWeight = 10,
				SlotCost = 25,
				SlotSpins = 5,
				SlotShopSpins = 5,
				CasinoChancePercent = 40, CasinoSpins = 7, CasinoGambles = 3, CasinoBadOddsPercent = 25,
			}, 25, 35),
			DifficultyPreset.Hard => new(DoubleMastery(d) with
			{
				ScalingMode = EnemyScalingMode.Exponential,
				StartHpPercent = 150,
				StartDamagePercent = 130,
				EliteHpPercent = 130,
				BossHpPercent = 130,
				ForgeGoldCost = 75,
				GambleDestroyWeight = 15, GambleLoseWeight = 25, GamblePlus2Weight = 25, GamblePlus3Weight = 20, GamblePlus4Weight = 10, GambleJackpotWeight = 5,
				SlotCost = 100,
				SlotSpins = 2,
				SlotShopSpins = 2,
				SlotJackpotWeight = 3, SlotDoubleWeight = 7, SlotRelicWeight = 4, SlotPotionWeight = 10, SlotRareCardWeight = 6, SlotUpgradeWeight = 8,
				SlotHealWeight = 8, SlotMaxHpWeight = 4, SlotNothingWeight = 20, SlotLoseHpWeight = 12, SlotCurseWeight = 8, SlotLoseGoldWeight = 10,
				MaxUpgradeLevel = 15,
				CasinoChancePercent = 25, CasinoSpins = 4, CasinoPricePercent = 60, CasinoBadOddsPercent = 70,
			}, 100, 150),
			DifficultyPreset.Brutal => new(DoubleMastery(d) with
			{
				ScalingMode = EnemyScalingMode.Exponential,
				StartHpPercent = 220,
				StartDamagePercent = 175,
				EliteHpPercent = 160,
				BossHpPercent = 160,
				ForgeGoldCost = 150,
				GambleDestroyWeight = 20, GambleLoseWeight = 30, GamblePlus2Weight = 20, GamblePlus3Weight = 15, GamblePlus4Weight = 10, GambleJackpotWeight = 5,
				SlotCost = 150,
				SlotSpins = 1,
				SlotShopSpins = 1,
				SlotJackpotWeight = 2, SlotDoubleWeight = 5, SlotRelicWeight = 3, SlotPotionWeight = 8, SlotRareCardWeight = 5, SlotUpgradeWeight = 6,
				SlotHealWeight = 6, SlotMaxHpWeight = 3, SlotNothingWeight = 24, SlotLoseHpWeight = 16, SlotCurseWeight = 12, SlotLoseGoldWeight = 10,
				MasteryCostLevel1 = 0, MasteryCostLevel2 = 0, MasteryCostLevel3 = 0,
				MaxUpgradeLevel = 8,
				CasinoChancePercent = 20, CasinoSpins = 3, CasinoGambles = 1, CasinoPricePercent = 70, CasinoBadOddsPercent = 85,
			}, 150, 200),
			DifficultyPreset.Nightmare => new(d with
			{
				ScalingMode = EnemyScalingMode.Exponential,
				StartHpPercent = 300,
				StartDamagePercent = 250,
				EliteHpPercent = 200,
				BossHpPercent = 200,
				ForgeGoldCost = 250,
				GambleDestroyWeight = 25, GambleLoseWeight = 35, GamblePlus2Weight = 15, GamblePlus3Weight = 12, GamblePlus4Weight = 8, GambleJackpotWeight = 5,
				SlotCost = 250,
				SlotSpins = 1,
				SlotShopSpins = 1,
				SlotJackpotWeight = 1, SlotDoubleWeight = 4, SlotRelicWeight = 2, SlotPotionWeight = 6, SlotRareCardWeight = 4, SlotUpgradeWeight = 5,
				SlotHealWeight = 5, SlotMaxHpWeight = 2, SlotNothingWeight = 25, SlotLoseHpWeight = 20, SlotCurseWeight = 15, SlotLoseGoldWeight = 11,
				MasteryEnabled = false,
				MaxUpgradeLevel = 5,
				CasinoChancePercent = 15, CasinoSpins = 2, CasinoGambles = 1, CasinoPricePercent = 80, CasinoBadOddsPercent = 100,
			}, 200, 300),
			_ => new(d, EndlessSettings.DefaultSpearPercent, EndlessSettings.DefaultShieldPercent),
		};
	}

	/// <summary>The preset these values match exactly, or Custom.</summary>
	internal static DifficultyPreset Detect(RunSettings run, int spearPercent, int shieldPercent)
	{
		RunSettings normalized = run.Normalized();
		foreach (DifficultyPreset preset in Named)
		{
			Values v = For(preset);
			if (v.Run.Normalized() == normalized && v.SpearPercent == spearPercent && v.ShieldPercent == shieldPercent)
			{
				return preset;
			}
		}

		return DifficultyPreset.Custom;
	}

	internal static string Describe(DifficultyPreset preset) => preset switch
	{
		DifficultyPreset.Easy => "Weaker enemies (80%), friendlier Gamble, cheap slots with 5 spins.",
		DifficultyPreset.Normal => "The standard settings.",
		DifficultyPreset.Hard => "Enemies 150% HP / 130% damage from Act 1, elites and bosses +30% more HP, compounding loops, pricier gambling, Mastery at double levels, upgrade cap +15.",
		DifficultyPreset.Brutal => "Enemies 220% HP / 175% damage, elites and bosses +60% HP, harsh Gamble and slots, no Mastery cost cuts, upgrade cap +8.",
		DifficultyPreset.Nightmare => "Enemies 300% HP / 250% damage, elites and bosses double HP, brutal odds everywhere, no Mastery, upgrade cap +5.",
		_ => "Your own values. Pick a preset to replace them; Custom brings them back.",
	};
}
