using Godot;

using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

/// <summary>Read-only rendering of validated teammate snapshots. Networking is owned by TeamSynergySession.</summary>
public sealed partial class NTeamSynergyPanel : Control
{
	private PanelContainer? _root;
	private VBoxContainer? _body;
	private VBoxContainer? _sections;
	private Label? _privacy;
	private Button? _collapse;
	private bool _shutdown;
	private bool _refreshQueued;

	public override void _Ready()
	{
		try
		{
			BuildUi();
			TeamSynergyNet.Changed += QueueRefresh;
			Rebuild();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Team Synergy panel initialization failed: {ex.Message}");
		}
	}

	public override void _ExitTree() => Shutdown();

	internal void Shutdown()
	{
		if (_shutdown)
		{
			return;
		}

		_shutdown = true;
		TeamSynergyNet.Changed -= QueueRefresh;
	}

	private void BuildUi()
	{
		MouseFilter = MouseFilterEnum.Ignore;
		Visible = TeamSynergyConfig.PanelVisible;
		_root = new PanelContainer
		{
			Name = "TeamSynergyPanel",
			MouseFilter = MouseFilterEnum.Stop,
			ZIndex = 80,
			CustomMinimumSize = new Vector2(410f, 0f),
			Size = new Vector2(410f, TeamSynergyConfig.PanelCollapsed ? 44f : 620f),
		};
		StyleBoxFlat style = new()
		{
			BgColor = new Color(0.035f, 0.05f, 0.07f, 0.93f),
			BorderColor = new Color(0.35f, 0.72f, 0.78f, 0.85f),
			ContentMarginLeft = 12,
			ContentMarginRight = 12,
			ContentMarginTop = 8,
			ContentMarginBottom = 8,
		};
		style.SetBorderWidthAll(2);
		style.SetCornerRadiusAll(7);
		_root.AddThemeStyleboxOverride("panel", style);
		AddChild(_root);
		Vector2 viewport = GetViewportRect().Size;
		_root.Position = new Vector2(Math.Max(8f, viewport.X - 430f), 118f);

		VBoxContainer stack = new() { MouseFilter = MouseFilterEnum.Pass };
		stack.AddThemeConstantOverride("separation", 6);
		_root.AddChild(stack);
		HBoxContainer header = new() { MouseFilter = MouseFilterEnum.Pass };
		Label title = EndlessConfigUi.MakeLabel("Team Synergy", 20, new Color(0.55f, 0.88f, 0.94f));
		title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		header.AddChild(title);
		_collapse = new Button
		{
			Text = TeamSynergyConfig.PanelCollapsed ? "+" : "–",
			Flat = true,
			FocusMode = FocusModeEnum.None,
			CustomMinimumSize = new Vector2(30f, 28f),
			TooltipText = "Collapse or expand this local panel. Card sharing is unchanged.",
		};
		header.AddChild(_collapse);
		stack.AddChild(header);

		_body = new VBoxContainer { Visible = !TeamSynergyConfig.PanelCollapsed, MouseFilter = MouseFilterEnum.Pass };
		_body.AddThemeConstantOverride("separation", 6);
		stack.AddChild(_body);
		_privacy = EndlessConfigUi.MakeLabel(string.Empty, 12, new Color(0.78f, 0.84f, 0.86f));
		_privacy.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_privacy.CustomMinimumSize = new Vector2(380f, 0f);
		_body.AddChild(_privacy);

		ScrollContainer scroll = new()
		{
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
			MouseFilter = MouseFilterEnum.Pass,
		};
		_body.AddChild(scroll);
		_sections = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
		_sections.AddThemeConstantOverride("separation", 9);
		scroll.AddChild(_sections);

		_collapse.Pressed += ToggleCollapsed;
	}

	private void ToggleCollapsed()
	{
		if (_root == null || _body == null || _collapse == null)
		{
			return;
		}

		bool expanded = !_body.Visible;
		TeamSynergyConfig.SetPanelCollapsed(!expanded);
		_body.Visible = expanded;
		_collapse.Text = expanded ? "–" : "+";
		_root.Size = new Vector2(410f, expanded ? 620f : 44f);
	}

	private void QueueRefresh()
	{
		if (_refreshQueued || _shutdown)
		{
			return;
		}

		_refreshQueued = true;
		Callable.From(() =>
		{
			_refreshQueued = false;
			if (!_shutdown)
			{
				Rebuild();
			}
		}).CallDeferred();
	}

	private void Rebuild()
	{
		if (_sections == null || _privacy == null)
		{
			return;
		}

		foreach (Node child in _sections.GetChildren())
		{
			_sections.RemoveChild(child);
			child.QueueFree();
		}

		_privacy.Text = $"Your sharing: {TeamSynergyConfig.Label(TeamSynergyConfig.Sharing)}. Local setting; change it in Endless Mode Config → Multiplayer.";
		RunState? state = RunManager.Instance?.DebugOnlyGetState();
		foreach (TeamSynergySnapshot snapshot in TeamSynergyNet.Snapshots.Values.OrderBy(s => s.OwnerId))
		{
			VBoxContainer section = new() { MouseFilter = MouseFilterEnum.Pass };
			section.AddThemeConstantOverride("separation", 3);
			string name = PlayerName(state, snapshot.OwnerId);
			Label owner = EndlessConfigUi.MakeLabel($"{name} · {TeamSynergyConfig.Label(snapshot.Mode)}", 16, new Color(0.95f, 0.80f, 0.36f));
			section.AddChild(owner);
			if (snapshot.Entries.Count == 0)
			{
				section.AddChild(EndlessConfigUi.MakeLabel("Sharing enabled; no matching cards.", 12, new Color(0.75f, 0.79f, 0.81f)));
			}

			foreach (TeamSynergyCardEntry entry in snapshot.Entries)
			{
				string pile = entry.Pile switch { SynergyPileKind.Hand => "H", SynergyPileKind.Draw => "D", _ => "X" };
				string cost = !entry.ShowCost ? string.Empty : entry.CostsX ? " · X energy" : $" · {entry.Cost} energy";
				string prefix = snapshot.Mode == TeamSynergySharingMode.TeamCards ? $"[{pile}] " : string.Empty;
				Label row = EndlessConfigUi.MakeLabel(prefix + entry.Title + cost, 13, new Color(0.93f, 0.93f, 0.88f));
				row.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				row.CustomMinimumSize = new Vector2(370f, 0f);
				row.MouseFilter = MouseFilterEnum.Stop;
				row.TooltipText = $"{entry.Title}\n{TeamSynergyCardRules.Category(entry.ModelId)} · {entry.Pile} #{entry.PileIndex + 1}\nUpgrade level: +{entry.UpgradeLevel}{cost}\n\n{entry.Description}";
				section.AddChild(row);
			}

			_sections.AddChild(section);
		}

		if (TeamSynergyNet.Snapshots.Count == 0)
		{
			_sections.AddChild(EndlessConfigUi.MakeLabel("No teammates are sharing cards.", 14, new Color(0.82f, 0.84f, 0.84f)));
		}
	}

	private static string PlayerName(RunState? state, ulong ownerId)
	{
		Player? player = state?.Players.FirstOrDefault(p => p.NetId == ownerId);
		if (player == null)
		{
			return $"Player {ownerId}";
		}

		try
		{
			return PlatformUtil.GetPlayerName(RunManager.Instance.NetService.Platform, ownerId) ?? player.Character.Id.Entry;
		}
		catch
		{
			return player.Character.Id.Entry;
		}
	}
}
