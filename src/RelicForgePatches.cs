using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace UnlimitedGameplay;

internal static class RelicForgePatches
{
	internal static void InstallAll()
	{
		Harmony harmony = new(ModInfo.HarmonyId + ".RelicForge");
		try
		{
			Postfix(harmony, AccessTools.Method(typeof(RestSiteOption), nameof(RestSiteOption.Generate)), nameof(AddForgeOption));
			Postfix(harmony, AccessTools.PropertyGetter(typeof(RestSiteOption), nameof(RestSiteOption.Icon)), nameof(ForgeIcon));
			Postfix(harmony, AccessTools.PropertyGetter(typeof(RelicModel), nameof(RelicModel.Title)), nameof(ForgeTitle));
			Postfix(harmony, AccessTools.PropertyGetter(typeof(RelicModel), nameof(RelicModel.DynamicDescription)), nameof(ForgeDescription));
			Postfix(harmony, AccessTools.Method(typeof(RelicModel), nameof(RelicModel.ToSerializable)), nameof(WriteForgeSave));
			Postfix(harmony, AccessTools.Method(typeof(RelicModel), nameof(RelicModel.FromSerializable)), nameof(ReadForgeSave));
			Postfix(harmony, AccessTools.Method(typeof(AbstractModel), nameof(AbstractModel.MutableClone)), nameof(CopyForgeClone));
			Prefix(harmony, AccessTools.Method(typeof(SerializableRelic), nameof(SerializableRelic.Serialize)), nameof(SerializeRelic));
			Prefix(harmony, AccessTools.Method(typeof(SerializableRelic), nameof(SerializableRelic.Deserialize)), nameof(DeserializeRelic));
			Prefix(harmony, AccessTools.Method(typeof(MummifiedHand), nameof(MummifiedHand.AfterCardPlayed)), nameof(MummifiedHandUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(GoldPlatedCables), nameof(GoldPlatedCables.ModifyOrbPassiveTriggerCounts)), nameof(GoldPlatedCablesUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(EmotionChip), nameof(EmotionChip.AfterPlayerTurnStart)), nameof(EmotionChipUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(Permafrost), nameof(Permafrost.AfterCardPlayed)), nameof(PermafrostUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(Regalite), nameof(Regalite.AfterCardGeneratedForCombat)), nameof(RegaliteUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(RazorTooth), nameof(RazorTooth.AfterCardPlayed)), nameof(RazorToothUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(Thumbscrew), nameof(Thumbscrew.ModifyAttackHitCount)), nameof(ThumbscrewUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(ThrowingAxe), nameof(ThrowingAxe.ModifyCardPlayCount)), nameof(ThrowingAxeUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(PaperKrane), nameof(PaperKrane.ModifyWeakMultiplier)), nameof(PaperKraneUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(PaperPhrog), nameof(PaperPhrog.ModifyVulnerableMultiplier)), nameof(PaperPhrogUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(VitruvianMinion), nameof(VitruvianMinion.ModifyDamageMultiplicative)), nameof(VitruvianMinionDamageUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(VitruvianMinion), nameof(VitruvianMinion.ModifyBlockMultiplicative)), nameof(VitruvianMinionBlockUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(TheAbacus), nameof(TheAbacus.AfterShuffle)), nameof(AbacusUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(RippleBasin), nameof(RippleBasin.BeforeSideTurnEnd)), nameof(RippleBasinUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(RippleBasin), nameof(RippleBasin.BeforeSideTurnStart)), nameof(RippleBasinEnergyUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(RippleBasin), nameof(RippleBasin.AfterCombatEnd)), nameof(RippleBasinReset));
			Postfix(harmony, AccessTools.Method(typeof(BagOfMarbles), nameof(BagOfMarbles.BeforeSideTurnStart)), nameof(BagOfMarblesUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(RedMask), nameof(RedMask.BeforeSideTurnStart)), nameof(RedMaskUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(PhilosophersStone), nameof(PhilosophersStone.AfterCreatureAddedToCombat)), nameof(PhilosophersStoneUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(PhilosophersStone), nameof(PhilosophersStone.AfterRoomEntered)), nameof(PhilosophersStoneRoomUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(SturdyClamp), nameof(SturdyClamp.AfterPreventingBlockClear)), nameof(SturdyClampUpgrade));
			Prefix(harmony, AccessTools.Method(typeof(BurningSticks), nameof(BurningSticks.AfterCardExhausted)), nameof(BurningSticksUpgrade));
			Postfix(harmony, AccessTools.Method(typeof(BurningSticks), nameof(BurningSticks.AfterRoomEntered)), nameof(BurningSticksReset));
			Postfix(harmony, AccessTools.Method(typeof(BurningSticks), nameof(BurningSticks.AfterCombatEnd)), nameof(BurningSticksReset));
			Log.Info($"[{ModInfo.Id}] Relic Forge installed.");
		}
		catch
		{
			harmony.UnpatchAll(ModInfo.HarmonyId + ".RelicForge");
			throw;
		}
	}

