using System;
using System.Collections.Generic;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>A flat piece of somewhere people can walk.</summary>
/// <param name="Kind">1 for a pavement in GTA IV.</param>
internal readonly record struct WalkPiece( int First, byte Count, byte Kind );

/// <summary>One square of what a game's own people find their way over: flat pieces, and which are next to each other.</summary>
internal sealed class WalkTile
{
	/// <summary>Every piece's corners in turn, in the game's metres.</summary>
	public RVec3[] Corners { get; init; } = [];
	/// <summary>
	/// For the edge from each corner to the piece's next one, which piece is beyond it: a tile's number and the piece's. -1
	/// for none. Empty where the game keeps that some other way, and it's worked out from what lies next to what.
	/// </summary>
	public (int Tile, int Piece)[] Beyond { get; init; } = [];
	public WalkPiece[] Pieces { get; init; } = [];

	public RVec3 Middle( int piece )
	{
		var (first, count, _) = Pieces[piece];
		var sum = RVec3.Zero;
		for ( var i = 0; i < count; i++ ) sum += Corners[first + i];
		return sum * (1f / Math.Max( 1, (int)count ));
	}

	/// <summary>Square metres, as seen from above.</summary>
	public float Area( int piece, bool upIsY )
	{
		var (first, count, _) = Pieces[piece];
		var sum = 0f;
		for ( var i = 0; i < count; i++ )
		{
			RVec3 a = Corners[first + i], b = Corners[first + (i + 1) % count];
			sum += upIsY ? a.X * b.Z - b.X * a.Z : a.X * b.Y - b.X * a.Y;
		}
		return MathF.Abs( sum ) / 2;
	}

	// ---- GTA V

	/// <summary>GTA V's squares are 150 metres, a hundred to a side, and numbered along the rows.</summary>
	public const int StateAcross = 100;
	public const float StateSize = 150;
	public static int StateNumber( float x, float y ) => (int)MathF.Floor( (x + 6000) / StateSize ) is var a and >= 0 and < StateAcross && (int)MathF.Floor( (y + 6000) / StateSize ) is var b and >= 0 and < StateAcross ? b * StateAcross + a : -1;
	public static string StateFile( int number ) => $"navmesh[{number % StateAcross * 3}][{number / StateAcross * 3}]";

