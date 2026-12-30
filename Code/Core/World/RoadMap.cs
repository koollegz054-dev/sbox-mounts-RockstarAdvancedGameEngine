using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>One stretch of road from a node to the next.</summary>
/// <param name="Out">How many lanes go that way, and how many come back.</param>
/// <param name="Light">For one that ends at traffic lights, which of the two sets of them it goes by: 1 or 2.</param>
internal readonly record struct RoadLink( int To, byte Out, byte Back, byte Light );

/// <summary>
/// Where the game's own traffic drives. GTA IV keeps every lane of the city as nodes with links between them, and Red Dead
/// Redemption its roads and trails as curves, which are cut into nodes here. All in the game's metres.
/// </summary>
internal sealed class RoadMap
{
	public RVec3[] Nodes { get; private init; } = [];
	/// <summary>The first of each node's links, and one more for where the last node's end.</summary>
	public int[] First { get; private init; } = [0];
	public RoadLink[] Links { get; private init; } = [];
	/// <summary>How wide a lane is.</summary>
	public float LaneWidth { get; private init; } = 5.4f;
	/// <summary>Which of the two axes across the ground each of these is. Up is the third.</summary>
	public bool UpIsY { get; private init; }
	/// <summary>Whether a node is on a proper road, rather than a trail.</summary>
	public Func<int, bool> Paved { get; private init; } = _ => true;

	const float Square = 60;
	readonly Dictionary<(int, int), List<int>> squares = [];

	public ReadOnlySpan<RoadLink> From( int node ) => Links.AsSpan( First[node], First[node + 1] - First[node] );
	public int Degree( int node ) => First[node + 1] - First[node];

	/// <summary>A place's two coordinates across the ground, with left-handed axes made right-handed.</summary>
	public (float X, float Y) Flat( RVec3 v ) => UpIsY ? (v.X, -v.Z) : (v.X, v.Y);
	public float High( RVec3 v ) => UpIsY ? v.Y : v.Z;
	public RVec3 Place( float x, float y, float high ) => UpIsY ? new( x, high, -y ) : new( x, y, high );

	/// <summary>
	/// Whether a node is on the map's one big network of roads. GTA IV's boats have routes of their own, all round the
	/// islands, and nothing in the files tells those from streets but that no street leads to them.
	/// </summary>
	public bool[] Connected { get; private set; } = [];

	RoadMap Sorted()
	{
		var piece = new int[Nodes.Length];
		var sizes = new List<int> { 0 };
		var next = new Stack<int>();
		for ( var i = 0; i < Nodes.Length; i++ )
		{
			if ( piece[i] != 0 || Degree( i ) == 0 ) continue;
			var size = 0;
			piece[i] = sizes.Count;
			next.Push( i );
			while ( next.TryPop( out var at ) )
			{
				size++;
				foreach ( var link in From( at ) ) if ( piece[link.To] == 0 ) { piece[link.To] = piece[i]; next.Push( link.To ); }
			}
			sizes.Add( size );
		}
		var most = sizes.Max();
		Connected = [.. piece.Select( x => x > 0 && sizes[x] * 2 > most )];
		for ( var i = 0; i < Nodes.Length; i++ )
		{
			if ( Degree( i ) == 0 ) continue;
			var (x, y) = Flat( Nodes[i] );
			var key = ((int)MathF.Floor( x / Square ), (int)MathF.Floor( y / Square ));
			if ( !squares.TryGetValue( key, out var list ) ) squares[key] = list = [];
			list.Add( i );
		}
		return this;
	}

	/// <summary>Every node between two distances from somewhere.</summary>
	public List<int> Around( RVec3 middle, float from, float to )
	{
		var result = new List<int>();
		var (x, y) = Flat( middle );
		for ( var a = (int)MathF.Floor( (x - to) / Square ); a <= MathF.Floor( (x + to) / Square ); a++ )
			for ( var b = (int)MathF.Floor( (y - to) / Square ); b <= MathF.Floor( (y + to) / Square ); b++ )
				if ( squares.TryGetValue( (a, b), out var list ) )
					foreach ( var node in list )
					{
						var (nx, ny) = Flat( Nodes[node] );
						var away = (nx - x) * (nx - x) + (ny - y) * (ny - y);
						if ( away >= from * from && away <= to * to ) result.Add( node );
					}
		return result;
	}

