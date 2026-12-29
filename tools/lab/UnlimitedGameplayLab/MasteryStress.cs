using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves.Runs;
using UnlimitedGameplay;
using Bonus = UnlimitedGameplay.MasteryRules.Bonus;

namespace UnlimitedGameplayLab;

/// <summary>
/// Mastery: milestone bonuses match MasteryRules.Plan for every card, toggles off reproduce pre-mastery values,
/// non-masterable cards are untouched, and bonuses survive downgrade, save/packet round-trips and clones.
/// </summary>
internal static class MasteryStress
{
	private static readonly int[] Levels = [0, 3, 4, 5, 7, 8, 10, 15, 20, 50, 300];
	private static readonly int[] ExampleLevels = [0, 5, 10, 20];
	private const int MaxLoggedFailures = 40;

	private static readonly List<string> Failures = [];
	private static int _checks;

	private sealed record Snap(int Level, int Cost, HashSet<CardKeyword> Keywords, Dictionary<string, decimal> Vars, int Star, int Replay, string Fingerprint);

	public static bool RunAll()
	{
		Failures.Clear();
		_checks = 0;
		int cardsTested = 0, mastered = 0;
		RunSettings on = RunSettings.Default with { };
		RunSettings off = on with { MasteryEnabled = false };
		RunSettings zero = on with
		{
			MasteryCostLevel1 = 0, MasteryCostLevel2 = 0, MasteryCostLevel3 = 0, MasteryRetainLevel = 0, MasteryEtherealLevel = 0,
			MasteryInnateLevel = 0, MasteryExhaustLevel = 0, MasteryBonusLevel1 = 0, MasteryBonusLevel2 = 0,
		};

		try
		{
			// ---- Settings sanity ----------------------------------------------------------------------------------
			Check(on.MasteryEnabled && on.MasteryCostLevel1 == 5 && on.MasteryCostLevel2 == 10 && on.MasteryCostLevel3 == 20 && on.MasteryRetainLevel == 3
				&& on.MasteryEtherealLevel == 4 && on.MasteryInnateLevel == 7 && on.MasteryExhaustLevel == 8 && on.MasteryBonusLevel1 == 5 && on.MasteryBonusLevel2 == 15,
				"default Mastery levels");
			RunSettings clamped = (on with { MasteryRetainLevel = 500, MasteryCostLevel1 = -3 }).Normalized();
			Check(clamped.MasteryRetainLevel == 100 && clamped.MasteryCostLevel1 == 0, $"Mastery levels are clamped to 0..100 ({clamped})");
			Check(LocString.Exists("cards", "UNLIMITED_MASTERY.title"), "hover tip title loc key exists");

			// ---- 1-3: every card, mastery on / off / all-zero -----------------------------------------------------
			foreach (CardModel canonical in ModelDb.AllCards.Where(c => c is not DeprecatedCard && !c.IsMock))
			{
				string id = canonical.Id.Entry;
				try
				{
					Dictionary<int, Snap> offSnaps = Climb(canonical, off, Levels);
					Dictionary<int, Snap> zeroSnaps = Climb(canonical, zero, Levels);
					Dictionary<int, Snap> onSnaps = Climb(canonical, on, Levels);
					Check(onSnaps.Keys.OrderBy(k => k).SequenceEqual(offSnaps.Keys.OrderBy(k => k)), $"{id}: mastery changed the reachable levels");
					foreach ((int level, Snap o) in offSnaps)
					{
						Check(o.Fingerprint == zeroSnaps[level].Fingerprint, $"{id} L{level}: mastery off differs from all-zero levels ({o.Fingerprint} vs {zeroSnaps[level].Fingerprint})");
					}

					RunSettings.LabOverride = on;
					CardModel probe = canonical.ToMutable();
					if (MasteryRules.CanMaster(probe))
					{
						mastered++;
						VerifyPlan(canonical, on, onSnaps, offSnaps);
						if (onSnaps.ContainsKey(20))
						{
							VerifyPersistence(canonical, on, onSnaps);
						}
					}
					else
					{
						Check(MasteryRules.Plan(probe, on).Count == 0, $"{id}: rejected card has a Mastery plan");
						foreach ((int level, Snap o) in offSnaps)
						{
							Check(o.Fingerprint == onSnaps[level].Fingerprint, $"{id} L{level}: non-masterable card changed by Mastery ({onSnaps[level].Fingerprint} vs {o.Fingerprint})");
						}
					}

					cardsTested++;
				}
				catch (Exception ex)
				{
					Fail($"{id}: {ex}");
				}
			}

			// ---- 6-7: examples, preview text, spot checks ---------------------------------------------------------
			(CardModel Card, Bonus? Expect)[] examples =
			[
				(ModelDb.Card<StrikeIronclad>(), Bonus.Cost), (ModelDb.Card<DefendIronclad>(), Bonus.Retain), (ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.Bash>(), Bonus.Innate),
				(ModelDb.Card<DemonForm>(), Bonus.Innate), (ModelDb.Card<Defy>(), Bonus.NoEthereal), (ModelDb.Card<Expose>(), Bonus.NoExhaust),
				(ModelDb.Card<Backflip>(), Bonus.Draw), (ModelDb.Card<Bloodletting>(), Bonus.Energy),
			];
			foreach ((CardModel canonical, Bonus? expect) in examples)
			{
				try
				{
					RunSettings.LabOverride = on;
					List<(int Level, Bonus Bonus)> plan = MasteryRules.Plan(canonical.ToMutable(), on);
					Check(expect == null || plan.Any(p => p.Bonus == expect), $"{canonical.Id.Entry}: plan lacks {expect} ({Show(plan)})");
					Dictionary<int, Snap> snaps = Climb(canonical, on, ExampleLevels);
					Log.Info($"[UnlimitedGameplayLab] MASTERY-EXAMPLE {canonical.Id.Entry} plan=[{Show(plan)}] " + string.Join(" | ", snaps.OrderBy(s => s.Key).Select(s => Describe(s.Value))));
					VerifyPreview(canonical, on, plan);
					Check(MasteryRules.HoverTip(canonical.ToMutable()) != null, $"{canonical.Id.Entry}: no Mastery hover tip");
					RunSettings.LabOverride = off;
					Check(MasteryRules.HoverTip(canonical.ToMutable()) == null, $"{canonical.Id.Entry}: Mastery hover tip while disabled");
				}
				catch (Exception ex)
				{
					Fail($"example {canonical.Id.Entry}: {ex}");
				}
			}

			CardModel strike = ModelDb.Card<StrikeIronclad>();
			Dictionary<int, Snap> s = Climb(strike, on, [0, 2, 3, 4, 5, 6, 7, 10]);
			Check(s[0].Cost == 1 && s[4].Cost == 1 && s[5].Cost == 0 && s[10].Cost == 0, $"Strike cost 1 until +5, then 0 ({s[4].Cost}/{s[5].Cost})");
			Check(!s[2].Keywords.Contains(CardKeyword.Retain) && s[3].Keywords.Contains(CardKeyword.Retain), "Strike gains Retain exactly at +3");
			Check(!s[6].Keywords.Contains(CardKeyword.Innate) && s[7].Keywords.Contains(CardKeyword.Innate), "Strike gains Innate exactly at +7");
			Dictionary<int, Snap> defy = Climb(ModelDb.Card<Defy>(), on, [3, 4]);
			Check(defy[3].Keywords.Contains(CardKeyword.Ethereal) && !defy[4].Keywords.Contains(CardKeyword.Ethereal), "Defy loses Ethereal exactly at +4");
			Dictionary<int, Snap> expose = Climb(ModelDb.Card<Expose>(), on, [7, 8]);
			Check(expose[7].Keywords.Contains(CardKeyword.Exhaust) && !expose[8].Keywords.Contains(CardKeyword.Exhaust), "Expose loses Exhaust exactly at +8");

			// ---- 8: custom thresholds -----------------------------------------------------------------------------
			RunSettings custom = zero with { MasteryRetainLevel = 1, MasteryCostLevel1 = 2, MasteryBonusLevel1 = 1 };
			int[] customLevels = [.. Enumerable.Range(0, 26), 50];
			foreach ((CardModel canonical, Bonus? _) in examples)
			{
				try
				{
					VerifyPlan(canonical, custom, Climb(canonical, custom, customLevels), Climb(canonical, off, customLevels));
				}
				catch (Exception ex)
				{
					Fail($"custom {canonical.Id.Entry}: {ex}");
				}
			}

			Dictionary<int, Snap> cs = Climb(strike, custom, [0, 1, 2, 50]);
			Check(!cs[0].Keywords.Contains(CardKeyword.Retain) && cs[1].Keywords.Contains(CardKeyword.Retain), "custom: Retain at +1");
			Check(cs[1].Cost == 1 && cs[2].Cost == 0, $"custom: cost drops at +2 ({cs[1].Cost}/{cs[2].Cost})");
			Check(!cs[50].Keywords.Contains(CardKeyword.Innate), "custom: Innate 0 never grants Innate");
			Check(Climb(ModelDb.Card<Defy>(), custom, [50])[50].Keywords.Contains(CardKeyword.Ethereal), "custom: Ethereal 0 keeps Ethereal");
			Check(Climb(ModelDb.Card<Expose>(), custom, [50])[50].Keywords.Contains(CardKeyword.Exhaust), "custom: Exhaust 0 keeps Exhaust");
			decimal backOff = Climb(ModelDb.Card<Backflip>(), off, [1])[1].Vars["Cards"];
			Check(Climb(ModelDb.Card<Backflip>(), custom, [1])[1].Vars["Cards"] == backOff + 1m, "custom: draw bonus at +1");
		}
		catch (Exception ex)
		{
			Fail(ex.ToString());
		}
		finally
		{
			RunSettings.LabOverride = null;
		}

		if (Failures.Count > 0)
		{
			foreach (string failure in Failures.Take(MaxLoggedFailures))
			{
				Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Mastery: {failure}");
			}

			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Mastery stress: failures={Failures.Count} checks={_checks} cards={cardsTested} mastered={mastered}");
			return false;
		}

		Log.Info($"[UnlimitedGameplayLab] MASTERY-STRESS-PASS checks={_checks} cards={cardsTested} mastered={mastered}");
		return true;
	}

