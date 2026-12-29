using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using MegaCrit.Sts2.Core.Logging;

namespace UnlimitedGameplay;

/// <summary>Optional per-loop curse relics. Values are bit positions in <see cref="EndlessSettings.RewardFlags"/>.</summary>
public enum EndlessOptionalReward
{
	MimicInfestation = 0,
	TimeMaze = 1,
	Muzzle = 2,
	HorribleTrophy = 3,
}

/// <summary>
/// The settings that change gameplay. In multiplayer every peer must use the same values, so a snapshot of the
/// host's settings is carried by the vote and stored in the run (see <see cref="EndlessRunModifier"/>).
/// </summary>
public readonly record struct EndlessSettings(int SpearPercent, int ShieldPercent, int RewardFlags)
{
	public const int DefaultSpearPercent = 50;
	public const int DefaultShieldPercent = 75;
	public const int MinPercent = 0;
	public const int MaxPercent = 500;
	public const int PercentStep = 5;
	public const int AllRewardFlags = 0b1111;

	public static EndlessSettings Default => new(DefaultSpearPercent, DefaultShieldPercent, AllRewardFlags);

	public EndlessSettings Normalized() => new(ClampPercent(SpearPercent), ClampPercent(ShieldPercent), RewardFlags & AllRewardFlags);

	public bool IsRewardEnabled(EndlessOptionalReward reward) => (RewardFlags & (1 << (int)reward)) != 0;

	public static int ClampPercent(int percent) => Math.Clamp(percent, MinPercent, MaxPercent);

	public override string ToString() => $"spear={SpearPercent}% shield={ShieldPercent}% rewards=0b{Convert.ToString(RewardFlags, 2).PadLeft(4, '0')}";
}

/// <summary>Local, per-machine configuration stored at user://UnlimitedGameplay/config.json.</summary>
internal sealed class EndlessConfig
{
	private const string FileName = "config.json";
	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
	private static readonly object Gate = new();
	private static EndlessConfig? _current;

	[JsonPropertyName("plague_spear_percent")]
	public int PlagueSpearPercent { get; set; } = EndlessSettings.DefaultSpearPercent;

	[JsonPropertyName("plague_shield_percent")]
	public int PlagueShieldPercent { get; set; } = EndlessSettings.DefaultShieldPercent;

	[JsonPropertyName("grant_mimic_infestation")]
	public bool GrantMimicInfestation { get; set; } = true;

	[JsonPropertyName("grant_time_maze")]
	public bool GrantTimeMaze { get; set; } = true;

	[JsonPropertyName("grant_muzzle")]
	public bool GrantMuzzle { get; set; } = true;

	[JsonPropertyName("grant_horrible_trophy")]
	public bool GrantHorribleTrophy { get; set; } = true;

	// ---- Pre-run settings (RunSettings). Only the host's or solo player's values are used, snapshotted at run start. --

	[JsonPropertyName("gamble_enabled")] public bool GambleEnabled { get; set; } = RunSettings.Default.GambleEnabled;
	[JsonPropertyName("gamble_weight_destroy")] public int GambleDestroyWeight { get; set; } = RunSettings.Default.GambleDestroyWeight;
	[JsonPropertyName("gamble_weight_lose_upgrades")] public int GambleLoseWeight { get; set; } = RunSettings.Default.GambleLoseWeight;
	[JsonPropertyName("gamble_weight_plus2")] public int GamblePlus2Weight { get; set; } = RunSettings.Default.GamblePlus2Weight;
	[JsonPropertyName("gamble_weight_plus3")] public int GamblePlus3Weight { get; set; } = RunSettings.Default.GamblePlus3Weight;
	[JsonPropertyName("gamble_weight_plus4")] public int GamblePlus4Weight { get; set; } = RunSettings.Default.GamblePlus4Weight;
	[JsonPropertyName("gamble_weight_jackpot")] public int GambleJackpotWeight { get; set; } = RunSettings.Default.GambleJackpotWeight;
	[JsonPropertyName("gamble_jackpot_upgrades")] public int JackpotUpgrades { get; set; } = RunSettings.Default.JackpotUpgrades;
	[JsonPropertyName("forge_enabled")] public bool ForgeEnabled { get; set; } = RunSettings.Default.ForgeEnabled;
	[JsonPropertyName("forge_gold_cost")] public int ForgeGoldCost { get; set; } = RunSettings.Default.ForgeGoldCost;
	[JsonPropertyName("unlimited_upgrades")] public bool UnlimitedUpgrades { get; set; } = RunSettings.Default.UnlimitedUpgrades;
	[JsonPropertyName("max_upgrade_level")] public int MaxUpgradeLevel { get; set; } = RunSettings.Default.MaxUpgradeLevel;
	[JsonPropertyName("enemy_scaling_mode")] public string ScalingMode { get; set; } = "linear";
	[JsonPropertyName("start_enemy_hp_percent")] public int StartHpPercent { get; set; } = RunSettings.Default.StartHpPercent;
	[JsonPropertyName("start_enemy_damage_percent")] public int StartDamagePercent { get; set; } = RunSettings.Default.StartDamagePercent;
	[JsonPropertyName("elite_hp_percent")] public int EliteHpPercent { get; set; } = RunSettings.Default.EliteHpPercent;
	[JsonPropertyName("boss_hp_percent")] public int BossHpPercent { get; set; } = RunSettings.Default.BossHpPercent;

