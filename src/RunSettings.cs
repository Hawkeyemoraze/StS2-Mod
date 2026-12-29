using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

public enum EnemyScalingMode
{
	/// <summary>1 + bonus × loop (v1.2.0 behaviour).</summary>
	Linear = 0,

	/// <summary>(1 + bonus) ^ loop.</summary>
	Exponential = 1,
}

/// <summary>
/// Pre-run settings for every feature, chosen on the character-select screen. The host's (or solo player's) values
/// are snapshotted into the run when it starts (see <see cref="RunSettingsSync"/>), and gameplay always reads the
/// snapshot through <see cref="For"/>, never a player's local config. The defaults are exactly v1.2.0's behaviour,
/// and a run without a snapshot (old saves, default settings) uses them.
/// </summary>
public sealed record RunSettings
{
	public const int MinWeight = 0;
	public const int MaxWeight = 100;
	public const int MinJackpot = 5;
	public const int MaxJackpot = 20;
	public const int MaxGoldCost = 300;
	public const int MaxUpgradeCap = 999;
	public const int MinStartPercent = 50;
	public const int MaxStartPercent = 500;
	public const int MinSlotSpins = 1;
	public const int MaxSlotSpins = 10;
	public const int MaxShopSlotSpins = 10;

	// Gamble Upgrade.
	public bool GambleEnabled { get; init; } = true;
	public int GambleDestroyWeight { get; init; } = 10;
	public int GambleLoseWeight { get; init; } = 20;
	public int GamblePlus2Weight { get; init; } = 25;
	public int GamblePlus3Weight { get; init; } = 25;
	public int GamblePlus4Weight { get; init; } = 15;
	public int GambleJackpotWeight { get; init; } = 5;
	public int JackpotUpgrades { get; init; } = 6;

	// Forge Relic.
	public bool ForgeEnabled { get; init; } = true;
	public int ForgeGoldCost { get; init; }

	// Card upgrades. MaxUpgradeLevel 0 = no extra cap.
	public bool UnlimitedUpgrades { get; init; } = true;
	public int MaxUpgradeLevel { get; init; }

	// Enemy difficulty. Loop bonuses themselves (Plague Spear/Shield) are chosen at the Architect, as before.
	public EnemyScalingMode ScalingMode { get; init; } = EnemyScalingMode.Linear;
	public int StartHpPercent { get; init; } = 100;
	public int StartDamagePercent { get; init; } = 100;

	/// <summary>Extra max HP for elites and bosses, on top of the enemy HP above (100 = no extra).</summary>
	public int EliteHpPercent { get; init; } = 100;
	public int BossHpPercent { get; init; } = 100;

	// Slot Machine rest option. Weights are in SlotMachineRestSiteOption.Outcome order.
	public bool SlotsEnabled { get; init; } = true;
	public int SlotCost { get; init; } = 50;
	public int SlotSpins { get; init; } = 3;

	/// <summary>Slot Machine spins per shop visit; 0 removes the machine from shops.</summary>
	public int SlotShopSpins { get; init; } = 3;
	public int SlotJackpotWeight { get; init; } = 5;
	public int SlotDoubleWeight { get; init; } = 10;
	public int SlotRelicWeight { get; init; } = 5;
	public int SlotPotionWeight { get; init; } = 12;
	public int SlotRareCardWeight { get; init; } = 8;
	public int SlotUpgradeWeight { get; init; } = 10;
	public int SlotHealWeight { get; init; } = 10;
	public int SlotMaxHpWeight { get; init; } = 5;
	public int SlotNothingWeight { get; init; } = 15;
	public int SlotLoseHpWeight { get; init; } = 8;
	public int SlotCurseWeight { get; init; } = 5;
	public int SlotLoseGoldWeight { get; init; } = 7;

	/// <summary>The grand prize (Miniature Tent) in tenths of a weight point, so the default 5 is 0.5 against the others' 100.</summary>
	public int SlotGrandPrizeTenths { get; init; } = 5;
	public const int MaxGrandPrizeTenths = 1000;

	// Mastery: bonuses unlocked at milestone upgrade levels (0 turns one off). See MasteryRules.
	public const int MaxMasteryLevel = 100;
	public bool MasteryEnabled { get; init; } = true;
	public int MasteryCostLevel1 { get; init; } = 5;
	public int MasteryCostLevel2 { get; init; } = 10;
	public int MasteryCostLevel3 { get; init; } = 20;
	public int MasteryRetainLevel { get; init; } = 3;
	public int MasteryEtherealLevel { get; init; } = 4;
	public int MasteryInnateLevel { get; init; } = 7;
	public int MasteryExhaustLevel { get; init; } = 8;
	public int MasteryBonusLevel1 { get; init; } = 5;
	public int MasteryBonusLevel2 { get; init; } = 15;

