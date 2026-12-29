using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace UnlimitedGameplay;

/// <summary>
/// The Slot Machine in the shop. It is a merchant entry like a card or relic, appended to every player's normal shop
/// inventory on every peer, so it gets a vanilla purchase id and each spin travels through the game's own
/// <c>MerchantEntryPurchasedMessage</c>. The spin itself is the rest site's logic (same outcomes, weights, cost and
/// sounds) with its own deterministic hash key and a per-visit spin limit.
/// </summary>
public sealed class SlotMachineShopEntry : MerchantEntry
{
	private int _spinsUsed;

	public SlotMachineShopEntry(Player player)
		: base(player)
	{
		CalcCost();
	}

	private RunSettings Settings => RunSettings.For(Player.RunState);

	internal int SpinsUsed => _spinsUsed;

	internal int SpinsLeft => Math.Max(0, Settings.SlotShopSpins - _spinsUsed);

	internal SlotMachineRestSiteOption.Outcome? LastOutcome { get; private set; }

	internal string LastText { get; private set; } = string.Empty;

	public override bool IsStocked => Settings.SlotsAvailable && SpinsLeft > 0;

	/// <summary>The configured price exactly; shop discounts don't apply to a gamble.</summary>
	public override int Cost => Settings.SlotCost;

	public override void CalcCost() => _cost = Settings.SlotCost;

	protected override async Task<(bool, int)> OnTryPurchaseInternal(MerchantInventory? inventory, bool ignoreCost)
	{
		RunSettings settings = Settings;
		int spin = _spinsUsed++;
		int cost = ignoreCost ? 0 : settings.SlotCost;
		if (cost > 0)
		{
			await PlayerCmd.LoseGold(cost, Player, GoldLossType.Spent);
		}

		var outcome = SlotMachineRestSiteOption.ForcedOutcome ?? SlotMachineRestSiteOption.FromRoll(
			(int)(SlotMachineRestSiteOption.Hash(Player, spin, "shop-roll") % (ulong)Math.Max(1, settings.SlotRollTotal)), settings.SlotRollWeights);
		Rng rng = new(SlotMachineRestSiteOption.Hash(Player, spin, "shop-pick"));
		await SpinReels(outcome);
		(string text, CardModel? upgraded) = await SlotMachineRestSiteOption.Apply(Player, outcome, cost, rng);
		LastOutcome = outcome;
		LastText = text;
		Log.Info($"[{ModInfo.Id}] Shop slot spin {spin + 1}/{settings.SlotShopSpins} by {Player.NetId}: {outcome} \"{text}\" (gold {Player.Gold}, hp {Player.Creature.CurrentHp}/{Player.Creature.MaxHp}).");
		Present(outcome, text, upgraded, cost);
		return (true, cost);
	}

	/// <summary>Lab only (outside a run): the purchase's own stock and gold checks, then the spin.</summary>
	internal async Task<bool> SpinForLab()
	{
		if (!IsStocked || !EnoughGold)
		{
			return false;
		}

		return (await OnTryPurchaseInternal(null, ignoreCost: false)).Item1;
	}

	// The machine stays put after a spin; the spin limit is what runs out.
	protected override void ClearAfterPurchase()
	{
	}

	protected override void RestockAfterPurchase(MerchantInventory? inventory)
	{
	}

	private async Task SpinReels(SlotMachineRestSiteOption.Outcome outcome)
	{
		try
		{
			if (NMerchantRoom.Instance == null)
			{
				return;
			}

			if (LocalContext.IsMe(Player) && EndlessConfig.SlotsAnimation)
			{
				await SlotReels.Play("SLOT MACHINE", SlotReels.For(outcome), SlotMachineRestSiteOption.MoodOf(outcome));
				return;
			}

			float volume = LocalContext.IsMe(Player) ? 1f : 0.6f;
			ModSfx.Play(ModSfx.Deal, volume);
			// Never wait here: other peers apply the result at once, as for any vanilla purchase or rest choice.
			_ = TaskHelper.RunSafely(ModSfx.Ticks(6, 0.09f, 0.7f * volume));
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Shop slot reel sound failed: {ex.Message}");
		}
	}

	private void Present(SlotMachineRestSiteOption.Outcome outcome, string text, CardModel? upgraded, int cost)
	{
		try
		{
			SlotMachineRestSiteOption.ShowBanner(Player, outcome, text, cost, SpinsLeft);
			bool local = LocalContext.IsMe(Player);
			float volume = local ? 1f : 0.6f;
			foreach (string sound in SlotMachineRestSiteOption.SoundsFor(outcome))
			{
				ModSfx.Play(sound, outcome == SlotMachineRestSiteOption.Outcome.Jackpot ? 1.2f * volume : volume);
			}

			if (local && upgraded != null)
			{
				NRun.Instance?.GlobalUi.CardPreviewContainer.AddChildSafely(NCardSmithVfx.Create([upgraded]));
			}

			SlotMachineShop.Refresh();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Shop slot effect failed: {ex.Message}");
		}
	}
}

