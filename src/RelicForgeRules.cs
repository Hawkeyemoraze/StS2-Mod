using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;

namespace UnlimitedGameplay;

/// <summary>Reviewed, finite Forge paths. Relics without a useful identity-preserving path stay unforgeable.</summary>
internal static class RelicForgeRules
{
	private sealed record ForgePath(string[] Previews, IReadOnlyDictionary<string, decimal>[] Levels);

	private static readonly IReadOnlyDictionary<string, ForgePath> Paths = new Dictionary<string, ForgePath>
	{
		["BEATING_REMNANT"] = Path(
			["Next: reduce the per-turn HP loss limit from 20 to 15.", "Next: reduce the per-turn HP loss limit from 15 to 10."],
			V(("MaxHpLoss", 20m)), V(("MaxHpLoss", 15m)), V(("MaxHpLoss", 10m))),
		["BLESSED_ANTLER"] = Path(
			["Next: shuffle 2 Dazed instead of 3.", "Next: gain 2 energy each turn and shuffle only 1 Dazed."],
			V(("Cards", 3m), ("Energy", 1m)), V(("Cards", 2m), ("Energy", 1m)), V(("Cards", 1m), ("Energy", 2m))),
		["BOOK_OF_FIVE_RINGS"] = Path(
			["Next: heal 25 HP every 4 cards added.", "Next: heal 40 HP every 3 cards added."],
			V(("Cards", 5m), ("Heal", 20m)), V(("Cards", 4m), ("Heal", 25m)), V(("Cards", 3m), ("Heal", 40m))),
		["BRIMSTONE"] = Path(
			["Next: gain 3 Strength each turn; enemies still gain 1.", "Next: gain 4 Strength each turn and enemies no longer gain Strength."],
			V(("SelfStrength", 2m), ("EnemyStrength", 1m)), V(("SelfStrength", 3m), ("EnemyStrength", 1m)), V(("SelfStrength", 4m), ("EnemyStrength", 0m))),
		["GALACTIC_DUST"] = Path(
			["Next: every 8 Stars spent grants 12 Block.", "Next: every 6 Stars spent grants 15 Block.", "Next: every 5 Stars spent grants 20 Block."],
			V(("Stars", 10m), ("Block", 10m)), V(("Stars", 8m), ("Block", 12m)), V(("Stars", 6m), ("Block", 15m)), V(("Stars", 5m), ("Block", 20m))),
		["GREMLIN_HORN"] = Path(
			["Next: enemy deaths also draw a second card.", "Next: enemy deaths grant 2 energy and draw 2 cards."],
			V(("Cards", 1m), ("Energy", 1m)), V(("Cards", 2m), ("Energy", 1m)), V(("Cards", 2m), ("Energy", 2m))),
		["HAPPY_FLOWER"] = Path(
			["Next: triggers every 2 turns instead of every 3 turns.", "Next: gain 2 energy every 2 turns."],
			V(("Turns", 3m), ("Energy", 1m)), V(("Turns", 2m), ("Energy", 1m)), V(("Turns", 2m), ("Energy", 2m))),
		["INTIMIDATING_HELMET"] = Path(
			["Next: qualifying cards grant 6 Block instead of 4.", "Next: cards costing 1 or more energy qualify."],
			V(("Energy", 2m), ("Block", 4m)), V(("Energy", 2m), ("Block", 6m)), V(("Energy", 1m), ("Block", 6m))),
		["IRON_CLUB"] = Path(
			["Next: draw a card every 3 cards played.", "Next: draw a card every 2 cards played."],
			V(("Cards", 4m)), V(("Cards", 3m)), V(("Cards", 2m))),
		["IVORY_TILE"] = Path(
			["Next: cards costing 2 or more energy trigger it.", "Next: qualifying cards grant 2 energy."],
			V(("EnergyThreshold", 3m), ("Energy", 1m)), V(("EnergyThreshold", 2m), ("Energy", 1m)), V(("EnergyThreshold", 2m), ("Energy", 2m))),
		["JOSS_PAPER"] = Path(
			["Next: draw after every 4 Exhausts instead of 5.", "Next: draw 2 cards after every 3 Exhausts."],
			V(("ExhaustAmount", 5m), ("Cards", 1m)), V(("ExhaustAmount", 4m), ("Cards", 1m)), V(("ExhaustAmount", 3m), ("Cards", 2m))),
		["KUNAI"] = Path(
			["Next: gain Dexterity after 2 Attacks instead of 3.", "Next: every 2 Attacks grant 2 Dexterity."],
			V(("Cards", 3m), ("DexterityPower", 1m)), V(("Cards", 2m), ("DexterityPower", 1m)), V(("Cards", 2m), ("DexterityPower", 2m))),
		["KUSARIGAMA"] = Path(
			["Next: every 2 Attacks deal 8 damage to a random enemy.", "Next: every 2 Attacks deal 12 damage to a random enemy."],
			V(("Cards", 3m), ("Damage", 6m)), V(("Cards", 2m), ("Damage", 8m)), V(("Cards", 2m), ("Damage", 12m))),
		["LETTER_OPENER"] = Path(
			["Next: every 2 Skills deal 8 damage to ALL enemies.", "Next: every 2 Skills deal 12 damage to ALL enemies."],
			V(("Cards", 3m), ("Damage", 5m)), V(("Cards", 2m), ("Damage", 8m)), V(("Cards", 2m), ("Damage", 12m))),
		["MEAT_ON_THE_BONE"] = Path(
			["Next: heal 15 HP at or below 60% HP.", "Next: heal 20 HP at or below 75% HP."],
			V(("HpThreshold", 50m), ("Heal", 12m)), V(("HpThreshold", 60m), ("Heal", 15m)), V(("HpThreshold", 75m), ("Heal", 20m))),
		["METRONOME"] = Path(
			["Next: Channel 6 Orbs to deal 40 damage.", "Next: Channel 5 Orbs to deal 50 damage."],
			V(("OrbCount", 7m), ("Damage", 30m)), V(("OrbCount", 6m), ("Damage", 40m)), V(("OrbCount", 5m), ("Damage", 50m))),
		["MIGHTY_WINGS"] = Path(
			["Next: hits dealing 25 damage qualify.", "Next: hits dealing 20 damage grant 3 Strength."],
			V(("DamageThreshold", 30m), ("StrengthPower", 2m)), V(("DamageThreshold", 25m), ("StrengthPower", 2m)), V(("DamageThreshold", 20m), ("StrengthPower", 3m))),
		["NUNCHAKU"] = Path(
			["Next: gain energy every 8 Attacks instead of 10.", "Next: every 6 Attacks grant 2 energy."],
			V(("Cards", 10m), ("Energy", 1m)), V(("Cards", 8m), ("Energy", 1m)), V(("Cards", 6m), ("Energy", 2m))),
		["ORNAMENTAL_FAN"] = Path(
			["Next: every 2 Attacks grant 4 Block.", "Next: every 2 Attacks grant 8 Block."],
			V(("Cards", 3m), ("Block", 4m)), V(("Cards", 2m), ("Block", 4m)), V(("Cards", 2m), ("Block", 8m))),
		["PAELS_LEGION"] = Path(
			["Next: sleeps for only 1 turn after doubling Block.", "Next: no longer sleeps; every card can gain double Block."],
			V(("Turns", 2m)), V(("Turns", 1m)), V(("Turns", 0m))),
		["PARRYING_SHIELD"] = Path(
			["Next: 8 Block qualifies and deals 8 damage.", "Next: 5 Block qualifies and deals 12 damage."],
			V(("Block", 10m), ("Damage", 6m)), V(("Block", 8m), ("Damage", 8m)), V(("Block", 5m), ("Damage", 12m))),
		["PENDULUM"] = Path(
			["Next: draw every 2 turns instead of 3.", "Next: draw 2 cards every 2 turns."],
			V(("Turns", 3m), ("Cards", 1m)), V(("Turns", 2m), ("Cards", 1m)), V(("Turns", 2m), ("Cards", 2m))),
		["PHYLACTERY_UNBOUND"] = Path(
			["Next: Summon 8 at combat start and 3 each turn.", "Next: Summon 10 at combat start and 4 each turn."],
			V(("StartOfCombat", 5m), ("StartOfTurn", 2m)), V(("StartOfCombat", 8m), ("StartOfTurn", 3m)), V(("StartOfCombat", 10m), ("StartOfTurn", 4m))),
		["POCKETWATCH"] = Path(
			["Next: triggers after playing 4 or fewer cards instead of 3.", "Next: draw 4 additional cards instead of 3.", "Next: triggers after 5 or fewer cards and draw 5 additional cards."],
			V(("CardThreshold", 3m), ("Cards", 3m)), V(("CardThreshold", 4m), ("Cards", 3m)), V(("CardThreshold", 4m), ("Cards", 4m)), V(("CardThreshold", 5m), ("Cards", 5m))),
		["POLLINOUS_CORE"] = Path(
			["Next: draw 2 cards every 3 turns.", "Next: draw 3 cards every 2 turns."],
			V(("Turns", 4m), ("Cards", 2m)), V(("Turns", 3m), ("Cards", 2m)), V(("Turns", 2m), ("Cards", 3m))),
		["RED_SKULL"] = Path(
			["Next: gain 4 Strength at or below 60% HP.", "Next: gain 5 Strength at or below 75% HP."],
			V(("HpThreshold", 50m), ("StrengthPower", 3m)), V(("HpThreshold", 60m), ("StrengthPower", 4m)), V(("HpThreshold", 75m), ("StrengthPower", 5m))),
		["RING_OF_THE_DRAKE"] = Path(
			["Next: draw 2 additional cards on your first 4 turns.", "Next: draw 3 additional cards on your first 5 turns."],
			V(("Turns", 3m), ("Cards", 2m)), V(("Turns", 4m), ("Cards", 2m)), V(("Turns", 5m), ("Cards", 3m))),
		["SEAL_OF_GOLD"] = Path(
			["Next: spend 2 Gold instead of 3 for energy.", "Next: spend only 1 Gold for energy."],
			V(("Gold", 3m), ("Energy", 1m)), V(("Gold", 2m), ("Energy", 1m)), V(("Gold", 1m), ("Energy", 1m))),
		["SHURIKEN"] = Path(
			["Next: gain Strength after 2 Attacks instead of 3.", "Next: every 2 Attacks grant 2 Strength."],
			V(("Cards", 3m), ("StrengthPower", 1m)), V(("Cards", 2m), ("StrengthPower", 1m)), V(("Cards", 2m), ("StrengthPower", 2m))),
		["STONE_CALENDAR"] = Path(
			["Next: deal 65 damage at the end of turn 6.", "Next: deal 80 damage at the end of turn 5."],
			V(("DamageTurn", 7m), ("Damage", 52m)), V(("DamageTurn", 6m), ("Damage", 65m)), V(("DamageTurn", 5m), ("Damage", 80m))),
		["STORYTELLER"] = Path(
			["Next: start with 14 Aim and gain 5 Aim each turn.", "Next: start with 16 Aim and gain 8 Aim each turn."],
			V(("AimPower", 12m), ("EndOfTurnAim", 3m)), V(("AimPower", 14m), ("EndOfTurnAim", 5m)), V(("AimPower", 16m), ("EndOfTurnAim", 8m))),
		["THE_BOOT"] = Path(
			["Next: hits dealing 5 or less are raised to 6 damage.", "Next: hits dealing 7 or less are raised to 8 damage."],
			V(("DamageThreshold", 4m), ("DamageMinimum", 5m)), V(("DamageThreshold", 5m), ("DamageMinimum", 6m)), V(("DamageThreshold", 7m), ("DamageMinimum", 8m))),
		["TUNING_FORK"] = Path(
			["Next: every 8 Skills grant 8 Block.", "Next: every 6 Skills grant 10 Block."],
			V(("Cards", 10m), ("Block", 7m)), V(("Cards", 8m), ("Block", 8m)), V(("Cards", 6m), ("Block", 10m))),
		["UNDYING_SIGIL"] = Path(
			["Next: doomed enemies deal 65% less damage instead of 50%."],
			V(("DamageDecrease", 0.5m)), V(("DamageDecrease", 0.35m))),
		["VELVET_CHOKER"] = Path(
			["Next: play up to 8 cards per turn instead of 6.", "Next: play up to 10 cards per turn."],
			V(("Cards", 6m), ("Energy", 1m)), V(("Cards", 8m), ("Energy", 1m)), V(("Cards", 10m), ("Energy", 1m)))
	};

