using System.Buffers.Binary;
using RageMounts.Core;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Core.World;

/// <summary>Checks for vehicles, roads and where people walk, with a small made up town.</summary>
static class TrafficChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "A car's handling is read from its line of the list", Handling ),
		( "Vehicles say what they are, and wagons how many horses they have", Kinds ),
		( "GTA IV's road files join up across their borders", Roads ),
		( "Boats' routes aren't taken for streets", Boats ),
		( "Red Dead's roads become one network where they meet", Curves ),
		( "Traffic goes straight on or turns, but not back", Ways ),
		( "People find their way round corners, on the pavement if they can", Walking ),
		( "Who's about depends on the neighbourhood", People ),
		( "A horse wears a saddle or a harness, never both", Tacks )
	];

	static void Is( bool what, string why ) { if ( !what ) throw new Exception( why ); }
	static void Near( float a, float b, string what, float within = 0.01f ) { if ( MathF.Abs( a - b ) > within ) throw new Exception( $"{what} is {a}, not {b}" ); }

	static void Handling()
	{
		// Name, mass, drag, percent submerged, centre of mass, then the drive, brakes, grip and springs
		const string line = "TESTCAR 1500.0 9.0 85 0.0 0.1 -0.2 0.25 5 0.14 1.0 140.0 0.2 0.6 0.7 35.0 1.2 1.0 15.0 0.18 1.2 0.05 0.5 1.8 0.9 1.4 0.12 -0.14 0.0 0.0 0.5 1.0 1.0 1.0 1.0 0.7 20000 440010 0 0 0";
		var (name, car) = CarHandling.Read( line ) ?? throw new Exception( "the line wasn't recognised" );
		Is( name == "TESTCAR", "wrong name" );
		Near( car.Mass, 1500, "its weight" );
		Near( car.Balance.Y, 0.1f, "how far forward its weight is" );
		Is( car.Gears == 5, $"it has {car.Gears} gears" );
		Is( car.TopSpeed is > 30 and < 45, $"140 km/h came out as {car.TopSpeed} m/s" );
		Is( CarHandling.Read( "; a comment" ) is null && CarHandling.Read( "" ) is null, "a comment was taken for a car" );
		for ( var gear = 1; gear < car.Gears; gear++ ) Is( car.Limit( gear ) > car.Limit( gear - 1 ), "a gear isn't faster than the one below" );
	}

	static void Kinds()
	{
		var known = new Dictionary<string, CarHandling>( StringComparer.OrdinalIgnoreCase ) { ["TESTCAR"] = new() { Mass = 1234 } };
		var all = VehicleSpec.ReadGta( "cars\ntestcar, testcar, car, TESTCAR, TESTCAR, VEH@STD, a, 80, 1, 0.2, 0, 7, ext_none\ntestbike, testbike, bike, OTHER, X, VEH@BIKE, a, 20, 1, 0.2, 0, 7, ext_all\nend\n", known ).ToList();
		Is( all.Count == 2 && all[0].Kind == VehicleKind.Car && all[1].Kind == VehicleKind.Bike, "a car or a bike is missing" );
		Near( all[0].Handling.Mass, 1234, "the car's weight" );
		Is( all[1].Handling.Leans && !all[0].Handling.Leans, "only the bike should lean" );
		Is( VehicleSpec.ReadRdr( "stagecoach001x", null, null ) is { Kind: VehicleKind.Wagon, Horses: 4, Seat: not null }, "a stagecoach has four horses and a seat" );
		Is( VehicleSpec.ReadRdr( "wagon02x", null, null ).Horses == 2 && VehicleSpec.ReadRdr( "cart003x", null, null ).Horses == 1, "a wagon has two and a cart one" );
		Is( VehicleSpec.ReadRdr( "car01x", null, null ) is { Kind: VehicleKind.Car, Horses: 0 }, "a motor car has none" );
	}

	/// <summary>A road file with nodes at places, and links of which each is from a node to an area's node, with lanes and lights.</summary>
	internal static byte[] Area( (float X, float Y, (int Area, int Node, int Out, int Back, int Light)[] Links)[] nodes )
	{
		var links = nodes.SelectMany( x => x.Links ).ToArray();
		var data = new byte[16 + nodes.Length * 32 + links.Length * 8];
		BinaryPrimitives.WriteInt32LittleEndian( data, nodes.Length );
		BinaryPrimitives.WriteInt32LittleEndian( data.AsSpan( 4 ), nodes.Length );
		BinaryPrimitives.WriteInt32LittleEndian( data.AsSpan( 12 ), links.Length );
		var first = 0;
		for ( var i = 0; i < nodes.Length; i++ )
		{
			var at = data.AsSpan( 16 + i * 32 );
			BinaryPrimitives.WriteUInt16LittleEndian( at[18..], (ushort)first );
			BinaryPrimitives.WriteInt16LittleEndian( at[20..], (short)(nodes[i].X * 8) );
			BinaryPrimitives.WriteInt16LittleEndian( at[22..], (short)(nodes[i].Y * 8) );
			BinaryPrimitives.WriteInt16LittleEndian( at[24..], 14 * 64 );
			at[30] = (byte)nodes[i].Links.Length;
			first += nodes[i].Links.Length;
		}
		for ( var i = 0; i < links.Length; i++ )
		{
			var at = data.AsSpan( 16 + nodes.Length * 32 + i * 8 );
			BinaryPrimitives.WriteUInt16LittleEndian( at, (ushort)links[i].Area );
			BinaryPrimitives.WriteUInt16LittleEndian( at[2..], (ushort)links[i].Node );
			at[5] = (byte)(links[i].Out | links[i].Back << 3 | links[i].Light << 6);
		}
		return data;
	}

	/// <summary>A crossroads in one area with an arm in the next, and a loop on its own far away.</summary>
	static RoadMap Town() => RoadMap.ReadGta( area => area switch
	{
		0 => Area( [(0, 0, [(0, 1, 2, 1, 0), (0, 2, 1, 1, 0), (1, 0, 1, 1, 0)]), (100, 0, [(0, 0, 1, 2, 1)]), (0, 100, [(0, 0, 1, 1, 2)])] ),
		1 => Area( [(-100, 0, [(0, 0, 1, 1, 1), (1, 1, 1, 1, 0)]), (-200, 0, [(1, 0, 1, 1, 0)])] ),
		2 => Area( [(1000, 1000, [(2, 1, 1, 0, 0)]), (1100, 1000, [(2, 0, 1, 0, 0)])] ),
		_ => null
	} );

	static void Roads()
	{
		var map = Town();
		Is( map.Nodes.Length == 7, $"{map.Nodes.Length} nodes, not 7" );
		Is( map.Degree( 0 ) == 3, "the crossroads has lost a road" );
		// Half of that is under the street, and twice as much on top of the next one
		Near( map.Nodes[0].Z, 14, "how high the street is" );
		var link = map.From( 1 )[0];
		Is( link is { To: 0, Out: 1, Back: 2, Light: 1 }, "lanes or lights were misread" );
		Near( map.Nodes[map.From( 0 )[2].To].X, -100, "the node across the border" );
		// One of two lanes on a road with both directions is right of the middle by half a lane
		Near( map.Aside( map.From( 0 )[0], 0 ), map.LaneWidth / 2, "the inner lane" );
		Is( map.Around( new( 0, 0, 0 ), 0, 120 ).Count == 4, "wrong nodes nearby" );
	}

	static void Boats()
	{
		var map = Town();
		Is( map.Connected.Take( 5 ).All( x => x ), "the town isn't in one piece" );
		Is( !map.Connected[5] && !map.Connected[6], "what's on its own was taken for part of it" );
	}

	static void Curves()
	{
		RVec3[] Line( float x0, float z0, float x1, float z1 ) => [.. Enumerable.Range( 0, 11 ).Select( i => new RVec3( x0 + (x1 - x0) * i / 10, 0, z0 + (z1 - z0) * i / 10 ) )];
		// The second ends a little short of the middle of the first
		var map = RoadMap.Join( [(Line( 0, 0, 100, 0 ), true), (Line( 50, 3, 50, 90 ), false)] );
		Is( map.Connected.Count( x => x ) == 21, $"{map.Connected.Count( x => x )} nodes are joined, not 21" );
		Is( Enumerable.Range( 0, map.Nodes.Length ).Count( x => map.Degree( x ) == 3 ) == 1, "there should be one junction" );
		var spline = RdrCurves.Spline( [new( 0, 0, 0 ), new( 10, 0, 0 ), new( 20, 0, 0 ), new( 30, 0, 0 )], [0, 0, 0, 0, 1, 1, 1, 1], 3, 5 );
		Near( spline[0].X, 0, "the start of a curve" );
		Near( spline[^1].X, 30, "the end of it" );
		Is( spline.Length is >= 5 and <= 8, $"a 30 metre curve became {spline.Length} points" );
	}

	static void Ways()
	{
		var map = Town();
		for ( var i = 0; i < 20; i++ )
		{
			var next = map.Next( 1, 0, i / 20f );
			Is( next >= 0 && map.Links[next].To != 1, "it went back the way it came" );
		}
		// At a dead end there's nothing else for it
		Is( map.Next( 0, 1, 0.5f ) is var back and >= 0 && map.Links[back].To == 0, "it's stuck at a dead end" );
	}

	/// <summary>Squares of ten metres in an L, whose middle can only be reached round the corner. One is a road.</summary>
	static WalkMap Yard()
	{
		var corners = new List<RVec3>();
		var pieces = new List<WalkPiece>();
		void Add( float x, float y, byte kind )
		{
			pieces.Add( new( corners.Count, 4, kind ) );
			corners.AddRange( [new( x, y, 0 ), new( x + 10, y, 0 ), new( x + 10, y + 10, 0 ), new( x, y + 10, 0 )] );
		}
		Add( 0, 0, 1 );
		Add( 10, 0, 1 );
		Add( 20, 0, 1 );
		Add( 20, 10, 1 );
		Add( 20, 20, 1 );
		Add( 0, 10, 0 );
		Add( 0, 20, 0 );
		Add( 10, 20, 0 );
		var tile = new WalkTile { Corners = [.. corners], Pieces = [.. pieces] };
		return new WalkMap( false, 1000, ( _, _ ) => 0, _ => tile );
	}

	static void Walking()
	{
		var map = Yard();
		map.Bring( new( 5, 5, 0 ), 10 );
		RVec3 from = new( 5, 5, 0 ), to = new( 25, 25, 0 );
		var start = map.At( from, 1 ) ?? throw new Exception( "nothing under the start" );
		var end = map.At( to, 1 ) ?? throw new Exception( "nothing under the end" );
		Is( map.At( new( 15, 15, 0 ), 1 ) is null, "there's no floor in the middle" );
		var way = map.Route( from, start, to, end, ( tile, piece ) => tile.Pieces[piece].Kind == 1 ? 1 : 8 ) ?? throw new Exception( "no way was found" );
		foreach ( var p in way ) Is( map.At( p, 1 ) is null || map.At( p, 1 ) is { } on && map.Tile( on.Square ).Pieces[on.Piece].Kind == 1, "it left the pavement" );
		Is( way.Any( p => p.X > 19 && p.Y < 11 ), "it cut the corner" );
		Is( map.Route( from, start, to, end, ( tile, piece ) => tile.Pieces[piece].Kind == 1 && piece != 2 ? 1 : 0 ) is null, "it went where it may not" );
		Near( map.Level( map.Tile( 0 ), 0 ), 1, "how level a floor is" );
		Near( map.Tile( 0 ).Area( 0, false ), 100, "how big it is" );
	}

	static void People()
	{
		const string zones = "zone\nA, 0, -100, -100, -20, 0, 100, 300, 1, STARJ\nB, 0, 0, -100, -20, 100, 100, 300, 1, CHITO\nend";
		const string row = "10 5 8 20 3 0 ";
		static string Rows( string shares ) => string.Join( "\n", Enumerable.Repeat( row + shares, 12 ) );
		var cycle = $"// POPCYCLE_ZONE_STAR_JUNCTION\n// Weekday\n{Rows( "100 0" )}\n// POPCYCLE_ZONE_CHINATOWN\n// Weekday\n{Rows( "0 100" )}\n";
		var who = new GtaPopulace( zones, cycle, "one, two, # POPCYCLE_GROUP_FIRST\nthree # POPCYCLE_GROUP_SECOND", "# POPCYCLE_GROUP_FIRST\nM_A\n# POPCYCLE_GROUP_SECOND\nM_B\nM_GONE", x => x != "m_gone", _ => 100 );
		var here = who.At( new( -50, 0, 0 ) );
		Is( here.People == 10 && here.Vehicles == 8, "how many there are was misread" );
		Is( here.Walkers.Select( x => x.Name ).SequenceEqual( ["m_a"] ) && here.Driven.Count == 2, "the wrong people are in Star Junction" );
		Is( who.At( new( 50, 0, 0 ) ).Walkers.Select( x => x.Name ).SequenceEqual( ["m_b"] ), "the wrong people are in Chinatown" );
		Is( who.At( new( 9000, 0, 0 ) ) is not null, "nobody's about off the edge of the map" );
		Is( Crowd.Pick( [("a", 1), ("b", 3)], 0.1f ) == "a" && Crowd.Pick( [("a", 1), ("b", 3)], 0.9f ) == "b" && Crowd.Pick( [], 0.5f ) is null, "picking by share is off" );
	}

	static void Tacks()
	{
		var table = new byte[64];
		Array.Fill( table, (byte)0xFF );
		(table[8], table[9], table[10], table[11], table[21], table[22]) = (0, 1, 2, 3, 5, 6);
		HashSet<int> Worn( Tack tack, bool unicorn )
		{
			var model = new RageModel { Lods = [[.. Enumerable.Range( 0, 8 ).Select( x => new RageMesh { Part = x, Skinned = true } )]] };
			(RdrTack.Read( table, 8 ) ?? throw new Exception( "the table wasn't recognised" )).Wear( model, tack, unicorn );
			return [.. model.Lods[0].Select( x => x.Part )];
		}
		Is( Worn( Tack.Saddle, false ).SetEquals( [1, 3, 4, 5, 7] ), "a riding horse has the wrong things on" );
		Is( Worn( Tack.Harness, false ).SetEquals( [2, 3, 4, 5, 7] ), "a wagon's horse has the wrong things on" );
		Is( Worn( Tack.Bare, false ).SetEquals( [4, 5, 7] ), "a wild horse has something on" );
		Is( Worn( Tack.Saddle, true ).Contains( 6 ), "a unicorn has lost its horn" );
	}
}
