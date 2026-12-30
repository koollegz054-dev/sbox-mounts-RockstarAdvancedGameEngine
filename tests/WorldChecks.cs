using System.Text;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.World;

/// <summary>Checks for showing a whole map, with a tiny made up one.</summary>
static class WorldChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "Simple models stay until what replaces them is all there", Replacing ),
		( "What holds up something close by is loaded before what's for later", Hurrying ),
		( "Nobody waits for something that's never going to be loaded", Stuck ),
		( "Nothing on a map flickers for someone standing at its edge", Lingering ),
		( "Turned up, only what's big enough is seen from further away than in the game", Reaching ),
		( "What's behind a building isn't shown, and what's beside it is", Hiding ),
		( "Interiors only load from next to them", Rooms ),
		( "Collision is cut into squares without losing any", Squares ),
		( "Materials are matched with s&box's surfaces", Surfaces ),
		( "Water and hiding boxes read from the city's lists", Lists ),
		( "Plants are sorted into patches, and thinned out evenly", Plants ),
		( "Positions go to s&box and back", Axes )
	];

	static WorldKind Kind( string name, bool far = false ) => new() { Name = name, Hash = RageHash.Of( name ), Radius = 5, IsFar = far };
	static WorldNode Node( int kind, RVec3 at, float reach, float radius = 5 ) => new() { Kind = kind, Position = at, Middle = at, Rotation = RQuat.Identity, Scale = 1, Radius = radius, Reach = reach, Apart = true };
	static readonly RVec3 Ahead = new( 1, 0, 0 );

	/// <summary>A block that gives way to two buildings at 100 metres, one of which has a small part.</summary>
	static WorldMap Block() => new WorldMap
	{
		ZUp = true,
		Kinds = [Kind( "lod_block", true ), Kind( "house" ), Kind( "shop" ), Kind( "lamp" )],
		Nodes = (WorldNode[])
		[
			Node( 0, default, 600, 40 ) with { Split = 100, First = 1, Count = 3 },
			Node( 1, new( -10, 0, 0 ), 100 ) with { Apart = false }, Node( 2, new( 10, 0, 0 ), 100 ) with { Apart = false }, Node( 3, new( 0, 5, 0 ), 60 ) with { Apart = false, Minor = true }
		],
		Roots = [0]
	}.Sorted();

	static void Reaching()
	{
		var map = new WorldMap { ZUp = true, Kinds = [Kind( "can" ), Kind( "statue" )], Nodes = (WorldNode[])[Node( 0, default, 100, 0.3f ), Node( 1, default, 100, 1 )], Roots = [0, 1] }.Sorted();
		string At( float away, float detail )
		{
			var look = new WorldLook( map );
			look.Look( new( -away, 0, 0 ), Ahead, detail, [WorldState.Ready, WorldState.Ready] );
			return string.Join( " ", look.Shown.Select( x => map.Kinds[map.Nodes[x].Kind].Name ).Order() );
		}
		// Neither is ever shown from less far than the game does
		Check.Equal( "can statue", At( 95, 1 ) );
		Check.Equal( "", At( 105, 1 ) );
		Check.Equal( "can statue", At( 95, 2 ) );
		Check.Equal( "statue", At( 105, 2 ) );
		Check.Equal( "statue", At( 170, 2 ) );
		Check.Equal( "", At( 190, 2 ) );
		// Turned down, everything goes sooner
		Check.Equal( "can statue", At( 45, 0.5f ) );
		Check.Equal( "", At( 55, 0.5f ) );
	}

	static string See( WorldLook look, WorldMap map, RVec3 from, params WorldState[] states )
	{
		look.Look( from, Ahead, 1, states );
		return string.Join( " ", look.Shown.Select( x => map.Kinds[map.Nodes[x].Kind].Name ).Order() );
	}

	static void Replacing()
	{
		const WorldState no = WorldState.Missing, yes = WorldState.Ready, never = WorldState.Hopeless;
		var map = Block();
		WorldLook New() => new( map );
		Check.Equal( "lod_block", See( New(), map, new( -300, 0, 0 ), yes, no, no, no ) );
		Check.Equal( "", See( New(), map, new( -900, 0, 0 ), yes, no, no, no ) );
		// Not until both buildings are there, but nobody waits for the lamp
		Check.Equal( "lod_block", See( New(), map, new( -50, 0, 0 ), yes, yes, no, yes ) );
		Check.Equal( "house shop", See( New(), map, new( -50, 0, 0 ), yes, yes, yes, no ) );
		Check.Equal( "house lamp shop", See( New(), map, new( -50, 0, 0 ), yes, yes, yes, yes ) );
		// One the game hasn't got doesn't keep the rest back
		Check.Equal( "house", See( New(), map, new( -50, 0, 0 ), yes, yes, never, no ) );
		// And without anything simpler, whatever there is will do
		Check.Equal( "house", See( New(), map, new( -50, 0, 0 ), no, yes, no, no ) );

		var look = New();
		See( look, map, new( -110, 0, 0 ), yes, no, no, no );
		Check.True( look.Wanted.ContainsKey( 1 ) && look.Wanted.ContainsKey( 2 ) );
		See( look, map, new( -300, 0, 0 ), yes, no, no, no );
		Check.Equal( "0", string.Join( " ", look.Wanted.Keys ) );
	}

	/// <summary>What keeps a block nearby from being shown properly is loaded before anything that's only for later.</summary>
	static void Hurrying()
	{
		const WorldState no = WorldState.Missing, yes = WorldState.Ready;
		var map = new WorldMap
		{
			ZUp = true,
			Kinds = [Kind( "lod_near", true ), Kind( "near" ), Kind( "lod_far", true ), Kind( "far" ), Kind( "pin" )],
			Nodes = (WorldNode[])
			[
				Node( 0, new( 60, 0, 0 ), 600, 10 ) with { Split = 100, First = 2, Count = 2 }, Node( 2, new( 118, 0, 0 ), 600, 10 ) with { Split = 100, First = 4, Count = 1 },
				Node( 1, new( 60, 0, 0 ), 100 ), Node( 4, new( 60, 5, 0 ), 100, 0.2f ), Node( 3, new( 118, 0, 0 ), 100, 60 )
			],
			Roots = [0, 1]
		}.Sorted();
		var look = new WorldLook( map );
		Check.Equal( "lod_far lod_near", See( look, map, default, yes, no, yes, no, no ) );
		Check.Equal( 1, look.Late );
		Check.True( look.Wanted[1] < look.Wanted[3] * 0.5f );
		// Something tiny isn't worth waiting for
		Check.Equal( "lod_far near", See( new( map ), map, default, yes, yes, yes, no, no ) );
		// On the way there it's loaded sooner than on the way back
		look = new( map );
		look.Look( new( -110, 0, 0 ), Ahead, 1, [yes, no, yes, no, no], going: new( 80, 0, 0 ) );
		Check.True( look.Wanted.ContainsKey( 1 ) );
		look.Look( new( -110, 0, 0 ), Ahead, 1, [yes, no, yes, no, no], going: new( -80, 0, 0 ) );
		Check.Equal( false, look.Wanted.ContainsKey( 1 ) );
	}

	static void Stuck()
	{
		const WorldState yes = WorldState.Ready, no = WorldState.Missing;
		var map = Block();
		var states = new[] { yes, yes, no, yes };
		// Known to be too small to make out from here, so nobody loads it, and nobody should wait for it either
		map.Kinds[2].Limit = 20;
		var look = new WorldLook( map );
		Check.Equal( "house", string.Join( " ", See( look, map, new( -70, 0, 0 ), states ).Split( ' ' ).Where( x => x != "lamp" ) ) );
		Check.Equal( (0, false), (look.Late, look.Wanted.ContainsKey( 2 )) );
		// The same for what the haze has swallowed
		map = Block();
		look = new( map );
		look.Look( new( -70, 0, 0 ), Ahead, 1, states, 65 );
		Check.True( look.Late == 0 || look.Wanted.ContainsKey( 2 ) );
	}

	static void Lingering()
	{
		const WorldState yes = WorldState.Ready;
		var map = Block();
		var look = new WorldLook( map );
		Check.Equal( "lod_block", See( look, map, new( -101, 0, 0 ), yes, yes, yes, yes ) );
		Check.Equal( "house shop", See( look, map, new( -99, 0, 0 ), yes, yes, yes, yes ) );
		Check.Equal( "house shop", See( look, map, new( -101, 0, 0 ), yes, yes, yes, yes ) );
		Check.Equal( "lod_block", See( look, map, new( -110, 0, 0 ), yes, yes, yes, yes ) );
	}

	static void Hiding()
	{
		var shade = new WorldShade();
		// Turned a quarter, so what's 40 deep and 10 wide is the other way round
		var (sin, cos) = MathF.SinCos( MathF.PI / 2 );
		shade.Cast( [new( new( 50, 0, 20 ), new( 20, 5, 20 ), sin, cos )], new( 0, 0, 5 ) );
		Check.True( shade.Covers( new( 100, 0, 5 ), 5 ) );
		Check.True( shade.Covers( new( 100, 25, 5 ), 5 ) );
		Check.Equal( false, shade.Covers( new( 100, 45, 5 ), 5 ) );
		Check.Equal( false, shade.Covers( new( 100, 41, 5 ), 5 ) );
		// A few steps to the side it could be seen, and that's too soon to find out
		shade.Cast( [new( new( 50, 0, 20 ), new( 20, 5, 20 ), sin, cos )], new( 0, 0, 5 ), 5 );
		Check.Equal( false, shade.Covers( new( 100, 35, 5 ), 5 ) );
		Check.True( shade.Covers( new( 100, 20, 5 ), 5 ) );
		shade.Cast( [new( new( 50, 0, 20 ), new( 20, 5, 20 ), sin, cos )], new( 0, 0, 5 ) );
		Check.True( shade.Covers( new( 100, 35, 5 ), 5 ) );
		Check.Equal( false, shade.Covers( new( 20, 0, 5 ), 2 ) );
		// Taller things behind it still stick out
		Check.Equal( false, shade.Covers( new( 100, 0, 90 ), 5 ) );
		Check.Equal( false, shade.Covers( new( 100, 0, 5 ), 90 ) );
		// From inside the box itself nothing can be said
		shade.Cast( [new( new( 50, 0, 20 ), new( 20, 5, 20 ), sin, cos )], new( 50, 0, 20 ) );
		Check.Equal( false, shade.Covers( new( 100, 0, 5 ), 5 ) );
	}

	static void Rooms()
	{
		var map = new WorldMap
		{
			ZUp = true,
			Kinds = [Kind( "sofa" )],
			Nodes = (WorldNode[])[new() { Kind = -1, Rotation = RQuat.Identity, Scale = 1, Half = new( 10, 10, 3 ), Radius = 15, Reach = 22, Split = 22, First = 1, Count = 1, Apart = true }, Node( 0, new( 5, 0, 0 ), 80 ) with { Minor = true }],
			Roots = [0]
		}.Sorted();
		var look = new WorldLook( map );
		Check.Equal( "", See( look, map, new( 60, 0, 0 ), WorldState.Ready ) );
		Check.Equal( 0, look.Wanted.Count );
		Check.Equal( "sofa", See( look, map, new( 30, 0, 0 ), WorldState.Ready ) );
	}

	static void Squares()
	{
		// A flat field of 200 by 200 metres, and a crate that's turned and stands on it
		var field = new RageSolid();
		for ( var x = 0; x <= 100; x++ ) for ( var y = 0; y <= 100; y++ ) field.Corners.Add( new( x * 2, y * 2, 0 ) );
		for ( var x = 0; x < 100; x++ )
			for ( var y = 0; y < 100; y++ )
			{
				var at = x * 101 + y;
				field.Add( at, at + 101, at + 102, 3 );
				field.Add( at, at + 102, at + 1, 4 );
			}
		var crate = new RageSolid();
		crate.Corners.AddRange( [new( 0, 0, 0 ), new( 1, 0, 0 ), new( 0, 0, 1 )] );
		crate.Add( 0, 1, 2, 9 );
		var turn = RdrSector.Turns( 0, 0, MathF.PI / 2 );
		var reads = 0;
		var solids = new SolidMap( new WorldMap { ZUp = true }, square => square == (0, 0)
			? [new( "field", () => { reads++; return field; }, RVec3.Zero, RQuat.Identity, false ), new( "crate", () => crate, new( 10, 20, 0 ), turn, true )]
			: [new( "field", () => { reads++; return field; }, RVec3.Zero, RQuat.Identity, false )] );
		int triangles = 0, crates = 0;
		for ( var x = -1; x < 5; x++ )
			for ( var y = -1; y < 5; y++ )
				foreach ( var part in solids.Read( (x, y) ) )
				{
					Check.True( part.Count is > 0 and <= 2200 && part.Triangles.Count == part.Count * 3 && part.Triangles.All( t => t < part.Corners.Count ) );
					triangles += part.Count;
					if ( part.Materials.IndexOf( 9 ) is var found && found < 0 ) continue;
					crates++;
					var corner = part.Corners[part.Triangles[found * 3 + 1]];
					Check.Near( 10, corner.X ); Check.Near( 21, corner.Y );
				}
		Check.Equal( (20_001, 1, 1), (triangles, crates, reads) );
		Check.Equal( (-1, 0), solids.SquareOf( new( -0.5f, 63.9f, 0 ) ) );
	}

	static void Surfaces()
	{
		var names = SolidKinds.ReadList( "# a list\n2.00\nDEFAULT\t1\t2\n\nWOOD_FENCE  3\nRAIL_TRACK 4\n" );
		Check.Equal( "DEFAULT WOOD_FENCE RAIL_TRACK", string.Join( " ", names ) );
		Check.Equal( "concrete wood metal dirt wood grass", string.Join( " ", new[] { "DEFAULT", "WOOD_FENCE", "RAIL_TRACK", "terrain_dirt_loose", "RAIL_SLEEPER", "SHORT_GRASS" }.Select( x => SolidKinds.SurfacesFor( x )[0] ) ) );
		Check.Equal( (true, false), (SolidKinds.IsNothing( "WATER" ), SolidKinds.IsNothing( "PUDDLES" )) );

		var files = new Dictionary<string, string> { ["materials.list"] = "Default\n#include first.txt\nBrick\nNoFile\n", ["first.txt"] = "// notes\nbrick\nsnow extra\n" };
		var numbered = SolidKinds.ReadLists( "materials.list", x => files.TryGetValue( x, out var text ) ? Encoding.ASCII.GetBytes( text ) : null, x => x.ToLowerInvariant() is "default.mtl" or "brick.mtl" or "snow.mtl" );
		Check.Equal( "Default brick snow", string.Join( " ", numbered ) );
	}

	static void Lists()
	{
		var walls = CityMap.ReadWalls( "occl\n10.0, 20.0, 5.0, 30.0, 40.0, 60.0, 90.0, 0, 0, 0\n1, 1, 1, 0.5, 0.5, 9, 0\n0, 0, 10, 8, 8, -6, 0, 0, 0, 0\nend\n" ).ToArray();
		Check.Equal( 2, walls.Length );
		Check.Equal( (new RVec3( 10, 20, 35 ), new RVec3( 15, 20, 30 )), (walls[0].Middle, walls[0].Half) );
		Check.Near( 1, walls[0].Sin );
		Check.Equal( (7f, 3f), (walls[1].Middle.Z, walls[1].Half.Z) );

		string Corner( float x, float y ) => $"{x} {y} 0 0 0 0 0";
		var water = CityMap.ReadWater( $"{Corner( 0, 0 )}   {Corner( 100, 0 )}   {Corner( 0, 50 )}   {Corner( 100, 50 )}  1 0\n" ).Single();
		// Rows in the file, and going round here
		Check.Equal( (new RVec3( 0, 0, 0 ), new RVec3( 100, 0, 0 ), new RVec3( 100, 50, 0 ), new RVec3( 0, 50, 0 )), (water.A, water.B, water.C, water.D) );
	}

	static void Plants()
	{
		var plants = Enumerable.Range( 0, 100 ).Select( x => new RdrPlant( x % 2 == 0 ? "oak" : "bush", new( x, 0, 10 ), RQuat.Identity ) ).ToArray();
		var patches = PlantPatch.Cut( plants, grass: false );
		Check.Equal( (4, 100), (patches.Count, patches.Sum( x => x.Places.Count )) );
		Check.True( patches.All( p => p.Places.All( x => (x.Position - p.Middle).LengthSquared <= p.Radius * p.Radius + 0.01f ) ) );

		// A hundred cards of leaves and a trunk
		var leaves = new RageMesh { Vertices = (RageVertex[])[.. Enumerable.Range( 0, 400 ).Select( i => new RageVertex { Position = new( i / 4 + i % 4 / 2 * 0.1f, i % 2 * 0.1f, 0 ) } )], Indices = (int[])[.. Enumerable.Range( 0, 100 ).SelectMany( i => new[] { 0, 1, 2, 1, 3, 2 }.Select( k => i * 4 + k ) )] };
		var trunk = new RageMesh { Vertices = new RageVertex[3], Indices = (int[])[0, 1, 2], Material = 1 };
		var tree = new RageModel { Materials = [new RageMaterial { AlphaTest = true }, new RageMaterial()], Lods = [[leaves, trunk]] };
		var thin = PlantThinner.Thin( tree, 0.25f );
		Check.Equal( (25, 1), (thin[0].Indices.Length / 6, thin[1].Indices.Length / 3) );
		// Bigger, and still where they were
		Check.Near( 0.184f, thin[0].Vertices[1].Position.Y - thin[0].Vertices[0].Position.Y );
		Check.True( thin[0].Vertices[0].Position.X < 5 && thin[0].Vertices[^1].Position.X > 95 );
		Check.True( PlantThinner.Thin( new RageModel { Materials = tree.Materials, Lods = [[trunk]] }, 0.25f ) is null );
	}

	static void Axes()
	{
		foreach ( var axes in new[] { RageAxes.ZUp, RageAxes.YUp } )
		{
			var p = axes.FromPosition( axes.Position( new( 1, 2, 3 ) ) );
			Check.Near( 1, p.X ); Check.Near( 2, p.Y ); Check.Near( 3, p.Z );
		}
	}
}