	private static void Prefix(Harmony harmony, MethodInfo? original, string patchName) => Patch(harmony, original, patchName, true);

	private static void Postfix(Harmony harmony, MethodInfo? original, string patchName) => Patch(harmony, original, patchName, false);

	private static void Patch(Harmony harmony, MethodInfo? original, string patchName, bool prefix)
	{
		if (original == null)
		{
			throw new MissingMethodException($"Relic Forge patch target for {patchName} was not found.");
		}

		MethodInfo patch = AccessTools.Method(typeof(RelicForgePatches), patchName)
			?? throw new MissingMethodException(typeof(RelicForgePatches).FullName, patchName);
		HarmonyMethod method = new(patch);
		harmony.Patch(original, prefix: prefix ? method : null, postfix: prefix ? null : method);
	}

	private static void AddForgeOption(Player player, List<RestSiteOption> __result)
	{
		if (ModEntry.ForgeReady && RunSettings.For(player.RunState).ForgeEnabled)
		{
			__result.Add(new ForgeRestSiteOption(player));
		}
	}

	private static void ForgeIcon(RestSiteOption __instance, ref Texture2D __result)
	{
		if (__instance is ForgeRestSiteOption)
		{
			__result = RestSiteUi.Icon(RestSiteUi.ForgeIcon) ?? PreloadManager.Cache.GetTexture2D(ForgeRestSiteOption.SmithIconPath);
		}
	}

	private static void ForgeTitle(RelicModel __instance, ref LocString __result)
	{
		int level = RelicForgeState.GetLevel(__instance);
		if (!__instance.IsMutable || level <= 0 || RelicForgeState.GetMaxLevel(__instance) <= 0)
		{
			return;
		}

		LocString original = __result;
		__result = new LocString("events", "ENDLESS_MODE.forge.relicTitle");
		__result.Add("Title", original);
		__result.Add("Level", level);
	}

	private static void ForgeDescription(RelicModel __instance, ref LocString __result)
	{
		if (!__instance.IsMutable || RelicForgeState.GetMaxLevel(__instance) <= 0)
		{
			return;
		}

		string description = RelicForgeRules.DescribeCurrent(__instance) ?? __result.GetFormattedText();
		string forgeText = RelicForgeRules.DescribeNext(__instance);
		__result = new LocString("events", "ENDLESS_MODE.forge.relicDescription");
		__result.Add("Description", description);
		__result.Add("ForgeText", forgeText);
		__result.Add("Level", RelicForgeState.GetLevel(__instance));
	}

	private static void WriteForgeSave(RelicModel __instance, SerializableRelic __result) => RelicForgeState.WriteSave(__instance, __result);

	private static void ReadForgeSave(SerializableRelic save, RelicModel __result) => RelicForgeState.Restore(__result, RelicForgeState.ReadSave(save));

	private static void CopyForgeClone(AbstractModel __instance, AbstractModel __result)
	{
		if (__instance is RelicModel source && __result is RelicModel clone)
		{
			RelicForgeState.Copy(source, clone);
		}
	}

	private static bool SerializeRelic(SerializableRelic __instance, PacketWriter writer)
	{
		writer.WriteModelEntry(__instance.Id!);
		SavedProperties? props = RelicForgeState.WithoutForgeProperty(__instance.Props);
		writer.WriteBool(props != null);
		if (props != null)
		{
			writer.Write(props);
		}

		writer.WriteBool(__instance.FloorAddedToDeck.HasValue);
		if (__instance.FloorAddedToDeck.HasValue)
		{
			writer.WriteInt(__instance.FloorAddedToDeck.Value, 8);
		}

		writer.WriteInt(RelicForgeState.ReadSave(__instance), 32);
		return false;
	}

	private static bool DeserializeRelic(SerializableRelic __instance, PacketReader reader)
	{
		__instance.Id = reader.ReadModelIdAssumingType<RelicModel>();
		if (reader.ReadBool())
		{
			__instance.Props = reader.Read<SavedProperties>();
		}

		if (reader.ReadBool())
		{
			__instance.FloorAddedToDeck = reader.ReadInt(8);
		}

		int level = reader.ReadInt(32);
		if (level > 0)
		{
			__instance.Props ??= new SavedProperties();
			__instance.Props.ints ??= new List<SavedProperties.SavedProperty<int>>();
			__instance.Props.ints.Add(new SavedProperties.SavedProperty<int>(RelicForgeState.SaveKey, level));
		}

		return false;
	}

	private static bool MummifiedHandUpgrade(MummifiedHand __instance, CardPlay cardPlay, ref Task __result)
	{
		RelicForgeRules.MummifiedHandAfterCardPlayed(__instance, cardPlay);
		__result = Task.CompletedTask;
		return false;
	}

	private static void GoldPlatedCablesUpgrade(GoldPlatedCables __instance, OrbModel orb, int triggerCount, ref int __result) =>
		__result = RelicForgeRules.GoldPlatedCablesTriggerCount(__instance, orb, __result);