	/// <summary>Upgrades a fresh copy step by step with the game's own upgrade calls, capturing the requested levels (capped).</summary>
	private static Dictionary<int, Snap> Climb(CardModel canonical, RunSettings settings, IReadOnlyCollection<int> levels)
	{
		RunSettings.LabOverride = settings;
		CardModel card = canonical.ToMutable();
		int cap = card.MaxUpgradeLevel;
		HashSet<int> wanted = levels.Select(l => Math.Min(l, cap)).ToHashSet();
		int top = wanted.Max();
		Dictionary<int, Snap> result = new();
		for (int level = 0; ; level++)
		{
			if (wanted.Contains(level))
			{
				Snap snap = Capture(card);
				Check(card.EnergyCost.Canonical < 0 || snap.Cost >= 0, $"{card.Id.Entry} L{level}: negative cost {snap.Cost}");
				result[level] = snap;
			}

			if (level >= top)
			{
				return result;
			}

			card.UpgradeInternal();
			card.FinalizeUpgradeInternal();
		}
	}

	private static CardModel UpgradeTo(CardModel canonical, int level)
	{
		CardModel card = canonical.ToMutable();
		for (int i = 0; i < level; i++)
		{
			card.UpgradeInternal();
			card.FinalizeUpgradeInternal();
		}

		return card;
	}

