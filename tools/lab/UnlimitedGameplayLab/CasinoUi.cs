using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Rooms;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>
/// ENDLESS_LAB_CASINO_UI=1 (solo, with --ui): every "?" room is the Casino. AutoSlay plays until the first one; the lab then
/// screenshots the event (portrait, text, options), spins the slot machine, gambles an upgrade, screenshots each result,
/// leaves, and quits. The portrait must be the mod's own 3440x1616 event art.
/// </summary>
internal static class CasinoUi
{
	internal static readonly bool On = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_CASINO_UI") == "1";
	private static bool _active;

	internal static void Install(Harmony harmony)
	{
		// "?" rooms become the Casino through the run's settings snapshot (EndlessRunModifier), as in a lobby-started run.
		harmony.Patch(AccessTools.Method(typeof(NGame), nameof(NGame.StartNewSingleplayerRun)), prefix: new HarmonyMethod(typeof(CasinoUi), nameof(AddSnapshot)));
		harmony.Patch(AccessTools.Method(typeof(EventRoomHandler), nameof(EventRoomHandler.HandleAsync)), prefix: new HarmonyMethod(typeof(CasinoUi), nameof(BeforeEvent)));
		harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForUpgrade)), prefix: new HarmonyMethod(typeof(CasinoUi), nameof(FirstUpgradable)));
		harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen)), prefix: new HarmonyMethod(typeof(CasinoUi), nameof(FirstCard)));
		Log.Info("[UnlimitedGameplayLab] CASINO-UI mode: every \"?\" room is the Casino");
	}

	private static void AddSnapshot(ref IReadOnlyList<ModifierModel> modifiers)
	{
		if (!modifiers.Any(m => m is EndlessRunModifier) && RunSettingsSync.CreateSnapshot(RunSettings.Default with { CasinoChancePercent = 100 }) is { } snapshot)
		{
			modifiers = [.. modifiers, snapshot];
			Log.Info($"[UnlimitedGameplayLab] CASINO-UI snapshot injected {snapshot.RunSettings}");
		}
	}

	private static bool BeforeEvent(Rng random, CancellationToken ct, ref Task __result)
	{
		if (_active || Local() is null)
		{
			return true;
		}

		_active = true;
		__result = Play();
		return false;
	}

	private static bool FirstUpgradable(Player player, ref Task<IEnumerable<CardModel>> __result)
	{
		if (!_active)
		{
			return true;
		}

		__result = Task.FromResult<IEnumerable<CardModel>>(player.Deck.Cards.Where(c => c.IsUpgradable).Take(1).ToList());
		return false;
	}

	private static bool FirstCard(IReadOnlyList<CardModel> cards, ref Task<CardModel?> __result)
	{
		if (!_active)
		{
			return true;
		}

		__result = Task.FromResult(cards.FirstOrDefault());
		return false;
	}

	private static UnlimitedCasino? Local()
	{
		try
		{
			return RunManager.Instance?.EventSynchronizer.GetLocalEvent() as UnlimitedCasino;
		}
		catch (ArgumentOutOfRangeException)
		{
			return null;
		}
	}

	private static void Fail(string what) => Log.Error($"[UnlimitedGameplayLab] LAB-FAIL casino ui: {what}");

	private static async Task Play()
	{
		string dir = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UI") ?? ".";
		bool ok = true;
		try
		{
			await LabDriver.EnsureWindowSizeForLab();
			await Frames.Wait(150);
			RunState state = RunManager.Instance.DebugOnlyGetState()!;
			Player me = LocalContext.GetMe(state)!;
			RunSettings settings = RunSettings.For(state);
			await PlayerCmd.GainGold(settings.CasinoCost * 4, me);
			await Frames.Wait(30);

			Texture2D? portrait = Local()!.CreateInitialPortrait();
			Vector2I size = portrait?.GetSize() is { } s ? new((int)s.X, (int)s.Y) : default;
			Log.Info($"[UnlimitedGameplayLab] CASINO-UI portrait={size.X}x{size.Y}");
			if (size != new Vector2I(3440, 1616))
			{
				ok = false;
				Fail($"portrait is {size.X}x{size.Y}, not the 3440x1616 event art");
			}

			LabDriver.CaptureScreenForLab(dir, "casino_event");
			int goldStart = me.Gold;
			foreach (string option in new[] { "SLOTS", "GAMBLE", "LEAVE" })
			{
				if (Local() is not { } casino)
				{
					ok = false;
					Fail("the casino event vanished");
					break;
				}

				int index = casino.CurrentOptions.ToList().FindIndex(o => o.TextKey.EndsWith(".options." + option, StringComparison.Ordinal) && !o.IsLocked);
				if (index < 0)
				{
					ok = false;
					Fail($"option {option} missing: [{string.Join(", ", casino.CurrentOptions.Select(o => o.TextKey))}]");
					break;
				}

				int pages = casino.Pages, gold = me.Gold;
				RunManager.Instance.EventSynchronizer.ChooseLocalOption(index);
				if (option == "SLOTS")
				{
					await Frames.Wait(40);
					LabDriver.CaptureScreenForLab(dir, "casino_reels");
				}

				for (int i = 0; i < 1500 && casino.Pages == pages && !casino.IsFinished; i++)
				{
					await Frames.Wait(1);
				}

				await Frames.Wait(60);
				Log.Info($"[UnlimitedGameplayLab] CASINO-UI {option} headline=\"{casino.LastHeadline}\" spins={casino.SpinsUsed} gambles={casino.GamblesUsed} gold {gold}->{me.Gold} finished={casino.IsFinished}");
				if (option == "SLOTS" && (casino.SpinsUsed != 1 || string.IsNullOrEmpty(casino.LastHeadline)))
				{
					ok = false;
					Fail("the spin did not happen");
				}
				else if (option == "GAMBLE" && (casino.GamblesUsed != 1 || string.IsNullOrEmpty(casino.LastHeadline)))
				{
					ok = false;
					Fail("the gamble did not happen");
				}

				if (option != "LEAVE")
				{
					LabDriver.CaptureScreenForLab(dir, "casino_" + option.ToLowerInvariant() + "_result");
				}
			}

			Log.Info($"[UnlimitedGameplayLab] CASINO-UI gold {goldStart}->{me.Gold} cost={settings.CasinoCost}");
		}
		catch (Exception ex)
		{
			ok = false;
			Fail(ex.ToString());
		}

		if (ok)
		{
			Log.Info("[UnlimitedGameplayLab] LAB-DONE casino ui");
		}

		LabDriver.Quit(ok ? 0 : 1);
	}
}
