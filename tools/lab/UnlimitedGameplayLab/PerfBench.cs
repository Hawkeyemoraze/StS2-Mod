using System.Diagnostics;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.ValueProps;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Times the mod's hot paths (logged as PERF lines; informational, never fails the lab).</summary>
internal static class PerfBench
{
	public static void Run()
	{
		try
		{
			CardModel[] cards = [.. new CardModel[] { ModelDb.Card<StrikeIronclad>(), ModelDb.Card<Bash>(), ModelDb.Card<DemonForm>(), ModelDb.Card<Backflip>() }
				.Select(c => Upgraded(c.ToMutable(), 12))];

			Time("max-upgrade-level getter x100k", 100_000, i => _ = cards[i & 3].MaxUpgradeLevel);
			Time("mastery hover tips x10k", 10_000, i => _ = cards[i & 3].HoverTips.Count());
			Time("card description x10k", 10_000, i => _ = cards[i & 3].GetDescriptionForPile(PileType.Deck));
			RunSettings.LabOverride = RunSettings.Default with { MasteryEnabled = false };
			Time("hover tips, Mastery off (vanilla share) x10k", 10_000, i => _ = cards[i & 3].HoverTips.Count());
			Time("card description, Mastery off (vanilla share) x10k", 10_000, i => _ = cards[i & 3].GetDescriptionForPile(PileType.Deck));
			RunSettings.LabOverride = null;
			foreach (CardModel c in cards)
			{
				c.UpgradePreviewType = CardUpgradePreviewType.Deck;
			}

			Time("card upgrade-preview description x10k", 10_000, i => _ = cards[i & 3].GetDescriptionForUpgradePreview());
			Time("card upgrade x10k", 10_000, i => Upgraded(ModelDb.Card<StrikeIronclad>().ToMutable(), 1));

			LocString text = new("rest_site_ui", "OPTION_SLOTS.name");
			Time("localized string x100k", 100_000, i => _ = text.GetFormattedText());

			EndlessRunModifier plain = (EndlessRunModifier)ModelDb.Modifier<EndlessRunModifier>().ToMutable();
			EndlessRunModifier hard = (EndlessRunModifier)ModelDb.Modifier<EndlessRunModifier>().ToMutable();
			hard.RunSettings = DifficultyPresets.For(DifficultyPreset.Hard).Run;
			hard.Loop = 3;
			Time("damage hook, default settings x100k", 100_000, i => _ = plain.ModifyDamageMultiplicative(null, 10m, ValueProp.Move, null, null, null));
			Time("damage hook, Hard loop 3 x100k", 100_000, i => _ = hard.ModifyDamageMultiplicative(null, 10m, ValueProp.Move, null, null, null));
			Time("hp multiplier, Hard loop 3 x100k", 100_000, i => _ = hard.HpMultiplier);
			Time("run settings lookup x100k", 100_000, i => _ = RunSettings.Current.SlotRollTotal);
		}
		catch (Exception ex)
		{
			Log.Warn($"[UnlimitedGameplayLab] PERF failed: {ex}");
		}
		finally
		{
			RunSettings.LabOverride = null;
		}
	}

	private static CardModel Upgraded(CardModel card, int levels)
	{
		for (int i = 0; i < levels && card.IsUpgradable; i++)
		{
			card.UpgradeInternal();
			card.FinalizeUpgradeInternal();
		}

		return card;
	}

	private static void Time(string name, int count, Action<int> action)
	{
		for (int i = 0; i < Math.Min(count, 200); i++)
		{
			action(i);
		}

		long allocated = GC.GetAllocatedBytesForCurrentThread();
		Stopwatch watch = Stopwatch.StartNew();
		for (int i = 0; i < count; i++)
		{
			action(i);
		}

		watch.Stop();
		allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
		Log.Info($"[UnlimitedGameplayLab] PERF {name}: {watch.Elapsed.TotalMilliseconds:0.0} ms total, {watch.Elapsed.TotalMilliseconds * 1_000_000 / count:0} ns/call, {allocated / count} bytes/call");
	}
}
