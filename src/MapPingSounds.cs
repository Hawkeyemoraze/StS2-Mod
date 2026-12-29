using Godot;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Logging;

namespace UnlimitedGameplay;

/// <summary>
/// Custom voice lines for the multiplayer map ping (double-clicking the map point you already voted for). The game
/// plays "map_ping.mp3" from NMapScreen.PingMapCoord for local and teammates' pings alike; while that method runs, the
/// sound is swapped for one of the recordings in res://UnlimitedGameplay/audio/map_ping_N.ogg (.wav also accepted),
/// picked at random. Purely local presentation: the ping message itself is untouched, and each peer picks its own line.
/// Plays on the game's SFX bus, so the SFX and master volume settings apply. Missing or broken files fall back to the
/// game's own sound; nothing here ever throws into the game.
/// </summary>
internal static class MapPingSounds
{
	internal const int Count = 3;
	internal const string VanillaSound = "map_ping.mp3";
	internal const ulong CooldownMs = 300;
	internal const string PlayerPrefix = "UgMapPing";

	private static AudioStream[]? _streams;
	private static ulong _lastPlayMs;
	private static bool _played;

	[ThreadStatic]
	private static bool _inMapPing;

	/// <summary>Lab: overrides the config toggle.</summary>
	internal static bool? LabEnabled;

	/// <summary>Lab: how many recordings started, and the last one picked.</summary>
	internal static int Plays;
	internal static int LastIndex = -1;

	internal static string PathOf(int index, string extension) => $"res://{ModInfo.Id}/audio/map_ping_{index + 1}.{extension}";

	/// <summary>The recordings that loaded, in file order (loaded once).</summary>
	internal static IReadOnlyList<AudioStream> Streams => _streams ??= Load();

	internal static bool Enabled => LabEnabled ?? EndlessConfig.MapPingSounds;

	private static AudioStream[] Load()
	{
		List<AudioStream> streams = new();
		for (int i = 0; i < Count; i++)
		{
			try
			{
				AudioStream? stream = null;
				string ogg = PathOf(i, "ogg");
				string wav = PathOf(i, "wav");
				if (Godot.FileAccess.FileExists(ogg))
				{
					stream = AudioStreamOggVorbis.LoadFromBuffer(Godot.FileAccess.GetFileAsBytes(ogg));
				}
				else if (Godot.FileAccess.FileExists(wav))
				{
					stream = AudioStreamWav.LoadFromBuffer(Godot.FileAccess.GetFileAsBytes(wav));
				}

				if (stream != null && stream.GetLength() > 0)
				{
					streams.Add(stream);
				}
				else
				{
					Log.Info($"[{ModInfo.Id}] Map ping sound {i + 1} not found or empty; using the game's sound for it.");
				}
			}
			catch (Exception ex)
			{
				Log.Warn($"[{ModInfo.Id}] Map ping sound {i + 1} could not load: {ex.Message}");
			}
		}

		Log.Info($"[{ModInfo.Id}] Map ping sounds loaded: {streams.Count}/{Count}.");
		return [.. streams];
	}

	/// <summary>Patches NMapScreen.PingMapCoord (prefix + finalizer) and NDebugAudioManager.Play (prefix).</summary>
	internal static bool Install(HarmonyLib.Harmony harmony)
	{
		try
		{
			System.Reflection.MethodInfo ping = HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen), "PingMapCoord")
				?? throw new MissingMethodException("NMapScreen.PingMapCoord");
			System.Reflection.MethodInfo play = HarmonyLib.AccessTools.Method(typeof(NDebugAudioManager), nameof(NDebugAudioManager.Play), [typeof(string), typeof(float), typeof(PitchVariance)])
				?? throw new MissingMethodException("NDebugAudioManager.Play");
			harmony.Patch(play, prefix: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(MapPingSounds), nameof(ReplacePingSound))));
			harmony.Patch(ping, prefix: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(MapPingSounds), nameof(BeginMapPing))),
				finalizer: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(MapPingSounds), nameof(EndMapPing))));
			return true;
		}
		catch (Exception ex)
		{
			Log.Error($"[{ModInfo.Id}] Map ping sounds unavailable: {ex.Message}");
			return false;
		}
	}

	/// <summary>Harmony prefix on NMapScreen.PingMapCoord.</summary>
	internal static void BeginMapPing() => _inMapPing = true;

	/// <summary>Harmony finalizer on NMapScreen.PingMapCoord.</summary>
	internal static Exception? EndMapPing(Exception? __exception)
	{
		_inMapPing = false;
		return __exception;
	}

	/// <summary>Harmony prefix on NDebugAudioManager.Play: inside a map ping, plays a recording instead of the game's sound.</summary>
	internal static bool ReplacePingSound(string streamName, float volume, ref int __result)
	{
		if (!_inMapPing || streamName != VanillaSound)
		{
			return true;
		}

		try
		{
			if (Handle(volume))
			{
				__result = -1;
				return false;
			}
		}
		catch (Exception ex)
		{
			Log.Warn($"[{ModInfo.Id}] Map ping sound failed: {ex.Message}");
		}

		return true;
	}

	/// <summary>
	/// Plays one recording at random. Returns false when the game's own sound should play instead (toggle off, no
	/// files); true when this handled the ping, including when it stayed quiet (repeat within the cooldown, SFX muted).
	/// </summary>
	internal static bool Handle(float volume = 1f)
	{
		if (!Enabled || Streams.Count == 0)
		{
			return false;
		}

		ulong now = Time.GetTicksMsec();
		if (_played && now - _lastPlayMs < CooldownMs)
		{
			return true;
		}

		_played = true;
		_lastPlayMs = now;
		if (volume <= 0f || SfxSilent() || NDebugAudioManager.Instance is not { } parent || !GodotObject.IsInstanceValid(parent))
		{
			return true;
		}

		int index = Random.Shared.Next(Streams.Count);
		AudioStreamPlayer player = new()
		{
			Name = $"{PlayerPrefix}{index + 1}",
			Stream = Streams[index],
			Bus = "SFX",
			VolumeLinear = volume,
		};
		parent.AddChild(player);
		player.Finished += player.QueueFree;
		player.Play();
		LastIndex = index;
		Plays++;
		return true;
	}

	/// <summary>Lab: forgets the cooldown.</summary>
	internal static void ResetCooldown() => _played = false;

	private static bool SfxSilent()
	{

		foreach (string bus in new[] { "SFX", "Master" })
		{
			int index = AudioServer.GetBusIndex(bus);
			if (index >= 0 && (AudioServer.IsBusMute(index) || Mathf.DbToLinear(AudioServer.GetBusVolumeDb(index)) <= 0.0001f))
			{
				return true;
			}
		}

		return false;
	}
}
