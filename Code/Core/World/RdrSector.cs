using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>Something standing in a sector: a prop with a file of its own, or a piece of the sector's models.</summary>
/// <param name="Min">The box it's in, or nothing for a prop, which doesn't say.</param>
internal readonly record struct RdrPiece( string Name, RVec3 Position, RQuat Rotation, bool IsProp, RVec3 Min = default, RVec3 Max = default );

/// <summary>A lamp placed on RDR1's map. Ones with a scene only come on for that cutscene.</summary>
internal readonly record struct RdrLight( RVec3 Position, RVec3 Direction, RVec3 Colour, float Range, float Intensity, bool IsSpot, float Cone, uint Scene );

/// <summary>
/// One of RDR1's map sectors (.wsi). A place such as a town is a sector holding more sectors, one for each building.
/// Their walls are in a model file named after the sector, already where they belong in the world.
/// </summary>
internal sealed class RdrSector
{
	const int MaxDepth = 8;

	public string Name = "";
	public RVec3 Min, Max;
	public List<RdrPiece> Pieces = [];
	public List<RdrLight> Lights = [];
	public List<RdrSector> Children = [];
	/// <summary>Sectors kept in archives of their own. Only the index of the whole map has these.</summary>
	public List<(string Name, RVec3 Min, RVec3 Max)> Places = [];

	public IEnumerable<RdrSector> All() => Children.SelectMany( x => x.All() ).Prepend( this );

	/// <summary>
	/// Every sector in this place, with one version of each building. Beecher's Hope has the family's house and the boarded up
	/// one that takes its place later, numbered one after the other and standing in the same spot. The first is kept, and
	/// what's inside the others goes with them.
	/// </summary>
	public IEnumerable<RdrSector> Current()
	{
		var all = All().ToList();
		var later = new List<string>();
		foreach ( var group in all.Where( x => x.Pieces.Count > 0 ).Select( x => (Sector: x, Name: Numbered( x.Name )) ).Where( x => x.Name.Number >= 0 ).GroupBy( x => x.Name.Stem ) )
		{
			var kept = new List<RdrSector>();
			foreach ( var (sector, _) in group.OrderBy( x => x.Name.Number ) )
				if ( kept.Any( x => Shared( x.Min, x.Max, sector.Min, sector.Max ) > 0.65f ) ) later.Add( sector.Name.TrimEnd( 'x' ) ); else kept.Add( sector );
		}
		return all.Where( x => !later.Any( x.Name.StartsWith ) );
	}

	/// <summary>"beh_house02x" as "beh_house" and 2. The number is negative if it doesn't end in one.</summary>
	static (string Stem, int Number) Numbered( string name )
	{
		var end = name.EndsWith( 'x' ) ? name.Length - 1 : name.Length;
		var start = end;
		while ( start > 0 && char.IsAsciiDigit( name[start - 1] ) ) start--;
		return (name[..start], end - start is > 0 and < 5 ? int.Parse( name.AsSpan( start, end - start ) ) : -1);
	}

	/// <summary>How much of the space two boxes take up is in both, from 0 to 1.</summary>
	static float Shared( RVec3 minA, RVec3 maxA, RVec3 minB, RVec3 maxB )
	{
		static float Size( float min, float max ) => Math.Max( 0, max - min );
		static float Volume( RVec3 min, RVec3 max ) => Size( min.X, max.X ) * Size( min.Y, max.Y ) * Size( min.Z, max.Z );
		var both = Volume( new( Math.Max( minA.X, minB.X ), Math.Max( minA.Y, minB.Y ), Math.Max( minA.Z, minB.Z ) ), new( Math.Min( maxA.X, maxB.X ), Math.Min( maxA.Y, maxB.Y ), Math.Min( maxA.Z, maxB.Z ) ) );
		var either = Volume( minA, maxA ) + Volume( minB, maxB ) - both;
		return either > 0 ? both / either : 0;
	}

	/// <summary>How far a point is from the sector's box, or zero inside it.</summary>
	public float DistanceTo( RVec3 point ) => Distance( Min, Max, point );
	public static float Distance( RVec3 min, RVec3 max, RVec3 point ) => MathF.Sqrt( new RVec3( Outside( min.X, max.X, point.X ), Outside( min.Y, max.Y, point.Y ), Outside( min.Z, max.Z, point.Z ) ).LengthSquared );
	static float Outside( float min, float max, float v ) => Math.Max( 0, Math.Max( min - v, v - max ) );

	public static RdrSector Read( RageResource r ) => Read( r, r.Root, 0 );

