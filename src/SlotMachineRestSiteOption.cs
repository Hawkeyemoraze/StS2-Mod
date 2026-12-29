using System.Globalization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace UnlimitedGameplay;

/// <summary>
/// Slot Machine: pay gold to spin for a random boon or bane. A spin does not use the rest action: it returns false to
/// the rest-site synchronizer (the same path as cancelling Smith), which leaves every option open, so a player can
/// spin and still rest or smith. Each rest site allows a limited number of spins.
/// <para>
/// <see cref="OnSelect"/> runs on every peer through the vanilla rest-site synchronizer. The outcome and any random
/// pick (relic rarity, potion, cards, curse, card to upgrade) come from a hash of the run seed, floor, player and spin
/// number, so peers agree without sharing RNG state and reloading a save replays the same spins. The rare-card pick
/// uses the game's synced player-choice screen. Sounds, the speech bubble and the upgrade VFX are presentation only,
/// started after the state change and never allowed to throw.
/// </para>
/// </summary>
public sealed class SlotMachineRestSiteOption : RestSiteOption
{
	internal const string IconPath = ForgeRestSiteOption.SmithIconPath;
	internal const int HealPercent = 15;
	internal const int MaxHpGain = 3;
	internal const int HpLoss = 6;

	internal enum Outcome
	{
		Jackpot,
		DoubleCoin,
		Relic,
		Potion,
		RareCard,
		Upgrade,
		Heal,
		MaxHp,
		Nothing,
		LoseHp,
		Curse,
		LoseGold,
		GrandPrize,
	}

	/// <summary>Gold instead of the grand prize relic when the player already has it: this many times the cost (at least 250).</summary>
	internal const int GrandPrizeGoldMultiplier = 10;

	internal static readonly string[] OutcomeLabels =
	[
		"Jackpot (3x cost in gold)", "Double coin (2x cost)", "Random relic", "Random potion", "Rare card choice",
		"Upgrade a random card", $"Heal {HealPercent}% max HP", $"+{MaxHpGain} max HP", "Nothing",
		$"Lose {HpLoss} HP", "Random curse", "Lose extra gold equal to the cost", "GRAND PRIZE: Miniature Tent",
	];

	internal static Outcome FromRoll(int roll, IReadOnlyList<int> weights)
	{
		int edge = 0;
		for (int i = 0; i < weights.Count; i++)
		{
			edge += weights[i];
			if (roll < edge)
			{
				return (Outcome)i;
			}
		}

		return (Outcome)(weights.Count - 1);
	}

	/// <summary>Sounds for a result, after the reels. Files from the game's res://debug_audio, or game FMOD events.</summary>
	internal static string[] SoundsFor(Outcome outcome) => outcome switch
	{
		Outcome.Jackpot => [ModSfx.GoldBig, ModSfx.Victory],
		Outcome.GrandPrize => [ModSfx.Victory, ModSfx.GoldBig, ModSfx.RelicGet],
		Outcome.DoubleCoin => [ModSfx.GoldBig],
		Outcome.Relic => [ModSfx.RelicGet],
		Outcome.Potion => [ModSfx.Potion],
		Outcome.RareCard => [ModSfx.Select],
		Outcome.Upgrade => [ModSfx.Smith],
		Outcome.Heal or Outcome.MaxHp => [ModSfx.Heal],
		Outcome.Nothing => [ModSfx.Deny],
		Outcome.LoseHp => [ModSfx.Hit],
		Outcome.Curse => [ModSfx.Doom],
		Outcome.LoseGold => [ModSfx.GoldSmall, ModSfx.Deny],
		_ => [],
	};

	internal static readonly string[] ReelSounds = [ModSfx.Deal, ModSfx.Tick];

	private int _spinsUsed;
	private Outcome? _lastOutcome;
	private string _lastText = string.Empty;

	/// <summary>Lab only: the outcome and text of this option's last spin.</summary>
	internal Outcome? LastOutcome => _lastOutcome;

	internal string LastText => _lastText;

