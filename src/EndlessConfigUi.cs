using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace UnlimitedGameplay;

/// <summary>A small draggable, collapsible settings panel on the character select screen.</summary>
internal static class EndlessConfigUi
{
	private const string PanelName = "EndlessModeConfigPanel";
	private static readonly Dictionary<(bool Checked, bool Disabled), ImageTexture> CheckBoxIcons = new();
	private static PanelContainer? _dragging;
	private static Vector2 _dragOffset;
	private static bool _collapsed;
	private static int _tab;

	internal static void CharacterSelectReadyPostfix(NCharacterSelectScreen __instance)
	{
		try
		{
			Install(__instance);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Config panel failed to build: {ex}");
		}
	}

	private static void Install(NCharacterSelectScreen screen)
	{
		foreach (Node child in screen.GetChildren())
		{
			if (child.Name == PanelName)
			{
				screen.RemoveChild(child);
				child.QueueFree();
			}
		}

		bool canEdit = CanEdit(screen);
		EndlessSettings settings = EndlessConfig.LocalSettings;

		PanelContainer panel = new()
		{
			Name = PanelName,
			MouseFilter = Control.MouseFilterEnum.Stop,
			ZIndex = 350,
			CustomMinimumSize = new Vector2(500f, 0f),
		};
		StyleBoxFlat style = new()
		{
			BgColor = new Color(0.04f, 0.055f, 0.075f, 0.8f),
			BorderColor = new Color(0.86f, 0.68f, 0.28f, 0.7f),
		};
		style.SetBorderWidthAll(2);
		style.SetCornerRadiusAll(6);
		panel.AddThemeStyleboxOverride("panel", style);
		ConnectDrag(panel, panel);

		MarginContainer margin = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		margin.AddThemeConstantOverride("margin_left", 14);
		margin.AddThemeConstantOverride("margin_top", 10);
		margin.AddThemeConstantOverride("margin_right", 14);
		margin.AddThemeConstantOverride("margin_bottom", 10);
		panel.AddChild(margin);

		VBoxContainer stack = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		stack.AddThemeConstantOverride("separation", 5);
		margin.AddChild(stack);

		HBoxContainer header = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		Label title = MakeLabel(Text("ENDLESS_MODE.config.title", "Endless Mode Config"), 19, new Color(0.95f, 0.78f, 0.22f));
		title.MouseFilter = Control.MouseFilterEnum.Stop;
		title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		ConnectDrag(title, panel);
		header.AddChild(title);
		Button toggle = new() { Text = _collapsed ? "+" : "–", Flat = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(28f, 28f) };
		header.AddChild(toggle);
		stack.AddChild(header);

		VBoxContainer body = new() { MouseFilter = Control.MouseFilterEnum.Pass, Visible = !_collapsed };
		body.AddThemeConstantOverride("separation", 5);
		stack.AddChild(body);
		toggle.Connect(BaseButton.SignalName.Pressed, Callable.From(() =>
		{
			_collapsed = !_collapsed;
			body.Visible = !_collapsed;
			toggle.Text = _collapsed ? "+" : "–";
			panel.ResetSize();
		}));

		string note = Text("ENDLESS_MODE.config.note_all", "Choose gameplay settings before the run. In multiplayer only the host's gameplay settings apply; options marked local stay per-player.");
		if (!canEdit)
		{
			note = Text("ENDLESS_MODE.config.note_client", "The host controls gameplay settings. Your local options, including Team Synergy in Multiplayer, remain editable.");
		}

		Label noteLabel = MakeLabel(note, 13, new Color(0.92f, 0.88f, 0.76f, 0.9f));
		noteLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		noteLabel.CustomMinimumSize = new Vector2(470f, 0f);
		body.AddChild(noteLabel);

		// Difficulty presets: one click sets every gameplay value; editing anything afterwards makes it Custom.
		DifficultyPreset activePreset = EndlessConfig.LocalPreset;
		HBoxContainer presetBar = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		presetBar.AddThemeConstantOverride("separation", 4);
		presetBar.AddChild(MakeLabel("Preset:", 14, new Color(0.95f, 0.8f, 0.35f)));
		foreach (DifficultyPreset preset in DifficultyPresets.Named.Append(DifficultyPreset.Custom))
		{
			Button button = new()
			{
				Text = preset.ToString(),
				ToggleMode = true,
				ButtonPressed = preset == activePreset,
				Disabled = !canEdit || (preset == DifficultyPreset.Custom && activePreset != DifficultyPreset.Custom && !EndlessConfig.HasCustomBackup),
				FocusMode = Control.FocusModeEnum.None,
				TooltipText = DifficultyPresets.Describe(preset),
			};
			button.AddThemeFontSizeOverride("font_size", 13);
			DifficultyPreset chosen = preset;
			button.Connect(BaseButton.SignalName.Pressed, Callable.From(() =>
			{
				EndlessConfig.ApplyPreset(chosen);
				Callable.From(() => Install(screen)).CallDeferred();
			}));
			presetBar.AddChild(button);
		}

		body.AddChild(presetBar);
		Label presetHelp = HelpLabel(DifficultyPresets.Describe(activePreset));
		body.AddChild(presetHelp);

		// Tabs keep the panel short; the last one opened is remembered while the game runs.
		HBoxContainer tabBar = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		tabBar.AddThemeConstantOverride("separation", 4);
		body.AddChild(tabBar);
		List<(string Name, VBoxContainer Page)> pages = new();
		VBoxContainer Page(string name)
		{
			VBoxContainer page = new() { MouseFilter = Control.MouseFilterEnum.Pass };
			page.AddThemeConstantOverride("separation", 5);
			pages.Add((name, page));
			body.AddChild(page);
			return page;
		}

		VBoxContainer endless = Page(Text("ENDLESS_MODE.config.tab_endless", "Endless"));
		AddScalingOption(endless, Text("ENDLESS_MODE.config.plague_spear", "Plague Spear bonus"), settings.SpearPercent, EndlessConfig.SetSpearPercent, canEdit, "ENDLESS_MODE.config.plague_spear_help");
		AddScalingOption(endless, Text("ENDLESS_MODE.config.plague_shield", "Plague Shield bonus"), settings.ShieldPercent, EndlessConfig.SetShieldPercent, canEdit, "ENDLESS_MODE.config.plague_shield_help");
		AddRewardOption(endless, EndlessOptionalReward.MimicInfestation, Text("ENDLESS_MODE.config.mimic", "Grant Mimic Infestation"), settings, canEdit, "ENDLESS_MODE.config.mimic_help");
		AddRewardOption(endless, EndlessOptionalReward.TimeMaze, Text("ENDLESS_MODE.config.time_maze", "Grant Time Maze"), settings, canEdit, "ENDLESS_MODE.config.time_maze_help");
		AddRewardOption(endless, EndlessOptionalReward.Muzzle, Text("ENDLESS_MODE.config.muzzle", "Grant Muzzle"), settings, canEdit, "ENDLESS_MODE.config.muzzle_help");
		AddRewardOption(endless, EndlessOptionalReward.HorribleTrophy, Text("ENDLESS_MODE.config.horrible_trophy", "Grant Horrible Trophy"), settings, canEdit, "ENDLESS_MODE.config.horrible_trophy_help");

		RunSettings run = EndlessConfig.LocalRunSettings;
		void Save(Func<RunSettings, RunSettings> change) => EndlessConfig.SetRunSettings(change(EndlessConfig.LocalRunSettings));

		VBoxContainer difficulty = Page(Text("ENDLESS_MODE.config.tab_difficulty", "Difficulty"));
		AddToggle(difficulty, "Exponential loop scaling", run.ScalingMode == EnemyScalingMode.Exponential, canEdit,
			"Off: bonus × loop (loop 2 at +50% = +100%). On: compounding (loop 2 at +50% = +125%, loop 3 = +238%).",
			on => Save(r => r with { ScalingMode = on ? EnemyScalingMode.Exponential : EnemyScalingMode.Linear }));
		AddSlider(difficulty, "Enemy HP", run.StartHpPercent, RunSettings.MinStartPercent, RunSettings.MaxStartPercent, 5, v => v + "%", canEdit,
			"Enemy max HP from Act 1, before any loop. 100% is normal; loop bonuses multiply on top.",
			v => Save(r => r with { StartHpPercent = v }));
		AddSlider(difficulty, "Enemy damage", run.StartDamagePercent, RunSettings.MinStartPercent, RunSettings.MaxStartPercent, 5, v => v + "%", canEdit,
			"Enemy attack damage from Act 1, before any loop. 100% is normal; loop bonuses multiply on top.",
			v => Save(r => r with { StartDamagePercent = v }));
		AddSlider(difficulty, "Elite HP", run.EliteHpPercent, RunSettings.MinStartPercent, RunSettings.MaxStartPercent, 5, v => v + "%", canEdit,
			"Extra max HP for elites, on top of Enemy HP. 100% = no extra.",
			v => Save(r => r with { EliteHpPercent = v }));
		AddSlider(difficulty, "Boss HP", run.BossHpPercent, RunSettings.MinStartPercent, RunSettings.MaxStartPercent, 5, v => v + "%", canEdit,
			"Extra max HP for bosses, on top of Enemy HP. 100% = no extra.",
			v => Save(r => r with { BossHpPercent = v }));

		VBoxContainer gamble = Page(Text("ENDLESS_MODE.config.tab_gamble", "Gamble"));
		Label odds = HelpLabel(OddsText(run));
		void SaveGamble(Func<RunSettings, RunSettings> change)
		{
			Save(change);
			odds.Text = OddsText(EndlessConfig.LocalRunSettings);
		}

		AddToggle(gamble, "Gamble Upgrade at rest sites", run.GambleEnabled, canEdit, "Risk a card for several upgrades at once. Uses the rest action.",
			on => SaveGamble(r => r with { GambleEnabled = on }));
		(string Label, int Value, Func<RunSettings, int, RunSettings> Set)[] weights =
		[
			("Destroyed", run.GambleDestroyWeight, (r, v) => r with { GambleDestroyWeight = v }),
			("Lose upgrades", run.GambleLoseWeight, (r, v) => r with { GambleLoseWeight = v }),
			("+2 upgrades", run.GamblePlus2Weight, (r, v) => r with { GamblePlus2Weight = v }),
			("+3 upgrades", run.GamblePlus3Weight, (r, v) => r with { GamblePlus3Weight = v }),
			("+4 upgrades", run.GamblePlus4Weight, (r, v) => r with { GamblePlus4Weight = v }),
			("Jackpot", run.GambleJackpotWeight, (r, v) => r with { GambleJackpotWeight = v }),
		];
		foreach ((string label, int value, Func<RunSettings, int, RunSettings> set) in weights)
		{
			AddSlider(gamble, label, value, RunSettings.MinWeight, RunSettings.MaxWeight, 1, v => v.ToString(), canEdit, null, v => SaveGamble(r => set(r, v)));
		}

		AddSlider(gamble, "Jackpot size", run.JackpotUpgrades, RunSettings.MinJackpot, RunSettings.MaxJackpot, 1, v => "+" + v, canEdit, null,
			v => SaveGamble(r => r with { JackpotUpgrades = v }));
		gamble.AddChild(odds);

		VBoxContainer forge = Page(Text("ENDLESS_MODE.config.tab_forge", "Forge"));
		AddToggle(forge, "Forge Relic at rest sites", run.ForgeEnabled, canEdit, "Upgrade a relic along its Forge path. Uses the rest action.",
			on => Save(r => r with { ForgeEnabled = on }));
		AddSlider(forge, "Gold per Forge", run.ForgeGoldCost, 0, RunSettings.MaxGoldCost, 5, v => v == 0 ? "Free" : v + "g", canEdit,
			"Forge is unavailable while you can't pay.", v => Save(r => r with { ForgeGoldCost = v }));

		VBoxContainer slots = Page(Text("ENDLESS_MODE.config.tab_slots", "Slots"));
		Label slotOdds = HelpLabel(SlotOddsText(run));
		void SaveSlots(Func<RunSettings, RunSettings> change)
		{
			Save(change);
			slotOdds.Text = SlotOddsText(EndlessConfig.LocalRunSettings);
		}

		AddToggle(slots, "Slot Machine at rest sites", run.SlotsEnabled, canEdit, "Pay gold to spin for a random boon or bane. Spinning doesn't use the rest action.",
			on => SaveSlots(r => r with { SlotsEnabled = on }));
		AddSlider(slots, "Gold per spin", run.SlotCost, 0, RunSettings.MaxGoldCost, 5, v => v == 0 ? "Free" : v + "g", canEdit, null,
			v => SaveSlots(r => r with { SlotCost = v }));
		AddSlider(slots, "Spins per rest site", run.SlotSpins, RunSettings.MinSlotSpins, RunSettings.MaxSlotSpins, 1, v => v.ToString(), canEdit, null,
			v => SaveSlots(r => r with { SlotSpins = v }));
		AddSlider(slots, "Spins per shop visit", run.SlotShopSpins, 0, RunSettings.MaxShopSlotSpins, 1, v => v == 0 ? "No machine" : v.ToString(), canEdit, null,
			v => SaveSlots(r => r with { SlotShopSpins = v }));
		// Local only (each player picks for themselves), so it's editable even in a client's lobby.
		AddToggle(slots, "Reel animation", EndlessConfig.SlotsAnimation, true, "Spinning reels before a Gamble or Slot Machine result. Just for you; any click skips it.",
			EndlessConfig.SetSlotsAnimation);
		AddToggle(slots, "Map ping voice lines", EndlessConfig.MapPingSounds, true, "In multiplayer, double-clicking a map point plays a random voice line instead of the usual ping. Just for you.",
			EndlessConfig.SetMapPingSounds);
		AddToggle(slots, "Call the Regent \"the Regard\"", EndlessConfig.RenameRegent, true, "Shows the Regent's name as Regard in all English text. Just for you; saves and multiplayer are unaffected.",
			EndlessConfig.SetRenameRegent);
		(string Label, int Value, Func<RunSettings, int, RunSettings> Set)[] slotWeights =
		[
			("Jackpot (3x)", run.SlotJackpotWeight, (r, v) => r with { SlotJackpotWeight = v }),
			("Double coin (2x)", run.SlotDoubleWeight, (r, v) => r with { SlotDoubleWeight = v }),
			("Relic", run.SlotRelicWeight, (r, v) => r with { SlotRelicWeight = v }),
			("Potion", run.SlotPotionWeight, (r, v) => r with { SlotPotionWeight = v }),
			("Rare card", run.SlotRareCardWeight, (r, v) => r with { SlotRareCardWeight = v }),
			("Upgrade a card", run.SlotUpgradeWeight, (r, v) => r with { SlotUpgradeWeight = v }),
			("Heal 15%", run.SlotHealWeight, (r, v) => r with { SlotHealWeight = v }),
			("+3 max HP", run.SlotMaxHpWeight, (r, v) => r with { SlotMaxHpWeight = v }),
			("Nothing", run.SlotNothingWeight, (r, v) => r with { SlotNothingWeight = v }),
			("Lose 6 HP", run.SlotLoseHpWeight, (r, v) => r with { SlotLoseHpWeight = v }),
			("Curse", run.SlotCurseWeight, (r, v) => r with { SlotCurseWeight = v }),
			("Lose gold", run.SlotLoseGoldWeight, (r, v) => r with { SlotLoseGoldWeight = v }),
		];
		foreach ((string label, int value, Func<RunSettings, int, RunSettings> set) in slotWeights)
		{
			AddSlider(slots, label, value, RunSettings.MinWeight, RunSettings.MaxWeight, 1, v => v.ToString(), canEdit, null, v => SaveSlots(r => set(r, v)));
		}

		AddSlider(slots, "Grand prize (Miniature Tent)", run.SlotGrandPrizeTenths, 0, RunSettings.MaxGrandPrizeTenths, 5,
			v => (v / 10m).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), canEdit,
			"Ultra-rare: the Spire's grand prize. Weight in the same units as the others (0.5 = half a point).",
			v => SaveSlots(r => r with { SlotGrandPrizeTenths = v }));
		slots.AddChild(slotOdds);

