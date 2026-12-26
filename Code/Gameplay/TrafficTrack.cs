using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The way somebody is driving or riding: down the middle of their lane, round the corners, and on to wherever the roads
/// lead. Made up as they go, a stretch ahead of them at a time.
/// </summary>
internal sealed class TrafficTrack
{
	/// <param name="At">How far along the way it is, in inches.</param>
	/// <param name="Limit">How fast the bend there can be taken, in inches a second.</param>
	public readonly record struct Point( Vector3 Place, float At, float Limit );

	const float Inch = RageAxes.InchesPerMetre;
	/// <summary>How hard a bend can push somebody sideways before it's uncomfortable, in inches a second squared.</summary>
	const float Comfort = 2.6f * Inch;

	readonly RoadMap map;
	readonly RageAxes axes;
	readonly bool roadsOnly;
	readonly Func<float> random;
	readonly List<Point> points = [];
	/// <summary>Where it stops for traffic lights, and which of the two sets of them.</summary>
	readonly List<(float At, byte Set)> lights = [];
	int from, at, link, lane;
	/// <summary>How far past the start of the link they're on the points already reach.</summary>
	float done;

	public float End => points.Count == 0 ? 0 : points[^1].At;
	public float Start => points.Count == 0 ? 0 : points[0].At;
	public IReadOnlyList<Point> Points => points;
	/// <summary>Nowhere left to go.</summary>
	public bool Over { get; private set; }
	/// <summary>How many lanes there are its way.</summary>
	public int Lanes => map.Links[link].Out;
	public bool OneWay => map.Links[link].Back == 0;

	/// <param name="link">Which of the map's links to start on, from a node.</param>
	/// <param name="roadsOnly">Whether it can't use trails.</param>
	/// <param name="random">Numbers from 0 to 1 to choose the way by.</param>
	public TrafficTrack( RoadMap map, RageAxes axes, int from, int link, int lane, bool roadsOnly, Func<float> random )
	{
		(this.map, this.axes, this.from, this.link, this.lane, this.roadsOnly) = (map, axes, from, link, Math.Clamp( lane, 0, Math.Max( 0, map.Links[link].Out - 1 ) ), roadsOnly);
		this.random = random;
		at = map.Links[link].To;
		Add( Lane( from, link, this.lane, 0 ) );
	}

	Vector3 Place( int node ) => ModelFactory.ToVector( axes.Position( map.Nodes[node] ) );

	/// <summary>A place on a lane, by how far along its link that is, from 0 to 1.</summary>
	Vector3 Lane( int from, int link, int lane, float share )
	{
		var (a, b) = (Place( from ), Place( map.Links[link].To ));
		var way = (b - a).WithZ( 0 ).Normal;
		return Vector3.Lerp( a, b, share ) + new Vector3( way.y, -way.x, 0 ) * (map.Aside( map.Links[link], lane ) * Inch);
	}

	void Add( Vector3 place )
	{
		if ( points.Count == 0 ) { points.Add( new( place, 0, float.MaxValue ) ); return; }
		var step = place.Distance( points[^1].Place );
		if ( step > 1 ) points.Add( new( place, points[^1].At + step, float.MaxValue ) );
	}

	/// <summary>Works out the way for at least this much further.</summary>
	public void Extend( float to )
	{
		for ( var turns = 0; End < to && !Over && turns < 40; turns++ ) Go();
	}

	void Go()
	{
		var first = Math.Max( 1, points.Count - 8 );
		Lead();
		Smooth( first );
	}

