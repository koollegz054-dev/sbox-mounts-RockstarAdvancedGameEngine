using System;
using System.Collections.Generic;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>
/// GTA V's shapes. They have the same kinds as the others' and a few more, and most of the map is triangles with some rods,
/// balls and boxes among them.
/// </summary>
internal sealed partial class RageBounds
{
	const int Whole7 = 8, Group7 = 10, Disc7 = 12, Rod7 = 13;
	/// <summary>What the parts of a group say they're for: whatever moves, what's in things that can be broken, and stairs, which are ramps for people.</summary>
	const uint ForMoving = 1u << 2 | 1u << 13 | 1u << 30;

	/// <summary>
	/// What things are made of in Red Dead Redemption 2, for <see cref="SolidKinds"/>. Its files have a number for that which isn't
	/// a place in its list, and nothing says how the two go together. So these are by where on the map each number is used and how
	/// steep that is: what's only in the snow at Colter is snow, and what's upright and in towns is a wall.
	/// </summary>
	public static readonly string[] Made8 = ["dirt", "grass", "sand", "snow", "rock", "wood", "mud", "gravel", "stone", "brick"];
	static byte MadeOf( uint number ) => (byte)((number & 0xFFFF) switch
	{
		0x71DD or 0x7830 or 0x72D7 or 0x468A => 1, 0x41C4 or 0x3FF8 or 0x7BD8 => 2, 0x092D or 0x177F => 3, 0x744B or 0x6D08 or 0x5D32 => 4,
		0x317B or 0x7E5E or 0x6A95 or 0x215A or 0x5AF3 or 0x701A => 5, 0x0AF4 or 0x2306 or 0x7AFD => 6, 0x1577 or 0x2A31 or 0x1731 or 0x04BF => 7,
		0x5C5A or 0x1B02 or 0x2612 or 0x7C15 or 0x2BA9 => 8, 0x0C2D or 0x7817 or 0x7712 => 9, _ => 0
	});
	/// <summary>Red Dead Redemption 2 has one more kind, a capsule that's thinner at one end, and so the numbers after it are others.</summary>
	static int KindOf8( int kind ) => kind switch { 2 => Capsule, 5 => Whole7, 6 => Group7, 8 => Disc7, 9 => Rod7, > 4 => -1, _ => kind };

	bool Red => r.IsRed;

	/// <summary>A piece of the map (.ybn), already where it belongs unless it's a building's inside.</summary>
	public static RageSolid ReadPiece7( RageResource resource )
	{
		var result = new RageSolid();
		new RageBounds( resource, RageGame.GtaV, result ).Read7( resource.Root, Place.None, 0 );
		return result;
	}

	/// <summary>What a prop has of its own: a drawable (.ydr) says so at its end, and something breakable (.yft) with the rest of what it does when hit.</summary>
	public static RageSolid ReadProp7( RageResource resource, string extension )
	{
		var shape = 0u;
		if ( resource.IsRed )
		{
			if ( extension == ".ydr" ) shape = resource.U32( resource.Root + 0xB8, "prop collision" );
			else if ( resource.U32( resource.Root + 0x90, "fragment physics" ) is var acts and not 0 && resource.U32( acts + 0x10, "fragment physics" ) is var all and not 0 ) shape = resource.U32( all + 0xE0, "prop collision" );
			if ( shape != 0 && !RageResource.IsPointer( shape ) ) return null;
		}
		else if ( extension == ".ydr" ) shape = resource.U32( resource.Root + 0xC8, "prop collision" );
		else if ( resource.U32( resource.Root + 0xF0, "fragment physics" ) is var physics and not 0 && resource.U32( physics + 0x10, "fragment physics" ) is var whole and not 0 ) shape = resource.U32( whole + 0xE8, "fragment collision" );
		if ( shape == 0 ) return null;
		var result = new RageSolid();
		new RageBounds( resource, RageGame.GtaV, result ).Read7( shape, Place.None, 0 );
		return result.Count > 0 ? result : null;
	}

