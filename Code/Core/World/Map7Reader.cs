using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>Something placed on GTA V's map, or in one of its interiors.</summary>
/// <param name="Rotation">The way to turn it.</param>
/// <param name="Scale">How much larger than its model it is, across and up.</param>
/// <param name="Parent">Which placement stands in for it from far away, or -1.</param>
/// <param name="Reach">Metres it can be seen from.</param>
/// <param name="Level">Nought for the real thing, five for a real thing that nothing stands in for, and anything else for a stand-in.</param>
/// <param name="Sets">For an interior, which of its sets of furniture it has. Null for anything else.</param>
internal sealed record Placed7( uint Type, RVec3 Position, RQuat Rotation, RVec3 Scale, int Parent, float Reach, int Level, uint Flags, uint[] Sets )
{
	/// <summary>Things that are only there to be seen in mirrors, in water, or as shadows.</summary>
	internal const uint InParent = 1 << 3, OnlyShadow = 1 << 23, OnlyReflected = 1 << 25, OnlyInWater = 1 << 27, OnlyInMirrors = 1 << 29, Unseen = OnlyShadow | OnlyReflected | OnlyInWater | OnlyInMirrors;
	/// <summary>For a stand-in, how many things it stands in for, and metres within which they're there instead.</summary>
	public int Children { get; init; }
	public float ChildReach { get; init; }
	/// <summary>Which of the ways its model can be coloured, if there are several.</summary>
	public byte Tint { get; init; }
	/// <summary>Whether what stands in for it is in the piece of map that this one belongs to, and not in this one.</summary>
	public bool ParentElsewhere => (Flags & InParent) != 0;
	/// <summary>Whether it's ever drawn as itself.</summary>
	public bool IsSeen => (Flags & Unseen) == 0;
	public bool IsReal => Level is 0 or 5 && IsSeen;
}

/// <summary>What GTA V says about one of its models.</summary>
/// <param name="Textures">The name of its texture dictionary, and of the file it's in together with others, or nought.</param>
/// <param name="Kind">One for something that breaks (.yft), two for a model of its own (.ydr), three for one in a dictionary (.ydd). Interiors have none.</param>
/// <param name="Hours">A bit for each hour of the day it's there, or nought if it always is.</param>
internal sealed record Type7( uint Name, uint Textures, uint Dictionary, int Kind, RVec3 Min, RVec3 Max, RVec3 Center, float Radius, float Reach, uint Hours, uint Flags )
{
	/// <summary>Whether it has something to bump into along with it.</summary>
	public bool Solid { get; init; }
	/// <summary>The file with that, if it's in one of its own.</summary>
	public uint SolidFile { get; init; }
	/// <summary>For an interior, what's in it.</summary>
	public List<Placed7> Contents { get; init; }
	/// <summary>The lamps it has, or null. Red Dead Redemption 2 says so here and not in the model.</summary>
	public List<RageLight> Lamps { get; init; }
	/// <summary>Things that are only there some of the time, by name.</summary>
	public List<(uint Name, List<Placed7> Things)> Sets { get; init; }
	public bool IsInterior => Contents is not null;
}

/// <summary>One piece of the map.</summary>
/// <param name="Scripted">Whether it's only there once a mission says so.</param>
internal sealed record Map7( uint Name, uint Parent, bool Scripted, RVec3 Min, RVec3 Max, List<Placed7> Things );

/// <summary>The same thing in as little room as possible, for reading all of the map.</summary>
/// <param name="Node">Its model isn't known yet, and its reach is nothing if it goes by its model's.</param>
/// <param name="ChildReach">Metres within which those it stands in for are there instead.</param>
/// <param name="Tint">Which of the ways its model can be coloured, if there are several.</param>
internal readonly record struct Thing7( PackedNode Node, uint Type, int Parent, bool ParentElsewhere, bool Seen, sbyte Level, float ChildReach, byte Tint = 0 );