	/// <summary>
	/// Takes the corners off the newest part of it, as nodes can be so close together that there's no room to turn between
	/// them, and works out how fast each place on it can be taken.
	/// </summary>
	void Smooth( int first )
	{
		for ( var pass = 0; pass < 8; pass++ )
			for ( var i = first; i + 1 < points.Count; i++ )
			{
				Vector3 a = points[i].Place - points[i - 1].Place, b = points[i + 1].Place - points[i].Place;
				if ( a.WithZ( 0 ).Normal.Dot( b.WithZ( 0 ).Normal ) < 0.94f ) points[i] = points[i] with { Place = points[i - 1].Place * 0.25f + points[i].Place * 0.5f + points[i + 1].Place * 0.25f };
			}
		for ( var i = first; i < points.Count; i++ )
		{
			var step = points[i].Place.Distance( points[i - 1].Place );
			var moved = points[i - 1].At + step - points[i].At;
			if ( moved != 0 ) for ( var k = 0; k < lights.Count; k++ ) if ( MathF.Abs( lights[k].At - points[i].At ) < 0.5f ) lights[k] = (points[i].At + moved, lights[k].Set);
			points[i] = points[i] with { At = points[i].At + moved };
		}
		for ( var i = first; i + 1 < points.Count; i++ )
		{
			Vector3 a = (points[i].Place - points[i - 1].Place).WithZ( 0 ), b = (points[i + 1].Place - points[i].Place).WithZ( 0 );
			var bend = MathF.Acos( Math.Clamp( a.Normal.Dot( b.Normal ), -1, 1 ) );
			points[i] = points[i] with { Limit = bend < 0.02f ? float.MaxValue : MathF.Max( 70, MathF.Sqrt( Comfort * (a.Length + b.Length) * 0.5f / bend ) ) };
		}
	}

	void Lead()
	{
		var here = map.Links[link];
		Vector3 a = Lane( from, link, lane, 0 ), b = Lane( from, link, lane, 1 );
		var length = Math.Max( 1, a.Distance( b ) );
		var way = (b - a) / length;

		var next = Next();
		if ( next < 0 )
		{
			Straight( a, way, length );
			Over = true;
			return;
		}
		var on = map.Links[next];
		var there = (Place( on.To ) - Place( at )).WithZ( 0 ).Normal;
		// To the right from the lane furthest right, to the left from the one nearest the middle
		var turn = way.WithZ( 0 ).Normal is var flat ? flat.x * there.y - flat.y * there.x : 0;
		var into = turn < -0.5f ? on.Out - 1 : turn > 0.5f ? 0 : Math.Min( lane, on.Out - 1 );
		Vector3 c = Lane( at, next, into, 0 ), d = Lane( at, next, into, 1 );
		var after = Math.Max( 1, c.Distance( d ) );
		var ahead = (d - c) / after;

		// Junctions are wide, and nodes along a road only a bend in it
		var room = (map.Degree( at ) > 2 ? 9 : 5) * Inch;
		float before = Math.Min( room, length * 0.48f ), beyond = Math.Min( room, after * 0.48f );
		// A change of lane between two stretches of the same road takes longer than a bend
		var aside = Math.Abs( (c - b).WithZ( 0 ).Dot( new Vector3( way.y, -way.x, 0 ) ) );
		if ( map.Degree( at ) <= 2 && aside > 20 ) (before, beyond) = (Math.Min( aside * 3, length * 0.48f ), Math.Min( aside * 3, after * 0.48f ));
		// Round a corner, it's where the two lanes cross that counts. On a wide road that can be well before the junction's
		// middle, or past it.
		if ( MathF.Abs( turn ) > 0.25f )
		{
			var off = (c - a).WithZ( 0 );
			float s = (off.x * ahead.y - off.y * ahead.x) / (way.x * ahead.y - way.y * ahead.x), u = (off.x * way.y - off.y * way.x) / (way.x * ahead.y - way.y * ahead.x);
			var round = Math.Min( room, Math.Min( Math.Max( 40, s - done ) * 0.8f, Math.Max( 40, after - u ) * 0.6f ) );
			if ( s > done + round * 0.5f && s < length + 1000 && u > -1000 && u < after * 0.7f ) (before, beyond) = (length - s + round, u + round);
		}
		Straight( a, way, length - before );
		if ( here.Light > 0 ) lights.Add( (End, here.Light) );

		Vector3 p = a + way * (length - before), q = c + ahead * beyond;
		var span = p.Distance( q );
		var steps = Math.Clamp( (int)(span / (1.8f * Inch)), 2, 14 );
		var pull = span * 0.4f;
		for ( var i = 1; i <= steps; i++ )
		{
			var t = i / (float)steps;
			var u = 1 - t;
			Add( p * (u * u * u) + (p + way * pull) * (3 * u * u * t) + (q - ahead * pull) * (3 * u * t * t) + q * (t * t * t) );
		}
		(from, link, at, lane, done) = (at, next, on.To, into, beyond);
	}

