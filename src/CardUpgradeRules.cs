using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace UnlimitedGameplay;

/// <summary>
/// Per-card repeat-upgrade design. Native upgrades run first; these additions only improve values used by the card.
/// A finite cap is retained where further levels would have no useful effect or would break a card's mechanics.
/// </summary>
internal static class CardUpgradeRules
{
	internal sealed record CustomUpgradeRule(int MinimumLevel, params (string Name, decimal Amount)[] Increments);

	internal static readonly IReadOnlyDictionary<string, CustomUpgradeRule> CustomRules =
		new Dictionary<string, CustomUpgradeRule>
		{
			// Native scaling is preserved. Demon Form's native +1 plus this +1 gives +2 Strength per level.
			["DEMON_FORM"] = new(1, ("StrengthPower", 1m)),
			["SOUL_STORM"] = new(1, ("CalculationBase", 1m)),
			["ARMAMENTS"] = new(1, ("Block", 2m)),
			["HIDDEN_DAGGERS"] = new(1, ("Shivs", 1m)),
			["KNIFE_TRAP"] = new(1, ("CalculationExtra", 1m)),
			["CHARGE"] = new(1, ("Cards", 1m)),
			["SPINNER"] = new(1, ("SpinnerPower", 1m)),

			// These cards keep their first native upgrade, then gain a useful repeat effect from level 2.
			["BODY_SLAM"] = new(2, ("CalculationBase", 1m)),
			["DEMONIC_SHIELD"] = new(2, ("CalculationBase", 2m)),
			["AFTERIMAGE"] = new(2, ("AfterimagePower", 1m)),
			["MIRAGE"] = new(2, ("CalculationBase", 2m)),
			["SPEEDSTER"] = new(2, ("SpeedsterPower", 1m)),
			["ARSENAL"] = new(2, ("ArsenalPower", 1m)),
			["BIG_BANG"] = new(2, ("Forge", 1m)),
			["KNOW_THY_PLACE"] = new(2, ("WeakPower", 1m), ("VulnerablePower", 1m)),
			["MONOLOGUE"] = new(2, ("Power", 1m)),
			["ROYAL_GAMBLE"] = new(2, ("Stars", 1m)),
			["VOID_FORM"] = new(2, ("VoidFormPower", 1m)),
			["CALL_OF_THE_VOID"] = new(2, ("Cards", 1m)),
			["DREDGE"] = new(2, ("Cards", 1m)),
			["PAGESTORM"] = new(2, ("Cards", 1m)),
			["SACRIFICE"] = new(2, ("CalculationBase", 5m)),
			["TIMES_UP"] = new(2, ("CalculationBase", 1m)),
			["WISP"] = new(2, ("Energy", 1m)),
			["HOTFIX"] = new(2, ("FocusPower", 1m)),
			["MACHINE_LEARNING"] = new(2, ("Cards", 1m)),
			["QUADCAST"] = new(2, ("Repeat", 1m)),
			["VOLTAIC"] = new(2, ("CalculationBase", 1m)),
			["QUIVER"] = new(2, ("Repeat", 1m)),
			["YAH"] = new(2, ("Energy", 1m)),
			["AUTOMATION"] = new(2, ("Energy", 1m)),
			["ENTROPY"] = new(2, ("Cards", 1m)),
			["GOLD_AXE"] = new(2, ("CalculationBase", 1m)),
			["MIMIC"] = new(2, ("CalculationBase", 2m)),
			["MIND_BLAST"] = new(2, ("CalculationBase", 1m)),
			["THINKING_AHEAD"] = new(2, ("Cards", 1m)),
			["APPARITION"] = new(2, ("IntangiblePower", 1m)),
			["STAMPEDE"] = new(2, ("Power", 1m)),
			["BLADE_SYMPHONY"] = new(2, ("Cards", 1m)),
			["MURDER"] = new(2, ("CalculationBase", 1m)),
			["MONARCHS_GAZE"] = new(2, ("StrengthLoss", 1m)),
			["ORBIT"] = new(2, ("Energy", 1m)),
			["SEVEN_STARS"] = new(2, ("Damage", 1m)),
			["SPECTRUM_SHIFT"] = new(2, ("Cards", 1m)),
			["SWORD_SAGE"] = new(2, ("SwordSagePower", 1m)),
			["BANSHEES_CRY"] = new(2, ("Damage", 3m)),
			["DEMESNE"] = new(2, ("Energy", 1m), ("Cards", 1m)),
			["SENTRY_MODE"] = new(2, ("SentryModePower", 1m)),
			["FERAL"] = new(2, ("FeralPower", 1m)),
			["ECSTASY"] = new(2, ("Cards", 1m)),
			["MOTIF"] = new(2, ("MotifPower", 1m)),
			["SOVEREIGN_BLADE"] = new(2, ("Damage", 1m)),
			["MAD_SCIENCE"] = new(2,
				("Damage", 2m), ("Block", 2m),
				("SappingWeak", 1m), ("SappingVulnerable", 1m),
				("ChokingDamage", 1m), ("EnergizedEnergy", 1m),
				("WisdomCards", 1m), ("ExpertiseStrength", 1m),
				("ExpertiseDexterity", 1m), ("CuriousReduction", 1m))
		};

