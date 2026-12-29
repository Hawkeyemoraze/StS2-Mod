using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Optional real-window captures. These are visual checks, not substitutes for the network assertions.</summary>
internal static class TeamSynergyUiCapture
{
	private static readonly bool On = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UI_SIZE"));
	private static readonly string? Directory = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UI");

	internal static void Install(Harmony harmony)
	{
		if (On)
		{
			harmony.Patch(AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen._Ready)),
				postfix: new HarmonyMethod(typeof(TeamSynergyUiCapture), nameof(CharacterSelectReady)));
		}
	}

	internal static async Task CaptureCombat(TeamSynergySnapshot remote)
	{
		if (!On || Directory == null || Engine.GetMainLoop() is not SceneTree tree)
		{
			return;
		}

		try
		{
			await LabDriver.EnsureWindowSizeForLab();
			await Frames.Wait(10);
			NTeamSynergyPanel panel = Descendants<NTeamSynergyPanel>(tree.Root).FirstOrDefault()
				?? throw new InvalidOperationException("the real combat did not construct a Team Synergy panel");
			PanelContainer root = Descendants<PanelContainer>(panel).FirstOrDefault(p => p.Name == "TeamSynergyPanel")
				?? throw new InvalidOperationException("the Team Synergy panel container is missing");
			Button collapse = Descendants<Button>(panel).FirstOrDefault(b => b.Text is "–" or "+")
				?? throw new InvalidOperationException("the collapse button is missing");
			if (TeamSynergyConfig.PanelCollapsed)
			{
				collapse.EmitSignal(BaseButton.SignalName.Pressed);
				await Frames.Wait(5);
			}

			List<Label> rows = Descendants<Label>(panel).Where(l => l.IsVisibleInTree() && l.TooltipText.Contains("Upgrade level:", StringComparison.Ordinal)).ToList();
			ScrollContainer scroll = Descendants<ScrollContainer>(panel).FirstOrDefault()
				?? throw new InvalidOperationException("the card-list scroll container is missing");
			Rect2 screen = panel.GetViewport().GetVisibleRect();
			bool inside = screen.Encloses(root.GetGlobalRect());
			bool tooltipMatches = remote.Entries.Any(entry => rows.Any(row => row.TooltipText.Contains(entry.Title, StringComparison.Ordinal)
				&& row.TooltipText.Contains($"+{entry.UpgradeLevel}", StringComparison.Ordinal)
				&& row.TooltipText.Contains(entry.Description, StringComparison.Ordinal)));
			Check(rows.Count > 0 && tooltipMatches, "visible rows/tooltips do not match the received network DTO");
			Check(inside, "the expanded panel leaves the game viewport");
			LabDriver.CaptureScreenForLab(Directory, $"synergy-combat-{MpDriver.Role}-expanded");
			MpDriver.Info($"SYNERGY-UI-COMBAT expanded=True inside={inside} rows={rows.Count} tooltipDto=True scroll={scroll.HorizontalScrollMode == ScrollContainer.ScrollMode.Disabled}");

			collapse.EmitSignal(BaseButton.SignalName.Pressed);
			await Frames.Wait(5);
			Check(TeamSynergyConfig.PanelCollapsed, "the collapse button did not update the local preference");
			float collapsedHeight = root.GetGlobalRect().Size.Y;
			Check(collapsedHeight <= 100f, $"the collapsed panel is still {collapsedHeight}px tall");
			LabDriver.CaptureScreenForLab(Directory, $"synergy-combat-{MpDriver.Role}-collapsed");
			MpDriver.Info($"SYNERGY-UI-COMBAT collapsed=True height={collapsedHeight}");

			collapse.EmitSignal(BaseButton.SignalName.Pressed);
			await Frames.Wait(5);
			Check(!TeamSynergyConfig.PanelCollapsed, "the panel did not expand again");
		}
		catch (Exception ex)
		{
			MpDriver.Info($"SYNERGY-UI-COMBAT passed=False reason={ex.Message}");
			throw;
		}
	}

	private static void CharacterSelectReady(NCharacterSelectScreen __instance)
	{
		if (Directory != null)
		{
			TaskHelper.RunSafely(CaptureConfig(__instance));
		}
	}

	private static async Task CaptureConfig(NCharacterSelectScreen screen)
	{
		if (Directory is not { } dir)
		{
			return;
		}

		try
		{
			await LabDriver.EnsureWindowSizeForLab();
			await Frames.Wait(8);
			Check(GodotObject.IsInstanceValid(screen) && screen.IsInsideTree(), "character select closed before its config capture");
			PanelContainer panel = Descendants<PanelContainer>(screen).FirstOrDefault(p => p.Name == "EndlessModeConfigPanel")
				?? throw new InvalidOperationException("the Endless Mode Config panel is missing");
			Button multiplayer = Descendants<Button>(panel).FirstOrDefault(b => b.Text == "Multiplayer")
				?? throw new InvalidOperationException("the Multiplayer tab is missing");
			multiplayer.EmitSignal(BaseButton.SignalName.Pressed);
			await Frames.Wait(5);
			OptionButton sharing = Descendants<OptionButton>(panel).FirstOrDefault()
				?? throw new InvalidOperationException("the sharing selector is missing");
			List<CheckBox> localToggles = Descendants<CheckBox>(panel).Where(b => b.IsVisibleInTree()
				&& b.Text is "Show Team Synergy panel in combat" or "Start Team Synergy panel collapsed").ToList();
			Check(!sharing.Disabled && sharing.ItemCount == 3 && localToggles.Count == 2 && localToggles.All(b => !b.Disabled),
				"local Multiplayer controls are unavailable or disabled");
			Check(Descendants<Label>(panel).Any(l => l.IsVisibleInTree() && l.Text == "Team Synergy card sharing"),
				"the Multiplayer tab did not become visible");
			LabDriver.CaptureScreenForLab(dir, $"synergy-config-{MpDriver.Role}");
			MpDriver.Info("SYNERGY-UI-CONFIG multiplayerTab=True modes=3 localControlsEnabled=True");
		}
		catch (Exception ex)
		{
			MpDriver.Info($"SYNERGY-UI-CONFIG passed=False reason={ex.Message}");
		}
	}

	private static void Check(bool condition, string message)
	{
		if (!condition)
		{
			throw new InvalidOperationException(message);
		}
	}

	private static IEnumerable<T> Descendants<T>(Node root) where T : Node
	{
		foreach (Node child in root.GetChildren())
		{
			if (child is T match)
			{
				yield return match;
			}

			foreach (T descendant in Descendants<T>(child))
			{
				yield return descendant;
			}
		}
	}
}
