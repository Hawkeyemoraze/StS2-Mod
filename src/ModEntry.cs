using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
	/// <summary>False when a game update broke something endless mode can't work without; the option is then hidden.</summary>
	internal static bool CoreReady { get; private set; }

	internal static bool UpgradesReady { get; private set; }

	internal static bool ForgeReady { get; private set; }

	public static void Initialize()
	{
		try
		{
			// Relics outside every pool crash the compendium and inspect screens (RelicModel.Pool).
			ModHelper.AddModelToPool<EventRelicPool, PlagueSpear>();
			ModHelper.AddModelToPool<EventRelicPool, PlagueShield>();
			ModHelper.AddModelToPool<EventRelicPool, MimicInfestation>();
			ModHelper.AddModelToPool<EventRelicPool, TimeMaze>();
			ModHelper.AddModelToPool<EventRelicPool, Muzzle>();
			ModHelper.AddModelToPool<EventRelicPool, HorribleTrophy>();
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not register relics: {ex}");
		}

		System.Diagnostics.Stopwatch startup = System.Diagnostics.Stopwatch.StartNew();
		bool patched;
		try
		{
			patched = Patches.InstallAll();
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Endless Harmony setup failed: {ex}");
			patched = false;
		}

		try
		{
			UnlimitedUpgradePatches.InstallAll();
			UpgradesReady = true;
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Unlimited upgrade setup failed: {ex}");
			UpgradesReady = false;
		}

		try
		{
			RelicForgePatches.InstallAll();
			ForgeReady = true;
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Relic Forge setup failed: {ex}");
			ForgeReady = false;
		}

		RuntimeLocalization.MergeIntoCurrent();
		CharacterRename.ApplyToCurrent();
		// Read config.json now, not mid-run the first time a rest site asks for the reel-animation setting.
		_ = EndlessConfig.SlotsAnimation;
		Log.Info($"[{ModInfo.Id}] Initialized in {startup.ElapsedMilliseconds} ms.");
		VersionCheck.LogStatus();
		Updating.AutoUpdate.Start();

		string? missing = EndlessLoop.MissingMembers() ?? ArchitectFlow.MissingMembers();
		if (missing != null)
		{
			Log.Error($"[{ModInfo.Id}] This game version changed members endless mode needs ({missing}). Endless mode is disabled.");
		}

		CoreReady = patched && missing == null;
		Log.Info($"[{ModInfo.Id}] Unlimited Gameplay {typeof(ModEntry).Assembly.GetName().Version} loaded (endlessReady={CoreReady}, upgradesReady={UpgradesReady}, forgeReady={ForgeReady}).");
	}

	/// <summary>
	/// Enemy HP multiplier for the current run (loop scaling × starting difficulty; 1 when neither applies). Used by
	/// HextechRunes through reflection: keep the name, the static signature and the decimal return type.
	/// </summary>
	public static decimal GetEnemyEndlessScalingMultiplier(IRunState? runState)
	{
		return EndlessLoop.GetModifier(runState)?.HpMultiplier ?? 1m;
	}
}

/// <summary>
/// Read-only API for other mods (CustomDifficulty reflects on it by name). Signatures match the original Endless Mode:
/// parameterless, about the current run, never throwing, 0 outside endless mode.
/// </summary>
public static class EndlessModeInterop
{
	/// <summary>Completed Architect visits: 0 before endless, 1 during the first loop, and so on.</summary>
	public static int GetCompletedLoopCount() => Safe(state => EndlessLoop.CompletedLoops(state));

	/// <summary>Floors climbed before the current loop started.</summary>
	public static int GetTotalFloorsBeforeCurrentLoop() => Safe(state => EndlessLoop.GetModifier(state)?.FloorsBeforeLoop ?? 0);

	/// <summary>Floors climbed in the whole run, across loops.</summary>
	public static int GetCumulativeTotalFloor() => Safe(state => (EndlessLoop.GetModifier(state)?.FloorsBeforeLoop ?? 0) + state.TotalFloor);

	private static int Safe(Func<RunState, int> read)
	{
		try
		{
			return RunManager.Instance?.DebugOnlyGetState() is RunState state ? read(state) : 0;
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Interop call failed: {ex.Message}");
			return 0;
		}
	}
}
