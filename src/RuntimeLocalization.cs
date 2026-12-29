using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;

namespace UnlimitedGameplay;

/// <summary>
/// English fallback text for features added after the last PCK build. Entries are only added when the table does
/// not already have them, so translations shipped in the PCK always win.
/// </summary>
internal static class RuntimeLocalization
{
	private static readonly Dictionary<string, Dictionary<string, string>> Entries = new()
	{
		["cards"] = new()
		{
			["UNLIMITED_MASTERY.title"] = "Mastery",
		},
		["events"] = new()
		{
			["UNLIMITED_CASINO.title"] = "The Casino",
			["UNLIMITED_CASINO.pages.INITIAL.description"] = "Neon light spills from a crack in the Spire wall. Behind it, a smoky hall of humming machines and a dealer with too many teeth. \"House rules today: cheap tables, kind odds.\"\n\n{Odds}",
			["UNLIMITED_CASINO.pages.RESULT.description"] = "{Result}\n\nThe dealer grins and shuffles. \"Another round?\"\n\n{Odds}",
			["UNLIMITED_CASINO.pages.LEAVE.description"] = "You step back into the dark. Behind you, the machines keep humming.",
			["UNLIMITED_CASINO.pages.INITIAL.options.SLOTS.title"] = "Slot Machine",
			["UNLIMITED_CASINO.pages.INITIAL.options.SLOTS.description"] = "Pay {Price} gold (normally {FullPrice}) for a spin with better odds. Prizes are full size. {Spins} spin(s) left.",
			["UNLIMITED_CASINO.pages.INITIAL.options.GAMBLE.title"] = "Gamble Upgrade",
			["UNLIMITED_CASINO.pages.INITIAL.options.GAMBLE.description"] = "Pay {Price} gold to gamble a card for several upgrades, with less risk than at a rest site. {Gambles} gamble(s) left.",
			["UNLIMITED_CASINO.pages.INITIAL.options.LEAVE.title"] = "Leave",
			["UNLIMITED_CASINO.pages.INITIAL.options.LEAVE.description"] = "Quit while you're ahead.",
			["UNLIMITED_CASINO.pages.ALL.options.SLOTS_LOCKED.title"] = "Slot Machine",
			["UNLIMITED_CASINO.pages.ALL.options.SLOTS_LOCKED.description"] = "No spins left, or you can't pay {Price} gold.",
			["UNLIMITED_CASINO.pages.ALL.options.GAMBLE_LOCKED.title"] = "Gamble Upgrade",
			["UNLIMITED_CASINO.pages.ALL.options.GAMBLE_LOCKED.description"] = "No gambles left, no card to upgrade, or you can't pay {Price} gold.",
		},
		["rest_site_ui"] = new()
		{
			["OPTION_GAMBLE.name"] = "Gamble Upgrade",
			["OPTION_GAMBLE.description"] = GambleRestSiteOption.OddsTemplate,
			["OPTION_GAMBLE.descriptionDisabled"] = "You have no cards that can be upgraded.",
			["OPTION_GAMBLE.prompt"] = "Choose a card to gamble on",
			["OPTION_SLOTS.name"] = "Slot Machine",
			["OPTION_SLOTS.description"] = SlotMachineRestSiteOption.DescriptionTemplate,
			["OPTION_SLOTS.descriptionDisabled"] = SlotMachineRestSiteOption.DisabledTemplate,
			["OPTION_FORGE.descriptionCost"] = "Pay {Cost} gold to upgrade one eligible relic using its tailored Forge path.",
			["OPTION_FORGE.descriptionCostDisabled"] = "Costs {Cost} gold. You need the gold and a relic with an available Forge upgrade.",
		},
	};

	/// <summary>Harmony prefix on LocManager.SetLanguageInternal: runs on startup and on every language change.</summary>
	internal static void MergeIntoTables(Dictionary<string, LocTable> tables)
	{
		try
		{
			foreach ((string tableName, Dictionary<string, string> entries) in Entries)
			{
				if (tables.TryGetValue(tableName, out LocTable? table))
				{
					Merge(table, entries);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not add fallback text: {ex.Message}");
		}
	}

	/// <summary>Covers the tables that were already loaded before the mod initialized.</summary>
	internal static void MergeIntoCurrent()
	{
		try
		{
			if (LocManager.Instance is not { } manager)
			{
				return;
			}

			foreach ((string tableName, Dictionary<string, string> entries) in Entries)
			{
				Merge(manager.GetTable(tableName), entries);
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not add fallback text: {ex.Message}");
		}
	}

	private static void Merge(LocTable table, Dictionary<string, string> entries)
	{
		Dictionary<string, string> missing = entries.Where(e => !table.HasEntry(e.Key)).ToDictionary(e => e.Key, e => e.Value);
		if (missing.Count > 0)
		{
			table.MergeWith(missing);
		}
	}
}
