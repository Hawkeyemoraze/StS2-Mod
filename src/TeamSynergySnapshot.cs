using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace UnlimitedGameplay;

internal enum SynergyPileKind : byte
{
	Hand = 1,
	Draw = 2,
	Discard = 3,
}

internal sealed class TeamSynergyCardEntry
{
	public string ModelId { get; set; } = string.Empty;
	public SynergyPileKind Pile { get; set; }
	public int PileIndex { get; set; }
	public int UpgradeLevel { get; set; }
	public bool ShowCost { get; set; }
	public bool CostsX { get; set; }
	public int Cost { get; set; }
	public string Title { get; set; } = string.Empty;
	public string Description { get; set; } = string.Empty;

	internal int WireTextBytes => TeamSynergyWire.Utf8Count(ModelId) + TeamSynergyWire.Utf8Count(Title) + TeamSynergyWire.Utf8Count(Description);
}

/// <summary>Immutable-by-convention display data. No recipient-side CardModel is created from this payload.</summary>
internal sealed class TeamSynergySnapshot
{
	public byte Protocol { get; set; } = ModProtocol.Version;
	public byte Schema { get; set; } = ModProtocol.TeamSynergySchema;
	public ulong OwnerId { get; set; }
	public RunIdentity Identity { get; set; }
	public uint Revision { get; set; }
	public TeamSynergySharingMode Mode { get; set; }
	public List<TeamSynergyCardEntry> Entries { get; set; } = [];

	internal static TeamSynergySnapshot Capture(Player owner, RunIdentity identity, TeamSynergySharingMode mode, uint revision)
	{
		TeamSynergySnapshot snapshot = new()
		{
			OwnerId = owner.NetId,
			Identity = identity,
			Revision = revision,
			Mode = mode,
		};
		if (mode == TeamSynergySharingMode.Off || owner.PlayerCombatState == null)
		{
			return snapshot;
		}

		int textBytes = 0;
		PileType[] piles = mode == TeamSynergySharingMode.FullHand ? [PileType.Hand] : [PileType.Hand, PileType.Draw, PileType.Discard];
		foreach (PileType pileType in piles)
		{
			IReadOnlyList<CardModel> cards = pileType.GetPile(owner).Cards;
			for (int i = 0; i < cards.Count && snapshot.Entries.Count < ModProtocol.MaxSynergyCards; i++)
			{
				CardModel card = cards[i];
				if (mode == TeamSynergySharingMode.TeamCards && !TeamSynergyCardRules.IsTeamCard(card.Id.Entry))
				{
					continue;
				}

				TeamSynergyCardEntry entry = FromModel(card, pileType, i);
				int entryBytes = entry.WireTextBytes;
				if (textBytes + entryBytes > ModProtocol.MaxSynergyTextBytes)
				{
					continue;
				}

				textBytes += entryBytes;
				snapshot.Entries.Add(entry);
			}
		}

		return snapshot;
	}

	private static TeamSynergyCardEntry FromModel(CardModel card, PileType pileType, int index)
	{
		bool showCost = card.EnergyCost.Canonical >= 0;
		return new TeamSynergyCardEntry
		{
			ModelId = TeamSynergyWire.Truncate(card.Id.Entry, ModProtocol.MaxModelIdBytes),
			Pile = pileType switch { PileType.Hand => SynergyPileKind.Hand, PileType.Draw => SynergyPileKind.Draw, _ => SynergyPileKind.Discard },
			PileIndex = index,
			UpgradeLevel = card.CurrentUpgradeLevel,
			ShowCost = showCost,
			CostsX = card.EnergyCost.CostsX,
			Cost = showCost && !card.EnergyCost.CostsX ? card.EnergyCost.GetWithModifiers(CostModifiers.All) : 0,
			Title = TeamSynergyWire.Truncate(PlainText(card.Title), ModProtocol.MaxTitleBytes),
			Description = TeamSynergyWire.Truncate(PlainText(card.GetDescriptionForPile(pileType)), ModProtocol.MaxDescriptionBytes),
		};
	}

