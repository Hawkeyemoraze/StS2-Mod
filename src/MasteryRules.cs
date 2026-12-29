using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace UnlimitedGameplay;

/// <summary>
/// Mastery: extra bonuses that unlimited upgrades unlock at milestone levels, so a card's level changes more than
/// its numbers (cost, Retain, Innate, losing Ethereal or Exhaust, extra energy or draw).
///
/// Everything is applied from the card's OnUpgrade (the same postfix as the custom upgrade rules), i.e. while the game
/// marks the card as upgrading. That makes every bonus part of the card's own upgrade state: the game replays upgrades
/// when it loads a save, receives a card over the network or downgrades a card (Gamble's "lose upgrades" included), and
/// clones copy it, so no extra state is saved and every peer derives the same card from its level and the run settings.
/// </summary>
internal static class MasteryRules
{
	internal enum Bonus
	{
		Cost,
		Retain,
		NoEthereal,
		Innate,
		NoExhaust,
		Energy,
		Draw,
	}

	/// <summary>Cards that keep Exhaust: their effect is permanent, stacks every play, makes cards, or depends on exhausting.</summary>
	internal static readonly HashSet<string> KeepExhaust = new(StringComparer.Ordinal)
	{
		"BOMBARDMENT", "HOWL_FROM_BEYOND", "DRUM_OF_BATTLE", "APOTHEOSIS", "GENETIC_ALGORITHM", "THE_SCYTHE", "SHOW_OFF", "FEED", "NOT_YET", "DOMINATE", "BRAND", "STRENGTH", "THE_HUNT", "QUIETUS", "ALCHEMIZE", "ROYAL_GAMBLE", "DOUBLE_ENERGY", "BRIGHTEN_UP", "SCRAWL", "ABUNDANCE", "DISTRACTION", "INFERNAL_BLADE", "WHITE_NOISE", "BLOT_OUT_THE_SKY", "THE_LOVERS", "THE_MOON", "NIGHTMARE", "THE_MAGICIAN", "SHIV", "CALCULATED_GAMBLE", "CINDER", "FIEND_FIRE", "SECOND_WIND", "TRUE_GRIT", "THRASH", "CLEANSE", "GUARDS", "THE_DEVIL", "HAVOC", "EIDOLON", "SIGNAL_BOOST", "IMITATION_LEARNING", "AFTERLIFE", "REANIMATE", "THE_HANGED_MAN", "WHISTLE", "APPARITION", "JUDGEMENT", "DEATH", "JUSTICE", "TEMPERANCE", "THE_CHARIOT", "THE_EMPRESS", "THE_TOWER", "THE_SHOT", "SWEEPING_GAZE", "MINION_DIVE_BOMB", "MINION_SACRIFICE",
	};

	/// <summary>Cards whose cost must not drop: their effect reads their cost, or a cheaper copy would loop.</summary>
	internal static readonly HashSet<string> KeepCost = new(StringComparer.Ordinal)
	{
		"DOUBLE_ENERGY", "MAD_SCIENCE", "GROWTH", "BOMBARDMENT", "HOWL_FROM_BEYOND", "ALL_FOR_ONE", "MIDNIGHT", "KINGLY_KICK", "STOMP", "PINPOINT", "FLATTEN", "MOMENTUM_STRIKE", "UP_MY_SLEEVE", "MODDED", "ADAPTIVE_STRIKE",
	};

	/// <summary>Cards whose "Cards" variable is not card draw (discard, exhaust or other card counts).</summary>
	internal static readonly HashSet<string> NoDrawBonus = new(StringComparer.Ordinal)
	{
		"OPTIMISM",
	};

	/// <summary>Cards whose "Energy" variable is a threshold, a cost change or display only, not energy gained.</summary>
	internal static readonly HashSet<string> NoEnergyBonus = new(StringComparer.Ordinal)
	{
		"RIGHT_HAND_HAND", "HEAVENLY_DRILL", "TRANSFIGURE", "BANSHEES_CRY", "MELANCHOLY", "EXPECT_A_FIGHT", "BORROWED_TIME",
	};

	/// <summary>Cards whose energy gain uses another variable name.</summary>
	internal static readonly Dictionary<string, string> EnergyVarOverride = new(StringComparer.Ordinal);

