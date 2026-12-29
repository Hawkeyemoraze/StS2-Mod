using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace UnlimitedGameplay;

/// <summary>
/// The slot-machine reel animation shown to the acting player before a Gamble Upgrade or Slot Machine result. The
/// result is already decided and applied by synced logic; the reels only land on symbols that match it. Purely local
/// display: any click or key skips to the final reels, it removes itself after a few seconds at most, and any failure
/// just skips it.
/// </summary>
internal static class SlotReels
{
	private const float Cell = 132f;
	private const double MaxSeconds = 4.5;

	internal static readonly string[] Filler = ["coin", "relic", "potion", "card", "heart", "skull", "star", "curse", "arrow"];

	private static Control? _active;

	/// <summary>True while an animation is on screen (the lab checks it never outlives its timeout).</summary>
	internal static bool Active => _active != null && GodotObject.IsInstanceValid(_active);

	/// <summary>Reel symbols for a Slot Machine outcome: three of a kind for a hit, three different for nothing.</summary>
	internal static string[] For(SlotMachineRestSiteOption.Outcome outcome) => outcome switch
	{
		SlotMachineRestSiteOption.Outcome.Jackpot => ["star", "star", "star"],
		SlotMachineRestSiteOption.Outcome.DoubleCoin => ["coin", "coin", "coin"],
		SlotMachineRestSiteOption.Outcome.Relic => ["relic", "relic", "relic"],
		SlotMachineRestSiteOption.Outcome.Potion => ["potion", "potion", "potion"],
		SlotMachineRestSiteOption.Outcome.RareCard => ["card", "card", "card"],
		SlotMachineRestSiteOption.Outcome.Upgrade => ["arrow", "arrow", "arrow"],
		SlotMachineRestSiteOption.Outcome.Heal => ["heart", "heart", "heart"],
		SlotMachineRestSiteOption.Outcome.MaxHp => ["heart_plus", "heart_plus", "heart_plus"],
		SlotMachineRestSiteOption.Outcome.LoseHp => ["skull", "skull", "skull"],
		SlotMachineRestSiteOption.Outcome.Curse => ["curse", "curse", "curse"],
		SlotMachineRestSiteOption.Outcome.LoseGold => ["skull", "coin", "skull"],
		SlotMachineRestSiteOption.Outcome.GrandPrize => [TentSymbol, TentSymbol, TentSymbol],
		_ => ["coin", "skull", "relic"],
	};

	/// <summary>Reel symbols for a Gamble Upgrade outcome.</summary>
	internal static string[] For(GambleRestSiteOption.Outcome outcome) => outcome switch
	{
		GambleRestSiteOption.Outcome.Destroyed => ["broken", "skull", "broken"],
		GambleRestSiteOption.Outcome.LostUpgrades => ["cross", "cross", "cross"],
		GambleRestSiteOption.Outcome.Jackpot => ["star", "star", "star"],
		GambleRestSiteOption.Outcome.Plus4 => ["arrow", "star", "arrow"],
		_ => ["arrow", "arrow", "arrow"],
	};

	/// <summary>Reel symbol drawn with the Miniature Tent relic's own icon.</summary>
	internal const string TentSymbol = "@tent";

	internal static Texture2D? SymbolArt(string symbol)
	{
		if (symbol == TentSymbol)
		{
			try
			{
				return ModelDb.Relic<MiniatureTent>().Icon;
			}
			catch
			{
				return RestSiteUi.Texture("reels", "relic.png");
			}
		}

		return RestSiteUi.Texture("reels", symbol + ".png");
	}

