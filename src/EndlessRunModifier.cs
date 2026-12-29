using MegaCrit.Sts2.Core.Rooms;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace UnlimitedGameplay;

/// <summary>
/// The single source of truth for an endless run. It is added to <see cref="RunState.Modifiers"/> when the first
/// loop starts, so it is saved with the run, sent to rejoining players, and receives hooks no matter which
/// players are alive. It replaces the original mod's "primary player's relic" logic, which stopped scaling
/// enemies when the host died.
/// </summary>
public sealed class EndlessRunModifier : ModifierModel
{
	private int _loop;
	private int _spearPercent = EndlessSettings.DefaultSpearPercent;
	private int _shieldPercent = EndlessSettings.DefaultShieldPercent;
	private int _rewardFlags = EndlessSettings.AllRewardFlags;
	private int _floorsBeforeLoop;
	private string _originalSeed = string.Empty;

	/// <summary>Completed Architect visits, i.e. the number of the loop currently being played (0 before the first loop).</summary>
	[SavedProperty]
	public int Loop
	{
		get => _loop;
		set { AssertMutable(); _loop = Math.Max(0, value); }
	}

	[SavedProperty]
	public int SpearPercent
	{
		get => _spearPercent;
		set { AssertMutable(); _spearPercent = EndlessSettings.ClampPercent(value); }
	}

	[SavedProperty]
	public int ShieldPercent
	{
		get => _shieldPercent;
		set { AssertMutable(); _shieldPercent = EndlessSettings.ClampPercent(value); }
	}

	[SavedProperty]
	public int RewardFlags
	{
		get => _rewardFlags;
		set { AssertMutable(); _rewardFlags = value & EndlessSettings.AllRewardFlags; }
	}

	/// <summary>Floors climbed in previous loops (map point history is reset every loop).</summary>
	[SavedProperty]
	public int FloorsBeforeLoop
	{
		get => _floorsBeforeLoop;
		set { AssertMutable(); _floorsBeforeLoop = Math.Max(0, value); }
	}

	/// <summary>The run's seed before the first loop re-seeded it, for display and loop seed derivation.</summary>
	[SavedProperty]
	public string OriginalSeed
	{
		get => _originalSeed;
		set { AssertMutable(); _originalSeed = value ?? string.Empty; }
	}

	public EndlessSettings Settings => new(SpearPercent, ShieldPercent, RewardFlags);

	// ---- Pre-run settings snapshot (the host's, taken when the run starts; see RunSettingsSync) ----------------------
	// Every property is saved with the run and sent with it to joining players. Saves from before v1.3.0 lack them and
	// keep these initial values, which are RunSettings.Default.

	private RunSettings _runSettings = RunSettings.Default;

	public RunSettings RunSettings
	{
		get => _runSettings;
		set { AssertMutable(); _runSettings = (value ?? RunSettings.Default).Normalized(); }
	}

	private void SetRun(Func<RunSettings, RunSettings> change)
	{
		AssertMutable();
		_runSettings = change(_runSettings).Normalized();
	}

