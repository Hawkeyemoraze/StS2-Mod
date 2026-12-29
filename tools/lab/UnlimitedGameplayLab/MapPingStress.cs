using Godot;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Logging;
using UnlimitedGameplay;

namespace UnlimitedGameplayLab;

/// <summary>Map ping voice lines: files load, one ping plays exactly one line, cooldown, muted SFX, toggle off.</summary>
internal static class MapPingStress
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
			NDebugAudioManager? audio = NDebugAudioManager.Instance;
			Check(audio != null, "no game audio manager");
			Check(MapPingSounds.Streams.Count == MapPingSounds.Count, $"loaded {MapPingSounds.Streams.Count}/{MapPingSounds.Count} sounds");
			foreach (AudioStream stream in MapPingSounds.Streams)
			{
				Check(stream.GetLength() is > 0.5 and < 5.0, $"sound length {stream.GetLength():0.00}s");
			}

			Log.Info($"[UnlimitedGameplayLab] MAP-PING lengths={string.Join(",", MapPingSounds.Streams.Select(s => s.GetLength().ToString("0.00")))}");
			if (audio == null || failures.Count > 0)
			{
				return Report(checks, failures);
			}

			int Players() => audio.GetChildren().Count(n => n.Name.ToString().StartsWith(MapPingSounds.PlayerPrefix, StringComparison.Ordinal));
			int Ping()
			{
				MapPingSounds.BeginMapPing();
				try
				{
					return audio.Play(MapPingSounds.VanillaSound, 1f, PitchVariance.Medium);
				}
				finally
				{
					MapPingSounds.EndMapPing(null);
				}
			}

			MapPingSounds.LabEnabled = true;
			MapPingSounds.ResetCooldown();
			int plays = MapPingSounds.Plays, players = Players();
			Check(Ping() == -1, "ping did not replace the game's sound");
			Check(MapPingSounds.Plays == plays + 1 && Players() == players + 1, $"one ping started {MapPingSounds.Plays - plays} lines / {Players() - players} players");

			plays = MapPingSounds.Plays;
			players = Players();
			Check(Ping() == -1 && MapPingSounds.Plays == plays && Players() == players, "a repeat within the cooldown stacked another line");

			int sfx = AudioServer.GetBusIndex("SFX");
			Check(sfx >= 0, "no SFX bus");
			if (sfx >= 0)
			{
				float before = AudioServer.GetBusVolumeDb(sfx);
				AudioServer.SetBusVolumeDb(sfx, Mathf.LinearToDb(0f));
				MapPingSounds.ResetCooldown();
				plays = MapPingSounds.Plays;
				Check(Ping() == -1 && MapPingSounds.Plays == plays, "SFX volume 0 still played a line");
				AudioServer.SetBusVolumeDb(sfx, before);
			}

			MapPingSounds.LabEnabled = false;
			MapPingSounds.ResetCooldown();
			plays = MapPingSounds.Plays;
			Check(Ping() >= 0 && MapPingSounds.Plays == plays, "toggle off did not fall back to the game's sound");

			MapPingSounds.LabEnabled = true;
			plays = MapPingSounds.Plays;
			Check(audio.Play(MapPingSounds.VanillaSound) >= 0 && MapPingSounds.Plays == plays, "the same sound outside a map ping was replaced");

			HashSet<int> picked = new();
			for (int i = 0; i < 90; i++)
			{
				MapPingSounds.ResetCooldown();
				Ping();
				picked.Add(MapPingSounds.LastIndex);
			}

			Check(picked.Count == MapPingSounds.Count, $"random pick used {picked.Count}/{MapPingSounds.Count} lines");
		}
		catch (Exception ex)
		{
			failures.Add(ex.ToString());
		}
		finally
		{
			MapPingSounds.LabEnabled = null;
			MapPingSounds.ResetCooldown();
		}

		return Report(checks, failures);
	}

	private static bool Report(int checks, List<string> failures)
	{
		if (failures.Count == 0)
		{
			Log.Info($"[UnlimitedGameplayLab] MAP-PING-STRESS-PASS checks={checks} sounds={MapPingSounds.Streams.Count}");
			return true;
		}

		Log.Error($"[UnlimitedGameplayLab] LAB-FAIL MAP-PING: {string.Join(" | ", failures)}");
		return false;
	}
}
