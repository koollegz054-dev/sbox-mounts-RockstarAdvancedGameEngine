using System;

namespace RageMounts.Core.Graphics;

/// <summary>What a light that isn't steady does.</summary>
internal enum LightBeat { Steady, Flickers, Quick, Medium, Slow, Warns, Traffic }

/// <summary>
/// A light that's part of one of GTA IV's models: the bulb of a lamp, the tubes of a ceiling, or what a vending machine
/// throws on the pavement in front of it. Everything is from the model's own origin, in metres.
/// </summary>
internal sealed record RageLight
{
	public const int Size = 108;
	const int Day = 1 << 5, Night = 1 << 6;

	public RVec3 Position { get; init; }
	public RVec3 Direction { get; init; }
	/// <summary>Red, green and blue from 0 to 1, and how many times brighter than that.</summary>
	public RVec3 Colour { get; init; }
	public float Strength { get; init; }
	/// <summary>Metres it reaches, and from how far off it can still be seen to do anything.</summary>
	public float Reach { get; init; }
	public float Sight { get; init; }
	/// <summary>For one that shines one way, degrees from the middle to where it gets weaker and to where it ends. Zero if it shines all round.</summary>
	public float Inner { get; init; }
	public float Outer { get; init; }
	public bool ByDay { get; init; }
	public bool ByNight { get; init; }
	public LightBeat Beat { get; init; }
	/// <summary>The id of the bone it hangs from, which it's placed from, or zero.</summary>
	public ushort Bone { get; init; }
	/// <summary>Metres across of the glow around it, and how bright that is.</summary>
	public float Glow { get; init; }
	public float GlowStrength { get; init; }

	/// <summary>Reads one, or null if there's nothing to see of it.</summary>
	/// <param name="at">Where it is in the file, after its type.</param>
	public static RageLight Read( Io.RageResource r, uint at )
	{
		var data = r.Slice( at, Size, "light" );
		float F( ReadOnlySpan<byte> d, int offset ) => BitConverter.ToSingle( d[offset..] );
		var flags = BitConverter.ToUInt32( data[76..] );
		var light = new RageLight
		{
			Position = new( F( data, 4 ), F( data, 8 ), F( data, 12 ) ),
			Direction = new( F( data, 16 ), F( data, 20 ), F( data, 24 ) ),
			Colour = new( data[40] / 255f, data[41] / 255f, data[42] / 255f ),
			Sight = F( data, 44 ),
			Reach = F( data, 56 ),
			Strength = F( data, 60 ),
			Glow = F( data, 64 ),
			Inner = data[91] == 2 ? Math.Clamp( F( data, 68 ), 0, 88 ) : 0,
			Outer = data[91] == 2 ? Math.Clamp( F( data, 72 ), 1, 89 ) : 0,
			ByDay = (flags & Day) != 0,
			ByNight = (flags & Night) != 0,
			Beat = data[88] switch { 1 or 2 => LightBeat.Flickers, 3 => LightBeat.Quick, 4 => LightBeat.Medium, 5 => LightBeat.Slow, 6 => LightBeat.Warns, 7 => LightBeat.Traffic, _ => LightBeat.Steady },
			Bone = BitConverter.ToUInt16( data[104..] ),
			GlowStrength = F( data, 92 )
		};
		var usable = light.Position.IsFinite && light.Direction.IsFinite && light.Reach is > 0 and < 500 && light.Strength is > 0 and < 1000 && float.IsFinite( light.Glow ) && float.IsFinite( light.GlowStrength );
		return usable && (light.ByDay || light.ByNight) && light.Colour.LengthSquared > 0 ? light : null;
	}

