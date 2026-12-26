using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Audio;

/// <summary>
/// RDR1's gunshots. A cutscene's recording has none, as the scene fires its guns while it plays, so the sound comes from
/// the gun. Each has a file with everything it does in it, and nothing says which of those is the shot.
/// </summary>
internal static class GunSounds
{
	/// <summary>For a gun that has no file of its own, another of its kind.</summary>
	static readonly (string Kind, string Group, string Usual)[] Kinds =
	[
		("revolver", "pistol", "revolver_cattleman"), ("pistol", "pistol", "pistol_volcanic"), ("repeater", "repeater", "repeater_winchester"),
		("rifle", "rifle", "rifle_springfield"), ("shotgun", "shotgun", "shotgun_doublebarrel"), ("sniperrifle", "sniperrifle", "sniperrifle_rollingblock")
	];

	/// <summary>What the file with a gun's sounds could be called, best first. The gun "revolver_cattleman01x" is "base_pistol_revolver_cattleman".</summary>
	/// <param name="model">The gun's model, or what a scene calls it.</param>
	public static IEnumerable<string> Files( string model )
	{
		var name = model.Split( ':' )[0].ToLowerInvariant();
		var end = 0;
		while ( end < name.Length && !char.IsAsciiDigit( name[end] ) ) end++;
		name = name[..end].TrimEnd( '_', ' ' );
		var kind = Array.Find( Kinds, x => name.StartsWith( x.Kind + "_" ) );
		if ( kind.Kind is null ) return [];
		return new[] { $"base_{kind.Group}_{name}", $"base_{kind.Group}_{kind.Usual}" }.Distinct();
	}

	/// <summary>Whether it takes a big flash and a big bang.</summary>
	public static bool IsBig( string model ) => model.StartsWith( "shotgun" ) || model.StartsWith( "rifle" ) || model.StartsWith( "sniperrifle" );

	const float Moment = 0.01f;

	/// <summary>How loud a sound gets once it's as loud as it should be, and how soon it does, in seconds.</summary>
	public static (float Peak, float Until) Attack( short[] samples, int rate, float volume )
	{
		var window = Math.Max( 1, (int)(rate * Moment) );
		var loud = new float[samples.Length / window];
		for ( var i = 0; i < loud.Length; i++ )
		{
			var sum = 0f;
			for ( var k = 0; k < window; k++ ) { var x = samples[i * window + k] / 32768f; sum += x * x; }
			loud[i] = MathF.Sqrt( sum / window ) * volume;
		}
		if ( loud.Length == 0 ) return (0, 0);
		var peak = loud.Max();
		return (peak, Array.FindIndex( loud, x => x >= peak * 0.5f ) * Moment);
	}

	/// <summary>
	/// Finds the shots among everything a gun does. They're by far the loudest and they start at once, where the same shot
	/// from far away swells up and a reload clicks along quietly. There are often a few, so they don't all sound the same.
	/// </summary>
	public static int[] Shots( IReadOnlyList<(short[] Samples, int Rate, float Volume)> sounds )
	{
		var heard = sounds.Select( ( x, i ) => (Index: i, Heard: Attack( x.Samples, x.Rate, x.Volume ), Seconds: x.Samples.Length / (float)x.Rate) ).ToArray();
		var sudden = heard.Where( x => x.Heard.Until <= 0.08f && x.Seconds is > 0.12f and < 12 && x.Heard.Peak > 0 ).ToArray();
		if ( sudden.Length == 0 ) return [];
		var loudest = sudden.Max( x => x.Heard.Peak );
		// Within two decibels
		return [.. sudden.Where( x => x.Heard.Peak >= loudest * 0.79f ).OrderByDescending( x => x.Heard.Peak ).Take( 4 ).Select( x => x.Index )];
	}

	/// <summary>A shot made from nothing, for when the game's own can't be read: a crack, a thump, and the hills answering.</summary>
	public static short[] Made( bool big, int rate, int variation )
	{
		var random = new Random( 1899 + variation );
		var samples = new short[(int)(rate * (big ? 1.6f : 1.2f))];
		float low = 0, middle = 0, turn = 0;
		for ( var i = 0; i < samples.Length; i++ )
		{
			var t = i / (float)rate;
			var noise = (float)random.NextDouble() * 2 - 1;
			// Each of these lets less of the higher sounds through
			middle += (noise - middle) * 0.32f;
			low += (noise - low) * 0.05f;
			turn += MathF.Tau * (big ? 48 : 70) * (1 + 1.6f * MathF.Exp( -t * 40 )) / rate;
			var crack = noise * MathF.Exp( -t * (big ? 75 : 110) );
			var body = middle * MathF.Exp( -t * (big ? 17 : 26) ) * 1.5f;
			var thump = MathF.Sin( turn ) * MathF.Exp( -t * (big ? 14 : 22) ) * 0.8f;
			var hills = low * (MathF.Exp( -t * 3.4f ) - MathF.Exp( -t * 16 )) * 1.5f;
			// Too loud for what was listening, as they always are
			samples[i] = (short)(MathF.Tanh( (crack + body + thump + hills) * (big ? 1.7f : 1.4f) ) * 30000 * Math.Min( 1, (samples.Length - i) / (rate * 0.1f) ));
		}
		return samples;
	}
}
