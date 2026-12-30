using System.Text;
using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.World;

/// <summary>Checks for cutscenes that play on the map itself, where they happen.</summary>
static class StagingChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "The map is right from everywhere a scene is seen", Angles ),
		( "What a scene leaves out is found on the map, with all it's made of", Leaving ),
		( "An episode's own streets take the place of the city's", Episodes ),
		( "Parts of the city an episode changes replace the old ones", Areas ),
		( "The camera's next places are known ahead of time", Path ),
		( "The places nobody else can be read from a scene", Boxes ),
		( "Half an arm doesn't come off when its helper bone points elsewhere", Arms )
	];

	static WorldKind Kind( string name, bool far = false ) => new() { Name = name, Hash = RageHash.Of( name ), Radius = 5, IsFar = far };
	static WorldNode Node( int kind, RVec3 at, float reach, float radius = 5 ) => new() { Kind = kind, Position = at, Middle = at, Rotation = RQuat.Identity, Scale = 1, Radius = radius, Reach = reach, Apart = true };

	static void Angles()
	{
		const WorldState yes = WorldState.Ready, no = WorldState.Missing;
		var map = new WorldMap
		{
			ZUp = true,
			Kinds = [Kind( "lod_block", true ), Kind( "house" ), Kind( "lamp" ), Kind( "shed" )],
			Nodes = (WorldNode[])[Node( 0, new( 200, 0, 0 ), 900, 40 ) with { Split = 100, First = 1, Count = 1 }, Node( 1, new( 200, 0, 0 ), 100 ), Node( 2, new( -40, 0, 0 ), 50 ), Node( 3, new( 5000, 0, 0 ), 60 )],
			Roots = [0, 2, 3],
			// A wall that hides the lamp from the first place, but not from the other
			Walls = [new( new( -20, 0, 0 ), new( 1, 30, 30 ), 0, 1 )]
		}.Sorted();
		string See( WorldLook look, WorldState[] states, params RVec3[] also )
		{
			look.Look( default, new( 1, 0, 0 ), 1, states, also: also );
			return string.Join( " ", look.Shown.Select( x => map.Kinds[map.Nodes[x].Kind].Name ).Order() );
		}
		WorldState[] all = [yes, yes, yes, yes];
		Check.Equal( "lod_block", See( new( map ), all ) );
		// Close by from the second place, so it's in detail for both
		Check.Equal( "house", See( new( map ), all, new RVec3( 150, 0, 0 ) ) );
		Check.Equal( "lamp lod_block", See( new( map ), all, new RVec3( -30, 0, 0 ) ) );
		// However far apart they are, and nothing's there twice
		Check.Equal( "house lamp shed", See( new( map ), all, new RVec3( 150, 0, 0 ), new RVec3( -30, 0, 0 ), new RVec3( 5010, 0, 0 ), new RVec3( 151, 0, 0 ) ) );

		// Whether it's ready takes both into account: what's still simple, and what isn't there at all
		var look = new WorldLook( map );
		See( look, [yes, no, no, yes], new RVec3( 150, 0, 0 ), new RVec3( -30, 0, 0 ) );
		Check.Equal( (1, 1), (look.Late, look.Gaps) );
		See( look, [yes, no, WorldState.Hopeless, yes] );
		Check.Equal( (0, 0), (look.Late, look.Gaps) );
	}

	static void Leaving()
	{
		var map = new WorldMap
		{
			ZUp = true,
			// RDR1's props have no number of their own on its map
			Kinds = [Kind( "table" ), new() { Name = "p_gen_chair03x" }, Kind( "shop" ), Kind( "shelf" )],
			Nodes = (WorldNode[])[Node( 0, new( 10, 0, 0 ), 50 ), Node( 0, new( 14, 0, 0 ), 50 ), Node( 1, new( 10, 2, 0 ), 50 ), Node( 2, new( 20, 0, 0 ), 50 ) with { First = 4, Count = 2 }, Node( 3, new( 21, 0, 0 ), 50 ), Node( 3, new( 22, 0, 0 ), 50 ), Node( 0, new( 900, 0, 0 ), 50 )],
			Roots = [0, 1, 2, 3, 6]
		}.Sorted();
		var spot = new WorldSpot( map, default, 60 );
		string Take( string model, RVec3 at, float radius )
		{
			var found = new HashSet<int>();
			foreach ( var node in spot.At( RageHash.Of( model ), at, radius ) ) spot.Add( node, found );
			return string.Join( " ", found.Order() );
		}
		Check.Equal( "0", Take( "table", new( 10.2f, 0, 0 ), 1.5f ) );
		Check.Equal( "0 1", Take( "table", new( 12, 0, 0 ), 3 ) );
		Check.Equal( "2", Take( "p_gen_chair03x", new( 10, 2, 0.1f ), 0.5f ) );
		Check.Equal( "3 4 5", Take( "shop", new( 20, 0, 0 ), 1 ) );
		Check.Equal( "", Take( "sofa", new( 10, 0, 0 ), 5 ) );
		// Something else by the same name elsewhere isn't it
		Check.Equal( "", Take( "table", new( 900, 0, 0 ), 5 ) );
	}

	static void Episodes()
	{
		static Placement Put( string model, float x ) => new( RageHash.Of( model ), new( x, 0, 0 ), RQuat.Identity );
		var map = new WorldMap
		{
			ZUp = true,
			Kinds = [Kind( "road" ), Kind( "clubhouse" ), Kind( "bin" ), Kind( "lod_road", true ), Kind( "fence" )],
			Nodes = (WorldNode[])[Node( 0, new( 0, 0, 0 ), 50 ), Node( 1, new( 10, 0, 0 ), 50 ), Node( 2, new( 20, 0, 0 ), 50 ), Node( 2, new( 21, 0, 0 ), 50 ), Node( 3, new( 0, 0, 0 ), 50 ), Node( 4, new( 58, 0, 0 ), 50 )],
			Roots = [0, 1, 2, 3, 4, 5]
		}.Sorted();
		var club = RageHash.Of( "clubhouse" );
		var (lacks, extra) = new WorldSpot( map, default, 60 ).Compare( [Put( "road", 0.1f ), Put( "clubhouse", 10 ), Put( "bin", 20 ), Put( "bar", 11 )], x => x == club, x => MathF.Abs( x.Middle.X ) < 50 );
		// The clubhouse is there, but as it was before the episode. The bar isn't at all.
		Check.Equal( "bar clubhouse", string.Join( " ", lacks.Select( x => x.Model == club ? "clubhouse" : x.Model == RageHash.Of( "bar" ) ? "bar" : "?" ).Order() ) );
		// The second bin is gone in the episode. What's simple is left alone, and so is what's too far off to tell.
		Check.Equal( "1 3", string.Join( " ", extra.Order() ) );
	}

	static void Areas()
	{
		static byte[] File( params (uint Model, float X)[] items )
		{
			var file = new byte[68 + items.Length * 48];
			BitConverter.TryWriteBytes( file, 3 );
			BitConverter.TryWriteBytes( file.AsSpan( 4 ), items.Length );
			for ( var i = 0; i < items.Length; i++ )
			{
				var s = file.AsSpan( 68 + i * 48 );
				BitConverter.TryWriteBytes( s, items[i].X );
				BitConverter.TryWriteBytes( s[24..], 1f );
				BitConverter.TryWriteBytes( s[28..], items[i].Model );
				BitConverter.TryWriteBytes( s[36..], -1 );
			}
			return file;
		}
		PlacementIndex city = new(), episode = new();
		city.Add( [("nj_03", File( (1, 0), (2, 1) )), ("nj_03_stream1", File( (3, 2) )), ("nj_05", File( (4, 3) ))] );
		episode.Add( [("NJ_03", File( (1, 0), (9, 1) ))] );
		var here = episode.Near( default, 50 );
		here.AddRange( city.Near( default, 50, episode.Areas ) );
		Check.Equal( "1 4 9", string.Join( " ", here.Select( x => x.Model ).Order() ) );
		Check.Equal( "1 2 3 4", string.Join( " ", city.Near( default, 50 ).Select( x => x.Model ).Order() ) );
		Check.Equal( ("nj_04w", "nj_04w", "bronx_e"), (PlacementIndex.AreaOf( "nj_04w" ), PlacementIndex.AreaOf( "nj_04w_strbig0" ), PlacementIndex.AreaOf( "bronx_e_stream12" )) );
	}

	static void Path()
	{
		// It stands still, cuts to the other side of the room and back, and then drives off
		List<(float, RVec3)> path = [];
		for ( var t = 0f; t < 40; t += 0.25f ) path.Add( (t, t < 4 ? new( 0, 0, 0 ) : t < 8 ? new( 10, 0, 0 ) : t < 12 ? new( 0.5f, 0, 0 ) : new( 0, (t - 12) * 20, 0 )) );
		string Ahead( float from, float span, int most ) => string.Join( " ", CameraPath.Ahead( path, from, span, most, 3 ).Select( x => $"{x.X:0.#},{x.Y:0.#}" ) );
		Check.Equal( "0,0", Ahead( 0, 3, 6 ) );
		Check.Equal( "0,0 10,0", Ahead( 0, 10, 6 ) );
		Check.Equal( "", Ahead( 50, 10, 6 ) );
		// Never more than there's room for, and still all of the way
		var far = CameraPath.Ahead( path, 12, 20, 6, 3 );
		Check.True( far.Count is > 2 and <= 6 && far[^1].Y > 200 );
		Check.Equal( 0, CameraPath.Ahead( path, 0, 10, 0, 3 ).Count );
	}

	static void Boxes()
	{
		var scene = GtaCutReader.Read( Encoding.ASCII.GetBytes( """
			[BLOCKING_BOUNDS]
			7.5 -1.1 -15.9 7.5 30.8 -15.9 -24.3 -1.1 -15.9 -24.3 30.8 -15.9 31.9
			1 2 3
			-1 -1 0 1 -1 0 1 1 0 -1 1 0 2
			[/BLOCKING_BOUNDS]
			[SECTION_START]
			[OFFSET]
			100 200 10
			[/OFFSET]
			[REMOVE]
			101.5 201 10 cj_table 0.5
			[/REMOVE]
			[DURATION]
			1000
			[/DURATION]
			[SECTION_END]
			[SECTION_START]
			[OFFSET]
			900 200 10
			[/OFFSET]
			[DURATION]
			1000
			[/DURATION]
			[SECTION_END]
			""" ), "x" );
		foreach ( var section in scene.Sections )
		{
			Check.Equal( 2, section.Closed.Count );
			var (min, max) = section.Closed[0];
			Check.Near( -24.3f, min.X ); Check.Near( -1.1f, min.Y ); Check.Near( -15.9f, min.Z );
			Check.Near( 7.5f, max.X ); Check.Near( 30.8f, max.Y ); Check.Near( 16, max.Z );
		}
		Check.Equal( (new RVec3( 101.5f, 201, 10 ), "cj_table", 0.5f), scene.Sections[0].Hidden.Single() );
	}

	static void Arms()
	{
		static RQuat Turn( float x, float y, float z, float degrees )
		{
			var half = degrees * MathF.PI / 360;
			return new( x * MathF.Sin( half ), y * MathF.Sin( half ), z * MathF.Sin( half ), MathF.Cos( half ) );
		}
		RQuat rest = Turn( 0, 0, 1, -5 ), arm = rest * Turn( 0, 0, 1, -70 );
		var follows = RageSkeleton.Follow( rest, rest, arm, 1 );
		// However it's rolled it lies along the arm, and so does one that's a few degrees off
		Check.True( RageSkeleton.PointsAlike( arm * Turn( 1, 0, 0, 120 ), follows ) );
		Check.True( RageSkeleton.PointsAlike( arm * Turn( 0, 0, 1, 6 ), follows ) );
		Check.Equal( false, RageSkeleton.PointsAlike( arm * Turn( 0, 0, 1, 25 ), follows ) );
		Check.Equal( false, RageSkeleton.PointsAlike( rest, follows ) );
	}
}
