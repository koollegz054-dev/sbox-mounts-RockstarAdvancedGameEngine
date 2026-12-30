using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The roads of the map that's open and the ground people can walk on, for everyone who has to find their way: the traffic,
/// missions, and whoever is after somebody. They're only read once, and go with the map.
/// </summary>
internal sealed class Streets( RageGameMount host )
{
	RoadMap roads;
	WalkMap walks;
	bool bringing;
	RVec3 brought = new( 1e9f, 0, 0 );
	/// <summary>How many are being told the way right now. It's slow, and there are only so many processors.</summary>
	int asking;

	/// <summary>Reads them, if nobody has yet. Off the main thread.</summary>
	public RoadMap Roads { get { lock ( this ) return roads ??= host.ReadRoads(); } }
	public WalkMap Walks { get { lock ( this ) return walks ??= host.OpenWalks(); } }
	/// <summary>Whether somebody can be told the way without having to wait.</summary>
	public bool Free => asking < 2;

	Vector3 There( RVec3 metres ) => ModelFactory.ToVector( host.Axes.Position( metres ) );
	RVec3 Metres( Vector3 place ) => host.Axes.FromPosition( new( place.x, place.y, place.z ) );

	/// <summary>Reads where people can walk around a place, before anybody needs to.</summary>
	public void Bring( Vector3 place )
	{
		var here = Metres( place );
		if ( bringing || (here - brought).LengthSquared < 900 ) return;
		(bringing, brought) = (true, here);
		_ = Read();
		async Task Read()
		{
			try { await GameTask.RunInThreadAsync( () => host.Try( "where people walk", () => { Walks.Bring( here, 130 ); return true; } ) ); }
			finally { bringing = false; }
		}
	}

	/// <summary>The way on foot, as places to walk between, or null if there isn't one. For somebody who doesn't mind the traffic.</summary>
	public async Task<List<Vector3>> Walk( Vector3 from, Vector3 to )
	{
		asking++;
		try
		{
			return await GameTask.RunInThreadAsync( () => host.Try( "finding the way", () =>
			{
				var (a, b) = (Metres( from ), Metres( to ));
				// Nobody may have been around here yet
				Walks.Bring( (a + b) * 0.5f, Math.Min( 130, MathF.Sqrt( (a - b).LengthSquared ) * 0.5f + 25 ) );
				if ( Near( ref a, 2.5f ) is not { } start || Near( ref b, 3.5f ) is not { } end ) return null;
				var way = Walks.Route( a, start, b, end, ( tile, piece ) => tile.Pieces[piece].Kind == 1 ? 1 : 1.2f, 3000 );
				// From beside it they have to get onto it first
				return way?.Select( There ).Skip( (a - Metres( from )).LengthSquared > 0.1f ? 0 : 1 ).ToList();
			} ) );
		}
		finally { asking--; }
	}

	/// <summary>The ground at a place, or a step or two beside it, for whoever stands somewhere nobody was meant to.</summary>
	(int Square, int Piece)? Near( ref RVec3 place, float within )
	{
		if ( Walks.At( place, within ) is { } right ) return right;
		for ( var reach = 0.7f; reach < 3; reach += 0.7f )
			for ( var i = 0; i < 8; i++ )
			{
				var off = Metres( There( place ) + Rotation.FromYaw( i * 45 ).Forward * reach * RageAxes.InchesPerMetre );
				if ( Walks.At( off, within ) is not { } found ) continue;
				place = off;
				return found;
			}
		return null;
	}

	/// <summary>The way along the roads, or null.</summary>
	/// <param name="ahead">Which way they're going already.</param>
	public async Task<RoadRoute> Drive( Vector3 from, Vector3 ahead, Vector3 to )
	{
		asking++;
		try
		{
			return await GameTask.RunInThreadAsync( () => host.Try( "finding the way", () =>
				RoadRoute.Find( Roads, Metres( from ), Roads.Flat( host.Axes.FromDirection( new( ahead.x, ahead.y, 0 ) ) ), Metres( to ) ) ) );
		}
		finally { asking--; }
	}

	/// <summary>Follows somebody along a way of <see cref="Drive"/>, in s&amp;box's own terms.</summary>
	/// <param name="rest">What's still ahead of them, in metres.</param>
	/// <returns>How many metres they are from it.</returns>
	public float Follow( RoadRoute route, Vector3 from, List<(float X, float Y)> rest )
	{
		var (x, y) = roads.Flat( Metres( from ) );
		return route.Follow( x, y, rest );
	}

	/// <summary>Where the road is so many metres along such a way.</summary>
	public Vector3 On( RoadRoute route, float metres ) { var (x, y, high) = route.At( metres ); return There( roads.Place( x, y, high ) ); }

	/// <summary>A point of such a way, at a height.</summary>
	public Vector3 Point( (float X, float Y) at, float height )
	{
		var there = There( roads.Place( at.X, at.Y, 0 ) );
		return there.WithZ( height );
	}

	/// <summary>Places on the roads that are that many metres away, and which way the traffic goes there. Closest to the middle of that first.</summary>
	public List<(Vector3 Place, float Yaw)> Around( Vector3 place, float from, float to )
	{
		var here = Metres( place );
		var found = new List<(Vector3, float)>();
		foreach ( var node in Roads.Around( here, from, to ) )
		{
			if ( !roads.Connected[node] ) continue;
			foreach ( var link in roads.From( node ) )
			{
				if ( link.Out == 0 ) continue;
				var (a, b) = (There( roads.Nodes[node] ), There( roads.Nodes[link.To] ));
				var way = (b - a).WithZ( 0 );
				if ( way.Length < 4 * RageAxes.InchesPerMetre ) continue;
				// In the lane that goes that way
				var side = Rotation.FromYaw( -90 ) * way.Normal * roads.Aside( link, 0 ) * RageAxes.InchesPerMetre;
				found.Add( (a + way * 0.2f + side, MathF.Atan2( way.y, way.x ).RadianToDegree()) );
				break;
			}
		}
		return found;
	}
}