	public static WalkTile ReadState( RageResource r )
	{
		var root = r.Root;
		// Each of these is in several parts
		byte[] All( uint pointer, int size, string what )
		{
			var list = r.U32( root + pointer, what );
			if ( list == 0 ) return [];
			uint count = r.U32( list + 8, what ), parts = r.U32( list + 0x10, what ), many = r.U32( list + 0x20, what );
			if ( count > 1 << 20 || many > 4096 ) throw new RageFormatException( $"{count} {what} in {many} parts" );
			var made = new byte[count * size];
			var at = 0;
			for ( uint i = 0; i < many; i++ )
			{
				var length = (int)Math.Min( r.U32( parts + i * 16 + 8, what ) * (uint)size, (uint)(made.Length - at) );
				if ( length == 0 ) continue;
				r.Slice( r.U32( parts + i * 16, what ), length, what ).CopyTo( made.AsSpan( at ) );
				at += length;
			}
			return made;
		}
		byte[] places = All( 0x70, 6, "corners" ), index = All( 0x80, 2, "corner numbers" ), edges = All( 0x88, 8, "neighbours" ), polys = All( 0x118, 48, "walkable pieces" );
		var tree = r.U32( root + 0x120, "corner" );
		if ( places.Length == 0 || index.Length == 0 || polys.Length == 0 || tree == 0 || edges.Length < index.Length * 4 ) return new WalkTile();
		RVec3 size = r.Vec3( root + 0x60, "size" ), min = r.Vec3( tree, "corner" );
		var squares = r.Items32( root + 0x98, (int)Math.Min( r.U32( root + 0x94, "neighbours" ), 32 ), "neighbours" );
		var pieces = new WalkPiece[polys.Length / 48];
		var closed = new bool[pieces.Length];
		for ( var i = 0; i < pieces.Length; i++ )
		{
			var one = polys.AsSpan( i * 48, 48 );
			int marks = BitConverter.ToUInt16( one ), count = BitConverter.ToUInt16( one[2..] ) >> 5, first = BitConverter.ToUInt16( one[4..] );
			var more = BitConverter.ToUInt32( one[36..] );
			// Too steep to stand on, or water
			const int steep = 0x40, water = 0x80, footpath = 4, below = 8;
			const uint inside = 0x40, rails = 0x1000;
			closed[i] = (marks & (steep | water)) != 0 || first + count > index.Length / 2 || count is < 3 or > 255;
			if ( !closed[i] ) pieces[i] = new( first, (byte)count, (byte)((marks & footpath) != 0 && (marks & below) == 0 && (more & (inside | rails)) == 0 ? 1 : 0) );
		}
		var corners = new RVec3[index.Length / 2];
		var links = new (int, int)[corners.Length];
		var mine = (int)r.U32( root + 0x140, "walkable square" );
		for ( var i = 0; i < corners.Length; i++ )
		{
			var v = BitConverter.ToUInt16( index, i * 2 ) * 6;
			if ( v + 6 > places.Length ) throw new RageFormatException( "a walkable piece has a corner that isn't there" );
			float At( int k ) => BitConverter.ToUInt16( places, v + k * 2 ) / 65535f;
			corners[i] = new( min.X + At( 0 ) * size.X, min.Y + At( 1 ) * size.Y, min.Z + At( 2 ) * size.Z );
			var link = BitConverter.ToUInt32( edges, i * 8 );
			int area = (int)(link & 31), piece = (int)(link >> 5 & 0x3FFF);
			var to = area < squares.Length ? (int)squares[area] : -1;
			links[i] = piece == 0x3FFF || to < 0 || to == mine && (piece >= pieces.Length || closed[piece]) ? (-1, -1) : (to, piece);
		}
		return new WalkTile { Corners = corners, Beyond = links, Pieces = pieces };
	}

	// ---- GTA IV

	/// <summary>GTA IV's squares are 100 metres, 60 to a side, and numbered along the rows.</summary>
	public const int GtaAcross = 60;
	public const float GtaSize = 100;
	public static int GtaNumber( float x, float y ) => (int)MathF.Floor( (x + 3000) / GtaSize ) is var a and >= 0 and < GtaAcross && (int)MathF.Floor( (y + 3000) / GtaSize ) is var b and >= 0 and < GtaAcross ? b * GtaAcross + a : -1;
	public static string GtaFile( int number ) => $"sectors2x2_{number % GtaAcross * 2}_{number / GtaAcross * 2}.wnv";

	public static WalkTile ReadGta( RageResource r )
	{
		var root = r.Root;
		uint verts = r.U32( root + 0x58 ), indices = r.U32( root + 0x60 ), next = r.U32( root + 0x64 ), polys = r.U32( root + 0x6C ), tree = r.U32( root + 0x70 );
		int indexCount = (int)r.U32( root + 0x68 ), vertCount = (int)r.U32( root + 0x78 ), polyCount = (int)r.U32( root + 0x7C );
		if ( polyCount == 0 || verts == 0 || indices == 0 || polys == 0 || tree == 0 || indexCount > 1 << 20 || polyCount > 1 << 17 ) return new WalkTile();
		RVec3 size = r.Vec3( root + 0x40, "size" ), min = r.Vec3( tree, "corner" );
		var places = r.Slice( verts, vertCount * 6, "corners" );
		var index = r.Slice( indices, indexCount * 2, "corner numbers" );
		var beyond = r.Slice( next, indexCount * 8, "neighbours" );
		var corners = new RVec3[indexCount];
		var links = new (int, int)[indexCount];
		for ( var i = 0; i < indexCount; i++ )
		{
			var v = BitConverter.ToUInt16( index[(i * 2)..] ) * 6;
			if ( v + 6 > places.Length ) throw new RageFormatException( "a walkable piece has a corner that isn't there" );
			float At( ReadOnlySpan<byte> from, int k ) => BitConverter.ToUInt16( from[(v + k * 2)..] ) / 65535f;
			corners[i] = new( min.X + At( places, 0 ) * size.X, min.Y + At( places, 1 ) * size.Y, min.Z + At( places, 2 ) * size.Z );
			var link = BitConverter.ToUInt32( beyond[(i * 8)..] );
			links[i] = (link & 0x1fff) == 0x1fff ? (-1, -1) : ((int)(link & 0x1fff), (int)(link >> 16));
		}
		var pieces = new WalkPiece[polyCount];
		for ( uint i = 0; i < polyCount; i++ )
		{
			var flags = r.U32( polys + i * 40, "walkable piece" );
			int first = r.U16( polys + i * 40 + 4, "walkable piece" ), count = (int)(flags >> 21 & 31);
			pieces[i] = first + count <= indexCount ? new( first, (byte)count, (byte)((flags & 4) != 0 && (flags & 8) == 0 ? 1 : 0) ) : default;
		}
		return new WalkTile { Corners = corners, Beyond = links, Pieces = pieces };
	}