	// Casino "?" event: the Slot Machine and Gamble Upgrade, cheaper and luckier. See UnlimitedCasino.
	public const int MaxCasinoSpins = 10;
	public const int MaxCasinoGambles = 5;
	public bool CasinoEnabled { get; init; } = true;

	/// <summary>Chance (%) that a "?" event room is the Casino; it appears at most once per run (once per endless loop).</summary>
	public int CasinoChancePercent { get; init; } = 30;

	/// <summary>Price of a casino spin or gamble as a % of the Slot Machine's gold per spin (prizes stay full size).</summary>
	public int CasinoPricePercent { get; init; } = 50;
	public int CasinoSpins { get; init; } = 5;
	public int CasinoGambles { get; init; } = 2;

	/// <summary>Bad results' weight in the casino, % of normal; jackpots get the same amount in reverse (50 = bad x0.5, jackpot x1.5).</summary>
	public int CasinoBadOddsPercent { get; init; } = 50;

	public int CasinoCost => SlotCost * CasinoPricePercent / 100;

	public bool CasinoAvailable => CasinoEnabled && ((SlotsAvailable && CasinoSpins > 0) || (GambleAvailable && CasinoGambles > 0));

	public static RunSettings Default { get; } = new();

	public bool IsDefault => Equals(Default);

	/// <summary>Gamble weights in <see cref="GambleRestSiteOption.Outcome"/> order.</summary>
	public int[] GambleWeights => [GambleDestroyWeight, GambleLoseWeight, GamblePlus2Weight, GamblePlus3Weight, GamblePlus4Weight, GambleJackpotWeight];

	public int GambleWeightTotal => GambleDestroyWeight + GambleLoseWeight + GamblePlus2Weight + GamblePlus3Weight + GamblePlus4Weight + GambleJackpotWeight;

	public bool GambleAvailable => GambleEnabled && GambleWeightTotal > 0;

	/// <summary>Slot weights in <see cref="SlotMachineRestSiteOption.Outcome"/> order.</summary>
	public int[] SlotWeights => [SlotJackpotWeight, SlotDoubleWeight, SlotRelicWeight, SlotPotionWeight, SlotRareCardWeight, SlotUpgradeWeight, SlotHealWeight, SlotMaxHpWeight, SlotNothingWeight, SlotLoseHpWeight, SlotCurseWeight, SlotLoseGoldWeight];

	public int SlotWeightTotal => SlotJackpotWeight + SlotDoubleWeight + SlotRelicWeight + SlotPotionWeight + SlotRareCardWeight + SlotUpgradeWeight
		+ SlotHealWeight + SlotMaxHpWeight + SlotNothingWeight + SlotLoseHpWeight + SlotCurseWeight + SlotLoseGoldWeight;

	/// <summary>All slot outcomes in tenths of a weight point, in Outcome order including the grand prize; what a spin rolls on.</summary>
	public int[] SlotRollWeights => [.. SlotWeights.Select(w => w * 10), SlotGrandPrizeTenths];

	public int SlotRollTotal => SlotWeightTotal * 10 + SlotGrandPrizeTenths;

	public bool SlotsAvailable => SlotsEnabled && SlotRollTotal > 0;