	/// <summary>Which difficulty preset the values match (written for reference; choose presets in the settings panel).</summary>
	[JsonPropertyName("preset")] public string Preset { get; set; } = "normal";

	/// <summary>The player's own values, saved when they pick a preset so "Custom" can bring them back.</summary>
	[JsonPropertyName("custom_backup")] public CustomBackup? Backup { get; set; }

	internal sealed class CustomBackup
	{
		[JsonPropertyName("settings")] public RunSettings? Settings { get; set; }
		[JsonPropertyName("plague_spear_percent")] public int SpearPercent { get; set; }
		[JsonPropertyName("plague_shield_percent")] public int ShieldPercent { get; set; }
	}
	[JsonPropertyName("slots_enabled")] public bool SlotsEnabled { get; set; } = RunSettings.Default.SlotsEnabled;
	[JsonPropertyName("slot_cost")] public int SlotCost { get; set; } = RunSettings.Default.SlotCost;
	[JsonPropertyName("slot_spins")] public int SlotSpins { get; set; } = RunSettings.Default.SlotSpins;
	[JsonPropertyName("slots_spins_per_shop")] public int SlotShopSpins { get; set; } = RunSettings.Default.SlotShopSpins;
	/// <summary>Grand prize weight; decimals allowed (0.5 = half a point against the other weights).</summary>
	[JsonPropertyName("slot_weight_grand_prize")] public decimal SlotGrandPrizeWeight { get; set; } = RunSettings.Default.SlotGrandPrizeTenths / 10m;
	[JsonPropertyName("mastery_enabled")] public bool MasteryEnabled { get; set; } = RunSettings.Default.MasteryEnabled;
	[JsonPropertyName("mastery_cost_level_1")] public int MasteryCostLevel1 { get; set; } = RunSettings.Default.MasteryCostLevel1;
	[JsonPropertyName("mastery_cost_level_2")] public int MasteryCostLevel2 { get; set; } = RunSettings.Default.MasteryCostLevel2;
	[JsonPropertyName("mastery_cost_level_3")] public int MasteryCostLevel3 { get; set; } = RunSettings.Default.MasteryCostLevel3;
	[JsonPropertyName("mastery_retain_level")] public int MasteryRetainLevel { get; set; } = RunSettings.Default.MasteryRetainLevel;
	[JsonPropertyName("mastery_remove_ethereal_level")] public int MasteryEtherealLevel { get; set; } = RunSettings.Default.MasteryEtherealLevel;
	[JsonPropertyName("mastery_innate_level")] public int MasteryInnateLevel { get; set; } = RunSettings.Default.MasteryInnateLevel;
	[JsonPropertyName("mastery_remove_exhaust_level")] public int MasteryExhaustLevel { get; set; } = RunSettings.Default.MasteryExhaustLevel;
	[JsonPropertyName("mastery_energy_draw_level_1")] public int MasteryBonusLevel1 { get; set; } = RunSettings.Default.MasteryBonusLevel1;
	[JsonPropertyName("mastery_energy_draw_level_2")] public int MasteryBonusLevel2 { get; set; } = RunSettings.Default.MasteryBonusLevel2;
	[JsonPropertyName("casino_enabled")] public bool CasinoEnabled { get; set; } = RunSettings.Default.CasinoEnabled;
	[JsonPropertyName("casino_chance_percent")] public int CasinoChancePercent { get; set; } = RunSettings.Default.CasinoChancePercent;
	[JsonPropertyName("casino_price_percent")] public int CasinoPricePercent { get; set; } = RunSettings.Default.CasinoPricePercent;
	[JsonPropertyName("casino_spins")] public int CasinoSpins { get; set; } = RunSettings.Default.CasinoSpins;
	[JsonPropertyName("casino_gambles")] public int CasinoGambles { get; set; } = RunSettings.Default.CasinoGambles;
	[JsonPropertyName("casino_bad_odds_percent")] public int CasinoBadOddsPercent { get; set; } = RunSettings.Default.CasinoBadOddsPercent;
	[JsonPropertyName("slot_weight_jackpot")] public int SlotJackpotWeight { get; set; } = RunSettings.Default.SlotJackpotWeight;
	[JsonPropertyName("slot_weight_double")] public int SlotDoubleWeight { get; set; } = RunSettings.Default.SlotDoubleWeight;
	[JsonPropertyName("slot_weight_relic")] public int SlotRelicWeight { get; set; } = RunSettings.Default.SlotRelicWeight;
	[JsonPropertyName("slot_weight_potion")] public int SlotPotionWeight { get; set; } = RunSettings.Default.SlotPotionWeight;
	[JsonPropertyName("slot_weight_rare_card")] public int SlotRareCardWeight { get; set; } = RunSettings.Default.SlotRareCardWeight;
	[JsonPropertyName("slot_weight_upgrade")] public int SlotUpgradeWeight { get; set; } = RunSettings.Default.SlotUpgradeWeight;
	[JsonPropertyName("slot_weight_heal")] public int SlotHealWeight { get; set; } = RunSettings.Default.SlotHealWeight;
	[JsonPropertyName("slot_weight_max_hp")] public int SlotMaxHpWeight { get; set; } = RunSettings.Default.SlotMaxHpWeight;
	[JsonPropertyName("slot_weight_nothing")] public int SlotNothingWeight { get; set; } = RunSettings.Default.SlotNothingWeight;
	[JsonPropertyName("slot_weight_lose_hp")] public int SlotLoseHpWeight { get; set; } = RunSettings.Default.SlotLoseHpWeight;
	[JsonPropertyName("slot_weight_curse")] public int SlotCurseWeight { get; set; } = RunSettings.Default.SlotCurseWeight;
	[JsonPropertyName("slot_weight_lose_gold")] public int SlotLoseGoldWeight { get; set; } = RunSettings.Default.SlotLoseGoldWeight;

