using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// A song that goes with what's on the screen rather than with any one cutscene, as the one at the start of Red Dead goes on
/// through three of them. There's one at a time.
/// </summary>
internal static class Score
{
	static (string Song, float From, SoundFile File, float Seconds) ready;
	static SoundHandle playing;
	static string song;
	static float ends;

	/// <summary>Whether it goes on when a cutscene ends, as somebody else will see to it.</summary>
	public static bool Kept { get; set; }
	public static bool Plays( string name ) => Left > 0 && song == name;
	/// <summary>Seconds of it that are still to come.</summary>
	public static float Left => playing is not null && playing.IsValid() ? Math.Max( 0, ends - RealTime.Now ) : 0;

	/// <summary>Unpacks a song, which takes a moment.</summary>
	/// <param name="from">Seconds to leave off its start.</param>
	public static async Task<bool> Fetch( RageGameMount game, string name, float from )
	{
		if ( ready.Song == name && ready.From == from && ready.File is not null ) return true;
		ready = default;
		var recording = await GameTask.RunInThreadAsync( () => game.ReadCutsceneAudio( name ) );
		if ( recording is null ) return false;
		// A long one takes a lot of memory
		var seconds = recording.Opus is { } opus ? opus.Packets.Min( x => x.Count ) * Core.Audio.RdrAudio.PacketSeconds : recording.Pcm is { } pcm ? pcm.Samples.Length / 2f / pcm.Channels / pcm.Rate : 0;
		if ( await RageSoundLoader.Create( recording, $"{game.Ident}/score/{name}_{from:0}.vsnd", from, rate: seconds > 200 && Room.IsSmall ? 24000 : 48000 ) is not { } file ) return false;
		game.Say( $"'{name}' is {seconds:0} s of music{(from > 0 ? $", from {from:0} s on" : "")}" );
		// s&box only knows how long it is once it has loaded, and asking before that is an error
		ready = (name, from, file, Math.Max( 0, seconds - from ));
		return true;
	}

	/// <summary>Plays what was fetched last, if anything was.</summary>
	public static void Begin( float volume = 1 )
	{
		var (name, _, file, seconds) = ready;
		ready = default;
		if ( file is null ) return;
		Stop( 0.3f );
		if ( Sound.PlayFile( file ) is not { } handle || !handle.IsValid() ) return;
		(playing, song, ends) = (handle, name, RealTime.Now + seconds);
		handle.ListenLocal = true;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = handle.OcclusionEnabled = handle.ReverbEnabled = handle.AirAbsorption = false;
		handle.Volume = volume;
	}

	public static void Stop( float fade )
	{
		if ( playing is not null && playing.IsValid() ) playing.Stop( fade );
		(playing, song, ends) = (null, null, 0);
	}
}
