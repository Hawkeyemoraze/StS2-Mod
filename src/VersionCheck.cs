using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace UnlimitedGameplay;

/// <summary>
/// Warns on the main menu when the running game build is not the one this mod was built and tested against.
/// Beta patches often change the game's internals, so a mismatch is the most likely cause of crashes or desyncs.
/// </summary>
internal static class VersionCheck
{
	/// <summary>The game build this release targets (release_info.json "version").</summary>
	internal const string TargetVersion = "v0.115.0";

	private static bool _shown;

	internal static string? RunningVersion
	{
		get
		{
			try
			{
				return ReleaseInfoManager.Instance.ReleaseInfo?.Version;
			}
			catch (Exception ex)
			{
				Log.Warn($"[{ModInfo.Id}] Could not read the game version: {ex.Message}");
				return null;
			}
		}
	}

	internal static bool IsMismatch(string? running) =>
		!string.IsNullOrWhiteSpace(running)
		&& !string.Equals(Normalize(running!), Normalize(TargetVersion), StringComparison.OrdinalIgnoreCase);

	private static string Normalize(string version) => version.Trim().TrimStart('v', 'V');

	/// <summary>Logged once at load so a mismatch is also visible in godot.log.</summary>
	internal static void LogStatus()
	{
		string? running = RunningVersion;
		if (running == null)
		{
			Log.Info($"[{ModInfo.Id}] Game version unknown (no release_info.json); expected {TargetVersion}.");
		}
		else if (IsMismatch(running))
		{
			Log.Warn($"[{ModInfo.Id}] Game version {running} does not match the mod's target {TargetVersion}.");
		}
	}

	/// <summary>Harmony postfix on NGame.CheckShowModdedSaveFilePopup, which runs once the main menu is up.</summary>
	internal static void ShowWarningIfNeeded()
	{
		try
		{
			if (_shown)
			{
				return;
			}

			string? running = RunningVersion;
			if (!IsMismatch(running))
			{
				return;
			}

			_shown = true;
			string body =
				$"Unlimited Gameplay {typeof(ModEntry).Assembly.GetName().Version?.ToString(3)} was built for Slay the Spire 2 [gold]{TargetVersion}[/gold], " +
				$"but you are running [gold]{running}[/gold].\n\n" +
				"Some features may not work, and runs or multiplayer games may crash or desync. " +
				"Check for an updated mod build, or switch Steam to the matching beta branch.\n\n" +
				"In multiplayer, every player needs the same game version and the same mod version.";
			NErrorPopup? popup = NErrorPopup.Create("Unlimited Gameplay: game version mismatch", body, showReportBugButton: false);
			if (popup != null && NModalContainer.Instance is { } modals)
			{
				modals.Add(popup);
			}
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not show the version warning: {ex}");
		}
	}
}
