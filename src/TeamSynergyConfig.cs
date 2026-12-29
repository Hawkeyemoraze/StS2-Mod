namespace UnlimitedGameplay;

internal enum TeamSynergySharingMode : byte
{
	Off = 0,
	TeamCards = 1,
	FullHand = 2,
}

/// <summary>Local privacy preferences. These never enter host-controlled RunSettings.</summary>
internal static class TeamSynergyConfig
{
	internal static event Action? SharingChanged;

	internal static TeamSynergySharingMode Sharing => Parse(EndlessConfig.TeamSynergySharing);

	internal static bool PanelVisible => EndlessConfig.TeamSynergyPanelVisible;
	internal static bool PanelCollapsed => EndlessConfig.TeamSynergyPanelCollapsed;

	internal static TeamSynergySharingMode Parse(string? value) => value switch
	{
		"team_cards" => TeamSynergySharingMode.TeamCards,
		"full_hand" => TeamSynergySharingMode.FullHand,
		_ => TeamSynergySharingMode.Off,
	};

	internal static string Key(TeamSynergySharingMode mode) => mode switch
	{
		TeamSynergySharingMode.TeamCards => "team_cards",
		TeamSynergySharingMode.FullHand => "full_hand",
		_ => "off",
	};

	internal static string Label(TeamSynergySharingMode mode) => mode switch
	{
		TeamSynergySharingMode.TeamCards => "Team Cards",
		TeamSynergySharingMode.FullHand => "Full Hand",
		_ => "Off",
	};

	internal static string Description(TeamSynergySharingMode mode) => mode switch
	{
		TeamSynergySharingMode.TeamCards => EndlessConfigUi.Text("ENDLESS_MODE.config.team_synergy.team_cards_help", "Shares explicitly classified allied and setup cards in your hand, draw pile, and discard pile. Each shared entry includes its title, pile, upgrade level, current cost, and effective description. Unclassified cards stay private."),
		TeamSynergySharingMode.FullHand => EndlessConfigUi.Text("ENDLESS_MODE.config.team_synergy.full_hand_help", "Shares every card currently in your hand, including title, upgrade level, current cost, and effective description. Draw and discard piles stay private."),
		_ => EndlessConfigUi.Text("ENDLESS_MODE.config.team_synergy.off_help", "Shares no card information. Turning this off reliably clears information you previously shared with teammates."),
	};

	internal static void SetSharing(TeamSynergySharingMode mode)
	{
		if (!Enum.IsDefined(mode))
		{
			mode = TeamSynergySharingMode.Off;
		}

		if (Sharing == mode)
		{
			return;
		}

		EndlessConfig.SetTeamSynergySharing(Key(mode));
		SharingChanged?.Invoke();
	}

	internal static void SetPanelVisible(bool visible) => EndlessConfig.SetTeamSynergyPanelVisible(visible);
	internal static void SetPanelCollapsed(bool collapsed) => EndlessConfig.SetTeamSynergyPanelCollapsed(collapsed);
}