	// ---- Red Dead Redemption

	public const float RdrSize = 64;

	/// <summary>Finds which file each square is in, from territory.wnm.</summary>
	public static Dictionary<int, (float X, float Z, int File)> ReadRdrIndex( RageResource r )
	{
		const uint entry = 0x04a5fa2c;
		var result = new Dictionary<int, (float, float, int)>();
		var data = r.Slice( r.Root, r.Available( r.Root ), "squares" );
		for ( var i = 0; i + 48 <= data.Length; i += 4 )
		{
			if ( BitConverter.ToUInt32( data[i..] ) != entry || BitConverter.ToUInt16( data[(i + 46)..] ) is var file && file == 0 ) continue;
			result[BitConverter.ToUInt16( data[(i + 32)..] )] = (BitConverter.ToSingle( data[(i + 16)..] ), BitConverter.ToSingle( data[(i + 24)..] ), file + 1);
		}
		return result;
	}

	/// <summary>Reads one square out of a file that has several.</summary>
	public static WalkTile ReadRdr( RageResource r, int number, float x, float z )
	{
		uint records = r.U32( r.Root + 8 ), count = r.U16( r.Root + 0xC );
		for ( uint i = 0; i < count; i++ )
		{
			var at = records + i * 48;
			if ( r.U32( at ) != number ) continue;
			uint polys = r.U32( at + 0x14 ), verts = r.U32( at + 0x18 ), indices = r.U32( at + 0x20 );
			int polyCount = r.U16( at + 0x28 ), vertCount = r.U16( at + 0x2A ), indexCount = r.U16( at + 0x2E );
			if ( polyCount == 0 || polys == 0 || verts == 0 || indices == 0 ) return new WalkTile();
			var places = r.Slice( verts, vertCount * 6, "corners" );
			var index = r.Slice( indices, indexCount * 2, "corner numbers" );
			var corners = new List<RVec3>( indexCount );
			var pieces = new WalkPiece[polyCount];
			for ( uint p = 0; p < polyCount; p++ )
			{
				var poly = polys + p * 24;
				int first = r.U16( poly + 18 ), many = r.U8( poly + 22 );
				pieces[p] = new( corners.Count, (byte)many, 0 );
				for ( var k = 0; k < many; k++ )
				{
					var v = first + k < indexCount ? BitConverter.ToUInt16( index[((first + k) * 2)..] ) * 6 : 0;
					if ( v + 6 > places.Length ) v = 0;
					corners.Add( new( x + BitConverter.ToInt16( places[v..] ) / 20f, BitConverter.ToInt16( places[(v + 2)..] ) / 20f, z + BitConverter.ToInt16( places[(v + 4)..] ) / 20f ) );
				}
			}
			return new WalkTile { Corners = [.. corners], Pieces = pieces };
		}
		return new WalkTile();
	}
}

/// <summary>
/// Everywhere the game's own people can walk near someone. Squares of it are read when they're wanted, on whichever thread
/// asks for them, and can be looked up from the main one.
/// </summary>
/// <param name="number">Which square a place is on, or -1.</param>
/// <param name="read">Reads a square by its number.</param>
internal sealed class WalkMap( bool upIsY, float size, Func<float, float, int> number, Func<int, WalkTile> read )
{
	const float Cell = 4;

