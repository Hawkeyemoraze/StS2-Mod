using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace UnlimitedGameplay;

/// <summary>
/// Upgrade lottery: pick an upgradable card and roll for several upgrades at once, at the risk of losing all of
/// its upgrades or the card itself. Uses one Rest Site choice, like Smith.
/// <para>
/// The roll is a hash of the run seed, floor, player and card, not a shared RNG draw, so every multiplayer peer gets
/// the same result no matter in which order players act, and reloading a save can't re-roll it.
/// </para>
/// </summary>
public sealed class GambleRestSiteOption : RestSiteOption
{
	internal enum Outcome
	{
		Destroyed,
		LostUpgrades,
		Plus2,
		Plus3,
		Plus4,
		Jackpot,
	}

	/// <summary>
	/// Maps a roll in [0, sum of weights) to an outcome; weights are in <see cref="Outcome"/> order. With the default
	/// weights (summing to 100) this is v1.2.0's table: 10% destroyed, 20% lose upgrades, 25% +2, 25% +3, 15% +4, 5% jackpot.
	/// </summary>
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

	internal static Outcome FromRoll(int roll) => FromRoll(roll, RunSettings.Default.GambleWeights);

	/// <summary>The rest-site description with the run's live odds.</summary>
	internal const string OddsTemplate =
		"Risk one card for several upgrades at once.\n" +
		"{Plus2}%: +2 upgrades. {Plus3}%: +3. {Plus4}%: +4. {Jackpot}%: Jackpot, +{JackpotSize}.\n" +
		"{Lose}%: the card loses all its upgrades. {Destroy}%: the card is destroyed.";

	internal static string Percent(int weight, int total) =>
		total <= 0 ? "0" : Math.Round(weight * 100m / total, 1).ToString("0.#", CultureInfo.InvariantCulture);

	internal static int UpgradesFor(Outcome outcome, RunSettings settings) => outcome switch
	{
		Outcome.Plus2 => 2,
		Outcome.Plus3 => 3,
		Outcome.Plus4 => 4,
		Outcome.Jackpot => settings.JackpotUpgrades,
		_ => 0,
	};

	internal static int UpgradesFor(Outcome outcome) => UpgradesFor(outcome, RunSettings.Default);

	private RunSettings Settings => RunSettings.For(Owner.RunState);

	public override LocString Description
	{
		get
		{
			LocString text = base.Description;
			if (IsEnabled)
			{
				RunSettings settings = Settings;
				int[] w = settings.GambleWeights;
				int total = settings.GambleWeightTotal;
				text.Add("Destroy", Percent(w[0], total));
				text.Add("Lose", Percent(w[1], total));
				text.Add("Plus2", Percent(w[2], total));
				text.Add("Plus3", Percent(w[3], total));
				text.Add("Plus4", Percent(w[4], total));
				text.Add("Jackpot", Percent(w[5], total));
				text.Add("JackpotSize", settings.JackpotUpgrades);
			}

			return text;
		}
	}

	private CardModel? _card;
	private Outcome? _outcome;

	/// <summary>Sounds for a result, in play order (after the roll's ticking).</summary>
	internal static string[] SoundsFor(Outcome outcome) => outcome switch
	{
		Outcome.Destroyed => [ModSfx.Shatter, ModSfx.Exhaust],
		Outcome.LostUpgrades => [ModSfx.Shatter, ModSfx.Deny],
		Outcome.Jackpot => [ModSfx.Smith, ModSfx.Victory],
		_ => [ModSfx.Smith],
	};

	private async Task PlayResultSounds(float volume, bool reelsPlayed = false)
	{
		if (!reelsPlayed)
		{
			ModSfx.Play(ModSfx.Deal, volume);
			await ModSfx.Ticks(4, 0.12f, 0.7f * volume);
		}

		if (_outcome is { } outcome)
		{
			foreach (string sound in SoundsFor(outcome))
			{
				ModSfx.Play(sound, outcome == Outcome.Jackpot ? 1.2f * volume : volume);
			}
		}
	}
	private string _resultText = string.Empty;
	private string _headline = string.Empty;
	private string _detail = string.Empty;
	private RestSiteUi.Mood _mood = RestSiteUi.Mood.Neutral;
	private bool _upgraded;

