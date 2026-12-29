using System.Globalization;
using UnlimitedGameplay;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace UnlimitedGameplayLab;

/// <summary>Lab only: every peer jumps to the last act and walks into the Architect exactly like after the final boss.</summary>
public sealed class LabArchitectAction : GameAction
{
	private readonly Player _player;

	public LabArchitectAction(Player player) => _player = player;

	public override ulong OwnerId => _player.NetId;

	public override GameActionType ActionType => GameActionType.NonCombat;

	protected override Task ExecuteAction()
	{
		TaskHelper.RunSafely(Go());
		return Task.CompletedTask;
	}

	private static async Task Go()
	{
		RunManager manager = RunManager.Instance;
		RunState state = manager.DebugOnlyGetState()!;
		int last = state.Acts.Count - 1;
		if (state.CurrentActIndex != last)
		{
			await manager.EnterAct(last);
		}

		await manager.EnterNextAct();
	}

	public override INetAction ToNetAction() => new NetLabArchitectAction();
}

public struct NetLabArchitectAction : INetAction, IPacketSerializable
{
	public GameAction ToGameAction(Player player) => new LabArchitectAction(player);

	public void Serialize(PacketWriter writer) => writer.WriteInt(0);

	public void Deserialize(PacketReader reader) => reader.ReadInt();
}


/// <summary>Lab only: repeatedly upgrades a real deck card through the synchronized action queue.</summary>
public sealed class LabUpgradeAction : GameAction
{
	private readonly Player _player;
	private readonly int _deckIndex;
	private readonly int _levels;

	public LabUpgradeAction(Player player, int deckIndex, int levels)
	{
		_player = player;
		_deckIndex = deckIndex;
		_levels = levels;
	}

	public override ulong OwnerId => _player.NetId;

	public override GameActionType ActionType => GameActionType.NonCombat;

	protected override Task ExecuteAction()
	{
		CardModel card = _player.Deck.Cards[_deckIndex];
		for (int i = 0; i < _levels; i++)
		{
			CardCmd.Upgrade(card, CardPreviewStyle.None);
		}

		MpDriver.Info($"UPGRADE-ACTION player={_player.NetId} index={_deckIndex} requested={_levels} card={UpgradeStress.Fingerprint(card)}");
		return Task.CompletedTask;
	}

	public override INetAction ToNetAction() => new NetLabUpgradeAction { DeckIndex = _deckIndex, Levels = _levels };
}

public struct NetLabUpgradeAction : INetAction, IPacketSerializable
{
	public int DeckIndex;
	public int Levels;

	public GameAction ToGameAction(Player player) => new LabUpgradeAction(player, DeckIndex, Levels);

	public void Serialize(PacketWriter writer)
	{
		writer.WriteInt(DeckIndex, 32);
		writer.WriteInt(Levels, 32);
	}

	public void Deserialize(PacketReader reader)
	{
		DeckIndex = reader.ReadInt(32);
		Levels = reader.ReadInt(32);
	}
}


/// <summary>
/// Lab only: gives each player the same deterministic relic when necessary, then applies exactly one real Forge.
/// This deliberately tests the synchronized action path, not the rest-site relic-selection UI.
/// </summary>
public sealed class LabForgeAction : GameAction
{
	private readonly Player _player;
	private readonly string _relicId;
	private readonly int _targetLevel;

	public LabForgeAction(Player player, string relicId, int targetLevel)
	{
		_player = player;
		_relicId = relicId;
		_targetLevel = targetLevel;
	}

	public override ulong OwnerId => _player.NetId;

	public override GameActionType ActionType => GameActionType.NonCombat;

	protected override async Task ExecuteAction()
	{
		try
		{
			RunState state = RunManager.Instance.DebugOnlyGetState()
				?? throw new InvalidOperationException("Forge action has no run state.");
			foreach (Player player in state.Players.OrderBy(player => player.NetId))
			{
				RelicModel? relic = player.Relics.FirstOrDefault(candidate => candidate.Id.Entry == _relicId);
				if (relic == null)
				{
					RelicModel canonical = ModelDb.GetByIdOrNull<RelicModel>(new ModelId("RELIC", _relicId))
						?? throw new InvalidOperationException($"Unknown Forge relic {_relicId}.");
					relic = await RelicCmd.Obtain(canonical.ToMutable(), player);
				}

				if (!ReferenceEquals(relic.Owner, player))
				{
					throw new InvalidOperationException($"{_relicId} is not owned by player {player.NetId}.");
				}

				int before = RelicForgeState.GetLevel(relic);
				if (before != _targetLevel - 1 || !RelicForgeState.CanForge(relic))
				{
					throw new InvalidOperationException($"{_relicId} cannot reach target {_targetLevel} from level {before}.");
				}

				RelicForgeState.Forge(relic);
				if (RelicForgeState.GetLevel(relic) != _targetLevel)
				{
					throw new InvalidOperationException($"{_relicId} Forge did not reach target {_targetLevel}.");
				}

				MpDriver.Info($"FORGE-ACTION mode=DIRECT_SYNCHRONIZED_ACTION relic={_relicId} target={_targetLevel} player={player.NetId} {Fingerprint(relic)}");
			}

			MpDriver.OnForgeAction(_relicId, _targetLevel);
		}
		catch (Exception ex)
		{
			MpDriver.ForgeFailure($"action relic={_relicId} target={_targetLevel}: {ex}");
		}
	}