	sealed class Loaded { public WalkTile Tile; public readonly Dictionary<(int, int), List<int>> Cells = []; public long Used; }
	readonly Dictionary<int, Loaded> squares = [];
	long clock;

	float X( RVec3 v ) => v.X;
	float Y( RVec3 v ) => upIsY ? v.Z : v.Y;
	float High( RVec3 v ) => upIsY ? v.Y : v.Z;
	static (int, int) CellOf( float x, float y ) => ((int)MathF.Floor( x / Cell ), (int)MathF.Floor( y / Cell ));

	/// <summary>Makes sure everything within a distance is there. Reads files, so not on the main thread.</summary>
	/// <param name="most">How many squares to keep.</param>
	public void Bring( RVec3 middle, float reach, int most = 30 )
	{
		var wanted = new HashSet<int>();
		for ( var x = X( middle ) - reach; ; x += size )
		{
			x = MathF.Min( x, X( middle ) + reach );
			for ( var y = Y( middle ) - reach; ; y += size )
			{
				y = MathF.Min( y, Y( middle ) + reach );
				if ( number( x, y ) is var found and >= 0 ) wanted.Add( found );
				if ( y >= Y( middle ) + reach ) break;
			}
			if ( x >= X( middle ) + reach ) break;
		}
		clock++;
		foreach ( var square in wanted )
		{
			lock ( squares ) if ( squares.TryGetValue( square, out var known ) ) { known.Used = clock; continue; }
			var loaded = new Loaded { Tile = read( square ) ?? new WalkTile(), Used = clock };
			for ( var i = 0; i < loaded.Tile.Pieces.Length; i++ )
			{
				var (first, count, _) = loaded.Tile.Pieces[i];
				if ( count < 3 ) continue;
				float ax = float.MaxValue, ay = ax, bx = -ax, by = -ax;
				for ( var k = 0; k < count; k++ )
				{
					var c = loaded.Tile.Corners[first + k];
					(ax, ay, bx, by) = (MathF.Min( ax, X( c ) ), MathF.Min( ay, Y( c ) ), MathF.Max( bx, X( c ) ), MathF.Max( by, Y( c ) ));
				}
				var (low, high) = (CellOf( ax, ay ), CellOf( bx, by ));
				for ( var a = low.Item1; a <= high.Item1; a++ )
					for ( var b = low.Item2; b <= high.Item2; b++ )
					{
						if ( !loaded.Cells.TryGetValue( (a, b), out var list ) ) loaded.Cells[(a, b)] = list = [];
						list.Add( i );
					}
			}
			lock ( squares )
			{
				squares[square] = loaded;
				while ( squares.Count > Math.Max( most, wanted.Count ) )
				{
					var (oldest, used) = (-1, long.MaxValue);
					foreach ( var (key, value) in squares ) if ( value.Used < used ) (oldest, used) = (key, value.Used);
					squares.Remove( oldest );
				}
			}
		}
	}

	public WalkTile Tile( int square ) { lock ( squares ) return squares.TryGetValue( square, out var found ) ? found.Tile : null; }

	/// <summary>Every square that's there.</summary>
	public int[] Squares { get { lock ( squares ) return [.. squares.Keys]; } }

	/// <summary>What's under a place, or as good as.</summary>
	/// <param name="within">How far above or below it can be.</param>
	public (int Square, int Piece)? At( RVec3 place, float within )
	{
		float x = X( place ), y = Y( place );
		var square = number( x, y );
		Loaded loaded;
		lock ( squares ) if ( !squares.TryGetValue( square, out loaded ) ) return null;
		if ( !loaded.Cells.TryGetValue( CellOf( x, y ), out var list ) ) return null;
		var (best, off) = (-1, within);
		foreach ( var i in list )
		{
			var (first, count, _) = loaded.Tile.Pieces[i];
			var inside = false;
			for ( int a = 0, b = count - 1; a < count; b = a++ )
			{
				RVec3 p = loaded.Tile.Corners[first + a], q = loaded.Tile.Corners[first + b];
				if ( Y( p ) > y != Y( q ) > y && x < (X( q ) - X( p )) * (y - Y( p )) / (Y( q ) - Y( p )) + X( p ) ) inside = !inside;
			}
			if ( !inside ) continue;
			var away = MathF.Abs( Height( loaded.Tile, i, x, y ) - High( place ) );
			if ( away < off ) (best, off) = (i, away);
		}
		return best < 0 ? null : (square, best);
	}

