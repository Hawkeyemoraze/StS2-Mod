using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using Slot = UnlimitedGameplay.SlotMachineRestSiteOption.Outcome;
using Gamble = UnlimitedGameplay.GambleRestSiteOption.Outcome;

namespace UnlimitedGameplay;

/// <summary>
/// The Casino: a "?" room offering the Slot Machine and Gamble Upgrade, cheaper and with better odds (pre-run
/// settings, from the host's snapshot). Per-player (not shared) like most events: every peer runs each player's choices
/// through the game's event synchronizer, and every roll is a hash of the run seed, floor, player and a counter, so
/// all peers agree and reloading the save replays the same results. Gold prizes stay full size on a discounted spin.
/// Appears through the event pool and, with the "chance per ? room" setting, in place of a "?" event (once per run or
/// endless loop). Gambling here never counts as smithing at a rest site.
/// </summary>
public sealed class UnlimitedCasino : EventModel
{
	internal const string Key = "UNLIMITED_CASINO";
	/// <summary>The event portrait (3440x1616, like the vanilla ones): a back-room gambling den, from tools/art/make_casino_portrait.py.</summary>
	private const string PortraitFile = "unlimited_casino.png";

	/// <summary>Fallback if the portrait can't be loaded: the rest-site Slot Machine icon.</summary>
	private const string FallbackPortraitFile = RestSiteUi.SlotsIcon;

	private int _spins;
	private int _gambles;
	private string _result = string.Empty;

	/// <summary>Lab only: forces the outcomes.</summary>
	internal static Slot? ForcedSlot { get; set; }
	internal static Gamble? ForcedGamble { get; set; }

	/// <summary>Lab only: the last result's headline.</summary>
	internal string LastHeadline { get; private set; } = string.Empty;

	internal int SpinsUsed => _spins;

	/// <summary>Lab only: pages shown so far (each finished choice shows one).</summary>
	internal int Pages { get; private set; }
	internal int GamblesUsed => _gambles;

	private RunSettings Settings => RunSettings.For(Owner?.RunState);

	protected override IEnumerable<DynamicVar> CanonicalVars =>
	[
		new StringVar("Price"),
		new StringVar("FullPrice"),
		new StringVar("Spins"),
		new StringVar("Gambles"),
		new StringVar("Result"),
		new StringVar("Odds"),
	];

	public override bool IsAllowed(IRunState runState) => ModEntry.UpgradesReady && RunSettings.For(runState).CasinoAvailable;

	public override void CalculateVars() => UpdateVars();

	protected override IReadOnlyList<EventOption> GenerateInitialOptions() => Options();

	// The portrait is the mod's own art (embedded in the DLL), not a file in the game's event folder.
	public override IEnumerable<string> GetAssetPaths(IRunState runState) =>
		base.GetAssetPaths(runState).Where(path => !path.Contains("events/" + Key.ToLowerInvariant(), StringComparison.OrdinalIgnoreCase)).ToList();

	/// <summary>
	/// Harmony prefix on EventModel.CreateInitialPortrait and CreateInitialPhobiaModePortrait (the casino has no
	/// phobia-mode variant, so both get the same image).
	/// </summary>
	internal static bool Portrait(EventModel __instance, ref Texture2D __result)
	{
		if (__instance is not UnlimitedCasino
			|| (RestSiteUi.Texture("events", PortraitFile) ?? RestSiteUi.Texture("rest_site", FallbackPortraitFile)) is not { } art)
		{
			return true;
		}

		__result = art;
		return false;
	}

	/// <summary>Harmony postfix on ModelDb.AllSharedEvents: the casino can turn up in every act's event pool.</summary>
	internal static void AddToSharedEvents(ref IEnumerable<EventModel> __result) => __result = __result.Append(ModelDb.Event<UnlimitedCasino>()).ToList();

