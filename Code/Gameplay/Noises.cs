using RageMounts.Core.Audio;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>The <see cref="VehicleSounds"/>, turned into sounds s&amp;box can play the first time each is needed. Main thread only.</summary>
internal static class Noises
{
	static readonly Dictionary<string, SoundFile> made = [];

	static SoundFile Get( string name, bool loops, Func<short[]> make )
	{
		if ( made.TryGetValue( name, out var known ) && known is not null ) return known;
#pragma warning disable CS0618
		return made[name] = SoundFile.FromPcm( $"rage/noises/{name}.vsnd", Adpcm.ToBytes( make() ), 1, VehicleSounds.Rate, 16, loops );
#pragma warning restore CS0618
	}

	public static SoundFile Car => Get( "car", true, () => VehicleSounds.Engine( 27, 0.25f ) );
	public static SoundFile Bike => Get( "bike", true, () => VehicleSounds.Engine( 34, 0.5f ) );
	public static SoundFile Truck => Get( "truck", true, () => VehicleSounds.Engine( 17, 0.8f ) );
	public static SoundFile Skid => Get( "skid", true, VehicleSounds.Skid );
	public static SoundFile Rumble => Get( "rumble", true, VehicleSounds.Rumble );
	public static SoundFile Horn => Get( "horn", true, VehicleSounds.Horn );
	static SoundFile Hoof( int which ) => Get( $"hoof{which}", false, () => VehicleSounds.Hoof( which ) );
	static SoundFile Crash( int which ) => Get( $"crash{which}", false, () => VehicleSounds.Crash( which ) );

	public static void Step( Vector3 place, float volume ) => Once( Hoof( Game.Random.Int( 0, 3 ) ), place, volume, 0.9f + Game.Random.Float( 0, 0.2f ) );
	public static void Bang( Vector3 place, float volume ) => Once( Crash( Game.Random.Int( 0, 2 ) ), place, volume, 0.85f + Game.Random.Float( 0, 0.3f ) );

	static void Once( SoundFile file, Vector3 place, float volume, float pitch )
	{
		if ( file is null || Sound.PlayFile( file ) is not { } handle || !handle.IsValid() ) return;
		(handle.Position, handle.Volume, handle.Pitch, handle.Distance) = (place, volume, pitch * Special.Drag, 3500);
	}
}

/// <summary>A noise that goes on for as long as something does.</summary>
internal sealed class Drone( Func<ScriptSounds.Round> find )
{
	SoundHandle handle;
	ScriptSounds.Round round;
	float volume;

	/// <param name="loud">How loud it should be. It gets there in a moment, and stops altogether at zero.</param>
	public void Update( Vector3 place, float loud, float pitch )
	{
		volume = volume.LerpTo( loud, Math.Min( 1, Time.Delta * 9 ) );
		if ( volume < 0.004f && loud <= 0 ) { Stop(); return; }
		if ( !handle.IsValid() ) handle = (round = find()) is { File: { } sound } ? Sound.PlayFile( sound ) : null;
		if ( !handle.IsValid() ) return;
		(handle.Position, handle.Volume, handle.Pitch, handle.Distance) = (place, volume * round.Loud, Math.Clamp( pitch * round.Fast * Special.Drag, 0.05f, 6 ), 5000);
	}

	public void Stop() { if ( handle.IsValid() ) handle.Stop( 0.05f ); (handle, volume) = (null, 0); }
}
