using System;
using System.Collections.Generic;
using System.IO;

namespace RageMounts.Core.World;

/// <summary>
/// RDR1's rivers and lakes. Their surface is in with what's solid on each square of ground, for bullets to splash on, and
/// that's the only place that says where all of it is.
/// </summary>
internal sealed class RdrWater
{
	/// <summary>Metres along each side of a square of ground.</summary>
	public const int Square = 64;
	/// <summary>How much lower to draw it, so it stays out of sight wherever the ground's own model has water on it too.</summary>
	const float Lower = 0.04f;
	/// <summary>Metres a river can drop within a square and still be swum in, rather than fall.</summary>
	const float Steepest = 4;

	public RageSolid Surface { get; private init; } = new();
	/// <summary>A flat piece to swim in for each square that has some.</summary>
	public List<WorldWater> Pools { get; } = [];

	readonly Dictionary<RVec3, int> numbers = [];
	readonly HashSet<(int, int, int)> known = [];

	/// <summary>Adds the water on a square of ground.</summary>
	/// <param name="kind">The number of the material water is.</param>
	public void Add( RageSolid ground, int kind, int x, int z )
	{
		RVec3 min = new( float.MaxValue, float.MaxValue, float.MaxValue ), max = min * -1;
		float sum = 0, area = 0;
		for ( var i = 0; i < ground.Count; i++ )
		{
			if ( ground.Materials[i] != kind ) continue;
			RVec3 a = ground.Corners[ground.Triangles[i * 3]], b = ground.Corners[ground.Triangles[i * 3 + 1]], c = ground.Corners[ground.Triangles[i * 3 + 2]];
			foreach ( var p in new[] { a, b, c } )
			{
				min = new( MathF.Min( min.X, p.X ), MathF.Min( min.Y, p.Y ), MathF.Min( min.Z, p.Z ) );
				max = new( MathF.Max( max.X, p.X ), MathF.Max( max.Y, p.Y ), MathF.Max( max.Z, p.Z ) );
			}
			var size = MathF.Abs( (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X) );
			(sum, area) = (sum + (a.Y + b.Y + c.Y) / 3 * size, area + size);
			// Out on a lake a triangle covers several squares, and each of them has it
			var corners = (Number( a ), Number( b ), Number( c ));
			if ( known.Add( corners ) ) Surface.Add( corners.Item1, corners.Item2, corners.Item3, 0 );
		}
		if ( area <= 0 ) return;
		var y = sum / area;
		float left = MathF.Max( min.X, x ), right = MathF.Min( max.X, x + Square ), near = MathF.Max( min.Z, z ), far = MathF.Min( max.Z, z + Square );
		if ( max.Y - min.Y < Steepest && right > left && far > near ) Pools.Add( new( new( left, y, near ), new( right, y, near ), new( right, y, far ), new( left, y, far ) ) );
	}

	int Number( RVec3 corner )
	{
		corner -= new RVec3( 0, Lower, 0 );
		if ( numbers.TryGetValue( corner, out var number ) ) return number;
		Surface.Corners.Add( corner );
		return numbers[corner] = Surface.Corners.Count - 1;
	}

	/// <summary>Packs it up to be saved.</summary>
	public byte[] Save()
	{
		using var made = new MemoryStream();
		using ( var writer = new BinaryWriter( made ) )
		{
			void Write( RVec3 p ) { writer.Write( p.X ); writer.Write( p.Y ); writer.Write( p.Z ); }
			writer.Write( Surface.Corners.Count );
			writer.Write( Surface.Triangles.Count );
			writer.Write( Pools.Count );
			Surface.Corners.ForEach( Write );
			Surface.Triangles.ForEach( writer.Write );
			foreach ( var (a, _, c, _) in Pools ) { Write( a ); Write( c ); }
		}
		return made.ToArray();
	}

	/// <summary>Unpacks what <see cref="Save"/> made, or null if that isn't what it is.</summary>
	public static RdrWater Load( byte[] data )
	{
		if ( data is not { Length: >= 12 } ) return null;
		var at = 0;
		int I() => BitConverter.ToInt32( data, (at += 4) - 4 );
		RVec3 V() { at += 12; return new( BitConverter.ToSingle( data, at - 12 ), BitConverter.ToSingle( data, at - 8 ), BitConverter.ToSingle( data, at - 4 ) ); }
		int corners = I(), indices = I(), pools = I();
		if ( corners < 0 || indices < 0 || pools < 0 || indices % 3 != 0 || 12 + corners * 12L + indices * 4L + pools * 24L != data.Length ) return null;
		var result = new RdrWater();
		for ( var i = 0; i < corners; i++ ) result.Surface.Corners.Add( V() );
		for ( var i = 0; i < indices; i += 3 )
		{
			int a = I(), b = I(), c = I();
			if ( (uint)a >= corners || (uint)b >= corners || (uint)c >= corners ) return null;
			result.Surface.Add( a, b, c, 0 );
		}
		for ( var i = 0; i < pools; i++ ) if ( (V(), V()) is var (min, max) ) result.Pools.Add( new( min, new( max.X, min.Y, min.Z ), max, new( min.X, min.Y, max.Z ) ) );
		return result;
	}
}