	private static Snap Capture(CardModel card) => new(
		card.CurrentUpgradeLevel,
		card.EnergyCost.GetWithModifiers(CostModifiers.None),
		card.Keywords.ToHashSet(),
		card.DynamicVars.Values.ToDictionary(v => v.Name, v => v.BaseValue),
		card.BaseStarCost,
		card.BaseReplayCount,
		UpgradeStress.Fingerprint(card));

	/// <summary>Each captured level equals the Mastery-off card plus exactly the planned milestones reached.</summary>
	private static void VerifyPlan(CardModel canonical, RunSettings settings, Dictionary<int, Snap> onSnaps, Dictionary<int, Snap> offSnaps)
	{
		RunSettings.LabOverride = settings;
		CardModel probe = canonical.ToMutable();
		string id = canonical.Id.Entry;
		List<(int Level, Bonus Bonus)> plan = MasteryRules.Plan(probe, settings);
		string? energyName = MasteryRules.EnergyBonusVar(probe)?.Name;
		string? drawName = MasteryRules.DrawVar(probe)?.Name;
		bool costChanges = !probe.EnergyCost.CostsX && probe.EnergyCost.Canonical >= 0;
		foreach ((int level, Snap on) in onSnaps)
		{
			Snap off = offSnaps[level];
			int Reached(Bonus b) => plan.Count(p => p.Bonus == b && p.Level <= level);
			int expectedCost = costChanges ? Math.Max(0, off.Cost - Reached(Bonus.Cost)) : off.Cost;
			Check(on.Cost == expectedCost, $"{id} L{level}: cost {on.Cost}, expected {expectedCost} (off {off.Cost}, plan {Show(plan)})");

			HashSet<CardKeyword> expectedKw = new(off.Keywords);
			if (Reached(Bonus.Retain) > 0) expectedKw.Add(CardKeyword.Retain);
			if (Reached(Bonus.Innate) > 0) expectedKw.Add(CardKeyword.Innate);
			if (Reached(Bonus.NoEthereal) > 0) expectedKw.Remove(CardKeyword.Ethereal);
			if (Reached(Bonus.NoExhaust) > 0) expectedKw.Remove(CardKeyword.Exhaust);
			Check(on.Keywords.SetEquals(expectedKw), $"{id} L{level}: keywords [{string.Join(",", on.Keywords)}], expected [{string.Join(",", expectedKw)}]");

			Check(on.Vars.Count == off.Vars.Count && on.Star == off.Star && on.Replay == off.Replay, $"{id} L{level}: variable set / star cost / replays changed");
			foreach ((string name, decimal offValue) in off.Vars)
			{
				decimal expected = offValue + (name == energyName ? Reached(Bonus.Energy) : 0) + (name == drawName ? Reached(Bonus.Draw) : 0);
				Check(on.Vars.TryGetValue(name, out decimal onValue) && onValue == expected, $"{id} L{level}: {name}={onValue}, expected {expected} (off {offValue})");
			}
		}
	}

