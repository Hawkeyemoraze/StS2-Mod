using System.Globalization;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Runs canonical-safe Relic Forge checks after model and mod registration. Never included in the shipped mod.</summary>
internal static class RelicForgeStress
{
	private const int MaxTestedCap = 1000;

	private static readonly IReadOnlyDictionary<string, int> RequiredPaths = new Dictionary<string, int>
	{
		["HAPPY_FLOWER"] = 2,
		["POCKETWATCH"] = 3,
		["MUMMIFIED_HAND"] = 1
	};

	private sealed class Counter
	{
		internal int Count { get; private set; }

		internal void Passed() => Count++;
	}

	/// <summary>Audits every registered nonmock/nondeprecated relic. Call on the game thread outside combat.</summary>
	public static bool RunAll()
	{
		Counter checks = new();
		Counter forgeLevels = new();
		List<string> failures = [];
		if (!ModEntry.ForgeReady)
		{
			Log.Error("[UnlimitedGameplayLab] LAB-FAIL RELIC-FORGE ModEntry.ForgeReady is false");
			return false;
		}
		checks.Passed();

		List<RelicModel> relics;
		try
		{
			relics = ModelDb.AllRelics
				.Where(relic => relic is not DeprecatedRelic && !relic.IsMock)
				.OrderBy(relic => relic.Id.Entry, StringComparer.Ordinal)
				.ToList();
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL RELIC-FORGE could not enumerate relics: {ex}");
			return false;
		}

		Dictionary<RelicModel, string> canonicalFingerprints = [];
		HashSet<string> completedPaths = new(StringComparer.Ordinal);
		int supported = 0;
		foreach (RelicModel canonical in relics)
		{
			string id = SafeId(canonical);
			try
			{
				Check(checks, !canonical.IsMutable, "ModelDb returned a mutable relic");
				canonicalFingerprints[canonical] = Fingerprint(canonical);
				int cap = RelicForgeState.GetMaxLevel(canonical);
				Check(checks, cap >= 0 && cap <= MaxTestedCap, $"cap {cap} is negative or too large for a finite stress run");
				Check(checks, cap == RelicForgeRules.GetMaxLevel(canonical), "state/rules cap mismatch on the canonical relic");
				if (RequiredPaths.TryGetValue(id, out int requiredCap))
				{
					Check(checks, cap == requiredCap, $"required path cap was {cap}, expected {requiredCap}");
				}

				if (cap > 0)
				{
					supported++;
				}

				AuditRelic(canonical, cap, checks, forgeLevels);
				if (cap > 0)
				{
					completedPaths.Add(id);
					Log.Info($"[UnlimitedGameplayLab] RELIC-FORGE-PATH {id} reached cap {cap}");
				}

				CheckCanonical(canonical, canonicalFingerprints[canonical], checks);
			}
			catch (Exception ex)
			{
				Fail(failures, id, ex);
			}
		}

		foreach ((string id, int cap) in RequiredPaths)
		{
			try
			{
				Check(checks, completedPaths.Contains(id), $"required path {id} with cap {cap} was absent or did not complete");
			}
			catch (Exception ex)
			{
				Fail(failures, id, ex);
			}
		}

		try
		{
			CheckSavePropertyFiltering(checks);
		}
		catch (Exception ex)
		{
			Fail(failures, "save-property filtering", ex);
		}

		foreach (RelicModel canonical in relics)
		{
			if (!canonicalFingerprints.TryGetValue(canonical, out string? fingerprint))
			{
				continue;
			}

			try
			{
				CheckCanonical(canonical, fingerprint, checks);
			}
			catch (Exception ex)
			{
				Fail(failures, SafeId(canonical) + " final canonical check", ex);
			}
		}

		if (failures.Count > 0)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL relic forge stress: failureGroups={failures.Count} relics={relics.Count} supported={supported} unsupported={relics.Count - supported} forgeLevels={forgeLevels.Count} checks={checks.Count}");
			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] RELIC-FORGE-STRESS-PASS relics={relics.Count} supported={supported} unsupported={relics.Count - supported} forgeLevels={forgeLevels.Count} checks={checks.Count}");
		return true;
	}

	private static void AuditRelic(RelicModel canonical, int cap, Counter checks, Counter forgeLevels)
	{
		string canonicalFingerprint = Fingerprint(canonical);
		Check(checks, RelicForgeState.GetLevel(canonical) == 0, "canonical relic started above level zero");
		Check(checks, !RelicForgeState.CanForge(canonical), "canonical relic was forgeable");
		ExpectForgeRejected(canonical, checks);
		CheckCanonical(canonical, canonicalFingerprint, checks);

		RelicModel first = canonical.ToMutable();
		RelicModel second = canonical.ToMutable();
		CheckState(first, 0, cap, checks);
		CheckState(second, 0, cap, checks);
		Check(checks, Fingerprint(first) == canonicalFingerprint, "fresh mutable relic differs from canonical state");
		Check(checks, Fingerprint(second) == canonicalFingerprint, "second fresh mutable relic differs from canonical state");

		if (cap == 0)
		{
			ExpectForgeRejected(first, checks);
			CheckState(first, 0, cap, checks);
			CheckState(second, 0, cap, checks);
			Check(checks, Fingerprint(first) == canonicalFingerprint, "rejected unsupported Forge changed the relic");
			return;
		}

		CheckKnownPath(first, 0, checks);
		CheckPreview(first, 0, cap, checks);
		for (int level = 1; level <= cap; level++)
		{
			Check(checks, RelicForgeState.CanForge(first), $"relic stopped being forgeable before level {level}");
			RelicForgeState.Forge(first);
			forgeLevels.Passed();
			CheckState(first, level, cap, checks);
			CheckKnownPath(first, level, checks);
			CheckPreview(first, level, cap, checks);

			RelicModel direct = canonical.ToMutable();
			RelicForgeState.Restore(direct, level);
			CheckState(direct, level, cap, checks);
			Check(checks, Fingerprint(direct) == Fingerprint(first), $"direct Restore differs from incremental Forge at level {level}");

			if (level == 1)
			{
				CheckState(second, 0, cap, checks);
				Check(checks, Fingerprint(second) == canonicalFingerprint, "forging one instance changed another instance");
				CheckCanonical(canonical, canonicalFingerprint, checks);
			}

			if (level == cap)
			{
				break; // Also avoids integer overflow if a future cap is int.MaxValue.
			}
		}

		string cappedFingerprint = Fingerprint(first);
		ExpectForgeRejected(first, checks);
		CheckState(first, cap, cap, checks);
		Check(checks, Fingerprint(first) == cappedFingerprint, "over-cap Forge attempt changed the capped relic");
		CheckState(second, 0, cap, checks);

		RelicModel clone = (RelicModel)first.MutableClone();
		CheckState(clone, cap, cap, checks);
		Check(checks, Fingerprint(clone) == cappedFingerprint, "mutable clone lost Forge state or variables");
		RelicForgeState.Restore(clone, 0);
		CheckState(clone, 0, cap, checks);
		CheckState(first, cap, cap, checks);
		Check(checks, Fingerprint(first) == cappedFingerprint, "resetting a clone changed its source");
		Check(checks, Fingerprint(clone) == canonicalFingerprint, "level-zero clone did not return to canonical variables");
		RelicForgeState.Copy(first, clone);
		CheckState(clone, cap, cap, checks);
		Check(checks, Fingerprint(clone) == cappedFingerprint, "direct Copy did not reproduce Forge state");

		RelicModel clamped = canonical.ToMutable();
		RelicForgeState.Restore(clamped, cap + 25);
		CheckState(clamped, cap, cap, checks);
		Check(checks, Fingerprint(clamped) == cappedFingerprint, "over-cap Restore did not reproduce the exact capped state");
		RelicForgeState.Restore(clamped, -25);
		CheckState(clamped, 0, cap, checks);
		Check(checks, Fingerprint(clamped) == canonicalFingerprint, "negative Restore did not reproduce the exact base state");

		VerifyPersistence(first, cap, cap, checks);
		VerifyPersistence(second, 0, cap, checks);
		VerifyOverCapPersistence(first, cap, checks);
		CheckState(second, 0, cap, checks);
		CheckCanonical(canonical, canonicalFingerprint, checks);
	}

	private static void VerifyPersistence(RelicModel source, int level, int cap, Counter checks)
	{
		if (source is HappyFlower flower)
		{
			flower.TurnsSeen = 1; // A native saved int must survive Forge packet filtering too.
		}

		SerializableRelic saved = source.ToSerializable();
		CheckSave(saved, level, checks);
		RelicForgeState.WriteSave(source, saved);
		CheckSave(saved, level, checks); // Rewriting must not duplicate the Forge property.

		SerializableRelic jsonSaved = JsonRoundTrip(saved, checks);
		CheckSave(jsonSaved, level, checks);
		RelicModel jsonRestored = RelicModel.FromSerializable(jsonSaved);
		VerifyRestored(source, jsonRestored, level, cap, checks);

		SerializableRelic packetSaved = PacketRoundTrip(saved, checks);
		CheckSave(packetSaved, level, checks);
		RelicModel packetRestored = RelicModel.FromSerializable(packetSaved);
		VerifyRestored(source, packetRestored, level, cap, checks);
	}

	private static void VerifyOverCapPersistence(RelicModel capped, int cap, Counter checks)
	{
		const int ExtraLevels = 25;
		SerializableRelic saved = capped.ToSerializable();
		SetSaveLevel(saved, cap + ExtraLevels);
		CheckSave(saved, cap + ExtraLevels, checks);

		SerializableRelic jsonSaved = JsonRoundTrip(saved, checks);
		CheckSave(jsonSaved, cap + ExtraLevels, checks);
		RelicModel jsonRestored = RelicModel.FromSerializable(jsonSaved);
		VerifyRestored(capped, jsonRestored, cap, cap, checks);

		SerializableRelic packetSaved = PacketRoundTrip(saved, checks);
		CheckSave(packetSaved, cap + ExtraLevels, checks);
		RelicModel packetRestored = RelicModel.FromSerializable(packetSaved);
		VerifyRestored(capped, packetRestored, cap, cap, checks);
	}

	private static void VerifyRestored(RelicModel expected, RelicModel restored, int level, int cap, Counter checks)
	{
		Check(checks, restored.IsMutable, "restored relic was canonical");
		Check(checks, restored.Id == expected.Id, "restored relic identity differs");
		CheckState(restored, level, cap, checks);
		CheckKnownPath(restored, level, checks);
		Check(checks, Fingerprint(restored) == Fingerprint(expected), "restored relic differs from its source");
		Check(checks, restored.FloorAddedToDeck == expected.FloorAddedToDeck, "restored relic lost FloorAddedToDeck");
		if (expected is HappyFlower expectedFlower && restored is HappyFlower restoredFlower)
		{
			Check(checks, restoredFlower.TurnsSeen == expectedFlower.TurnsSeen, "native saved int was lost during Forge round trip");
		}
	}

	private static SerializableRelic JsonRoundTrip(SerializableRelic saved, Counter checks)
	{
		string json = JsonSerializer.Serialize(saved, JsonSerializationUtility.GetTypeInfo<SerializableRelic>());
		SerializableRelic result = JsonSerializer.Deserialize(json, JsonSerializationUtility.GetTypeInfo<SerializableRelic>())
			?? throw new InvalidOperationException("JSON returned null SerializableRelic");
		Check(checks, result.Id == saved.Id, "JSON lost relic identity");
		Check(checks, result.FloorAddedToDeck == saved.FloorAddedToDeck, "JSON lost FloorAddedToDeck");
		Check(checks, RelicForgeState.ReadSave(result) == RelicForgeState.ReadSave(saved), "JSON changed the raw Forge level");
		return result;
	}

	private static SerializableRelic PacketRoundTrip(SerializableRelic saved, Counter checks)
	{
		PacketWriter writer = new();
		saved.Serialize(writer);
		PacketReader reader = new();
		reader.Reset(writer.Buffer);
		SerializableRelic result = new();
		result.Deserialize(reader);
		Check(checks, reader.BitPosition == writer.BitPosition, "packet reader did not consume exactly the written relic");
		Check(checks, result.Id == saved.Id, "packet lost relic identity");
		Check(checks, result.FloorAddedToDeck == saved.FloorAddedToDeck, "packet lost FloorAddedToDeck");
		Check(checks, RelicForgeState.ReadSave(result) == RelicForgeState.ReadSave(saved), "packet changed the raw Forge level");
		return result;
	}

	private static void CheckSavePropertyFiltering(Counter checks)
	{
		Check(checks, RelicForgeState.WithoutForgeProperty(null) == null, "null saved properties did not remain null");
		SavedProperties props = new()
		{
			ints =
			[
				new SavedProperties.SavedProperty<int>("NativeInt", 11),
				new SavedProperties.SavedProperty<int>(RelicForgeState.SaveKey, 2),
				new SavedProperties.SavedProperty<int>(RelicForgeState.SaveKey, 4)
			],
			bools = [new SavedProperties.SavedProperty<bool>("NativeBool", true)],
			strings = [new SavedProperties.SavedProperty<string>("NativeString", "preserved")],
			intArrays = [new SavedProperties.SavedProperty<int[]>("NativeArray", [3, 5, 8])]
		};
		Check(checks, RelicForgeState.ReadSave(new SerializableRelic { Props = props }) == 4, "ReadSave did not use the last Forge property");

		SavedProperties filtered = RelicForgeState.WithoutForgeProperty(props)
			?? throw new InvalidOperationException("non-null saved properties became null");
		Check(checks, props.ints?.Count == 3, "filtering mutated the original saved properties");
		Check(checks, filtered.ints?.Count == 1 && filtered.ints[0].name == "NativeInt" && filtered.ints[0].value == 11,
			"filtering did not preserve exactly the non-Forge ints");
		Check(checks, filtered.bools?.Single().name == "NativeBool" && filtered.bools.Single().value, "filtering lost bools");
		Check(checks, filtered.strings?.Single().value == "preserved", "filtering lost strings");
		Check(checks, filtered.intArrays?.Single().value.SequenceEqual([3, 5, 8]) == true, "filtering lost int arrays");
		Check(checks, filtered.ints?.Any(property => property.name == RelicForgeState.SaveKey) != true, "Forge property survived filtering");
	}

	private static void CheckKnownPath(RelicModel relic, int level, Counter checks)
	{
		if (RelicForgeRules.GetExpectedVars(relic, level) is { } expectedVars)
		{
			Check(checks, relic.DynamicVars.Count == expectedVars.Count,
				$"dynamic variable count was {relic.DynamicVars.Count}, expected {expectedVars.Count} at level {level}");
			foreach ((string name, decimal value) in expectedVars)
			{
				CheckVar(relic, name, value, checks);
			}
		}

		switch (relic.Id.Entry)
		{
			case "MUMMIFIED_HAND":
				Check(checks, relic.DynamicVars.Count == 0, "MUMMIFIED_HAND unexpectedly gained dynamic variables");
				string? mummifiedHandText = level == 0 ? RelicForgeRules.DescribeNext(relic) : RelicForgeRules.DescribeCurrent(relic);
				Check(checks, mummifiedHandText?.Contains("two different", StringComparison.OrdinalIgnoreCase) == true,
					"MUMMIFIED_HAND custom two-card path is not described");
				if (!CombatManager.Instance.IsInProgress)
				{
					Check(checks, !RelicForgeRules.MummifiedHandAfterCardPlayed((MummifiedHand)relic, null!),
						"MUMMIFIED_HAND custom trigger should be a non-combat no-op");
				}
				break;
			case "PAPER_KRANE":
				Check(checks, RelicForgeRules.PaperKraneMultiplier((PaperKrane)relic, 0.75m, 0.60m) == (level > 0 ? 0.50m : 0.60m),
					"PAPER_KRANE custom Weak multiplier differs from its Forge level");
				Check(checks, RelicForgeRules.PaperKraneMultiplier((PaperKrane)relic, 0.75m, 0.75m) == 0.75m,
					"PAPER_KRANE changed an unmodified amount");
				break;
			case "PAPER_PHROG":
				Check(checks, RelicForgeRules.PaperPhrogMultiplier((PaperPhrog)relic, 1.50m, 1.75m) == (level > 0 ? 2.00m : 1.75m),
					"PAPER_PHROG custom Vulnerable multiplier differs from its Forge level");
				Check(checks, RelicForgeRules.PaperPhrogMultiplier((PaperPhrog)relic, 1.50m, 1.50m) == 1.50m,
					"PAPER_PHROG changed an unmodified amount");
				break;
			case "VITRUVIAN_MINION":
				Check(checks, RelicForgeRules.VitruvianMinionMultiplier((VitruvianMinion)relic, 2m) == (level > 0 ? 3m : 2m),
					"VITRUVIAN_MINION did not change double to triple at Forge level 1");
				Check(checks, RelicForgeRules.VitruvianMinionMultiplier((VitruvianMinion)relic, 1.5m) == 1.5m,
					"VITRUVIAN_MINION changed a non-double multiplier");
				break;
			case "THROWING_AXE":
				Check(checks, RelicForgeRules.ThrowingAxePlayCount((ThrowingAxe)relic, 1, 2) == (level > 0 ? 3 : 2),
					"THROWING_AXE custom extra-play count differs from its Forge level");
				Check(checks, RelicForgeRules.ThrowingAxePlayCount((ThrowingAxe)relic, 1, 1) == 1,
					"THROWING_AXE added a replay when no replay was pending");
				break;
			case "PERMAFROST":
				if (!CombatManager.Instance.IsInProgress)
				{
					RelicForgeRules.PermafrostAfterCardPlayed((Permafrost)relic, null!).GetAwaiter().GetResult();
					checks.Passed();
				}
				break;
			case "REGALITE":
				RelicForgeRules.RegaliteAfterCardGenerated((Regalite)relic, null).GetAwaiter().GetResult();
				checks.Passed();
				break;
		}
	}

	private static void CheckPreview(RelicModel relic, int level, int cap, Counter checks)
	{
		string next = RelicForgeRules.DescribeNext(relic);
		Check(checks, !string.IsNullOrWhiteSpace(next), "empty Forge preview");
		Check(checks, !next.Contains("cannot be forged", StringComparison.OrdinalIgnoreCase), "supported relic has an unsupported preview");
		if (level == cap)
		{
			Check(checks, next.Contains("Maximum", StringComparison.OrdinalIgnoreCase), "capped relic does not preview its maximum");
		}

		string description = relic.DynamicDescription.GetFormattedText();
		Check(checks, description.Contains(next, StringComparison.Ordinal), "dynamic description omitted DescribeNext text");
		if (RelicForgeRules.DescribeCurrent(relic) is { } current)
		{
			Check(checks, description.Contains(current, StringComparison.Ordinal), "dynamic description omitted custom DescribeCurrent text");
		}
		if (level > 0)
		{
			Check(checks, relic.Title.GetFormattedText().Contains($"+{level}", StringComparison.Ordinal), "forged title omitted its level");
		}
	}

	private static void CheckVar(RelicModel relic, string name, decimal expected, Counter checks)
	{
		Check(checks, relic.DynamicVars.TryGetValue(name, out DynamicVar? variable), $"missing dynamic variable {name}");
		Check(checks, variable!.BaseValue == expected, $"{name} was {variable.BaseValue}, expected {expected} at Forge level {RelicForgeState.GetLevel(relic)}");
		Check(checks, variable.EnchantedValue == expected && variable.PreviewValue == expected,
			$"{name} base/enchanted/preview values diverged at Forge level {RelicForgeState.GetLevel(relic)}");
	}

	private static void CheckState(RelicModel relic, int expectedLevel, int expectedCap, Counter checks)
	{
		Check(checks, relic.IsMutable, "state check expected a mutable relic");
		Check(checks, RelicForgeState.GetLevel(relic) == expectedLevel, $"expected level {expectedLevel}, got {RelicForgeState.GetLevel(relic)}");
		Check(checks, RelicForgeState.GetMaxLevel(relic) == expectedCap, $"cap changed from {expectedCap} to {RelicForgeState.GetMaxLevel(relic)}");
		Check(checks, RelicForgeRules.GetMaxLevel(relic) == expectedCap, "state/rules cap mismatch on a mutable relic");
		Check(checks, RelicForgeState.CanForge(relic) == (expectedLevel < expectedCap), "CanForge disagrees with level and cap");
	}

	private static void CheckCanonical(RelicModel canonical, string expectedFingerprint, Counter checks)
	{
		Check(checks, !canonical.IsMutable, "canonical relic became mutable");
		Check(checks, RelicForgeState.GetLevel(canonical) == 0, "canonical relic Forge level changed");
		Check(checks, Fingerprint(canonical) == expectedFingerprint, "canonical relic variables or Forge level changed");
	}

	private static void ExpectForgeRejected(RelicModel relic, Counter checks)
	{
		bool rejected = false;
		try
		{
			RelicForgeState.Forge(relic);
		}
		catch (InvalidOperationException)
		{
			rejected = true;
		}
		Check(checks, rejected, "Forge did not reject an ineligible relic");
	}

	private static string Fingerprint(RelicModel relic)
	{
		string vars = string.Join(";", relic.DynamicVars.Values.OrderBy(variable => variable.Name, StringComparer.Ordinal)
			.Select(variable => FormattableString.Invariant($"{variable.Name}={variable.BaseValue}/{variable.EnchantedValue}/{variable.PreviewValue}")));
		return string.Create(CultureInfo.InvariantCulture, $"L={RelicForgeState.GetLevel(relic)}|V={vars}");
	}

	private static int[] ForgeValues(SerializableRelic save) =>
		save.Props?.ints?.Where(property => property.name == RelicForgeState.SaveKey).Select(property => property.value).ToArray() ?? [];

	private static void CheckSave(SerializableRelic save, int expectedLevel, Counter checks)
	{
		int[] levels = ForgeValues(save);
		if (expectedLevel == 0)
		{
			Check(checks, levels.Length == 0, "level-zero save contained a Forge property");
		}
		else
		{
			Check(checks, levels.Length == 1 && levels[0] == expectedLevel, $"save Forge values [{string.Join(",", levels)}], expected one {expectedLevel}");
		}
		Check(checks, RelicForgeState.ReadSave(save) == expectedLevel, $"ReadSave did not return {expectedLevel}");
	}

	private static void SetSaveLevel(SerializableRelic save, int level)
	{
		save.Props ??= new SavedProperties();
		save.Props.ints ??= [];
		save.Props.ints.RemoveAll(property => property.name == RelicForgeState.SaveKey);
		save.Props.ints.Add(new SavedProperties.SavedProperty<int>(RelicForgeState.SaveKey, level));
	}

	private static string SafeId(RelicModel relic)
	{
		try
		{
			return relic.Id.Entry;
		}
		catch
		{
			return relic.GetType().Name;
		}
	}

	private static void Fail(List<string> failures, string id, Exception ex)
	{
		failures.Add($"{id}: {ex.Message}");
		Log.Error($"[UnlimitedGameplayLab] LAB-FAIL RELIC-FORGE {id}: {ex}");
	}

	private static void Check(Counter checks, bool condition, string message)
	{
		if (!condition)
		{
			throw new InvalidOperationException(message);
		}
		checks.Passed();
	}
}
