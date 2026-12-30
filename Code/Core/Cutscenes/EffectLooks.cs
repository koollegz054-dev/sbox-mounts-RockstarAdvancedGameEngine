using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Cutscenes;

/// <summary>One kind of particle in an effect. Sizes are in metres, times in seconds.</summary>
/// <param name="Picture">The game's own picture, and how many are on its sheet from side to side.</param>
/// <param name="Cells">Which of those to use. More than one are mixed.</param>
/// <param name="Count">How many at once, or each second for one that keeps going.</param>
/// <param name="Spread">How far from straight on they go, from 0 for not at all to 1 for every way.</param>
/// <param name="Falls">How much gravity pulls on them. Less than nothing rises.</param>
/// <param name="Drag">How quickly the air stops them.</param>
internal sealed record EffectLayer( string Picture, int Across, int[] Cells, float Count, (float Least, float Most) Life, (float Start, float End) Size, (float Least, float Most) Speed,
	float Spread, float Falls, float Drag, RVec3 Colour, float Opacity )
{
	/// <summary>Lights itself up, for flashes and sparks.</summary>
	public bool Glows { get; init; }
	/// <summary>Drawn out along the way it's flying, for drops.</summary>
	public bool Streaks { get; init; }
}

/// <summary>What an effect is made of.</summary>
/// <param name="Lasts">Seconds it keeps going for, or zero if it's over at once.</param>
internal sealed record EffectLook( float Lasts, params EffectLayer[] Layers )
{
	/// <summary>Metres its flash of light reaches, or zero.</summary>
	public float Flash { get; init; }
	/// <summary>Whether it leaves blood on whoever it's at.</summary>
	public bool Wounds { get; init; }
}

/// <summary>
/// RDR1's effects, by what they're called. How each particle moves isn't read from the game, but the pictures are its own
/// and so are the times and places.
/// </summary>
internal static class EffectLooks
{
	const float Forever = float.PositiveInfinity;
	/// <summary>What the flash of a gun from this century or the one before is called.</summary>
	public const string Modern = "muzzle_modern_";
	static readonly RVec3 Blood = new( 0.27f, 0.01f, 0.01f ), Orange = new( 1, 0.62f, 0.28f ), Earth = new( 0.56f, 0.46f, 0.34f ), Grey = new( 0.72f, 0.7f, 0.67f ), Water = new( 0.8f, 0.86f, 0.9f ), Snow = new( 0.86f, 0.9f, 0.96f );