	internal static async Task Play(string title, string[] symbols, RestSiteUi.Mood mood)
	{
		if (!EndlessConfig.SlotsAnimation || symbols.Length == 0)
		{
			return;
		}

		Control? root = null;
		try
		{
			if (NRun.Instance?.GlobalUi is not Control ui || !ui.IsInsideTree())
			{
				return;
			}

			if (Active)
			{
				_active!.QueueFree();
			}

			TaskCompletionSource done = new();
			root = new Control { Name = "UnlimitedGameplayReels", MouseFilter = Control.MouseFilterEnum.Stop, FocusMode = Control.FocusModeEnum.All, ZIndex = 60 };
			root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			ColorRect dim = new() { Color = new Color(0f, 0f, 0f, 0.5f), MouseFilter = Control.MouseFilterEnum.Ignore };
			dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			root.AddChild(dim);

			PanelContainer panel = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1f, 1f, 1f, 0f) };
			StyleBoxFlat style = new() { BgColor = new Color(0.12f, 0.06f, 0.08f, 0.96f), BorderColor = new Color(0.95f, 0.75f, 0.25f), ContentMarginLeft = 26, ContentMarginRight = 26, ContentMarginTop = 14, ContentMarginBottom = 18 };
			style.SetBorderWidthAll(5);
			style.SetCornerRadiusAll(16);
			panel.AddThemeStyleboxOverride("panel", style);
			VBoxContainer column = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
			column.AddThemeConstantOverride("separation", 10);
			Label head = EndlessConfigUi.MakeLabel(title, 34, new Color(1f, 0.85f, 0.35f));
			head.HorizontalAlignment = HorizontalAlignment.Center;
			column.AddChild(head);
			HBoxContainer row = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
			row.AddThemeConstantOverride("separation", 14);
			column.AddChild(row);
			Label hint = EndlessConfigUi.MakeLabel("click to skip", 16, new Color(0.8f, 0.78f, 0.72f, 0.7f));
			hint.HorizontalAlignment = HorizontalAlignment.Center;
			column.AddChild(hint);
			panel.AddChild(column);
			root.AddChild(panel);