	private RunSettings ToRunSettings() => new RunSettings
	{
		GambleEnabled = GambleEnabled,
		GambleDestroyWeight = GambleDestroyWeight,
		GambleLoseWeight = GambleLoseWeight,
		GamblePlus2Weight = GamblePlus2Weight,
		GamblePlus3Weight = GamblePlus3Weight,
		GamblePlus4Weight = GamblePlus4Weight,
		GambleJackpotWeight = GambleJackpotWeight,
		JackpotUpgrades = JackpotUpgrades,
		ForgeEnabled = ForgeEnabled,
		ForgeGoldCost = ForgeGoldCost,
		UnlimitedUpgrades = UnlimitedUpgrades,
		MaxUpgradeLevel = MaxUpgradeLevel,
		ScalingMode = string.Equals(ScalingMode?.Trim(), "exponential", StringComparison.OrdinalIgnoreCase) ? EnemyScalingMode.Exponential : EnemyScalingMode.Linear,
		StartHpPercent = StartHpPercent,
		StartDamagePercent = StartDamagePercent,
		EliteHpPercent = EliteHpPercent,
		BossHpPercent = BossHpPercent,
		SlotsEnabled = SlotsEnabled,
		SlotCost = SlotCost,
		SlotSpins = SlotSpins,
		SlotShopSpins = SlotShopSpins,
		SlotGrandPrizeTenths = (int)Math.Round(Math.Clamp(SlotGrandPrizeWeight, 0m, 100m) * 10m),
		MasteryEnabled = MasteryEnabled,
		MasteryCostLevel1 = MasteryCostLevel1,
		MasteryCostLevel2 = MasteryCostLevel2,
		MasteryCostLevel3 = MasteryCostLevel3,
		MasteryRetainLevel = MasteryRetainLevel,
		MasteryEtherealLevel = MasteryEtherealLevel,
		MasteryInnateLevel = MasteryInnateLevel,
		MasteryExhaustLevel = MasteryExhaustLevel,
		MasteryBonusLevel1 = MasteryBonusLevel1,
		MasteryBonusLevel2 = MasteryBonusLevel2,
		CasinoEnabled = CasinoEnabled,
		CasinoChancePercent = CasinoChancePercent,
		CasinoPricePercent = CasinoPricePercent,
		CasinoSpins = CasinoSpins,
		CasinoGambles = CasinoGambles,
		CasinoBadOddsPercent = CasinoBadOddsPercent,
		SlotJackpotWeight = SlotJackpotWeight,
		SlotDoubleWeight = SlotDoubleWeight,
		SlotRelicWeight = SlotRelicWeight,
		SlotPotionWeight = SlotPotionWeight,
		SlotRareCardWeight = SlotRareCardWeight,
		SlotUpgradeWeight = SlotUpgradeWeight,
		SlotHealWeight = SlotHealWeight,
		SlotMaxHpWeight = SlotMaxHpWeight,
		SlotNothingWeight = SlotNothingWeight,
		SlotLoseHpWeight = SlotLoseHpWeight,
		SlotCurseWeight = SlotCurseWeight,
		SlotLoseGoldWeight = SlotLoseGoldWeight,
	}.Normalized();