	[SavedProperty] public bool GambleEnabled { get => _runSettings.GambleEnabled; set => SetRun(s => s with { GambleEnabled = value }); }
	[SavedProperty] public int GambleDestroyWeight { get => _runSettings.GambleDestroyWeight; set => SetRun(s => s with { GambleDestroyWeight = value }); }
	[SavedProperty] public int GambleLoseWeight { get => _runSettings.GambleLoseWeight; set => SetRun(s => s with { GambleLoseWeight = value }); }
	[SavedProperty] public int GamblePlus2Weight { get => _runSettings.GamblePlus2Weight; set => SetRun(s => s with { GamblePlus2Weight = value }); }
	[SavedProperty] public int GamblePlus3Weight { get => _runSettings.GamblePlus3Weight; set => SetRun(s => s with { GamblePlus3Weight = value }); }
	[SavedProperty] public int GamblePlus4Weight { get => _runSettings.GamblePlus4Weight; set => SetRun(s => s with { GamblePlus4Weight = value }); }
	[SavedProperty] public int GambleJackpotWeight { get => _runSettings.GambleJackpotWeight; set => SetRun(s => s with { GambleJackpotWeight = value }); }
	[SavedProperty] public int JackpotUpgrades { get => _runSettings.JackpotUpgrades; set => SetRun(s => s with { JackpotUpgrades = value }); }
	[SavedProperty] public bool ForgeEnabled { get => _runSettings.ForgeEnabled; set => SetRun(s => s with { ForgeEnabled = value }); }
	[SavedProperty] public bool SlotsEnabled { get => _runSettings.SlotsEnabled; set => SetRun(s => s with { SlotsEnabled = value }); }
	[SavedProperty] public int SlotCost { get => _runSettings.SlotCost; set => SetRun(s => s with { SlotCost = value }); }
	[SavedProperty] public int SlotSpins { get => _runSettings.SlotSpins; set => SetRun(s => s with { SlotSpins = value }); }
	[SavedProperty] public int SlotShopSpins { get => _runSettings.SlotShopSpins; set => SetRun(s => s with { SlotShopSpins = value }); }
	[SavedProperty] public int SlotGrandPrizeTenths { get => _runSettings.SlotGrandPrizeTenths; set => SetRun(s => s with { SlotGrandPrizeTenths = value }); }
	[SavedProperty] public bool MasteryEnabled { get => _runSettings.MasteryEnabled; set => SetRun(s => s with { MasteryEnabled = value }); }
	[SavedProperty] public int MasteryCostLevel1 { get => _runSettings.MasteryCostLevel1; set => SetRun(s => s with { MasteryCostLevel1 = value }); }
	[SavedProperty] public int MasteryCostLevel2 { get => _runSettings.MasteryCostLevel2; set => SetRun(s => s with { MasteryCostLevel2 = value }); }
	[SavedProperty] public int MasteryCostLevel3 { get => _runSettings.MasteryCostLevel3; set => SetRun(s => s with { MasteryCostLevel3 = value }); }
	[SavedProperty] public int MasteryRetainLevel { get => _runSettings.MasteryRetainLevel; set => SetRun(s => s with { MasteryRetainLevel = value }); }
	[SavedProperty] public int MasteryEtherealLevel { get => _runSettings.MasteryEtherealLevel; set => SetRun(s => s with { MasteryEtherealLevel = value }); }
	[SavedProperty] public int MasteryInnateLevel { get => _runSettings.MasteryInnateLevel; set => SetRun(s => s with { MasteryInnateLevel = value }); }
	[SavedProperty] public int MasteryExhaustLevel { get => _runSettings.MasteryExhaustLevel; set => SetRun(s => s with { MasteryExhaustLevel = value }); }
	[SavedProperty] public int MasteryBonusLevel1 { get => _runSettings.MasteryBonusLevel1; set => SetRun(s => s with { MasteryBonusLevel1 = value }); }
	[SavedProperty] public int MasteryBonusLevel2 { get => _runSettings.MasteryBonusLevel2; set => SetRun(s => s with { MasteryBonusLevel2 = value }); }
	[SavedProperty] public int SlotJackpotWeight { get => _runSettings.SlotJackpotWeight; set => SetRun(s => s with { SlotJackpotWeight = value }); }
	[SavedProperty] public int SlotDoubleWeight { get => _runSettings.SlotDoubleWeight; set => SetRun(s => s with { SlotDoubleWeight = value }); }
	[SavedProperty] public int SlotRelicWeight { get => _runSettings.SlotRelicWeight; set => SetRun(s => s with { SlotRelicWeight = value }); }
	[SavedProperty] public int SlotPotionWeight { get => _runSettings.SlotPotionWeight; set => SetRun(s => s with { SlotPotionWeight = value }); }
	[SavedProperty] public int SlotRareCardWeight { get => _runSettings.SlotRareCardWeight; set => SetRun(s => s with { SlotRareCardWeight = value }); }
	[SavedProperty] public int SlotUpgradeWeight { get => _runSettings.SlotUpgradeWeight; set => SetRun(s => s with { SlotUpgradeWeight = value }); }
	[SavedProperty] public int SlotHealWeight { get => _runSettings.SlotHealWeight; set => SetRun(s => s with { SlotHealWeight = value }); }
	[SavedProperty] public int SlotMaxHpWeight { get => _runSettings.SlotMaxHpWeight; set => SetRun(s => s with { SlotMaxHpWeight = value }); }
	[SavedProperty] public int SlotNothingWeight { get => _runSettings.SlotNothingWeight; set => SetRun(s => s with { SlotNothingWeight = value }); }
	[SavedProperty] public int SlotLoseHpWeight { get => _runSettings.SlotLoseHpWeight; set => SetRun(s => s with { SlotLoseHpWeight = value }); }
	[SavedProperty] public int SlotCurseWeight { get => _runSettings.SlotCurseWeight; set => SetRun(s => s with { SlotCurseWeight = value }); }
	[SavedProperty] public int SlotLoseGoldWeight { get => _runSettings.SlotLoseGoldWeight; set => SetRun(s => s with { SlotLoseGoldWeight = value }); }
	[SavedProperty] public int ForgeGoldCost { get => _runSettings.ForgeGoldCost; set => SetRun(s => s with { ForgeGoldCost = value }); }
	[SavedProperty] public bool UnlimitedUpgrades { get => _runSettings.UnlimitedUpgrades; set => SetRun(s => s with { UnlimitedUpgrades = value }); }
	[SavedProperty] public int MaxUpgradeLevel { get => _runSettings.MaxUpgradeLevel; set => SetRun(s => s with { MaxUpgradeLevel = value }); }
	[SavedProperty] public int ScalingMode { get => (int)_runSettings.ScalingMode; set => SetRun(s => s with { ScalingMode = (EnemyScalingMode)value }); }
	[SavedProperty] public int StartHpPercent { get => _runSettings.StartHpPercent; set => SetRun(s => s with { StartHpPercent = value }); }
	[SavedProperty] public int StartDamagePercent { get => _runSettings.StartDamagePercent; set => SetRun(s => s with { StartDamagePercent = value }); }
	[SavedProperty] public int EliteHpPercent { get => _runSettings.EliteHpPercent; set => SetRun(s => s with { EliteHpPercent = value }); }
	[SavedProperty] public int BossHpPercent { get => _runSettings.BossHpPercent; set => SetRun(s => s with { BossHpPercent = value }); }
	[SavedProperty] public bool CasinoEnabled { get => _runSettings.CasinoEnabled; set => SetRun(s => s with { CasinoEnabled = value }); }
	[SavedProperty] public int CasinoChancePercent { get => _runSettings.CasinoChancePercent; set => SetRun(s => s with { CasinoChancePercent = value }); }
	[SavedProperty] public int CasinoPricePercent { get => _runSettings.CasinoPricePercent; set => SetRun(s => s with { CasinoPricePercent = value }); }
	[SavedProperty] public int CasinoSpins { get => _runSettings.CasinoSpins; set => SetRun(s => s with { CasinoSpins = value }); }
	[SavedProperty] public int CasinoGambles { get => _runSettings.CasinoGambles; set => SetRun(s => s with { CasinoGambles = value }); }
	[SavedProperty] public int CasinoBadOddsPercent { get => _runSettings.CasinoBadOddsPercent; set => SetRun(s => s with { CasinoBadOddsPercent = value }); }

