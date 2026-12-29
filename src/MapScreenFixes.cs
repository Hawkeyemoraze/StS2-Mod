using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace UnlimitedGameplay;

/// <summary>
/// NMapScreen keeps its second-boss node (Ascension 10's last act) after the act that used it. The vanilla game never
/// draws another map after a second boss, but an endless loop does: the first map of the loop queues the old node for
/// deletion, and the next SetMap calls GetPath on the deleted node, throws, and leaves the act transition on a black
/// screen. So forget the node whenever the new map has no second boss.
/// </summary>
internal static class MapScreenFixes
{
	private static FieldInfo? _secondBossField;

	/// <summary>Patches NMapScreen.SetMap (prefix).</summary>
	internal static bool Install(Harmony harmony)
	{
		try
		{
			_secondBossField = AccessTools.Field(typeof(NMapScreen), "_secondBossPointNode")
				?? throw new MissingFieldException("NMapScreen._secondBossPointNode");
			MethodInfo setMap = AccessTools.Method(typeof(NMapScreen), nameof(NMapScreen.SetMap))
				?? throw new MissingMethodException("NMapScreen.SetMap");
			harmony.Patch(setMap, prefix: new HarmonyMethod(typeof(MapScreenFixes), nameof(ForgetOldSecondBoss)));
			return true;
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Second-boss map fix unavailable: {ex.Message}");
			return false;
		}
	}

	/// <summary>Harmony prefix on NMapScreen.SetMap.</summary>
	internal static void ForgetOldSecondBoss(NMapScreen __instance, ActMap map)
	{
		if (map.SecondBossMapPoint != null || _secondBossField?.GetValue(__instance) is not Node old)
		{
			return;
		}

		_secondBossField.SetValue(__instance, null);
		if (GodotObject.IsInstanceValid(old) && !old.IsQueuedForDeletion())
		{
			old.QueueFree();
		}
	}
}