	/// <summary>Called from the OnUpgrade postfix after the card's native and custom upgrade for this level.</summary>
	internal static void Apply(CardModel card, RunSettings settings)
	{
		if (_suppress || !settings.MasteryEnabled || !CanMaster(card))
		{
			return;
		}

		int level = card.CurrentUpgradeLevel;
		IReadOnlySet<CardKeyword> local = card.GetKeywordsWithSources(KeywordSources.Local);

		if (Reached(level, settings.MasteryRetainLevel) && !local.Contains(CardKeyword.Retain))
		{
			card.AddKeyword(CardKeyword.Retain);
		}

		if (Reached(level, settings.MasteryEtherealLevel) && local.Contains(CardKeyword.Ethereal))
		{
			card.RemoveKeyword(CardKeyword.Ethereal);
		}

		if (Reached(level, settings.MasteryInnateLevel) && !local.Contains(CardKeyword.Innate))
		{
			card.AddKeyword(CardKeyword.Innate);
		}

		if (Reached(level, settings.MasteryExhaustLevel) && local.Contains(CardKeyword.Exhaust) && CanLoseExhaust(card))
		{
			card.RemoveKeyword(CardKeyword.Exhaust);
		}

		// No LINQ here: this runs once per level whenever the game replays a card's upgrades (loading, network, downgrade).
		if (level > 0 && (level == settings.MasteryCostLevel1 || level == settings.MasteryCostLevel2 || level == settings.MasteryCostLevel3)
			&& CanReduceCost(card) && card.EnergyCost.GetWithModifiers(CostModifiers.None) > 0)
		{
			card.EnergyCost.UpgradeBy(-1);
		}

		if (level > 0 && (level == settings.MasteryBonusLevel1 || level == settings.MasteryBonusLevel2))
		{
			if (EnergyBonusVar(card) is { } energy)
			{
				energy.UpgradeValueBy(1m);
			}

			if (DrawVar(card) is { } draw)
			{
				draw.UpgradeValueBy(1m);
			}
		}
	}

	private static bool Reached(int level, int at) => at > 0 && level >= at;

	internal static IEnumerable<int> CostLevels(RunSettings s) =>
		new[] { s.MasteryCostLevel1, s.MasteryCostLevel2, s.MasteryCostLevel3 }.Where(l => l > 0).Distinct();

	internal static IEnumerable<int> BonusLevels(RunSettings s) =>
		new[] { s.MasteryBonusLevel1, s.MasteryBonusLevel2 }.Where(l => l > 0).Distinct();

	/// <summary>Only cards with unlimited levels get Mastery; finite-cap and excluded cards keep their tuned behaviour.</summary>
	internal static bool CanMaster(CardModel card) =>
		card.Type is not (CardType.Curse or CardType.Status or CardType.Quest)
		&& !card.GetKeywordsWithSources(KeywordSources.Local).Contains(CardKeyword.Unplayable)
		&& CardUpgradeRules.GetMaxLevel(card, 1) == int.MaxValue;

	internal static bool CanReduceCost(CardModel card) =>
		!card.EnergyCost.CostsX && card.EnergyCost.Canonical >= 1 && EnergyVar(card) == null && !KeepCost.Contains(card.Id.Entry);

	internal static bool CanLoseExhaust(CardModel card) =>
		card.Type != CardType.Power && EnergyVar(card) == null && DrawVar(card) == null && !KeepExhaust.Contains(card.Id.Entry);

	internal static DynamicVar? EnergyVar(CardModel card)
	{
		string name = EnergyVarOverride.TryGetValue(card.Id.Entry, out string? custom) ? custom : "Energy";
		return card.DynamicVars.TryGetValue(name, out DynamicVar? v) ? v : null;
	}

	/// <summary>The energy-gain variable Mastery may raise. Powers pass theirs into a per-turn effect, so they are skipped.</summary>
	internal static DynamicVar? EnergyBonusVar(CardModel card) =>
		card.Type != CardType.Power && !NoEnergyBonus.Contains(card.Id.Entry) ? EnergyVar(card) : null;

	internal static DynamicVar? DrawVar(CardModel card) =>
		!NoDrawBonus.Contains(card.Id.Entry) && card.DynamicVars.TryGetValue("Cards", out DynamicVar? v) ? v : null;