	private void FromRunSettings(RunSettings r)
	{
		r = r.Normalized();
		GambleEnabled = r.GambleEnabled;
		GambleDestroyWeight = r.GambleDestroyWeight;
		GambleLoseWeight = r.GambleLoseWeight;
		GamblePlus2Weight = r.GamblePlus2Weight;
		GamblePlus3Weight = r.GamblePlus3Weight;
		GamblePlus4Weight = r.GamblePlus4Weight;
		GambleJackpotWeight = r.GambleJackpotWeight;
		JackpotUpgrades = r.JackpotUpgrades;
		ForgeEnabled = r.ForgeEnabled;
		ForgeGoldCost = r.ForgeGoldCost;
		UnlimitedUpgrades = r.UnlimitedUpgrades;
		MaxUpgradeLevel = r.MaxUpgradeLevel;
		ScalingMode = r.ScalingMode == EnemyScalingMode.Exponential ? "exponential" : "linear";
		StartHpPercent = r.StartHpPercent;
		StartDamagePercent = r.StartDamagePercent;
		EliteHpPercent = r.EliteHpPercent;
		BossHpPercent = r.BossHpPercent;
		SlotsEnabled = r.SlotsEnabled;
		SlotCost = r.SlotCost;
		SlotSpins = r.SlotSpins;
		SlotShopSpins = r.SlotShopSpins;
		SlotGrandPrizeWeight = r.SlotGrandPrizeTenths / 10m;
		MasteryEnabled = r.MasteryEnabled;
		MasteryCostLevel1 = r.MasteryCostLevel1;
		MasteryCostLevel2 = r.MasteryCostLevel2;
		MasteryCostLevel3 = r.MasteryCostLevel3;
		MasteryRetainLevel = r.MasteryRetainLevel;
		MasteryEtherealLevel = r.MasteryEtherealLevel;
		MasteryInnateLevel = r.MasteryInnateLevel;
		MasteryExhaustLevel = r.MasteryExhaustLevel;
		MasteryBonusLevel1 = r.MasteryBonusLevel1;
		MasteryBonusLevel2 = r.MasteryBonusLevel2;
		CasinoEnabled = r.CasinoEnabled;
		CasinoChancePercent = r.CasinoChancePercent;
		CasinoPricePercent = r.CasinoPricePercent;
		CasinoSpins = r.CasinoSpins;
		CasinoGambles = r.CasinoGambles;
		CasinoBadOddsPercent = r.CasinoBadOddsPercent;
		SlotJackpotWeight = r.SlotJackpotWeight;
		SlotDoubleWeight = r.SlotDoubleWeight;
		SlotRelicWeight = r.SlotRelicWeight;
		SlotPotionWeight = r.SlotPotionWeight;
		SlotRareCardWeight = r.SlotRareCardWeight;
		SlotUpgradeWeight = r.SlotUpgradeWeight;
		SlotHealWeight = r.SlotHealWeight;
		SlotMaxHpWeight = r.SlotMaxHpWeight;
		SlotNothingWeight = r.SlotNothingWeight;
		SlotLoseHpWeight = r.SlotLoseHpWeight;
		SlotCurseWeight = r.SlotCurseWeight;
		SlotLoseGoldWeight = r.SlotLoseGoldWeight;
	}

