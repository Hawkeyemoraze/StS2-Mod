using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

/// <summary>Combat-scoped network lifecycle. It deliberately has no dependency on the visual panel.</summary>
internal static class TeamSynergySession
{
	private static NTeamSynergyPublisher? _publisher;
	private static bool _listening;

	internal static string Diagnostics => _publisher?.Diagnostics ?? "publisher=None";

	internal static void CombatSetUp()
	{
		ResetForRunLifecycle();
		try
		{
			if (RunManager.Instance is not { } manager)
			{
				return;
			}

			TeamSynergyNet.Register(manager);
			CombatManager.Instance.CombatEnded += OnCombatEnded;
			_listening = true;
			if (Engine.GetMainLoop() is not SceneTree tree)
			{
				throw new InvalidOperationException("The game scene tree is unavailable.");
			}

			_publisher = new NTeamSynergyPublisher { Name = "UnlimitedGameplayTeamSynergyPublisher" };
			_publisher.Attach(tree);
			tree.Root.AddChild(_publisher);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Team Synergy combat session could not start: {ex.Message}");
			ResetForRunLifecycle();
		}
	}

	internal static void ResetForRunLifecycle()
	{
		DetachCombatEnded();
		if (_publisher != null)
		{
			_publisher.Detach();
			_publisher.QueueFree();
			_publisher = null;
		}

		TeamSynergyNet.Unregister();
	}

	private static void OnCombatEnded(CombatRoom room)
	{
		try
		{
			_publisher?.EndCombat();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Team Synergy combat cleanup could not publish a final clear: {ex.Message}");
		}
		finally
		{
			ResetForRunLifecycle();
		}
	}

	private static void DetachCombatEnded()
	{
		if (!_listening)
		{
			return;
		}

		try
		{
			CombatManager.Instance.CombatEnded -= OnCombatEnded;
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Team Synergy combat event cleanup failed: {ex.Message}");
		}
		finally
		{
			_listening = false;
		}
	}
}

/// <summary>A scene-tree publisher that also runs in headless multiplayer, where no combat UI is constructed.</summary>
internal sealed partial class NTeamSynergyPublisher : Node
{
	private const double PublishInterval = 0.20;
	private double _elapsed;
	private uint _revision;
	private string? _lastFingerprint;
	private string? _contextKey;
	private bool _ended;
	private bool _shutdown;
	private SceneTree? _tree;
	private ulong _lastTickMs;
	private int _ticks;
	private int _captures;
	private int _publishAttempts;
	private string _skip = "not-run";

	internal string Diagnostics => $"publisher=True ticks={_ticks} captures={_captures} publishAttempts={_publishAttempts} revision={_revision} skip={_skip} attached={_tree != null} ended={_ended} shutdown={_shutdown} {TeamSynergyNet.Diagnostics}";

	internal void Attach(SceneTree tree)
	{
		_tree = tree;
		_lastTickMs = Time.GetTicksMsec();
		tree.ProcessFrame += OnProcessFrame;
		TeamSynergyConfig.SharingChanged += OnSharingChanged;
	}

	public override void _ExitTree() => Detach();

	internal void Detach()
	{
		if (_shutdown)
		{
			return;
		}

		_shutdown = true;
		if (_tree != null)
		{
			_tree.ProcessFrame -= OnProcessFrame;
			_tree = null;
		}

		TeamSynergyConfig.SharingChanged -= OnSharingChanged;
	}

	private void OnProcessFrame()
	{
		_ticks++;
		if (_shutdown || _ended)
		{
			return;
		}

		ulong now = Time.GetTicksMsec();
		_elapsed += (now - _lastTickMs) / 1000.0;
		_lastTickMs = now;
		if (_elapsed < PublishInterval)
		{
			return;
		}

		_elapsed = 0;
		try
		{
			PublishChangedSnapshot();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Team Synergy publication skipped: {ex.Message}");
		}
	}

	internal void EndCombat()
	{
		if (_ended || _shutdown)
		{
			return;
		}

		PublishClear();
		_ended = true;
	}

	private void OnSharingChanged()
	{
		_lastFingerprint = null;
		_elapsed = PublishInterval;
	}

	private void PublishChangedSnapshot()
	{
		_captures++;
		if (RunManager.Instance?.DebugOnlyGetState() is not RunState state)
		{
			_skip = "no-run-state";
			return;
		}

		if (state.Players.Count <= 1)
		{
			_skip = "single-player";
			return;
		}

		if (LocalContext.GetMe(state) is not { PlayerCombatState: not null } me)
		{
			_skip = "no-local-combat-state";
			return;
		}

		if (CombatManager.Instance.CurrentCombatId == null)
		{
			_skip = "no-combat-id";
			return;
		}

		_skip = "none";
		RunIdentity identity = RunIdentity.Capture(state, me);
		string context = ContextKey(identity);
		if (_contextKey != context)
		{
			_contextKey = context;
			_revision = 0;
			_lastFingerprint = null;
			TeamSynergyNet.ClearAll();
		}

		// The revision is not part of the fingerprint, so unchanged cards produce no network traffic.
		TeamSynergySnapshot preview = TeamSynergySnapshot.Capture(me, identity, TeamSynergyConfig.Sharing, 1);
		string fingerprint = preview.Fingerprint();
		if (fingerprint == _lastFingerprint || _revision == uint.MaxValue)
		{
			return;
		}

		_revision++;
		TeamSynergySnapshot snapshot = TeamSynergySnapshot.Capture(me, identity, TeamSynergyConfig.Sharing, _revision);
		_publishAttempts++;
		TeamSynergyNet.Publish(snapshot);
		_lastFingerprint = fingerprint;
	}

	private void PublishClear()
	{
		if (RunManager.Instance?.DebugOnlyGetState() is not RunState state || LocalContext.GetMe(state) is not { } me
			|| state.Players.Count <= 1 || _revision == uint.MaxValue)
		{
			return;
		}

		RunIdentity identity = RunIdentity.Capture(state, me);
		_revision++;
		TeamSynergyNet.Publish(TeamSynergySnapshot.Capture(me, identity, TeamSynergySharingMode.Off, _revision));
		_lastFingerprint = null;
	}

	private static string ContextKey(RunIdentity identity) =>
		$"{identity.RunSeed}|{identity.Loop}|{identity.Location}|{identity.CumulativeFloor}|{identity.CombatId}";
}
