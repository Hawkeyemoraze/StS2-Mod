using System.Diagnostics;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using HttpClient = System.Net.Http.HttpClient;

namespace UnlimitedGameplay.Updating;

/// <summary>Connects <see cref="ModUpdater"/> to the game: checks at launch, installs on quit. Never throws into the game.</summary>
internal static class AutoUpdate
{
	private const string LatestReleaseUrl = "https://api.github.com/repos/Hawkeyemoraze/StS2-Mod/releases/latest";

	/// <summary>Set by the lab scripts so a test run never replaces the build under test.</summary>
	private const string DisableVariable = "UNLIMITED_GAMEPLAY_NO_UPDATE";

	private static ModUpdater? _updater;
	private static int _applied;
	private static bool _menuReady;
	private static Version? _ready;

	internal static void Start()
	{
		try
		{
			if (!EndlessConfig.AutoUpdate || !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(DisableVariable)))
			{
				Log.Info($"[{ModInfo.Id}] Auto-update is off.");
				return;
			}

			Assembly mod = typeof(ModEntry).Assembly;
			// Steam manages Workshop copies itself.
			if (string.IsNullOrEmpty(mod.Location) || mod.Location.Replace('\\', '/').Contains("/workshop/content/", StringComparison.OrdinalIgnoreCase))
			{
				Log.Warn($"[{ModInfo.Id}] Auto-update is off: not running from the game's mods folder ('{mod.Location}').");
				return;
			}

			string staging = Path.Combine(ProjectSettings.GlobalizePath("user://"), ModInfo.Id, "update");
			_ = Version.TryParse(VersionCheck.RunningVersion?.Trim().TrimStart('v', 'V').Split('-')[0], out Version? game);
			_updater = new ModUpdater(LatestReleaseUrl, Path.GetDirectoryName(mod.Location)!, staging,
				Path.GetFileName(mod.Location), mod.GetName().Version!, game, new HttpClient());
			_updater.CleanUp();

			// Whichever comes first; Godot does not guarantee that .NET's ProcessExit is raised.
			AppDomain.CurrentDomain.ProcessExit += (_, _) => ApplyOnExit();
			if (Engine.GetMainLoop() is SceneTree tree)
			{
				tree.Root.TreeExiting += ApplyOnExit;
			}

			_ = Task.Run(CheckAsync);
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Auto-update could not start: {ex}");
		}
	}

	/// <summary>Harmony postfix on NGame.CheckShowModdedSaveFilePopup, which runs once the main menu is up.</summary>
	internal static void OnMainMenuReady()
	{
		_menuReady = true;
		ShowReadyPopup();
	}

	private static async Task CheckAsync()
	{
		UpdateResult result = await _updater!.CheckAndDownloadAsync();
		switch (result.Status)
		{
			case UpdateStatus.Ready:
				Log.Info($"[{ModInfo.Id}] Update {result.Version} downloaded; it installs when the game closes.");
				Callable.From(() =>
				{
					_ready = result.Version;
					ShowReadyPopup();
				}).CallDeferred();
				break;
			case UpdateStatus.Failed:
				Log.Warn($"[{ModInfo.Id}] Update check failed: {result.Error}");
				break;
			default:
				Log.Info($"[{ModInfo.Id}] The mod is up to date.");
				break;
		}
	}

	// Main thread only. Skipped during a run: the update still installs on quit.
	private static void ShowReadyPopup()
	{
		try
		{
			if (!_menuReady || _ready == null || RunManager.Instance?.DebugOnlyGetState() != null)
			{
				return;
			}

			string body = $"Version [gold]{_ready}[/gold] is downloaded. Close the game to install it, then start it again.\n\n" +
				"In multiplayer, every player needs the same mod version.";
			_ready = null;
			if (NErrorPopup.Create("Unlimited Gameplay: update ready", body, showReportBugButton: false) is { } popup
				&& NModalContainer.Instance is { } modals)
			{
				modals.Add(popup);
			}
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not show the update message: {ex}");
		}
	}

	private static void ApplyOnExit()
	{
		if (_updater == null || Interlocked.Exchange(ref _applied, 1) != 0)
		{
			return;
		}

		try
		{
			// Another copy of the game still reads the current files; the last one to close installs the update.
			using Process self = Process.GetCurrentProcess();
			if (Process.GetProcessesByName(self.ProcessName).Length > 1)
			{
				return;
			}

			UpdateResult result = _updater.ApplyPending();
			if (result.Status == UpdateStatus.Ready) Log.Info($"[{ModInfo.Id}] Installed update {result.Version}.");
			if (result.Status == UpdateStatus.Failed) Log.Error($"[{ModInfo.Id}] Could not install the update: {result.Error}");
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not install the update: {ex}");
		}
	}
}