	public override string OptionId => "GAMBLE";

	public override IEnumerable<string> AssetPaths =>
		[ForgeRestSiteOption.SmithIconPath, .. new[] { ModSfx.Deal, ModSfx.Tick, ModSfx.Smith, ModSfx.Victory, ModSfx.Shatter, ModSfx.Exhaust, ModSfx.Deny }.Select(ModSfx.PathOf)];

	public override bool IsEnabled => Owner.Deck.UpgradableCardCount != 0;

	public GambleRestSiteOption(Player owner)
		: base(owner)
	{
	}

	public override async Task<bool> OnSelect()
	{
		CardSelectorPrefs prefs = new(new LocString("rest_site_ui", "OPTION_GAMBLE.prompt"), 1)
		{
			Cancelable = true,
			RequireManualConfirmation = true,
		};
		CardModel? card = (await CardSelectCmd.FromDeckForUpgrade(Owner, prefs)).FirstOrDefault();
		if (card == null || !card.IsUpgradable)
		{
			return false;
		}

		_card = card;
		string title = card.Title;
		int before = card.CurrentUpgradeLevel;
		RunSettings settings = Settings;
		if (!settings.GambleAvailable)
		{
			return false;
		}

		Outcome outcome = FromRoll(Roll(card, settings.GambleWeightTotal), settings.GambleWeights);

		// An Eternal card can't leave the deck, so its worst case is losing its upgrades.
		if (outcome == Outcome.Destroyed && !card.IsRemovable)
		{
			outcome = Outcome.LostUpgrades;
		}

		switch (outcome)
		{
			case Outcome.Destroyed:
				await CardPileCmd.RemoveFromDeck(card, showPreview: LocalContext.IsMe(Owner));
				_resultText = $"Busted! {title} was destroyed.";
				(_headline, _detail, _mood) = ("DESTROYED", $"{title} (level {before}) shattered and left your deck.", RestSiteUi.Mood.Bad);
				break;

			case Outcome.LostUpgrades:
				if (card.CurrentUpgradeLevel > 0)
				{
					card.RemoveAllUpgradesInternal();
					_resultText = $"Unlucky! {title} lost all {before} upgrade{(before == 1 ? "" : "s")}.";
					(_headline, _detail, _mood) = ("UPGRADES LOST", $"{title}: level {before} -> 0", RestSiteUi.Mood.Bad);
				}
				else
				{
					_resultText = $"Unlucky! {title} gained nothing.";
					(_headline, _detail, _mood) = ("NOTHING GAINED", $"{title} stays at level 0", RestSiteUi.Mood.Bad);
				}

				break;

			default:
				int gained = 0;
				for (int i = 0; i < UpgradesFor(outcome, settings) && card.IsUpgradable; i++)
				{
					CardCmd.Upgrade(card, CardPreviewStyle.None);
					gained++;
				}

				_upgraded = gained > 0;
				_resultText = outcome == Outcome.Jackpot
					? $"JACKPOT! {title} +{gained}!"
					: $"{title} +{gained}!";
				_headline = outcome == Outcome.Jackpot ? $"JACKPOT! +{gained} UPGRADES" : $"+{gained} UPGRADE{(gained == 1 ? "" : "S")}";
				_detail = $"{title}: level {before} -> {card.CurrentUpgradeLevel}";
				_mood = outcome == Outcome.Jackpot ? RestSiteUi.Mood.Jackpot : gained > 0 ? RestSiteUi.Mood.Good : RestSiteUi.Mood.Neutral;
				if (_upgraded)
				{
					await Hook.AfterRestSiteSmith(Owner.RunState, Owner);
				}

				break;
		}

		_outcome = outcome;
		Log.Info($"[{ModInfo.Id}] Gamble by {Owner.NetId}: {card.Id.Entry} level {before} -> {outcome} (level {card.CurrentUpgradeLevel}).");
		return true;
	}