	private static readonly IReadOnlyDictionary<string, int> CustomCaps = new Dictionary<string, int>
	{
		["BAG_OF_MARBLES"] = 1,
		["BURNING_STICKS"] = 1,
		["EMOTION_CHIP"] = 1,
		["GOLD_PLATED_CABLES"] = 1,
		["MUMMIFIED_HAND"] = 1,
		["PAPER_KRANE"] = 1,
		["PAPER_PHROG"] = 1,
		["PERMAFROST"] = 1,
		["PHILOSOPHERS_STONE"] = 1,
		["RAZOR_TOOTH"] = 2,
		["RED_MASK"] = 1,
		["REGALITE"] = 1,
		["RIPPLE_BASIN"] = 1,
		["STURDY_CLAMP"] = 2,
		["THE_ABACUS"] = 1,
		["THROWING_AXE"] = 1,
		["THUMBSCREW"] = 1,
		["VITRUVIAN_MINION"] = 1
	};

	private sealed class CombatUses
	{
		internal int Count;
	}

	private static readonly ConditionalWeakTable<BurningSticks, CombatUses> BurningStickUses = new();
	private static readonly ConditionalWeakTable<RippleBasin, CombatUses> RippleBasinEnergy = new();

	internal static int GetMaxLevel(RelicModel relic) => Paths.TryGetValue(relic.Id.Entry, out ForgePath? path)
		? path.Levels.Length - 1
		: CustomCaps.TryGetValue(relic.Id.Entry, out int cap) ? cap : 0;

