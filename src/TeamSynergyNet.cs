using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

internal sealed class TeamSynergySnapshotMessage : INetMessage, IPacketSerializable, IRunLocationTargetedMessage
{
	public TeamSynergySnapshot? Data { get; set; }
	public bool ShouldBroadcast => true;
	public NetTransferMode Mode => NetTransferMode.Reliable;
	public LogLevel LogLevel => LogLevel.VeryDebug;
	public bool ShouldBuffer => true;
	public RunLocation Location => Data?.Identity.Location ?? default;

	public void Serialize(PacketWriter writer)
	{
		TeamSynergySnapshot data = Data ?? throw new InvalidDataException("Cannot send an empty synergy message.");
		writer.WriteByte(data.Protocol);
		writer.WriteByte(data.Schema);
		writer.WriteULong(data.OwnerId);
		data.Identity.Write(writer);
		writer.WriteUInt(data.Revision);
		writer.WriteByte((byte)data.Mode);
		writer.WriteByte((byte)data.Entries.Count);
		foreach (TeamSynergyCardEntry entry in data.Entries)
		{
			TeamSynergyWire.WriteString(writer, entry.ModelId, ModProtocol.MaxModelIdBytes);
			writer.WriteByte((byte)entry.Pile);
			writer.WriteUShort((ushort)entry.PileIndex);
			writer.WriteInt(entry.UpgradeLevel);
			writer.WriteBool(entry.ShowCost);
			writer.WriteBool(entry.CostsX);
			writer.WriteInt(entry.Cost);
			TeamSynergyWire.WriteString(writer, entry.Title, ModProtocol.MaxTitleBytes);
			TeamSynergyWire.WriteString(writer, entry.Description, ModProtocol.MaxDescriptionBytes);
		}
	}

	public void Deserialize(PacketReader reader)
	{
		TeamSynergySnapshot data = new()
		{
			Protocol = reader.ReadByte(),
			Schema = reader.ReadByte(),
			OwnerId = reader.ReadULong(),
			Identity = RunIdentity.Read(reader),
			Revision = reader.ReadUInt(),
			Mode = (TeamSynergySharingMode)reader.ReadByte(),
		};
		int count = reader.ReadByte();
		for (int i = 0; i < count; i++)
		{
			data.Entries.Add(new TeamSynergyCardEntry
			{
				ModelId = TeamSynergyWire.ReadString(reader, ModProtocol.MaxModelIdBytes),
				Pile = (SynergyPileKind)reader.ReadByte(),
				PileIndex = reader.ReadUShort(),
				UpgradeLevel = reader.ReadInt(),
				ShowCost = reader.ReadBool(),
				CostsX = reader.ReadBool(),
				Cost = reader.ReadInt(),
				Title = TeamSynergyWire.ReadString(reader, ModProtocol.MaxTitleBytes),
				Description = TeamSynergyWire.ReadString(reader, ModProtocol.MaxDescriptionBytes),
			});
		}

		Data = data;
	}
}

/// <summary>Validated remote display snapshots and their typed network lifecycle.</summary>
internal static class TeamSynergyNet
{
	private static readonly Dictionary<ulong, TeamSynergySnapshot> Remote = new();
	// Off snapshots remain as revision tombstones: an older delayed packet must not resurrect cleared card data.
	private static readonly Dictionary<ulong, TeamSynergySnapshot> LastReceived = new();
	private static RunManager? _manager;
	private static INetGameService? _net;
	private static RunLobby? _lobby;

	internal static event Action? Changed;
	internal static IReadOnlyDictionary<ulong, TeamSynergySnapshot> Snapshots => Remote;
	internal static string Diagnostics => $"registered={_manager != null} connected={_net?.IsConnected} type={_net?.Type} netId={_net?.NetId}";

	internal static void Register(RunManager manager)
	{
		if (ReferenceEquals(_manager, manager))
		{
			return;
		}

		Unregister();
		_manager = manager;
		_net = manager.NetService;
		_lobby = manager.RunLobby;
		manager.RunLocationTargetedBuffer.RegisterMessageHandler<TeamSynergySnapshotMessage>(Receive);
		if (_net != null)
		{
			_net.Disconnected += OnDisconnected;
		}

		if (_lobby != null)
		{
			_lobby.RemotePlayerDisconnected += RemoveOwner;
		}

		ClearAll();
	}

	internal static void Unregister()
	{
		if (_manager != null)
		{
			_manager.RunLocationTargetedBuffer.UnregisterMessageHandler<TeamSynergySnapshotMessage>(Receive);
		}

		if (_net != null)
		{
			_net.Disconnected -= OnDisconnected;
		}

		if (_lobby != null)
		{
			_lobby.RemotePlayerDisconnected -= RemoveOwner;
		}

		_manager = null;
		_net = null;
		_lobby = null;
		ClearAll();
	}

	internal static void Publish(TeamSynergySnapshot snapshot)
	{
		if (_net is not { IsConnected: true } net || !net.Type.IsMultiplayer() || !snapshot.IsValid())
		{
			return;
		}

		net.SendMessage(new TeamSynergySnapshotMessage { Data = snapshot });
	}

	private static void Receive(TeamSynergySnapshotMessage message, ulong senderId)
	{
		try
		{
			if (message.Data is not { } incoming || _net == null || senderId == _net.NetId || senderId != incoming.OwnerId
				|| !incoming.IsValid() || _manager?.DebugOnlyGetState() is not RunState state
				|| state.Players.All(p => p.NetId != senderId) || (_lobby != null && !_lobby.PlayerIds.Contains(senderId))
				|| LocalPlayer(state) is not { } local)
			{
				return;
			}

			RunIdentity currentIdentity = RunIdentity.Capture(state, local);
			if (!incoming.Identity.SameContext(currentIdentity))
			{
				return;
			}

			LastReceived.TryGetValue(senderId, out TeamSynergySnapshot? existing);
			if (!IsNewer(existing, incoming))
			{
				return;
			}

			LastReceived[senderId] = incoming;
			if (incoming.Mode == TeamSynergySharingMode.Off)
			{
				Remote.Remove(senderId);
			}
			else
			{
				Remote[senderId] = incoming;
			}

			Changed?.Invoke();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Ignored a synergy display update from {senderId}: {ex.Message}");
		}
	}

	internal static bool IsNewer(TeamSynergySnapshot? existing, TeamSynergySnapshot incoming) =>
		existing == null || !existing.Identity.SameContext(incoming.Identity) || incoming.Revision > existing.Revision;

	internal static TeamSynergySharingMode? ReceivedMode(ulong ownerId) =>
		LastReceived.TryGetValue(ownerId, out TeamSynergySnapshot? snapshot) ? snapshot.Mode : null;

	private static Player? LocalPlayer(RunState state) => _net == null ? null : state.Players.FirstOrDefault(p => p.NetId == _net.NetId);

	internal static void RemoveOwner(ulong ownerId)
	{
		bool removed = Remote.Remove(ownerId);
		removed |= LastReceived.Remove(ownerId);
		if (removed)
		{
			Changed?.Invoke();
		}
	}

	internal static void ClearAll()
	{
		bool removed = Remote.Count > 0 || LastReceived.Count > 0;
		Remote.Clear();
		LastReceived.Clear();
		if (removed)
		{
			Changed?.Invoke();
		}
	}

	internal static void ResetForRunLifecycle() => Unregister();
	private static void OnDisconnected(NetErrorInfo info) => ClearAll();
}
