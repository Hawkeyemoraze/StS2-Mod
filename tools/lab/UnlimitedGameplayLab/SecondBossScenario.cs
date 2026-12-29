using System.Collections;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>
/// ENDLESS_LAB_SCENARIO=second-boss, solo or two clients. Ascension 10 gives the last act a second boss, whose map node
/// the game keeps after the act. This climbs act 1 -> 2 -> 3 -> Architect three times (the first run and two endless
/// loops) with the game's own act vote, and checks every map: the act was entered, its points are live nodes, the second
/// boss is on the last act's map only, the screen faded back in, and no exception was logged. Fights are skipped.
/// </summary>
internal static class SecondBossScenario
{
	internal static readonly bool On = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_SCENARIO") == "second-boss";
	private const int Loops = 2;
	private const ulong TimeoutMs = 60000;

	private static readonly FieldInfo SecondBossField = AccessTools.Field(typeof(NMapScreen), "_secondBossPointNode");
	private static readonly FieldInfo PointsField = AccessTools.Field(typeof(NMapScreen), "_mapPointDictionary");
	private static readonly List<string> Exceptions = [];
	private static string _tag = "";
	private static bool _failed;

	private static RunState? State => RunManager.Instance?.DebugOnlyGetState();

	internal static void Start(Harmony harmony, string? role, string seed)
	{
		_tag = string.IsNullOrEmpty(role) ? "" : $"[{role}]";
		HarmonyMethod ascension = new(typeof(SecondBossScenario), nameof(ForceAscension10));
		harmony.Patch(AccessTools.Method(typeof(NGame), nameof(NGame.StartNewSingleplayerRun)), prefix: ascension);
		harmony.Patch(AccessTools.Method(typeof(NGame), nameof(NGame.StartNewMultiplayerRun)), prefix: ascension);
		Log.LogCallback += OnLog;
		TaskHelper.RunSafely(Run(role, seed));
	}

	private static void ForceAscension10(ref int ascensionLevel) => ascensionLevel = 10;

	private static void OnLog(LogLevel level, string text, int skipFrames)
	{
		if (level == LogLevel.Error && text.Contains("Exception", StringComparison.Ordinal) && !text.Contains("[UnlimitedGameplayLab]", StringComparison.Ordinal))
		{
			Exceptions.Add(text.Split('\n')[0].Trim());
		}
	}

	private static void Info(string text) => Log.Info($"[UnlimitedGameplayLab]{_tag} {text}");

	private static void Fail(string text)
	{
		_failed = true;
		Log.Error($"[UnlimitedGameplayLab]{_tag} LAB-FAIL {text}");
	}

	private static async Task Run(string? role, string seed)
	{
		try
		{
			await StartRun(role, seed);
			for (int loop = 0; loop <= Loops && !_failed; loop++)
			{
				await Climb(loop);
			}
		}
		catch (Exception ex)
		{
			Fail($"second-boss scenario: {ex}");
		}

		if (!_failed)
		{
			Info($"LAB-DONE second-boss loops={Loops}");
		}

		// Give the other peer time to finish before this one disconnects.
		await Frames.Wait(string.IsNullOrEmpty(role) ? 30 : 480);
		LabDriver.Quit(_failed ? 1 : 0);
	}

	private static async Task StartRun(string? role, string seed)
	{
		if (string.IsNullOrEmpty(role))
		{
			await Until("the main menu", () => (Engine.GetMainLoop() as SceneTree)?.Root.GetNodeOrNull<Control>("/root/Game/RootSceneContainer/MainMenu")?.IsVisibleInTree() == true);
			SaveManager.Instance.SetFtuesEnabled(false);
			Player player = Player.CreateForNewRun<Ironclad>(new UnlockState(SaveManager.Instance.Progress), 1uL);
			await NGame.Instance!.StartNewSingleplayerRun(player, shouldSave: false, ActModel.GetDefaultList(), [], seed, GameMode.Standard, isCustomGame: false);
		}
		else
		{
			await Until("the multiplayer run", () =>
			{
				MpDriver.DriveLobbyFor(role);
				return State != null;
			});
			SaveManager.Instance.SetFtuesEnabled(false);
		}

		Info($"run started: players={State!.Players.Count} ascension={State.AscensionLevel} seed={State.Rng.StringSeed}");
		if (State.AscensionLevel != 10)
		{
			Fail($"run is not on Ascension 10 ({State.AscensionLevel})");
		}
	}