	public override INetAction ToNetAction() => new NetLabForgeAction { RelicId = _relicId, TargetLevel = _targetLevel };

	/// <summary>Level, mechanics, save data, and a packet/save round-trip that must survive unchanged.</summary>
	public static string Fingerprint(RelicModel relic)
	{
		string core = CoreFingerprint(relic);
		SerializableRelic save = relic.ToSerializable();
		string serialized = Serialize(save);
		PacketReader reader = new();
		reader.Reset(Convert.FromBase64String(serialized));
		SerializableRelic networkSave = reader.Read<SerializableRelic>();
		RelicModel restored = RelicModel.FromSerializable(networkSave);
		string restoredCore = CoreFingerprint(restored);
		string restoredSerialized = Serialize(restored.ToSerializable());
		if (core != restoredCore || serialized != restoredSerialized)
		{
			throw new InvalidOperationException($"{relic.Id.Entry} serialization mismatch: core=[{core}] restored=[{restoredCore}] stateEqual={serialized == restoredSerialized}");
		}

		return $"{core} state={serialized} roundtrip=match";
	}

	/// <summary>The Forge-owned portion used for persistence checks; unrelated combat saved properties may change.</summary>
	public static string CoreFingerprint(RelicModel relic)
	{
		SerializableRelic save = relic.ToSerializable();
		string vars = string.Join(",", relic.DynamicVars.Values
			.OrderBy(variable => variable.Name, StringComparer.Ordinal)
			.Select(variable => $"{variable.Name}={variable.BaseValue.ToString(CultureInfo.InvariantCulture)}"));
		return $"level={RelicForgeState.GetLevel(relic)} cap={RelicForgeState.GetMaxLevel(relic)} canForge={RelicForgeState.CanForge(relic)} vars=[{vars}] saveLevel={RelicForgeState.ReadSave(save)}";
	}

	private static string Serialize(SerializableRelic save)
	{
		PacketWriter writer = new();
		writer.Write(save);
		writer.ZeroByteRemainder();
		return Convert.ToBase64String(writer.Buffer.Take(writer.BytePosition).ToArray());
	}
}

public struct NetLabForgeAction : INetAction, IPacketSerializable
{
	public string RelicId;
	public int TargetLevel;

	public GameAction ToGameAction(Player player) => new LabForgeAction(player, RelicId, TargetLevel);

	public void Serialize(PacketWriter writer)
	{
		writer.WriteString(RelicId);
		writer.WriteInt(TargetLevel, 32);
	}

	public void Deserialize(PacketReader reader)
	{
		RelicId = reader.ReadString();
		TargetLevel = reader.ReadInt(32);
	}
}


/// <summary>
/// Lab only: invokes the upgraded Mummified Hand rule in a real combat with a temporary three-card hand and seeded
/// combat-selection RNG. It is not a card-play/UI test; both hand and RNG are restored before combat resumes.
/// </summary>
public sealed class LabMummifiedHandAction : GameAction
{
	private readonly Player _player;
	private readonly ulong _seed;

	public LabMummifiedHandAction(Player player, ulong seed)
	{
		_player = player;
		_seed = seed;
	}

	public override ulong OwnerId => _player.NetId;

	public override GameActionType ActionType => GameActionType.Combat;

	protected override Task ExecuteAction()
	{
		try
		{
			RunState state = RunManager.Instance.DebugOnlyGetState()
				?? throw new InvalidOperationException("Mummified Hand action has no run state.");
			if (!CombatManager.Instance.IsInProgress)
			{
				throw new InvalidOperationException("Mummified Hand action requires an active combat.");
			}

			foreach (Player player in state.Players.OrderBy(player => player.NetId))
			{
				TestPlayer(state, player);
			}

			MpDriver.OnMummifiedHandAction();
		}
		catch (Exception ex)
		{
			MpDriver.ForgeFailure($"Mummified Hand combat action: {ex}");
		}

		return Task.CompletedTask;
	}

