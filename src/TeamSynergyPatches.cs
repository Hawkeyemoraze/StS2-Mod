using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;

namespace UnlimitedGameplay;

internal static class TeamSynergyPatches
{
	internal static bool Install(Harmony harmony)
	{
		try
		{
			harmony.Patch(AccessTools.Method(typeof(NCombatRoom), nameof(NCombatRoom._Ready)),
				postfix: new HarmonyMethod(typeof(TeamSynergyPatches), nameof(ReadyPostfix)));
			harmony.Patch(AccessTools.Method(typeof(NCombatRoom), nameof(NCombatRoom._ExitTree)),
				prefix: new HarmonyMethod(typeof(TeamSynergyPatches), nameof(ExitPrefix)));
			harmony.Patch(AccessTools.Method(typeof(CombatManager), nameof(CombatManager.SetUpCombat)),
				postfix: new HarmonyMethod(typeof(TeamSynergyPatches), nameof(CombatSetUpPostfix)));
			return true;
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Team Synergy lifecycle setup failed: {ex.Message}");
			return false;
		}
	}

	private static void ReadyPostfix(NCombatRoom __instance)
	{
		try
		{
			if (__instance.Mode == CombatRoomMode.ActiveCombat && !__instance.Ui.GetChildren().OfType<NTeamSynergyPanel>().Any())
			{
				__instance.Ui.AddChild(new NTeamSynergyPanel());
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Team Synergy panel could not open: {ex.Message}");
		}
	}

	private static void CombatSetUpPostfix() => TeamSynergySession.CombatSetUp();

	private static void ExitPrefix(NCombatRoom __instance)
	{
		foreach (NTeamSynergyPanel panel in __instance.Ui.GetChildren().OfType<NTeamSynergyPanel>())
		{
			panel.Shutdown();
		}
	}
}