	static EffectLayer Mist( float amount ) => new( "blood_mist_01", 1, [0], 6 * amount, (0.35f, 0.8f), (0.16f, 0.62f * amount), (0.3f, 1.3f), 0.35f, 0.15f, 3, Blood, 0.8f );
	static EffectLayer Splash( float amount ) => new( "gore", 2, [0, 1, 2, 3], 4 * amount, (0.22f, 0.42f), (0.1f, 0.34f), (0.9f, 2.4f), 0.35f, 0.35f, 1.5f, new( 0.8f, 0.6f, 0.6f ), 0.95f );
	static EffectLayer Drops( float amount, float least = 1.2f, float most = 4.5f ) => new( "multi_sheet_glows", 2, [0], 24 * amount, (0.5f, 1), (0.014f, 0.01f), (least, most), 0.42f, 1, 0.3f, new( 0.2f, 0.006f, 0.006f ), 1 ) { Streaks = true };
	static EffectLayer Smoke( float count, float size, float opacity, RVec3 colour ) => new( "dust_01", 1, [0], count, (0.7f, 1.8f), (size * 0.15f, size), (0.3f, 1.6f), 0.25f, -0.03f, 3, colour, opacity );
	static EffectLayer Dust( float count, float size ) => new( "dirt_dust", 2, [0, 1, 2, 3], count, (0.8f, 1.9f), (size * 0.25f, size), (0.15f, 0.8f), 0.9f, -0.005f, 2, Earth, 0.6f );
	static EffectLayer Sparks( float count ) => new( "multi_sheet_glows", 2, [0], count, (0.15f, 0.5f), (0.012f, 0.006f), (2, 7), 0.6f, 1, 0.5f, Orange, 1 ) { Glows = true, Streaks = true };
	static EffectLayer Flame( float count, float size, float speed = 0.8f ) => new( "fire_chunk", 3, [0, 1, 2, 3, 4, 5, 6, 7, 8], count, (0.25f, 0.55f), (size, size * 0.35f), (speed * 0.5f, speed), 0.25f, -0.15f, 0.5f, Orange, 0.8f ) { Glows = true };
	/// <summary>The burning gas in front of a gun. A few flying out one behind the other make up its cone.</summary>
	static EffectLayer Blast( float count, float size ) => new( "orange_face", 1, [0], count, (0.04f, 0.075f), (size, size * 1.7f), (1, 9), 0.06f, 0, 6, new( 1, 0.94f, 0.84f ), 1 ) { Glows = true };
	static EffectLayer Plumes( float count, float size, float opacity ) => new( "smoke_new_plumes", 2, [0, 1, 2, 3], count, (0.8f, 2.4f), (size * 0.14f, size), (0.3f, 3.4f), 0.14f, -0.02f, 3.5f, Grey, opacity );
	static EffectLayer Flare( float size ) => new( "glow_flare", 1, [0], 1, (0.05f, 0.07f), (size, size * 1.2f), (0, 0.1f), 0, 0, 0, new( 1, 0.85f, 0.6f ), 1 ) { Glows = true };

	/// <summary>The most telling words first, as "blood_push_dust" is blood and "muzzle_dynamite" a gun.</summary>
	static readonly (string[] Words, Func<string, EffectLook> Look)[] Known =
	[
		(["blood", "gore"], Bleeding),
		(["snow"], name => name.Contains( "whisp" ) ? new( Forever, Smoke( 5, 1.5f, 0.13f, Snow ) with { Life = (1.4f, 3), Speed = (0.4f, 1.6f), Falls = 0.004f } )
			: new( 1.6f, Dust( 16, 1.3f ) with { Colour = Snow, Falls = 0.25f, Life = (0.9f, 2.2f), Opacity = 0.5f } )),
		// What's loaded with black powder goes off in a cloud of its own. Anything newer only flickers.
		([Modern], name =>
		{
			var big = name.Contains( "pistol" ) ? 1 : 1.35f;
			return new( 0, Blast( 3, 0.07f * big ) with { Life = (0.025f, 0.045f), Speed = (1, 6) }, Flame( 2 * big, 0.05f * big, 5 ) with { Life = (0.025f, 0.05f), Spread = 0.1f }, Flare( 0.2f * big ) with { Life = (0.025f, 0.04f) },
				Plumes( 1.4f * big, 0.26f * big, 0.1f ) with { Life = (0.35f, 0.8f), Speed = (0.4f, 1.8f) }, Sparks( 1.5f * big ) with { Spread = 0.2f } ) { Flash = 3 * big };
		}),
		(["muzzle", "gunshot"], name =>
		{
			var big = new[] { "shotgun", "rifle", "cannon", "gatling", "blunderbuss" }.Any( name.Contains ) ? 1.6f : 1;
			return new( 0, Blast( 5 * big, 0.2f * big ), Flame( 4 * big, 0.13f * big, 7 ) with { Life = (0.04f, 0.08f), Spread = 0.12f }, Flare( 0.6f * big ), Plumes( 9 * big, 0.75f * big, 0.42f ), Sparks( 6 * big ) with { Spread = 0.2f } ) { Flash = 5 * big };
		}),
		(["exp_", "explo", "dynamite", "bomb"], _ => new( 0, Flare( 5 ), Flame( 26, 1.6f, 8 ) with { Spread = 1, Life = (0.2f, 0.6f) }, Smoke( 26, 3.6f, 0.6f, new( 0.24f, 0.22f, 0.2f ) ) with { Spread = 1, Speed = (1, 7), Life = (1.5f, 4) }, Sparks( 40 ) with { Spread = 1, Speed = (4, 15) }, Dust( 14, 3 ) with { Speed = (1, 5) } ) { Flash = 18 }),
		(["spark", "ricochet", "impact", "bullet", "imp_"], _ => new( 0, Sparks( 10 ), Dust( 5, 0.35f ) )),
		(["fire", "flame", "torch", "candle", "burn", "blaze"], name => new( Forever, name.Contains( "candle" ) ? Flame( 10, 0.03f, 0.1f ) : Flame( 26, 0.3f ), Smoke( name.Contains( "candle" ) ? 0 : 5, 0.7f, 0.2f, new( 0.3f, 0.28f, 0.26f ) ) )),
		(["smoke", "cig", "steam", "breath", "fume", "smoulder", "pipe"], name => new( Forever, name.Contains( "cig" ) || name.Contains( "breath" ) || name.Contains( "pipe" ) ? Smoke( 5, 0.13f, 0.07f, Grey ) with { Speed = (0.05f, 0.22f) } : Smoke( 9, 0.9f, 0.3f, Grey ) )),
		(["dust", "dirt", "ped_fall", "foot", "hoof", "land", "sand", "debris"], _ => new( 0, Dust( 9, 0.85f ) )),
		(["water", "splash", "drip", "river", "spit"], _ => new( 0, Drops( 0.8f ) with { Colour = Water, Opacity = 0.6f }, Smoke( 4, 0.4f, 0.2f, Water ) )),
	];

