using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>The Regent shown as "the Regard": text only, ids unchanged, reversible, nothing else touched.</summary>
internal static class RenameStress
{
	public static bool Run()
	{
		int checks = 0;
		List<string> failures = new();
		void Check(bool ok, string what)
		{
			checks++;
			if (!ok)
			{
				failures.Add(what);
			}
		}

		try
		{
			(string In, string Out)[] cases =
			[
				("The Regent", "The Regard"), ("the Regent's crown", "the Regard's crown"), ("REGENT", "REGARD"), ("a regent rules", "a regard rules"),
				("Regenerate 3 HP", "Regenerate 3 HP"), ("Regency", "Regency"), ("{Regent}", "{Regent}"), ("[gold]Regent[/gold]", "[gold]Regard[/gold]"),
				("{Var:Regent} and Regent", "{Var:Regent} and Regard"), ("Regents", "Regards"),
			];
			foreach ((string input, string expected) in cases)
			{
				string actual = CharacterRename.Rename(input);
				Check(actual == expected, $"Rename({input}) = {actual}, expected {expected}");
			}

			CharacterModel regent = ModelDb.Character<Regent>();
			CharacterRename.LabEnabled = true;
			CharacterRename.ApplyToCurrent();
			string title = regent.Title.GetFormattedText();
			Check(title.Contains("Regard", StringComparison.Ordinal) && !title.Contains("Regent", StringComparison.Ordinal), $"title is {title}");
			Check(regent.Id.Entry == "REGENT", $"id changed to {regent.Id.Entry}");
			Check(CharacterRename.LastChanged > 0 && CharacterRename.LastChanged == CharacterRename.LastChanges.Count, $"changed {CharacterRename.LastChanged}");
			foreach ((string key, string before, string after) in CharacterRename.LastChanges)
			{
				Check(before.Count(c => c is '{' or '}' or '[' or ']') == after.Count(c => c is '{' or '}' or '[' or ']'), $"{key} markup changed");
				Check(System.Text.RegularExpressions.Regex.Matches(before, @"\b(Regent|REGENT|regent)").Count == System.Text.RegularExpressions.Regex.Matches(after, @"\b(Regard|REGARD|regard)").Count - System.Text.RegularExpressions.Regex.Matches(before, @"\b(Regard|REGARD|regard)").Count
					|| before.Contains('{'), $"{key}: {after}");
			}

			int changed = CharacterRename.LastChanged;
			string titleOn = title;
			List<(string Key, string Before, string After)> samples = CharacterRename.LastChanges.Take(10).ToList();
			CharacterRename.LabEnabled = false;
			CharacterRename.ApplyToCurrent();
			string off = regent.Title.GetFormattedText();
			Check(off.Contains("Regent", StringComparison.Ordinal), $"toggle off left title {off}");
			CharacterRename.LabEnabled = true;
			CharacterRename.ApplyToCurrent();
			Check(regent.Title.GetFormattedText() == titleOn && CharacterRename.LastChanged == changed, "toggle on again differs");

			foreach ((string key, string before, string after) in samples)
			{
				Log.Info($"[UnlimitedGameplayLab] RENAME-SAMPLE {key}: \"{Short(before)}\" -> \"{Short(after)}\"");
			}

			Log.Info($"[UnlimitedGameplayLab] RENAME title off=\"{off}\" on=\"{titleOn}\" changed={changed}");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			CharacterRename.LabEnabled = null;
			CharacterRename.ApplyToCurrent();
		}

		if (failures.Count == 0)
		{
			Log.Info($"[UnlimitedGameplayLab] RENAME-STRESS-PASS checks={checks} entries={CharacterRename.LastChanged}");
			return true;
		}

		Log.Error($"[UnlimitedGameplayLab] LAB-FAIL RENAME: {string.Join(" | ", failures.Take(20))}");
		return false;
	}

	private static string Short(string text) => (text.Length > 90 ? text[..90] + "…" : text).Replace("\n", " ");
}