	/// <summary>Bonuses rebuild through downgrade, save, packet and clone.</summary>
	private static void VerifyPersistence(CardModel canonical, RunSettings settings, Dictionary<int, Snap> onSnaps)
	{
		RunSettings.LabOverride = settings;
		string id = canonical.Id.Entry;
		CardModel card = UpgradeTo(canonical, 20);
		Check(UpgradeStress.Fingerprint(card) == onSnaps[20].Fingerprint, $"{id}: +20 is not deterministic");

		CardModel removed = (CardModel)card.MutableClone();
		removed.RemoveAllUpgradesInternal();
		Check(UpgradeStress.Fingerprint(removed) == onSnaps[0].Fingerprint, $"{id}: remove-all-upgrades {UpgradeStress.Fingerprint(removed)} != fresh {onSnaps[0].Fingerprint}");
		CardModel downgraded = (CardModel)card.MutableClone();
		downgraded.DowngradeInternal(12);
		// Vanilla: Sovereign Blade's AfterDowngraded resets its damage to the value it has grown to in combat, ignoring
		// upgrades. Only its damage differs; Mastery's cost and keywords are compared through the remove-all check above.
		Check(id == "SOVEREIGN_BLADE" || UpgradeStress.Fingerprint(downgraded) == onSnaps[8].Fingerprint, $"{id}: +20 downgraded by 12 {UpgradeStress.Fingerprint(downgraded)} != fresh +8 {onSnaps[8].Fingerprint}");

		SerializableCard saved = card.ToSerializable();
		Check(UpgradeStress.Fingerprint(CardModel.FromSerializable(saved)) == onSnaps[20].Fingerprint, $"{id}: save round trip differs at +20");
		PacketWriter writer = new();
		saved.Serialize(writer);
		PacketReader reader = new();
		reader.Reset(writer.Buffer);
		SerializableCard packet = new();
		packet.Deserialize(reader);
		Check(reader.BitPosition == writer.BitPosition && packet.CurrentUpgradeLevel == 20, $"{id}: packet lost the card or its level");
		Check(UpgradeStress.Fingerprint(CardModel.FromSerializable(packet)) == onSnaps[20].Fingerprint, $"{id}: packet round trip differs at +20");
		Check(UpgradeStress.Fingerprint((CardModel)card.MutableClone()) == onSnaps[20].Fingerprint, $"{id}: clone differs at +20");
	}