	/// <summary>This machine's pre-run settings. Gameplay reads <see cref="RunSettings.For"/>, never this.</summary>
	public static RunSettings LocalRunSettings
	{
		get
		{
			lock (Gate)
			{
				return (_current ??= Load()).ToRunSettings();
			}
		}
	}

	public static void SetRunSettings(RunSettings settings) => Update(c => c.FromRunSettings(settings));

	public static bool HasCustomBackup => Current.Backup?.Settings != null;

	public static DifficultyPreset LocalPreset
	{
		get
		{
			EndlessConfig c = Current;
			return DifficultyPresets.Detect(c.ToRunSettings(), c.PlagueSpearPercent, c.PlagueShieldPercent);
		}
	}

	/// <summary>
	/// Replaces every synced gameplay value (and the loop bonuses) with a preset. The player's own values are kept
	/// first, so picking Custom restores them. Local-only settings (reel animation, ping lines) are untouched.
	/// </summary>
	public static void ApplyPreset(DifficultyPreset preset) => Update(c =>
	{
		RunSettings current = c.ToRunSettings();
		if (DifficultyPresets.Detect(current, c.PlagueSpearPercent, c.PlagueShieldPercent) == DifficultyPreset.Custom)
		{
			c.Backup = new CustomBackup { Settings = current, SpearPercent = c.PlagueSpearPercent, ShieldPercent = c.PlagueShieldPercent };
		}

		if (preset == DifficultyPreset.Custom)
		{
			if (c.Backup?.Settings is { } saved)
			{
				c.FromRunSettings(saved);
				c.PlagueSpearPercent = c.Backup.SpearPercent;
				c.PlagueShieldPercent = c.Backup.ShieldPercent;
			}

			return;
		}

		DifficultyPresets.Values v = DifficultyPresets.For(preset);
		c.FromRunSettings(v.Run);
		c.PlagueSpearPercent = v.SpearPercent;
		c.PlagueShieldPercent = v.ShieldPercent;
	});

	/// <summary>Slot-machine reel animation for Gamble Upgrade and the Slot Machine. Local display only; never synchronized.</summary>
	[JsonPropertyName("slots_animation")]
	public bool SlotsAnimationConfig { get; set; } = true;

	public static bool SlotsAnimation
	{
		get
		{
			lock (Gate)
			{
				return (_current ??= Load()).SlotsAnimationConfig;
			}
		}
	}

	public static void SetSlotsAnimation(bool on) => Update(c => c.SlotsAnimationConfig = on);

	/// <summary>Voice lines instead of the game's sound for multiplayer map pings. Local only; never synchronized.</summary>
	[JsonPropertyName("map_ping_sounds")]
	public bool MapPingSoundsConfig { get; set; } = true;

	public static bool MapPingSounds
	{
		get
		{
			lock (Gate)
			{
				return (_current ??= Load()).MapPingSoundsConfig;
			}
		}
	}

	public static void SetMapPingSounds(bool on) => Update(c => c.MapPingSoundsConfig = on);

	// Team Synergy privacy and panel preferences are local to this machine. They must never be copied into RunSettings.
	[JsonPropertyName("team_synergy_sharing")]
	public string TeamSynergySharingConfig { get; set; } = "off";