	internal string Fingerprint()
	{
		StringBuilder value = new();
		Append(value, Identity.RunSeed ?? string.Empty);
		value.Append('|').Append(Identity.Loop).Append('|').Append(Identity.Location).Append('|')
			.Append(Identity.CumulativeFloor).Append('|').Append(Identity.CombatId).Append('|').Append((byte)Mode);
		foreach (TeamSynergyCardEntry entry in Entries)
		{
			value.Append("|C").Append(entry.PileIndex).Append(':').Append((byte)entry.Pile).Append(':')
				.Append(entry.UpgradeLevel).Append(':').Append(entry.ShowCost).Append(':').Append(entry.CostsX).Append(':').Append(entry.Cost);
			Append(value, entry.ModelId);
			Append(value, entry.Title);
			Append(value, entry.Description);
		}

		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
		static void Append(StringBuilder target, string text) => target.Append(':').Append(text.Length).Append(':').Append(text);
	}

	internal bool IsValid()
	{
		if (Protocol != ModProtocol.Version || Schema != ModProtocol.TeamSynergySchema || OwnerId == 0 || Revision == 0
			|| !Enum.IsDefined(Mode) || Entries.Count > ModProtocol.MaxSynergyCards
			|| TeamSynergyWire.Utf8Count(Identity.RunSeed ?? string.Empty) > ModProtocol.MaxRunSeedBytes)
		{
			return false;
		}

		if (Mode == TeamSynergySharingMode.Off)
		{
			return Entries.Count == 0;
		}

		int textBytes = 0;
		foreach (TeamSynergyCardEntry entry in Entries)
		{
			if (string.IsNullOrEmpty(entry.ModelId) || !Enum.IsDefined(entry.Pile) || entry.PileIndex < 0 || entry.PileIndex > 65_535
				|| entry.UpgradeLevel < 0 || (Mode == TeamSynergySharingMode.FullHand && entry.Pile != SynergyPileKind.Hand)
				|| (Mode == TeamSynergySharingMode.TeamCards && !TeamSynergyCardRules.IsTeamCard(entry.ModelId))
				|| TeamSynergyWire.Utf8Count(entry.ModelId) > ModProtocol.MaxModelIdBytes
				|| TeamSynergyWire.Utf8Count(entry.Title) > ModProtocol.MaxTitleBytes
				|| TeamSynergyWire.Utf8Count(entry.Description) > ModProtocol.MaxDescriptionBytes)
			{
				return false;
			}

			textBytes += entry.WireTextBytes;
		}

		return textBytes <= ModProtocol.MaxSynergyTextBytes;
	}

	private static string PlainText(string text)
	{
		string withoutImages = Regex.Replace(text, @"\[img\].*?\[/img\]", string.Empty, RegexOptions.Singleline, TimeSpan.FromMilliseconds(50));
		return Regex.Replace(withoutImages, @"\[/?[^\]]+\]", string.Empty, RegexOptions.None, TimeSpan.FromMilliseconds(50)).Trim();
	}
}

/// <summary>UTF-8 strings with 16-bit lengths, preventing malformed packets from requesting huge allocations.</summary>
internal static class TeamSynergyWire
{
	internal static int Utf8Count(string value) => Encoding.UTF8.GetByteCount(value);

	internal static string Truncate(string value, int maxBytes)
	{
		if (Utf8Count(value) <= maxBytes)
		{
			return value;
		}

		int bytes = 0, chars = 0;
		foreach (Rune rune in value.EnumerateRunes())
		{
			if (bytes + rune.Utf8SequenceLength > maxBytes)
			{
				break;
			}

			bytes += rune.Utf8SequenceLength;
			chars += rune.Utf16SequenceLength;
		}

		return value[..chars];
	}

	internal static void WriteString(PacketWriter writer, string value, int maxBytes)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(value);
		if (bytes.Length > maxBytes || bytes.Length > ushort.MaxValue)
		{
			throw new InvalidDataException($"Synergy text is {bytes.Length} bytes; limit is {Math.Min(maxBytes, ushort.MaxValue)}.");
		}

		writer.WriteUShort((ushort)bytes.Length);
		writer.WriteBytes(bytes, bytes.Length);
	}

	internal static string ReadString(PacketReader reader, int maxBytes)
	{
		int length = reader.ReadUShort();
		if (length > maxBytes)
		{
			throw new InvalidDataException($"Synergy text is {length} bytes; limit is {maxBytes}.");
		}

		byte[] bytes = new byte[length];
		reader.ReadBytes(bytes, length);
		return Encoding.UTF8.GetString(bytes);
	}
}
