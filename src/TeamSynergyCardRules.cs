namespace UnlimitedGameplay;

/// <summary>
/// Opt-in registry for Team Cards mode. Stable model IDs are deliberate: no localized card text is inspected, and
/// unknown/modded cards remain private unless the owner chooses Full Hand.
/// </summary>
internal static class TeamSynergyCardRules
{
	private static readonly Dictionary<string, string> Registry = Build();

	internal static IReadOnlyDictionary<string, string> Entries => Registry;
	internal static bool IsTeamCard(string modelId) => Registry.ContainsKey(modelId);
	internal static string Category(string modelId) => Registry.TryGetValue(modelId, out string? category) ? category : "Unclassified";

	private static Dictionary<string, string> Build()
	{
		Dictionary<string, string> result = new(StringComparer.Ordinal);
		Add(result, "Allied effect",
			"BELIEVE_IN_YOU", "BLAZE", "BLADE_SYMPHONY", "CONCOCT", "CONSTELLATION", "COORDINATE",
			"DEMONIC_SHIELD", "ENERGY_SURGE", "ENRAPTURE", "FADE", "GLIMPSE_BEYOND", "IGNITION",
			"IMITATION_LEARNING", "HUDDLE_UP", "INTERCEPT", "LARGESSE", "LEGION_OF_BONE", "LIFT",
			"MIMIC", "ONE_FOR_ALL", "PLOT", "RALLY", "SELF_DEPRECATE", "SOULBOUND", "TUTOR", "YOGA",
			"OMNISLICE", "OUTRAGE", "THE_BALL");
		Add(result, "Enemy setup",
			"SQUASH", "VITRIOL", "MALAISE", "NAIL", "TAUNT", "THUNDERCLAP", "UPPERCUT", "UPROOT",
			"WAH_TOUCH", "GAMMA_BLAST", "MAD_SCIENCE", "MOLTEN_FIST", "PUTREFY", "SHOCKWAVE",
			"SUCKER_PUNCH", "SUPPRESS", "THE_EMPRESS", "TREMBLE", "COMET", "DEATHBRINGER", "DOMINATE",
			"DOUBT", "EXPOSE", "FALLING_STAR", "FEAR", "GO_FOR_THE_EYES", "HAZE", "HIGH_FIVE",
			"HOBBLING_SHOT", "LEG_SWEEP", "KNOW_THY_PLACE", "METEOR_SHOWER", "NEUTRALIZE", "NULL",
			"ASSASSINATE", "BREAK", "DEFY", "BASH", "BEAM_CELL");
		return result;
	}

	private static void Add(Dictionary<string, string> registry, string category, params string[] modelIds)
	{
		foreach (string id in modelIds)
		{
			registry.Add(id, category);
		}
	}
}