	internal static IReadOnlyDictionary<string, decimal>? GetExpectedVars(RelicModel relic, int level) =>
		Paths.TryGetValue(relic.Id.Entry, out ForgePath? path) && level >= 0 && level < path.Levels.Length ? path.Levels[level] : null;

	internal static void ApplyLevel(RelicModel relic, int level)
	{
		if (GetExpectedVars(relic, level) is not { } values)
		{
			return;
		}

		foreach ((string name, decimal value) in values)
		{
			SetVar(relic, name, value);
		}
	}

	internal static string DescribeNext(RelicModel relic)
	{
		int level = RelicForgeState.GetLevel(relic);
		if (Paths.TryGetValue(relic.Id.Entry, out ForgePath? path) && level < path.Previews.Length)
		{
			return path.Previews[level];
		}

		if (level >= GetMaxLevel(relic))
		{
			return "Maximum Forge level reached.";
		}

		return relic.Id.Entry switch
		{
			"BAG_OF_MARBLES" => "Next: also apply 1 Weak to ALL enemies at combat start.",
			"BURNING_STICKS" => "Next: copy the first 2 Skills Exhausted each combat instead of only the first.",
			"EMOTION_CHIP" => "Next: trigger all Orb passives every turn without requiring HP loss.",
			"GOLD_PLATED_CABLES" => "Next: your rightmost Orb triggers its passive 2 additional times.",
			"MUMMIFIED_HAND" => "Next: Powers make two different random cards free instead of one.",
			"PAPER_KRANE" => "Next: Weak enemies deal 50% less damage to you instead of 40%.",
			"PAPER_PHROG" => "Next: Vulnerable enemies take 100% more damage instead of 75%.",
			"PERMAFROST" => "Next: every Power played grants 7 Block instead of only the first each combat.",
			"PHILOSOPHERS_STONE" => "Next: enemies no longer start combat with Strength.",
			"RAZOR_TOOTH" => level == 0 ? "Next: Attacks and Skills Upgrade twice each time they are played." : "Next: Powers also Upgrade when played.",
			"RED_MASK" => "Next: also apply 1 Vulnerable to ALL enemies at combat start.",
			"REGALITE" => "Next: every card created each turn grants 4 Block, not just the first.",
			"RIPPLE_BASIN" => "Next: attack-free turns also grant 1 energy at the start of your next turn.",
			"STURDY_CLAMP" => level == 0 ? "Next: retain up to 20 Block across turns." : "Next: retain ALL Block across turns.",
			"THE_ABACUS" => "Next: shuffling your Draw Pile also draws 1 card.",
			"THROWING_AXE" => "Next: your first card each combat is played 2 extra times.",
			"THUMBSCREW" => "Next: multi-hit Attacks hit 2 additional times instead of 1.",
			"VITRUVIAN_MINION" => "Next: Minion cards deal triple damage and gain triple Block.",
			_ => "This relic cannot be forged."
		};
	}