	/// <summary>An upgrade preview onto a milestone level names it; a non-preview description never mentions Mastery.</summary>
	private static void VerifyPreview(CardModel canonical, RunSettings settings, List<(int Level, Bonus Bonus)> plan)
	{
		RunSettings.LabOverride = settings;
		string id = canonical.Id.Entry;
		foreach (int level in plan.Select(p => p.Level).Distinct())
		{
			CardModel before = UpgradeTo(canonical, level - 1);
			CardModel preview = (CardModel)before.MutableClone();
			preview.UpgradePreviewType = CardUpgradePreviewType.Deck;
			preview.UpgradeInternal();
			string text = preview.GetDescriptionForUpgradePreview();
			Check(text.Contains($"Mastery +{level}", StringComparison.Ordinal), $"{id}: preview to +{level} lacks the Mastery line: {text}");

			CardModel plain = (CardModel)before.MutableClone();
			plain.UpgradeInternal();
			plain.FinalizeUpgradeInternal();
			string plainText = plain.GetDescriptionForUpgradePreview();
			Check(!plainText.Contains("Mastery", StringComparison.Ordinal), $"{id}: non-preview +{level} mentions Mastery: {plainText}");
		}

		int quiet = Enumerable.Range(1, 30).FirstOrDefault(l => plan.All(p => p.Level != l));
		if (quiet > 0)
		{
			CardModel preview = UpgradeTo(canonical, quiet - 1);
			preview.UpgradePreviewType = CardUpgradePreviewType.Deck;
			preview.UpgradeInternal();
			Check(!preview.GetDescriptionForUpgradePreview().Contains("Mastery", StringComparison.Ordinal), $"{id}: preview to non-milestone +{quiet} mentions Mastery");
		}
	}

	private static string Show(List<(int Level, Bonus Bonus)> plan) => string.Join(", ", plan.Select(p => $"+{p.Level} {p.Bonus}"));

	private static string Describe(Snap s) =>
		$"L{s.Level} cost={s.Cost} kw={string.Join(",", s.Keywords.OrderBy(k => (int)k))} vars={string.Join(",", s.Vars.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value}"))}";

	private static void Check(bool condition, string description)
	{
		_checks++;
		if (!condition)
		{
			Failures.Add(description);
		}
	}

	private static void Fail(string description) => Failures.Add(description);
}
