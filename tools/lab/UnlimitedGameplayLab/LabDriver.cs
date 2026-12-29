using System.Globalization;
using UnlimitedGameplay;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Rooms;
using MegaCrit.Sts2.Core.AutoSlay.Navigation;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplayLab;

/// <summary>
/// Plays endless runs unattended with the game's own AutoSlay bot. Inactive unless ENDLESS_LAB=1.
/// <list type="bullet">
/// <item>Starts AutoSlay once the main menu is up (release builds gate the --autoslay flag).</item>
/// <item>Optionally starts the run as loop N (ENDLESS_LAB_START_LOOP) to exercise scaling and loop relics.</item>
/// <item>At the Architect, picks "Enter Endless Mode" until ENDLESS_LAB_MAX_LOOPS loops are done, then quits 0.</item>
/// <item>Hides the Architect room from AutoSlay so it treats the loop like an act change and keeps playing.</item>
/// </list>
/// Every line it logs starts with [UnlimitedGameplayLab]; LAB-FAIL lines are test failures.
/// </summary>
[ModInitializer(nameof(Init))]
public static class LabDriver
{
	private static readonly bool On = System.Environment.GetEnvironmentVariable("ENDLESS_LAB") == "1";
	private static readonly int MaxLoops = EnvInt("ENDLESS_LAB_MAX_LOOPS", 2);
	private static readonly int StartLoop = EnvInt("ENDLESS_LAB_START_LOOP", 0);
	private static readonly int Spear = EnvInt("ENDLESS_LAB_SPEAR", 50);
	private static readonly int Shield = EnvInt("ENDLESS_LAB_SHIELD", 75);
	private static readonly string Seed = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_SEED") ?? "ENDLESSLAB1";
	private static readonly string? Role = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_ROLE");
	private static bool IsMp => !string.IsNullOrEmpty(Role);
	private static readonly HashSet<int> ArchitectLoopsHandled = new();
	private static bool _injected;
	private static bool _subscribed;
	private static int _combats;