	/// <summary>Some "?" rooms become the Casino (deterministic per run seed and floor; at most once per run or loop).</summary>
	public override EventModel ModifyNextEvent(EventModel currentEvent) => UnlimitedCasino.MaybeReplace(RunState, currentEvent);

	// ---- Multipliers -----------------------------------------------------------------------------------------------

	/// <summary>Largest multiplier any setting combination may reach; exponential scaling over many loops would overflow.</summary>
	internal const decimal MaxMultiplier = 1_000_000m;

	/// <summary>Enemy attack damage: starting difficulty × Plague Spear loop bonus.</summary>
	public decimal DamageMultiplier => Math.Min(MaxMultiplier, _runSettings.StartDamagePercent / 100m * LoopFactor(SpearPercent));

	/// <summary>Enemy block (Plague Shield loop bonus only; starting difficulty changes HP, not block).</summary>
	public decimal ToughnessMultiplier => LoopFactor(ShieldPercent);

	/// <summary>Enemy max HP, healing and HP-measured powers: starting difficulty × Plague Shield loop bonus.</summary>
	public decimal HpMultiplier => Math.Min(MaxMultiplier, _runSettings.StartHpPercent / 100m * LoopFactor(ShieldPercent) * TierFactor());

	/// <summary>Elite/boss HP setting for the combat being fought (1 outside elite and boss fights).</summary>
	private decimal TierFactor()
	{
		if (_runSettings.EliteHpPercent == 100 && _runSettings.BossHpPercent == 100)
		{
			return 1m;
		}

		return CombatManager.Instance?.DebugOnlyGetState()?.Encounter?.RoomType switch
		{
			RoomType.Elite => _runSettings.EliteHpPercent / 100m,
			RoomType.Boss => _runSettings.BossHpPercent / 100m,
			_ => 1m,
		};
	}

	internal decimal LoopFactor(int percent) => LoopFactor(percent, Loop, _runSettings.ScalingMode);

	internal static decimal LoopFactor(int percent, int loop, EnemyScalingMode mode)
	{
		if (loop <= 0 || percent <= 0)
		{
			return 1m;
		}

		if (mode == EnemyScalingMode.Linear)
		{
			return Math.Min(MaxMultiplier, 1m + percent / 100m * loop);
		}

		double value = Math.Pow(1d + percent / 100d, loop);
		return double.IsFinite(value) && value < (double)MaxMultiplier ? Math.Round((decimal)value, 6) : MaxMultiplier;
	}