		VBoxContainer casino = Page(Text("ENDLESS_MODE.config.tab_casino", "Casino"));
		AddToggle(casino, "Casino in \"?\" rooms", run.CasinoEnabled, canEdit, "Some unknown rooms become a casino: the Slot Machine and Gamble Upgrade, cheaper and luckier. At most once per run (or endless loop).",
			on => Save(r => r with { CasinoEnabled = on }));
		AddSlider(casino, "Chance per \"?\" room", run.CasinoChancePercent, 0, 100, 5, v => v == 0 ? "Random pool only" : v + "%", canEdit,
			"Chance that a \"?\" room is the casino. At 0% it can still turn up like any other event.", v => Save(r => r with { CasinoChancePercent = v }));
		AddSlider(casino, "Price", run.CasinoPricePercent, 0, 100, 5, v => v == 0 ? "Free" : v + "% of a spin", canEdit,
			"What a casino spin or gamble costs, as a % of the Slot Machine's gold per spin. Prizes stay full size.", v => Save(r => r with { CasinoPricePercent = v }));
		AddSlider(casino, "Slot spins", run.CasinoSpins, 0, RunSettings.MaxCasinoSpins, 1, v => v == 0 ? "None" : v.ToString(), canEdit, null,
			v => Save(r => r with { CasinoSpins = v }));
		AddSlider(casino, "Gamble Upgrades", run.CasinoGambles, 0, RunSettings.MaxCasinoGambles, 1, v => v == 0 ? "None" : v.ToString(), canEdit, null,
			v => Save(r => r with { CasinoGambles = v }));
		AddSlider(casino, "Bad luck", run.CasinoBadOddsPercent, 0, 100, 5, v => v == 0 ? "Never" : v + "% of normal", canEdit,
			"How likely bad results are compared with the normal machine; jackpots get the difference (50% = half the bad luck, 1.5x the jackpots).",
			v => Save(r => r with { CasinoBadOddsPercent = v }));