	internal int SpinsUsed => _spinsUsed;

	public override string OptionId => "SLOTS";

	public override IEnumerable<string> AssetPaths =>
		[IconPath, .. new[] { ModSfx.Deal, ModSfx.Tick, ModSfx.Victory, ModSfx.RelicGet, ModSfx.Potion, ModSfx.Select, ModSfx.Smith, ModSfx.Deny, ModSfx.Hit, ModSfx.Doom }.Select(ModSfx.PathOf)];

	private RunSettings Settings => RunSettings.For(Owner.RunState);

	private int Cost => Settings.SlotCost;

	private int SpinsLeft => Math.Max(0, Settings.SlotSpins - _spinsUsed);

	public override bool IsEnabled => Settings.SlotsAvailable && SpinsLeft > 0 && Owner.Gold >= Cost;

	public override LocString Description
	{
		get
		{
			RunSettings settings = Settings;
			LocString text = new("rest_site_ui", IsEnabled ? "OPTION_SLOTS.description" : "OPTION_SLOTS.descriptionDisabled");
			text.Add("Cost", settings.SlotCost);
			text.Add("Spins", SpinsLeft);
			text.Add("MaxSpins", settings.SlotSpins);
			int[] w = settings.SlotRollWeights;
			int total = settings.SlotRollTotal;
			int good = w[(int)Outcome.Jackpot] + w[(int)Outcome.DoubleCoin] + w[(int)Outcome.Relic] + w[(int)Outcome.Potion]
				+ w[(int)Outcome.RareCard] + w[(int)Outcome.Upgrade] + w[(int)Outcome.Heal] + w[(int)Outcome.MaxHp];
			int bad = w[(int)Outcome.LoseHp] + w[(int)Outcome.Curse] + w[(int)Outcome.LoseGold];
			text.Add("Good", GambleRestSiteOption.Percent(good, total));
			text.Add("Bad", GambleRestSiteOption.Percent(bad, total));
			text.Add("Jackpot", GambleRestSiteOption.Percent(w[(int)Outcome.Jackpot], total));
			return text;
		}
	}

	internal const string DescriptionTemplate =
		"Pay {Cost} gold to pull the lever. {Spins} of {MaxSpins} spins left. Spinning doesn't use your rest.\n" +
		"{Good}%: Neow smiles (gold, relics, potions, rare cards, upgrades, healing; {Jackpot}% jackpot).\n" +
		"{Bad}%: the Spire takes its toll (HP, gold or a curse).";

	internal const string DisabledTemplate = "The machine falls silent. Spins cost {Cost} gold, {MaxSpins} per rest site; {Spins} left.";

	public SlotMachineRestSiteOption(Player owner)
		: base(owner)
	{
	}

	public override async Task<bool> OnSelect()
	{
		if (!IsEnabled)
		{
			return false;
		}

		RunSettings settings = Settings;
		int spin = _spinsUsed++;
		int cost = settings.SlotCost;
		if (cost > 0)
		{
			await PlayerCmd.LoseGold(cost, Owner, GoldLossType.Spent);
		}

		Outcome outcome = ForcedOutcome ?? FromRoll((int)(Hash(spin, "roll") % (ulong)Math.Max(1, settings.SlotRollTotal)), settings.SlotRollWeights);
		Rng rng = new(Hash(spin, "pick"));

		// The reels spin before the result lands, so the game's own gold/heal sounds don't give it away. Presentation
		// only (no state), and skipped where there is no rest-site screen.
		await SpinReels(outcome);
		(string text, CardModel? upgraded) = await Apply(Owner, outcome, cost, rng);
		_lastOutcome = outcome;
		_lastText = text;
		Log.Info($"[{ModInfo.Id}] Slot spin {spin + 1}/{settings.SlotSpins} by {Owner.NetId}: {outcome} \"{text}\" (gold {Owner.Gold}, hp {Owner.Creature.CurrentHp}/{Owner.Creature.MaxHp}).");

		Present(outcome, text, upgraded, cost, SpinsLeft);

		// Returning false keeps the rest action unused and every option open (see the class summary).
		return false;
	}