	void Read7( uint b, Place place, int depth )
	{
		if ( b == 0 || depth > MaxDepth || solid.Count > MaxTriangles ) return;
		RVec3 high = r.Vec3( b + 0x20, "collision" ), low = r.Vec3( b + 0x30, "collision" ), middle = r.Vec3( b + 0x50, "collision" );
		var made = Red ? MadeOf( r.U32( b + 0x4C, "collision material" ) ) : r.U8( b + 0x4C, "collision material" );
		var radius = r.F32( b + 0x14, "collision" );
		int kind = r.U8( b + 0x10, "collision kind" );
		switch ( Red ? KindOf8( kind ) : kind )
		{
			case Group7:
			{
				uint parts = r.U32( b + 0x70, "collision parts" ), places = r.U32( b + 0x78, "collision parts" ), uses = r.U32( b + (Red ? 0x88u : 0x90u), "collision parts" ), each = Red ? 16u : 8u;
				int count = r.U16( b + (Red ? 0x9Au : 0xA0u), "collision parts" );
				if ( count > MaxParts ) throw new RageFormatException( $"collision has {count} parts" );
				for ( uint i = 0; i < count; i++ )
				{
					// Some are only for bullets, which have the same thing again in more detail, or say where bushes are
					if ( uses != 0 && r.U32( uses + i * each, "collision part" ) is var use and not 0 && (use & ForMoving) == 0 ) continue;
					Read7( r.U32( parts + i * 8, "collision part" ), places == 0 ? place : Matrix( places + i * 64 ).Inside( place ), depth + 1 );
				}
				break;
			}
			case Sphere: Round( middle, middle, radius, place, made ); break;
			case Capsule:
			{
				// Upright, as in the others, along the second axis
				var wide = MathF.Max( high.X - low.X, high.Z - low.Z ) / 2;
				var half = new RVec3( 0, MathF.Max( 0, (high.Y - low.Y) / 2 - wide ), 0 );
				Round( middle - half, middle + half, wide, place, made );
				break;
			}
			case Box: Box7( low, high, place, made ); break;
			case Disc7: Rod( new( (low.X + high.X) / 2, low.Y, low.Z ), low, high, 0, place, made ); break;
			case Rod7: Rod( default, low, high, 1, place, made ); break;
			case Geometry or Whole7: Faces7( b, place ); break;
		}
	}

	void Box7( RVec3 low, RVec3 high, Place place, byte material ) => Block( low, new( high.X, high.Y, low.Z ), new( high.X, low.Y, high.Z ), new( low.X, high.Y, high.Z ), place, material );

	/// <summary>Something round with flat ends, from the box around it. It's as good as that with eight sides.</summary>
	/// <param name="axis">Which of the three it goes along.</param>
	void Rod( RVec3 _, RVec3 low, RVec3 high, int axis, Place place, byte material )
	{
		var middle = (low + high) * 0.5f;
		var half = (high - low) * 0.5f;
		var (along, across, up) = axis == 0 ? (new RVec3( half.X, 0, 0 ), new RVec3( 0, half.Y, 0 ), new RVec3( 0, 0, half.Z )) : (new RVec3( 0, half.Y, 0 ), new RVec3( half.X, 0, 0 ), new RVec3( 0, 0, half.Z ));
		Drum( middle - along, middle + along, across, up, place, material );
	}

	void Drum( RVec3 from, RVec3 to, RVec3 across, RVec3 up, Place place, byte material )
	{
		const int sides = 8;
		var first = solid.Corners.Count;
		for ( var end = 0; end < 2; end++ )
			for ( var i = 0; i < sides; i++ )
			{
				var (sin, cos) = MathF.SinCos( (i + 0.5f) * MathF.Tau / sides );
				solid.Corners.Add( place.Point( (end == 0 ? from : to) + across * cos + up * sin ) );
			}
		for ( var i = 0; i < sides; i++ )
		{
			var next = (i + 1) % sides;
			solid.Add( first + i, first + next, first + sides + next, material );
			solid.Add( first + i, first + sides + next, first + sides + i, material );
			if ( i is 0 or sides - 1 ) continue;
			solid.Add( first, first + next, first + i, material );
			solid.Add( first + sides, first + sides + i, first + sides + next, material );
		}
	}