	void Straight( Vector3 a, Vector3 way, float to )
	{
		const float step = 4 * Inch;
		for ( var x = done + step; x < to - step * 0.5f; x += step ) Add( a + way * x );
		if ( to > done ) Add( a + way * to );
		done = 0;
	}

	int Next()
	{
		var next = -1;
		for ( var tries = 0; tries < 6; tries++ )
		{
			next = map.Next( from, at, random() );
			if ( next < 0 || !roadsOnly || map.Paved( map.Links[next].To ) ) break;
		}
		return next;
	}

	/// <summary>Lets go of what's behind.</summary>
	public void Forget( float before )
	{
		var count = 0;
		while ( count + 2 < points.Count && points[count + 1].At < before ) count++;
		if ( count > 12 ) points.RemoveRange( 0, count );
		lights.RemoveAll( x => x.At < before );
	}

	/// <summary>Where it is so far along, and which way it's heading there.</summary>
	public (Vector3 Place, Vector3 Way) At( float along )
	{
		if ( points.Count < 2 ) return (points.Count == 0 ? default : points[0].Place, Vector3.Forward);
		var i = Index( along );
		Point a = points[i], b = points[i + 1];
		var way = (b.Place - a.Place).Normal;
		// Straight on past either end
		return (a.Place + way * (along - a.At), way);
	}

	int Index( float along )
	{
		int low = 0, high = points.Count - 2;
		while ( low < high )
		{
			var middle = (low + high + 1) / 2;
			if ( points[middle].At <= along ) low = middle; else high = middle - 1;
		}
		return low;
	}

	/// <summary>How far along the closest place on it is, near where that was last.</summary>
	public float Nearest( Vector3 place, float last )
	{
		var (best, off) = (last, float.MaxValue);
		for ( var i = Math.Max( 0, Index( last - 200 ) ); i + 1 < points.Count && points[i].At < last + 900; i++ )
		{
			Point a = points[i], b = points[i + 1];
			var line = (b.Place - a.Place).WithZ( 0 );
			var length = Math.Max( 1, line.Length );
			var along = Math.Clamp( (place - a.Place).WithZ( 0 ).Dot( line / length ), 0, length );
			var away = (a.Place + line / length * along - place).WithZ( 0 ).Length;
			if ( away < off ) (best, off) = (a.At + along * (b.At - a.At) / length, away);
		}
		return best;
	}

	/// <summary>The fastest something can be going now to make every bend and red light ahead.</summary>
	/// <param name="brakes">How hard it slows down, in inches a second squared.</param>
	/// <param name="red">Whether a set of lights is telling it to stop.</param>
	public float Allows( float along, float most, float brakes, Func<byte, bool> red )
	{
		var reach = most * most / (2 * brakes) + 100;
		for ( var i = Index( along ); i < points.Count && points[i].At < along + reach; i++ )
		{
			var (_, at, limit) = points[i];
			if ( limit < most ) most = Math.Min( most, MathF.Sqrt( limit * limit + 2 * brakes * Math.Max( 0, at - along ) ) );
		}
		foreach ( var (at, set) in lights )
			if ( at > along - 10 && at < along + reach && red( set ) ) most = Math.Min( most, MathF.Sqrt( 2 * brakes * Math.Max( 0, at - along - 20 ) ) );
		if ( Over ) most = Math.Min( most, MathF.Sqrt( 2 * brakes * Math.Max( 0, End - along - 40 ) ) );
		return most;
	}
}