	/// <summary>Replaces native text only where a milestone changes a condition that DynamicVars cannot express.</summary>
	internal static string? DescribeCurrent(RelicModel relic)
	{
		int level = RelicForgeState.GetLevel(relic);
		if (level <= 0)
		{
			return null;
		}

		return relic.Id.Entry switch
		{
			"BAG_OF_MARBLES" => "At the start of each combat, apply 1 Vulnerable and 1 Weak to ALL enemies.",
			"BURNING_STICKS" => "The first 2 Skills you Exhaust each combat are copied into your Hand.",
			"EMOTION_CHIP" => "At the start of your turn, trigger the passive ability of all Orbs.",
			"GOLD_PLATED_CABLES" => "Your rightmost Orb triggers its passive 2 additional times.",
			"MUMMIFIED_HAND" => "Whenever you play a Power, two different random cards in your Hand become free that turn.",
			"PAPER_KRANE" => "Enemies with Weak deal 50% less damage to you rather than 40%.",
			"PAPER_PHROG" => "Enemies with Vulnerable take 100% more damage rather than 75%.",
			"PERMAFROST" => "Whenever you play a Power, gain 7 Block.",
			"PHILOSOPHERS_STONE" => "Gain 1 energy at the start of each turn. Enemies no longer start combat with Strength.",
			"RAZOR_TOOTH" => level == 1
				? "Every time you play an Attack or Skill, Upgrade it twice for the remainder of combat."
				: "Every time you play an Attack, Skill, or Power, Upgrade it for the remainder of combat. Attacks and Skills Upgrade twice.",
			"RED_MASK" => "At the start of each combat, apply 1 Weak and 1 Vulnerable to ALL enemies.",
			"REGALITE" => "Whenever you create a card, gain 4 Block.",
			"RIPPLE_BASIN" => "If you did not play any Attacks during your turn, gain 4 Block. At the start of your next turn, gain 1 energy.",
			"STURDY_CLAMP" => level == 1 ? "Up to 20 Block persists across turns." : "ALL Block persists across turns.",
			"THE_ABACUS" => "Whenever you shuffle your Draw Pile, gain 6 Block and draw 1 card.",
			"THROWING_AXE" => "The first card you play each combat is played 2 extra times.",
			"THUMBSCREW" => "Attacks that hit multiple times hit 2 additional times.",
			"VITRUVIAN_MINION" => "Cards containing \"Minion\" deal triple damage and gain triple Block.",
			_ => null
		};
	}

