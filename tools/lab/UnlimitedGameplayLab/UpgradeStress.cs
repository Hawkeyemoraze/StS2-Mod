using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Runs on the real game thread after model registration. Never included in the shipped mod.</summary>
internal static class UpgradeStress
{
	private const int UnlimitedTarget = 300;

	private static readonly HashSet<string> ExcludedCards =
	[
		"DOUBT", "SPOILS_MAP", "STORM_OF_STEEL", "THE_DEVIL"
	];

	private static readonly IReadOnlyDictionary<string, int> ExpectedFiniteCaps = new Dictionary<string, int>
	{
		["AGGRESSION"] = 1,
		["CORRUPTION"] = 3
	};

	private static readonly HashSet<string> LegacyClampCards =
	[
		"DOUBT", "SPOILS_MAP", "STORM_OF_STEEL", "THE_DEVIL", "AGGRESSION", "CORRUPTION"
	];

	private sealed class CheckCounter
	{
		internal int Count { get; private set; }

		internal void Passed() => Count++;
	}

	public static bool RunAll()
	{
		List<string> failures = new();
		List<UpgradeAudit.Entry> audit = new();
		List<CardModel> cards = ModelDb.AllCards.Where(c => c is not DeprecatedCard && !c.IsMock).ToList();
		CheckCounter checks = new();
		DynamicVar clampProbe = new("ClampProbe", 0m);
		clampProbe.UpgradeValueBy(-1m);
		Check(checks, clampProbe.BaseValue == 0m, $"dynamic-value clamp is inactive: {clampProbe.BaseValue}");
		int cardsPassed = 0;
		int upgradeLevelsPassed = 0;
		int persistencePasses = 0;
		int legacyClampPasses = 0;

		foreach (string id in LegacyClampCards)
		{
			if (cards.All(c => c.Id.Entry != id))
			{
				failures.Add($"{id}: required cap/legacy-clamp card is not registered");
				Log.Error($"[UnlimitedGameplayLab] UPGRADE-FAIL {id}: required cap/legacy-clamp card is not registered");
			}
		}

		foreach (CardModel canonical in cards)
		{
			try
			{
				CardModel card = canonical.ToMutable();
				int cap = card.MaxUpgradeLevel;
				Check(checks, cap >= 0, $"invalid negative max upgrade cap {cap}");
				int target = cap == int.MaxValue ? UnlimitedTarget : cap;
				Validate(card, 0, cap, checks);
				CheckSpecialCap(card, cap, checks);
				CheckKnownValues(card, checks);

				UpgradeAudit.Entry auditEntry = UpgradeAudit.Create(card);
				audit.Add(auditEntry);

				if (target == 0)
				{
					VerifyPersistence(card, canonical, 0, cap, checks);
					persistencePasses++;
				}

				for (int level = 1; level <= target; level++)
				{
					Check(checks, card.IsUpgradable, $"card stopped being upgradable before level {level} (cap {cap})");
					CardModel preview = (CardModel)card.MutableClone();
					preview.UpgradeInternal();
					preview.FinalizeUpgradeInternal();
					Validate(preview, level, cap, checks);

					card.UpgradeInternal();
					card.FinalizeUpgradeInternal();
					Validate(card, level, cap, checks);
					Check(checks, Fingerprint(card) == Fingerprint(preview), $"upgrade preview differs from actual upgrade at level {level}");
					CheckKnownValues(card, checks);
					upgradeLevelsPassed++;

					if (level == 1)
					{
						auditEntry.First = UpgradeAudit.Capture(card);
					}
					else if (level == 2)
					{
						auditEntry.Second = UpgradeAudit.Capture(card);
					}

					if (level % 25 == 0 || level == target)
					{
						VerifyPersistence(card, canonical, level, cap, checks);
						persistencePasses++;
					}
				}

				bool shouldRemainUpgradable = cap == int.MaxValue;
				Check(checks, card.IsUpgradable == shouldRemainUpgradable,
					cap == int.MaxValue
						? $"unlimited card stopped being upgradable at test target {target}"
						: $"capped card remained upgradable at cap {cap}");
				if (LegacyClampCards.Contains(card.Id.Entry))
				{
					VerifyLegacyClamp(card, cap, checks);
					legacyClampPasses++;
				}

				cardsPassed++;
			}
			catch (Exception ex)
			{
				failures.Add($"{canonical.Id.Entry}: {ex}");
				Log.Error($"[UnlimitedGameplayLab] UPGRADE-FAIL {canonical.Id.Entry}: {ex}");
			}
		}

		int customRulesPassed = RunCustomRuleChecks(cards, failures, checks);
		UpgradeAudit.Write(audit);
		if (failures.Count > 0)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL upgrade stress: failureGroups={failures.Count} cards={cardsPassed}/{cards.Count} customRules={customRulesPassed}/{CardUpgradeRules.CustomRules.Count} checks={checks.Count}");
			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] UPGRADE-STRESS-PASS cards={cardsPassed}/{cards.Count} upgradeLevels={upgradeLevelsPassed} persistence={persistencePasses} legacyClamp={legacyClampPasses} customRules={customRulesPassed}/{CardUpgradeRules.CustomRules.Count} auditEntries={audit.Count} checks={checks.Count}");
		return true;
	}

	private static int RunCustomRuleChecks(List<CardModel> cards, List<string> failures, CheckCounter checks)
	{
		int passed = 0;
		foreach ((string id, CardUpgradeRules.CustomUpgradeRule rule) in CardUpgradeRules.CustomRules.OrderBy(entry => entry.Key))
		{
			try
			{
				CardModel? canonical = cards.FirstOrDefault(card => card.Id.Entry == id);
				Check(checks, canonical != null, "custom-rule card is not registered");
				CardModel card = canonical!.ToMutable();
				int cap = card.MaxUpgradeLevel;
				int target = Math.Max(3, rule.MinimumLevel);
				Check(checks, cap == int.MaxValue || cap >= target, $"custom-rule cap {cap} is below test target {target}");
				Validate(card, 0, cap, checks);

				for (int level = 1; level <= target; level++)
				{
					Check(checks, card.IsUpgradable, $"custom-rule card stopped before level {level}");
					foreach ((string name, decimal _) in rule.Increments)
					{
						Check(checks, card.DynamicVars.ContainsKey(name), $"custom upgrade references missing variable {name}");
					}

					decimal[] before = rule.Increments.Select(increment => card.DynamicVars[increment.Name].BaseValue).ToArray();
					card.UpgradeInternal();
					card.FinalizeUpgradeInternal();
					Validate(card, level, cap, checks);

					for (int i = 0; i < rule.Increments.Length; i++)
					{
						(string name, decimal amount) = rule.Increments[i];
						decimal delta = card.DynamicVars[name].BaseValue - before[i];
						if (level < rule.MinimumLevel)
						{
							continue; // The first native upgrade may also change a custom-scaled variable.
						}

						// Demon Form natively adds 1 and the custom postfix adds another 1. Every other
						// configured variable is native-stalled (or has no native upgrade) at these levels.
						decimal expected = amount + (id == "DEMON_FORM" && name == "StrengthPower" ? 1m : 0m);
						Check(checks, delta == expected, $"{name} actual upgrade delta at level {level} was {delta}, expected {expected}");
					}
				}

				passed++;
			}
			catch (Exception ex)
			{
				failures.Add($"custom rule {id}: {ex}");
				Log.Error($"[UnlimitedGameplayLab] CUSTOM-UPGRADE-FAIL {id}: {ex}");
			}
		}

		return passed;
	}

	private static void CheckSpecialCap(CardModel card, int cap, CheckCounter checks)
	{
		if (ExcludedCards.Contains(card.Id.Entry))
		{
			Check(checks, cap == 0, $"excluded card has cap {cap}, expected 0");
			Check(checks, !card.IsUpgradable, "excluded cap-0 card starts upgradable");
		}

		if (ExpectedFiniteCaps.TryGetValue(card.Id.Entry, out int expectedCap))
		{
			Check(checks, cap == expectedCap, $"finite card has cap {cap}, expected {expectedCap}");
		}
	}

	private static void CheckKnownValues(CardModel card, CheckCounter checks)
	{
		int level = card.CurrentUpgradeLevel;
		if (level > 2)
		{
			return;
		}

		switch (card.Id.Entry)
		{
			case "DEMON_FORM":
				CheckVar(card, "StrengthPower", 3m + 2m * level, checks);
				break;
			case "SOUL_STORM":
				CheckVar(card, "CalculationBase", 9m + level, checks);
				CheckVar(card, "ExtraDamage", 4m + 2m * level, checks);
				Check(checks, card.DynamicVars.TryGetValue("CalculatedDamage", out DynamicVar? value) && value is CalculatedDamageVar,
					"CalculatedDamage is missing or has the wrong type");
				CalculatedDamageVar calculated = (CalculatedDamageVar)value!;
				Check(checks, calculated.BaseValue == 9m + level,
					$"CalculatedDamage base was {calculated.BaseValue}, expected {9m + level}");
				decimal zeroSoulDamage = calculated.Calculate(null);
				Check(checks, zeroSoulDamage == 9m + level,
					$"CalculatedDamage with zero Souls was {zeroSoulDamage}, expected {9m + level}");
				break;
			case "ARMAMENTS":
				CheckVar(card, "Block", 5m + 2m * level, checks);
				break;
		}
	}

	private static void CheckVar(CardModel card, string name, decimal expected, CheckCounter checks)
	{
		Check(checks, card.DynamicVars.TryGetValue(name, out DynamicVar? value), $"missing dynamic variable {name}");
		Check(checks, value!.BaseValue == expected, $"{name} was {value.BaseValue}, expected {expected} at level {card.CurrentUpgradeLevel}");
	}

	private static void VerifyPersistence(CardModel card, CardModel canonical, int level, int cap, CheckCounter checks)
	{
		SerializableCard saved = card.ToSerializable();
		SerializableCard packetSaved = PacketRoundTrip(saved, checks);
		Check(checks, packetSaved.CurrentUpgradeLevel == level && packetSaved.Id == saved.Id,
			"packet lost card identity or upgrade level");
		string json = JsonSerializer.Serialize(saved, JsonSerializationUtility.GetTypeInfo<SerializableCard>());
		SerializableCard jsonSaved = JsonSerializer.Deserialize(json, JsonSerializationUtility.GetTypeInfo<SerializableCard>())
			?? throw new InvalidOperationException("JSON returned null");
		Check(checks, jsonSaved.CurrentUpgradeLevel == level && jsonSaved.Id == saved.Id,
			"JSON lost card identity or upgrade level");

		CardModel restored = CardModel.FromSerializable(packetSaved);
		Validate(restored, level, cap, checks);
		Check(checks, Fingerprint(card) == Fingerprint(restored), "save/network reconstruction differs");
		CardModel cloned = (CardModel)card.MutableClone();
		Validate(cloned, level, cap, checks);
		Check(checks, Fingerprint(card) == Fingerprint(cloned), "clone differs");

		CardModel downgraded = (CardModel)card.MutableClone();
		downgraded.RemoveAllUpgradesInternal();
		Validate(downgraded, 0, cap, checks);
		CardModel fresh = canonical.ToMutable();
		Validate(fresh, 0, cap, checks);
		Check(checks, Fingerprint(fresh) == Fingerprint(downgraded), "remove-all-upgrades did not restore base state");
	}

	private static void VerifyLegacyClamp(CardModel cardAtCap, int cap, CheckCounter checks)
	{
		SerializableCard legacy = cardAtCap.ToSerializable();
		legacy.CurrentUpgradeLevel = UnlimitedTarget;
		SerializableCard packetSaved = PacketRoundTrip(legacy, checks);
		Check(checks, packetSaved.CurrentUpgradeLevel == UnlimitedTarget, "legacy packet did not preserve level 300 before loading");
		string json = JsonSerializer.Serialize(legacy, JsonSerializationUtility.GetTypeInfo<SerializableCard>());
		SerializableCard jsonSaved = JsonSerializer.Deserialize(json, JsonSerializationUtility.GetTypeInfo<SerializableCard>())
			?? throw new InvalidOperationException("legacy JSON returned null");
		Check(checks, jsonSaved.CurrentUpgradeLevel == UnlimitedTarget, "legacy JSON did not preserve level 300 before loading");

		CardModel packetRestored = CardModel.FromSerializable(packetSaved);
		Validate(packetRestored, cap, cap, checks);
		Check(checks, Fingerprint(packetRestored) == Fingerprint(cardAtCap), "legacy packet reconstruction differs from the safely capped card");
		CardModel jsonRestored = CardModel.FromSerializable(jsonSaved);
		Validate(jsonRestored, cap, cap, checks);
		Check(checks, Fingerprint(jsonRestored) == Fingerprint(cardAtCap), "legacy JSON reconstruction differs from the safely capped card");
	}

	private static SerializableCard PacketRoundTrip(SerializableCard saved, CheckCounter checks)
	{
		PacketWriter writer = new();
		saved.Serialize(writer);
		PacketReader reader = new();
		reader.Reset(writer.Buffer);
		SerializableCard result = new();
		result.Deserialize(reader);
		Check(checks, reader.BitPosition == writer.BitPosition, "packet reader did not consume exactly the written card");
		return result;
	}

	private static void Validate(CardModel card, int expectedLevel, int expectedCap, CheckCounter checks)
	{
		Check(checks, card.CurrentUpgradeLevel == expectedLevel, $"expected level {expectedLevel}, got {card.CurrentUpgradeLevel}");
		Check(checks, card.MaxUpgradeLevel == expectedCap, $"upgrade cap changed from {expectedCap} to {card.MaxUpgradeLevel}");
		int energy = card.EnergyCost.GetWithModifiers(CostModifiers.None);
		Check(checks, card.EnergyCost.Canonical < 0 || energy >= 0, $"negative energy cost {energy}");
		Check(checks, card.CanonicalStarCost < 0 || card.BaseStarCost >= 0, $"negative star cost {card.BaseStarCost}");
		foreach (DynamicVar value in card.DynamicVars.Values)
		{
			// Normality is an unupgradable curse whose native calculation formula intentionally starts at -1.
			bool nativeNegativeSentinel = card is Normality && value.Name == "CalculationExtra";
			Check(checks, (value.BaseValue >= 0m || nativeNegativeSentinel && value.BaseValue == -1m) && value.BaseValue <= 999_999_999m,
				$"{value.Name} has invalid base value {value.BaseValue} at level {expectedLevel}");
			Check(checks, (value.EnchantedValue >= 0m || nativeNegativeSentinel && value.EnchantedValue == -1m) && value.EnchantedValue <= 999_999_999m,
				$"{value.Name} has invalid enchanted value {value.EnchantedValue} (base {value.BaseValue}) at level {expectedLevel}");
		}
	}

	internal static string Fingerprint(CardModel card)
	{
		string vars = string.Join(";", card.DynamicVars.Values.OrderBy(v => v.Name).Select(v => $"{v.Name}={v.BaseValue}/{v.EnchantedValue}"));
		string keywords = string.Join(";", card.Keywords.Select(k => (int)k).OrderBy(k => k));
		return $"L={card.CurrentUpgradeLevel}|E={card.EnergyCost.GetWithModifiers(CostModifiers.None)}|S={card.BaseStarCost}|R={card.BaseReplayCount}|V={vars}|K={keywords}";
	}

	private static void Check(CheckCounter checks, bool condition, string message)
	{
		if (!condition)
		{
			throw new InvalidOperationException(message);
		}

		checks.Passed();
	}
}
