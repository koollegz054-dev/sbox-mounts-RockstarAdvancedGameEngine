using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>What can be bumped into: corners, the triangles between them, and what each triangle is made of.</summary>
internal sealed class RageSolid
{
	public List<RVec3> Corners { get; } = [];
	/// <summary>Three corners for each triangle.</summary>
	public List<int> Triangles { get; } = [];
	/// <summary>The game's number for each triangle's material.</summary>
	public List<byte> Materials { get; } = [];

	public int Count => Materials.Count;
	public void Clear() { Corners.Clear(); Triangles.Clear(); Materials.Clear(); }

	public void Add( int a, int b, int c, byte material )
	{
		if ( a == b || b == c || a == c ) return;
		Triangles.Add( a ); Triangles.Add( b ); Triangles.Add( c );
		Materials.Add( material );
	}

	public static RageSolid Join( List<RageSolid> parts )
	{
		if ( parts.Count == 1 ) return parts[0];
		var result = new RageSolid();
		foreach ( var part in parts )
		{
			var start = result.Corners.Count;
			result.Corners.AddRange( part.Corners );
			foreach ( var corner in part.Triangles ) result.Triangles.Add( start + corner );
			result.Materials.AddRange( part.Materials );
		}
		return result;
	}
}

/// <summary>
/// Reads the shapes both games keep for collision. They're the same but for sixteen bytes more at the start of RDR1's,
/// and how its triangles are packed.
/// </summary>
internal sealed partial class RageBounds
{
	const int Sphere = 0, Capsule = 1, Box = 3, Geometry = 4, Curved = 5, Tree = 10, Group = 12;
	const int MaxDepth = 4, MaxParts = 4096, MaxCorners = 65536, MaxTriangles = 200_000;

	readonly RageResource r;
	readonly bool rdr;
	readonly uint start;
	readonly RageSolid solid;

	RageBounds( RageResource resource, RageGame game, RageSolid into )
	{
		r = resource;
		rdr = game == RageGame.Rdr1;
		start = rdr ? 0x10u : 0;
		solid = into;
	}

