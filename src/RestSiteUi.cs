using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace UnlimitedGameplay;

/// <summary>
/// Rest-site presentation shared by the mod's options: the option art, fitting a long option row on screen, and result
/// bubbles next to the acting character. Purely local UI; nothing here touches run state.
/// </summary>
internal static class RestSiteUi
{
	internal const string GambleIcon = "option_gamble.png";
	internal const string SlotsIcon = "option_slots.png";
	internal const string ForgeIcon = "option_forge.png";

	// Vanilla rest-site buttons are 250 wide with 100 between them; the row is centered on a 1920-wide screen.
	private const float ButtonWidth = 250f;
	private const int VanillaSeparation = 100;
	private const int MinSeparation = 28;
	private const float SideMargin = 80f;

	private static readonly Dictionary<string, Texture2D> Icons = new(StringComparer.Ordinal);
	private static readonly AccessTools.FieldRef<NRestSiteRoom, Control> ChoicesContainer = AccessTools.FieldRefAccess<NRestSiteRoom, Control>("_choicesContainer");
	private static readonly AccessTools.FieldRef<NRestSiteCharacter, int> CharacterIndex = AccessTools.FieldRefAccess<NRestSiteCharacter, int>("_characterIndex");
	private static readonly AccessTools.FieldRef<NRestSiteCharacter, Control> LeftAnchor = AccessTools.FieldRefAccess<NRestSiteCharacter, Control>("_leftThoughtAnchor");
	private static readonly AccessTools.FieldRef<NRestSiteCharacter, Control> RightAnchor = AccessTools.FieldRefAccess<NRestSiteCharacter, Control>("_rightThoughtAnchor");

	/// <summary>The mod's own option art (embedded in the DLL); null if it can't be loaded, so callers fall back to Smith's.</summary>
	internal static Texture2D? Icon(string file) => Texture("rest_site", file);

	/// <summary>Embedded mod art from assets/images/&lt;folder&gt;; null if missing.</summary>
	internal static Texture2D? Texture(string folder, string file)
	{
		string key = folder + "/" + file;
		if (Icons.TryGetValue(key, out Texture2D? cached) && GodotObject.IsInstanceValid(cached))
		{
			return cached;
		}

		try
		{
			using Stream? stream = typeof(RestSiteUi).Assembly.GetManifestResourceStream($"{ModInfo.Id}.images.{folder}.{file}");
			if (stream == null)
			{
				return null;
			}

			using MemoryStream buffer = new();
			stream.CopyTo(buffer);
			Image image = new();
			if (image.LoadPngFromBuffer(buffer.ToArray()) != Error.Ok)
			{
				return null;
			}

			Texture2D texture = ImageTexture.CreateFromImage(image);
			Icons[key] = texture;
			return texture;
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Art {key} failed to load: {ex.Message}");
			return null;
		}
	}

	/// <summary>
	/// Harmony postfix on NRestSiteRoom.UpdateRestSiteOptions. With more options than fit (the mod adds up to three), the
	/// gaps shrink and, if that is not enough, the row scales down, so every button stays on screen. Rows that already
	/// fit keep the vanilla layout.
	/// </summary>
	internal static void FitOptionRow(NRestSiteRoom __instance)
	{
		try
		{
			Control row = ChoicesContainer(__instance);
			if (row is not HBoxContainer box)
			{
				return;
			}

			int count = __instance.Options.Count;
			float available = (row.GetParent() as Control)?.Size.X is > 0f and float w ? w : 1920f;
			available = Math.Min(available, 1920f) - 2f * SideMargin;

			int separation = VanillaSeparation;
			float scale = 1f;
			if (count > 1 && count * ButtonWidth + (count - 1) * VanillaSeparation > available)
			{
				separation = Math.Max(MinSeparation, (int)((available - count * ButtonWidth) / (count - 1)));
				float width = count * ButtonWidth + (count - 1) * separation;
				scale = Math.Min(1f, available / width);
			}

			box.AddThemeConstantOverride("separation", separation);
			if (!row.HasMeta("ug_pivot"))
			{
				// Old buttons leave the row a frame later, so keep the scale pivot centered whenever it resizes.
				row.SetMeta("ug_pivot", true);
				row.Resized += () => row.PivotOffset = row.Size / 2f;
			}

			row.PivotOffset = row.Size / 2f;
			row.Scale = new Vector2(scale, scale);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not fit the rest-site options: {ex.Message}");
		}
	}

	internal enum Mood
	{
		Good,
		Jackpot,
		Neutral,
		Bad,
	}

	/// <summary>Vertical center of the result banner, as a fraction of the screen height.</summary>
	internal static float BannerY = 0.9f;

	private const float BubbleDrop = 110f;

	private static Control? _banner;
	private static readonly List<Control> RemoteBanners = [];