	static EffectLook Bleeding( string name )
	{
		if ( name.Contains( "drip" ) ) return new( Forever, Drops( 0.25f, 0, 0.1f ) );
		if ( name.Contains( "arterial" ) || name.Contains( "throat" ) || name.Contains( "spew" ) ) return new( 5, Drops( 3 ), Splash( 2 ), Mist( 1 ) ) { Wounds = true };
		if ( name.Contains( "water" ) ) return new( 0, Mist( 1.4f ) with { Falls = 0, Drag = 5 } );
		var amount = name.Contains( "headshot" ) || name.Contains( "shotgun" ) || name.Contains( "explode" ) || name.Contains( "maul" ) ? 1.6f : name.Contains( "punch" ) ? 0.4f : 1;
		// Out of the back of someone goes more and faster than out of the front
		if ( name.Contains( "exit" ) ) return new( 0, Mist( amount * 1.2f ), Splash( amount * 1.3f ), Drops( amount * 1.4f, 2, 7 ) ) { Wounds = true };
		return new( 0, Mist( amount ), Splash( amount ), Drops( amount ) ) { Wounds = amount > 0.5f };
	}

	/// <summary>Whether that's a gun going off.</summary>
	public static bool IsShot( string name ) => name.Contains( "muzzle" ) || name.Contains( "gunshot" );

	/// <summary>Null for one there's nothing to show for.</summary>
	public static EffectLook For( string name ) => Known.FirstOrDefault( x => x.Words.Any( name.Contains ) ).Look?.Invoke( name );

	/// <summary>
	/// Where somebody who's dead in this scene was shot, for the way they look from the start. The game has a second model
	/// for that in other clothes, and everyone here keeps their usual ones on. They face down the Z axis.
	/// </summary>
	public static readonly RVec3[] Shot = [new( 0.09f, 1.36f, -0.14f ), new( -0.11f, 1.29f, -0.14f ), new( 0.01f, 1.19f, -0.15f ), new( 0.13f, 1.12f, -0.12f ), new( -0.08f, 1.07f, -0.13f )];

	public static bool IsDead( string actor ) => actor.Contains( "john_dead" );
}