	private void TestPlayer(RunState state, Player player)
	{
		MummifiedHand relic = player.Relics.OfType<MummifiedHand>().FirstOrDefault()
			?? throw new InvalidOperationException($"Player {player.NetId} has no Mummified Hand.");
		if (RelicForgeState.GetLevel(relic) != 1)
		{
			throw new InvalidOperationException($"Player {player.NetId} Mummified Hand is not at Forge level 1.");
		}

		CardPile hand = player.PlayerCombatState?.Hand
			?? throw new InvalidOperationException($"Player {player.NetId} has no combat hand.");
		List<CardModel> originalHand = hand.Cards.ToList();
		List<CardModel> testCards = new();
		SerializableRng originalRng = state.Rng.CombatCardSelection.ToSerializable();
		bool rngRestored = false;
		bool handRestored = false;
		try
		{
			hand.Clear(silent: true);
			for (int i = 0; i < 3; i++)
			{
				CardModel card = ModelDb.Card<StrikeIronclad>().ToMutable();
				card.Owner = player;
				hand.AddInternal(card, silent: true);
				testCards.Add(card);
			}

			if (testCards.Any(card => !card.CostsEnergyOrStars(includeGlobalModifiers: true)))
			{
				throw new InvalidOperationException("The controlled hand did not start with three positive-cost cards.");
			}

			CardModel power = ModelDb.Card<Inflame>().ToMutable();
			power.Owner = player;
			CardPlay cardPlay = new()
			{
				Card = power,
				Player = player,
				Target = null,
				ResultPile = PileType.Discard,
				Resources = new ResourceInfo { EnergySpent = 0, EnergyValue = 1, StarsSpent = 0, StarValue = 0 },
				IsAutoPlay = true,
				PlayIndex = 0,
				PlayCount = 1
			};

			state.Rng.MockRng(RunRngType.CombatCardSelection, _seed);
			RelicForgeRules.MummifiedHandAfterCardPlayed(relic, cardPlay);
			int[] freeSlots = testCards.Select((card, index) => (card, index))
				.Where(item => !item.card.CostsEnergyOrStars(includeGlobalModifiers: true))
				.Select(item => item.index)
				.ToArray();
			string costs = string.Join(",", testCards.Select(card => card.EnergyCost.GetWithModifiers(CostModifiers.All)
				.ToString(CultureInfo.InvariantCulture)));
			bool passed = freeSlots.Length == 2 && freeSlots.Distinct().Count() == 2;
			MpDriver.Info($"FORGE-MUMMIFIED mode=DIRECT_SYNCHRONIZED_COMBAT_RULE player={player.NetId} seed={_seed} handSize={testCards.Count} costs=[{costs}] freeSlots=[{string.Join(",", freeSlots)}] targets={freeSlots.Length} distinct={freeSlots.Distinct().Count() == freeSlots.Length} passed={passed}");
			if (!passed)
			{
				throw new InvalidOperationException($"Expected two distinct free targets, got [{string.Join(",", freeSlots)}].");
			}
		}
		finally
		{
			state.Rng.CombatCardSelection.LoadFromSerializable(originalRng);
			rngRestored = state.Rng.CombatCardSelection.ToSerializable().Equals(originalRng);
			foreach (CardModel card in testCards.Where(hand.Cards.Contains).ToList())
			{
				hand.RemoveInternal(card, silent: true);
			}

			foreach (CardModel card in originalHand)
			{
				if (!hand.Cards.Contains(card))
				{
					hand.AddInternal(card, silent: true);
				}
			}

			handRestored = hand.Cards.SequenceEqual(originalHand);
		}

		if (!rngRestored || !handRestored)
		{
			throw new InvalidOperationException($"Combat cleanup failed: rngRestored={rngRestored} handRestored={handRestored}.");
		}

		MpDriver.Info($"FORGE-MUMMIFIED-CLEANUP player={player.NetId} rngRestored={rngRestored} handRestored={handRestored}");
	}

	public override INetAction ToNetAction() => new NetLabMummifiedHandAction { Seed = _seed };
}

public struct NetLabMummifiedHandAction : INetAction, IPacketSerializable
{
	public ulong Seed;

	public GameAction ToGameAction(Player player) => new LabMummifiedHandAction(player, Seed);

	public void Serialize(PacketWriter writer) => writer.WriteULong(Seed, 64);

	public void Deserialize(PacketReader reader) => Seed = reader.ReadULong(64);
}


/// <summary>
/// Lab only: the native kill console command starts DoKill without returning its task, which lets the synchronized
/// action finish before asynchronous death hooks. This equivalent action awaits every kill and the win-condition check.
/// </summary>
public sealed class LabKillAllAction : GameAction
{
	private readonly Player _player;

	public LabKillAllAction(Player player) => _player = player;

	public override ulong OwnerId => _player.NetId;

	public override GameActionType ActionType => GameActionType.CombatPlayPhaseOnly;

	protected override async Task ExecuteAction()
	{
		try
		{
			var combat = CombatManager.Instance.DebugOnlyGetState()
				?? throw new InvalidOperationException("Kill-all action requires an active combat.");
			foreach (var enemy in combat.Enemies.ToList())
			{
				await CreatureCmd.Kill(enemy);
			}

			await CombatManager.Instance.CheckWinCondition();
		}
		catch (Exception ex)
		{
			MpDriver.ForgeFailure($"awaited kill-all action: {ex}");
		}
	}

	public override INetAction ToNetAction() => new NetLabKillAllAction();
}

public struct NetLabKillAllAction : INetAction, IPacketSerializable
{
	public GameAction ToGameAction(Player player) => new LabKillAllAction(player);

	public void Serialize(PacketWriter writer) => writer.WriteInt(0);

	public void Deserialize(PacketReader reader) => reader.ReadInt();
}