		VBoxContainer upgrades = Page(Text("ENDLESS_MODE.config.tab_upgrades", "Upgrades"));
		AddToggle(upgrades, "Unlimited card upgrades", run.UnlimitedUpgrades, canEdit,
			"Off: vanilla upgrade caps and effects (Gamble can then add at most the vanilla upgrade).",
			on => Save(r => r with { UnlimitedUpgrades = on }));
		AddSlider(upgrades, "Max upgrade level", run.MaxUpgradeLevel, 0, RunSettings.MaxUpgradeCap, 1, v => v == 0 ? "No cap" : "+" + v, canEdit,
			"Caps every card on top of its own cap. No cap keeps each card's designed limit.",
			v => Save(r => r with { MaxUpgradeLevel = v }));

		upgrades.AddChild(MakeLabel("Mastery: bonuses at milestone levels", 22, new Color(0.95f, 0.8f, 0.35f)));
		AddToggle(upgrades, "Mastery bonuses", run.MasteryEnabled, canEdit,
			"Upgraded cards also get cheaper, gain Retain/Innate, lose Ethereal/Exhaust and gain energy/draw at these levels. Needs unlimited upgrades.",
			on => Save(r => r with { MasteryEnabled = on }));
		foreach ((string label, int value, Func<RunSettings, int, RunSettings> set, string? help) in new (string, int, Func<RunSettings, int, RunSettings>, string?)[]
		{
			("Cost -1 (1st)", run.MasteryCostLevel1, (r, v) => r with { MasteryCostLevel1 = v }, "Cards costing 1+ energy (not X) get 1 cheaper, never below 0."),
			("Cost -1 (2nd)", run.MasteryCostLevel2, (r, v) => r with { MasteryCostLevel2 = v }, null),
			("Cost -1 (3rd)", run.MasteryCostLevel3, (r, v) => r with { MasteryCostLevel3 = v }, null),
			("Gain Retain", run.MasteryRetainLevel, (r, v) => r with { MasteryRetainLevel = v }, null),
			("Lose Ethereal", run.MasteryEtherealLevel, (r, v) => r with { MasteryEtherealLevel = v }, null),
			("Gain Innate", run.MasteryInnateLevel, (r, v) => r with { MasteryInnateLevel = v }, null),
			("Lose Exhaust", run.MasteryExhaustLevel, (r, v) => r with { MasteryExhaustLevel = v }, "Skipped for cards that would loop or stack forever."),
			("+1 energy/draw (1st)", run.MasteryBonusLevel1, (r, v) => r with { MasteryBonusLevel1 = v }, "Only cards that already gain energy or draw cards."),
			("+1 energy/draw (2nd)", run.MasteryBonusLevel2, (r, v) => r with { MasteryBonusLevel2 = v }, null),
		})
		{
			AddSlider(upgrades, label, value, 0, RunSettings.MaxMasteryLevel, 1, v => v == 0 ? "Off" : "at +" + v, canEdit && run.MasteryEnabled, help,
				v => Save(r => set(r, v)));
		}