	/// <summary>How high a piece is at a place on it.</summary>
	float Height( WalkTile tile, int piece, float x, float y )
	{
		var (first, count, _) = tile.Pieces[piece];
		var a = tile.Corners[first];
		// The plane through its first corner and whichever two others are furthest from being in a line with it
		var (best, size) = (RVec3.Zero, 0f);
		for ( var i = 1; i + 1 < count; i++ )
		{
			RVec3 u = tile.Corners[first + i] - a, v = tile.Corners[first + i + 1] - a;
			RVec3 n = new( Y( u ) * High( v ) - High( u ) * Y( v ), High( u ) * X( v ) - X( u ) * High( v ), X( u ) * Y( v ) - Y( u ) * X( v ) );
			if ( MathF.Abs( n.Z ) > size ) (best, size) = (n, MathF.Abs( n.Z ));
		}
		return size < 1e-5f ? High( a ) : High( a ) - (best.X * (x - X( a )) + best.Y * (y - Y( a ))) / best.Z;
	}

	/// <summary>The piece on the other side of one of a piece's edges, or null if there's a wall or a drop.</summary>
	public (int Square, int Piece)? Beyond( int square, int piece, int edge )
	{
		if ( Tile( square ) is not { } tile || piece >= tile.Pieces.Length ) return null;
		var (first, count, _) = tile.Pieces[piece];
		if ( tile.Beyond.Length > 0 ) return tile.Beyond[first + edge] is { Tile: >= 0 } next && Tile( next.Tile ) is { } other && next.Piece < other.Pieces.Length ? next : null;
		RVec3 a = tile.Corners[first + edge], b = tile.Corners[first + (edge + 1) % count], middle = (a + b) * 0.5f;
		var outwards = middle - tile.Middle( piece );
		// Square to the edge, and a hand's breadth past it
		var along = b - a;
		var length = MathF.Sqrt( X( along ) * X( along ) + Y( along ) * Y( along ) );
		if ( length < 0.05f ) return null;
		var (nx, ny) = (Y( along ) / length, -X( along ) / length);
		if ( nx * X( outwards ) + ny * Y( outwards ) < 0 ) (nx, ny) = (-nx, -ny);
		return At( upIsY ? new( middle.X + nx * 0.12f, middle.Y, middle.Z + ny * 0.12f ) : new( middle.X + nx * 0.12f, middle.Y + ny * 0.12f, middle.Z ), 0.6f );
	}

	/// <summary>How level a piece is: 1 if it's flat, 0 if it's a wall.</summary>
	public float Level( WalkTile tile, int piece )
	{
		var (first, count, _) = tile.Pieces[piece];
		var most = 0f;
		for ( var i = 1; i + 1 < count; i++ )
		{
			RVec3 u = tile.Corners[first + i] - tile.Corners[first], v = tile.Corners[first + i + 1] - tile.Corners[first];
			RVec3 n = new( Y( u ) * High( v ) - High( u ) * Y( v ), High( u ) * X( v ) - X( u ) * High( v ), X( u ) * Y( v ) - Y( u ) * X( v ) );
			if ( n.LengthSquared > 1e-6f ) most = MathF.Max( most, MathF.Abs( n.Z ) / MathF.Sqrt( n.LengthSquared ) );
		}
		return most;
	}