/// <summary>A patch of one kind of grass or flowers.</summary>
/// <param name="Reach">Metres it can be seen from.</param>
/// <param name="FadeFrom">Metres from which there's less and less of it, and over how many more.</param>
/// <param name="Sizes">The smallest and largest of them, and how much of that is up to chance.</param>
/// <param name="Leans">How much they lean with the ground.</param>
/// <param name="At">Where in the file they are, sixteen bytes each: a place in the box, which way the ground faces, a colour, a size and how dark it is.</param>
internal readonly record struct Grass7( uint Type, RVec3 Min, RVec3 Max, float Reach, float FadeFrom, float FadeOver, RVec3 Sizes, float Leans, uint At, int Count );

/// <summary>Many of one kind of tree, bush or stone. Each has a place and a size of its own.</summary>
/// <param name="Reach">Metres they can be seen from.</param>
/// <param name="At">Where in the file they are: three rows of four, the last of each being where it is.</param>
internal readonly record struct Grove8( uint Type, RVec3 Min, RVec3 Max, float Reach, uint Flags, uint At, int Count )
{
	public const int Each = 64;
}

/// <summary>One piece of the map, for that.</summary>
/// <param name="Rooms">The interiors that are placed in it, and which of their sets of furniture they have.</param>
/// <param name="Walls">Boxes inside its buildings that nothing behind them can be seen past.</param>
internal sealed record Piece7( uint Name, uint Parent, bool Scripted, Thing7[] Things, List<(uint Type, RVec3 At, RQuat Turn, uint[] Sets)> Rooms, List<WorldWall> Walls );

/// <summary>
/// GTA V's map (.ymap) and the lists of the models it's made of (.ytyp). Both are blocks of numbers that describe
/// themselves, but the game itself only ever takes them one way, so where everything is is always the same.
/// </summary>
internal sealed class Map7Reader
{
	const uint Magic = 0x50524430;
	const int SetSize = 48;
	int ThingSize => red ? 144 : 128;
	int InteriorSize => red ? 192 : 160;
	static readonly uint Interior = Hash( "CMloInstanceDef" ), Thing = Hash( "CEntityDef" ), Map = Hash( "CMapData" ), Types = Hash( "CMapTypes" ),
		BaseType = Hash( "CBaseArchetypeDef" ), TimedType = Hash( "CTimeArchetypeDef" ), InteriorType = Hash( "CMloArchetypeDef" ), Lamps = Hash( "CExtensionDefLightEffect" );

	readonly RageResource r;
	readonly (uint Kind, int Length, uint At)[] blocks;
	readonly int root;
	/// <summary>Whether it's Red Dead Redemption 2's. Those have a bit more to say about everything, and go on for longer.</summary>
	readonly bool red;

	/// <summary>Kinds are told apart by hashes that mind capitals.</summary>
	static uint Hash( string name ) => PsoFile.Hash( name );

	Map7Reader( RageResource resource )
	{
		r = resource;
		if ( r.U32( r.Root + 0x10, "map file" ) != Magic ) throw new RageFormatException( "not a map file" );
		red = r.IsRed;
		root = r.I32( r.Root + (red ? 0x20u : 0x1Cu) ) - 1;
		var at = r.U32( r.Root + (red ? 0x38u : 0x30u) );
		blocks = new (uint, int, uint)[r.U16( r.Root + 0x4C )];
		for ( uint i = 0; i < blocks.Length; i++ ) blocks[i] = (r.U32( at + i * 16, "map block" ), r.I32( at + i * 16 + 4 ), r.U32( at + i * 16 + 8 ));
		if ( root < 0 || root >= blocks.Length ) throw new RageFormatException( "map file has no beginning" );
	}

	/// <summary>Where something is, from the number of its block and how far into that.</summary>
	uint At( uint header, long size )
	{
		var (block, offset) = Pointer( header );
		if ( block < 0 || block >= blocks.Length || offset < 0 || offset + size > blocks[block].Length ) throw new RageFormatException( "map file points outside itself" );
		return blocks[block].At + (uint)offset;
	}