	/// <summary>How far to the right of the middle of a road one of its lanes is.</summary>
	/// <param name="lane">Counted from the middle outwards on a road with both directions, and from the left on one with a single.</param>
	public float Aside( in RoadLink link, int lane ) => link.Back == 0 ? (lane + 0.5f - link.Out * 0.5f) * LaneWidth : (lane + 0.5f) * LaneWidth;

	/// <summary>
	/// Where to go on to from the end of a link: any of the others, but not back the way it came unless there's nothing else.
	/// </summary>
	/// <param name="random">From 0 to 1.</param>
	/// <returns>The number of the link in <see cref="Links"/>, or -1.</returns>
	public int Next( int from, int at, float random )
	{
		var (ax, ay) = Flat( Nodes[from] );
		var (bx, by) = Flat( Nodes[at] );
		var (dx, dy) = (bx - ax, by - ay);
		var length = MathF.Max( 0.01f, MathF.Sqrt( dx * dx + dy * dy ) );
		Span<float> weights = stackalloc float[Math.Min( 32, Degree( at ) )];
		var all = 0f;
		for ( var i = 0; i < weights.Length; i++ )
		{
			var link = Links[First[at] + i];
			if ( link.Out == 0 || link.To == from || link.To == at || !Leads( link.To, at ) ) continue;
			var (cx, cy) = Flat( Nodes[link.To] );
			var (ex, ey) = (cx - bx, cy - by);
			var ahead = (ex * dx + ey * dy) / (length * MathF.Max( 0.01f, MathF.Sqrt( ex * ex + ey * ey ) ));
			// Straight on more often than not
			weights[i] = ahead > 0.8f ? 3 : ahead > -0.3f ? 1 : ahead > -0.85f ? 0.002f : 0;
			all += weights[i];
		}
		if ( all > 0 )
		{
			var pick = random * all;
			for ( var i = 0; i < weights.Length; i++ ) if ( weights[i] > 0 && (pick -= weights[i]) <= 0 ) return First[at] + i;
		}
		for ( var i = First[at]; i < First[at + 1]; i++ ) if ( Links[i].To != from && Links[i].Out > 0 ) return i;
		for ( var i = First[at]; i < First[at + 1]; i++ ) if ( Links[i].Out > 0 ) return i;
		return -1;
	}

	/// <summary>Whether there's a way on from a node, other than back.</summary>
	bool Leads( int node, int from )
	{
		for ( var i = First[node]; i < First[node + 1]; i++ ) if ( Links[i].Out > 0 && Links[i].To != from ) return true;
		return false;
	}

	// ---- GTA IV

	const int Areas = 64;

	/// <summary>Reads GTA IV's node files, of which there's one for each 750 metre square of the map.</summary>
	/// <param name="read">Gets one by its number, or null.</param>
	public static RoadMap ReadGta( Func<int, byte[]> read )
	{
		var files = new byte[Areas][];
		var starts = new int[Areas + 1];
		for ( var area = 0; area < Areas; area++ )
		{
			var data = files[area] = read( area );
			var count = data is { Length: >= 16 } ? (int)Math.Min( BitConverter.ToUInt32( data, 4 ), (uint)(data.Length - 16) / 32 ) : 0;
			starts[area + 1] = starts[area] + count;
		}
		var nodes = new RVec3[starts[Areas]];
		var first = new int[nodes.Length + 1];
		var links = new List<RoadLink>();
		for ( var area = 0; area < Areas; area++ )
		{
			var data = files[area];
			var count = starts[area + 1] - starts[area];
			var all = count == 0 ? 0 : (long)BitConverter.ToUInt32( data, 0 );
			for ( var i = 0; i < count; i++ )
			{
				var at = 16 + i * 32;
				var index = starts[area] + i;
				nodes[index] = new( BitConverter.ToInt16( data, at + 20 ) / 8f, BitConverter.ToInt16( data, at + 22 ) / 8f, BitConverter.ToInt16( data, at + 24 ) / 64f );
				first[index] = links.Count;
				// Anything but zero is somewhere to park, a taxi rank or the like
				if ( data[at + 26] != 0 ) continue;
				int from = BitConverter.ToUInt16( data, at + 18 ), many = data[at + 30] & 15;
				for ( var k = 0; k < many; k++ )
				{
					var link = 16 + all * 32 + (from + k) * 8L;
					if ( link + 8 > data.Length ) break;
					int to = BitConverter.ToUInt16( data, (int)link ), node = BitConverter.ToUInt16( data, (int)link + 2 ), lanes = data[link + 5];
					if ( to >= Areas || node >= starts[to + 1] - starts[to] ) continue;
					links.Add( new( starts[to] + node, (byte)(lanes & 7), (byte)(lanes >> 3 & 7), (byte)(lanes >> 6) ) );
				}
			}
		}
		first[nodes.Length] = links.Count;
		return new RoadMap { Nodes = nodes, First = first, Links = [.. links] }.Sorted();
	}