/// <summary>Adds the machine to shops and draws its button in the merchant room.</summary>
internal static class SlotMachineShop
{
	private static Control? _button;
	private static Label? _label;
	private static SlotMachineShopEntry? _entry;
	private static bool _spinning;

	/// <summary>Harmony postfix on MerchantInventory.CreateForNormalMerchant (runs for every player on every peer).</summary>
	internal static void AddToShop(Player player, MerchantInventory __result)
	{
		try
		{
			if (!ModEntry.UpgradesReady || !RunSettings.For(player.RunState).SlotsAvailable || RunSettings.For(player.RunState).SlotShopSpins <= 0)
			{
				return;
			}

			SlotMachineShopEntry entry = new(player);
			__result.testEntries.Add(entry);
			entry.Id = (uint)(__result.AllEntries.Count - 1);
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Could not add the Slot Machine to the shop: {ex}");
		}
	}

	internal static SlotMachineShopEntry? LocalEntry()
	{
		try
		{
			return RunManager.Instance.MerchantSynchronizer?.GetLocalInventory()?.testEntries.OfType<SlotMachineShopEntry>().FirstOrDefault();
		}
		catch
		{
			return null;
		}
	}

	/// <summary>Spins through the game's synced purchase path, as a click on the button does.</summary>
	internal static async Task<bool> SpinLocal()
	{
		if (LocalEntry() is not { } entry || _spinning)
		{
			return false;
		}

		// Like the shop's own slots, a sold-out or unaffordable machine is never sent to the purchase path (the merchant's
		// failure dialogue has no line for "out of stock" and throws).
		if (!entry.IsStocked || !entry.EnoughGold)
		{
			ModSfx.Play(ModSfx.Deny, 0.8f);
			return false;
		}

		_spinning = true;
		try
		{
			return await RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);
		}
		finally
		{
			_spinning = false;
			Refresh();
		}
	}

	/// <summary>Harmony postfix on NMerchantRoom._Ready: the machine stands on the left of the shop floor.</summary>
	internal static void AddButton(NMerchantRoom __instance)
	{
		try
		{
			_entry = LocalEntry();
			if (_entry == null || __instance.GetNodeOrNull<Control>("SceneContainer") is not { } scene)
			{
				return;
			}

			Control root = new()
			{
				Name = "UnlimitedGameplaySlotMachine",
				AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
				OffsetLeft = ButtonOffset.X, OffsetTop = ButtonOffset.Y, OffsetRight = ButtonOffset.X + 230f, OffsetBottom = ButtonOffset.Y + 200f,
				MouseFilter = Control.MouseFilterEnum.Stop,
				MouseDefaultCursorShape = Control.CursorShape.PointingHand,
				PivotOffset = new Vector2(115f, 80f),
				TooltipText = string.Empty,
			};
			TextureRect icon = new()
			{
				Texture = RestSiteUi.Icon(RestSiteUi.SlotsIcon),
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				Size = new Vector2(230f, 152f),
				MouseFilter = Control.MouseFilterEnum.Ignore,
			};
			root.AddChild(icon);
			_label = EndlessConfigUi.MakeLabel(string.Empty, 22, new Color(0.83f, 0.71f, 0.36f));
			_label.HorizontalAlignment = HorizontalAlignment.Center;
			_label.Position = new Vector2(-30f, 152f);
			_label.Size = new Vector2(290f, 48f);
			root.AddChild(_label);

			root.MouseEntered += () => root.CreateTween().TweenProperty(root, "scale", Vector2.One * 1.06f, 0.08);
			root.MouseExited += () => root.CreateTween().TweenProperty(root, "scale", Vector2.One, 0.08);
			root.GuiInput += e =>
			{
				if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
				{
					TaskHelper.RunSafely(SpinLocal());
				}
			};

			scene.AddChild(root);
			_button = root;
			// Leaving the shop drops the references, so the finished run (player, deck) isn't kept alive until the next shop.
			root.TreeExiting += () =>
			{
				_entry = null;
				_button = null;
				_label = null;
			};
			Refresh();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Shop Slot Machine button failed: {ex.Message}");
		}
	}

	/// <summary>Where the machine stands, relative to the screen center (design pixels).</summary>
	internal static Vector2 ButtonOffset = new(-860f, -250f);

	internal static Control? Button => _button != null && GodotObject.IsInstanceValid(_button) ? _button : null;

	internal static void Refresh()
	{
		try
		{
			if (Button is not { } button || _label == null || !GodotObject.IsInstanceValid(_label) || _entry == null)
			{
				return;
			}

			bool usable = _entry.IsStocked && _entry.EnoughGold;
			_label.Text = _entry.IsStocked
				? $"Slot Machine: {_entry.Cost} gold\n{_entry.SpinsLeft} spin{(_entry.SpinsLeft == 1 ? "" : "s")} left"
				: "Slot Machine\nout of spins";
			button.Modulate = usable ? Colors.White : new Color(0.55f, 0.55f, 0.55f, 0.9f);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Shop Slot Machine refresh failed: {ex.Message}");
		}
	}
}