	[JsonPropertyName("team_synergy_panel_visible")]
	public bool TeamSynergyPanelVisibleConfig { get; set; } = true;

	[JsonPropertyName("team_synergy_panel_collapsed")]
	public bool TeamSynergyPanelCollapsedConfig { get; set; }

	public static string TeamSynergySharing => Current.TeamSynergySharingConfig;
	public static bool TeamSynergyPanelVisible => Current.TeamSynergyPanelVisibleConfig;
	public static bool TeamSynergyPanelCollapsed => Current.TeamSynergyPanelCollapsedConfig;
	public static void SetTeamSynergySharing(string mode) => Update(c => c.TeamSynergySharingConfig = mode);
	public static void SetTeamSynergyPanelVisible(bool visible) => Update(c => c.TeamSynergyPanelVisibleConfig = visible);
	public static void SetTeamSynergyPanelCollapsed(bool collapsed) => Update(c => c.TeamSynergyPanelCollapsedConfig = collapsed);

	/// <summary>Shows the Regent as "the Regard". Text only and local; never synchronized.</summary>
	[JsonPropertyName("rename_regent")]
	public bool RenameRegentConfig { get; set; } = true;

	public static bool RenameRegent
	{
		get
		{
			lock (Gate)
			{
				return (_current ??= Load()).RenameRegentConfig;
			}
		}
	}

	public static void SetRenameRegent(bool on)
	{
		Update(c => c.RenameRegentConfig = on);
		CharacterRename.ApplyToCurrent();
	}

	/// <summary>Ping speech-bubble lines, picked at random. Local display only; never synchronized.</summary>
	[JsonPropertyName("ping_lines")]
	public List<string>? PingLinesConfig { get; set; } = [.. DefaultPingLines];

	internal static readonly string[] DefaultPingLines =
	[
		"Reid retard",
		"Reid Reid Reid RETARD!!!",
		"Click end turn you illiterate fuck",
		"Jorking it",
	];

	/// <summary>The local ping lines; never empty.</summary>
	public static IReadOnlyList<string> PingLines
	{
		get
		{
			lock (Gate)
			{
				return (_current ??= Load()).PingLinesConfig!;
			}
		}
	}

	private static EndlessConfig Current
	{
		get
		{
			lock (Gate)
			{
				return _current ??= Load();
			}
		}
	}

	/// <summary>The local settings as a gameplay snapshot.</summary>
	public static EndlessSettings LocalSettings
	{
		get
		{
			EndlessConfig c = Current;
			int flags = 0;
			if (c.GrantMimicInfestation) flags |= 1 << (int)EndlessOptionalReward.MimicInfestation;
			if (c.GrantTimeMaze) flags |= 1 << (int)EndlessOptionalReward.TimeMaze;
			if (c.GrantMuzzle) flags |= 1 << (int)EndlessOptionalReward.Muzzle;
			if (c.GrantHorribleTrophy) flags |= 1 << (int)EndlessOptionalReward.HorribleTrophy;
			return new EndlessSettings(c.PlagueSpearPercent, c.PlagueShieldPercent, flags).Normalized();
		}
	}

	public static void SetSpearPercent(int percent) => Update(c => c.PlagueSpearPercent = EndlessSettings.ClampPercent(percent));

	public static void SetShieldPercent(int percent) => Update(c => c.PlagueShieldPercent = EndlessSettings.ClampPercent(percent));

	public static void SetRewardEnabled(EndlessOptionalReward reward, bool enabled) => Update(c =>
	{
		switch (reward)
		{
			case EndlessOptionalReward.MimicInfestation: c.GrantMimicInfestation = enabled; break;
			case EndlessOptionalReward.TimeMaze: c.GrantTimeMaze = enabled; break;
			case EndlessOptionalReward.Muzzle: c.GrantMuzzle = enabled; break;
			case EndlessOptionalReward.HorribleTrophy: c.GrantHorribleTrophy = enabled; break;
		}
	});

	private static void Update(Action<EndlessConfig> change)
	{
		lock (Gate)
		{
			EndlessConfig c = _current ??= Load();
			change(c);
			c.Normalize();
			ScheduleWrite();
		}
	}