	// ---- GTA V

	/// <summary>GTA V's areas are 512 metres, 32 to a side.</summary>
	public const int StateAreas = 32 * 32;

	/// <summary>Reads GTA V's node files, of which there's one for each area that has any.</summary>
	/// <param name="read">Gets one by its number, or null.</param>
	public static RoadMap ReadState( Func<int, RageResource> read )
	{
		const int nodeSize = 40, linkSize = 8;
		var files = new (byte[] Nodes, byte[] Links)[StateAreas];
		var starts = new int[StateAreas + 1];
		for ( var area = 0; area < StateAreas; area++ )
		{
			using var r = read( area );
			if ( r is not null )
			{
				// Those for people on foot come after the ones for cars, and all of these have links to each other
				int count = (int)Math.Min( r.U32( r.Root + 0x18, "road nodes" ), 65535 ), many = (int)Math.Min( r.U32( r.Root + 0x30, "road links" ), 65535 );
				if ( count > 0 ) files[area] = (r.Slice( r.U32( r.Root + 0x10, "road nodes" ), count * nodeSize, "road nodes" ).ToArray(), many == 0 ? [] : r.Slice( r.U32( r.Root + 0x28, "road links" ), many * linkSize, "road links" ).ToArray());
			}
			starts[area + 1] = starts[area] + (files[area].Nodes?.Length ?? 0) / nodeSize;
		}
		var nodes = new RVec3[starts[StateAreas]];
		var first = new int[nodes.Length + 1];
		var links = new List<RoadLink>();
		// What a node is for, if it isn't just a road: where cars park, people cross, or boats go
		bool Road( int area, int node )
		{
			var one = files[area].Nodes.AsSpan( node * nodeSize, nodeSize );
			return one[33] >> 3 is not (2 or 10 or 14 or 18) && (one[32] & 128) == 0;
		}
		var paved = new bool[nodes.Length];
		for ( var area = 0; area < StateAreas; area++ )
		{
			var count = starts[area + 1] - starts[area];
			for ( var i = 0; i < count; i++ )
			{
				var one = files[area].Nodes.AsSpan( i * nodeSize, nodeSize );
				var index = starts[area] + i;
				nodes[index] = new( BitConverter.ToInt16( one[28..] ) / 4f, BitConverter.ToInt16( one[30..] ) / 4f, BitConverter.ToInt16( one[34..] ) / 32f );
				first[index] = links.Count;
				paved[index] = (one[32] & 8) == 0;
				if ( !Road( area, i ) ) continue;
				int from = BitConverter.ToUInt16( one[26..] ), many = one[37] >> 3;
				for ( var k = 0; k < many && (from + k + 1) * linkSize <= files[area].Links.Length; k++ )
				{
					var link = files[area].Links.AsSpan( (from + k) * linkSize, linkSize );
					int to = BitConverter.ToUInt16( link ), node = BitConverter.ToUInt16( link[2..] );
					// The last mark is for ways that are only there to look things up by
					if ( to >= StateAreas || node >= starts[to + 1] - starts[to] || (link[6] & 1) != 0 || !Road( to, node ) ) continue;
					links.Add( new( starts[to] + node, (byte)(link[6] >> 5 & 7), (byte)(link[6] >> 2 & 7), 0 ) );
				}
			}
		}
		first[nodes.Length] = links.Count;
		return new RoadMap { Nodes = nodes, First = first, Links = [.. links], Paved = x => paved[x] }.Sorted();
	}

