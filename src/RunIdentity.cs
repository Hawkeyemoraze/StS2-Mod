using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

/// <summary>The context in which a display snapshot was produced. Turn is informational, not part of context equality.</summary>
internal readonly record struct RunIdentity(string RunSeed, int Loop, RunLocation Location, int CumulativeFloor, int CombatId, int Turn)
{
	internal static RunIdentity Capture(RunState state, Player player)
	{
		EndlessRunModifier? modifier = EndlessLoop.GetModifier(state);
		return new RunIdentity(
			state.Rng.StringSeed ?? string.Empty,
			EndlessLoop.CompletedLoops(state),
			state.RunLocation,
			(modifier?.FloorsBeforeLoop ?? 0) + state.TotalFloor,
			CombatManager.Instance.CurrentCombatId?.Value ?? -1,
			player.PlayerCombatState?.TurnNumber ?? 0);
	}

	internal readonly bool SameContext(RunIdentity other) =>
		RunSeed == other.RunSeed && Loop == other.Loop && Location == other.Location
		&& CumulativeFloor == other.CumulativeFloor && CombatId == other.CombatId;

	internal readonly void Write(PacketWriter writer)
	{
		TeamSynergyWire.WriteString(writer, RunSeed ?? string.Empty, ModProtocol.MaxRunSeedBytes);
		writer.WriteInt(Loop);
		writer.Write(Location);
		writer.WriteInt(CumulativeFloor);
		writer.WriteInt(CombatId);
		writer.WriteInt(Turn);
	}

	internal static RunIdentity Read(PacketReader reader) => new(
		TeamSynergyWire.ReadString(reader, ModProtocol.MaxRunSeedBytes),
		reader.ReadInt(),
		reader.Read<RunLocation>(),
		reader.ReadInt(),
		reader.ReadInt(),
		reader.ReadInt());
}
