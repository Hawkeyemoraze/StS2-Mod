using Godot;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Logging;

namespace UnlimitedGameplay;

/// <summary>
/// Sound effects for the mod's rest-site options, using sounds that ship with the game. Files play through the game's
/// own sample player on the SFX bus (so the SFX volume setting applies), FMOD events through <see cref="SfxCmd"/>.
/// Only called from post-select VFX, never from synchronized game logic; a missing sound is logged, never thrown.
/// </summary>
internal static class ModSfx
{
	// Files in res://debug_audio (TmpSfx).
	internal const string Smith = "card_smith.mp3";
	internal const string Shatter = "chain_break.wav";
	internal const string Exhaust = "card_exhaust.mp3";
	internal const string Deny = "deny.mp3";
	internal const string Victory = "victory.mp3";
	internal const string Tick = "map_split_tick.mp3";
	internal const string Deal = "card_deal.mp3";
	internal const string RelicGet = "relic_get.mp3";
	internal const string Potion = "gain_potion.mp3";
	internal const string Hit = "heavy_attack.mp3";
	internal const string Doom = "doom_apply.mp3";
	internal const string Select = "card_select.mp3";

	// FMOD events the game itself plays.
	internal const string GoldSmall = "event:/sfx/ui/gold/gold_1";
	internal const string GoldBig = "event:/sfx/ui/gold/gold_3";
	internal const string Heal = "event:/sfx/heal";

	internal static string PathOf(string file) => TmpSfx.GetPath(file);

	internal static bool IsEvent(string sound) => sound.StartsWith("event:/", StringComparison.Ordinal);

	/// <summary>Whether the game ships this sound (files only; FMOD events are checked against the game's own uses by the lab).</summary>
	internal static bool Exists(string sound) => IsEvent(sound) || ResourceLoader.Exists(PathOf(sound));

	internal static void Play(string sound, float volume = 1f)
	{
		try
		{
			if (IsEvent(sound))
			{
				SfxCmd.Play(sound, volume);
			}
			else if (NDebugAudioManager.Instance is { } audio && ResourceLoader.Exists(PathOf(sound)))
			{
				audio.Play(sound, volume, PitchVariance.Small);
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Sound {sound} could not play: {ex.Message}");
		}
	}

	/// <summary>Plays a short series of ticks, like reels or a die rolling, then returns.</summary>
	internal static async Task Ticks(int count, float seconds, float volume = 0.8f)
	{
		for (int i = 0; i < count; i++)
		{
			Play(Tick, volume);
			try
			{
				await Cmd.CustomScaledWait(seconds, seconds, ignoreCombatEnd: true);
			}
			catch (Exception ex)
			{
				Log.Warn($"[{ModInfo.Id}] Sound timing failed: {ex.Message}");
				return;
			}
		}
	}
}