		VBoxContainer multiplayer = Page(Text("ENDLESS_MODE.config.tab_multiplayer", "Multiplayer"));
		multiplayer.AddChild(MakeLabel(Text("ENDLESS_MODE.config.team_synergy.title", "Team Synergy card sharing"), 20, new Color(0.55f, 0.88f, 0.94f)));
		Label localPrivacy = HelpLabel(Text("ENDLESS_MODE.config.team_synergy.local_help", "Local to you, including in a client's lobby. The host cannot reveal your cards. Off is the default; choosing a non-off mode shares only with teammates using the same mod version."));
		multiplayer.AddChild(localPrivacy);
		HBoxContainer sharingRow = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		sharingRow.AddThemeConstantOverride("separation", 12);
		Label sharingLabel = MakeLabel(Text("ENDLESS_MODE.config.team_synergy.sharing_label", "Share with teammates"), 15, new Color(0.95f, 0.93f, 0.84f));
		sharingLabel.CustomMinimumSize = new Vector2(190f, 30f);
		sharingRow.AddChild(sharingLabel);
		OptionButton sharingChoice = new() { FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(220f, 32f) };
		ApplyFont(sharingChoice);
		foreach (TeamSynergySharingMode mode in new[] { TeamSynergySharingMode.Off, TeamSynergySharingMode.TeamCards, TeamSynergySharingMode.FullHand })
		{
			sharingChoice.AddItem(TeamSynergyConfig.Label(mode), (int)mode);
		}
		sharingChoice.Selected = (int)TeamSynergyConfig.Sharing;
		sharingRow.AddChild(sharingChoice);
		multiplayer.AddChild(sharingRow);
		Label sharingHelp = HelpLabel(TeamSynergyConfig.Description(TeamSynergyConfig.Sharing));
		multiplayer.AddChild(sharingHelp);
		sharingChoice.ItemSelected += index =>
		{
			TeamSynergySharingMode mode = (TeamSynergySharingMode)index;
			TeamSynergyConfig.SetSharing(mode);
			sharingHelp.Text = TeamSynergyConfig.Description(mode);
		};
		AddToggle(multiplayer, "Show Team Synergy panel in combat", TeamSynergyConfig.PanelVisible, true,
			"Shows the read-only teammate panel on this PC. Hiding the panel does not stop your own sharing; use Off for that.",
			EndlessConfig.SetTeamSynergyPanelVisible);
		AddToggle(multiplayer, "Start Team Synergy panel collapsed", TeamSynergyConfig.PanelCollapsed, true,
			"Remembers whether the panel starts collapsed. You can also collapse or expand it during combat.",
			EndlessConfig.SetTeamSynergyPanelCollapsed);