	private void Normalize()
	{
		PlagueSpearPercent = EndlessSettings.ClampPercent(PlagueSpearPercent);
		PlagueShieldPercent = EndlessSettings.ClampPercent(PlagueShieldPercent);
		FromRunSettings(ToRunSettings());
		Preset = DifficultyPresets.Detect(ToRunSettings(), PlagueSpearPercent, PlagueShieldPercent).ToString().ToLowerInvariant();
		List<string> lines = PingLinesConfig?.Where(line => !string.IsNullOrWhiteSpace(line)).ToList() ?? [];
		PingLinesConfig = lines.Count > 0 ? lines : [.. DefaultPingLines];
		TeamSynergySharingConfig = TeamSynergyConfig.Key(TeamSynergyConfig.Parse(TeamSynergySharingConfig));
	}

	private static string? GetPath()
	{
		try
		{
			return Path.Combine(ProjectSettings.GlobalizePath("user://"), ModInfo.Id, FileName);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not resolve config path: {ex.Message}");
			return null;
		}
	}

	private static EndlessConfig Load()
	{
		string? path = GetPath();
		if (path == null)
		{
			return new EndlessConfig();
		}

		try
		{
			if (File.Exists(path))
			{
				string json = File.ReadAllText(path);
				EndlessConfig? loaded = JsonSerializer.Deserialize<EndlessConfig>(json, JsonOptions);
				if (loaded != null)
				{
					loaded.Normalize();
					// Configs from older versions lack newer keys; write them back so they can be found and edited.
					if (!json.Contains("\"ping_lines\"", StringComparison.Ordinal) || !json.Contains("\"start_enemy_hp_percent\"", StringComparison.Ordinal) || !json.Contains("\"slot_cost\"", StringComparison.Ordinal)
						|| !json.Contains("\"slots_spins_per_shop\"", StringComparison.Ordinal) || !json.Contains("\"slots_animation\"", StringComparison.Ordinal)
						|| !json.Contains("\"mastery_enabled\"", StringComparison.Ordinal)
						|| !json.Contains("\"slot_weight_grand_prize\"", StringComparison.Ordinal)
						|| !json.Contains("\"elite_hp_percent\"", StringComparison.Ordinal)
						|| !json.Contains("\"map_ping_sounds\"", StringComparison.Ordinal)
						|| !json.Contains("\"rename_regent\"", StringComparison.Ordinal)
						|| !json.Contains("\"casino_enabled\"", StringComparison.Ordinal)
						|| !json.Contains("\"team_synergy_sharing\"", StringComparison.Ordinal)
						|| !json.Contains("\"team_synergy_panel_visible\"", StringComparison.Ordinal)
						|| !json.Contains("\"team_synergy_panel_collapsed\"", StringComparison.Ordinal))
					{
						Write(loaded);
					}

					return loaded;
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Config at {path} is unreadable, using defaults: {ex.Message}");
		}

		EndlessConfig fresh = new();
		Write(fresh);
		return fresh;
	}

	// Never throws: a failing disk must not break the mod or the game.
	private static bool _writePending;

	/// <summary>
	/// Settings changes apply in memory at once; the file is written 0.4 s after the last change, so dragging a slider
	/// doesn't write config.json on every step. Without a scene tree (or if the timer fails) it is written immediately.
	/// </summary>
	private static void ScheduleWrite()
	{
		if (_writePending)
		{
			return;
		}

		try
		{
			if (Engine.GetMainLoop() is SceneTree tree)
			{
				_writePending = true;
				tree.CreateTimer(0.4, processAlways: true).Timeout += FlushWrite;
				return;
			}
		}
		catch (Exception ex)
		{
			_writePending = false;
			Log.Warn($"[{ModInfo.Id}] Could not delay the config write: {ex.Message}");
		}

		Write(_current!);
	}

	private static void FlushWrite()
	{
		lock (Gate)
		{
			_writePending = false;
			if (_current != null)
			{
				Write(_current);
			}
		}
	}

	private static void Write(EndlessConfig config)
	{
		string? path = GetPath();
		if (path == null)
		{
			return;
		}

		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			string temp = path + ".tmp";
			File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonOptions));
			File.Move(temp, path, overwrite: true);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not write config {path}: {ex.Message}");
		}
	}
}