	/// <summary>A roll in [0, total): with the default total of 100 this is exactly v1.2.0's roll.</summary>
	private int Roll(CardModel card, int total)
	{
		RollContext run = new(Owner);
		int deckIndex = Owner.Deck.Cards.ToList().IndexOf(card);
		string key = string.Join("|",
			"UnlimitedGameplayGamble",
			run.Seed,
			run.Floor.ToString(CultureInfo.InvariantCulture),
			Owner.NetId.ToString(CultureInfo.InvariantCulture),
			card.Id.Entry,
			deckIndex.ToString(CultureInfo.InvariantCulture),
			card.CurrentUpgradeLevel.ToString(CultureInfo.InvariantCulture));
		return (int)(StringHelper.GetDeterministicHashCode(key) % (ulong)Math.Max(1, total));
	}

	public override async Task DoLocalPostSelectVfx(CancellationToken ct = default)
	{
		// The reels land on the result that OnSelect already applied; display only.
		bool reels = EndlessConfig.SlotsAnimation && _outcome != null;
		if (reels)
		{
			await SlotReels.Play("GAMBLE UPGRADE", SlotReels.For(_outcome!.Value), _mood);
		}

		try
		{
			if (_upgraded && _card != null)
			{
				NRun.Instance?.GlobalUi.CardPreviewContainer.AddChildSafely(NCardSmithVfx.Create([_card]));
			}

			ShowResultBubble();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Gamble effect failed: {ex.Message}");
		}

		await PlayResultSounds(1f, reels);
		await Cmd.CustomScaledWait(1.5f, 2.5f, ignoreCombatEnd: false, ct);
	}

	public override Task DoRemotePostSelectVfx()
	{
		try
		{
			ShowResultBubble();
			// A teammate's gamble is heard too, a little quieter, without holding up this player's screen.
			TaskHelper.RunSafely(PlayResultSounds(0.6f));
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Gamble effect failed: {ex.Message}");
		}

		return Task.CompletedTask;
	}

	private void ShowResultBubble()
	{
		RestSiteUi.ShowBubble(Owner, _resultText);
		RestSiteUi.ShowResultBanner(Owner, _headline, _detail, _mood);
	}

	/// <summary>Lab only: the last result's banner text.</summary>
	internal string LastBanner => $"{_headline} | {_detail}";

	/// <summary>Harmony postfix on RestSiteOption.Generate.</summary>
	internal static void AddToRestSite(Player player, List<RestSiteOption> __result)
	{
		if (ModEntry.UpgradesReady && RunSettings.For(player.RunState).GambleAvailable && !__result.Any(o => o is GambleRestSiteOption))
		{
			__result.Add(new GambleRestSiteOption(player));
		}
	}

	/// <summary>Harmony postfix on RestSiteOption.Icon: the mod's own art, or Smith's if it can't load.</summary>
	internal static void GambleIcon(RestSiteOption __instance, ref Texture2D __result)
	{
		if (__instance is GambleRestSiteOption)
		{
			__result = RestSiteUi.Icon(RestSiteUi.GambleIcon) ?? MegaCrit.Sts2.Core.Assets.PreloadManager.Cache.GetTexture2D(ForgeRestSiteOption.SmithIconPath);
		}
	}

	/// <summary>Reads the seed and floor for the roll.</summary>
	private readonly struct RollContext
	{
		public RollContext(Player owner)
		{
			var state = owner.RunState;
			Seed = state.Rng.StringSeed ?? string.Empty;
			Floor = (EndlessLoop.GetModifier(state)?.FloorsBeforeLoop ?? 0) + state.TotalFloor;
		}

		public string Seed { get; }

		public int Floor { get; }
	}
}