	void Faces7( uint b, Place place )
	{
		uint faces = r.U32( b + 0x88, "collision faces" ), corners = r.U32( b + 0xB0, "collision corners" ), list = r.U32( b + 0xF0, "collision materials" ), perFace = r.U32( b + 0x118, "collision materials" );
		RVec3 step = r.Vec3( b + 0x90, "collision scale" ), middle = r.Vec3( b + 0xA0, "collision middle" );
		int cornerCount = r.I32( b + 0xD0, "collision corners" ), count = r.I32( b + 0xD4, "collision faces" ), kinds = r.U8( b + 0x120, "collision materials" );
		if ( cornerCount is < 0 or > MaxCorners || count is < 0 or > MaxTriangles ) throw new RageFormatException( $"collision has {cornerCount} corners and {count} faces" );
		if ( faces == 0 || corners == 0 || count == 0 ) return;

		var materials = new byte[list == 0 ? 0 : kinds];
		for ( uint i = 0; i < materials.Length; i++ ) materials[i] = Red ? MadeOf( r.U32( list + i * 8, "collision material" ) ) : r.U8( list + i * 8, "collision material" );
		var first = solid.Corners.Count;
		var data = r.Slice( corners, cornerCount * 6, "collision corners" );
		var local = new RVec3[cornerCount];
		for ( var i = 0; i < cornerCount; i++ )
		{
			var one = data.Slice( i * 6, 6 );
			local[i] = new RVec3( BitConverter.ToInt16( one ) * step.X, BitConverter.ToInt16( one[2..] ) * step.Y, BitConverter.ToInt16( one[4..] ) * step.Z ) + middle;
			solid.Corners.Add( place.Point( local[i] ) );
		}
		var all = r.Slice( faces, checked( count * 16 ), "collision faces" );
		for ( var i = 0; i < count; i++ )
		{
			var face = all.Slice( i * 16, 16 );
			int number = perFace == 0 ? 0 : r.U8( perFace + (uint)i, "collision face" );
			var made = number < materials.Length ? materials[number] : (byte)0;
			int Index( ReadOnlySpan<byte> f, int at ) => (BitConverter.ToUInt16( f[at..] ) & 0x7FFF) is var n && n < cornerCount ? n : throw new RageFormatException( $"collision corner {n} is past {cornerCount}" );
			// Which kind it is is at the other end of the first number there, and the first corner of the round ones where that was
			var start = Red ? 0 : 2;
			switch ( face[Red ? 3 : 0] & 7 )
			{
				case 0: solid.Add( first + Index( face, 4 ), first + Index( face, 6 ), first + Index( face, 8 ), made ); break;
				case 1: Round( local[Index( face, start )], local[Index( face, start )], BitConverter.ToSingle( face[4..] ), place, made ); break;
				case 2: Round( local[Index( face, start )], local[Index( face, 8 )], BitConverter.ToSingle( face[4..] ), place, made ); break;
				case 3: Block( local[Index( face, 4 )], local[Index( face, 6 )], local[Index( face, 8 )], local[Index( face, 10 )], place, made ); break;
				case 4:
				{
					RVec3 from = local[Index( face, start )], to = local[Index( face, 8 )], along = Unit( to - from );
					var wide = BitConverter.ToSingle( face[4..] );
					if ( !(wide > 0) || !float.IsFinite( wide ) ) break;
					var across = Unit( Cross( along, MathF.Abs( along.Z ) < 0.9f ? new RVec3( 0, 0, 1 ) : new RVec3( 1, 0, 0 ) ) );
					Drum( from, to, across * wide, Cross( along, across ) * wide, place, made );
					break;
				}
			}
		}
	}
}
