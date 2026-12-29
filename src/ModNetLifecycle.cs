using MegaCrit.Sts2.Core.Logging;

namespace UnlimitedGameplay;

/// <summary>Run-level cleanup for optional network features and their combat-scoped publishers.</summary>
internal static class ModNetLifecycle
{
	internal static void ResetForRunLifecycle()
	{
		try
		{
			TeamSynergySession.ResetForRunLifecycle();
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Optional network cleanup failed: {ex.Message}");
		}
	}
}