	// ---- Red Dead Redemption

	/// <summary>Cuts Red Dead Redemption's roads into nodes, and joins them where they meet.</summary>
	/// <param name="curves">The points of each, some metres apart, and whether it's a road rather than a trail.</param>
	public static RoadMap Join( IReadOnlyList<(RVec3[] Points, bool Road)> curves )
	{
		const float close = 9;
		var nodes = new List<RVec3>();
		var ways = new List<List<(int To, byte Lanes)>>();
		var road = new List<bool>();
		var curveOf = new List<int>();
		var near = new Dictionary<(int, int), List<int>>();
		(int, int) Key( RVec3 v ) => ((int)MathF.Floor( v.X / close ), (int)MathF.Floor( v.Z / close ));
		void Tie( int a, int b )
		{
			if ( a == b || ways[a].Any( x => x.To == b ) ) return;
			ways[a].Add( (b, 1) );
			ways[b].Add( (a, 1) );
		}
		for ( var c = 0; c < curves.Count; c++ )
		{
			var (points, paved) = curves[c];
			for ( var i = 0; i < points.Length; i++ )
			{
				nodes.Add( points[i] );
				ways.Add( [] );
				road.Add( paved );
				curveOf.Add( c );
				var key = Key( points[i] );
				if ( !near.TryGetValue( key, out var list ) ) near[key] = list = [];
				list.Add( nodes.Count - 1 );
				if ( i > 0 ) Tie( nodes.Count - 2, nodes.Count - 1 );
			}
		}

		// The closest pair of each two curves is where they meet, wherever along them that is
		var meets = new Dictionary<(int, int, int), (int A, int B, float Far)>();
		for ( var a = 0; a < nodes.Count; a++ )
		{
			var (x, z) = Key( nodes[a] );
			for ( var dx = -1; dx <= 1; dx++ )
				for ( var dz = -1; dz <= 1; dz++ )
					if ( near.TryGetValue( (x + dx, z + dz), out var list ) )
						foreach ( var b in list )
						{
							if ( b <= a || curveOf[a] == curveOf[b] || MathF.Abs( nodes[a].Y - nodes[b].Y ) > 3 ) continue;
							var off = nodes[a] - nodes[b];
							var far = off.X * off.X + off.Z * off.Z;
							if ( far > close * close ) continue;
							// Two that cross twice do so in different places
							var key = (Math.Min( curveOf[a], curveOf[b] ), Math.Max( curveOf[a], curveOf[b] ), (int)MathF.Floor( nodes[a].X / 40 ) * 1000 + (int)MathF.Floor( nodes[a].Z / 40 ));
							if ( !meets.TryGetValue( key, out var best ) || far < best.Far ) meets[key] = (a, b, far);
						}
		}
		// There the two become one node. One that ends there comes to the other, which carries on as it was.
		var same = new int[nodes.Count];
		for ( var i = 0; i < same.Length; i++ ) same[i] = i;
		int One( int x ) { while ( same[x] != x ) x = same[x] = same[same[x]]; return x; }
		foreach ( var (a, b, _) in meets.Values.OrderBy( x => x.Far ) )
		{
			int p = One( a ), q = One( b );
			if ( p == q ) continue;
			if ( ways[p].Count < ways[q].Count ) (p, q) = (q, p);
			if ( ways[p].Count == ways[q].Count ) nodes[p] = (nodes[p] + nodes[q]) * 0.5f;
			same[q] = p;
			ways[p].AddRange( ways[q] );
			ways[q].Clear();
		}

		var first = new int[nodes.Count + 1];
		var links = new List<RoadLink>();
		for ( var i = 0; i < nodes.Count; i++ )
		{
			first[i] = links.Count;
			foreach ( var (to, lanes) in ways[i].Select( x => (To: One( x.To ), x.Lanes) ).DistinctBy( x => x.To ) ) if ( to != i ) links.Add( new( to, lanes, lanes, 0 ) );
		}
		first[nodes.Count] = links.Count;
		bool[] paving = [.. road];
		return new RoadMap { Nodes = [.. nodes], First = first, Links = [.. links], LaneWidth = 3.4f, UpIsY = true, Paved = x => paving[x] }.Sorted();
	}
}

