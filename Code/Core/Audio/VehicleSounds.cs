using System;

namespace RageMounts.Core.Audio;

/// <summary>
/// The noises of driving and riding, made up from scratch. Neither game's own can be told apart by name, and an engine only
/// needs a short loop whose pitch goes up and down with its revs.
/// </summary>
internal static class VehicleSounds
{
	public const int Rate = 22050;

	/// <summary>An engine ticking over, once round a loop without a seam. Played faster it revs.</summary>
	/// <param name="beats">How many times it fires in a second.</param>
	/// <param name="rough">From 0, a smooth car, to 1, a big single or a truck.</param>
	public static short[] Engine( int beats, float rough )
	{
		var random = new Random( beats );
		var samples = new float[Rate];
		var strength = new float[beats];
		for ( var i = 0; i < beats; i++ ) strength[i] = 1 + ((float)random.NextDouble() - 0.5f) * rough;
		for ( var k = 1; k <= 26; k++ )
		{
			// The exhaust rings at a couple of pitches of its own
			var pitch = k * beats;
			var loud = 1 / MathF.Pow( k, 0.85f ) * (1 + 1.6f * Bump( pitch, 95, 40 ) + 1.1f * Bump( pitch, 260, 90 ) + 0.5f * Bump( pitch, 540, 140 ));
			var start = (float)random.NextDouble() * MathF.Tau;
			for ( var i = 0; i < Rate; i++ ) samples[i] += MathF.Sin( MathF.Tau * pitch * i / Rate + start ) * loud;
		}
		var noise = 0f;
		for ( var i = 0; i < Rate; i++ )
		{
			var beat = (float)i / Rate * beats;
			var into = beat % 1;
			noise += ((float)random.NextDouble() * 2 - 1 - noise) * 0.22f;
			samples[i] = MathF.Tanh( samples[i] * 0.42f * strength[(int)beat % beats] ) * 0.8f + noise * MathF.Exp( -into * 5 ) * (0.25f + rough * 0.4f);
		}
		return Finish( samples, 0.55f );
	}

	/// <summary>Tyres sliding.</summary>
	public static short[] Skid()
	{
		var random = new Random( 7 );
		var samples = new float[Rate];
		foreach ( var (pitch, wide, loud) in new[] { (870f, 60f, 1f), (1240f, 90f, 0.7f), (1730f, 160f, 0.35f) } )
			for ( var k = 0; k < 40; k++ )
			{
				var at = MathF.Round( pitch + ((float)random.NextDouble() + (float)random.NextDouble() - 1) * wide * 2 );
				var start = (float)random.NextDouble() * MathF.Tau;
				for ( var i = 0; i < Rate; i++ ) samples[i] += MathF.Sin( MathF.Tau * at * i / Rate + start ) * loud;
			}
		return Finish( samples, 0.4f );
	}

	/// <summary>Wooden wheels with iron rims going over dirt and stones.</summary>
	public static short[] Rumble()
	{
		var random = new Random( 11 );
		var samples = new float[Rate * 2];
		float low = 0, mid = 0;
		for ( var i = 0; i < samples.Length; i++ )
		{
			var white = (float)random.NextDouble() * 2 - 1;
			low += (white - low) * 0.02f;
			mid += (white - mid) * 0.12f;
			samples[i] = low * 5 + mid * 0.5f;
		}
		for ( var stone = 0; stone < 22; stone++ ) Knock( samples, random.Next( samples.Length ), 130 + (float)random.NextDouble() * 220, 0.02f + (float)random.NextDouble() * 0.03f, 0.25f + (float)random.NextDouble() * 0.5f );
		return Finish( samples, 0.5f );
	}

	/// <summary>A car horn, held.</summary>
	public static short[] Horn()
	{
		var samples = new float[Rate];
		foreach ( var note in new[] { 415, 523 } )
			for ( var k = 1; k <= 9; k++ )
				for ( var i = 0; i < Rate; i++ ) samples[i] += MathF.Sin( MathF.Tau * note * k * i / Rate ) / MathF.Pow( k, k % 2 == 0 ? 1.4f : 0.7f );
		return Finish( samples, 0.5f );
	}

	/// <summary>One hoof coming down.</summary>
	/// <param name="seed">Which of the four. They don't sound quite alike.</param>
	public static short[] Hoof( int seed )
	{
		var random = new Random( seed );
		var samples = new float[Rate / 5];
		Knock( samples, 0, 118 + seed * 9, 0.03f, 1 );
		Knock( samples, 60, 640 + seed * 70, 0.009f, 0.55f );
		var dirt = 0f;
		for ( var i = 0; i < samples.Length; i++ )
		{
			dirt += ((float)random.NextDouble() * 2 - 1 - dirt) * 0.35f;
			samples[i] += dirt * MathF.Exp( -i / (Rate * 0.022f) ) * 0.6f;
		}
		return Finish( samples, 0.7f );
	}

	/// <summary>Bodywork hitting something.</summary>
	public static short[] Crash( int seed )
	{
		var random = new Random( 40 + seed );
		var samples = new float[Rate * 3 / 4];
		Knock( samples, 0, 62, 0.09f, 1.6f );
		for ( var i = 0; i < 9; i++ ) Knock( samples, random.Next( Rate / 9 ), 210 + (float)random.NextDouble() * 1900, 0.03f + (float)random.NextDouble() * 0.1f, 0.35f );
		var metal = 0f;
		for ( var i = 0; i < samples.Length; i++ )
		{
			metal += ((float)random.NextDouble() * 2 - 1 - metal) * 0.5f;
			samples[i] += metal * (MathF.Exp( -i / (Rate * 0.05f) ) + 0.25f * MathF.Exp( -i / (Rate * 0.18f) ));
		}
		return Finish( samples, 0.9f );
	}

	static float Bump( float at, float middle, float wide ) => MathF.Exp( -(at - middle) * (at - middle) / (2 * wide * wide) );

	/// <summary>Something being struck, ringing at a pitch for a while. Goes round to the start if it's cut off.</summary>
	static void Knock( float[] samples, int from, float pitch, float lasts, float loud )
	{
		for ( var i = 0; i < Rate * lasts * 6 && i < samples.Length; i++ ) samples[(from + i) % samples.Length] += MathF.Sin( MathF.Tau * pitch * i / Rate ) * MathF.Exp( -i / (Rate * lasts) ) * loud;
	}

	static short[] Finish( float[] samples, float loudest )
	{
		var most = 0.0001f;
		foreach ( var x in samples ) most = Math.Max( most, MathF.Abs( x ) );
		var result = new short[samples.Length];
		for ( var i = 0; i < result.Length; i++ ) result[i] = (short)(samples[i] / most * loudest * short.MaxValue);
		return result;
	}
}