	/// <summary>Where a shape is, before anything moves it.</summary>
	readonly record struct Place( RVec3 X, RVec3 Y, RVec3 Z, RVec3 Origin )
	{
		public static readonly Place None = new( new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), RVec3.Zero );
		public RVec3 Point( RVec3 p ) => Turn( p ) + Origin;
		public RVec3 Turn( RVec3 p ) => X * p.X + Y * p.Y + Z * p.Z;
		public Place Inside( Place outer ) => new( outer.Turn( X ), outer.Turn( Y ), outer.Turn( Z ), outer.Point( Origin ) );
	}

	/// <summary>A block of GTA IV's city (.wbn), already where it belongs.</summary>
	public static RageSolid ReadBlock( RageResource resource )
	{
		var result = new RageSolid();
		new RageBounds( resource, RageGame.GtaIv, result ).Read( resource.U32( resource.Root + 8, "city collision" ), Place.None, 0 );
		return result;
	}

	/// <summary>The space a block of GTA IV's city takes up.</summary>
	public static (RVec3 Min, RVec3 Max) BlockSize( RageResource resource )
	{
		var p = resource.U32( resource.Root + 8, "city collision" );
		return (resource.Vec3( p + 0x20, "city collision" ), resource.Vec3( p + 0x10, "city collision" ));
	}

	/// <summary>The hashes of the models a collision dictionary (.wbd) has shapes for, and where each one is in it.</summary>
	public static Dictionary<uint, uint> Names( RageResource resource )
	{
		var hashes = resource.Array32( resource.Root + 16, "collision names" );
		var shapes = resource.Array32( resource.Root + 24, "collision shapes" );
		var result = new Dictionary<uint, uint>();
		for ( var i = 0; i < Math.Min( hashes.Length, shapes.Length ); i++ ) if ( shapes[i] != 0 ) result[hashes[i]] = shapes[i];
		return result;
	}

	/// <summary>One shape out of a dictionary.</summary>
	public static RageSolid Read( RageResource resource, uint shape, RageGame game )
	{
		var result = new RageSolid();
		new RageBounds( resource, game, result ).Read( shape, Place.None, 0 );
		return result;
	}

	/// <summary>
	/// What a building of RDR1 (.wbd) needs to be walked in. Its shapes are already where they belong, but each is there more
	/// than once: a detailed one for bullets, and a simple one for people whose stairs are ramps. Some boxes round the whole
	/// building are for other things altogether, and made of nothing in particular.
	/// </summary>
	public static List<RageSolid> ReadBuilding( RageResource resource )
	{
		var kept = Names( resource ).Values.Select( x => Read( resource, x, RageGame.Rdr1 ) ).Where( x => x.Count > 0 && x.Materials.Exists( m => m != 0 ) )
			.OrderByDescending( x => x.Count ).Select( x => (Solid: x, Blocks: Blocks( x )) ).ToList();
		// How many shapes there are in each block of space. The most detailed go first, if what's left is in all the same ones.
		var used = new Dictionary<(int X, int Y, int Z), int>();
		foreach ( var (_, blocks) in kept ) foreach ( var block in blocks ) used[block] = used.GetValueOrDefault( block ) + 1;
		for ( var i = 0; i < kept.Count; )
		{
			var blocks = kept[i].Blocks;
			var alone = 0;
			foreach ( var b in blocks )
			{
				if ( used[b] > 1 ) continue;
				// Simpler ones can be off by a bit
				var near = false;
				for ( var n = 0; n < 6 && !near; n++ )
				{
					var next = n switch { 0 => (b.X + 1, b.Y, b.Z), 1 => (b.X - 1, b.Y, b.Z), 2 => (b.X, b.Y + 1, b.Z), 3 => (b.X, b.Y - 1, b.Z), 4 => (b.X, b.Y, b.Z + 1), _ => (b.X, b.Y, b.Z - 1) };
					near = used.GetValueOrDefault( next ) > (blocks.Contains( next ) ? 1 : 0);
				}
				if ( !near ) alone++;
			}
			if ( kept.Count == 1 || alone > blocks.Count * 0.04f ) { i++; continue; }
			foreach ( var b in blocks ) used[b]--;
			kept.RemoveAt( i );
		}
		return [.. kept.Select( x => x.Solid )];
	}

	/// <summary>The blocks of space, 0.7 metres along each side, that a shape's surface is in.</summary>
	static HashSet<(int X, int Y, int Z)> Blocks( RageSolid solid )
	{
		const float size = 0.7f;
		var result = new HashSet<(int, int, int)>();
		for ( var i = 0; i < solid.Count; i++ )
		{
			RVec3 a = solid.Corners[solid.Triangles[i * 3]], ab = solid.Corners[solid.Triangles[i * 3 + 1]] - a, ac = solid.Corners[solid.Triangles[i * 3 + 2]] - a;
			var steps = Math.Clamp( (int)MathF.Ceiling( MathF.Sqrt( MathF.Max( ab.LengthSquared, MathF.Max( ac.LengthSquared, (ab - ac).LengthSquared ) ) ) / (size * 0.7f) ), 1, 100 );
			for ( var u = 0; u <= steps; u++ )
				for ( var v = 0; u + v <= steps; v++ )
				{
					var p = (a + ab * ((float)u / steps) + ac * ((float)v / steps)) * (1 / size);
					result.Add( ((int)MathF.Floor( p.X ), (int)MathF.Floor( p.Y ), (int)MathF.Floor( p.Z )) );
				}
		}
		return result;
	}

	/// <summary>What a prop (.wft) has of its own, or null if it can't be bumped into.</summary>
	public static RageSolid ReadFragment( RageResource resource, RageGame game )
	{
		var shape = resource.U32( resource.Root + 0xEC, "prop collision" );
		if ( shape == 0 ) return null;
		var result = Read( resource, shape, game );
		return result.Count > 0 ? result : null;
	}

	/// <summary>A square of RDR1's ground (.wtb), with the rocks and tree trunks that stand on it.</summary>
	public static RageSolid ReadGround( RageResource resource )
	{
		var result = new RageSolid();
		var reader = new RageBounds( resource, RageGame.Rdr1, result );
		var shapes = resource.U32( resource.Root + 8, "ground collision" );
		if ( shapes == 0 ) return result;
		foreach ( var entry in resource.Array32( shapes + 24, "ground collision" ) )
		{
			if ( entry == 0 ) continue;
			uint shape = resource.U32( entry, "ground shape" ), places = resource.U32( entry + 8, "ground places" );
			if ( shape == 0 ) continue;
			if ( places == 0 ) { reader.Read( shape, Place.None, 0 ); continue; }
			foreach ( var place in resource.Array32( places + 24, "ground places" ) )
				if ( place != 0 && resource.U32( place, "ground place" ) is var at and not 0 ) reader.Read( shape, reader.Matrix( at + 16 ), 0 );
		}
		return result;
	}

	Place Matrix( uint p ) => new( r.Vec3( p, "collision place" ), r.Vec3( p + 16, "collision place" ), r.Vec3( p + 32, "collision place" ), r.Vec3( p + 48, "collision place" ) );

	void Read( uint p, Place place, int depth )
	{
		if ( p == 0 || depth > MaxDepth || solid.Count > MaxTriangles ) return;
		var b = p + start;
		switch ( r.U8( b + 4, "collision kind" ) )
		{
			case Group:
			{
				uint parts = r.U32( b + 0x80, "collision parts" ), places = r.U32( b + 0x84, "collision parts" );
				int count = r.U16( b + (rdr ? 0x9Au : 0x90u), "collision parts" );
				if ( count > MaxParts ) throw new RageFormatException( $"collision has {count} parts" );
				for ( uint i = 0; i < count; i++ )
					Read( r.U32( parts + i * 4, "collision part" ), places == 0 ? place : Matrix( places + i * 64 ).Inside( place ), depth + 1 );
				break;
			}
			case Sphere:
				Round( r.Vec3( b + 0x50 ), r.Vec3( b + 0x50 ), r.F32( b + 0x80, "sphere" ), place, Whole( b + 0x90 ) );
				break;
			case Capsule:
			{
				RVec3 middle = r.Vec3( b + 0x50 ), half = new( 0, r.F32( b + 0x90, "capsule" ) / 2, 0 );
				Round( middle - half, middle + half, r.F32( b + 0x80, "capsule" ), place, Whole( b + 0xD0 ) );
				break;
			}
			case Box or Geometry or Curved or Tree:
				Faces( b, place );
				break;
		}

		byte Whole( uint at ) => (byte)r.U32( at, "collision material" );
	}

	void Faces( uint b, Place place )
	{
		var kind = r.U8( b + 4 );
		uint polygons = r.U32( b + 0x8C, "collision faces" ), corners = r.U32( b + 0xB0, "collision corners" );
		RVec3 step = r.Vec3( b + 0x90, "collision scale" ), middle = r.Vec3( b + 0xA0, "collision middle" );
		int cornerCount = r.I32( b + 0xC8, "collision corners" ), count = r.I32( b + 0xCC, "collision faces" );
		if ( cornerCount is < 0 or > MaxCorners || count is < 0 or > MaxTriangles ) throw new RageFormatException( $"collision has {cornerCount} corners and {count} faces" );
		if ( polygons == 0 || corners == 0 ) return;

		var first = solid.Corners.Count;
		var data = r.Slice( corners, cornerCount * 6, "collision corners" );
		var local = new RVec3[cornerCount];
		for ( var i = 0; i < cornerCount; i++ )
		{
			float Part( ReadOnlySpan<byte> d, int axis ) => BitConverter.ToInt16( d.Slice( i * 6 + axis * 2, 2 ) );
			local[i] = new RVec3( Part( data, 0 ) * step.X, Part( data, 1 ) * step.Y, Part( data, 2 ) * step.Z ) + middle;
			solid.Corners.Add( place.Point( local[i] ) );
		}

		var materials = Materials( b, kind );
		var perFace = rdr && kind != Box ? r.U32( b + 0xD8, "collision materials" ) : 0;
		for ( uint i = 0; i < count; i++ )
		{
			var face = polygons + i * (rdr ? 16u : 32u);
			if ( !rdr )
			{
				var material = Of( r.U8( face + 12, "collision face" ) );
				int Corner( uint n ) => r.U16( face + 16 + n * 2, "collision face" );
				int a = Corner( 0 ), c = Corner( 1 ), d = Corner( 2 ), e = Corner( 3 );
				Triangle( a, c, d, material );
				if ( e != 0 ) Triangle( a, d, e, material );
				continue;
			}

			var made = Of( perFace == 0 ? 0 : r.U8( perFace + i, "collision face" ) );
			int type = r.U8( face, "collision face" ) & 7;
			// Anything that isn't a triangle says so in a byte that would make a triangle's size absurd
			if ( type > 4 && r.U8( face + 1 ) == 0xCD && kind != Box )
			{
				RVec3 At( uint offset ) => r.U16( face + offset, "collision face" ) is var n && n < cornerCount ? local[n] : throw new RageFormatException( $"collision corner {n} is past {cornerCount}" );
				if ( type == 5 ) Round( At( 2 ), At( 2 ), r.F32( face + 4 ), place, made );
				else if ( type == 6 ) Round( At( 2 ), At( 8 ), r.F32( face + 4 ), place, made );
				else Block( At( 4 ), At( 6 ), At( 8 ), At( 10 ), place, made );
				continue;
			}
			Triangle( r.U16( face + 4 ), r.U16( face + 6 ), r.U16( face + 8 ), made );
		}

		byte Of( int index ) => index < materials.Length ? materials[index] : (byte)0;
		void Triangle( int a, int c, int d, byte material )
		{
			if ( a >= cornerCount || c >= cornerCount || d >= cornerCount ) throw new RageFormatException( $"collision corner {Math.Max( a, Math.Max( c, d ) )} is past {cornerCount}" );
			solid.Add( first + a, first + c, first + d, material );
		}
	}

	/// <summary>The numbers of the materials a shape's faces choose from.</summary>
	byte[] Materials( uint b, int kind )
	{
		if ( kind == Box ) return [];
		var list = r.U32( b + 0xD0, "collision materials" );
		int count = r.U8( b + (rdr ? 0xDCu : 0xD8u), "collision materials" );
		return list == 0 || count == 0 ? [] : [.. r.Items32( list, count, "collision materials" ).Select( x => (byte)x )];
	}

	/// <summary>A box, from four of its corners that aren't next to each other.</summary>
	void Block( RVec3 a, RVec3 b, RVec3 c, RVec3 d, Place place, byte material )
	{
		var up = (c + d - a - b) * 0.5f;
		RVec3 along = c - a - up, across = d - a - up;
		var first = solid.Corners.Count;
		for ( var i = 0; i < 8; i++ )
			solid.Corners.Add( place.Point( a + ((i & 1) != 0 ? along : RVec3.Zero) + ((i & 2) != 0 ? across : RVec3.Zero) + ((i & 4) != 0 ? up : RVec3.Zero) ) );
		foreach ( var (w, x, y, z) in new[] { (0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3) } )
		{
			solid.Add( first + w, first + x, first + y, material );
			solid.Add( first + w, first + y, first + z, material );
		}
	}

	/// <summary>A ball, or a rod with round ends, with few enough sides to be cheap.</summary>
	void Round( RVec3 from, RVec3 to, float radius, Place place, byte material )
	{
		if ( !(radius > 0) || !float.IsFinite( radius ) ) return;
		// There are a great many thin ones, in fences and lamps
		var (sides, rings) = radius < 0.35f ? (6, 2) : (8, 4);
		var along = to - from;
		var length = MathF.Sqrt( along.LengthSquared );
		var axis = length > 0.0001f ? along * (1 / length) : new RVec3( 0, 1, 0 );
		var other = MathF.Abs( axis.Y ) < 0.9f ? new RVec3( 0, 1, 0 ) : new RVec3( 1, 0, 0 );
		var u = Unit( Cross( axis, other ) );
		var v = Cross( axis, u );

		var first = solid.Corners.Count;
		for ( var ring = 0; ring < rings; ring++ )
		{
			// One or two rings round each end
			var (rise, wide) = MathF.SinCos( rings == 2 ? ring - 0.5f : ring switch { 0 => -0.9f, 1 => -0.2f, 2 => 0.2f, _ => 0.9f } );
			var middle = (ring < rings / 2 ? from : to) + axis * (rise * radius);
			for ( var side = 0; side < sides; side++ )
			{
				var (sin, cos) = MathF.SinCos( side * MathF.Tau / sides );
				solid.Corners.Add( place.Point( middle + (u * cos + v * sin) * (wide * radius) ) );
			}
		}
		solid.Corners.Add( place.Point( from - axis * radius ) );
		solid.Corners.Add( place.Point( to + axis * radius ) );
		int bottom = first + sides * rings, top = bottom + 1;
		for ( var side = 0; side < sides; side++ )
		{
			var next = (side + 1) % sides;
			solid.Add( bottom, first + next, first + side, material );
			solid.Add( top, first + sides * (rings - 1) + side, first + sides * (rings - 1) + next, material );
			for ( var ring = 0; ring + 1 < rings; ring++ )
			{
				int a = first + ring * sides + side, b = first + ring * sides + next;
				solid.Add( a, b, b + sides, material );
				solid.Add( a, b + sides, a + sides, material );
			}
		}
	}

	static RVec3 Cross( RVec3 a, RVec3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );
	static RVec3 Unit( RVec3 a ) => a * (1 / MathF.Max( MathF.Sqrt( a.LengthSquared ), 1e-6f ));
}