	public override LocString Description
	{
		get
		{
			LocString text = new("modifiers", Id.Entry + ".description");
			text.Add("Loop", Loop);
			// Total bonus over the base game, so starting difficulty and exponential scaling are included.
			text.Add("Spear", (int)Math.Round((DamageMultiplier - 1m) * 100m));
			text.Add("Shield", (int)Math.Round((HpMultiplier - 1m) * 100m));
			return text;
		}
	}

	// The game shows modifiers' Neow options when a run has modifiers. This one has none.
	public override Func<Task>? GenerateNeowOption(EventModel eventModel) => null;

	public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
	{
		// Cheap checks first: most damage is the players' own, and the multiplier may need Math.Pow.
		if (dealer is not { Side: CombatSide.Enemy } || amount <= 0m || !props.HasFlag(ValueProp.Move) || props.HasFlag(ValueProp.Unpowered))
		{
			return 1m;
		}

		return DamageMultiplier;
	}

	public override decimal ModifyBlockMultiplicative(Creature target, decimal block, ValueProp props, CardModel? cardSource, CardPlay? cardPlay)
	{
		if (target is not { Side: CombatSide.Enemy } || block <= 0m)
		{
			return 1m;
		}

		return ToughnessMultiplier;
	}

	// ---- Enemy HP -------------------------------------------------------------------------------------------------
	// Initial enemies are scaled at combat start (after monsters' own AfterAddedToRoom HP rolls), spawned enemies when
	// they join, and monsters that set a new absolute max HP mid-fight (Test Subject revives, Tough Egg hatching,
	// Decimillipede segments) through the patches in Patches.ScaleAbsoluteEnemyHp. Each creature is scaled once;
	// the table is weak, so finished combats don't keep creatures alive.

	internal const decimal HpCap = 999_999_999m;

	private static readonly ConditionalWeakTable<Creature, object> ScaledCreatures = new();

	internal static bool IsScalableEnemy(Creature creature)
	{
		return creature.Side == CombatSide.Enemy
			&& creature.HpDisplay == HpDisplay.Normal
			&& creature.MaxHp > 0
			&& creature.MaxHp < HpCap;
	}

	internal static void MarkScaled(Creature creature) => ScaledCreatures.AddOrUpdate(creature, ScaledCreatures);

	internal static decimal ScaleHp(decimal amount, decimal multiplier) => Math.Min(HpCap, Math.Ceiling(amount * multiplier));

	public override async Task BeforeCombatStart()
	{
		if (HpMultiplier == 1m || CombatManager.Instance.DebugOnlyGetState() is not { } combat)
		{
			return;
		}

		foreach (Creature enemy in combat.Enemies.ToList())
		{
			await ScaleNewEnemy(enemy);
		}
	}

	public override Task AfterCreatureAddedToCombat(Creature creature)
	{
		return HpMultiplier == 1m ? Task.CompletedTask : ScaleNewEnemy(creature);
	}

	private async Task ScaleNewEnemy(Creature creature)
	{
		if (!IsScalableEnemy(creature) || ScaledCreatures.TryGetValue(creature, out _))
		{
			return;
		}

		MarkScaled(creature);
		decimal multiplier = HpMultiplier;
		if (multiplier == 1m)
		{
			return;
		}

		bool wasFull = creature.CurrentHp >= creature.MaxHp;
		await CreatureCmd.SetMaxHp(creature, ScaleHp(creature.MaxHp, multiplier));
		// Something already lowered this enemy's HP on purpose (Fur Coat sets it to 1): keep that.
		if (wasFull)
		{
			await CreatureCmd.SetCurrentHp(creature, creature.MaxHp);
		}
	}

	// ---- Enemy powers measured in HP -------------------------------------------------------------------------------
	// Plow and Shriek trigger below an HP threshold, and Hard to Kill / Hardened Shell cap the HP lost per hit or turn;
	// all four scale with the HP (as in the original mod, and as HextechRunes normalizes them). Nothing else needs it:
	// block from powers already passes through ModifyBlockMultiplicative and heals from Regen/Reattach through the
	// heal patch, so scaling those amounts would count the multiplier twice.

	public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount, Creature? applier, out decimal modifiedAmount)
	{
		modifiedAmount = amount;
		if (amount <= 0m || target.Side != CombatSide.Enemy || canonicalPower is not (PlowPower or ShriekPower or HardToKillPower or HardenedShellPower))
		{
			return false;
		}

		decimal multiplier = HpMultiplier;
		if (multiplier == 1m)
		{
			return false;
		}

		modifiedAmount = ScaleHp(amount, multiplier);
		return modifiedAmount != amount;
	}
}
