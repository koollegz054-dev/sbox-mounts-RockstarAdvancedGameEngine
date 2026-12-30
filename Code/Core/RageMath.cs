using System;

namespace RageMounts.Core;

/// <summary>Engine-independent vector, so the format readers can be tested outside s&amp;box.</summary>
internal readonly record struct RVec3( float X, float Y, float Z )
{
	public static readonly RVec3 Zero = new( 0, 0, 0 );
	public float LengthSquared => X * X + Y * Y + Z * Z;
	public bool IsFinite => float.IsFinite( X ) && float.IsFinite( Y ) && float.IsFinite( Z );
	public static RVec3 operator +( RVec3 a, RVec3 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
	public static RVec3 operator -( RVec3 a, RVec3 b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z );
	public static RVec3 operator *( RVec3 a, float s ) => new( a.X * s, a.Y * s, a.Z * s );
}

internal readonly record struct RVec4( float X, float Y, float Z, float W )
{
	public RVec3 Xyz => new( X, Y, Z );
	public static RVec4 operator +( RVec4 a, RVec4 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W );
	public static RVec4 operator *( RVec4 a, float b ) => new( a.X * b, a.Y * b, a.Z * b, a.W * b );
}

internal readonly record struct RQuat( float X, float Y, float Z, float W )
{
	public static readonly RQuat Identity = new( 0, 0, 0, 1 );

	public RQuat Normalized()
	{
		var length = MathF.Sqrt( X * X + Y * Y + Z * Z + W * W );
		return length > 1e-6f && float.IsFinite( length ) ? new( X / length, Y / length, Z / length, W / length ) : Identity;
	}

	/// <summary>The opposite turn. Only for normalised rotations.</summary>
	public RQuat Inverse() => new( -X, -Y, -Z, W );

	/// <summary>The part of a turn that's a roll about X, which is the direction a limb's bones point.</summary>
	public RQuat RollAboutX() => new RQuat( X, 0, 0, W ).Normalized();

	/// <summary>Shortest-arc normalised blend. Animation keys are close together, so this matches slerp to well under a degree.</summary>
	public static RQuat Blend( RQuat a, RQuat b, float t )
	{
		var sign = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W < 0 ? -1f : 1f;
		var u = 1f - t;
		return new RQuat( a.X * u + b.X * t * sign, a.Y * u + b.Y * t * sign, a.Z * u + b.Z * t * sign, a.W * u + b.W * t * sign ).Normalized();
	}

	public static RQuat operator *( RQuat a, RQuat b ) => new(
		a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
		a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
		a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
		a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z );

	public RVec3 Rotate( RVec3 v )
	{
		var tx = 2f * (Y * v.Z - Z * v.Y);
		var ty = 2f * (Z * v.X - X * v.Z);
		var tz = 2f * (X * v.Y - Y * v.X);
		return new( v.X + W * tx + Y * tz - Z * ty, v.Y + W * ty + Z * tx - X * tz, v.Z + W * tz + X * ty - Y * tx );
	}
}

/// <summary>
/// Converts a game's axes and metres to s&amp;box's X-forward, Y-left, Z-up inches. Both conversions are pure
/// rotations, so handedness and triangle winding are kept.
/// </summary>
internal sealed class RageAxes
{
	public const float InchesPerMetre = 39.3700787f;

	readonly Func<RVec3, RVec3> rotate, back;
	RageAxes( Func<RVec3, RVec3> rotate, Func<RVec3, RVec3> back ) => (this.rotate, this.back) = (rotate, back);

	/// <summary>GTA IV: X right, Y forward, Z up.</summary>
	public static readonly RageAxes ZUp = new( v => new( v.Y, -v.X, v.Z ), v => new( -v.Y, v.X, v.Z ) );

	/// <summary>RDR1: X right, Y up, -Z forward.</summary>
	public static readonly RageAxes YUp = new( v => new( -v.Z, -v.X, v.Y ), v => new( -v.Y, v.Z, -v.X ) );

	public RVec3 Direction( RVec3 v ) => rotate( v );
	public RVec3 Position( RVec3 v ) => rotate( v ) * InchesPerMetre;
	/// <summary>The way back, from s&amp;box to the game.</summary>
	public RVec3 FromDirection( RVec3 v ) => back( v );
	public RVec3 FromPosition( RVec3 v ) => back( v ) * (1 / InchesPerMetre);
	public RQuat Rotation( RQuat q )
	{
		var axis = rotate( new( q.X, q.Y, q.Z ) );
		return new( axis.X, axis.Y, axis.Z, q.W );
	}
}

/// <summary>RAGE's case-insensitive one-at-a-time name hash.</summary>
internal static class RageHash
{
	public static uint Of( string text )
	{
		uint hash = 0;
		foreach ( var c in text )
		{
			var b = c == '\\' ? '/' : char.ToLowerInvariant( c );
			hash += (byte)b;
			hash += hash << 10;
			hash ^= hash >> 6;
		}
		hash += hash << 3;
		hash ^= hash >> 11;
		hash += hash << 15;
		return hash;
	}
}