	(int Block, long Offset) Pointer( uint at )
	{
		var low = r.U32( at );
		return red ? ((int)(low & 0xFFFFF) - 1, low >> 20 | (long)r.U32( at + 4 ) << 12) : ((int)(low & 0xFFF) - 1, low >> 12);
	}

	/// <summary>A list, each a pointer to something somewhere else.</summary>
	IEnumerable<(uint Kind, uint At)> Pointers( uint header, Func<uint, int> size )
	{
		int count = r.U16( header + 8, "map list" );
		if ( count == 0 || r.U32( header ) == 0 ) yield break;
		var list = At( header, count * 8 );
		for ( uint i = 0; i < count; i++ )
		{
			var block = Pointer( list + i * 8 ).Block;
			if ( block < 0 || block >= blocks.Length ) continue;
			var kind = blocks[block].Kind;
			yield return (kind, At( list + i * 8, size( kind ) ));
		}
	}

	/// <summary>Lamps are among what else there is to say about a model.</summary>
	List<RageLight> LampsOf( uint type )
	{
		const int size = 352, most = 256;
		if ( !red ) return null;
		List<RageLight> result = null;
		foreach ( var (kind, p) in Pointers( type + 120, x => x == Lamps ? 64 : 0 ) )
		{
			if ( kind != Lamps || r.U16( p + 40 ) is var count && count is 0 or > most || r.U32( p + 32 ) == 0 ) continue;
			var at = At( p + 32, count * size );
			for ( uint i = 0; i < count; i++ ) if ( RageLight.Read8( r, at + i * size ) is { } light ) (result ??= []).Add( light );
		}
		return result;
	}

	uint TintAt => red ? 128u : 120u;
	/// <summary>Which of its sets of furniture an interior has.</summary>
	uint[] SetsOf( uint interior ) => Hashes( interior + (red ? 152u : 136u) );

	uint[] Hashes( uint header )
	{
		int count = r.U16( header + 8 );
		if ( count == 0 || r.U32( header ) == 0 ) return [];
		var at = At( header, count * 4 );
		return [.. Enumerable.Range( 0, count ).Select( i => r.U32( at + (uint)i * 4 ) )];
	}

	List<Placed7> Things( uint header )
	{
		var result = new List<Placed7>();
		foreach ( var (kind, p) in Pointers( header, x => x == Interior ? InteriorSize : ThingSize ) )
		{
			if ( kind != Thing && kind != Interior ) continue;
			var inside = kind == Interior;
			var turn = r.Vec4( p + 48 );
			var place = r.Vec3( p + 32 );
			float across = r.F32( p + 64 ), up = r.F32( p + 68 );
			if ( !place.IsFinite || !float.IsFinite( across + up ) ) continue;
			// As in every GTA of this kind, all but interiors are stored turned the other way
			var rotation = new RQuat( turn.X, turn.Y, turn.Z, turn.W ).Normalized();
			result.Add( new( r.U32( p + 8 ), place, inside ? rotation : rotation.Inverse(), new( across, across, up ), r.I32( p + 72 ), r.F32( p + 76 ), r.I32( p + 84 ), r.U32( p + 12 ), inside ? SetsOf( p ) : null ) { ChildReach = r.F32( p + 80 ), Children = r.I32( p + 88 ), Tint = inside ? (byte)0 : (byte)Math.Min( r.U32( p + TintAt ), 255 ) } );
		}
		return result;
	}

	public static Map7 ReadMap( RageResource resource )
	{
		var reader = new Map7Reader( resource );
		var (kind, length, p) = reader.blocks[reader.root];
		if ( kind != Map || length < 512 ) throw new RageFormatException( "not a piece of map" );
		return new( resource.U32( p + 8 ), resource.U32( p + 12 ), (resource.U32( p + 16 ) & 1) != 0, resource.Vec3( p + 64 ), resource.Vec3( p + 80 ), reader.Things( p + 96 ) );
	}