			Random random = new();
			int missing = 0;
			List<(Control Strip, float End, Tween Tween)> reels = [];
			int stopped = 0;
			for (int i = 0; i < symbols.Length; i++)
			{
				Control window = new() { CustomMinimumSize = new Vector2(Cell, Cell), ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
				ColorRect face = new() { Color = new Color(0.98f, 0.95f, 0.87f), MouseFilter = Control.MouseFilterEnum.Ignore };
				face.SetAnchorsPreset(Control.LayoutPreset.FullRect);
				window.AddChild(face);
				VBoxContainer strip = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
				strip.AddThemeConstantOverride("separation", 0);
				// The result is cell count-1; two filler cells after it keep the window full while the reel settles.
				int count = 16 + i * 6;
				for (int k = 0; k < count + 2; k++)
				{
					string symbol = k == count - 1 ? symbols[i] : Filler[random.Next(Filler.Length)];
					MarginContainer cell = new() { CustomMinimumSize = new Vector2(Cell, Cell), MouseFilter = Control.MouseFilterEnum.Ignore };
					foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
					{
						cell.AddThemeConstantOverride(side, 10);
					}

					Texture2D? art = SymbolArt(symbol);
					missing += art == null ? 1 : 0;
					cell.AddChild(new TextureRect
					{
						Texture = art,
						ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
						StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
						MouseFilter = Control.MouseFilterEnum.Ignore,
					});
					strip.AddChild(cell);
				}

				window.AddChild(strip);
				row.AddChild(window);
				float end = -(count - 1) * Cell;
				Tween tween = strip.CreateTween();
				tween.TweenProperty(strip, "position:y", end - Cell * 0.22f, 0.95 + i * 0.4).SetTrans(Tween.TransitionType.Quart).SetEase(Tween.EaseType.Out);
				tween.TweenProperty(strip, "position:y", end, 0.18).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
				tween.TweenCallback(Callable.From(() =>
				{
					ModSfx.Play(ModSfx.Deal, 0.9f);
					if (++stopped == symbols.Length)
					{
						done.TrySetResult();
					}
				}));
				reels.Add((strip, end, tween));
			}

			root.GuiInput += e =>
			{
				if (e is InputEventMouseButton { Pressed: true } or InputEventKey { Pressed: true } or InputEventJoypadButton { Pressed: true })
				{
					// The skip press must not also reach the rest-site buttons or the game's hotkeys.
					root.AcceptEvent();
					foreach ((Control strip, float end, Tween tween) in reels)
					{
						tween.Kill();
						if (GodotObject.IsInstanceValid(strip))
						{
							strip.Position = new Vector2(0f, end);
						}
					}

					done.TrySetResult();
				}
			};
			root.TreeExiting += () => done.TrySetResult();
			ui.AddChild(root);
			_active = root;
			root.GrabFocus();
			Callable.From(() => Center(panel)).CallDeferred();
			ui.GetTree().CreateTimer(MaxSeconds).Timeout += () => done.TrySetResult();

			TaskHelperTicks(symbols.Length);
			ulong started = Time.GetTicksMsec();
			await done.Task;
			Log.Info($"[{ModInfo.Id}] Reels {title} [{string.Join(",", symbols)}] stopped after {Time.GetTicksMsec() - started} ms (missing art {missing}; " +
				$"reels at {string.Join("/", reels.Select(r => GodotObject.IsInstanceValid(r.Strip) ? $"{r.Strip.Position.Y:0}={r.End:0}" : "gone"))}).");
			await Wait(root, 0.35);
			Flash(ui, mood);
			await Wait(root, 0.25);
			if (symbols[0] == TentSymbol)
			{
				// The grand prize: a longer show than the jackpot.
				ModSfx.Play(ModSfx.Victory);
				for (int i = 0; i < 3; i++)
				{
					await Wait(root, 0.3);
					Flash(ui, mood);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Reel animation failed: {ex.Message}");
		}
		finally
		{
			if (root != null && GodotObject.IsInstanceValid(root))
			{
				root.QueueFree();
			}

			if (_active == root)
			{
				_active = null;
			}
		}
	}

	private static void TaskHelperTicks(int reels)
	{
		MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(ModSfx.Ticks(8 + reels * 3, 0.085f, 0.6f));
	}

	private static async Task Wait(Node anchor, double seconds)
	{
		if (!GodotObject.IsInstanceValid(anchor) || !anchor.IsInsideTree())
		{
			return;
		}

		TaskCompletionSource tcs = new();
		anchor.GetTree().CreateTimer(seconds).Timeout += () => tcs.TrySetResult();
		await tcs.Task;
	}

	private static void Center(Control panel)
	{
		if (!GodotObject.IsInstanceValid(panel))
		{
			return;
		}

		Vector2 screen = panel.GetViewportRect().Size;
		Vector2 size = panel.GetCombinedMinimumSize();
		float scale = Math.Min(1f, Math.Min(screen.X * 0.9f / size.X, screen.Y * 0.6f / size.Y));
		panel.Size = size;
		panel.Scale = new Vector2(scale, scale);
		panel.Position = new Vector2((screen.X - size.X * scale) / 2f, screen.Y * 0.42f - size.Y * scale / 2f);
		panel.Modulate = Colors.White;
	}

	/// <summary>Gold flash and a shake for a jackpot, red for a loss, nothing for a plain result.</summary>
	private static void Flash(Control ui, RestSiteUi.Mood mood)
	{
		try
		{
			Color? color = mood switch
			{
				RestSiteUi.Mood.Jackpot => new Color(1f, 0.82f, 0.25f, 0.45f),
				RestSiteUi.Mood.Bad => new Color(0.9f, 0.1f, 0.1f, 0.35f),
				_ => null,
			};
			if (color is not { } c)
			{
				return;
			}

			ColorRect flash = new() { Color = c, MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 59 };
			flash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			ui.AddChild(flash);
			Tween tween = flash.CreateTween();
			tween.TweenProperty(flash, "modulate:a", 0f, 0.45).From(1f);
			tween.TweenCallback(Callable.From(flash.QueueFree));
			NGame.Instance?.ScreenShake(mood == RestSiteUi.Mood.Jackpot ? ShakeStrength.Medium : ShakeStrength.Weak, ShakeDuration.Short);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Reel flash failed: {ex.Message}");
		}
	}
}