	private static bool EmotionChipUpgrade(EmotionChip __instance, PlayerChoiceContext choiceContext, Player player, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0)
		{
			return true;
		}

		__result = RelicForgeRules.EmotionChipAfterPlayerTurnStart(__instance, choiceContext, player);
		return false;
	}

	private static bool PermafrostUpgrade(Permafrost __instance, CardPlay cardPlay, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0)
		{
			return true;
		}

		__result = RelicForgeRules.PermafrostAfterCardPlayed(__instance, cardPlay);
		return false;
	}

	private static bool RegaliteUpgrade(Regalite __instance, Player? creator, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0)
		{
			return true;
		}

		__result = RelicForgeRules.RegaliteAfterCardGenerated(__instance, creator);
		return false;
	}

	private static void RazorToothUpgrade(RazorTooth __instance, CardPlay cardPlay) => RelicForgeRules.RazorToothAfterCardPlayed(__instance, cardPlay);

	private static void ThumbscrewUpgrade(Thumbscrew __instance, AttackCommand attack, int hitCount, ref int __result) =>
		__result = RelicForgeRules.ThumbscrewHitCount(__instance, attack, hitCount, __result);

	private static void ThrowingAxeUpgrade(ThrowingAxe __instance, int playCount, ref int __result) =>
		__result = RelicForgeRules.ThrowingAxePlayCount(__instance, playCount, __result);

	private static void PaperKraneUpgrade(PaperKrane __instance, decimal amount, ref decimal __result) =>
		__result = RelicForgeRules.PaperKraneMultiplier(__instance, amount, __result);

	private static void PaperPhrogUpgrade(PaperPhrog __instance, decimal amount, ref decimal __result) =>
		__result = RelicForgeRules.PaperPhrogMultiplier(__instance, amount, __result);

	private static void VitruvianMinionDamageUpgrade(VitruvianMinion __instance, ref decimal __result) =>
		__result = RelicForgeRules.VitruvianMinionMultiplier(__instance, __result);

	private static void VitruvianMinionBlockUpgrade(VitruvianMinion __instance, ref decimal __result) =>
		__result = RelicForgeRules.VitruvianMinionMultiplier(__instance, __result);

	private static void AbacusUpgrade(TheAbacus __instance, PlayerChoiceContext choiceContext, Player shuffler, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) > 0)
		{
			__result = RelicForgeRules.AbacusAfterShuffle(__result, __instance, choiceContext, shuffler);
		}
	}

	private static void RippleBasinUpgrade(RippleBasin __instance, PlayerChoiceContext choiceContext, IEnumerable<Creature> participants, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) > 0)
		{
			__result = RelicForgeRules.RippleBasinAfterTurnEnd(__result, __instance, choiceContext, participants);
		}
	}

	private static void RippleBasinEnergyUpgrade(RippleBasin __instance, IReadOnlyList<Creature> participants, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) > 0)
		{
			__result = RelicForgeRules.RippleBasinAfterTurnStart(__result, __instance, participants);
		}
	}

	private static void RippleBasinReset(RippleBasin __instance) => RelicForgeRules.ResetRippleBasin(__instance);

	private static void BagOfMarblesUpgrade(BagOfMarbles __instance, PlayerChoiceContext choiceContext, ICombatState combatState, IReadOnlyList<Creature> participants, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) > 0)
		{
			__result = RelicForgeRules.BagOfMarblesAfterTurnStart(__result, __instance, choiceContext, combatState, participants);
		}
	}

	private static void RedMaskUpgrade(RedMask __instance, PlayerChoiceContext choiceContext, ICombatState combatState, IReadOnlyList<Creature> participants, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) > 0)
		{
			__result = RelicForgeRules.RedMaskAfterTurnStart(__result, __instance, choiceContext, combatState, participants);
		}
	}

	private static bool PhilosophersStoneUpgrade(PhilosophersStone __instance, Creature creature, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0 || creature.Side == __instance.Owner.Creature.Side)
		{
			return true;
		}

		__result = Task.CompletedTask;
		return false;
	}

	private static bool PhilosophersStoneRoomUpgrade(PhilosophersStone __instance, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0)
		{
			return true;
		}

		__result = Task.CompletedTask;
		return false;
	}

	private static bool SturdyClampUpgrade(SturdyClamp __instance, AbstractModel preventer, Creature creature, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0)
		{
			return true;
		}

		__result = RelicForgeRules.SturdyClampAfterPreventingBlockClear(__instance, preventer, creature);
		return false;
	}

	private static bool BurningSticksUpgrade(BurningSticks __instance, CardModel card, ref Task __result)
	{
		if (RelicForgeState.GetLevel(__instance) <= 0)
		{
			return true;
		}

		__result = RelicForgeRules.BurningSticksAfterCardExhausted(__instance, card);
		return false;
	}

	private static void BurningSticksReset(BurningSticks __instance) => RelicForgeRules.ResetBurningSticks(__instance);
}
