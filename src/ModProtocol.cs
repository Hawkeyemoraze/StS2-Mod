namespace UnlimitedGameplay;

/// <summary>Versioning and hard limits for optional mod-to-mod display messages.</summary>
internal static class ModProtocol
{
	internal const byte Version = 1;
	internal const byte TeamSynergySchema = 1;
	internal const int MaxSynergyCards = 48;
	internal const int MaxRunSeedBytes = 128;
	internal const int MaxModelIdBytes = 96;
	internal const int MaxTitleBytes = 256;
	internal const int MaxDescriptionBytes = 2048;
	internal const int MaxSynergyTextBytes = 65_536;
}