	/// <summary>Which bonuses a card gets at a level (for its text, the hover tip and the lab). Pure: does not touch the card.</summary>
	internal static List<(int Level, Bonus Bonus)> Plan(CardModel card, RunSettings settings)
	{
		List<(int, Bonus)> plan = new();
		if (!settings.MasteryEnabled || !CanMaster(card))
		{
			return plan;
		}

		// After its first (native) upgrade: many cards gain Retain/Innate or lose Ethereal/Exhaust there already.
		(IReadOnlySet<CardKeyword> canonical, int firstCost) = AfterFirstUpgrade(card);
		if (settings.MasteryRetainLevel > 0 && !canonical.Contains(CardKeyword.Retain))
		{
			plan.Add((settings.MasteryRetainLevel, Bonus.Retain));
		}

		if (settings.MasteryEtherealLevel > 0 && canonical.Contains(CardKeyword.Ethereal))
		{
			plan.Add((settings.MasteryEtherealLevel, Bonus.NoEthereal));
		}

		if (settings.MasteryInnateLevel > 0 && !canonical.Contains(CardKeyword.Innate))
		{
			plan.Add((settings.MasteryInnateLevel, Bonus.Innate));
		}

		if (settings.MasteryExhaustLevel > 0 && canonical.Contains(CardKeyword.Exhaust) && CanLoseExhaust(card))
		{
			plan.Add((settings.MasteryExhaustLevel, Bonus.NoExhaust));
		}

		if (CanReduceCost(card))
		{
			int cost = firstCost;
			foreach (int l in CostLevels(settings).Order())
			{
				if (cost > 0)
				{
					plan.Add((l, Bonus.Cost));
					cost--;
				}
			}
		}

		foreach (int l in BonusLevels(settings))
		{
			if (EnergyBonusVar(card) != null)
			{
				plan.Add((l, Bonus.Energy));
			}

			if (DrawVar(card) != null)
			{
				plan.Add((l, Bonus.Draw));
			}
		}

		plan.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2));
		return plan;
	}

	[ThreadStatic] private static bool _suppress;

	private static readonly Dictionary<string, (IReadOnlySet<CardKeyword>, int)> FirstUpgradeCache = new(StringComparer.Ordinal);

	/// <summary>A card's own keywords and cost after one plain upgrade (no Mastery), cached per card.</summary>
	private static (IReadOnlySet<CardKeyword> Keywords, int Cost) AfterFirstUpgrade(CardModel card)
	{
		lock (FirstUpgradeCache)
		{
			if (FirstUpgradeCache.TryGetValue(card.Id.Entry, out var cached))
			{
				return cached;
			}
		}

		(IReadOnlySet<CardKeyword>, int) result;
		bool was = _suppress;
		_suppress = true;
		try
		{
			CardModel copy = ModelDb.GetById<CardModel>(card.Id).ToMutable();
			copy.UpgradeInternal(silent: true);
			copy.FinalizeUpgradeInternal();
			result = (copy.GetKeywordsWithSources(KeywordSources.Local).ToHashSet(), copy.EnergyCost.GetWithModifiers(CostModifiers.None));
		}
		catch
		{
			result = (card.CanonicalKeywords.ToHashSet(), card.EnergyCost.Canonical);
		}
		finally
		{
			_suppress = was;
		}

		lock (FirstUpgradeCache)
		{
			FirstUpgradeCache[card.Id.Entry] = result;
		}

		return result;
	}

	internal static string Describe(Bonus bonus) => bonus switch
	{
		Bonus.Cost => "Cost -1",
		Bonus.Retain => "Retain",
		Bonus.NoEthereal => "No longer Ethereal",
		Bonus.Innate => "Innate",
		Bonus.NoExhaust => "No longer Exhausts",
		Bonus.Energy => "+1 Energy",
		Bonus.Draw => "+1 card",
		_ => bonus.ToString(),
	};

	/// <summary>The line an upgrade preview shows when the previewed level unlocks a milestone, e.g. "Mastery +5: Cost -1".</summary>
	internal static string? PreviewLine(CardModel card)
	{
		if (card.UpgradePreviewType == CardUpgradePreviewType.None || !card.IsMutable)
		{
			return null;
		}

		int level = card.CurrentUpgradeLevel;
		List<string> now = Plan(card, SettingsOf(card)).Where(p => p.Level == level).Select(p => Describe(p.Bonus)).ToList();
		return now.Count == 0 ? null : $"[gold]Mastery +{level}: {string.Join(", ", now)}[/gold]";
	}

	/// <summary>Hover tip: milestones this card has, and the next one.</summary>
	internal static IHoverTip? HoverTip(CardModel card)
	{
		RunSettings settings = SettingsOf(card);
		if (!settings.MasteryEnabled)
		{
			return null;
		}

		// The text only depends on the card, its level and the run's settings, so it is built once per combination.
		var texts = TipTexts.GetValue(settings, static _ => new System.Collections.Concurrent.ConcurrentDictionary<(string, int), string>());
		(string, int) key = (card.Id.Entry, card.CurrentUpgradeLevel);
		if (!texts.TryGetValue(key, out string? text))
		{
			List<(int Level, Bonus Bonus)> plan = Plan(card, settings);
			int level = card.CurrentUpgradeLevel;
			text = string.Join("\n", plan.GroupBy(p => p.Level).Select(g =>
			{
				string line = $"+{g.Key}: {string.Join(", ", g.Select(p => Describe(p.Bonus)))}";
				return g.Key <= level ? $"[gold]{line}[/gold]" : line;
			}));
			if (texts.Count < 20_000)
			{
				texts[key] = text;
			}
		}

		return text.Length == 0 ? null : new HoverTip(new LocString("cards", "UNLIMITED_MASTERY.title"), text);
	}

	/// <summary>Hover-tip text per settings snapshot; entries go away with the snapshot (one per run).</summary>
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RunSettings, System.Collections.Concurrent.ConcurrentDictionary<(string, int), string>> TipTexts = new();

	internal static RunSettings SettingsOf(CardModel card) => UnlimitedUpgradePatches.SettingsFor(card);
}
