using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Focused privacy, display-DTO, versioning, serialization, and stale-packet tests for Team Synergy.</summary>
internal static class TeamSynergyStress
{
	public static bool RunAll()
	{
		List<string> failures = [];
		int checks = 0;
		try
		{
			Check(new EndlessConfig().TeamSynergySharingConfig == "off", "installation default shares nothing");
			Check(TeamSynergyConfig.Parse(null) == TeamSynergySharingMode.Off && TeamSynergyConfig.Parse("garbage") == TeamSynergySharingMode.Off,
				"missing and unknown privacy values fail closed");
			Check(TeamSynergyConfig.Parse("team_cards") == TeamSynergySharingMode.TeamCards
				&& TeamSynergyConfig.Parse("full_hand") == TeamSynergySharingMode.FullHand, "both opt-in modes parse explicitly");
			Check(TeamSynergyConfig.Description(TeamSynergySharingMode.Off).Contains("no card information", StringComparison.OrdinalIgnoreCase)
				&& TeamSynergyConfig.Description(TeamSynergySharingMode.TeamCards).Contains("draw pile", StringComparison.OrdinalIgnoreCase)
				&& TeamSynergyConfig.Description(TeamSynergySharingMode.FullHand).Contains("every card", StringComparison.OrdinalIgnoreCase),
				"in-game help explains each disclosure boundary");

			string[] modelIds = ModelDb.AllCards.Select(c => c.Id.Entry).ToArray();
			string[] missing = TeamSynergyCardRules.Entries.Keys.Where(id => !modelIds.Contains(id, StringComparer.Ordinal)).ToArray();
			Check(missing.Length == 0, $"every registry ID exists (missing: {string.Join(",", missing)})");
			string[] alliedMissing = ModelDb.AllCards.Where(c => c.TargetType is TargetType.AnyAlly or TargetType.AllAllies)
				.Select(c => c.Id.Entry).Where(id => !TeamSynergyCardRules.IsTeamCard(id)).ToArray();
			Check(alliedMissing.Length == 0, $"all allied-target cards are registered (missing: {string.Join(",", alliedMissing)})");
			Check(!TeamSynergyCardRules.IsTeamCard("STRIKE_IRONCLAD") && TeamSynergyCardRules.IsTeamCard("RALLY"),
				"classifier uses its explicit registry rather than guessing from text");

			Player player = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.all, 424242);
			RunState state = RunState.CreateForTest([player], seed: "SYNERGY-LAB");
			player.ResetCombatState();
			RunSettings.LabOverride = RunSettings.Default;
			CardModel rally = ModelDb.Card<Rally>().ToMutable();
			rally.Owner = player;
			CardModel strike = ModelDb.Card<StrikeIronclad>().ToMutable();
			strike.Owner = player;
			CardModel coordinate = ModelDb.Card<Coordinate>().ToMutable();
			coordinate.Owner = player;
			CardModel bash = ModelDb.Card<Bash>().ToMutable();
			bash.Owner = player;
			player.PlayerCombatState!.Hand.AddInternal(rally);
			player.PlayerCombatState.Hand.AddInternal(strike);
			player.PlayerCombatState.DrawPile.AddInternal(coordinate);
			player.PlayerCombatState.DiscardPile.AddInternal(bash);
			string baseDescription = rally.GetDescriptionForPile(PileType.Hand);
			for (int i = 0; i < 300; i++)
			{
				rally.UpgradeInternal();
				rally.FinalizeUpgradeInternal();
			}

			RunIdentity identity = new(state.Rng.StringSeed ?? "", 2, state.RunLocation, 77, 19, 4);
			TeamSynergySnapshot team = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.TeamCards, 7);
			Check(team.IsValid() && team.Entries.Count == 3, $"Team Cards contains only three registered cards (actual {team.Entries.Count})");
			Check(team.Entries.All(e => e.ModelId != "STRIKE_IRONCLAD") && team.Entries.Any(e => e.Pile == SynergyPileKind.Hand)
				&& team.Entries.Any(e => e.Pile == SynergyPileKind.Draw) && team.Entries.Any(e => e.Pile == SynergyPileKind.Discard),
				"Team Cards covers hand, draw, and discard without leaking Strike");
			TeamSynergyCardEntry rallied = team.Entries.Single(e => e.ModelId == "RALLY");
			Check(rallied.UpgradeLevel == 300 && rallied.Title.Contains("300", StringComparison.Ordinal), "32-bit upgrade level and owner title survive +300");
			Check(rallied.Description.Length > 0 && rallied.Description != PlainForComparison(baseDescription)
				&& !rallied.Description.Contains('[') && !rallied.Description.Contains(']'), "effective upgraded description is plain text, not the base text or BBCode");
			Check(rallied.Cost == rally.EnergyCost.GetWithModifiers(CostModifiers.All), "display cost comes from the owner's actual modified card");

