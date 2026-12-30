using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.World;

/// <summary>A shape to bump into, somewhere on the map.</summary>
/// <param name="Read">Reads it, in its own space. It can be null.</param>
/// <param name="Whole">Something small enough to belong to one square, and not worth cutting up.</param>
internal sealed record SolidSource( string Key, Func<RageSolid> Read, RVec3 Position, RQuat Rotation, bool Whole );

/// <summary>
/// Cuts a map's collision into squares that can come and go one at a time. A game keeps it in pieces as big as a few blocks,
/// which are far too much to give to the physics all at once.
/// </summary>
internal sealed class SolidMap( WorldMap map, Func<(int X, int Y), IEnumerable<SolidSource>> sources )
{
	/// <summary>Metres along each side of a square. RDR1 keeps its ground in ones just like it.</summary>
	public const int Size = 64;
	/// <summary>The most triangles to hand over in one go.</summary>
	const int MostTogether = 2200;
	/// <summary>Triangles of shapes kept around for the next square that needs them.</summary>
	const int MostKept = 600_000;

	readonly Dictionary<string, (Dictionary<(int, int), RageSolid> Squares, LinkedListNode<string> Used)> cut = [];
	readonly Dictionary<string, (RageSolid Solid, LinkedListNode<string> Used)> whole = [];
	readonly LinkedList<string> order = new();
	int kept;
	/// <summary>Everything in the square that's being read, kept for the room its lists have.</summary>
	readonly RageSolid together = new();

	public (int X, int Y) SquareOf( RVec3 p )
	{
		var (a, b) = map.Flat( p );
		return ((int)MathF.Floor( a / Size ), (int)MathF.Floor( b / Size ));
	}

	/// <summary>Everything solid in a square, in parts small enough to go one at a time. Not safe on two threads at once.</summary>
	public List<RageSolid> Read( (int X, int Y) square )
	{
		var all = together;
		all.Clear();
		var seen = new HashSet<(string, RVec3)>();
		foreach ( var source in sources( square ) )
		{
			if ( !seen.Add( (source.Key, source.Position) ) ) continue;
			var part = source.Whole ? Whole( source ) : Cut( source ).GetValueOrDefault( square );
			if ( part is null || part.Count == 0 ) continue;
			var still = !source.Whole || source.Position == RVec3.Zero && source.Rotation == RQuat.Identity;
			var start = all.Corners.Count;
			foreach ( var corner in part.Corners ) all.Corners.Add( still ? corner : source.Position + source.Rotation.Rotate( corner ) );
			for ( var i = 0; i < part.Count; i++ ) all.Add( start + part.Triangles[i * 3], start + part.Triangles[i * 3 + 1], start + part.Triangles[i * 3 + 2], part.Materials[i] );
		}
		Trim();
		return Split( all );
	}

	RageSolid Whole( SolidSource source )
	{
		if ( whole.TryGetValue( source.Key, out var known ) ) { Touch( known.Used ); return known.Solid; }
		var solid = source.Read();
		whole[source.Key] = (solid, order.AddFirst( source.Key ));
		kept += solid?.Count ?? 0;
		return solid;
	}

	Dictionary<(int, int), RageSolid> Cut( SolidSource source )
	{
		if ( cut.TryGetValue( source.Key, out var known ) ) { Touch( known.Used ); return known.Squares; }
		var squares = source.Read() is { } solid ? Cut( solid, source.Position, source.Rotation ) : [];
		cut[source.Key] = (squares, order.AddFirst( source.Key ));
		kept += squares.Values.Sum( x => x.Count );
		return squares;
	}

	void Touch( LinkedListNode<string> node ) { order.Remove( node ); order.AddFirst( node ); }

	void Trim()
	{
		while ( kept > MostKept && order.Count > 1 )
		{
			var last = order.Last.Value;
			order.RemoveLast();
			if ( whole.Remove( last, out var one ) ) kept -= one.Solid?.Count ?? 0;
			else if ( cut.Remove( last, out var many ) ) kept -= many.Squares.Values.Sum( x => x.Count );
		}
	}