	/// <summary>Lab only: forces the next spins' outcome.</summary>
	internal static Outcome? ForcedOutcome { get; set; }

	/// <summary>
	/// Applies a decided outcome (shared by the rest site, the shop and the casino). Returns the flavour text and any
	/// upgraded card. Gold prizes are multiples of <paramref name="payout"/> (default: the price paid); the casino pays
	/// full-size prizes on a discounted spin.
	/// </summary>
	internal static async Task<(string Text, CardModel? Upgraded)> Apply(Player Owner, Outcome outcome, int cost, Rng rng, int? payout = null)
	{
		int pay = payout ?? cost;
		Creature creature = Owner.Creature;
		switch (outcome)
		{
			case Outcome.Jackpot:
				await PlayerCmd.GainGold(pay * 3, Owner);
				return ($"JACKPOT! Neow smiles upon you. +{pay * 3} gold!", null);

			case Outcome.GrandPrize:
			{
				if (!Owner.Relics.Any(r => r is MiniatureTent))
				{
					RelicModel tent = ModelDb.Relic<MiniatureTent>().ToMutable();
					await RelicCmd.Obtain(tent, Owner);
					return ($"THE SPIRE'S GRAND PRIZE! {tent.Title.GetFormattedText()} is yours: every rest site option, every time.", null);
				}

				int prize = Math.Max(pay * GrandPrizeGoldMultiplier, 250);
				await PlayerCmd.GainGold(prize, Owner);
				return ($"THE SPIRE'S GRAND PRIZE! You already own the Miniature Tent, so it pays out +{prize} gold instead.", null);
			}

			case Outcome.DoubleCoin:
				await PlayerCmd.GainGold(pay * 2, Owner);
				return ($"Coins spill from the reels. +{pay * 2} gold.", null);

			case Outcome.Relic:
			{
				RelicModel relic = RelicFactory.PullNextRelicFromFront(Owner, rng).ToMutable();
				await RelicCmd.Obtain(relic, Owner);
				return ($"A relic tumbles out: {relic.Title.GetFormattedText()}!", null);
			}

			case Outcome.Potion:
			{
				PotionModel potion = PotionFactory.CreateRandomPotionOutOfCombat(Owner, rng).ToMutable();
				var result = await PotionCmd.TryToProcure(potion, Owner);
				if (result.success)
				{
					return ($"A potion rattles loose: {potion.Title.GetFormattedText()}.", null);
				}

				if (cost > 0)
				{
					await PlayerCmd.GainGold(cost, Owner);
				}

				return ("Your belt is full. The machine spits your coin back.", null);
			}

			case Outcome.RareCard:
			{
				CardCreationOptions options = new CardCreationOptions(
						[Owner.Character.CardPool], CardCreationSource.Other, CardRarityOddsType.Uniform, c => c.Rarity == CardRarity.Rare)
					.WithFlags(CardCreationFlags.NoUpgradeRoll)
					.WithRngOverride(rng);
				List<CardModel> cards = CardFactory.CreateForReward(Owner, 3, options).Select(r => r.Card).ToList();
				if (cards.Count == 0)
				{
					return ("Rare visions flicker, then fade.", null);
				}

				CardModel? chosen = await CardSelectCmd.FromChooseACardScreen(new BlockingPlayerChoiceContext(), cards, Owner, canSkip: true);
				if (chosen == null)
				{
					return ("You let the rare vision fade.", null);
				}

				await CardPileCmd.Add(chosen, PileType.Deck);
				return ($"A rare vision takes shape: {chosen.Title}.", null);
			}

			case Outcome.Upgrade:
			{
				List<CardModel> upgradable = Owner.Deck.Cards.Where(c => c.IsUpgradable).ToList();
				if (upgradable.Count == 0)
				{
					return ("Sparks fly, but there is nothing left to sharpen.", null);
				}

				CardModel card = upgradable[rng.NextInt(upgradable.Count)];
				CardCmd.Upgrade(card, CardPreviewStyle.None);
				return ($"Sparks fly. {card.Title} is upgraded!", card);
			}

			case Outcome.Heal:
			{
				int amount = Math.Max(1, (int)Math.Ceiling(creature.MaxHp * HealPercent / 100m));
				await CreatureCmd.Heal(creature, amount);
				return ($"Warmth seeps from the machine. Heal {amount}.", null);
			}

			case Outcome.MaxHp:
				await CreatureCmd.GainMaxHp(creature, MaxHpGain);
				return ($"Ancient vigor flows into you. +{MaxHpGain} Max HP.", null);

			case Outcome.LoseHp:
			{
				// Never lethal: the machine wounds, it doesn't kill.
				int amount = Math.Min(HpLoss, Math.Max(0, creature.CurrentHp - 1));
				if (amount > 0)
				{
					await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), creature, amount, ValueProp.Unblockable | ValueProp.Unpowered, null, null);
				}

				return ($"The Spire takes its toll. -{amount} HP.", null);
			}

