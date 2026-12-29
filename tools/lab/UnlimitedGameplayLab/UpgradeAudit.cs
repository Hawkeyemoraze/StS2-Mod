using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace UnlimitedGameplayLab;

/// <summary>Writes real before/after upgrade data for design review. Test-only; never shipped as an assembly.</summary>
internal static class UpgradeAudit
{
	internal sealed class Entry
	{
		public required string Id { get; init; }
		public required string Title { get; init; }
		public required string Description { get; init; }
		public required string UpgradeImplementation { get; init; }
		public required string Type { get; init; }
		public required string Rarity { get; init; }
		public required Snapshot Base { get; init; }
		public Snapshot? First { get; set; }
		public Snapshot? Second { get; set; }
	}

	internal sealed class Snapshot
	{
		public required int Energy { get; init; }
		public required int StarCost { get; init; }
		public required int ReplayCount { get; init; }
		public required string Keywords { get; init; }
		public required Dictionary<string, decimal> Vars { get; init; }
	}

	public static Entry Create(CardModel card)
	{
		MethodInfo? upgrade = card.GetType().GetMethod("OnUpgrade", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		return new Entry
		{
			Id = card.Id.Entry,
			Title = card.TitleLocString.Exists() ? card.TitleLocString.GetRawText() : card.Id.Entry,
			Description = card.Description.Exists() ? card.Description.GetRawText() : card.Id.Entry,
			UpgradeImplementation = upgrade?.DeclaringType?.Name ?? "Unknown",
			Type = card.Type.ToString(),
			Rarity = card.Rarity.ToString(),
			Base = Capture(card)
		};
	}

	public static Snapshot Capture(CardModel card) => new()
	{
		Energy = card.EnergyCost.GetWithModifiers(CostModifiers.None),
		StarCost = card.BaseStarCost,
		ReplayCount = card.BaseReplayCount,
		Keywords = string.Join(",", card.Keywords.Select(keyword => keyword.ToString()).Order()),
		Vars = card.DynamicVars.Values.ToDictionary(value => value.Name, value => value.BaseValue)
	};

	public static void Write(IEnumerable<Entry> entries)
	{
		string? path = Environment.GetEnvironmentVariable("ENDLESS_LAB_UPGRADE_AUDIT");
		if (string.IsNullOrWhiteSpace(path))
		{
			return;
		}

		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
	}
}