	private static ForgePath Path(string[] previews, params IReadOnlyDictionary<string, decimal>[] levels) => new(previews, levels);

	private static IReadOnlyDictionary<string, decimal> V(params (string Name, decimal Value)[] values) =>
		values.ToDictionary(pair => pair.Name, pair => pair.Value, StringComparer.Ordinal);

	private static void SetVar(RelicModel relic, string name, decimal value)
	{
		if (!relic.DynamicVars.TryGetValue(name, out DynamicVar? variable))
		{
			throw new InvalidOperationException($"{relic.Id.Entry} Forge rule references missing variable {name}.");
		}

		variable.BaseValue = value;
	}

	/// <summary>Native selection order is preserved; the second target is chosen only after the first becomes free.</summary>
	internal static bool MummifiedHandAfterCardPlayed(MummifiedHand relic, CardPlay cardPlay)
	{
		if (!CombatManager.Instance.IsInProgress || cardPlay.Card.Owner != relic.Owner || cardPlay.Card.Type != CardType.Power)
		{
			return false;
		}

		int targetCount = 1 + Math.Min(RelicForgeState.GetLevel(relic), 1);
		for (int i = 0; i < targetCount; i++)
		{
			MakeRandomCardFree(relic);
		}

		relic.Flash();
		return false;
	}

