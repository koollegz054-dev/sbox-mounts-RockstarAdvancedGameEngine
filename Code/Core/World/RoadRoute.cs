using System;
using System.Collections.Generic;

namespace RageMounts.Core.World;

/// <summary>The way along the roads to somewhere, as GTA IV draws it on its map: the shortest that's allowed, so never against the traffic.</summary>
internal sealed class RoadRoute
{
	/// <summary>Metres around a place that its roads are looked for in, one after the other.</summary>
	static readonly float[] Near = [18, 45, 120, 400];

	/// <summary>Where it goes, in metres across the ground. It ends at the destination itself.</summary>
	public IReadOnlyList<(float X, float Y)> Points { get; private init; } = [];
	/// <summary>How many metres of it are left from each of those, and how high up they are.</summary>
	readonly float[] left, high;
	int at;
	/// <summary>How many metres along it <see cref="Follow"/> last found somebody.</summary>
	public float Gone { get; private set; }

	RoadRoute( List<(float X, float Y)> points, List<float> heights )
	{
		Points = points;
		high = [.. heights];
		left = new float[points.Count];
		for ( var i = points.Count - 2; i >= 0; i-- ) left[i] = left[i + 1] + Away( points[i], points[i + 1] );
	}

	static float Away( (float X, float Y) a, (float X, float Y) b ) => MathF.Sqrt( (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) );

	/// <summary>Finds the way from one place to another, or null if there's none. Takes a few milliseconds, on any thread.</summary>
	/// <param name="ahead">Which way they're going, so it doesn't start by turning round. Zero if that's no matter.</param>
	public static RoadRoute Find( RoadMap map, RVec3 from, (float X, float Y) ahead, RVec3 to )
	{
		var goals = new HashSet<int>( Ends( map, to ) );
		if ( goals.Count == 0 ) return null;
		var (fx, fy) = map.Flat( from );
		var (tx, ty) = map.Flat( to );
		var length = MathF.Sqrt( ahead.X * ahead.X + ahead.Y * ahead.Y );
		var cost = new Dictionary<int, float>();
		var came = new Dictionary<int, int>();
		var next = new PriorityQueue<int, float>();
		float Left( int node ) { var (x, y) = map.Flat( map.Nodes[node] ); return Away( (x, y), (tx, ty) ); }
		foreach ( var node in Ends( map, from ) )
		{
			var (x, y) = map.Flat( map.Nodes[node] );
			var away = Away( (x, y), (fx, fy) );
			// One that's behind costs as much as turning round would
			var behind = length > 0.01f && away > 1 && ((x - fx) * ahead.X + (y - fy) * ahead.Y) / (away * length) < -0.1f ? 60 : 0;
			// Neither is a road on another level of a bridge the one they're on
			var over = MathF.Max( 0, MathF.Abs( map.High( map.Nodes[node] ) - map.High( from ) ) - 3 ) * 20;
			var costs = away * 1.5f + behind + over;
			cost[node] = costs;
			next.Enqueue( node, costs + Left( node ) );
		}
		var done = new HashSet<int>();
		while ( next.TryDequeue( out var node, out _ ) )
		{
			if ( !done.Add( node ) ) continue;
			if ( goals.Contains( node ) )
			{
				var points = new List<(float, float)> { (tx, ty) };
				var heights = new List<float> { map.High( map.Nodes[node] ) };
				for ( var i = node; ; i = came[i] )
				{
					points.Add( map.Flat( map.Nodes[i] ) );
					heights.Add( map.High( map.Nodes[i] ) );
					if ( !came.ContainsKey( i ) ) break;
				}
				points.Reverse();
				heights.Reverse();
				return new( points, heights );
			}
			foreach ( var link in map.From( node ) )
			{
				if ( link.Out == 0 || done.Contains( link.To ) ) continue;
				var costs = cost[node] + Away( map.Flat( map.Nodes[node] ), map.Flat( map.Nodes[link.To] ) );
				if ( cost.TryGetValue( link.To, out var known ) && known <= costs ) continue;
				(cost[link.To], came[link.To]) = (costs, node);
				next.Enqueue( link.To, costs + Left( link.To ) );
			}
		}
		return null;
	}

	/// <summary>Metres above or below a place that a street can be and still be the one it's on, and not on a bridge over it.</summary>
	const float Level = 5;

	/// <summary>The nodes closest to a place that are part of the streets, and on the same level as it if there are any.</summary>
	static List<int> Ends( RoadMap map, RVec3 place ) => Ends( map, place, true ) is { Count: > 0 } same ? same : Ends( map, place, false );

	static List<int> Ends( RoadMap map, RVec3 place, bool level )
	{
		var (x, y) = map.Flat( place );
		foreach ( var reach in level ? Near.AsSpan( 0, 3 ) : Near )
		{
			var found = map.Around( place, 0, reach );
			found.RemoveAll( node => !map.Connected[node] || map.Degree( node ) == 0 || level && MathF.Abs( map.High( map.Nodes[node] ) - map.High( place ) ) > Level );
			if ( found.Count == 0 ) continue;
			found.Sort( ( a, b ) => Away( map.Flat( map.Nodes[a] ), (x, y) ).CompareTo( Away( map.Flat( map.Nodes[b] ), (x, y) ) ) );
			return found.GetRange( 0, Math.Min( found.Count, 6 ) );
		}
		return [];
	}

	/// <summary>Follows somebody along it.</summary>
	/// <param name="rest">What's still ahead of them, starting where they are.</param>
	/// <returns>How many metres they are from it. More than a street's width means they've gone another way.</returns>
	public float Follow( float x, float y, List<(float X, float Y)> rest )
	{
		var (best, away) = (at, float.MaxValue);
		(float X, float Y) on = (x, y);
		// Only a bit at a time, or a route that passes a place twice would be cut short
		var ahead = 0f;
		for ( var i = at; i + 1 < Points.Count && ahead < 140; i++ )
		{
			var (a, b) = (Points[i], Points[i + 1]);
			var (dx, dy) = (b.X - a.X, b.Y - a.Y);
			var share = Math.Clamp( ((x - a.X) * dx + (y - a.Y) * dy) / MathF.Max( 0.001f, dx * dx + dy * dy ), 0, 1 );
			var here = (a.X + dx * share, a.Y + dy * share);
			var off = Away( here, (x, y) );
			if ( off < away - 0.05f ) (best, away, on) = (i, off, here);
			ahead += MathF.Sqrt( dx * dx + dy * dy );
		}
		at = best;
		Gone = left.Length == 0 ? 0 : left[0] - left[best] + Away( Points[best], on );
		rest.Clear();
		rest.Add( on );
		for ( var i = at + 1; i < Points.Count; i++ ) rest.Add( Points[i] );
		return Points.Count < 2 ? 0 : away;
	}

	/// <summary>The place that's so many metres along it, and how high up that is.</summary>
	public (float X, float Y, float High) At( float metres )
	{
		for ( var i = 0; i + 1 < Points.Count; i++ )
		{
			var length = left[i] - left[i + 1];
			if ( metres > length && i + 2 < Points.Count ) { metres -= length; continue; }
			var t = Math.Clamp( metres / MathF.Max( 0.01f, length ), 0, 1 );
			var (a, b) = (Points[i], Points[i + 1]);
			return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, high[i] + (high[i + 1] - high[i]) * t);
		}
		return (0, 0, 0);
	}

	/// <summary>How many metres it is from the start to the end.</summary>
	public float Length => left.Length > 0 ? left[0] : 0;
}