	/// <summary>Reads one of GTA V's, which say much the same in another order. Null if there's nothing to see of it.</summary>
	public static RageLight Read7( Io.RageResource r, uint at )
	{
		// From six in the morning to eight at night, and the rest
		const uint day = 0x0FFFC0, night = 0xF0003F;
		RVec3 colour = new( r.U8( at + 0x18 ) / 255f, r.U8( at + 0x19 ) / 255f, r.U8( at + 0x1A ) / 255f );
		var hours = r.U32( at + 0x28, "light" );
		var spot = r.U8( at + 0x26 ) == 2;
		var light = new RageLight
		{
			Position = r.Vec3( at + 8, "light" ),
			Colour = colour,
			Strength = r.F32( at + 0x1C, "light" ),
			Reach = r.F32( at + 0x2C, "light" ),
			Sight = r.U8( at + 0x64, "light" ),
			Bone = r.U16( at + 0x24, "light" ),
			Direction = r.Vec3( at + 0x74, "light" ),
			Inner = spot ? Math.Clamp( r.F32( at + 0x8C, "light" ), 0, 88 ) : 0,
			Outer = spot ? Math.Clamp( r.F32( at + 0x90, "light" ), 1, 89 ) : 0,
			Glow = r.F32( at + 0x5C, "light" ),
			GlowStrength = r.F32( at + 0x6C, "light" ),
			ByDay = (hours & day) != 0,
			ByNight = (hours & night) != 0,
			Beat = r.U8( at + 0x1B, "light" ) switch { 0 => LightBeat.Steady, 1 or 2 or 9 or 10 or 13 or 14 or 15 => LightBeat.Flickers, 3 or 4 => LightBeat.Slow, 5 => LightBeat.Medium, 6 or 7 or 8 => LightBeat.Quick, 11 or 12 => LightBeat.Warns, _ => LightBeat.Steady }
		};
		var usable = light.Position.IsFinite && light.Direction.IsFinite && light.Reach is > 0 and < 500 && light.Strength is > 0 and < 1000 && float.IsFinite( light.Glow ) && float.IsFinite( light.GlowStrength );
		return usable && (light.ByDay || light.ByNight) && light.Colour.LengthSquared > 0 ? light : null;
	}

	/// <summary>
	/// Reads one of Red Dead Redemption 2's, which are in its lists of models instead of the models. Null if there's nothing to
	/// see of it. Some are as bright as the real thing and others only a little, as its camera gets used to them. Here it doesn't.
	/// </summary>
	public static RageLight Read8( Io.RageResource r, uint at )
	{
		const uint day = 0x0FFFC0, night = 0xF0003F;
		var hours = r.U32( at + 36, "light" );
		var spot = r.U8( at + 34 ) == 2;
		var bright = r.F32( at + 24, "light" );
		var light = new RageLight
		{
			Position = r.Vec3( at + 8, "light" ),
			Colour = new( r.U8( at + 20 ) / 255f, r.U8( at + 21 ) / 255f, r.U8( at + 22 ) / 255f ),
			Strength = bright <= 4 ? bright : MathF.Min( 8, 4 + MathF.Log10( bright / 4 ) ),
			Reach = r.F32( at + 40, "light" ),
			Sight = r.U8( at + 116 ),
			Bone = r.U16( at + 32 ),
			Direction = r.Vec3( at + 172, "light" ),
			Inner = spot ? Math.Clamp( r.F32( at + 196, "light" ), 0, 88 ) : 0,
			Outer = spot ? Math.Clamp( r.F32( at + 200, "light" ), 1, 89 ) : 0,
			ByDay = (hours & day) != 0,
			ByNight = (hours & night) != 0,
			// Oil and candles, for the most part
			Beat = r.U8( at + 23 ) == 0 ? LightBeat.Steady : LightBeat.Flickers
		};
		// The least of them only light up the glass they're in
		return light.Position.IsFinite && light.Direction.IsFinite && light.Reach is > 0.6f and < 500 && light.Strength is > 0 and < 1000 && (light.ByDay || light.ByNight) && light.Colour.LengthSquared > 0 ? light : null;
	}
}