	static RdrSector Read( RageResource r, uint p, int depth )
	{
		var result = new RdrSector { Name = Clean( r.String( r.U32( p + 0x08, "sector name" ) ) ), Min = r.Vec3( p + 0xB0, "sector bounds" ), Max = r.Vec3( p + 0xC0, "sector bounds" ) };

		foreach ( var prop in Items( r, p + 0xD4, 48, "props" ) )
		{
			float Half( uint at ) => (float)BitConverter.UInt16BitsToHalf( r.U16( at, "prop rotation" ) );
			result.Pieces.Add( new( Clean( r.String( r.U32( prop, "prop name" ) ) ), r.Vec3( prop + 0x10, "prop position" ), Turns( Half( prop + 8 ), Half( prop + 10 ), Half( prop + 12 ) ), true ) );
		}
		// A building with several rooms is listed once for each, but it's one model of all of them
		var models = new HashSet<RdrPiece>();
		foreach ( var piece in Items( r, p + 0xFC, 224, "sector models" ) )
			if ( new RdrPiece( Clean( r.String( r.U32( piece + 0xB8, "sector model name" ) ) ), r.Vec3( piece + 0x70, "sector model position" ),
				Matrix( r.Vec3( piece + 0x40 ), r.Vec3( piece + 0x50 ), r.Vec3( piece + 0x60 ) ), false, r.Vec3( piece + 0x80 ), r.Vec3( piece + 0x90 ) ) is var found && models.Add( found ) ) result.Pieces.Add( found );
		if ( r.U32( p + 0xD0, "sector lights" ) is var lights and not 0 )
			foreach ( var light in Items( r, lights + 0x24, 160, "lights" ) ) result.Lights.Add( Light( r, light ) );

		foreach ( var place in Items( r, p + 0xE8, 112, "places" ) )
			result.Places.Add( (Clean( r.String( place + 0x24 ) ), r.Vec3( place ), r.Vec3( place + 0x10 )) );

		if ( depth >= MaxDepth ) return result;
		foreach ( var child in r.Array32( p + 0xF4, "sectors" ) ) if ( child != 0 && child != p ) result.Children.Add( Read( r, child, depth + 1 ) );
		// A place lists every sector in it here, whatever their depth, and the first is the place itself
		if ( r.U32( p + 0xF0, "sector group" ) is var group and not 0 )
			foreach ( var child in r.Array32( group, "sector group" ) )
				if ( child != 0 && child != p ) result.Children.Add( Read( r, child, MaxDepth ) );
		return result;
	}

	static RdrLight Light( RageResource r, uint p )
	{
		RVec3 Half( uint at ) => new( (float)BitConverter.UInt16BitsToHalf( r.U16( at, "light" ) ), (float)BitConverter.UInt16BitsToHalf( r.U16( at + 2, "light" ) ), (float)BitConverter.UInt16BitsToHalf( r.U16( at + 4, "light" ) ) );
		return new( r.Vec3( p, "light" ), Half( p + 0x20 ), Half( p + 0x28 ), r.F32( p + 0x64, "light" ), r.F32( p + 0x68, "light" ), r.U32( p + 0x5C, "light" ) == 1, Half( p + 0x58 ).Y, r.U32( p + 0x7C, "light" ) );
	}

	static IEnumerable<uint> Items( RageResource r, uint header, int size, string what )
	{
		var pointer = r.U32( header, what );
		int count = r.U16( header + 4, what );
		return pointer == 0 ? [] : Enumerable.Range( 0, count ).Select( x => pointer + (uint)(x * size) );
	}

	/// <summary>Names can carry the folder they were made in.</summary>
	static string Clean( string name ) => name is null ? "" : name[(name.LastIndexOfAny( ['/', '\\'] ) + 1)..].ToLowerInvariant();

	/// <summary>Turns about X, then Y, then Z, in radians.</summary>
	public static RQuat Turns( float x, float y, float z ) => (Axis( z, 2 ) * Axis( y, 1 ) * Axis( x, 0 )).Normalized();

	static RQuat Axis( float angle, int axis )
	{
		var (sin, cos) = MathF.SinCos( float.IsFinite( angle ) ? angle / 2 : 0 );
		return new( axis == 0 ? sin : 0, axis == 1 ? sin : 0, axis == 2 ? sin : 0, cos );
	}

	/// <summary>The rotation whose axes are these three directions.</summary>
	public static RQuat Matrix( RVec3 x, RVec3 y, RVec3 z )
	{
		var trace = x.X + y.Y + z.Z;
		if ( trace > 0 ) { var s = MathF.Sqrt( trace + 1 ) * 2; return new RQuat( (y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4 ).Normalized(); }
		if ( x.X > y.Y && x.X > z.Z ) { var s = MathF.Sqrt( 1 + x.X - y.Y - z.Z ) * 2; return new RQuat( s / 4, (y.X + x.Y) / s, (z.X + x.Z) / s, (y.Z - z.Y) / s ).Normalized(); }
		if ( y.Y > z.Z ) { var s = MathF.Sqrt( 1 + y.Y - x.X - z.Z ) * 2; return new RQuat( (y.X + x.Y) / s, s / 4, (z.Y + y.Z) / s, (z.X - x.Z) / s ).Normalized(); }
		{ var s = MathF.Sqrt( 1 + z.Z - x.X - y.Y ) * 2; return new RQuat( (z.X + x.Z) / s, (z.Y + y.Z) / s, s / 4, (x.Y - y.X) / s ).Normalized(); }
	}
}