			TeamSynergySnapshot off = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.Off, 8);
			Check(off.IsValid() && off.Entries.Count == 0 && off.Mode == TeamSynergySharingMode.Off, "Off capture contains no card payload");
			TeamSynergySnapshot full = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.FullHand, 9);
			Check(full.IsValid() && full.Entries.Count == 2 && full.Entries.All(e => e.Pile == SynergyPileKind.Hand)
				&& full.Entries.Any(e => e.ModelId == "STRIKE_IRONCLAD"), "Full Hand includes unclassified hand cards but no draw or discard cards");
			Check(full.Fingerprint() == TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.FullHand, 10).Fingerprint(),
				"revision alone does not change the publication fingerprint");
			TeamSynergyCardEntry changed = full.Entries[0];
			string oldFingerprint = full.Fingerprint();
			changed.UpgradeLevel++;
			Check(full.Fingerprint() != oldFingerprint, "card changes invalidate the publication fingerprint");
			changed.UpgradeLevel--;

			TeamSynergySnapshot roundTripped = RoundTrip(team);
			Check(roundTripped.IsValid() && roundTripped.OwnerId == player.NetId && roundTripped.Revision == 7
				&& roundTripped.Identity.SameContext(identity) && roundTripped.Entries.Count == team.Entries.Count
				&& roundTripped.Entries.Single(e => e.ModelId == "RALLY").UpgradeLevel == 300
				&& roundTripped.Entries.Single(e => e.ModelId == "RALLY").Description == rallied.Description,
				"reliable packet round-trip preserves identity, text, piles, and high upgrade levels");
			Check(RoundTrip(off).Entries.Count == 0, "Off packet round-trip stays empty");

			TeamSynergySnapshot newer = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.TeamCards, 8);
			Check(!TeamSynergyNet.IsNewer(team, team) && !TeamSynergyNet.IsNewer(team, TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.TeamCards, 6))
				&& TeamSynergyNet.IsNewer(team, newer), "equal and older revisions are rejected");
			RunIdentity nextCombat = identity with { CombatId = identity.CombatId + 1 };
			Check(TeamSynergyNet.IsNewer(team, TeamSynergySnapshot.Capture(player, nextCombat, TeamSynergySharingMode.TeamCards, 1)),
				"a new combat can start its revision sequence after old data is cleared");

			TeamSynergySnapshot invalidFull = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.FullHand, 10);
			invalidFull.Entries.Add(team.Entries.Single(e => e.Pile == SynergyPileKind.Draw));
			Check(!invalidFull.IsValid(), "Full Hand rejects a draw-pile entry");
			TeamSynergySnapshot invalidTeam = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.TeamCards, 10);
			invalidTeam.Entries.Add(new TeamSynergyCardEntry { ModelId = "STRIKE_IRONCLAD", Pile = SynergyPileKind.Hand });
			Check(!invalidTeam.IsValid(), "Team Cards rejects an unclassified entry");
			TeamSynergySnapshot invalidOff = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.Off, 10);
			invalidOff.Entries.Add(team.Entries[0]);
			Check(!invalidOff.IsValid(), "Off rejects any card entry");
			TeamSynergySnapshot invalidMode = TeamSynergySnapshot.Capture(player, identity, TeamSynergySharingMode.TeamCards, 10);
			invalidMode.Mode = (TeamSynergySharingMode)99;
			Check(!invalidMode.IsValid(), "unknown sharing enum is rejected");
			Check(!RoundTripWithMode(team, 99).IsValid(), "unknown sharing enum survives deserialization only to be rejected");
			Check(TeamSynergyWire.Truncate("A💙B", 5) == "A💙" && TeamSynergyWire.Utf8Count(TeamSynergyWire.Truncate("A💙B", 5)) <= 5
				&& TeamSynergyWire.Truncate("A💙B", 4) == "A" && TeamSynergyWire.Truncate("A💙B", 0) == string.Empty,
				"UTF-8 truncation respects byte limits without splitting a character");
			Log.Info($"[UnlimitedGameplayLab] SYNERGY-REGISTRY entries={TeamSynergyCardRules.Entries.Count} allied={alliedMissing.Length} missing={missing.Length}");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			RunSettings.LabOverride = null;
		}

		foreach (string failure in failures)
		{
			Log.Error($"[UnlimitedGameplayLab] LAB-FAIL Team Synergy: {failure}");
		}

		if (failures.Count == 0)
		{
			Log.Info($"[UnlimitedGameplayLab] TEAM-SYNERGY-STRESS-PASS checks={checks}");
		}

		return failures.Count == 0;

		void Check(bool condition, string description)
		{
			checks++;
			if (!condition)
			{
				failures.Add(description);
			}
		}
	}

	private static TeamSynergySnapshot RoundTrip(TeamSynergySnapshot source)
	{
		PacketWriter writer = new();
		new TeamSynergySnapshotMessage { Data = source }.Serialize(writer);
		writer.ZeroByteRemainder();
		PacketReader reader = new();
		reader.Reset(writer.Buffer.Take((writer.BitPosition + 7) / 8).ToArray());
		TeamSynergySnapshotMessage message = new();
		message.Deserialize(reader);
		return message.Data!;
	}

	private static TeamSynergySnapshot RoundTripWithMode(TeamSynergySnapshot source, byte mode)
	{
		// Deserialize a separately modified DTO: malformed enum validation does not depend on packet implementation details.
		TeamSynergySnapshot result = RoundTrip(source);
		result.Mode = (TeamSynergySharingMode)mode;
		return result;
	}

	private static string PlainForComparison(string text)
	{
		string result = System.Text.RegularExpressions.Regex.Replace(text, @"\[img\].*?\[/img\]", string.Empty, System.Text.RegularExpressions.RegexOptions.Singleline);
		return System.Text.RegularExpressions.Regex.Replace(result, @"\[/?[^\]]+\]", string.Empty).Trim();
	}
}
