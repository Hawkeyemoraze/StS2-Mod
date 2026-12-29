using MegaCrit.Sts2.Core.Runs;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.HoverTips;

namespace UnlimitedGameplay;

/// <summary>
/// Applies per-card upgrade caps and tailored repeat scaling without replacing native upgrade logic.
/// All peers must run these patches: SerializableCard deliberately uses a wider network field.
/// </summary>
internal static class UnlimitedUpgradePatches
{
	private const decimal MaxDynamicValue = 999_999_999m;

	public static void InstallAll()
	{
		Harmony harmony = new(ModInfo.HarmonyId + ".Upgrades");
		try
		{
			int capPatches = PatchAllUpgradeCaps(harmony);
			Patch(harmony, AccessTools.Method(typeof(CardModel), nameof(CardModel.FromSerializable)), nameof(ClampLoadedUpgradeLevel));
			Patch(harmony, AccessTools.Method(typeof(DynamicVar), nameof(DynamicVar.UpgradeValueBy)), nameof(ClampDynamicUpgrade));
			Patch(harmony, AccessTools.Method(typeof(DynamicVar), nameof(DynamicVar.UpgradeValueBy)), nameof(ClampDynamicUpgradeResult), postfix: true);
			Patch(harmony, AccessTools.Method(typeof(CardEnergyCost), nameof(CardEnergyCost.UpgradeBy)), nameof(ClampEnergyUpgrade));
			Patch(harmony, AccessTools.Method(typeof(CardModel), "UpgradeStarCostBy"), nameof(ClampStarUpgrade));
			Patch(harmony, AccessTools.Method(typeof(DingyDagger), "OnUpgrade", Type.EmptyTypes), nameof(SafeDingyDaggerUpgrade));
			Patch(harmony, AccessTools.Method(typeof(SerializableCard), nameof(SerializableCard.Serialize)), nameof(SerializeCard));
			Patch(harmony, AccessTools.Method(typeof(SerializableCard), nameof(SerializableCard.Deserialize)), nameof(DeserializeCard));
			MethodInfo loadRun = AccessTools.Method(typeof(RunState), nameof(RunState.FromSerializable))
				?? throw new MissingMethodException("RunState.FromSerializable");
			harmony.Patch(loadRun, prefix: new HarmonyMethod(AccessTools.Method(typeof(UnlimitedUpgradePatches), nameof(BeginLoadingRun))),
				finalizer: new HarmonyMethod(AccessTools.Method(typeof(UnlimitedUpgradePatches), nameof(EndLoadingRun))));
			Patch(harmony, AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.HoverTips)), nameof(AddMasteryTip), postfix: true);
			Patch(harmony, AccessTools.Method(typeof(CardModel), "GetDescriptionForPile", [typeof(PileType), AccessTools.Inner(typeof(CardModel), "DescriptionPreviewType"), typeof(Creature)]),
				nameof(AddMasteryPreviewLine), postfix: true);
			// Install value clamps before patching native upgrade methods, or the JIT can inline an unpatched
			// UpgradeValueBy into small methods such as Friendship and The Hanged Man.
			int customPatches = PatchAllCustomUpgrades(harmony);
			Log.Info($"[{ModInfo.Id}] Card upgrades installed ({capPatches} cap getters, {customPatches} upgrade methods, {CardUpgradeRules.CustomRules.Count} custom rules).");
		}
		catch
		{
			harmony.UnpatchAll(ModInfo.HarmonyId + ".Upgrades");
			throw;
		}
	}

	private static int PatchAllUpgradeCaps(Harmony harmony)
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		List<MethodInfo> getters = new();
		foreach (Type type in typeof(CardModel).Assembly.GetTypes())
		{
			if (type != typeof(CardModel) && !typeof(CardModel).IsAssignableFrom(type))
			{
				continue;
			}

			MethodInfo? getter = type.GetProperty(nameof(CardModel.MaxUpgradeLevel), flags)?.GetGetMethod(true);
			if (getter != null && !getter.IsAbstract)
			{
				getters.Add(getter);
			}
		}

		foreach (MethodInfo getter in getters.Distinct())
		{
			Patch(harmony, getter, nameof(UnlimitedMaxUpgradeLevel), postfix: true);
		}

		return getters.Distinct().Count();
	}

	private static int PatchAllCustomUpgrades(Harmony harmony)
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		List<MethodInfo> methods = new();
		foreach (Type type in typeof(CardModel).Assembly.GetTypes())
		{
			if (type != typeof(CardModel) && !typeof(CardModel).IsAssignableFrom(type))
			{
				continue;
			}

			MethodInfo? method = type.GetMethod("OnUpgrade", flags);
			if (method != null && !method.IsAbstract)
			{
				methods.Add(method);
			}
		}

		foreach (MethodInfo method in methods.Distinct())
		{
			Patch(harmony, method, nameof(CustomUpgrade), postfix: true);
		}

		return methods.Distinct().Count();
	}

	private static void Patch(Harmony harmony, MethodInfo? original, string patchName, bool postfix = false)
	{
		if (original == null)
		{
			throw new MissingMethodException($"Upgrade patch target for {patchName} was not found.");
		}

		MethodInfo patch = AccessTools.Method(typeof(UnlimitedUpgradePatches), patchName)
			?? throw new MissingMethodException(typeof(UnlimitedUpgradePatches).FullName, patchName);
		HarmonyMethod method = new(patch);
		harmony.Patch(original, prefix: postfix ? null : method, postfix: postfix ? method : null);
	}

	private static void UnlimitedMaxUpgradeLevel(CardModel __instance, ref int __result) =>
		__result = CardUpgradeRules.GetMaxLevel(__instance, __result, SettingsFor(__instance));

	private static void CustomUpgrade(CardModel __instance)
	{
		RunSettings settings = SettingsFor(__instance);
		if (settings.UnlimitedUpgrades)
		{
			CardUpgradeRules.ApplyCustomUpgrade(__instance);
			MasteryRules.Apply(__instance, settings);
		}
	}

	/// <summary>The run a card belongs to decides its caps; library and canonical cards use the current run (or defaults).</summary>
	internal static RunSettings SettingsFor(CardModel card)
	{
		if (RunSettings.LabOverride is { } forced)
		{
			return forced;
		}

		IRunState? state = card.IsMutable ? card.Owner?.RunState : null;
		return state != null ? RunSettings.For(state) : RunSettings.Loading ?? RunSettings.Current;
	}

	/// <summary>
	/// A loaded run rebuilds its players' decks before its modifiers, so while it loads, cards read the settings
	/// snapshot straight from the save. Otherwise a reloaded deck would get the defaults' caps and Mastery.
	/// </summary>
	private static void BeginLoadingRun(SerializableRun save)
	{
		RunSettings.Loading = null;
		try
		{
			foreach (SerializableModifier saved in save.Modifiers ?? new())
			{
				if (ModifierModel.FromSerializable(saved) is EndlessRunModifier modifier)
				{
					RunSettings.Loading = modifier.RunSettings;
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not read the run settings from the save: {ex.Message}");
		}
	}

	private static Exception? EndLoadingRun(Exception? __exception)
	{
		RunSettings.Loading = null;
		return __exception;
	}

	private static void AddMasteryTip(CardModel __instance, ref IEnumerable<IHoverTip> __result)
	{
		try
		{
			if (MasteryRules.HoverTip(__instance) is { } tip)
			{
				__result = __result.Append(tip).ToList();
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Mastery tip failed for {__instance.Id}: {ex.Message}");
		}
	}

	private static void AddMasteryPreviewLine(CardModel __instance, ref string __result)
	{
		try
		{
			if (MasteryRules.PreviewLine(__instance) is { } line)
			{
				__result = string.IsNullOrEmpty(__result) ? line : __result + "\n" + line;
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Mastery text failed for {__instance.Id}: {ex.Message}");
		}
	}

	// v1.0.2 allowed every card to reach any level. Clamp legacy saves to the new per-card caps.
	private static void ClampLoadedUpgradeLevel(SerializableCard save)
	{
		CardModel card = SaveUtil.CardOrDeprecated(save.Id!);
		save.CurrentUpgradeLevel = Math.Clamp(save.CurrentUpgradeLevel, 0, card.MaxUpgradeLevel);
	}

	// A reduction must never turn HP loss into healing or a negative power into its opposite.
	// Bounding the addend also prevents decimal overflow before the game's own value cap is applied.
	private static void ClampDynamicUpgrade(DynamicVar __instance, ref decimal addend)
	{
		decimal current = __instance.BaseValue;
		addend = Math.Clamp(addend, -current, MaxDynamicValue - current);
	}

	private static void ClampDynamicUpgradeResult(DynamicVar __instance) =>
		__instance.BaseValue = Math.Clamp(__instance.BaseValue, 0m, MaxDynamicValue);

	private static void ClampEnergyUpgrade(CardEnergyCost __instance, ref int addend)
	{
		long current = __instance.GetWithModifiers(CostModifiers.None);
		long desired = Math.Clamp(current + addend, 0L, int.MaxValue);
		addend = (int)Math.Clamp(desired - current, int.MinValue, int.MaxValue);
	}

	private static void ClampStarUpgrade(CardModel __instance, ref int addend)
	{
		long current = __instance.BaseStarCost;
		long desired = Math.Clamp(current + addend, 0L, int.MaxValue);
		addend = (int)Math.Clamp(desired - current, int.MinValue, int.MaxValue);
	}

	// Its native formula uses 3 + CurrentUpgradeLevel as an int; decimal arithmetic avoids overflow at extreme levels.
	private static bool SafeDingyDaggerUpgrade(DingyDagger __instance)
	{
		__instance.DynamicVars.Damage.UpgradeValueBy(3m + __instance.CurrentUpgradeLevel);
		return false;
	}

	// Vanilla writes only 8 bits. JSON saves already use an int, so widening both packet sides preserves high levels.
	private static bool SerializeCard(SerializableCard __instance, PacketWriter writer)
	{
		writer.WriteModelEntry(__instance.Id!);
		writer.WriteInt(__instance.CurrentUpgradeLevel, 32);
		writer.WriteBool(__instance.Enchantment != null);
		if (__instance.Enchantment != null)
		{
			writer.Write(__instance.Enchantment);
		}

		writer.WriteBool(__instance.Props != null);
		if (__instance.Props != null)
		{
			writer.Write(__instance.Props);
		}

		writer.WriteBool(__instance.FloorAddedToDeck.HasValue);
		if (__instance.FloorAddedToDeck.HasValue)
		{
			writer.WriteInt(__instance.FloorAddedToDeck.Value, 8);
		}

		return false;
	}

	private static bool DeserializeCard(SerializableCard __instance, PacketReader reader)
	{
		__instance.Id = reader.ReadModelIdAssumingType<CardModel>();
		__instance.CurrentUpgradeLevel = reader.ReadInt(32);
		if (reader.ReadBool())
		{
			__instance.Enchantment = reader.Read<SerializableEnchantment>();
		}

		if (reader.ReadBool())
		{
			__instance.Props = reader.Read<SavedProperties>();
		}

		if (reader.ReadBool())
		{
			__instance.FloorAddedToDeck = reader.ReadInt(8);
		}

		return false;
	}
}