	/// <summary>Sorts a shape's triangles by which square their middle is in.</summary>
	Dictionary<(int, int), RageSolid> Cut( RageSolid solid, RVec3 position, RQuat rotation )
	{
		var still = position == RVec3.Zero && rotation == RQuat.Identity;
		var corners = still ? solid.Corners : [.. solid.Corners.Select( x => position + rotation.Rotate( x ) )];
		var result = new Dictionary<(int, int), RageSolid>();
		var numbers = new Dictionary<(int, int), Dictionary<int, int>>();
		for ( var i = 0; i < solid.Count; i++ )
		{
			int a = solid.Triangles[i * 3], b = solid.Triangles[i * 3 + 1], c = solid.Triangles[i * 3 + 2];
			var square = SquareOf( (corners[a] + corners[b] + corners[c]) * (1 / 3f) );
			if ( !result.TryGetValue( square, out var into ) ) { result[square] = into = new(); numbers[square] = []; }
			var number = numbers[square];
			int Number( int corner )
			{
				if ( number.TryGetValue( corner, out var known ) ) return known;
				into.Corners.Add( corners[corner] );
				return number[corner] = into.Corners.Count - 1;
			}
			into.Add( Number( a ), Number( b ), Number( c ), solid.Materials[i] );
		}
		return result;
	}

	// What splitting needs, which is the same every time. Only one square is put together at a time
	(float A, float B)[] middles = [];
	int[] all = [];
	readonly Dictionary<RVec3, int> number = [];

	/// <summary>Halves a shape along its longer side until every part is small enough.</summary>
	List<RageSolid> Split( RageSolid solid )
	{
		var result = new List<RageSolid>();
		if ( solid.Count == 0 ) return result;
		if ( middles.Length < solid.Count ) (middles, all) = (new (float, float)[solid.Count + solid.Count / 2], new int[solid.Count + solid.Count / 2]);
		for ( var i = 0; i < solid.Count; i++ ) middles[i] = map.Flat( (solid.Corners[solid.Triangles[i * 3]] + solid.Corners[solid.Triangles[i * 3 + 1]] + solid.Corners[solid.Triangles[i * 3 + 2]]) * (1 / 3f) );
		for ( var i = 0; i < solid.Count; i++ ) all[i] = i;
		Halve( 0, solid.Count );
		return result;

		void Halve( int from, int to )
		{
			if ( to - from <= MostTogether ) { result.Add( Take( from, to ) ); return; }
			float lowA = float.MaxValue, highA = float.MinValue, lowB = float.MaxValue, highB = float.MinValue;
			for ( var i = from; i < to; i++ )
			{
				var (a, b) = middles[all[i]];
				(lowA, highA, lowB, highB) = (MathF.Min( lowA, a ), MathF.Max( highA, a ), MathF.Min( lowB, b ), MathF.Max( highB, b ));
			}
			var alongA = highA - lowA >= highB - lowB;
			Array.Sort( all, from, to - from, Comparer<int>.Create( ( x, y ) => alongA ? middles[x].A.CompareTo( middles[y].A ) : middles[x].B.CompareTo( middles[y].B ) ) );
			var half = (from + to) / 2;
			Halve( from, half );
			Halve( half, to );
		}

		RageSolid Take( int from, int to )
		{
			var part = new RageSolid();
			number.Clear();
			int Number( int corner )
			{
				var at = solid.Corners[corner];
				if ( number.TryGetValue( at, out var known ) ) return known;
				part.Corners.Add( at );
				return number[at] = part.Corners.Count - 1;
			}
			for ( var i = from; i < to; i++ )
				part.Add( Number( solid.Triangles[all[i] * 3] ), Number( solid.Triangles[all[i] * 3 + 1] ), Number( solid.Triangles[all[i] * 3 + 2] ), solid.Materials[all[i]] );
			return part;
		}
	}
}