		if (_tab >= pages.Count)
		{
			_tab = 0;
		}

		List<Button> tabButtons = new();
		for (int i = 0; i < pages.Count; i++)
		{
			int index = i;
			Button button = new() { Text = pages[i].Name, ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0f, 28f) };
			ApplyFont(button);
			button.AddThemeFontSizeOverride("font_size", 14);
			tabBar.AddChild(button);
			tabButtons.Add(button);
			button.Connect(BaseButton.SignalName.Pressed, Callable.From(() =>
			{
				_tab = index;
				ShowTab(pages, tabButtons, panel);
			}));
		}

		ShowTab(pages, tabButtons, null);

		screen.AddChild(panel);
		screen.MoveChild(panel, screen.GetChildCount() - 1);
		Vector2 viewport = panel.GetViewportRect().Size;
		panel.Position = new Vector2(Math.Max(24f, viewport.X - 524f), 128f);
	}

	private static void ShowTab(List<(string Name, VBoxContainer Page)> pages, List<Button> buttons, PanelContainer? panel)
	{
		for (int i = 0; i < pages.Count; i++)
		{
			pages[i].Page.Visible = i == _tab;
			buttons[i].SetPressedNoSignal(i == _tab);
		}

		panel?.ResetSize();
	}

	internal static string SlotOddsText(RunSettings run)
	{
		int total = run.SlotRollTotal;
		if (!run.SlotsAvailable)
		{
			return run.SlotsEnabled ? "All weights are 0: the Slot Machine will not appear." : "Slot Machine is off.";
		}

		int[] w = run.SlotRollWeights;
		return "Odds: " + string.Join(", ", SlotMachineRestSiteOption.OutcomeLabels.Select((label, i) => $"{label} {GambleRestSiteOption.Percent(w[i], total)}%")) + ".";
	}

	internal static string OddsText(RunSettings run)
	{
		int total = run.GambleWeightTotal;
		if (!run.GambleAvailable)
		{
			return run.GambleEnabled ? "All weights are 0: Gamble Upgrade will not appear." : "Gamble Upgrade is off.";
		}

		int[] w = run.GambleWeights;
		string P(int i) => GambleRestSiteOption.Percent(w[i], total) + "%";
		return $"Odds: destroyed {P(0)}, lose upgrades {P(1)}, +2 {P(2)}, +3 {P(3)}, +4 {P(4)}, jackpot (+{run.JackpotUpgrades}) {P(5)}. Weights are relative to their total.";
	}

	private static void AddSlider(VBoxContainer body, string labelText, int value, int min, int max, int step, Func<int, string> format, bool canEdit, string? help, Action<int> save)
	{
		body.AddChild(SliderRow(labelText, value, min, max, step, format, save, canEdit, _ => help ?? labelText));
		if (help != null)
		{
			body.AddChild(HelpLabel(help));
		}
	}

	private static void AddToggle(VBoxContainer body, string labelText, bool value, bool canEdit, string help, Action<bool> save)
	{
		body.AddChild(Toggle(labelText, value, canEdit, help, save));
		body.AddChild(HelpLabel(help));
	}

	private static void AddScalingOption(VBoxContainer body, string labelText, int percent, Action<int> save, bool canEdit, string helpKey)
	{
		Label help = HelpLabel(ScalingText(helpKey, percent));
		body.AddChild(SliderRow(labelText, percent, EndlessSettings.MinPercent, EndlessSettings.MaxPercent, EndlessSettings.PercentStep, v => v + "%", next =>
		{
			save(next);
			help.Text = ScalingText(helpKey, next);
		}, canEdit, value => ScalingText(helpKey, value)));
		body.AddChild(help);
	}

	private static void AddRewardOption(VBoxContainer body, EndlessOptionalReward reward, string labelText, EndlessSettings settings, bool canEdit, string helpKey)
	{
		string help = Text(helpKey, "Applies to future grants; existing relics and curses are not removed.");
		body.AddChild(RewardToggle(reward, labelText, settings, canEdit, help));
		body.AddChild(HelpLabel(help));
	}

	private static Label HelpLabel(string text)
	{
		Label label = MakeLabel(text, 12, new Color(0.8f, 0.82f, 0.84f, 0.95f));
		label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		label.CustomMinimumSize = new Vector2(470f, 0f);
		return label;
	}

	internal static string ScalingText(string key, int percent)
	{
		// Loop 2's bonus follows the chosen scaling mode (exponential compounds).
		int loopTwo = (int)Math.Round((EndlessRunModifier.LoopFactor(percent, 2, EndlessConfig.LocalRunSettings.ScalingMode) - 1m) * 100m);
		try
		{
			LocString text = new("events", key);
			text.Add("percent", percent);
			text.Add("loop_two", loopTwo);
			return text.GetFormattedText();
		}
		catch
		{
			return $"Enemy scaling: +{percent}% per loop; loop 2: +{loopTwo}%. 0% disables extra scaling.";
		}
	}

	private static HBoxContainer SliderRow(string labelText, int percent, int min, int max, int step, Func<int, string> format, Action<int> onChanged, bool canEdit, Func<int, string> describe)
	{
		HBoxContainer row = new() { MouseFilter = Control.MouseFilterEnum.Pass };
		row.AddThemeConstantOverride("separation", 10);

		Label label = MakeLabel(labelText, 15, new Color(0.95f, 0.93f, 0.84f));
		label.CustomMinimumSize = new Vector2(150f, 28f);
		row.AddChild(label);

		HSlider slider = new()
		{
			MinValue = min,
			MaxValue = max,
			Step = step,
			Value = percent,
			Editable = canEdit,
			CustomMinimumSize = new Vector2(230f, 28f),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			MouseFilter = canEdit ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore,
			FocusMode = canEdit ? Control.FocusModeEnum.All : Control.FocusModeEnum.None,
			TooltipText = describe(percent),
			Modulate = canEdit ? Colors.White : new Color(0.68f, 0.68f, 0.68f, 0.8f),
		};
		row.AddChild(slider);

		Label value = MakeLabel(format(percent), 15, new Color(0.95f, 0.78f, 0.22f));
		value.HorizontalAlignment = HorizontalAlignment.Right;
		value.CustomMinimumSize = new Vector2(56f, 28f);
		row.AddChild(value);

		slider.Connect(Godot.Range.SignalName.ValueChanged, Callable.From<double>(raw =>
		{
			int next = Math.Clamp((int)Math.Round(raw, MidpointRounding.AwayFromZero), min, max);
			value.Text = format(next);
			slider.TooltipText = describe(next);
			if (canEdit)
			{
				onChanged(next);
			}
		}));
		return row;
	}

	private static CheckBox RewardToggle(EndlessOptionalReward reward, string labelText, EndlessSettings settings, bool canEdit, string help) =>
		Toggle(labelText, settings.IsRewardEnabled(reward), canEdit, help, enabled => EndlessConfig.SetRewardEnabled(reward, enabled));

	private static CheckBox Toggle(string labelText, bool value, bool canEdit, string help, Action<bool> save)
	{
		CheckBox box = new()
		{
			Text = labelText,
			ButtonPressed = value,
			Disabled = !canEdit,
			MouseFilter = Control.MouseFilterEnum.Stop,
			FocusMode = canEdit ? Control.FocusModeEnum.All : Control.FocusModeEnum.None,
			CustomMinimumSize = new Vector2(360f, 28f),
			TooltipText = help,
		};
		ApplyFont(box);
		box.AddThemeFontSizeOverride("font_size", 15);
		box.AddThemeColorOverride("font_color", new Color(0.95f, 0.93f, 0.84f));
		try
		{
			box.AddThemeIconOverride("checked", CheckIcon(true, false));
			box.AddThemeIconOverride("unchecked", CheckIcon(false, false));
			box.AddThemeIconOverride("checked_disabled", CheckIcon(true, true));
			box.AddThemeIconOverride("unchecked_disabled", CheckIcon(false, true));
			foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
			{
				box.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Checkbox styling failed: {ex.Message}");
		}

		box.Connect(BaseButton.SignalName.Toggled, Callable.From<bool>(enabled =>
		{
			if (canEdit)
			{
				save(enabled);
			}
		}));
		return box;
	}

	private static ImageTexture CheckIcon(bool isChecked, bool isDisabled)
	{
		if (CheckBoxIcons.TryGetValue((isChecked, isDisabled), out ImageTexture? cached) && GodotObject.IsInstanceValid(cached))
		{
			return cached;
		}

		const int size = 22, border = 2, inset = 5;
		float a = isDisabled ? 0.45f : 1f;
		Color edge = new(0.88f, 0.86f, 0.78f, 0.95f * a);
		Color fill = new(0f, 0f, 0f, 0.4f * a);
		Color mark = new(0.95f, 0.78f, 0.22f, a);
		Image image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				bool isEdge = x < border || y < border || x >= size - border || y >= size - border;
				bool isMark = isChecked && x >= inset && y >= inset && x < size - inset && y < size - inset;
				image.SetPixel(x, y, isEdge ? edge : isMark ? mark : fill);
			}
		}

		ImageTexture texture = ImageTexture.CreateFromImage(image);
		CheckBoxIcons[(isChecked, isDisabled)] = texture;
		return texture;
	}

	internal static Label MakeLabel(string text, int fontSize, Color color)
	{
		MegaLabel label = new() { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, AutoSizeEnabled = false };
		ApplyFont(label);
		label.AddThemeFontSizeOverride("font_size", fontSize);
		label.AddThemeColorOverride("font_color", color);
		label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.72f));
		label.AddThemeConstantOverride("outline_size", 2);
		return label;
	}

	private static void ApplyFont(Control control)
	{
		try
		{
			if (control.GetThemeDefaultFont() is { } font)
			{
				control.AddThemeFontOverride("font", font);
			}

			FontControlUtils.ApplyLocaleFontSubstitution(control, FontType.Regular, "font");
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Font setup failed: {ex.Message}");
		}
	}

	private static void ConnectDrag(Control handle, PanelContainer panel)
	{
		handle.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(input =>
		{
			if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
			{
				if (button.Pressed)
				{
					_dragging = panel;
					_dragOffset = panel.GetGlobalMousePosition() - panel.GlobalPosition;
					panel.GetViewport().SetInputAsHandled();
				}
				else if (ReferenceEquals(_dragging, panel))
				{
					_dragging = null;
					panel.GetViewport().SetInputAsHandled();
				}
			}
			else if (input is InputEventMouseMotion && ReferenceEquals(_dragging, panel) && GodotObject.IsInstanceValid(panel))
			{
				Vector2 viewport = panel.GetViewportRect().Size;
				Vector2 target = panel.GetGlobalMousePosition() - _dragOffset;
				panel.GlobalPosition = new Vector2(
					Math.Clamp(target.X, 0f, Math.Max(0f, viewport.X - panel.Size.X)),
					Math.Clamp(target.Y, 0f, Math.Max(0f, viewport.Y - panel.Size.Y)));
				panel.GetViewport().SetInputAsHandled();
			}
		}));
	}

	internal static string Text(string key, string fallback)
	{
		try
		{
			return LocString.Exists("events", key) ? new LocString("events", key).GetFormattedText() : fallback;
		}
		catch
		{
			return fallback;
		}
	}

	private static bool CanEdit(NCharacterSelectScreen screen)
	{
		try
		{
			return screen.Lobby?.NetService?.Type != NetGameType.Client;
		}
		catch
		{
			return true;
		}
	}
}