	public static void Init()
	{
		if (!On)
		{
			Log.Info("[UnlimitedGameplayLab] inactive (ENDLESS_LAB != 1)");
			return;
		}

		if (System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UPGRADES_ONLY") == "1")
		{
			TaskHelper.RunSafely(RunUpgradeStressAndQuit());
			return;
		}

		Harmony harmony = new("UnlimitedGameplayLab");
		harmony.Patch(AccessTools.Method(typeof(EventModel), "SetEventState"), postfix: new HarmonyMethod(typeof(LabDriver), nameof(AfterSetEventState)));
		if (SecondBossScenario.On)
		{
			Log.Info($"[UnlimitedGameplayLab] active (second-boss scenario {Role ?? "solo"}) coreReady={ModEntry.CoreReady}");
			SecondBossScenario.Start(harmony, Role, Seed);
			return;
		}

		if (IsMp)
		{
			Log.Info($"[UnlimitedGameplayLab] active (multiplayer {Role}) coreReady={ModEntry.CoreReady}");
			harmony.Patch(AccessTools.Method(typeof(Creature), nameof(Creature.SetMaxHpInternal)), postfix: new HarmonyMethod(typeof(LabDriver), nameof(AfterSetMaxHp)));
			harmony.Patch(AccessTools.Method(typeof(NSpeechBubbleVfx), nameof(NSpeechBubbleVfx.Create), [typeof(string), typeof(Creature), typeof(double), typeof(VfxColor)]), postfix: new HarmonyMethod(typeof(LabDriver), nameof(AfterPlayerSpeech)));
			TeamSynergyUiCapture.Install(harmony);
			MpDriver.Start(Role!);
			return;
		}

		harmony.Patch(AccessTools.PropertyGetter(typeof(EventRoom), nameof(EventRoom.RoomType)), postfix: new HarmonyMethod(typeof(LabDriver), nameof(HideArchitectRoomType)));
		harmony.Patch(AccessTools.Method(typeof(MapNavigator), nameof(MapNavigator.WaitForNextActAsync)), prefix: new HarmonyMethod(typeof(LabDriver), nameof(WaitForNextAct)));
		harmony.Patch(AccessTools.Method(typeof(RunManager), nameof(RunManager.Launch)), postfix: new HarmonyMethod(typeof(LabDriver), nameof(AfterLaunch)));
		if (System.Environment.GetEnvironmentVariable("ENDLESS_LAB_SETTINGS_SNAPSHOT") == "1")
		{
			// AutoSlay starts runs without the character-select screen; give this one a settings snapshot like a lobby would. No Casino:
			// AutoSlay leaves an event after one choice, but the Casino keeps offering spins. MpDriver and CasinoUi play it.
			harmony.Patch(AccessTools.Method(typeof(NGame), nameof(NGame.StartNewSingleplayerRun)), prefix: new HarmonyMethod(typeof(LabDriver), nameof(AddLabSnapshot)));
		}
		// AutoSlay clicks a random control on a relic-choice screen, Skip included. Skipping cancels Forge (a player just gets
		// the options back), which AutoSlay can't follow; the lab removes Skip so the bot always picks a relic.
		// AutoSlay also clicks non-relic controls on that screen, which leaves it open; the lab answers the relic choice directly.
		harmony.Patch(AccessTools.Method(typeof(RelicSelectCmd), nameof(RelicSelectCmd.FromChooseARelicScreen)), prefix: new HarmonyMethod(typeof(LabDriver), nameof(PickFirstRelic)));
		// A slot spin leaves the rest action unused, which AutoSlay reads as "option did not respond". The lab spins the
		// real machine itself at the first rest site, then hides it from the bot.
		harmony.Patch(AccessTools.Method(typeof(RestSiteRoomHandler), nameof(RestSiteRoomHandler.HandleAsync)), prefix: new HarmonyMethod(typeof(LabDriver), nameof(SpinBeforeAutoSlay)));
		harmony.Patch(AccessTools.PropertyGetter(typeof(SlotMachineRestSiteOption), nameof(SlotMachineRestSiteOption.IsEnabled)), postfix: new HarmonyMethod(typeof(LabDriver), nameof(HideSlotsFromAutoSlay)));
		// The lab spins the shop's machine itself at the first shop, then lets AutoSlay shop as usual.
		harmony.Patch(AccessTools.Method(typeof(ShopRoomHandler), nameof(ShopRoomHandler.HandleAsync)), prefix: new HarmonyMethod(typeof(LabDriver), nameof(SpinShopBeforeAutoSlay)));
		// While the lab spins, a rare-card outcome takes the first card instead of waiting on a screen nobody clicks.
		harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen)), prefix: new HarmonyMethod(typeof(LabDriver), nameof(FirstCardWhileSpinning)));
		if (CasinoUi.On)
		{
			// Rest sites and shops are left to AutoSlay: the lab only stops at the first Casino.
			_slotsSpun = true;
			_shopSpun = true;
			CasinoUi.Install(harmony);
		}

		Log.Info($"[UnlimitedGameplayLab] active: seed={Seed} startLoop={StartLoop} maxLoops={MaxLoops} spear={Spear} shield={Shield} coreReady={ModEntry.CoreReady}");
		if (!ModEntry.CoreReady)
		{
			Log.Error("[UnlimitedGameplayLab] LAB-FAIL EndlessMode core is not ready");
		}

		TaskHelper.RunSafely(StartAutoSlayWhenMenuIsUp());
	}

	private static bool PickFirstRelic(IReadOnlyList<RelicModel> relics, ref Task<RelicModel?> __result)
	{
		RelicModel? pick = relics.FirstOrDefault();
		Log.Info($"[UnlimitedGameplayLab] RELIC-CHOICE controlled pick={pick?.Id.Entry} of {relics.Count}");
		__result = Task.FromResult(pick);
		return false;
	}

	private static void RemoveRelicSkip(NChooseARelicSelection __instance)
	{
		if (__instance.GetNodeOrNull<Control>("SkipButton") is { } skip)
		{
			skip.GetParent()?.RemoveChild(skip);
			skip.QueueFree();
		}
	}

	private static bool _labSpinning;
	private static bool _slotsSpun;
	private static bool _handlerBypass;

	private static void HideSlotsFromAutoSlay(ref bool __result) => __result &= _labSpinning;

	private static bool FirstCardWhileSpinning(IReadOnlyList<CardModel> cards, ref Task<CardModel?> __result)
	{
		if (!_labSpinning)
		{
			return true;
		}

		__result = Task.FromResult(cards.FirstOrDefault());
		return false;
	}

	private static bool _shopSpun;
	private static bool _shopBypass;

	private static bool SpinShopBeforeAutoSlay(ShopRoomHandler __instance, Rng random, CancellationToken ct, ref Task __result)
	{
		if (_shopBypass || _shopSpun)
		{
			return true;
		}

		_shopSpun = true;
		__result = SpinShopThenHandle(__instance, random, ct);
		return false;
	}

	private static async Task SpinShopThenHandle(ShopRoomHandler handler, Rng random, CancellationToken ct)
	{
		try
		{
			await SpinShopSlots();
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL slot spins in a real shop: {ex}");
		}

		_shopBypass = true;
		try
		{
			await handler.HandleAsync(random, ct);
		}
		finally
		{
			_shopBypass = false;
		}
	}

	/// <summary>Spins the shop's Slot Machine through the merchant synchronizer, as a click on it does.</summary>
	private static async Task SpinShopSlots()
	{
		for (int i = 0; i < 200 && (NMerchantRoom.Instance == null || State is null); i++)
		{
			await Frames.Wait(5);
		}

		if (State is not { } state || LocalContext.GetMe(state) is not { } me || NMerchantRoom.Instance == null)
		{
			Log.Error("[UnlimitedGameplayLab] LAB-FAIL shop slots: no merchant room");
			return;
		}

		await Frames.Wait(30);
		RunSettings settings = RunSettings.For(state);
		SlotMachineShopEntry? entry = SlotMachineShop.LocalEntry();
		bool buttonShown = SlotMachineShop.Button != null;
		Log.Info($"[UnlimitedGameplayLab] SHOP-SLOT machine={(entry != null)} button={buttonShown} spins={settings.SlotShopSpins} cost={settings.SlotCost} id={entry?.Id}");
		if (entry == null || !buttonShown)
		{
			Log.Error("[UnlimitedGameplayLab] LAB-FAIL the shop has no Slot Machine");
			return;
		}

		string? uiDir = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UI");
		if (!string.IsNullOrEmpty(uiDir))
		{
			await EnsureWindowSize();
			CaptureScreen(uiDir, "shop");
		}

		await PlayerCmd.GainGold(settings.SlotCost * (settings.SlotShopSpins + 1), me);
		List<string> outcomes = [];
		_labSpinning = true;
		try
		{
			for (int spin = 0; spin <= settings.SlotShopSpins; spin++)
			{
				int gold = me.Gold;
				bool stocked = entry.IsStocked;
				Task<bool> spinTask = SlotMachineShop.SpinLocal();
				if (!string.IsNullOrEmpty(uiDir) && spin == 0)
				{
					foreach (int f in new[] { 15, 30, 30 })
					{
						await Frames.Wait(f);
						CaptureScreen(uiDir, $"shop_reels_f{f}_{Time.GetTicksMsec()}");
					}
				}

				bool ok = await spinTask;
				await Frames.Wait(20);
				if (!string.IsNullOrEmpty(uiDir) && spin == 0)
				{
					CaptureScreen(uiDir, "shop_result");
				}

				Log.Info($"[UnlimitedGameplayLab] SHOP-SLOT spin={spin + 1}/{settings.SlotShopSpins} stocked={stocked} ok={ok} outcome={entry.LastOutcome} gold {gold}->{me.Gold} spinsUsed={entry.SpinsUsed} reelsActive={SlotReels.Active} \"{entry.LastText}\"");
				if (spin < settings.SlotShopSpins)
				{
					outcomes.Add(entry.LastOutcome?.ToString() ?? "-");
					if (!ok || entry.SpinsUsed != spin + 1)
					{
						Log.Error($"[UnlimitedGameplayLab] LAB-FAIL shop slot spin {spin + 1} was refused");
					}
				}
				else if (ok || stocked || entry.SpinsUsed != settings.SlotShopSpins || me.Gold != gold)
				{
					Log.Error("[UnlimitedGameplayLab] LAB-FAIL the shop Slot Machine allowed a spin past its limit or charged for it");
				}
			}
		}
		finally
		{
			_labSpinning = false;
		}

		Log.Info($"[UnlimitedGameplayLab] SHOP-SLOT-DONE spins={outcomes.Count} outcomes=[{string.Join(",", outcomes)}]");
	}

	private static bool SpinBeforeAutoSlay(RestSiteRoomHandler __instance, Rng random, CancellationToken ct, ref Task __result)
	{
		if (_handlerBypass || _slotsSpun)
		{
			return true;
		}

		_slotsSpun = true;
		__result = SpinThenHandle(__instance, random, ct);
		return false;
	}

	private static async Task SpinThenHandle(RestSiteRoomHandler handler, Rng random, CancellationToken ct)
	{
		try
		{
			await SpinRealSlots();
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL slot spins in a real rest site: {ex}");
		}

		_handlerBypass = true;
		try
		{
			await handler.HandleAsync(random, ct);
		}
		finally
		{
			_handlerBypass = false;
		}
	}

	/// <summary>Spins the real Slot Machine through the rest-site synchronizer, as a click on its button would.</summary>
	private static async Task SpinRealSlots()
	{
		for (int i = 0; i < 200 && (NRestSiteRoom.Instance == null || State is null); i++)
		{
			await Frames.Wait(5);
		}

		if (State is not { } state || LocalContext.GetMe(state) is not { } me)
		{
			Log.Error("[UnlimitedGameplayLab] LAB-FAIL slot spins: no rest site room");
			return;
		}

		var sync = RunManager.Instance.RestSiteSynchronizer;
		RunSettings settings = RunSettings.For(state);
		string? uiDir = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UI");
		if (!string.IsNullOrEmpty(uiDir))
		{
			await EnsureWindowSize();
			await Frames.Wait(90);
			CaptureUi(uiDir, "options");
		}

		await PlayerCmd.GainGold(settings.SlotCost * (settings.SlotSpins + 1), me);
		int optionCount = sync.GetOptionsForPlayer(me).Count;
		List<string> outcomes = [];
		_labSpinning = true;
		try
		{
			for (int spin = 0; spin <= settings.SlotSpins; spin++)
			{
				IReadOnlyList<RestSiteOption> options = sync.GetOptionsForPlayer(me);
				int index = options.ToList().FindIndex(o => o is SlotMachineRestSiteOption);
				if (index < 0)
				{
					Log.Error("[UnlimitedGameplayLab] LAB-FAIL slot spins: no Slot Machine at the rest site");
					return;
				}

				var slot = (SlotMachineRestSiteOption)options[index];
				int gold = me.Gold, hp = me.Creature.CurrentHp, deck = me.Deck.Cards.Count(), relics = me.Relics.Count;
				bool enabledBefore = slot.IsEnabled;
				Task<bool> choose = sync.ChooseLocalOption(index);
				if (!string.IsNullOrEmpty(uiDir) && spin == 0)
				{
					await Frames.Wait(45);
					CaptureScreen(uiDir, "reels");
				}

				bool used = await choose;
				await Frames.Wait(30);
				if (!string.IsNullOrEmpty(uiDir) && spin == 0)
				{
					CaptureUi(uiDir, "bubble");
				}

				Log.Info($"[UnlimitedGameplayLab] SLOT-REAL spin={spin + 1}/{settings.SlotSpins} enabledBefore={enabledBefore} used={used} outcome={slot.LastOutcome} " +
					$"gold {gold}->{me.Gold} hp {hp}->{me.Creature.CurrentHp} deck {deck}->{me.Deck.Cards.Count()} relics {relics}->{me.Relics.Count} spinsUsed={slot.SpinsUsed} \"{slot.LastText}\"");
				if (used)
				{
					Log.Error("[UnlimitedGameplayLab] LAB-FAIL a slot spin used the rest action");
				}

				if (spin < settings.SlotSpins)
				{
					outcomes.Add(slot.LastOutcome?.ToString() ?? "-");
					if (!enabledBefore || slot.SpinsUsed != spin + 1)
					{
						Log.Error($"[UnlimitedGameplayLab] LAB-FAIL slot spin {spin + 1} was refused");
					}
				}
				else if (enabledBefore || slot.SpinsUsed != settings.SlotSpins || me.Gold != gold)
				{
					Log.Error("[UnlimitedGameplayLab] LAB-FAIL the Slot Machine allowed a spin past its limit or charged for it");
				}
			}
		}
		finally
		{
			_labSpinning = false;
		}

		if (!string.IsNullOrEmpty(uiDir))
		{
			Log.Info("[UnlimitedGameplayLab] UI-CAPTURE-DONE");
			Quit(0);
			return;
		}

		bool restLeft = sync.GetOptionsForPlayer(me).Count == optionCount;
		Log.Info($"[UnlimitedGameplayLab] SLOT-REAL-DONE spins={outcomes.Count} outcomes=[{string.Join(",", outcomes)}] restActionLeft={restLeft} options={optionCount}");
		if (!restLeft)
		{
			Log.Error("[UnlimitedGameplayLab] LAB-FAIL slot spins removed rest-site options");
		}
	}

	/// <summary>Saves a screenshot and checks the option row and any result bubble against the visible screen.</summary>
	/// <summary>UI runs: (re)applies the requested window size; the game restores its own size after start-up.</summary>
	private static async Task EnsureWindowSize()
	{
		if (System.Environment.GetEnvironmentVariable("ENDLESS_LAB_UI_SIZE") is not { Length: > 0 } size || size.Split('x') is not [var w, var h])
		{
			return;
		}

		Vector2I want = new(int.Parse(w, CultureInfo.InvariantCulture), int.Parse(h, CultureInfo.InvariantCulture));
		if (DisplayServer.WindowGetSize() != want)
		{
			DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
			DisplayServer.WindowSetSize(want);
			DisplayServer.WindowSetPosition(Vector2I.Zero);
			await Frames.Wait(30);
		}

		Log.Info($"[UnlimitedGameplayLab] UI window size requested {size}, got {DisplayServer.WindowGetSize()} viewport {NGame.Instance?.GetViewport().GetVisibleRect().Size}");
	}

	internal static Task EnsureWindowSizeForLab() => EnsureWindowSize();

	internal static void CaptureScreenForLab(string dir, string name) => CaptureScreen(dir, name);

	private static void CaptureScreen(string dir, string name)
	{
		try
		{
			Viewport viewport = NGame.Instance!.GetViewport();
			Vector2I window = DisplayServer.WindowGetSize();
			System.IO.Directory.CreateDirectory(dir);
			string file = System.IO.Path.Combine(dir, $"{name}_{window.X}x{window.Y}.png");
			viewport.GetTexture().GetImage().SavePng(file);
			Log.Info($"[UnlimitedGameplayLab] UI-CAPTURE {name} window={window} reelsActive={SlotReels.Active} file={file}");
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL UI capture {name}: {ex}");
		}
	}

	private static void CaptureUi(string dir, string name)
	{
		try
		{
			if (NRestSiteRoom.Instance is not { } room)
			{
				return;
			}

			Viewport viewport = room.GetViewport();
			Rect2 screen = viewport.GetVisibleRect();
			Vector2I window = DisplayServer.WindowGetSize();
			System.IO.Directory.CreateDirectory(dir);
			string file = System.IO.Path.Combine(dir, $"rest_{window.X}x{window.Y}_{name}.png");
			viewport.GetTexture().GetImage().SavePng(file);

			List<Rect2> buttons = [];
			foreach (NRestSiteButton button in FindAll<NRestSiteButton>(room))
			{
				Rect2 r = button.GetGlobalRect();
				buttons.Add(r.GrowSide(Side.Bottom, 55f)); // with its label
				bool inside = screen.Encloses(r);
				Log.Info($"[UnlimitedGameplayLab] UI-BUTTON {name} {button.Option.OptionId} rect={r} inside={inside}");
				if (!inside)
				{
					Log.Error($"[UnlimitedGameplayLab] LAB-FAIL rest-site button {button.Option.OptionId} is off screen at {window}");
				}
			}

			foreach (NSpeechBubbleVfx bubble in FindAll<NSpeechBubbleVfx>(room))
			{
				Rect2? area = null;
				foreach (Control c in FindAll<Control>(bubble).Where(c => c.Visible && c.Size.X > 4))
				{
					area = area?.Merge(c.GetGlobalRect()) ?? c.GetGlobalRect();
				}

				if (area is { } a)
				{
					bool overlaps = buttons.Any(b => b.Intersects(a));
					Log.Info($"[UnlimitedGameplayLab] UI-BUBBLE rect={a} inside={screen.Encloses(a)} overButtons={overlaps}");
					if (overlaps || !screen.Encloses(a))
					{
						Log.Error($"[UnlimitedGameplayLab] LAB-FAIL result bubble overlaps the options or leaves the screen at {window}");
					}
				}
			}

			Log.Info($"[UnlimitedGameplayLab] UI-CAPTURE {name} window={window} visible={screen} buttons={buttons.Count} file={file}");
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL UI capture {name}: {ex}");
		}
	}

	private static IEnumerable<T> FindAll<T>(Node root) where T : Node
	{
		foreach (Node child in root.GetChildren())
		{
			if (child is T match)
			{
				yield return match;
			}

			foreach (T inner in FindAll<T>(child))
			{
				yield return inner;
			}
		}
	}

	internal static readonly RunSettings LabSnapshotSettings = RunSettings.Default with { ScalingMode = EnemyScalingMode.Exponential, StartHpPercent = 150, StartDamagePercent = 50, ForgeGoldCost = 40 };

	private static void AddLabSnapshot(ref IReadOnlyList<ModifierModel> modifiers)
	{
		if (!modifiers.Any(m => m is EndlessRunModifier) && RunSettingsSync.CreateSnapshot(LabSnapshotSettings with { CasinoEnabled = CasinoUi.On }) is { } snapshot)
		{
			modifiers = [.. modifiers, snapshot];
			Log.Info($"[UnlimitedGameplayLab] SETTINGS-SNAPSHOT injected {snapshot.RunSettings}");
		}
	}

	private static void AfterPlayerSpeech(string text, Creature speaker) => MpDriver.OnPlayerSpeech(text, speaker);

	private static async Task RunUpgradeStressAndQuit()
	{
		await Frames.Wait(10);
		bool passed = false;
		try
		{
			RelicAudit.Run();
			string waitingText = new LocString("events", "ENDLESS_MODE.waiting.title").GetRawText();
			bool waitingTextPassed = waitingText == "Reid Retard";
			string[] pingKeys = ModelDb.AllCharacters
				.SelectMany(character => new[] { "alive", "dead" }.Select(state => $"{character.Id.Entry}.banter.{state}.endTurnPing"))
				.ToArray();
			string[] pingTexts = pingKeys.Select(key => new LocString("characters", key).GetFormattedText()).ToArray();
			IReadOnlyList<string> pingLines = EndlessConfig.PingLines;
			// Every variant must use a configured line (never the vanilla text), and one LocString keeps one line.
			LocString repeat = new("characters", pingKeys[0]);
			bool stablePerBubble = repeat.GetFormattedText() == repeat.GetFormattedText();
			bool defaultsLoaded = pingLines.SequenceEqual(EndlessConfig.DefaultPingLines);
			bool pingTextPassed = pingKeys.Length == 12 && pingTexts.All(pingLines.Contains) && stablePerBubble && defaultsLoaded;
			string[] helpKeys = ["plague_spear_help", "plague_shield_help", "mimic_help", "time_maze_help", "muzzle_help", "horrible_trophy_help"];
			bool helpKeysPassed = helpKeys.All(key => LocString.Exists("events", "ENDLESS_MODE.config." + key));
			string example = EndlessConfigUi.ScalingText("ENDLESS_MODE.config.plague_spear_help", 50);
			bool examplePassed = example.Contains("+50%") && example.Contains("+100%");
			bool configTextPassed = helpKeysPassed && examplePassed;
			bool forgeTextPassed = LocString.Exists("rest_site_ui", "OPTION_FORGE.name")
				&& LocString.Exists("rest_site_ui", "OPTION_FORGE.description")
				&& LocString.Exists("rest_site_ui", "OPTION_FORGE.descriptionDisabled")
				&& LocString.Exists("events", "ENDLESS_MODE.forge.relicTitle")
				&& LocString.Exists("events", "ENDLESS_MODE.forge.relicDescription");
			Log.Info($"[UnlimitedGameplayLab] FORGE-TEXT passed={forgeTextPassed}");
			string spinnerDescription = ModelDb.AllCards.Single(card => card.Id.Entry == "SPINNER").Description.GetRawText();
			bool spinnerTextPassed = spinnerDescription.Contains("{SpinnerPower:diff()}");
			Log.Info($"[UnlimitedGameplayLab] SPINNER-TEXT description={spinnerDescription} passed={spinnerTextPassed}");
			Log.Info($"[UnlimitedGameplayLab] WAITING-TEXT title={waitingText} passed={waitingTextPassed}");
			Log.Info($"[UnlimitedGameplayLab] PING-TEXT variants={pingTexts.Length} unique=[{string.Join(", ", pingTexts.Distinct())}] stablePerBubble={stablePerBubble} defaultsLoaded={defaultsLoaded} passed={pingTextPassed}");
			Log.Info($"[UnlimitedGameplayLab] CONFIG-TEXT allHelpKeys={helpKeysPassed} example={example} passed={examplePassed}");
			bool restSitePassed = await RelicForgeRestStress.RunAll();
			bool gamblePassed = await GambleRestStress.RunAll();
			bool settingsPassed = await RunSettingsStress.RunAll();
			bool slotsPassed = await SlotMachineStress.RunAll();
			bool masteryPassed = MasteryStress.RunAll() & MapPingStress.Run() & RenameStress.Run() & CasinoStress.Run();
			bool synergyPassed = TeamSynergyStress.RunAll();
			PerfBench.Run();
			passed = waitingTextPassed && pingTextPassed && configTextPassed && forgeTextPassed && spinnerTextPassed && restSitePassed && gamblePassed && settingsPassed && slotsPassed && masteryPassed && synergyPassed && ModEntry.UpgradesReady && ModEntry.CoreReady && ModEntry.ForgeReady && UpgradeStress.RunAll() && RelicForgeStress.RunAll();
			if (!ModEntry.UpgradesReady || !ModEntry.CoreReady || !ModEntry.ForgeReady)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL mod initialization upgradesReady={ModEntry.UpgradesReady} coreReady={ModEntry.CoreReady} forgeReady={ModEntry.ForgeReady}");
			}
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL upgrade stress aborted: {ex}");
		}

		if (passed)
		{
			Log.Info("[UnlimitedGameplayLab] LAB-DONE upgrade stress");
		}

		await QuitSoon(passed ? 0 : 1);
	}

	private static int EnvInt(string name, int fallback) =>
		int.TryParse(System.Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

	private static async Task StartAutoSlayWhenMenuIsUp()
	{
		for (int i = 0; i < 600; i++)
		{
			await Frames.Wait(15);
			Node? root = (Engine.GetMainLoop() as SceneTree)?.Root;
			if (root?.GetNodeOrNull<Control>("/root/Game/RootSceneContainer/MainMenu")?.IsVisibleInTree() == true)
			{
				Log.Info("[UnlimitedGameplayLab] main menu up, starting AutoSlay");
				new AutoSlayer().Start(Seed, null, System.Environment.GetEnvironmentVariable("ENDLESS_LAB_AUTOSLAY_LOG"), false);
				return;
			}
		}

		Log.Error("[UnlimitedGameplayLab] LAB-FAIL main menu never appeared");
	}

	private static void AfterLaunch()
	{
		_injected = false;
		_combats = 0;
		ArchitectLoopsHandled.Clear();
		if (!_subscribed)
		{
			_subscribed = true;
			RunManager.Instance.RoomEntered += OnRoomEntered;
		}
	}

	private static RunState? State => RunManager.Instance.DebugOnlyGetState();

	private static void OnRoomEntered()
	{
		try
		{
			if (State is not { } state || state.CurrentRoom is not { } room)
			{
				return;
			}

			if (room is CombatRoom combatRoom)
			{
				_combats++;
				TaskHelper.RunSafely(LogCombatAfterSetup(state, combatRoom, _combats));
				if (StartLoop > 0 && !_injected)
				{
					_injected = true;
					TaskHelper.RunSafely(InjectLoop(state));
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL room hook: {ex}");
		}
	}

	/// <summary>Pretend the run is already in loop N: modifier plus the relics loops 1..N grant.</summary>
	private static async Task InjectLoop(RunState state)
	{
		EndlessRunModifier modifier = (EndlessRunModifier)ModelDb.Modifier<EndlessRunModifier>().ToMutable();
		modifier.Loop = StartLoop;
		modifier.SpearPercent = Spear;
		modifier.ShieldPercent = Shield;
		modifier.OriginalSeed = state.Rng.StringSeed;
		state.AddModifierDebug(modifier);
		modifier.OnRunCreated(state);
		EndlessSettings settings = new(Spear, Shield, EndlessSettings.AllRewardFlags);
		foreach (Player player in state.Players)
		{
			for (int loop = 1; loop <= StartLoop; loop++)
			{
				await LoopRewards.GrantAsync(player, loop, settings);
			}
		}

		Log.Info($"[UnlimitedGameplayLab] injected loop {StartLoop}: relics=[{RelicSummary(state)}]");
	}

	private static async Task LogCombatAfterSetup(RunState state, CombatRoom room, int index)
	{
		await Frames.Wait(45);
		if (CombatManager.Instance.DebugOnlyGetState() is not { } combat)
		{
			return;
		}

		EndlessRunModifier? modifier = EndlessLoop.GetModifier(state);
		string enemies = string.Join(", ", combat.Enemies.Select(e => $"{e.Monster?.Id.Entry ?? "?"} {e.CurrentHp}/{e.MaxHp}"));
		Log.Info($"[UnlimitedGameplayLab] combat #{index} loop={modifier?.Loop ?? 0} act={state.CurrentActIndex} floor={state.ActFloor} {room.RoomType} hpx={modifier?.HpMultiplier ?? 1m} blockx={modifier?.ToughnessMultiplier ?? 1m} dmgx={modifier?.DamageMultiplier ?? 1m} enemies=[{enemies}]");
	}

	// ---- Architect -------------------------------------------------------------------------------------------------

	private static void AfterSetEventState(EventModel __instance)
	{
		try
		{
			// A run-settings snapshot is a run modifier; Neow must still offer the vanilla blessings, not "modifier" options.
			if (__instance is Neow neow && neow.Owner is { } neowOwner && LocalContext.IsMe(neowOwner) && !neow.IsFinished && neow.CurrentOptions.Count > 0)
			{
				string line = $"NEOW-OPTIONS modifiers={neowOwner.RunState.Modifiers.Count} description={neow.InitialDescription.LocEntryKey} options=[{string.Join(",", neow.CurrentOptions.Select(o => o.TextKey))}]";
				if (IsMp)
				{
					MpDriver.Info(line);
				}
				else
				{
					Log.Info($"[UnlimitedGameplayLab] {line}");
					bool vanilla = !neow.InitialDescription.LocEntryKey.Contains(".EVENT.", StringComparison.Ordinal) && neow.CurrentOptions.Count >= 2;
					if (neowOwner.RunState.Modifiers.Any(m => m is EndlessRunModifier) && !vanilla)
					{
						Log.Error("[UnlimitedGameplayLab] LAB-FAIL Neow treated the run settings snapshot as custom-run modifiers");
					}
				}
			}

			if (__instance is not TheArchitect || __instance.Owner is not { } owner || !LocalContext.IsMe(owner) || __instance.IsFinished || State is not { } state)
			{
				return;
			}

			// The page redrawn after the vote belongs to the loop being left, though the loop counter may already be up.
			int loops = EndlessLoop.CompletedLoops(state);
			if (EndlessLoop.IsTransitioning || ArchitectLoopsHandled.Contains(loops))
			{
				return;
			}

			EventOption? enter = __instance.CurrentOptions.FirstOrDefault(o => o.TextKey == "ENDLESS_MODE.enter");
			if (enter == null)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Architect page without the endless option (loops={loops}, options=[{string.Join(", ", __instance.CurrentOptions.Select(o => o.TextKey))}])");
				return;
			}

			ArchitectLoopsHandled.Add(loops);
			if (IsMp)
			{
				MpDriver.OnArchitectPage(enter, state, loops);
				TaskHelper.RunSafely(WatchLoopStart(state, loops));
				return;
			}

			if (loops >= MaxLoops)
			{
				Log.Info($"[UnlimitedGameplayLab] LAB-DONE reached the Architect after {loops} loops; relics=[{RelicSummary(state)}]");
				TaskHelper.RunSafely(QuitSoon(0));
				return;
			}

			Log.Info($"[UnlimitedGameplayLab] Architect reached at loop {loops}, choosing endless (options=[{string.Join(", ", __instance.CurrentOptions.Select(o => o.TextKey))}])");
			TaskHelper.RunSafely(ChooseSoon(enter, state, loops));
		}
		catch (Exception ex)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL architect hook: {ex}");
		}
	}

	private static async Task ChooseSoon(EventOption option, RunState state, int loopsBefore)
	{
		await Frames.Wait(30);
		await option.Chosen();
		await WatchLoopStart(state, loopsBefore);
	}

	private static async Task WatchLoopStart(RunState state, int loopsBefore)
	{
		for (int i = 0; i < 1500; i++)
		{
			await Frames.Wait(5);
			if (!EndlessLoop.IsTransitioning && EndlessLoop.CompletedLoops(state) == loopsBefore + 1 && state.CurrentRoom is { IsVictoryRoom: false })
			{
				LogLoopState(state);
				return;
			}
		}

		Log.Error($"[UnlimitedGameplayLab]{(IsMp ? $"[{Role}]" : "")} LAB-FAIL loop {loopsBefore + 1} did not start (transitioning={EndlessLoop.IsTransitioning}, loops={EndlessLoop.CompletedLoops(state)}, room={state.CurrentRoom?.GetType().Name})");
		await QuitSoon(3);
	}

	private static void LogLoopState(RunState state)
	{
		EndlessRunModifier? m = EndlessLoop.GetModifier(state);
		Player p = state.Players[0];
		string bag = string.Join(" ", new[] { RelicRarity.Common, RelicRarity.Uncommon, RelicRarity.Rare, RelicRarity.Shop }
			.Select(r => $"{r}={(p.RelicGrabBag.ToSerializable().RelicIdLists.TryGetValue(r, out var l) ? l.Count : 0)}"));
		Log.Info($"[UnlimitedGameplayLab]{(IsMp ? $"[{Role}]" : "")} LOOP-STARTED loop={m?.Loop} seed={state.Rng.StringSeed} original={m?.OriginalSeed} act={state.CurrentActIndex} " +
			$"acts=[{string.Join(",", state.Acts.Select(a => a.Id.Entry))}] room={state.CurrentRoom?.GetType().Name} neow={state.ExtraFields.StartedWithNeow} " +
			$"totalFloor={state.TotalFloor} floorsBefore={m?.FloorsBeforeLoop} winTime={RunManager.Instance.WinTime} players=[{string.Join("; ", state.Players.Select(x => $"{x.NetId} hp={x.Creature.CurrentHp}/{x.Creature.MaxHp} deck={x.Deck.Cards.Count} relics={x.Relics.Count} gold={x.Gold}"))}] bag[{bag}] relics=[{RelicSummary(state)}]");
	}

	private static string RelicSummary(RunState state) =>
		string.Join(", ", state.Players[0].Relics.Where(r => r is EndlessRelicBase).Select(r => $"{r.Id.Entry}x{r.StackCount}"));

	private static async Task QuitSoon(int code)
	{
		await Frames.Wait(30);
		Quit(code);
	}

	/// <summary>Same shutdown as AutoSlay's QuitGame: a bare Quit with cached text paragraphs alive hangs on exit.</summary>
	internal static void Quit(int code)
	{
		Log.Info($"[UnlimitedGameplayLab] quitting with exit code {code}");
		MegaCrit.Sts2.addons.mega_text.MegaLabel.DisposeCachedParagraph();
		MegaCrit.Sts2.addons.mega_text.MegaRichTextLabel.DisposeCachedParagraph();
		MegaCrit.Sts2.Core.Localization.Fonts.FontManager.ClearCache();
		NGame.Instance?.GetTree().Quit(code);
	}

	/// <summary>Every enemy max HP change, logged the moment it happens, so both peers' sequences can be compared.</summary>
	private static void AfterSetMaxHp(Creature __instance)
	{
		if (__instance.Side == MegaCrit.Sts2.Core.Combat.CombatSide.Enemy)
		{
			MpDriver.Info($"MAXHP {__instance.Monster?.Id.Entry ?? "?"} {__instance.MaxHp}");
		}
	}

	/// <summary>Keep AutoSlay from taking the victory branch while the lab still wants to loop.</summary>
	private static void HideArchitectRoomType(EventRoom __instance, ref RoomType __result)
	{
		if (__instance.IsVictoryRoom && State is { } state && EndlessLoop.CompletedLoops(state) < MaxLoops)
		{
			__result = RoomType.Unassigned;
		}
	}

	/// <summary>Vanilla AutoSlay waits for an empty visited-coords list; a loop can open on an ancient instead.</summary>
	private static bool WaitForNextAct(RunState runState, CancellationToken ct, ref Task __result)
	{
		__result = WaitForNextActAsync(runState, ct);
		return false;
	}

	private static async Task WaitForNextActAsync(RunState runState, CancellationToken ct)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(90);
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			AbstractRoom? room = runState.CurrentRoom;
			bool settled = !EndlessLoop.IsTransitioning && room != null && !room.IsVictoryRoom;
			if (settled && (runState.VisitedMapCoords.Count == 0 || room is EventRoom { CanonicalEvent: AncientEventModel }))
			{
				break;
			}

			if (DateTime.UtcNow > deadline)
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL next act never settled (room={room?.GetType().Name}, visited={runState.VisitedMapCoords.Count}, transitioning={EndlessLoop.IsTransitioning})");
				throw new TimeoutException("next act never settled");
			}

			await Task.Delay(100, ct);
		}

		if (runState.CurrentRoom is EventRoom { CanonicalEvent: AncientEventModel } && NMapScreen.Instance?.IsOpen != true)
		{
			Log.Info("[UnlimitedGameplayLab] loop opened on an ancient, playing it");
			await new EventRoomHandler().HandleAsync(new Rng(StringHelper.GetDeterministicHashCode(Seed + runState.TotalFloor)), ct);
		}
	}
}