	/// <summary>
	/// A clear result banner: headline plus detail, colored by how it went. The local player's is large and stays about
	/// four seconds (click to dismiss); a teammate's is smaller, prefixed with their name, and stacks above. Display
	/// only, and never allowed to throw into the caller.
	/// </summary>
	internal static void ShowResultBanner(Player owner, string headline, string detail, Mood mood)
	{
		try
		{
			Log.Info($"[{ModInfo.Id}] Result for {owner.NetId}: {headline} | {detail}");
			if (NRun.Instance?.GlobalUi is not Control ui || !ui.IsInsideTree())
			{
				return;
			}

			bool local = LocalContext.IsMe(owner);
			if (!local)
			{
				string name = PlayerName(owner);
				headline = $"{name}: {headline}";
			}

			Color color = mood switch
			{
				Mood.Jackpot => new Color(1f, 0.82f, 0.25f),
				Mood.Good => new Color(0.55f, 0.95f, 0.55f),
				Mood.Bad => new Color(1f, 0.42f, 0.38f),
				_ => new Color(0.92f, 0.9f, 0.84f),
			};

			PanelContainer panel = new() { MouseFilter = Control.MouseFilterEnum.Stop, ZIndex = 50 };
			StyleBoxFlat style = new()
			{
				BgColor = new Color(0.06f, 0.05f, 0.07f, 0.9f),
				BorderColor = color with { A = 0.9f },
				ContentMarginLeft = local ? 36 : 20,
				ContentMarginRight = local ? 36 : 20,
				ContentMarginTop = local ? 14 : 8,
				ContentMarginBottom = local ? 14 : 8,
			};
			style.SetBorderWidthAll(local ? 3 : 2);
			style.SetCornerRadiusAll(10);
			panel.AddThemeStyleboxOverride("panel", style);

			VBoxContainer box = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
			box.AddThemeConstantOverride("separation", 2);
			Label head = EndlessConfigUi.MakeLabel(headline, local ? (mood == Mood.Jackpot ? 46 : 38) : 24, color);
			head.HorizontalAlignment = HorizontalAlignment.Center;
			box.AddChild(head);
			if (!string.IsNullOrEmpty(detail))
			{
				Label body = EndlessConfigUi.MakeLabel(detail, local ? 24 : 18, new Color(0.95f, 0.93f, 0.88f));
				body.HorizontalAlignment = HorizontalAlignment.Center;
				box.AddChild(body);
			}

			panel.AddChild(box);
			ui.AddChild(panel);

			if (local)
			{
				if (_banner != null && GodotObject.IsInstanceValid(_banner))
				{
					_banner.QueueFree();
				}

				_banner = panel;
			}
			else
			{
				RemoteBanners.RemoveAll(b => !GodotObject.IsInstanceValid(b));
				RemoteBanners.Add(panel);
			}

			panel.GuiInput += e =>
			{
				if (e is InputEventMouseButton { Pressed: true } && GodotObject.IsInstanceValid(panel))
				{
					panel.QueueFree();
				}
			};

			// Center it once its size is known; teammates' banners stack above the local one.
			Callable.From(() => PlaceBanner(panel, local)).CallDeferred();
			Tween tween = panel.CreateTween();
			panel.Modulate = new Color(1f, 1f, 1f, 0f);
			tween.TweenProperty(panel, "modulate:a", 1f, 0.18);
			tween.TweenInterval(local ? 4.0 : 3.5);
			tween.TweenCallback(Callable.From(() => panel.MouseFilter = Control.MouseFilterEnum.Ignore));
			tween.TweenProperty(panel, "modulate:a", 0f, 0.5);
			tween.TweenCallback(Callable.From(() =>
			{
				if (GodotObject.IsInstanceValid(panel))
				{
					panel.QueueFree();
				}
			}));
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Result banner failed: {ex.Message}");
		}
	}

	private static void PlaceBanner(Control panel, bool local)
	{
		if (!GodotObject.IsInstanceValid(panel))
		{
			return;
		}

		Vector2 screen = panel.GetViewportRect().Size;
		Vector2 size = panel.GetCombinedMinimumSize();
		panel.Size = size;
		float y = screen.Y * BannerY - size.Y / 2f;
		if (!local)
		{
			int index = Math.Max(0, RemoteBanners.IndexOf(panel));
			y -= (_banner != null && GodotObject.IsInstanceValid(_banner) ? _banner.Size.Y + 10f : 0f) + index * (size.Y + 8f);
		}

		panel.Position = new Vector2((screen.X - size.X) / 2f, Math.Clamp(y, 8f, screen.Y - size.Y - 8f));
	}

	private static string PlayerName(Player player)
	{
		try
		{
			string? name = MegaCrit.Sts2.Core.Platform.PlatformUtil.GetPlayerName(MegaCrit.Sts2.Core.Runs.RunManager.Instance.NetService.Platform, player.NetId);
			if (!string.IsNullOrWhiteSpace(name))
			{
				return name;
			}
		}
		catch
		{
			// Fall through to the character name.
		}

		return player.Character.Title.GetFormattedText();
	}

	/// <summary>A result bubble next to the player's character, where the game shows its own rest-site thought bubbles.</summary>
	internal static void ShowBubble(Player owner, string text)
	{
		try
		{
			if (string.IsNullOrEmpty(text) || NRestSiteRoom.Instance is not { } room)
			{
				return;
			}

			NRestSiteCharacter? character = room.Characters.FirstOrDefault(c => c.Player == owner);
			Vector2 position;
			DialogueSide side = DialogueSide.Right;
			if (character != null)
			{
				int index = CharacterIndex(character);
				Control anchor = index < 2 ? LeftAnchor(character) : RightAnchor(character);
				side = index is 0 or 3 ? DialogueSide.Right : DialogueSide.Left;
				// The game's thought-bubble spot, lowered so the bubble clears the option labels above.
				position = anchor.GlobalPosition + new Vector2(0f, BubbleDrop);
			}
			else
			{
				position = room.GetViewportRect().Size * new Vector2(0.5f, 0.6f);
			}

			NSpeechBubbleVfx? bubble = NSpeechBubbleVfx.Create(text, side, position, 3.5, VfxColor.White);
			if (bubble != null)
			{
				room.AddChildSafely(bubble);
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Rest-site bubble failed: {ex.Message}");
		}
	}
}
