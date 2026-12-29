using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;

namespace UnlimitedGameplay;

/// <summary>
/// Shows the Regent as "the Regard" (a request between friends). Text only: the English localization values that name
/// the character are rewritten after the game loads its tables, so keys, model ids, saves and network data never change
/// and peers without the rename still play together. Only whole words outside {placeholders} and [tags] are replaced,
/// keeping their case: Regent -> Regard, REGENT -> REGARD, regent -> regard (Regenerate etc. are untouched).
/// Local option "rename_regent" (default on); switching it applies at once and restores the original text when off.
/// </summary>
internal static class CharacterRename
{
	private static readonly Regex Word = new(@"\b(Regent|REGENT|regent)(?=s?\b|'s\b|s'\b)", RegexOptions.CultureInvariant);

	private static readonly FieldInfo? TablesField = typeof(LocManager).GetField("_tables", BindingFlags.Instance | BindingFlags.NonPublic);

	/// <summary>Original text of every renamed entry, per table object, so turning the option off restores it.</summary>
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocTable, Dictionary<string, string>> Originals = new();

	/// <summary>How many entries the last pass changed (logged; read by the lab).</summary>
	internal static int LastChanged;

	/// <summary>Lab: every entry the last pass renamed, with its text before and after.</summary>
	internal static readonly List<(string Key, string Before, string After)> LastChanges = new();

	/// <summary>Lab: overrides the config toggle.</summary>
	internal static bool? LabEnabled;

	internal static bool Enabled => LabEnabled ?? EndlessConfig.RenameRegent;

	/// <summary>Harmony prefix on LocManager.SetLanguageInternal (startup and every language change).</summary>
	internal static void ApplyToTables(string language, Dictionary<string, LocTable> tables)
	{
		try
		{
			Apply(language, tables, Enabled);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not rename the Regent: {ex.Message}");
		}
	}

	/// <summary>Applies (or undoes) the rename on the tables in use now: at startup, and when the option is switched.</summary>
	internal static void ApplyToCurrent()
	{
		try
		{
			if (LocManager.Instance is { } manager && TablesField?.GetValue(manager) is Dictionary<string, LocTable> tables)
			{
				Apply(manager.Language, tables, Enabled);
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Could not rename the Regent: {ex.Message}");
		}
	}

	internal static string Rename(string text)
	{
		if (text.IndexOf("egent", StringComparison.OrdinalIgnoreCase) < 0)
		{
			return text;
		}

		// Only plain text: never inside {SmartFormat placeholders} or [bbcode tags].
		StringBuilder result = new(text.Length);
		int depthBrace = 0, depthTag = 0, start = 0;
		for (int i = 0; i <= text.Length; i++)
		{
			char c = i < text.Length ? text[i] : '\0';
			bool boundary = i == text.Length || c is '{' or '}' or '[' or ']';
			if (!boundary)
			{
				continue;
			}

			string part = text[start..i];
			result.Append(depthBrace == 0 && depthTag == 0 ? Word.Replace(part, m => m.Value switch { "REGENT" => "REGARD", "regent" => "regard", _ => "Regard" }) : part);
			if (i < text.Length)
			{
				result.Append(c);
				switch (c)
				{
					case '{': depthBrace++; break;
					case '}': depthBrace = Math.Max(0, depthBrace - 1); break;
					case '[': depthTag++; break;
					case ']': depthTag = Math.Max(0, depthTag - 1); break;
				}
			}

			start = i + 1;
		}

		return result.ToString();
	}

	private static void Apply(string language, Dictionary<string, LocTable> tables, bool on)
	{
		int changed = 0;
		LastChanges.Clear();
		foreach (LocTable table in tables.Values)
		{
			Dictionary<string, string> originals = Originals.GetOrCreateValue(table);
			Dictionary<string, string> updates = new();
			if (on && language == "eng")
			{
				foreach (string key in table.Keys.ToList())
				{
					string current = originals.TryGetValue(key, out string? original) ? original : table.GetRawText(key);
					string renamed = Rename(current);
					if (renamed != current)
					{
						originals.TryAdd(key, current);
						updates[key] = renamed;
						LastChanges.Add((key, current, renamed));
					}
				}
			}
			else
			{
				foreach ((string key, string original) in originals)
				{
					updates[key] = original;
				}

				originals.Clear();
			}

			if (updates.Count > 0)
			{
				table.MergeWith(updates);
				changed += on ? updates.Count : 0;
			}
		}

		LastChanged = changed;
		if (on && language == "eng")
		{
			Log.Info($"[{ModInfo.Id}] Regent shown as Regard in {changed} text entries.");
		}
	}
}