/// <summary>Reads the curves Red Dead Redemption's people drive, ride and find their way along, out of its sectors.</summary>
internal static class RdrCurves
{
	/// <summary>Where in a sector each kind of curve is listed.</summary>
	const uint Roads = 0x30, Trails = 0x34;

	/// <param name="resource">swaicurves.wsi.</param>
	/// <param name="apart">Metres between the points to give.</param>
	public static List<(RVec3[] Points, bool Road)> Read( RageResource resource, float apart )
	{
		var result = new List<(RVec3[], bool)>();
		var seen = new HashSet<uint>();
		void Sector( uint at, int depth )
		{
			if ( at == 0 || depth > 6 || !seen.Add( at ) || resource.Available( at ) < 0x200 ) return;
			foreach ( var kind in new[] { Roads, Trails } )
				if ( resource.U32( at + kind ) is var list and not 0 ) List( list, kind == Roads );
			// A sector's own sectors, if it has any
			var group = resource.U32( at + 0xF0 );
			if ( group == 0 || resource.Available( group ) < 8 ) return;
			uint items = resource.U32( group ), count = resource.U16( group + 4 );
			for ( uint i = 0; i < count && items != 0 && resource.Available( items ) >= (i + 1) * 4; i++ ) Sector( resource.U32( items + i * 4 ), depth + 1 );
		}

		void List( uint at, bool road )
		{
			if ( resource.Available( at ) < 0x28 ) return;
			uint items = resource.U32( at + 0x20 ), count = resource.U16( at + 0x24 );
			for ( uint i = 0; i < count && items != 0 && resource.Available( items ) >= (i + 1) * 80; i++ )
			{
				var curve = items + i * 80;
				uint points = resource.U32( curve + 4 ), knots = resource.U32( curve + 0xC ), knotCount = resource.U32( curve + 0x10 ), shape = resource.U32( curve + 0x1C );
				int many = (int)(shape & 0xffff) + 1, degree = (int)(shape >> 24);
				if ( points == 0 || knots == 0 || degree is < 1 or > 5 || many <= degree || knotCount != many + degree + 1 ) continue;
				var control = new RVec3[many];
				for ( uint k = 0; k < many; k++ ) control[k] = resource.Vec3( points + k * 16, "road point" );
				var turns = new float[knotCount];
				for ( uint k = 0; k < knotCount; k++ ) turns[k] = resource.F32( knots + k * 4, "road knot" );
				if ( Spline( control, turns, degree, apart ) is { Length: > 1 } made ) result.Add( (made, road) );
			}
		}
		Sector( resource.Root, 0 );
		return result;
	}

	/// <summary>Points along a B-spline, about so many metres from each other.</summary>
	internal static RVec3[] Spline( RVec3[] control, float[] knots, int degree, float apart )
	{
		float from = knots[degree], to = knots[^(degree + 1)];
		if ( !(to > from) ) return [];
		// Finely first, then every so many metres of that
		var fine = Math.Clamp( control.Length * 12, 24, 4000 );
		var line = new List<RVec3>();
		var last = At( from );
		line.Add( last );
		var gone = 0f;
		for ( var i = 1; i <= fine; i++ )
		{
			var next = At( from + (to - from) * i / fine );
			gone += MathF.Sqrt( (next - last).LengthSquared );
			last = next;
			if ( gone < apart && i < fine ) continue;
			// Whatever's left at the end goes with what came before it
			if ( i == fine && gone < apart * 0.4f && line.Count > 1 ) line[^1] = next; else line.Add( next );
			gone = 0;
		}
		return [.. line];

		RVec3 At( float t )
		{
			var span = degree;
			while ( span < control.Length - 1 && t >= knots[span + 1] ) span++;
			var d = new RVec3[degree + 1];
			for ( var i = 0; i <= degree; i++ ) d[i] = control[span - degree + i];
			for ( var r = 1; r <= degree; r++ )
				for ( var i = degree; i >= r; i-- )
				{
					float a = knots[i + span - degree], b = knots[i + 1 + span - r];
					var share = b > a ? (t - a) / (b - a) : 0;
					d[i] = d[i - 1] * (1 - share) + d[i] * share;
				}
			return d[degree];
		}
	}
}