	private static void MakeRandomCardFree(MummifiedHand relic)
	{
		Rng rng = relic.Owner.RunState.Rng.CombatCardSelection;
		IReadOnlyList<CardModel> hand = PileType.Hand.GetPile(relic.Owner).Cards;
		List<CardModel> positiveCost = hand.Where(card =>
			card.EnergyCost.GetWithModifiers(CostModifiers.None) > 0 || card.BaseStarCost > 0).ToList();
		CardModel? selected = rng.NextItem(positiveCost.Where(card => card.CostsEnergyOrStars(includeGlobalModifiers: true)));
		selected ??= rng.NextItem(hand.Where(card => card.CostsEnergyOrStars(includeGlobalModifiers: true)));
		selected ??= rng.NextItem(positiveCost);
		selected ??= rng.NextItem(hand);
		selected?.SetToFreeThisTurn();
	}

	internal static int GoldPlatedCablesTriggerCount(GoldPlatedCables relic, OrbModel orb, int originalResult)
	{
		if (RelicForgeState.GetLevel(relic) > 0 && orb.Owner == relic.Owner && orb == relic.Owner.PlayerCombatState!.OrbQueue.Orbs[0])
		{
			return originalResult + 1;
		}

		return originalResult;
	}

	internal static async Task EmotionChipAfterPlayerTurnStart(EmotionChip relic, PlayerChoiceContext choiceContext, Player player)
	{
		if (player != relic.Owner)
		{
			return;
		}

		relic.Status = RelicStatus.Normal;
		relic.Flash();
		foreach (OrbModel orb in relic.Owner.PlayerCombatState!.OrbQueue.Orbs.ToList())
		{
			await OrbCmd.Passive(choiceContext, orb, null, countAffectedByHooks: true);
			await Cmd.Wait(0.25f);
		}
	}

	internal static async Task PermafrostAfterCardPlayed(Permafrost relic, CardPlay cardPlay)
	{
		if (CombatManager.Instance.IsInProgress && cardPlay.Card.Owner == relic.Owner && cardPlay.Card.Type == CardType.Power)
		{
			relic.Flash();
			await CreatureCmd.GainBlock(relic.Owner.Creature, relic.DynamicVars.Block, null);
		}
	}

	internal static async Task RegaliteAfterCardGenerated(Regalite relic, Player? creator)
	{
		if (creator != null && creator == relic.Owner)
		{
			relic.Flash();
			await CreatureCmd.GainBlock(relic.Owner.Creature, relic.DynamicVars.Block, null, fast: true);
		}
	}

	internal static void RazorToothAfterCardPlayed(RazorTooth relic, CardPlay cardPlay)
	{
		int level = RelicForgeState.GetLevel(relic);
		if (cardPlay.Card.Owner != relic.Owner || !cardPlay.Card.IsUpgradable)
		{
			return;
		}

		if (level > 0 && cardPlay.Card.Type is CardType.Attack or CardType.Skill)
		{
			CardCmd.Upgrade(cardPlay.Card);
		}
		else if (level > 1 && cardPlay.Card.Type == CardType.Power)
		{
			CardCmd.Upgrade(cardPlay.Card);
		}
	}

	internal static int ThumbscrewHitCount(Thumbscrew relic, AttackCommand attack, int hitCount, int originalResult) =>
		RelicForgeState.GetLevel(relic) > 0 && hitCount > 1 && attack.ModelSource is CardModel { Type: CardType.Attack } card && card.Owner == relic.Owner
			? originalResult + 1
			: originalResult;

	internal static int ThrowingAxePlayCount(ThrowingAxe relic, int playCount, int originalResult) =>
		RelicForgeState.GetLevel(relic) > 0 && originalResult > playCount ? originalResult + 1 : originalResult;

	internal static decimal PaperKraneMultiplier(PaperKrane relic, decimal originalAmount, decimal modifiedAmount) =>
		RelicForgeState.GetLevel(relic) > 0 && modifiedAmount != originalAmount ? modifiedAmount - 0.10m : modifiedAmount;

	internal static decimal PaperPhrogMultiplier(PaperPhrog relic, decimal originalAmount, decimal modifiedAmount) =>
		RelicForgeState.GetLevel(relic) > 0 && modifiedAmount != originalAmount ? modifiedAmount + 0.25m : modifiedAmount;

	internal static decimal VitruvianMinionMultiplier(VitruvianMinion relic, decimal modifiedAmount) =>
		RelicForgeState.GetLevel(relic) > 0 && modifiedAmount == 2m ? 3m : modifiedAmount;