	private static readonly IReadOnlyDictionary<string, int> FiniteCaps = new Dictionary<string, int>
	{
		["AGGRESSION"] = 1,
		["BARRICADE"] = 3,
		["CORRUPTION"] = 3,
		["DARK_EMBRACE"] = 2,
		["HAVOC"] = 1,
		["HELLRAISER"] = 2,
		["INFERNAL_BLADE"] = 1,
		["JUGGLING"] = 1,
		["UNMOVABLE"] = 2,
		["BULLET_TIME"] = 3,
		["CALCULATED_GAMBLE"] = 1,
		["FLANKING"] = 2,
		["INFINITE_BLADES"] = 1,
		["MASTER_PLANNER"] = 2,
		["NIGHTMARE"] = 3,
		["SHADOW_STEP"] = 1,
		["SHADOWMELD"] = 1,
		["TOOLS_OF_THE_TRADE"] = 1,
		["TRACKING"] = 2,
		["WELL_LAID_PLANS"] = 2,
		["HAMMER_TIME"] = 2,
		["THE_SEALED_THRONE"] = 1,
		["TUTOR"] = 1,
		["TYRANNY"] = 1,
		["EIDOLON"] = 2,
		["FORBIDDEN_GRIMOIRE"] = 2,
		["REAPER_FORM"] = 1,
		["SEANCE"] = 1,
		["SOULBOUND"] = 1,
		["TRANSFIGURE"] = 1,
		["UNDERWORLD"] = 1,
		["CHILL"] = 1,
		["CREATIVE_AI"] = 3,
		["DOUBLE_ENERGY"] = 1,
		["DUALCAST"] = 1,
		["ECHO_FORM"] = 1,
		["FUSION"] = 1,
		["IGNITION"] = 1,
		["RAINBOW"] = 1,
		["SIGNAL_BOOST"] = 1,
		["SUBROUTINE"] = 1,
		["TRASH_TO_TREASURE"] = 1,
		["WHITE_NOISE"] = 1,
		["ZAP"] = 1,
		["BLOT_OUT_THE_SKY"] = 1,
		["HONING"] = 3,
		["LOCKED_IN"] = 1,
		["LOST_LUTE"] = 3,
		["MYTHIC_FORM"] = 1,
		["RECALL"] = 1,
		["STEADY_CADENCE"] = 1,
		["ALCHEMIZE"] = 1,
		["ANOINTED"] = 1,
		["BEACON_OF_HOPE"] = 1,
		["CALAMITY"] = 3,
		["DISCOVERY"] = 1,
		["MAYHEM"] = 2,
		["NOSTALGIA"] = 1,
		["PROLONG"] = 1,
		["SCRAWL"] = 1,
		["SECRET_TECHNIQUE"] = 1,
		["SECRET_WEAPON"] = 1,
		["STRATAGEM"] = 1,
		["ABUNDANCE"] = 1,
		["APOTHEOSIS"] = 2,
		["DISTRACTION"] = 1,
		["ENTRENCH"] = 2,
		["HELLO_WORLD"] = 1,
		["WISH"] = 1
	};

	private static readonly HashSet<string> NoValueCards =
	[
		"CASCADE", "PRIMAL_FORCE", "STOKE", "MALAISE", "STORM_OF_STEEL",
		"BEGONE", "GUARDS", "LARGESSE", "QUASAR", "DARKNESS", "MULTI_CAST",
		"TEMPEST", "FLORESCENCE", "SPLASH", "THE_DEVIL", "THE_LOVERS",
		"THE_MOON", "WASTE_AWAY"
	];

	/// <summary>Applies the run's settings: vanilla caps when unlimited upgrades are off, and an optional overall cap.</summary>
	internal static int GetMaxLevel(CardModel card, int nativeMax, RunSettings settings)
	{
		if (!settings.UnlimitedUpgrades)
		{
			return nativeMax;
		}

		int max = GetMaxLevel(card, nativeMax);
		return settings.MaxUpgradeLevel > 0 ? Math.Min(max, settings.MaxUpgradeLevel) : max;
	}

	internal static int GetMaxLevel(CardModel card, int nativeMax)
	{
		string id = card.Id.Entry;
		if (card.Type is CardType.Curse or CardType.Status or CardType.Quest || NoValueCards.Contains(id))
		{
			return 0;
		}

		if (id == "TANK")
		{
			return 51;
		}

		if (CustomRules.ContainsKey(id))
		{
			return int.MaxValue;
		}

		if (FiniteCaps.TryGetValue(id, out int cap))
		{
			return cap;
		}

		// Cards without a native upgrade are excluded unless explicitly given a useful rule above.
		return NoOwnUpgrade.GetOrAdd(card.GetType(), static type => type.GetMethod("OnUpgrade", System.Reflection.BindingFlags.Instance |
			System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.DeclaringType == typeof(CardModel))
			? 0
			: int.MaxValue;
	}

	/// <summary>Whether a card class lacks its own OnUpgrade; fixed per class, so the reflection runs once per class.</summary>
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> NoOwnUpgrade = new();

	internal static void ApplyCustomUpgrade(CardModel card)
	{
		if (!CustomRules.TryGetValue(card.Id.Entry, out CustomUpgradeRule? rule) || card.CurrentUpgradeLevel < rule.MinimumLevel)
		{
			return;
		}

		foreach ((string name, decimal amount) in rule.Increments)
		{
			if (!card.DynamicVars.TryGetValue(name, out DynamicVar? value))
			{
				throw new InvalidOperationException($"{card.Id.Entry} custom upgrade references missing variable {name}.");
			}

			value.UpgradeValueBy(amount);
		}
	}
}
