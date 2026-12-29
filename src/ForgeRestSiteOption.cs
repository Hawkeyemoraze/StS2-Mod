using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace UnlimitedGameplay;

/// <summary>Uses the vanilla rest-site and player-choice synchronizers; every peer applies one identical Forge.</summary>
public sealed class ForgeRestSiteOption : RestSiteOption
{
	internal const string SmithIconPath = "res://images/ui/rest_site/option_smith.png";

	private RelicModel? _selection;

	public override string OptionId => "FORGE";

	public override IEnumerable<string> AssetPaths => [SmithIconPath];

	/// <summary>Gold per Forge from the run's settings (0 by default).</summary>
	private int Cost => RunSettings.For(Owner.RunState).ForgeGoldCost;

	private bool CanAfford => Owner.Gold >= Cost;

	public override bool IsEnabled => CanAfford && Owner.Relics.Any(RelicForgeState.CanForge);

	public override LocString Description
	{
		get
		{
			int cost = Cost;
			if (cost <= 0)
			{
				return base.Description;
			}

			LocString text = new("rest_site_ui", IsEnabled ? "OPTION_FORGE.descriptionCost" : "OPTION_FORGE.descriptionCostDisabled");
			text.Add("Cost", cost);
			return text;
		}
	}

	public ForgeRestSiteOption(Player owner)
		: base(owner)
	{
	}

	public override async Task<bool> OnSelect()
	{
		List<RelicModel> eligible = Owner.Relics.Where(RelicForgeState.CanForge).ToList();
		if (eligible.Count == 0 || !CanAfford)
		{
			return false;
		}

		_selection = await RelicSelectCmd.FromChooseARelicScreen(Owner, eligible);
		if (_selection == null || !RelicForgeState.CanForge(_selection) || !CanAfford)
		{
			return false;
		}

		// Runs on every peer through the rest-site synchronizer, like the Forge itself.
		int cost = Cost;
		if (cost > 0)
		{
			await PlayerCmd.LoseGold(cost, Owner, GoldLossType.Spent);
		}

		RelicForgeState.Forge(_selection);
		_selection.Flash();
		return true;
	}
}
