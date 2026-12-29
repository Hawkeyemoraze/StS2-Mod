using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Runs;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Real two-client display-message exchange. Never changes cards or combat state.</summary>
internal static class TeamSynergyMp
{
	public static async Task<bool> Run(RunState state)
	{
		try
		{
			Player me = LocalContext.GetMe(state) ?? throw new InvalidOperationException("no local player");
			Player teammate = state.Players.SingleOrDefault(p => p.NetId != me.NetId)
				?? throw new InvalidOperationException("no remote teammate");

			TeamSynergyConfig.SetSharing(TeamSynergySharingMode.Off);
			// Neither peer opts in until it has received the other's initial Off tombstone. This avoids a timing-only
			// failure where the faster peer's first opt-in arrives while the slower peer is still checking defaults.
			TeamSynergySharingMode? initialRemoteMode = await WaitForReceivedMode(teammate.NetId);
			Check(TeamSynergyConfig.Sharing == TeamSynergySharingMode.Off && initialRemoteMode == TeamSynergySharingMode.Off,
				"the combat did not begin with an initial Off exchange");
			MpDriver.Info($"SYNERGY-DEFAULT mode={TeamSynergyConfig.Sharing} remoteCount={TeamSynergyNet.Snapshots.Count}");
			MpDriver.Info($"SYNERGY-SESSION {TeamSynergySession.Diagnostics}");

			TeamSynergySharingMode localMode = MpDriver.Role == "host" ? TeamSynergySharingMode.TeamCards : TeamSynergySharingMode.FullHand;
			TeamSynergySharingMode expectedRemoteMode = localMode == TeamSynergySharingMode.TeamCards
				? TeamSynergySharingMode.FullHand : TeamSynergySharingMode.TeamCards;
			TeamSynergyConfig.SetSharing(localMode);
			RunIdentity identity = RunIdentity.Capture(state, me);
			TeamSynergySnapshot local = TeamSynergySnapshot.Capture(me, identity, localMode, 1);
			TeamSynergySnapshot? remote = await WaitForSnapshot(teammate.NetId);
			MpDriver.Info($"SYNERGY-SESSION-AFTER-WAIT {TeamSynergySession.Diagnostics}");
			Check(remote != null, $"no {expectedRemoteMode} snapshot arrived from {teammate.NetId}");
			Check(remote!.Mode == expectedRemoteMode && remote.OwnerId == teammate.NetId && remote.Revision > 0 && remote.IsValid(),
				"the received snapshot has the wrong owner, mode, revision, or schema");
			Check(local.Entries.Count > 0 && remote.Entries.Count > 0, "the live exchange did not include card entries");
			Check(!TeamSynergyNet.Snapshots.ContainsKey(me.NetId), "the panel stored its own outgoing snapshot as a teammate");
			await TeamSynergyUiCapture.CaptureCombat(remote);

			// The receiver's fingerprint must equal the sender's independently captured display data. check_mplab.py
			// cross-compares these lines from the two processes, including exact entries and high-level display text.
			MpDriver.Info($"SYNERGY-LOCAL mode={local.Mode} fingerprint={local.Fingerprint()} entries={local.Entries.Count}");
			MpDriver.Info($"SYNERGY-REMOTE owner={remote.OwnerId} mode={remote.Mode} revision={remote.Revision} fingerprint={remote.Fingerprint()} entries={remote.Entries.Count}");

			TeamSynergySnapshot staleRevision = TeamSynergySnapshot.Capture(me, identity, localMode, 1);
			TeamSynergySnapshot oldCombat = TeamSynergySnapshot.Capture(me, identity with { CombatId = identity.CombatId - 1 }, localMode, 10_000);
			if (MpDriver.Role == "host")
			{
				TeamSynergyConfig.SetSharing(TeamSynergySharingMode.Off);
				await Frames.Wait(40);
				TeamSynergyNet.Publish(staleRevision);
				TeamSynergyNet.Publish(oldCombat);
				Check(await WaitForClear(teammate.NetId), "the client did not clear its Full Hand snapshot");
			}
			else
			{
				Check(await WaitForClear(teammate.NetId), "Off did not clear the previously received host snapshot");
				await Frames.Wait(40);
				Check(!TeamSynergyNet.Snapshots.ContainsKey(teammate.NetId), "a stale host packet restored cleared data");
				TeamSynergyConfig.SetSharing(TeamSynergySharingMode.Off);
				await Frames.Wait(40);
				TeamSynergyNet.Publish(staleRevision);
				TeamSynergyNet.Publish(oldCombat);
			}

			Check(await WaitForClear(teammate.NetId), "the final Off snapshot was not applied");
			await Frames.Wait(40);
			Check(TeamSynergyNet.Snapshots.Count == 0, "stale or old-combat packets repopulated the panel");
			MpDriver.Info("SYNERGY-CLEARED remoteCount=0 staleRejected=True oldCombatRejected=True");
			MpDriver.Info("SYNERGY-VALIDATION passed=True");
			return true;
		}
		catch (Exception ex)
		{
			MpDriver.Info($"SYNERGY-VALIDATION passed=False reason={ex.Message}");
			return false;
		}
	}

	private static async Task<TeamSynergySharingMode?> WaitForReceivedMode(ulong ownerId)
	{
		for (int i = 0; i < 240; i++)
		{
			if (TeamSynergyNet.ReceivedMode(ownerId) is { } mode)
			{
				return mode;
			}

			await Frames.Wait(5);
		}

		return null;
	}

	private static async Task<TeamSynergySnapshot?> WaitForSnapshot(ulong ownerId)
	{
		for (int i = 0; i < 240; i++)
		{
			if (TeamSynergyNet.Snapshots.TryGetValue(ownerId, out TeamSynergySnapshot? snapshot))
			{
				return snapshot;
			}

			await Frames.Wait(5);
		}

		return null;
	}

	private static async Task<bool> WaitForClear(ulong ownerId)
	{
		for (int i = 0; i < 240; i++)
		{
			if (!TeamSynergyNet.Snapshots.ContainsKey(ownerId))
			{
				return true;
			}

			await Frames.Wait(5);
		}

		return false;
	}

	private static void Check(bool condition, string message)
	{
		if (!condition)
		{
			throw new InvalidOperationException(message);
		}
	}
}