			case Outcome.Curse:
			{
				List<CardModel> curses = ModelDb.CardPool<CurseCardPool>()
					.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint)
					.Where(c => c.CanBeGeneratedByModifiers)
					.OrderBy(c => c.Id.Entry, StringComparer.Ordinal)
					.ToList();
				if (curses.Count == 0)
				{
					return ("The reels mock you.", null);
				}

				CardModel curse = curses[rng.NextInt(curses.Count)];
				await CardPileCmd.AddCursesToDeck([curse], Owner);
				return ($"Something wicked clings to you: {curse.Title}.", null);
			}

			case Outcome.LoseGold:
			{
				int amount = Math.Min(cost, Owner.Gold);
				if (amount > 0)
				{
					await PlayerCmd.LoseGold(amount, Owner, GoldLossType.Lost);
				}

				return ($"The machine is still hungry. -{amount} more gold.", null);
			}

			default:
				return ("The reels mock you.", null);
		}
	}

	private ulong Hash(int spin, string purpose) => Hash(Owner, spin, purpose);

	/// <summary>Deterministic per run seed, floor, player and spin, so every peer and every reload agrees.</summary>
	internal static ulong Hash(Player Owner, int spin, string purpose)
	{
		var state = Owner.RunState;
		string key = string.Join("|",
			"UnlimitedGameplaySlots",
			purpose,
			state.Rng.StringSeed ?? string.Empty,
			((EndlessLoop.GetModifier(state)?.FloorsBeforeLoop ?? 0) + state.TotalFloor).ToString(CultureInfo.InvariantCulture),
			Owner.NetId.ToString(CultureInfo.InvariantCulture),
			spin.ToString(CultureInfo.InvariantCulture));
		return StringHelper.GetDeterministicHashCode(key);
	}

	// ---- Presentation (never changes state) ----

	private async Task SpinReels(Outcome outcome)
	{
		try
		{
			if (NRestSiteRoom.Instance == null)
			{
				return;
			}

			if (LocalContext.IsMe(Owner) && EndlessConfig.SlotsAnimation)
			{
				await SlotReels.Play("SLOT MACHINE", SlotReels.For(outcome), MoodOf(outcome));
				return;
			}

			float volume = LocalContext.IsMe(Owner) ? 1f : 0.6f;
			ModSfx.Play(ModSfx.Deal, volume);
			// Never wait here: other peers apply the result at once, as for any vanilla purchase or rest choice.
			_ = TaskHelper.RunSafely(ModSfx.Ticks(6, 0.09f, 0.7f * volume));
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Slot reel sound failed: {ex.Message}");
		}
	}

	internal static string Headline(Outcome outcome) => outcome switch
	{
		Outcome.Jackpot => "JACKPOT!",
		Outcome.GrandPrize => "GRAND PRIZE!",
		Outcome.DoubleCoin => "DOUBLE COIN",
		Outcome.Relic => "RELIC",
		Outcome.Potion => "POTION",
		Outcome.RareCard => "RARE CARD",
		Outcome.Upgrade => "UPGRADE",
		Outcome.Heal => "HEAL",
		Outcome.MaxHp => "MAX HP",
		Outcome.Nothing => "NOTHING",
		Outcome.LoseHp => "WOUNDED",
		Outcome.Curse => "CURSED",
		Outcome.LoseGold => "ROBBED",
		_ => "SLOTS",
	};

	internal static RestSiteUi.Mood MoodOf(Outcome outcome) => outcome switch
	{
		Outcome.Jackpot or Outcome.GrandPrize => RestSiteUi.Mood.Jackpot,
		Outcome.Nothing => RestSiteUi.Mood.Neutral,
		Outcome.LoseHp or Outcome.Curse or Outcome.LoseGold => RestSiteUi.Mood.Bad,
		_ => RestSiteUi.Mood.Good,
	};

	internal static void ShowBanner(Player owner, Outcome outcome, string text, int cost, int spinsLeft) =>
		RestSiteUi.ShowResultBanner(owner, Headline(outcome), $"{text}  (spent {cost} gold, {spinsLeft} spin{(spinsLeft == 1 ? "" : "s")} left)", MoodOf(outcome));

	private void Present(Outcome outcome, string text, CardModel? upgraded, int cost, int spinsLeft)
	{
		try
		{
			ShowBanner(Owner, outcome, text, cost, spinsLeft);
			if (NRestSiteRoom.Instance == null)
			{
				return;
			}

			bool local = LocalContext.IsMe(Owner);
			TaskHelper.RunSafely(PresentAsync(outcome, text, upgraded, local ? 1f : 0.6f, local));
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Slot effect failed: {ex.Message}");
		}
	}

	private Task PresentAsync(Outcome outcome, string text, CardModel? upgraded, float volume, bool local)
	{
		try
		{
			foreach (string sound in SoundsFor(outcome))
			{
				ModSfx.Play(sound, outcome == Outcome.Jackpot ? 1.2f * volume : volume);
			}

			ShowBubble(text);
			if (local && upgraded != null)
			{
				NRun.Instance?.GlobalUi.CardPreviewContainer.AddChildSafely(NCardSmithVfx.Create([upgraded]));
			}

			if (local)
			{
				RefreshButton();
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Slot effect failed: {ex.Message}");
		}

		return Task.CompletedTask;
	}

	private void ShowBubble(string text) => RestSiteUi.ShowBubble(Owner, text);

	private static readonly AccessTools.FieldRef<NRestSiteButton, bool> Unclickable = AccessTools.FieldRefAccess<NRestSiteButton, bool>("_isUnclickable");

	/// <summary>Greys the button out once the spins or gold run out (the game only checks IsEnabled when it builds buttons).</summary>
	private void RefreshButton()
	{
		if (NRestSiteRoom.Instance?.GetButtonForOption(this) is not { } button || !button.IsValid())
		{
			return;
		}

		Unclickable(button) = !IsEnabled;
		AccessTools.Method(typeof(NRestSiteButton), "Reload")?.Invoke(button, null);
		button.RefreshTextState();
	}

	// ---- Registration ----

	/// <summary>Harmony postfix on RestSiteOption.Generate.</summary>
	internal static void AddToRestSite(Player player, List<RestSiteOption> __result)
	{
		if (RunSettings.For(player.RunState).SlotsAvailable && !__result.Any(o => o is SlotMachineRestSiteOption))
		{
			__result.Add(new SlotMachineRestSiteOption(player));
		}
	}

	/// <summary>Harmony postfix on RestSiteOption.Icon: the mod's own art, or Smith's if it can't load.</summary>
	internal static void SlotIcon(RestSiteOption __instance, ref Texture2D __result)
	{
		if (__instance is SlotMachineRestSiteOption)
		{
			__result = RestSiteUi.Icon(RestSiteUi.SlotsIcon) ?? MegaCrit.Sts2.Core.Assets.PreloadManager.Cache.GetTexture2D(IconPath);
		}
	}
}
