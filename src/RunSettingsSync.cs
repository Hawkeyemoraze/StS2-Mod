using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

/// <summary>
/// Puts the host's pre-run settings into the run as an <see cref="EndlessRunModifier"/> at the moment the lobby starts
/// it. The lobby sends its modifier list to every client in its begin-run message, and the run saves its modifiers,
/// so every peer, a reloaded save and a rejoining player all read the same snapshot. Clients never use their own config.
/// <para>
/// With default settings nothing is added, so a default run is exactly a v1.2.0 run. The game treats any modifier as a
/// "custom modifiers" run at Neow and in the top bar; those two places are told to ignore this one.
/// </para>
/// </summary>
internal static class RunSettingsSync
{
	private static readonly MethodInfo? ModifiersSetter = Reflect.PropertySetter(typeof(RunState), nameof(RunState.Modifiers));
	private static readonly FieldInfo? TopBarModifiersField = Reflect.Field(typeof(NTopBar), "_modifiersContainer");

	internal static bool Ready { get; set; }

	internal static bool Install(Harmony harmony)
	{
		bool ok = true;
		ok &= Patch(harmony, AccessTools.Method(typeof(StartRunLobby), "BeginRunForAllPlayers", [typeof(string), typeof(List<ModifierModel>)]),
			prefix: nameof(AddSnapshot));
		// The standard character-select screen receives the lobby's modifiers on every peer but starts the run with none.
		ok &= Patch(harmony, AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.BeginRun)), prefix: nameof(TakeSnapshot));
		ok &= Patch(harmony, AccessTools.Method(typeof(NGame), nameof(NGame.StartNewSingleplayerRun)), prefix: nameof(GiveSnapshot));
		ok &= Patch(harmony, AccessTools.Method(typeof(NGame), nameof(NGame.StartNewMultiplayerRun)), prefix: nameof(GiveSnapshot));
		ok &= Patch(harmony, AccessTools.Method(typeof(Neow), "GenerateInitialOptions"), prefix: nameof(HideSnapshot), finalizer: nameof(RestoreSnapshot));
		ok &= Patch(harmony, AccessTools.PropertyGetter(typeof(Neow), nameof(Neow.InitialDescription)), prefix: nameof(HideSnapshot), finalizer: nameof(RestoreSnapshot));
		ok &= Patch(harmony, AccessTools.Method(typeof(NTopBar), nameof(NTopBar.Initialize), [typeof(IRunState)]), postfix: nameof(HideTopBarIcon));
		ok &= ModifiersSetter != null && TopBarModifiersField != null;
		return ok;
	}

	private static bool Patch(Harmony harmony, MethodBase? target, string? prefix = null, string? postfix = null, string? finalizer = null)
	{
		if (target == null)
		{
			Log.Error($"[{ModInfo.Id}] Run settings patch target for {prefix ?? postfix} was not found.");
			return false;
		}

		try
		{
			HarmonyMethod? Make(string? name) => name == null ? null : new HarmonyMethod(AccessTools.Method(typeof(RunSettingsSync), name));
			harmony.Patch(target, prefix: Make(prefix), postfix: Make(postfix), finalizer: Make(finalizer));
			return true;
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not patch {target.DeclaringType?.Name}.{target.Name}: {ex.Message}");
			return false;
		}
	}

	/// <summary>The snapshot to add for these settings, or null when they are the defaults.</summary>
	internal static EndlessRunModifier? CreateSnapshot(RunSettings settings)
	{
		settings = settings.Normalized();
		if (settings.IsDefault)
		{
			return null;
		}

		EndlessRunModifier modifier = (EndlessRunModifier)ModelDb.Modifier<EndlessRunModifier>().ToMutable();
		modifier.RunSettings = settings;
		return modifier;
	}

	// Host and solo only: the game throws for clients before this point. A copy is passed on, so the lobby's own list
	// (shown in its UI and reused if the start is retried) is left alone.
	private static void AddSnapshot(StartRunLobby __instance, ref List<ModifierModel> modifiers)
	{
		try
		{
			if (!Ready || modifiers.Any(m => m is EndlessRunModifier))
			{
				return;
			}

			// The settings panel is on the standard character-select screen; Daily, Dread and Blitz keep their own fixed
			// setup (and their screens drop extra modifiers), so they play with the defaults.
			if (__instance.GameMode != GameMode.Standard)
			{
				Log.Info($"[{ModInfo.Id}] Run settings: {__instance.GameMode} run uses the defaults.");
				return;
			}

			RunSettings settings = EndlessConfig.LocalRunSettings;
			if (CreateSnapshot(settings) is { } snapshot)
			{
				modifiers = [.. modifiers, snapshot];
				Log.Info($"[{ModInfo.Id}] Run settings snapshot: {snapshot.RunSettings}");
			}
			else
			{
				Log.Info($"[{ModInfo.Id}] Run settings: defaults (no snapshot needed).");
			}
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not add the run settings snapshot; this run uses default settings: {ex}");
		}
	}

	private static EndlessRunModifier? _pending;
	private static long _pendingAt;

	private static void TakeSnapshot(ref IReadOnlyList<ModifierModel> modifiers)
	{
		_pending = modifiers.OfType<EndlessRunModifier>().FirstOrDefault();
		_pendingAt = System.Environment.TickCount64;
		if (_pending != null)
		{
			modifiers = modifiers.Where(m => m is not EndlessRunModifier).ToArray();
		}
	}

	private static void GiveSnapshot(ref IReadOnlyList<ModifierModel> modifiers)
	{
		// Only the run this screen is starting right now: a start that failed earlier must not leak into a later run.
		EndlessRunModifier? snapshot = System.Environment.TickCount64 - _pendingAt < 30_000 ? _pending : null;
		_pending = null;
		if (snapshot != null && !modifiers.Any(m => m is EndlessRunModifier))
		{
			modifiers = [.. modifiers, snapshot];
			Log.Info($"[{ModInfo.Id}] Run starts with settings: {snapshot.RunSettings}");
		}
	}

	private static void HideSnapshot(Neow __instance, out IReadOnlyList<ModifierModel>? __state)
	{
		__state = null;
		try
		{
			if (__instance.Owner?.RunState is RunState state && state.Modifiers.Any(m => m is EndlessRunModifier))
			{
				__state = state.Modifiers;
				ModifiersSetter!.Invoke(state, [state.Modifiers.Where(m => m is not EndlessRunModifier).ToArray()]);
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Neow snapshot hiding failed: {ex.Message}");
		}
	}

	private static Exception? RestoreSnapshot(Neow __instance, IReadOnlyList<ModifierModel>? __state, Exception? __exception)
	{
		if (__state != null && __instance.Owner?.RunState is RunState state)
		{
			ModifiersSetter!.Invoke(state, [__state]);
		}

		return __exception;
	}

	private static void HideTopBarIcon(NTopBar __instance, IRunState runState)
	{
		try
		{
			if (TopBarModifiersField?.GetValue(__instance) is not Control container)
			{
				return;
			}

			bool onlySettings = runState.Modifiers.All(m => m is EndlessRunModifier { Loop: <= 0 });
			if (onlySettings && runState.Modifiers.Count > 0)
			{
				container.Visible = false;
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Top bar settings icon could not be hidden: {ex.Message}");
		}
	}
}