	/// <summary>All that the map as a whole needs of a piece of it.</summary>
	public static Piece7 ReadPiece( RageResource resource )
	{
		var reader = new Map7Reader( resource );
		var (kind, length, p) = reader.blocks[reader.root];
		if ( kind != Map || length < 512 ) throw new RageFormatException( "not a piece of map" );
		var r = resource;
		var things = new Thing7[r.U16( p + 96 + 8 )];
		var rooms = new List<(uint, RVec3, RQuat, uint[])>();
		var at = 0;
		// Others count on where each is on the list, so what can't be used stays on it
		foreach ( var (what, e) in reader.Pointers( p + 96, x => x == Interior ? reader.InteriorSize : reader.ThingSize ) )
		{
			var number = at++;
			var place = r.Vec3( e + 32 );
			var turn = r.Vec4( e + 48 );
			float across = r.F32( e + 64 ), up = r.F32( e + 68 );
			things[number] = new Thing7( default, 0, -1, false, false, -1, 0 );
			if ( what != Thing && what != Interior || !place.IsFinite || !float.IsFinite( across + up ) ) continue;
			var rotation = new RQuat( turn.X, turn.Y, turn.Z, turn.W ).Normalized();
			if ( what == Interior ) { rooms.Add( (r.U32( e + 8 ), place, rotation, reader.SetsOf( e )) ); continue; }
			var flags = r.U32( e + 12 );
			things[number] = new( PackedNode.Of( place, rotation.Inverse(), across, up, -1, r.F32( e + 76 ) ), r.U32( e + 8 ), r.I32( e + 72 ), (flags & Placed7.InParent) != 0, (flags & Placed7.Unseen) == 0, (sbyte)r.I32( e + 84 ), r.F32( e + 80 ), (byte)Math.Min( r.U32( e + 120 ), 255 ) );
		}
		var walls = new List<WorldWall>();
		int boxes = r.U16( p + 128 + 8 );
		if ( boxes > 0 && r.U32( p + 128 ) != 0 )
		{
			var list = reader.At( p + 128, boxes * 16 );
			for ( uint i = 0; i < boxes; i++ )
			{
				// In quarters of a metre, and turned from the other side
				float Quarter( uint x ) => (short)r.U16( list + i * 16 + x ) / 4f;
				float Turn( uint x ) => (short)r.U16( list + i * 16 + x ) / 32767f;
				var half = new RVec3( MathF.Abs( Quarter( 8 ) ) / 2, MathF.Abs( Quarter( 10 ) ) / 2, MathF.Abs( Quarter( 12 ) ) / 2 );
				if ( MathF.Max( half.X, half.Y ) >= 1.5f && half.Z >= 1 ) walls.Add( new( new( Quarter( 0 ), Quarter( 2 ), Quarter( 4 ) ), half, Turn( 6 ), Turn( 14 ) ) );
			}
		}
		return new( r.U32( p + 8 ), r.U32( p + 12 ), (r.U32( p + 16 ) & 1) != 0, things, rooms, walls );
	}

	/// <summary>Where the grass in a piece of map is. There can be a hundred thousand tufts in one.</summary>
	public static List<Grass7> ReadGrass( RageResource resource )
	{
		var reader = new Map7Reader( resource );
		var (kind, length, p) = reader.blocks[reader.root];
		if ( kind != Map || length < 512 ) throw new RageFormatException( "not a piece of map" );
		var r = resource;
		var result = new List<Grass7>();
		int count = r.U16( p + 176 + 32 + 8 );
		if ( count == 0 || r.U32( p + 176 + 32 ) == 0 ) return result;
		if ( reader.red )
		{
			var first = reader.At( p + 176 + 32, count * (long)PatchSize );
			for ( var i = 0; i < count; i++ )
			{
				var at = first + (uint)i * PatchSize;
				var (min, max) = (r.Vec3( at + 128 ), r.Vec3( at + 144 ));
				int tufts = r.U16( at + 344 + 8 );
				if ( tufts == 0 || r.U32( at + 344 ) == 0 || !min.IsFinite || !max.IsFinite ) continue;
				result.Add( new( r.U32( at + 8 ), min, max, r.F32( at + 76 ), r.F32( at + 184 ), r.F32( at + 188 ), r.Vec3( at + 160 ), r.F32( at + 196 ), reader.At( at + 344, tufts * TuftSize ), tufts ) );
			}
			return result;
		}
		var list = reader.At( p + 176 + 32, count * 96 );
		for ( var i = 0; i < count; i++ )
		{
			var at = list + (uint)i * 96;
			var (min, max) = (r.Vec3( at ), r.Vec3( at + 16 ));
			int tufts = r.U16( at + 72 + 8 );
			if ( tufts == 0 || r.U32( at + 72 ) == 0 || !min.IsFinite || !max.IsFinite ) continue;
			result.Add( new( r.U32( at + 48 ), min, max, r.U32( at + 52 ), r.F32( at + 56 ), r.F32( at + 60 ), r.Vec3( at + 32 ), r.F32( at + 64 ), reader.At( at + 72, tufts * TuftSize ), tufts ) );
		}
		return result;
	}
	public const int TuftSize = 16;
	const uint PatchSize = 368;