	/// <summary>
	/// The way from one piece to another, as places to walk between, in the game's metres. Null if there isn't one, or it's a
	/// long way round. Takes a while, so don't ask on the main thread.
	/// </summary>
	/// <param name="cost">How much worse than a pavement each kind of piece is, from 1.</param>
	/// <param name="most">How many pieces to look through before giving up.</param>
	public List<RVec3> Route( RVec3 from, (int Square, int Piece) start, RVec3 to, (int Square, int Piece) end, Func<WalkTile, int, float> cost, int most = 1500 )
	{
		var came = new Dictionary<(int, int), ((int Square, int Piece) From, int Edge)>();
		var spent = new Dictionary<(int, int), float> { [start] = 0 };
		var places = new Dictionary<(int, int), RVec3> { [start] = from };
		var next = new PriorityQueue<(int Square, int Piece), float>();
		var done = new HashSet<(int, int)>();
		next.Enqueue( start, 0 );
		while ( next.TryDequeue( out var at, out _ ) )
		{
			if ( at == end ) break;
			if ( !done.Add( at ) ) continue;
			if ( done.Count > most || Tile( at.Square ) is not { } tile ) return null;
			var (first, count, _) = tile.Pieces[at.Piece];
			for ( var edge = 0; edge < count; edge++ )
			{
				RVec3 a = tile.Corners[first + edge], b = tile.Corners[first + (edge + 1) % count];
				// Too narrow to get through
				if ( (a - b).LengthSquared < 0.16f ) continue;
				if ( Beyond( at.Square, at.Piece, edge ) is not { } other || done.Contains( other ) || Tile( other.Square ) is not { } there ) continue;
				var worse = cost( there, other.Piece );
				if ( worse <= 0 ) continue;
				var door = (a + b) * 0.5f;
				var all = spent[at] + MathF.Sqrt( (door - places[at]).LengthSquared ) * worse;
				if ( spent.TryGetValue( other, out var known ) && known <= all ) continue;
				(spent[other], places[other], came[other]) = (all, door, (at, edge));
				next.Enqueue( other, all + MathF.Sqrt( (to - door).LengthSquared ) );
			}
		}
		if ( start != end && !came.ContainsKey( end ) ) return null;

		// Every doorway along it, pulled in a little at both sides so nobody scrapes along a wall
		var doors = new List<(RVec3 A, RVec3 B)>();
		for ( var at = end; at != start; at = came[at].From )
		{
			var (before, edge) = came[at];
			if ( Tile( before.Square ) is not { } tile ) return null;
			var (first, count, _) = tile.Pieces[before.Piece];
			RVec3 a = tile.Corners[first + edge], b = tile.Corners[first + (edge + 1) % count];
			var narrow = MathF.Min( 0.5f, 0.45f / MathF.Max( 0.01f, MathF.Sqrt( (b - a).LengthSquared ) ) );
			doors.Add( (a + (b - a) * narrow, b + (a - b) * narrow) );
		}
		doors.Reverse();
		var way = new List<RVec3> { from };
		foreach ( var (a, b) in doors ) way.Add( (a + b) * 0.5f );
		way.Add( to );
		// Then tightened, like a string through all of them
		for ( var pass = 0; pass < 10; pass++ )
			for ( var i = 1; i + 1 < way.Count; i++ )
			{
				var (a, b) = doors[i - 1];
				RVec3 d = way[i + 1] - way[i - 1], e = b - a;
				var cross = X( e ) * Y( d ) - Y( e ) * X( d );
				if ( MathF.Abs( cross ) < 1e-4f ) continue;
				var w = way[i - 1] - a;
				way[i] = a + e * Math.Clamp( (X( w ) * Y( d ) - Y( w ) * X( d )) / cross, 0, 1 );
			}
		// And whatever's nearly in a line with its neighbours left out
		for ( var i = way.Count - 2; i > 0; i-- )
		{
			RVec3 a = way[i] - way[i - 1], b = way[i + 1] - way[i];
			float la = MathF.Sqrt( a.LengthSquared ), lb = MathF.Sqrt( b.LengthSquared );
			if ( la < 0.3f || lb < 0.3f || (X( a ) * X( b ) + Y( a ) * Y( b )) / (la * lb) > 0.995f && la + lb < 14 ) way.RemoveAt( i );
		}
		return way;
	}
}
