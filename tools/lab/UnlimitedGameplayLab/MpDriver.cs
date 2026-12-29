using System.Reflection;
using HarmonyLib;
using UnlimitedGameplay;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplayLab;

/// <summary>
/// Two local clients (--fastmp host/join), both running this driver. The host applies synchronized card upgrades and
/// direct Forge actions, jumps the party to the Architect, and both players vote for endless. Forge state is checked
/// after both loops. A Test Subject fight checks scaling (including revives) and pings before the party loops again.
/// The focused track also checks Mummified Hand and start-of-combat relic effects; the full track covers every
/// Forge path in live combat without changing combat hands. run_mplab.sh compares the two logs. No rest-site UI is automated.
/// </summary>
internal static class MpDriver
{
	private const int ForgePhase = 20;
	private const int FailurePhase = 90;
	private const ulong MummifiedSeed = 0x4D554C4C41424245UL;
	private static string _role = "host";
	private static bool IsHost => _role == "host";
	private static int _phase;
	private static ulong _phaseSince;
	private static ulong _phaseStarted;
	private static ulong _lastTick;
	private static bool _ready;
	private static bool _quitting;
	private static int _kills;
	private static bool _pingValidated;
	private static readonly List<(ulong PlayerId, string Text)> PingTexts = new();
	private static bool _mapPingLogged;
	private static Task? _casinoTask;
	private static bool _casinoDone;
	private static Task<bool>? _synergyTask;
	private static readonly bool FullForge = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_FULL_FORGE") == "1";
	private static readonly bool FullForgeCombat = System.Environment.GetEnvironmentVariable("ENDLESS_LAB_FULL_COMBAT") == "1";
	// The focused track carries six relics into combat because it temporarily replaces each combat hand.
	private static readonly string[] FocusedForgeRelics = ["BAG_OF_MARBLES", "HAPPY_FLOWER", "MUMMIFIED_HAND", "PHILOSOPHERS_STONE", "POCKETWATCH", "RED_MASK"];
	private static readonly string[] DiagnosticForgeRelics = (System.Environment.GetEnvironmentVariable("ENDLESS_LAB_FORGE_RELICS") ?? "")
		.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	private static bool HasDiagnosticTrack => DiagnosticForgeRelics.Length > 0;
	private static bool RequiresMummifiedTest => !FullForge && ForgePlan.Any(step => step.RelicId == "MUMMIFIED_HAND");
	private static readonly List<(string RelicId, int TargetLevel)> ForgePlan = new();
	private static readonly HashSet<string> ForgeObserved = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, string> ForgeCapCores = new(StringComparer.Ordinal);
	private static int _forgeRequested;
	private static bool _mummifiedRequested;
	private static bool _mummifiedObserved;

	public static string Role => _role;

	public static void Start(string role)
	{
		_role = role;
		_phaseSince = _phaseStarted = Time.GetTicksMsec();
		if (Engine.GetMainLoop() is SceneTree tree)
		{
			tree.ProcessFrame += OnFrame;
		}

		Info($"mp driver started; fullForgeTrack={FullForge} fullCombatTrack={FullForgeCombat} diagnosticRelics=[{string.Join(",", DiagnosticForgeRelics)}]; Forge coverage uses direct synchronized actions, not rest-site UI");
	}

	public static void Info(string text) => Log.Info($"[UnlimitedGameplayLab][{_role}] {text}");

	private static void Fail(string text)
	{
		if (_phase == FailurePhase || _quitting)
		{
			return;
		}

		Log.Error($"[UnlimitedGameplayLab][{_role}] LAB-FAIL {text}");
		Next(FailurePhase);
	}

	internal static void ForgeFailure(string text)
	{
		Info($"FORGE-FAIL {text}");
		Fail(text);
	}

	internal static void OnForgeAction(string relicId, int targetLevel)
	{
		if (_phase is 1 or 2 && RunManager.Instance.DebugOnlyGetState() is { } state)
		{
			// A client can receive the synchronized actions before its remote deck view reflects the upgrade.
			LogUpgradeStates(state);
			BuildForgePlan();
			if (_phase != FailurePhase)
			{
				Next(ForgePhase);
			}
		}

		string key = Key(relicId, targetLevel);
		if (!ForgeObserved.Add(key))
		{
			ForgeFailure($"duplicate synchronized Forge completion {key}");
			return;
		}

		_phaseSince = Time.GetTicksMsec();
		Info($"FORGE-ACK relic={relicId} target={targetLevel} observed={ForgeObserved.Count}");
	}

	internal static void OnMummifiedHandAction()
	{
		_mummifiedObserved = true;
		_phaseSince = Time.GetTicksMsec();
		Info("FORGE-MUMMIFIED-ACK mode=DIRECT_SYNCHRONIZED_COMBAT_RULE");
	}