	/// <summary>Trees, bushes and stones in Red Dead Redemption 2, many of the same kind at once.</summary>
	public static List<Grove8> ReadGroves( RageResource resource )
	{
		var reader = new Map7Reader( resource );
		var (kind, length, p) = reader.blocks[reader.root];
		if ( kind != Map || length < 512 ) throw new RageFormatException( "not a piece of map" );
		var r = resource;
		var result = new List<Grove8>();
		int count = r.U16( p + 176 + 16 + 8 );
		if ( !reader.red || count == 0 || r.U32( p + 176 + 16 ) == 0 ) return result;
		var first = reader.At( p + 176 + 16, count * (long)PatchSize );
		for ( var i = 0; i < count; i++ )
		{
			var at = first + (uint)i * PatchSize;
			var (min, max) = (r.Vec3( at + 144 ), r.Vec3( at + 160 ));
			int many = r.U16( at + 128 + 8 );
			if ( many == 0 || r.U32( at + 128 ) == 0 || !min.IsFinite || !max.IsFinite ) continue;
			result.Add( new( r.U32( at + 8 ), min, max, r.F32( at + 76 ), r.U32( at + 12 ), reader.At( at + 128, many * Grove8.Each ), many ) );
		}
		return result;
	}

	/// <summary>The box that everything in a piece is in, and how many lists of plants it has.</summary>
	public static (RVec3 Min, RVec3 Max, int Groves, int Grass) Measure( RageResource resource )
	{
		var reader = new Map7Reader( resource );
		var (kind, length, p) = reader.blocks[reader.root];
		if ( kind != Map || length < 512 ) throw new RageFormatException( "not a piece of map" );
		return (resource.Vec3( p + 64 ), resource.Vec3( p + 80 ), resource.U16( p + 176 + 16 + 8 ), resource.U16( p + 176 + 32 + 8 ));
	}

	public static List<Type7> ReadTypes( RageResource resource )
	{
		var reader = new Map7Reader( resource );
		var (kind, length, root) = reader.blocks[reader.root];
		if ( kind != Types || length < 80 ) throw new RageFormatException( "not a list of models" );
		var result = new List<Type7>();
		// What's in there twice for Red Dead comes before all of the rest, but for what every kind has in common
		uint front = reader.red ? 8u : 0u, more = reader.red ? 16u : 0u;
		foreach ( var (what, p) in reader.Pointers( root + 24, x => x == InteriorType ? 240 + (int)more * 2 : x == TimedType ? 160 + (int)more : x == BaseType ? 144 + (int)more : 0 ) )
		{
			if ( what != BaseType && what != TimedType && what != InteriorType ) continue;
			var r = resource;
			List<Placed7> contents = null;
			List<(uint, List<Placed7>)> sets = null;
			if ( what == InteriorType )
			{
				contents = reader.Things( p + 152 + more );
				sets = [];
				int count = r.U16( p + 208 + more );
				if ( count > 0 && r.U32( p + 200 + more ) != 0 )
				{
					var at = reader.At( p + 200 + more, count * SetSize );
					for ( uint i = 0; i < count; i++ ) sets.Add( (r.U32( at + i * SetSize + 8 ), reader.Things( at + i * SetSize + 32 )) );
				}
			}
			result.Add( new( r.U32( p + 88 ), r.U32( p + 92 ), r.U32( p + 100 ), r.I32( p + 108 ), r.Vec3( p + 32 ), r.Vec3( p + 48 ), r.Vec3( p + 64 ), r.F32( p + 80 ), r.F32( p + 8 + front ), what == TimedType ? r.U32( p + 144 + more ) & 0xFFFFFF : 0, r.U32( p + 12 + front ) )
				{ Contents = contents, Sets = sets, Lamps = reader.LampsOf( p ), Solid = r.U32( p + 104 ) != 0 || r.I32( p + 108 ) == 1, SolidFile = reader.red ? r.U32( p + 104 ) : 0 } );
		}
		return result;
	}

