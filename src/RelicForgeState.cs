using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace UnlimitedGameplay;

/// <summary>Per-instance relic state. Canonical compendium models always remain at level zero.</summary>
internal static class RelicForgeState
{
	internal const string SaveKey = "UnlimitedGameplayForgeLevel";

	private sealed class State
	{
		internal int Level;
	}

	private static readonly ConditionalWeakTable<RelicModel, State> States = new();

	internal static int GetLevel(RelicModel relic) => States.TryGetValue(relic, out State? state) ? state.Level : 0;

	internal static int GetMaxLevel(RelicModel relic) => RelicForgeRules.GetMaxLevel(relic);

	internal static bool CanForge(RelicModel relic) => relic.IsMutable && GetLevel(relic) < GetMaxLevel(relic);

	internal static void Forge(RelicModel relic)
	{
		if (!CanForge(relic))
		{
			throw new InvalidOperationException($"{relic.Id.Entry} cannot be forged further.");
		}

		State state = States.GetOrCreateValue(relic);
		state.Level++;
		RelicForgeRules.ApplyLevel(relic, state.Level);
	}

	internal static void Restore(RelicModel relic, int level)
	{
		int cap = GetMaxLevel(relic);
		State state = States.GetOrCreateValue(relic);
		state.Level = Math.Clamp(level, 0, cap);
		RelicForgeRules.ApplyLevel(relic, state.Level);
	}

	internal static void Copy(RelicModel source, RelicModel clone) => Restore(clone, GetLevel(source));

	internal static void WriteSave(RelicModel relic, SerializableRelic save)
	{
		int level = GetLevel(relic);
		if (level <= 0)
		{
			return;
		}

		save.Props ??= new SavedProperties();
		save.Props.ints ??= new List<SavedProperties.SavedProperty<int>>();
		save.Props.ints.RemoveAll(property => property.name == SaveKey);
		save.Props.ints.Add(new SavedProperties.SavedProperty<int>(SaveKey, level));
	}

	internal static int ReadSave(SerializableRelic save) =>
		save.Props?.ints?.LastOrDefault(property => property.name == SaveKey).value ?? 0;

	internal static SavedProperties? WithoutForgeProperty(SavedProperties? props)
	{
		if (props == null)
		{
			return null;
		}

		return new SavedProperties
		{
			ints = props.ints?.Where(property => property.name != SaveKey).ToList(),
			bools = props.bools,
			strings = props.strings,
			intArrays = props.intArrays,
			modelIds = props.modelIds,
			cards = props.cards,
			cardArrays = props.cardArrays
		};
	}
}