	/// <summary>From EndlessRunModifier.ModifyNextEvent: some "?" rooms become the casino (once per run or loop).</summary>
	internal static EventModel MaybeReplace(RunState state, EventModel current)
	{
		try
		{
			RunSettings settings = RunSettings.For(state);
			UnlimitedCasino casino = ModelDb.Event<UnlimitedCasino>();
			if (current is UnlimitedCasino || settings.CasinoChancePercent <= 0 || !casino.IsAllowed(state) || state.VisitedEventIds.Contains(casino.Id))
			{
				return current;
			}

			string key = string.Join("|", "UnlimitedGameplayCasino", state.Rng.StringSeed ?? string.Empty, Floor(state).ToString(CultureInfo.InvariantCulture));
			if (StringHelper.GetDeterministicHashCode(key) % 100 < (ulong)settings.CasinoChancePercent)
			{
				Log.Info($"[{ModInfo.Id}] Floor {Floor(state)}: this \"?\" room is the Casino (instead of {current.Id.Entry}).");
				return casino;
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Casino check failed: {ex.Message}");
		}

		return current;
	}

	private static int Floor(IRunState state) => (EndlessLoop.GetModifier(state)?.FloorsBeforeLoop ?? 0) + state.TotalFloor;

	// ---- Odds -------------------------------------------------------------------------------------------------------

	/// <summary>Bad results scaled by the bad-luck %, jackpots by the reverse (tenths of a point, Outcome order).</summary>
	internal static int[] SlotWeights(RunSettings s)
	{
		int[] w = s.SlotRollWeights;
		foreach (Slot bad in new[] { Slot.Nothing, Slot.LoseHp, Slot.Curse, Slot.LoseGold })
		{
			w[(int)bad] = w[(int)bad] * s.CasinoBadOddsPercent / 100;
		}

		foreach (Slot good in new[] { Slot.Jackpot, Slot.GrandPrize })
		{
			w[(int)good] = w[(int)good] * (200 - s.CasinoBadOddsPercent) / 100;
		}

		return w;
	}

	internal static int[] GambleWeights(RunSettings s)
	{
		int[] w = s.GambleWeights;
		w[(int)Gamble.Destroyed] = w[(int)Gamble.Destroyed] * s.CasinoBadOddsPercent / 100;
		w[(int)Gamble.LostUpgrades] = w[(int)Gamble.LostUpgrades] * s.CasinoBadOddsPercent / 100;
		w[(int)Gamble.Jackpot] = w[(int)Gamble.Jackpot] * (200 - s.CasinoBadOddsPercent) / 100;
		return w;
	}

	private static string Percent(int[] weights, IEnumerable<int> which)
	{
		int total = weights.Sum();
		return total <= 0 ? "0" : (which.Sum(i => weights[i]) * 100m / total).ToString("0.#", CultureInfo.InvariantCulture);
	}

	// ---- Options ----------------------------------------------------------------------------------------------------

	private bool CanSpin => Owner is { } p && Settings is var s && s.SlotsAvailable && _spins < s.CasinoSpins && p.Gold >= s.CasinoCost;

	private bool CanGamble => Owner is { } p && Settings is var s && s.GambleAvailable && _gambles < s.CasinoGambles && p.Gold >= s.CasinoCost
		&& p.Deck.UpgradableCardCount > 0;

	private IReadOnlyList<EventOption> Options()
	{
		RunSettings s = Settings;
		List<EventOption> options = new();
		if (s.SlotsAvailable && s.CasinoSpins > 0)
		{
			options.Add(CanSpin
				? new EventOption(this, Spin, $"{Key}.pages.INITIAL.options.SLOTS")
				: new EventOption(this, null, $"{Key}.pages.ALL.options.SLOTS_LOCKED"));
		}

		if (s.GambleAvailable && s.CasinoGambles > 0)
		{
			options.Add(CanGamble
				? new EventOption(this, GambleUpgrade, $"{Key}.pages.INITIAL.options.GAMBLE")
				: new EventOption(this, null, $"{Key}.pages.ALL.options.GAMBLE_LOCKED"));
		}

		options.Add(new EventOption(this, Leave, $"{Key}.pages.INITIAL.options.LEAVE"));
		return options;
	}

	private void UpdateVars()
	{
		RunSettings s = Settings;
		Set("Price", s.CasinoCost.ToString(CultureInfo.InvariantCulture));
		Set("FullPrice", s.SlotCost.ToString(CultureInfo.InvariantCulture));
		Set("Spins", Math.Max(0, s.CasinoSpins - _spins).ToString(CultureInfo.InvariantCulture));
		Set("Gambles", Math.Max(0, s.CasinoGambles - _gambles).ToString(CultureInfo.InvariantCulture));
		Set("Result", _result);
		int[] slots = SlotWeights(s);
		int[] gamble = GambleWeights(s);
		Set("Odds", $"Slots: {Percent(slots, [(int)Slot.Jackpot, (int)Slot.GrandPrize])}% jackpot, {Percent(slots, [(int)Slot.LoseHp, (int)Slot.Curse, (int)Slot.LoseGold])}% bad. " +
			$"Gamble: {Percent(gamble, [(int)Gamble.Jackpot])}% jackpot, {Percent(gamble, [(int)Gamble.Destroyed])}% destroyed.");
	}

	private void Set(string name, string value)
	{
		if (DynamicVars.TryGetValue(name, out DynamicVar? v) && v is StringVar s)
		{
			s.StringValue = value;
		}
	}

	private void ShowPage()
	{
		UpdateVars();
		SetEventState(L10NLookup($"{Key}.pages.RESULT.description"), Options());
		Pages++;
	}

	private Task Leave()
	{
		SetEventFinished(L10NLookup($"{Key}.pages.LEAVE.description"));
		Pages++;
		return Task.CompletedTask;
	}

	// ---- Slot Machine -----------------------------------------------------------------------------------------------

	private async Task Spin()
	{
		Player owner = Owner!;
		RunSettings s = Settings;
		if (!CanSpin)
		{
			ShowPage();
			return;
		}

		int spin = _spins++;
		int cost = s.CasinoCost;
		if (cost > 0)
		{
			await PlayerCmd.LoseGold(cost, owner, GoldLossType.Spent);
		}

		int[] weights = SlotWeights(s);
		Slot outcome = ForcedSlot ?? SlotMachineRestSiteOption.FromRoll(
			(int)(SlotMachineRestSiteOption.Hash(owner, spin, "casino-roll") % (ulong)Math.Max(1, weights.Sum())), weights);
		Rng rng = new(SlotMachineRestSiteOption.Hash(owner, spin, "casino-pick"));
		await Reels("CASINO SLOTS", SlotReels.For(outcome), SlotMachineRestSiteOption.MoodOf(outcome));
		(string text, CardModel? upgraded) = await SlotMachineRestSiteOption.Apply(owner, outcome, cost, rng, s.SlotCost);
		int left = Math.Max(0, s.CasinoSpins - _spins);
		LastHeadline = SlotMachineRestSiteOption.Headline(outcome);
		_result = $"{LastHeadline}: {text}";
		Log.Info($"[{ModInfo.Id}] Casino spin {spin + 1}/{s.CasinoSpins} by {owner.NetId}: {outcome} \"{text}\" (paid {cost}, gold {owner.Gold}).");
		Present(owner, LastHeadline, $"{text}  (paid {cost} gold, {left} spin{(left == 1 ? "" : "s")} left)", SlotMachineRestSiteOption.MoodOf(outcome),
			SlotMachineRestSiteOption.SoundsFor(outcome), outcome == Slot.Jackpot || outcome == Slot.GrandPrize, upgraded);
		ShowPage();
	}

	// ---- Gamble Upgrade ---------------------------------------------------------------------------------------------

	private async Task GambleUpgrade()
	{
		Player owner = Owner!;
		RunSettings s = Settings;
		if (!CanGamble)
		{
			ShowPage();
			return;
		}

		CardSelectorPrefs prefs = new(new LocString("rest_site_ui", "OPTION_GAMBLE.prompt"), 1)
		{
			Cancelable = true,
			RequireManualConfirmation = true,
		};
		CardModel? card = (await CardSelectCmd.FromDeckForUpgrade(owner, prefs)).FirstOrDefault();
		if (card == null || !card.IsUpgradable)
		{
			ShowPage();
			return;
		}

		int gamble = _gambles++;
		int cost = s.CasinoCost;
		if (cost > 0)
		{
			await PlayerCmd.LoseGold(cost, owner, GoldLossType.Spent);
		}

		string title = card.Title;
		int before = card.CurrentUpgradeLevel;
		int[] weights = GambleWeights(s);
		Gamble outcome = ForcedGamble ?? GambleRestSiteOption.FromRoll(Roll(owner, card, gamble, weights.Sum()), weights);
		if (outcome == Gamble.Destroyed && !card.IsRemovable)
		{
			outcome = Gamble.LostUpgrades;
		}

		string headline, detail;
		RestSiteUi.Mood mood;
		bool upgraded = false;
		await Reels("CASINO GAMBLE", SlotReels.For(outcome), outcome switch
		{
			Gamble.Destroyed or Gamble.LostUpgrades => RestSiteUi.Mood.Bad,
			Gamble.Jackpot => RestSiteUi.Mood.Jackpot,
			_ => RestSiteUi.Mood.Good,
		});
		switch (outcome)
		{
			case Gamble.Destroyed:
				await CardPileCmd.RemoveFromDeck(card, showPreview: LocalContext.IsMe(owner));
				(headline, detail, mood) = ("DESTROYED", $"{title} (level {before}) shattered and left your deck.", RestSiteUi.Mood.Bad);
				break;

			case Gamble.LostUpgrades:
				if (before > 0)
				{
					card.RemoveAllUpgradesInternal();
					(headline, detail, mood) = ("UPGRADES LOST", $"{title}: level {before} -> 0", RestSiteUi.Mood.Bad);
				}
				else
				{
					(headline, detail, mood) = ("NOTHING GAINED", $"{title} stays at level 0", RestSiteUi.Mood.Bad);
				}

				break;

			default:
				int gained = 0;
				for (int i = 0; i < GambleRestSiteOption.UpgradesFor(outcome, s) && card.IsUpgradable; i++)
				{
					CardCmd.Upgrade(card, CardPreviewStyle.None);
					gained++;
				}

				upgraded = gained > 0;
				headline = outcome == Gamble.Jackpot ? $"JACKPOT! +{gained} UPGRADES" : $"+{gained} UPGRADE{(gained == 1 ? "" : "S")}";
				detail = $"{title}: level {before} -> {card.CurrentUpgradeLevel}";
				mood = outcome == Gamble.Jackpot ? RestSiteUi.Mood.Jackpot : gained > 0 ? RestSiteUi.Mood.Good : RestSiteUi.Mood.Neutral;
				break;
		}

		LastHeadline = headline;
		_result = $"{headline}: {detail}";
		Log.Info($"[{ModInfo.Id}] Casino gamble {gamble + 1}/{s.CasinoGambles} by {owner.NetId}: {card.Id.Entry} level {before} -> {outcome} (level {card.CurrentUpgradeLevel}, paid {cost}).");
		Present(owner, headline, $"{detail}  (paid {cost} gold)", mood, GambleRestSiteOption.SoundsFor(outcome), outcome == Gamble.Jackpot, upgraded ? card : null);
		ShowPage();
	}

	/// <summary>A roll in [0, total) per run seed, floor, player, gamble number and card; replays the same on every peer and reload.</summary>
	private static int Roll(Player owner, CardModel card, int gamble, int total)
	{
		var state = owner.RunState;
		string key = string.Join("|",
			"UnlimitedGameplayCasinoGamble",
			state.Rng.StringSeed ?? string.Empty,
			Floor(state).ToString(CultureInfo.InvariantCulture),
			owner.NetId.ToString(CultureInfo.InvariantCulture),
			gamble.ToString(CultureInfo.InvariantCulture),
			card.Id.Entry,
			owner.Deck.Cards.ToList().IndexOf(card).ToString(CultureInfo.InvariantCulture),
			card.CurrentUpgradeLevel.ToString(CultureInfo.InvariantCulture));
		return (int)(StringHelper.GetDeterministicHashCode(key) % (ulong)Math.Max(1, total));
	}

	// ---- Presentation (never changes state) -----------------------------------------------------------------------

	private async Task Reels(string title, string[] symbols, RestSiteUi.Mood mood)
	{
		try
		{
			if (Owner is { } owner && LocalContext.IsMe(owner) && EndlessConfig.SlotsAnimation)
			{
				await SlotReels.Play(title, symbols, mood);
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Casino reels failed: {ex.Message}");
		}
	}

	private static void Present(Player owner, string headline, string detail, RestSiteUi.Mood mood, string[] sounds, bool loud, CardModel? upgraded)
	{
		try
		{
			bool local = LocalContext.IsMe(owner);
			RestSiteUi.ShowResultBanner(owner, headline, detail, mood);
			foreach (string sound in sounds)
			{
				ModSfx.Play(sound, (loud ? 1.2f : 1f) * (local ? 1f : 0.6f));
			}

			if (local && upgraded != null)
			{
				NRun.Instance?.GlobalUi.CardPreviewContainer.AddChildSafely(NCardSmithVfx.Create([upgraded]));
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Casino effect failed: {ex.Message}");
		}
	}
}