	/// <summary>
	/// The game keeps a list of every piece of its map with the box around where anything in it can be seen from, which saves
	/// opening thousands of files to find what's there at a place.
	/// </summary>
	public static List<(uint Name, RVec3 Min, RVec3 Max)> ReadExtents( byte[] cache )
	{
		var result = new List<(uint, RVec3, RVec3)>();
		foreach ( var at in Listed( cache, "fwMapDataStore\n"u8, 64 ) )
		{
			RVec3 V( int i ) => new( BitConverter.ToSingle( cache, at + i ), BitConverter.ToSingle( cache, at + i + 4 ), BitConverter.ToSingle( cache, at + i + 8 ) );
			result.Add( (BitConverter.ToUInt32( cache, at ), V( 12 ), V( 24 )) );
		}
		return result;
	}

	/// <summary>The same list has every piece of what's solid, in its own file (.ybn).</summary>
	/// <returns>The layer says what it's for: walking and driving on, or being shot at.</returns>
	public static List<(uint Name, RVec3 Min, RVec3 Max, uint Layer)> ReadSolids( byte[] cache )
	{
		var result = new List<(uint, RVec3, RVec3, uint)>();
		foreach ( var at in Listed( cache, "BoundsStore\n"u8, 32 ) )
		{
			RVec3 V( int i ) => new( BitConverter.ToSingle( cache, at + i ), BitConverter.ToSingle( cache, at + i + 4 ), BitConverter.ToSingle( cache, at + i + 8 ) );
			result.Add( (BitConverter.ToUInt32( cache, at ), V( 4 ), V( 16 ), BitConverter.ToUInt32( cache, at + 28 )) );
		}
		return result;
	}

	/// <summary>The same list has where every interior is, each as a thing to place like any other.</summary>
	/// <returns>What's placed, and the box around it.</returns>
	public static List<(Placed7 Place, RVec3 Min, RVec3 Max)> ReadInteriors( byte[] cache )
	{
		var result = new List<(Placed7, RVec3, RVec3)>();
		foreach ( var at in Listed( cache, "CInteriorProxy\n"u8, 104 ) )
		{
			float F( int i ) => BitConverter.ToSingle( cache, at + i );
			result.Add( (new( BitConverter.ToUInt32( cache, at + 12 ), new( F( 20 ), F( 24 ), F( 28 ) ), new RQuat( F( 32 ), F( 36 ), F( 40 ), F( 44 ) ).Normalized(), new( 1, 1, 1 ), -1, 0, 0, 0, [] ), new( F( 48 ), F( 52 ), F( 56 ) ), new( F( 60 ), F( 64 ), F( 68 ) )) );
		}
		return result;
	}

	static List<int> Listed( byte[] cache, ReadOnlySpan<byte> heading, int size )
	{
		var result = new List<int>();
		var start = cache.AsSpan().IndexOf( heading );
		if ( start < 0 || start + heading.Length + 4 > cache.Length ) return result;
		start += heading.Length;
		var end = Math.Min( cache.Length, start + 4 + (long)BitConverter.ToInt32( cache, start ) );
		for ( var at = start + 4; at + size <= end; at += size ) result.Add( at );
		return result;
	}
}