	public RunSettings Normalized() => this with
	{
		GambleDestroyWeight = Weight(GambleDestroyWeight),
		GambleLoseWeight = Weight(GambleLoseWeight),
		GamblePlus2Weight = Weight(GamblePlus2Weight),
		GamblePlus3Weight = Weight(GamblePlus3Weight),
		GamblePlus4Weight = Weight(GamblePlus4Weight),
		GambleJackpotWeight = Weight(GambleJackpotWeight),
		JackpotUpgrades = Math.Clamp(JackpotUpgrades, MinJackpot, MaxJackpot),
		ForgeGoldCost = Math.Clamp(ForgeGoldCost, 0, MaxGoldCost),
		MaxUpgradeLevel = Math.Clamp(MaxUpgradeLevel, 0, MaxUpgradeCap),
		ScalingMode = Enum.IsDefined(ScalingMode) ? ScalingMode : EnemyScalingMode.Linear,
		StartHpPercent = Math.Clamp(StartHpPercent, MinStartPercent, MaxStartPercent),
		StartDamagePercent = Math.Clamp(StartDamagePercent, MinStartPercent, MaxStartPercent),
		EliteHpPercent = Math.Clamp(EliteHpPercent, MinStartPercent, MaxStartPercent),
		BossHpPercent = Math.Clamp(BossHpPercent, MinStartPercent, MaxStartPercent),
		SlotCost = Math.Clamp(SlotCost, 0, MaxGoldCost),
		SlotSpins = Math.Clamp(SlotSpins, MinSlotSpins, MaxSlotSpins),
		SlotShopSpins = Math.Clamp(SlotShopSpins, 0, MaxShopSlotSpins),
		SlotJackpotWeight = Weight(SlotJackpotWeight),
		SlotDoubleWeight = Weight(SlotDoubleWeight),
		SlotRelicWeight = Weight(SlotRelicWeight),
		SlotPotionWeight = Weight(SlotPotionWeight),
		SlotRareCardWeight = Weight(SlotRareCardWeight),
		SlotUpgradeWeight = Weight(SlotUpgradeWeight),
		SlotHealWeight = Weight(SlotHealWeight),
		SlotMaxHpWeight = Weight(SlotMaxHpWeight),
		SlotNothingWeight = Weight(SlotNothingWeight),
		SlotLoseHpWeight = Weight(SlotLoseHpWeight),
		SlotCurseWeight = Weight(SlotCurseWeight),
		SlotLoseGoldWeight = Weight(SlotLoseGoldWeight),
		SlotGrandPrizeTenths = Math.Clamp(SlotGrandPrizeTenths, 0, MaxGrandPrizeTenths),
		MasteryCostLevel1 = Mastery(MasteryCostLevel1),
		MasteryCostLevel2 = Mastery(MasteryCostLevel2),
		MasteryCostLevel3 = Mastery(MasteryCostLevel3),
		MasteryRetainLevel = Mastery(MasteryRetainLevel),
		MasteryEtherealLevel = Mastery(MasteryEtherealLevel),
		MasteryInnateLevel = Mastery(MasteryInnateLevel),
		MasteryExhaustLevel = Mastery(MasteryExhaustLevel),
		MasteryBonusLevel1 = Mastery(MasteryBonusLevel1),
		MasteryBonusLevel2 = Mastery(MasteryBonusLevel2),
		CasinoChancePercent = Math.Clamp(CasinoChancePercent, 0, 100),
		CasinoPricePercent = Math.Clamp(CasinoPricePercent, 0, 100),
		CasinoSpins = Math.Clamp(CasinoSpins, 0, MaxCasinoSpins),
		CasinoGambles = Math.Clamp(CasinoGambles, 0, MaxCasinoGambles),
		CasinoBadOddsPercent = Math.Clamp(CasinoBadOddsPercent, 0, 100),
	};

	private static int Mastery(int level) => Math.Clamp(level, 0, MaxMasteryLevel);

	private static int Weight(int value) => Math.Clamp(value, MinWeight, MaxWeight);

	/// <summary>Lab only: forces the settings every run reads, so solo checks can exercise non-default values.</summary>
	internal static RunSettings? LabOverride { get; set; }

	/// <summary>The settings saved in a run while <see cref="RunState.FromSerializable"/> rebuilds it (see UnlimitedUpgradePatches).</summary>
	[ThreadStatic] internal static RunSettings? Loading;

	/// <summary>The settings for a run: its snapshot, or the defaults when it has none.</summary>
	public static RunSettings For(IRunState? runState) => LabOverride ?? EndlessLoop.GetModifier(runState)?.RunSettings ?? Default;

	/// <summary>The settings for the run being played right now (defaults outside a run).</summary>
	public static RunSettings Current => For(RunManager.Instance?.DebugOnlyGetState());

	public override string ToString() =>
		$"gamble={(GambleEnabled ? "on" : "off")}[{string.Join("/", GambleWeights)} jackpot+{JackpotUpgrades}] " +
		$"forge={(ForgeEnabled ? "on" : "off")} cost={ForgeGoldCost} upgrades={(UnlimitedUpgrades ? "unlimited" : "vanilla")} cap={MaxUpgradeLevel} " +
		$"scaling={ScalingMode} startHp={StartHpPercent}% startDmg={StartDamagePercent}% elite={EliteHpPercent}% boss={BossHpPercent}% " +
		$"slots={(SlotsEnabled ? "on" : "off")}[{string.Join("/", SlotWeights)} cost={SlotCost} spins={SlotSpins} shop={SlotShopSpins} grand={SlotGrandPrizeTenths / 10m:0.#}] " +
		$"mastery={(MasteryEnabled ? "on" : "off")}[cost {MasteryCostLevel1}/{MasteryCostLevel2}/{MasteryCostLevel3} retain {MasteryRetainLevel} " +
		$"ethereal {MasteryEtherealLevel} innate {MasteryInnateLevel} exhaust {MasteryExhaustLevel} bonus {MasteryBonusLevel1}/{MasteryBonusLevel2}] " +
		$"casino={(CasinoEnabled ? "on" : "off")}[chance {CasinoChancePercent}% price {CasinoPricePercent}% spins {CasinoSpins} gambles {CasinoGambles} bad {CasinoBadOddsPercent}%]";
}