	/// <summary>One climb, from the first act's map to the Architect (and, before the last climb, into the next loop).</summary>
	private static async Task Climb(int loop)
	{
		RunState state = State!;
		int last = state.Acts.Count - 1;
		for (int act = 0; act <= last && !_failed; act++)
		{
			await CheckMap(state, loop, act, last);
			if (_failed || (loop == Loops && act == last))
			{
				return;
			}

			Info($"voting to leave act {act + 1} (loop {loop})");
			RunManager.Instance.ActChangeSynchronizer.SetLocalPlayerReady();
		}

		// LabDriver answers the Architect with "Enter Endless Mode".
		await Until($"loop {loop + 1} to start", () => !EndlessLoop.IsTransitioning && EndlessLoop.CompletedLoops(state) == loop + 1 && state.CurrentRoom is { IsVictoryRoom: false });
	}

	private static async Task CheckMap(RunState state, int loop, int act, int last)
	{
		await Until($"act {act + 1} of loop {loop}", () => state.CurrentActIndex == act && state.CurrentRoom is { IsVictoryRoom: false } && NGame.Instance?.Transition is { InTransition: false });
		if (_failed)
		{
			return;
		}

		// Let the nodes the previous map queued for deletion really go, and slower peers arrive.
		await Frames.Wait(180);
		NMapScreen map = NMapScreen.Instance!;
		List<NMapPoint> points = ((IDictionary)PointsField.GetValue(map)!).Values.Cast<NMapPoint>().ToList();
		bool live = points.Count > 3 && points.All(p => GodotObject.IsInstanceValid(p) && p.IsInsideTree());
		bool wanted = state.Map.SecondBossMapPoint != null;
		object? node = SecondBossField.GetValue(map);
		bool nodeLive = node is Node n && GodotObject.IsInstanceValid(n) && n.IsInsideTree() && points.Contains(n);
		string stored = node == null ? "none" : nodeLive ? "live" : "deleted";
		Info($"SECOND-BOSS loop={loop} act={act + 1} points={points.Count} live={live} mapHasSecondBoss={wanted} exceptions={Exceptions.Count}");
		Info($"second-boss node stored by the map screen: {stored}");
		if (!live)
		{
			Fail($"loop {loop} act {act + 1} has no usable map ({points.Count} points)");
		}

		if (wanted != (act == last) || (wanted && !nodeLive))
		{
			Fail($"loop {loop} act {act + 1} second boss is wrong: map={wanted} node={stored}");
		}

		ReportExceptions();
	}

	private static void ReportExceptions()
	{
		if (Exceptions.Count > 0)
		{
			Fail($"exceptions were logged: {string.Join(" | ", Exceptions)}");
		}
	}

	private static async Task Until(string what, Func<bool> done)
	{
		ulong start = Time.GetTicksMsec();
		while (!done())
		{
			if (Exceptions.Count > 0 || Time.GetTicksMsec() - start > TimeoutMs)
			{
				// Show whether the screen stays black: leave the game a few seconds to recover first.
				await Frames.Wait(300);
				Fail($"never reached {what}: act={State?.CurrentActIndex + 1} room={State?.CurrentRoom?.GetType().Name ?? "none"} blackScreen={NGame.Instance?.Transition?.InTransition} mapPoints={(NMapScreen.Instance is { } m ? ((IDictionary)PointsField.GetValue(m)!).Count : -1)}");
				ReportExceptions();
				return;
			}

			await Frames.Wait(5);
		}
	}
}