	internal static async Task AbacusAfterShuffle(Task original, TheAbacus relic, PlayerChoiceContext choiceContext, Player shuffler)
	{
		await original;
		if (RelicForgeState.GetLevel(relic) > 0 && shuffler == relic.Owner)
		{
			await CardPileCmd.Draw(choiceContext, 1m, relic.Owner);
		}
	}

	internal static async Task RippleBasinAfterTurnEnd(Task original, RippleBasin relic, PlayerChoiceContext choiceContext, IEnumerable<Creature> participants)
	{
		await original;
		if (RelicForgeState.GetLevel(relic) <= 0 || !participants.Contains(relic.Owner.Creature))
		{
			return;
		}

		bool attacked = CombatManager.Instance.History.CardPlaysFinished.OfType<CardPlayFinishedEntry>().Any(entry =>
			entry.HappenedThisTurn(relic.Owner.Creature.CombatState) && entry.CardPlay.Card.Type == CardType.Attack && entry.CardPlay.Player == relic.Owner);
		if (!attacked)
		{
			RippleBasinEnergy.GetOrCreateValue(relic).Count = 1;
		}
	}

	internal static async Task RippleBasinAfterTurnStart(Task original, RippleBasin relic, IReadOnlyList<Creature> participants)
	{
		await original;
		CombatUses pending = RippleBasinEnergy.GetOrCreateValue(relic);
		if (pending.Count > 0 && participants.Contains(relic.Owner.Creature))
		{
			pending.Count = 0;
			await PlayerCmd.GainEnergy(1m, relic.Owner);
		}
	}

	internal static void ResetRippleBasin(RippleBasin relic)
	{
		if (RippleBasinEnergy.TryGetValue(relic, out CombatUses? pending))
		{
			pending.Count = 0;
		}
	}

	internal static async Task BagOfMarblesAfterTurnStart(Task original, BagOfMarbles relic, PlayerChoiceContext choiceContext, ICombatState combatState, IReadOnlyList<Creature> participants)
	{
		await original;
		if (RelicForgeState.GetLevel(relic) <= 0
			|| !participants.Contains(relic.Owner.Creature)
			|| relic.Owner.PlayerCombatState!.TurnNumber > 1)
		{
			return;
		}

		foreach (Creature creature in combatState.HittableEnemies)
		{
			await PowerCmd.Apply<WeakPower>(choiceContext, creature, 1m, relic.Owner.Creature, null);
		}
	}

	internal static async Task RedMaskAfterTurnStart(Task original, RedMask relic, PlayerChoiceContext choiceContext, ICombatState combatState, IReadOnlyList<Creature> participants)
	{
		await original;
		if (RelicForgeState.GetLevel(relic) <= 0
			|| !participants.Contains(relic.Owner.Creature)
			|| relic.Owner.PlayerCombatState!.TurnNumber > 1)
		{
			return;
		}

		foreach (Creature creature in combatState.HittableEnemies)
		{
			await PowerCmd.Apply<VulnerablePower>(choiceContext, creature, 1m, relic.Owner.Creature, null);
		}
	}

	internal static async Task SturdyClampAfterPreventingBlockClear(SturdyClamp relic, AbstractModel preventer, Creature creature)
	{
		if (preventer != relic || creature != relic.Owner.Creature)
		{
			return;
		}

		int retained = RelicForgeState.GetLevel(relic) >= 2 ? int.MaxValue : 20;
		if (creature.Block > retained)
		{
			await CreatureCmd.LoseBlock(new BlockingPlayerChoiceContext(), creature, creature.Block - retained, null);
		}

		relic.Flash();
	}

	internal static void ResetBurningSticks(BurningSticks relic)
	{
		if (BurningStickUses.TryGetValue(relic, out CombatUses? uses))
		{
			uses.Count = 0;
		}
	}

	internal static async Task BurningSticksAfterCardExhausted(BurningSticks relic, CardModel card)
	{
		CombatUses uses = BurningStickUses.GetOrCreateValue(relic);
		if (card.Owner != relic.Owner || card.Type != CardType.Skill || uses.Count >= 2)
		{
			return;
		}

		uses.Count++;
		relic.Flash();
		relic.Status = uses.Count < 2 ? RelicStatus.Active : RelicStatus.Normal;
		await CardPileCmd.AddGeneratedCardToCombat(card.CreateClone(), PileType.Hand, relic.Owner);
	}
}