	internal static void OnPlayerSpeech(string text, Creature speaker)
	{
		if (_phase is < 5 or > 6 || speaker.Player is not { } player)
		{
			return;
		}

		PingTexts.Add((player.NetId, text));
		Info($"PING-TEXT player={player.NetId} text={text}");
	}

	/// <summary>Both peers must use the host's settings snapshot, whatever their own config.json says.</summary>
	private static Task? _slotTask;

	/// <summary>
	/// Every peer runs each player's Slot Machine spins in the same order, as the rest-site synchronizer would (it runs
	/// OnSelect on all peers). The client's own config has slots off at another price, so matching logs prove the host's
	/// snapshot drives cost, spins and odds. The rare-card pick is stubbed to the first card on both peers.
	/// </summary>
	private static async Task SpinSlots(RunState state)
	{
		Harmony harmony = new("UnlimitedGameplayLab.MpSlots");
		harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen)), prefix: new HarmonyMethod(typeof(MpDriver), nameof(FirstCard)));
		try
		{
			RunSettings settings = RunSettings.For(state);
			foreach (Player player in state.Players.OrderBy(p => p.NetId))
			{
				SlotMachineRestSiteOption? slot = RestSiteOption.Generate(player).OfType<SlotMachineRestSiteOption>().SingleOrDefault();
				if (slot == null)
				{
					Fail($"player {player.NetId} was offered no Slot Machine");
					continue;
				}

				await PlayerCmd.GainGold(settings.SlotCost * settings.SlotSpins, player);
				for (int spin = 1; spin <= settings.SlotSpins + 1; spin++)
				{
					int gold = player.Gold;
					bool enabled = slot.IsEnabled;
					bool used = await slot.OnSelect();
					string result = enabled ? $"outcome={slot.LastOutcome} \"{slot.LastText}\"" : $"refused goldKept={player.Gold == gold}";
					Info($"SLOT-MP player={player.NetId} spin={spin}/{settings.SlotSpins} used={used} {result} gold={gold}->{player.Gold} hp={player.Creature.CurrentHp}/{player.Creature.MaxHp}");
				}

				Info($"SLOT-STATE player={player.NetId} gold={player.Gold} hp={player.Creature.CurrentHp}/{player.Creature.MaxHp} " +
					$"deck=[{string.Join(",", player.Deck.Cards.Select(c => c.Id.Entry + "+" + c.CurrentUpgradeLevel).Order())}] " +
					$"relics=[{string.Join(",", player.Relics.Select(r => r.Id.Entry))}] potions=[{string.Join(",", player.Potions.Select(p => p.Id.Entry))}]");

				// The shop's machine: the same purchase call the merchant synchronizer makes on every peer.
				SlotMachineShopEntry shop = new(player);
				await PlayerCmd.GainGold(settings.SlotCost * settings.SlotShopSpins, player);
				for (int spin = 1; spin <= settings.SlotShopSpins + 1; spin++)
				{
					int gold = player.Gold;
					bool ok = await shop.OnTryPurchaseUnsynchronized(null);
					Info($"SHOP-MP player={player.NetId} spin={spin}/{settings.SlotShopSpins} ok={ok} outcome={(ok ? shop.LastOutcome : null)} \"{(ok ? shop.LastText : "")}\" gold={gold}->{player.Gold} hp={player.Creature.CurrentHp}/{player.Creature.MaxHp}");
				}

				Info($"SHOP-STATE player={player.NetId} gold={player.Gold} hp={player.Creature.CurrentHp}/{player.Creature.MaxHp} " +
					$"deck=[{string.Join(",", player.Deck.Cards.Select(c => c.Id.Entry + "+" + c.CurrentUpgradeLevel).Order())}] " +
					$"relics=[{string.Join(",", player.Relics.Select(r => r.Id.Entry))}] potions=[{string.Join(",", player.Potions.Select(p => p.Id.Entry))}]");

				// The grand prize, forced on every peer: the tent once, then gold because it is already owned.
				SlotMachineShopEntry grand = new(player);
				await PlayerCmd.GainGold(settings.SlotCost * 2, player);
				SlotMachineRestSiteOption.ForcedOutcome = SlotMachineRestSiteOption.Outcome.GrandPrize;
				try
				{
					for (int spin = 1; spin <= Math.Min(2, settings.SlotShopSpins); spin++)
					{
						int gold = player.Gold;
						bool ok = await grand.OnTryPurchaseUnsynchronized(null);
						Info($"GRAND-MP player={player.NetId} spin={spin} ok={ok} tents={player.Relics.Count(r => r is MegaCrit.Sts2.Core.Models.Relics.MiniatureTent)} gold={gold}->{player.Gold} \"{grand.LastText}\"");
					}
				}
				finally
				{
					SlotMachineRestSiteOption.ForcedOutcome = null;
				}

				// Mastery: the same card upgraded to +12 derives the same cost, keywords and values on every peer.
				foreach (CardModel source in player.Deck.Cards.Where(c => MasteryRules.CanMaster(c)).GroupBy(c => c.Id).Select(g => g.First()).Take(3).ToList())
				{
					CardModel card = (CardModel)source.MutableClone();
					while (card.CurrentUpgradeLevel < 12 && card.IsUpgradable)
					{
						card.UpgradeInternal();
						card.FinalizeUpgradeInternal();
					}

					Info($"MASTERY-MP player={player.NetId} {card.Id.Entry}+{card.CurrentUpgradeLevel} cost={card.EnergyCost.GetWithModifiers(MegaCrit.Sts2.Core.Entities.Cards.CostModifiers.None)} " +
						$"kw=[{string.Join(",", card.Keywords.Order())}] vars=[{string.Join(",", card.DynamicVars.Select(v => v.Key + "=" + v.Value.BaseValue))}]");
				}
			}
		}
		catch (Exception ex)
		{
			Fail($"slot spins: {ex}");
		}
		finally
		{
			harmony.UnpatchAll("UnlimitedGameplayLab.MpSlots");
		}
	}

	/// <summary>
	/// Each peer plays its own Casino through the game's event synchronizer: two slot spins, one Gamble Upgrade (first
	/// upgradable card), then Leave. Every peer logs every player's results, so the two logs must match line for line.
	/// </summary>
	private static async Task PlayCasino(RunState state)
	{
		Harmony harmony = new("UnlimitedGameplayLab.MpCasino");
		harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen)), prefix: new HarmonyMethod(typeof(MpDriver), nameof(FirstCard)));
		harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForUpgrade)), prefix: new HarmonyMethod(typeof(MpDriver), nameof(FirstUpgradable)));
		try
		{
			await Frames.Wait(IsHost ? 90 : 150);
			Player me = LocalContext.GetMe(state)!;
			int goldBefore = me.Gold;
			RunSettings settings = RunSettings.For(state);
			foreach (string option in new[] { "SLOTS", "SLOTS", "GAMBLE", "LEAVE" })
			{
				if (LocalCasino() is not { } casino)
				{
					Fail("casino event vanished");
					return;
				}

				int index = casino.CurrentOptions.ToList().FindIndex(o => o.TextKey.EndsWith(".options." + option, StringComparison.Ordinal) && !o.IsLocked);
				if (index < 0)
				{
					Fail($"casino option {option} missing: [{string.Join(", ", casino.CurrentOptions.Select(o => o.TextKey))}]");
					return;
				}

				int pages = casino.Pages;
				RunManager.Instance.EventSynchronizer.ChooseLocalOption(index);
				for (int i = 0; i < 1200 && casino.Pages == pages; i++)
				{
					await Frames.Wait(1);
				}

				await Frames.Wait(30);
				Info($"CASINO-STEP {option} headline=\"{casino.LastHeadline}\" spins={casino.SpinsUsed} gambles={casino.GamblesUsed} finished={casino.IsFinished}");
			}

			Info($"CASINO-MP paid={3 * settings.CasinoCost} cost={settings.CasinoCost} spins={settings.CasinoSpins} gambles={settings.CasinoGambles} goldBefore={goldBefore} goldAfter={me.Gold}");
		}
		catch (Exception ex)
		{
			Fail($"casino failed: {ex}");
		}
		finally
		{
			// The patches stay: a teammate's card pick still has to resolve the same way on this peer.
			_casinoDone = true;
		}
	}

	private static bool CasinoFinished(Player player)
	{
		try
		{
			return RunManager.Instance!.EventSynchronizer.GetEventForPlayer(player) is { IsFinished: true };
		}
		catch (ArgumentOutOfRangeException)
		{
			return false;
		}
	}

	private static UnlimitedCasino? LocalCasino()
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

	private static bool FirstUpgradable(Player player, ref Task<IEnumerable<CardModel>> __result)
	{
		__result = Task.FromResult<IEnumerable<CardModel>>(player.Deck.Cards.Where(c => c.IsUpgradable).Take(1).ToList());
		return false;
	}

	private static bool FirstCard(IReadOnlyList<CardModel> cards, ref Task<CardModel?> __result)
	{
		__result = Task.FromResult(cards.FirstOrDefault());
		return false;
	}

	private static void LogRunSettings(RunState state)
	{
		RunSettings settings = RunSettings.For(state);
		Info($"RUN-SETTINGS snapshot={EndlessLoop.GetModifier(state) != null} {settings}");
		Info($"LOCAL-CONFIG {EndlessConfig.LocalRunSettings}");
		MethodInfo roll = AccessTools.Method(typeof(GambleRestSiteOption), "Roll", [typeof(CardModel), typeof(int)]);
		foreach (Player player in state.Players.OrderBy(p => p.NetId))
		{
			CardModel card = player.Deck.Cards[1];
			GambleRestSiteOption option = new(player);
			int value = (int)roll.Invoke(option, [card, settings.GambleWeightTotal])!;
			Info($"GAMBLE-PREVIEW player={player.NetId} card={card.Id.Entry} roll={value} outcome={GambleRestSiteOption.FromRoll(value, settings.GambleWeights)} upgrades={GambleRestSiteOption.UpgradesFor(GambleRestSiteOption.FromRoll(value, settings.GambleWeights), settings)} offered={settings.GambleAvailable}");
			Info($"FORGE-COST player={player.NetId} offered={settings.ForgeEnabled} cost={settings.ForgeGoldCost} gold={player.Gold} affordable={player.Gold >= settings.ForgeGoldCost} cardCap={card.MaxUpgradeLevel}");
		}
	}

	/// <summary>Double-click ping on a map point; every peer should play one voice line for it.</summary>
	private static void SendMapPing()
	{
		var points = typeof(MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen).GetField("_mapPointDictionary", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
			?.GetValue(MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance) as System.Collections.IDictionary;
		if (points == null || points.Count == 0)
		{
			Fail("no map points to ping");
			return;
		}

		MegaCrit.Sts2.Core.Map.MapCoord coord = points.Keys.Cast<MegaCrit.Sts2.Core.Map.MapCoord>().First();
		var sync = RunManager.Instance!.FlavorSynchronizer;
		var handlers = typeof(MegaCrit.Sts2.Core.Multiplayer.Game.FlavorSynchronizer).GetField("m_MapPingReceived", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(sync) as Delegate;
		var mode = RunManager.Instance.DebugOnlyGetState()?.GameMode;
		sync.SendMapPing(coord);
		Info($"sent map ping {coord} handlers={handlers?.GetInvocationList().Length ?? 0} mode={mode} visible={MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance?.Visible}");
	}

	private static void ValidatePingText()
	{
		_pingValidated = true;
		int speakers = PingTexts.Select(ping => ping.PlayerId).Distinct().Count();
		bool passed = PingTexts.Count >= 2 && speakers == 2 && PingTexts.All(ping => EndlessConfig.PingLines.Contains(ping.Text));
		Info($"PING-VALIDATION bubbles={PingTexts.Count} speakers={speakers} passed={passed}");
		if (!passed)
		{
			Fail($"ping dialogue was not a configured ping line on both peers: [{string.Join(", ", PingTexts)}]");
		}
	}

	private static void Next(int phase)
	{
		_phase = phase;
		_phaseSince = _phaseStarted = Time.GetTicksMsec();
	}

	private static bool Waited(ulong ms) => Time.GetTicksMsec() - _phaseSince >= ms;

	private static ulong PhaseTimeoutMs => _phase switch
	{
		0 => 120000UL,
		1 or 2 => 60000UL,
		ForgePhase => 60000UL,
		3 => 120000UL,
		4 or 5 => 90000UL,
		6 => 180000UL,
		7 or 8 or 9 => 120000UL,
		10 => 30000UL,
		_ => 60000UL
	};

	private static void OnFrame()
	{
		ulong now = Time.GetTicksMsec();
		if (_quitting || now - _lastTick < 500)
		{
			return;
		}

		_lastTick = now;
		try
		{
			Tick();
		}
		catch (Exception ex)
		{
			Fail($"tick: {ex}");
		}
	}

	private static void Send(string command)
	{
		RunState? state = RunManager.Instance.DebugOnlyGetState();
		Player? me = state == null ? null : LocalContext.GetMe(state);
		if (me == null)
		{
			Fail($"cannot send '{command}': no local player");
			return;
		}

		Info($"console: {command}");
		RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new ConsoleCmdGameAction(me, command, CombatManager.Instance.IsInProgress));
	}

	private static void RequestKillAll(RunState state)
	{
		if (LocalContext.GetMe(state) is not { } me)
		{
			Fail("cannot kill enemies without a local player");
			return;
		}

		Info("requesting awaited synchronized kill all");
		RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new LabKillAllAction(me));
	}

	private static void GoToArchitect()
	{
		if (RunManager.Instance.DebugOnlyGetState() is { } state && LocalContext.GetMe(state) is { } me)
		{
			Info("going to the Architect");
			RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new LabArchitectAction(me));
		}
		else
		{
			Fail("cannot go to the Architect without a local player");
		}
	}

	private static bool _ftuesOff;
	private static int _endTurnRound = -1;

	/// <summary>Both players end every turn, so the enemy side (Test Subject revives) gets to act.</summary>
	private static void EndTurnIfPossible(RunState state)
	{
		if (CombatManager.Instance.DebugOnlyGetState() is not { } combat
			|| RunManager.Instance.ActionQueueSynchronizer.CombatState != ActionSynchronizerCombatState.PlayPhase
			|| LocalContext.GetMe(state) is not { } me
			|| CombatManager.Instance.IsPlayerReadyToEndTurn(me)
			|| _endTurnRound == combat.RoundNumber)
		{
			return;
		}

		_endTurnRound = combat.RoundNumber;
		Send("block 999999");
		RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(me, me.PlayerCombatState?.TurnNumber ?? combat.RoundNumber));
	}

	private static void Tick()
	{
		if (_phase == FailurePhase)
		{
			if (Waited(2000))
			{
				Quit(1);
			}

			return;
		}

		ulong timeoutStarted = _phase == ForgePhase ? _phaseSince : _phaseStarted;
		if (_phase != 10 && Time.GetTicksMsec() - timeoutStarted >= PhaseTimeoutMs)
		{
			Fail($"timeout phase={_phase} elapsedMs={Time.GetTicksMsec() - timeoutStarted} limitMs={PhaseTimeoutMs} forgeObserved={ForgeObserved.Count}/{ForgePlan.Count} mummified={_mummifiedObserved}");
			return;
		}

		if (!_ftuesOff && SaveManager.Instance != null)
		{
			// A fresh profile's combat tutorial throws in headless mode and kills the combat turn loop.
			_ftuesOff = true;
			SaveManager.Instance.SetFtuesEnabled(false);
		}

		RunState? state = RunManager.Instance?.DebugOnlyGetState();
		if (state == null)
		{
			DriveLobby();
			return;
		}

		int loops = EndlessLoop.CompletedLoops(state);
		if (_casinoTask == null && state.CurrentRoom is MegaCrit.Sts2.Core.Rooms.EventRoom && LocalCasino() != null)
		{
			_casinoTask = PlayCasino(state);
		}

		switch (_phase)
		{
			case 0:
				Info($"run started: players={state.Players.Count} seed={state.Rng.StringSeed}");
				LogRunSettings(state);
				Next(1);
				break;
			case 1 when IsHost && Waited(6000):
				if (LocalContext.GetMe(state) is { } upgradingPlayer)
				{
					Info("requesting 300 synchronized deck-card upgrades");
					LabUpgradeAction action = new(upgradingPlayer, 0, 300);
					RunManager.Instance!.ActionQueueSynchronizer!.RequestEnqueue(action);
				}
				else
				{
					Fail("cannot upgrade without a local player");
				}
				Next(2);
				break;
			case 2 when state.Players.Any(p => p.Deck.Cards[0].CurrentUpgradeLevel >= 300) && Waited(1000):
				LogUpgradeStates(state);
				BuildForgePlan();
				Next(ForgePhase);
				break;
			case ForgePhase:
				DriveForge(state);
				break;
			case 1 or 2 or 3 when !IsHost && loops >= 1:
			case 3 when IsHost && loops >= 1 && !EndlessLoop.IsTransitioning && Waited(1000):
				LogForgeStates(state, "LOOP1", 1, validateAgainstCap: true);
				Next(4);
				break;
			case 4 when loops == 1 && !EndlessLoop.IsTransitioning && state.CurrentRoom is { IsVictoryRoom: false } && Waited(5000):
				if (FullForge && !FullForgeCombat)
				{
					if (IsHost)
					{
						GoToArchitect();
					}

					Next(9);
				}
				else
				{
					if (IsHost)
					{
						Send("fight TEST_SUBJECT_BOSS");
					}

					Next(5);
				}

				break;
			case 5 when CombatManager.Instance.IsInProgress
				&& RunManager.Instance!.ActionQueueSynchronizer.CombatState == ActionSynchronizerCombatState.PlayPhase
				&& Waited(4000)
				// Start-of-combat relic powers can reach a client a moment after PlayPhase; give them up to 8s more.
				&& (CombatStartEffectsPresent(state) || Waited(12000)):
				LogEnemies("fight start");
				LogCombatStates("fight-start", state);
				ValidateCombatStart(state);
				if (_phase == FailurePhase)
				{
					break;
				}

				_synergyTask ??= TeamSynergyMp.Run(state);
				if (!_synergyTask.IsCompleted)
				{
					break;
				}

				if (!_synergyTask.Result)
				{
					Fail("Team Synergy two-client exchange failed");
					break;
				}

				RunManager.Instance!.FlavorSynchronizer.SendEndTurnPing();
				Info("sent combat ping");
				Next(6);
				break;
			case 6 when Waited(FullForge ? 15000UL : 3000UL):
				if (!_pingValidated)
				{
					ValidatePingText();
					// After the combat ping's 1 s throttle (pings share it); checked once the message has arrived.
					if (IsHost)
					{
						SendMapPing();
					}
				}
				else if (!_mapPingLogged && Waited(2000))
				{
					_mapPingLogged = true;
					Info($"MAPPING-MP plays={MapPingSounds.Plays} sounds={MapPingSounds.Streams.Count}");
				}

				if (CombatManager.Instance.IsInProgress)
				{
					if (RequiresMummifiedTest && !_mummifiedObserved)
					{
						RequestMummifiedTest(state);
						_phaseSince = Time.GetTicksMsec();
						break;
					}

					LogEnemies($"before kill {_kills + 1}");
					LogCombatStates($"before-kill-{_kills + 1}", state);
					if (IsHost && _kills < 8 && CombatManager.Instance.DebugOnlyGetState()?.Enemies.Any(e => e.IsAlive) == true)
					{
						_kills++;
						RequestKillAll(state);
					}

					EndTurnIfPossible(state);
					_phaseSince = Time.GetTicksMsec();
				}
				else
				{
					Info("combat over");
					Next(7);
				}

				break;
			case 7 when IsHost && Waited(4000):
				// Every player enters the Casino (networked console command), plays it, then the run goes on to the Architect.
				Send("event " + UnlimitedCasino.Key);
				Next(11);
				break;
			case 11 when _casinoDone && Waited(5000) && state.Players.All(p => CasinoFinished(p)):
				GoToArchitect();
				Next(9);
				break;
			case 7 or 8 or 9 when loops >= 2 && !EndlessLoop.IsTransitioning && state.CurrentRoom is { IsVictoryRoom: false }:
				if (_slotTask == null)
				{
				LogForgeStates(state, "LOOP2", 2, validateAgainstCap: true);
				Info($"FORGE-VALIDATION directSynchronizedAction=True restSiteUiTested=False mummifiedDirectCombatRule={_mummifiedObserved} fullForgeTrack={FullForge} relics={ForgePlan.Select(step => step.RelicId).Distinct().Count()} levels={ForgePlan.Count} players={state.Players.Count} persistenceLoops=2 passed={!RequiresMummifiedTest || _mummifiedObserved}");
					_slotTask = SpinSlots(state);
					break;
				}

				if (!_slotTask.IsCompleted)
				{
					break;
				}

				Info($"LAB-DONE loops={loops}");
				Next(10);
				break;
			case 10 when Waited(8000):
				Quit(0);
				break;
		}
	}

	private static void BuildForgePlan()
	{
		ForgePlan.Clear();
		IEnumerable<string> relicIds = HasDiagnosticTrack
			? DiagnosticForgeRelics
			: FullForge
				? ModelDb.AllRelics
					.Where(relic => relic is not DeprecatedRelic && !relic.IsMock && RelicForgeState.GetMaxLevel(relic) > 0)
					.Select(relic => relic.Id.Entry)
					.OrderBy(id => id, StringComparer.Ordinal)
				: FocusedForgeRelics;
		foreach (string relicId in relicIds)
		{
			RelicModel relic = ModelDb.GetById<RelicModel>(new ModelId("RELIC", relicId));
			int cap = RelicForgeState.GetMaxLevel(relic);
			if (cap <= 0)
			{
				ForgeFailure($"tracked relic {relicId} has no Forge path");
				return;
			}

			for (int level = 1; level <= cap; level++)
			{
				ForgePlan.Add((relicId, level));
			}
		}

		if (ForgePlan.Count == 0)
		{
			ForgeFailure("no Forge-eligible relic paths were discovered");
			return;
		}

		Info($"FORGE-PLAN mode=DIRECT_SYNCHRONIZED_ACTION restSiteUiTested=False steps={ForgePlan.Count} relics=[{string.Join(",", ForgePlan.GroupBy(step => step.RelicId).Select(group => $"{group.Key}:{group.Max(step => step.TargetLevel)}"))}]");
	}

	private static void DriveForge(RunState state)
	{
		if (ForgeObserved.Count == ForgePlan.Count && Waited(1000))
		{
			LogForgeStates(state, "CAP", 0, validateAgainstCap: false);
			Info($"FORGE-VALIDATION point=CAP directSynchronizedAction=True restSiteUiTested=False steps={ForgePlan.Count} passed=True");
			if (IsHost)
			{
				GoToArchitect();
			}

			Next(3);
			return;
		}

		if (!IsHost || _forgeRequested >= ForgePlan.Count || ForgeObserved.Count != _forgeRequested || !Waited(500))
		{
			return;
		}

		if (LocalContext.GetMe(state) is not { } me)
		{
			Fail("cannot Forge without a local player");
			return;
		}

		(string relicId, int targetLevel) = ForgePlan[_forgeRequested];
		_forgeRequested++;
		_phaseSince = Time.GetTicksMsec();
		Info($"requesting direct synchronized Forge relic={relicId} target={targetLevel}");
		RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new LabForgeAction(me, relicId, targetLevel));
	}

	private static string Key(string relicId, int targetLevel) => $"{relicId}:{targetLevel}";

	private static void LogForgeStates(RunState state, string point, int loops, bool validateAgainstCap)
	{
		Dictionary<string, string> current = new(StringComparer.Ordinal);
		foreach (string relicId in ForgePlan.Select(step => step.RelicId).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal))
		{
			foreach (Player player in state.Players.OrderBy(player => player.NetId))
			{
				RelicModel relic = player.Relics.FirstOrDefault(candidate => candidate.Id.Entry == relicId)
					?? throw new InvalidOperationException($"{point}: player {player.NetId} lost {relicId}");
				string fingerprint = LabForgeAction.Fingerprint(relic);
				Info($"FORGE-SNAPSHOT point={point} loop={loops} relic={relicId} player={player.NetId} {fingerprint}");
				string key = $"{player.NetId}:{relicId}";
				string core = LabForgeAction.CoreFingerprint(relic);
				current[key] = core;
				if (point == "CAP")
				{
					int expectedCap = ForgePlan.Where(step => step.RelicId == relicId).Max(step => step.TargetLevel);
					if (RelicForgeState.GetLevel(relic) != expectedCap || RelicForgeState.CanForge(relic))
					{
						throw new InvalidOperationException($"CAP: {relicId} player {player.NetId} is not at cap {expectedCap}");
					}
				}
			}
		}

		if (point == "CAP")
		{
			ForgeCapCores.Clear();
			foreach ((string key, string core) in current)
			{
				ForgeCapCores[key] = core;
			}
		}
		else if (validateAgainstCap)
		{
			foreach ((string key, string capCore) in ForgeCapCores)
			{
				if (!current.TryGetValue(key, out string? core) || core != capCore)
				{
					ForgeFailure($"{point}: Forge persistence mismatch {key}: cap=[{capCore}] current=[{core}]");
					return;
				}
			}

			Info($"FORGE-PERSISTENCE point={point} loop={loops} players={state.Players.Count} relics={ForgePlan.Select(step => step.RelicId).Distinct().Count()} passed=True");
		}
	}

	private static void RequestMummifiedTest(RunState state)
	{
		if (!IsHost || _mummifiedRequested)
		{
			return;
		}

		if (LocalContext.GetMe(state) is not { } me)
		{
			Fail("cannot test Mummified Hand without a local player");
			return;
		}

		_mummifiedRequested = true;
		Info($"requesting direct synchronized Mummified Hand combat-rule test seed={MummifiedSeed}; no card-play or UI is simulated");
		RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new LabMummifiedHandAction(me, MummifiedSeed));
	}

	private static void Quit(int code)
	{
		if (_quitting)
		{
			return;
		}

		_quitting = true;
		LabDriver.Quit(code);
	}

	private static void LogUpgradeStates(RunState state)
	{
		foreach (Player player in state.Players)
		{
			Info($"UPGRADED-CARD player={player.NetId} card={UpgradeStress.Fingerprint(player.Deck.Cards[0])}");
		}
	}

	private static void LogEnemies(string label)
	{
		if (CombatManager.Instance.DebugOnlyGetState() is not { } combat || RunManager.Instance.DebugOnlyGetState() is not { } state)
		{
			return;
		}

		EndlessRunModifier? m = EndlessLoop.GetModifier(state);
		Info($"ENEMIES {label} loop={m?.Loop ?? 0} hpx={m?.HpMultiplier ?? 1m} [{string.Join(", ", combat.Enemies.Select(e => $"{e.Monster?.Id.Entry} {e.CurrentHp}/{e.MaxHp} alive={e.IsAlive}"))}]");
	}

	/// <summary>True once every living enemy shows the start-of-combat effects the tracked Forge relics expect.</summary>
	private static bool CombatStartEffectsPresent(RunState state)
	{
		if (CombatManager.Instance.DebugOnlyGetState() is not { } combat)
		{
			return false;
		}

		HashSet<string> tracked = ForgePlan.Select(step => step.RelicId).ToHashSet(StringComparer.Ordinal);
		bool needDebuffs = tracked.Contains("BAG_OF_MARBLES") || tracked.Contains("RED_MASK");
		bool checkStone = tracked.Contains("PHILOSOPHERS_STONE");
		List<Creature> enemies = combat.Enemies.Where(enemy => enemy.IsAlive).ToList();
		return enemies.Count > 0 && enemies.All(enemy =>
			(!needDebuffs || (enemy.GetPowerAmount<WeakPower>() > 0 && enemy.GetPowerAmount<VulnerablePower>() > 0))
			&& (!checkStone || enemy.GetPowerAmount<StrengthPower>() == 0));
	}

	private static void ValidateCombatStart(RunState state)
	{
		if (CombatManager.Instance.DebugOnlyGetState() is not { } combat)
		{
			Fail("cannot validate start-of-combat relics without a combat state");
			return;
		}

		HashSet<string> tracked = ForgePlan.Select(step => step.RelicId).ToHashSet(StringComparer.Ordinal);
		bool checkStone = tracked.Contains("PHILOSOPHERS_STONE");
		bool checkMarbles = tracked.Contains("BAG_OF_MARBLES");
		bool checkMask = tracked.Contains("RED_MASK");
		List<Creature> enemies = combat.Enemies.Where(enemy => enemy.IsAlive).ToList();
		if (enemies.Count == 0)
		{
			Fail("cannot validate start-of-combat relics without a living initial enemy");
			return;
		}

		foreach (Creature enemy in enemies)
		{
			int strength = enemy.GetPowerAmount<StrengthPower>();
			int weak = enemy.GetPowerAmount<WeakPower>();
			int vulnerable = enemy.GetPowerAmount<VulnerablePower>();
			bool stonePassed = !checkStone || strength == 0;
			bool marblesPassed = !checkMarbles || (weak > 0 && vulnerable > 0);
			bool maskPassed = !checkMask || (weak > 0 && vulnerable > 0);
			bool passed = stonePassed && marblesPassed && maskPassed;
			Info($"FORGE-COMBAT-START enemy={enemy.Monster?.Id.Entry} strength={strength} weak={weak} vulnerable={vulnerable} stone={stonePassed} marbles={marblesPassed} redMask={maskPassed} passed={passed}");
			if (!passed)
			{
				Fail($"start-of-combat relic assertion failed for {enemy.Monster?.Id.Entry}: strength={strength} weak={weak} vulnerable={vulnerable}");
			}
		}
	}

	private static void LogCombatStates(string point, RunState state)
	{
		foreach (Player player in state.Players.OrderBy(player => player.NetId))
		{
			string hand = string.Join(",", PileType.Hand.GetPile(player).Cards.Select(card => $"{card.Id.Entry}+{card.CurrentUpgradeLevel}"));
			string draw = string.Join(",", PileType.Draw.GetPile(player).Cards.Select(card => $"{card.Id.Entry}+{card.CurrentUpgradeLevel}"));
			Info($"COMBAT-STATE point={point} player={player.NetId} energy={player.PlayerCombatState?.Energy} hand=[{hand}] draw=[{draw}]");
		}
	}

	/// <summary>Scenarios with their own driver: only readies up in the lobby.</summary>
	internal static void DriveLobbyFor(string role)
	{
		_role = role;
		DriveLobby();
	}

	private static void DriveLobby()
	{
		if (_ready || (Engine.GetMainLoop() as SceneTree)?.Root is not { } root || FindNode<NCharacterSelectScreen>(root) is not { Lobby: { } lobby })
		{
			return;
		}

		if (IsHost)
		{
			if (lobby.Players.Count >= 2 && lobby.Players.All(p => p.id == lobby.LocalPlayer.id || p.isReady))
			{
				lobby.SetReady(true);
				_ready = true;
				Info($"host ready with {lobby.Players.Count} players");
			}
		}
		else
		{
			lobby.SetReady(true);
			_ready = true;
			Info("client ready");
		}
	}

	/// <summary>Architect page shown: vote (the client a few seconds after the host, to exercise the waiting page).</summary>
	public static void OnArchitectPage(EventOption enter, RunState state, int loops)
	{
		TaskHelper.RunSafely(VoteLater(enter, state, loops));
	}

	private static async Task VoteLater(EventOption enter, RunState state, int loops)
	{
		await Frames.Wait(IsHost ? 60 : 300);
		Info($"voting endless at loop {loops}");
		await enter.Chosen();
		EventModel? local = RunManager.Instance.EventSynchronizer.GetLocalEvent();
		Info($"after vote page=[{string.Join(", ", local?.CurrentOptions.Select(o => $"{o.TextKey}{(o.IsLocked ? "(locked)" : "")}") ?? [])}]");
	}

	private static T? FindNode<T>(Node node) where T : Node
	{
		if (node is T match)
		{
			return match;
		}

		foreach (Node child in node.GetChildren())
		{
			if (FindNode<T>(child) is { } found)
			{
				return found;
			}
		}

		return null;
	}
}
