using System.Text;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaV;

/// <summary>All of San Andreas at once: what's where, which file each part is in, and what's solid.</summary>
public sealed partial class Gta5Mount
{
	/// <summary>Bytes of a saved map in each of the files it's saved in, as s&amp;box reads each of those whole, twice.</summary>
	const int SavedPart = 4 << 20;

	readonly object worldLock = new();
	WorldMap world;

	internal override float Sight => 8500;
	/// <summary>It was made for the PCs and consoles of its time, and is full as it is.</summary>
	internal override float Generous => 1;
	internal override (byte, byte, byte) Sea => (24, 58, 68);

	/// <summary>
	/// Pieces of the map that the game's missions bring in and take away, with mutually exclusive states selected below. Everything else like
	/// that isn't there. Only its scripts know, so this is a list by hand.
	/// </summary>
	static readonly string[] AtTheStart = Named( """
		airfield atriumglstatic bh1_08_carparkdoor bh1_16_doors_shut bh1_47_joshhse_unburnt bnkheist_apt_norm burnt_switch_off canyonriver01 canyonrvrshallow cargoship carwash_with_spinners
		ch1_01_day ch1_02_open ch1_12_props_day chop_props coroner_int_on cs1_02_cf_offmission cs1_16_sheriff_cap cs3_05_water_grp1 cs3_07_mpgates cs5_4_trains des_farmhouse des_farmhs_start_occl
		des_farmhs_startimap des_smash2_startimap des_stilthouse_imapstart dockcrane1 dt1_03_gr_closed dt1_05_fib2_normal dt1_05_hc_remove dt1_17_oldbill dt1_21_prop_lift_on facelobby farm farm_props
		farmint fbi_colplug ferris_finale_anim fiblobby garage_door_locked gasstation_ipl_group1 golfflags hut05_closed hut06_closed hw1_02_oldbill hw1_emissive_oldbill id2_14_pre_no_int kt_carwash
		methtrailer_grp1 occl_meth_grp1 occl_trailera_grp1 occl_trailerb_grp1 occl_trailerc_grp1 occl_trailerd_grp1 occl_trailere_grp1 pcranecont po1_08_mapcrane post_hiest_unload railing_start
		rc12b_default sc1_01_oldbill sc1_14_oldbill sc1_21_stay_closed sc1_30_keep_closed scafstartimap sheriff_cap ship_occ_grp1 shr_int sp1_10_real_interior tankerexp_grp0 trailerparka_grp1
		trailerparkb_grp1 trailerparkc_grp1 trailerparkd_grp1 trailerparke_grp1 trevorstrailer trevorstrailertrash trv1_trail_start v_tunnel_hole vb_29_day vb_30_day vb_33_dayprops vb_34_day vb_35_day vb_36_day
		""" );

	/// <summary>
	/// The rest of those that come with something solid, which the game lists along with everything else: what's left of a plane or a burnt
	/// down farm, and shutters that are only closed for a mission. Without this one would walk into all of it without seeing anything.
	/// </summary>
	static readonly string[] NotYet = Named( """
		bh1_16_refurb bh1_47_joshhse_burnt bnkheist_apt_dest canyonriver01_traincrash canyonrvrdeep carwash_without_spinners ch1_01_evening ch1_01_morning ch1_02_closed chemgrill_grp1 chophillskennel
		coronertrash crashed_cargoplane cs3_05_water_grp2 des_farmhs_endimap des_smash2_endimap des_stilthouse_imapend des_stilthouse_rebuild dt1_03_shutter dt1_05_hc_end dt1_05_hc_req dt1_05_rubble
		dt1_05_woffm facelobbyfake fakeint fakeint_boards farm_burnt farmint_cap fbi_repair fiblobbyfake gasstation_ipl_group2 hut05_open hut06_open id2_14_post_no_int jewel2fake koriztempwalls
		kt_carwash_nobrush methtrailer_grp2 methtrailer_grp3 mic3_chopper_debris plane_crash_trench po1_01_race railing_end rc12b_fixed redcarpet sc1_27_cut scafendimap smboat sp1_10_fake_interior
		sunkcargoship talklaugh_pipe tankercrash_grp1 tankercrash_grp2 tankerexp_grp1 tankerexp_grp3 trailerparka_grp2 trailerparkb_grp2 trailerparkc_grp2 trailerparkd_grp2 trailerparke_grp2
		trevorstrailercollision ufo vb_29_night vb_30_night_shutter vb_33_night
		""" );

	// Match the visual alternatives and their collision exclusions. North Yankton has
	// its own explicit timeline and never goes through this selection.
	static readonly string[] Retired = Named( """
		bh1_47_joshhse_unburnt des_farmhouse des_farmhs_start_occl des_farmhs_startimap farm farm_props farmint
		des_stilthouse_imapstart dt1_05_fib2_normal dt1_05_hc_remove id2_14_pre_no_int railing_start rc12b_default scafstartimap
		""" );
	static readonly string[] Completed = Named( """
		bh1_47_joshhse_burnt des_farmhs_endimap farm_burnt farmint_cap des_stilthouse_rebuild dt1_05_hc_end
		fbi_repair id2_14_post_no_int railing_end rc12b_fixed scafendimap chophillskennel
		""" );
	static readonly string[] EndGame = [.. AtTheStart.Except( Retired ).Union( Completed )];
	static readonly string[] Excluded = [.. NotYet.Except( Completed ).Union( Retired )];

	internal override WorldMap ReadWorld()
	{
		lock ( worldLock )
		{
			if ( world is not null ) return world;
			OpenMap();
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var key = $"rage:{Ident}:world:v4:{store.Mark:x16}";
			// The other one is so small that it's put together in no time
			world = InYankton ? null : Try( "the saved map", () => LoadWorld( key ) );
			var saved = world is not null;
			if ( !saved )
			{
				world = BuildWorld();
				if ( !InYankton ) Try( "saving the map", () => { SaveWorld( key, world ); return true; } );
			}
			(world.Water, world.Places) = InYankton ? ([], [.. Open.Places.Select( x => new WorldPlace( x.Name, new( x.X, x.Y, x.Z ), 0 ) )]) : (Try( "its water", ReadWater, [] ), Places);
			Say( $"{WorldName} is {world.Nodes.Length} placements of {world.Kinds.Length} models, {world.Rooms.Length} interiors and {world.Walls.Length} walls to hide behind. {(saved ? "It was saved from last time, and took" : InYankton ? "Worked out in" : "Worked out and saved for next time in")} {timer.Elapsed.TotalSeconds:0.0} s" );
			return world;
		}
	}

	/// <summary>Flat pieces of it, each as wide and long as it says. Past the last of them there's nothing but sea.</summary>
	WorldWater[] ReadWater()
	{
		if ( Data( "levels/gta5/water", ".xml" ) is not { } file ) return [];
		const float far = 16_000;
		var made = new List<WorldWater>();
		void Add( float west, float east, float south, float north, float height ) { if ( east > west && north > south ) made.Add( new( new( west, south, height ), new( east, south, height ), new( east, north, height ), new( west, north, height ) ) ); }
		foreach ( var one in MetaText.Read( file.Read() ).Items( "WaterQuads" ) )
			if ( !one["IsInvisible"].Is ) Add( one["minX"].Number(), one["maxX"].Number(), one["minY"].Number(), one["maxY"].Number(), one["z"].Number() );
		if ( made.Count == 0 ) return [];
		var sea = made.Where( x => MathF.Abs( x.A.Z ) < 0.5f ).ToArray();
		float least = sea.Min( x => x.A.X ), most = sea.Max( x => x.C.X ), low = sea.Min( x => x.A.Y ), high = sea.Max( x => x.C.Y );
		Add( least - far, least, low - far, high + far, 0 );
		Add( most, most + far, low - far, high + far, 0 );
		Add( least, most, low - far, low, 0 );
		Add( least, most, high, high + far, 0 );
		return [.. made];
	}

	/// <summary>Somewhere to go. The heights only have to be about right, as whoever goes there is put on the ground.</summary>
	static readonly WorldPlace[] Places = [.. new (string Name, float X, float Y, float Z)[]
	{
		("Aunt Denise's house", -14, -1455, 31), ("Franklin's house, Vinewood Hills", 14, 548, 176), ("Michael's house, Rockford Hills", -852, 160, 66), ("Trevor's trailer, Sandy Shores", 1986, 3812, 33),
		("Grove Street", 100, -1920, 21), ("Legion Square", 195, -934, 31), ("Mission Row police station", 428, -981, 31), ("Vanilla Unicorn", 134, -1307, 30), ("Maze Bank Tower", -75, -819, 327), ("FIB building", 100, -743, 46),
		("Vinewood Boulevard", 300, 180, 105), ("Vinewood sign", 711, 1198, 349), ("Vinewood Bowl", 686, 578, 131), ("Galileo Observatory", -426, 1124, 326), ("Rockford Plaza", -165, -160, 44), ("Mirror Park", 1080, -690, 58),
		("Vespucci Beach", -1390, -1330, 5), ("Del Perro Pier", -1660, -1040, 14), ("Los Santos International Airport", -1035, -2734, 14), ("Los Santos docks", 800, -2960, 6), ("Maze Bank Arena", -250, -2010, 30), ("Murrieta oil field", 1720, -1610, 113),
		("Chumash", -3190, 1100, 20), ("Fort Zancudo", -2047, 3132, 33), ("Sandy Shores", 1960, 3740, 33), ("Sandy Shores airfield", 1747, 3273, 42), ("Bolingbroke prison", 1855, 2586, 46), ("Davis Quartz quarry", 2954, 2783, 42),
		("Ron Alternates wind farm", 2354, 1830, 102), ("Humane Labs", 3600, 3740, 30), ("Grapeseed", 1684, 4823, 43), ("Mount Chiliad", 502, 5594, 797), ("Paleto Bay", -130, 6450, 32), ("Palomino Highlands", 2540, -384, 93)
	}.Select( x => new WorldPlace( x.Name, new( x.X, x.Y, x.Z ), 0 ) ).OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase )];

	WorldMap BuildWorld()
	{
		var usual = InYankton ? PiecesOf( Open ) : EndGame.SelectMany( x => new[] { x, x + "_lod" } ).Select( RageHash.Of ).ToHashSet();
		var excludedMaps = Excluded.SelectMany( x => new[] { x, x + "_lod", x + "_slod" } ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		var names = store.All( ".ymap" ).Select( x => x.Path[..^5] ).Distinct( StringComparer.OrdinalIgnoreCase ).Where( x => !IsApart( x ) && (InYankton || !excludedMaps.Contains( x )) && (!InYankton || usual.Contains( RageHash.Of( x ) )) ).ToArray();
		var pieces = new Piece7[names.Length];
		SideBySide( names.Length, i => pieces[i] = store.Find( names[i], ".ymap" ) is { } file ? Try( file.Name, () => file.Take( r => Map7Reader.ReadPiece( r ) ) ) : null );
		var there = pieces.Where( x => x is not null && (!x.Scripted || usual.Contains( x.Name )) ).ToList();
		var had = types is not null;
		var made = StateMap.Build( Types(), there, IsThere, store.NameOf );
		// Only cutscenes need all of that, and it's a lot to keep
		if ( !had ) lock ( mapLock ) types = null;
		return made;
	}

	/// <summary>Pieces that only have grass or far away lights in them, which are read once somebody's close enough.</summary>
	static bool IsApart( string piece ) => piece.Contains( "_grass_", StringComparison.OrdinalIgnoreCase ) || piece.Contains( "lodlights", StringComparison.OrdinalIgnoreCase ) || piece.Contains( "distantlights", StringComparison.OrdinalIgnoreCase );

	WorldMap LoadWorld( string key )
	{
		if ( !FileSystem.Cache.TryGet( key, out var head ) || head.Length != 4 ) return null;
		using var stream = new SavedParts( BitConverter.ToInt32( head ), i => FileSystem.Cache.TryGet( $"{key}:{i}", out var part ) ? part : null );
		using var reader = new BinaryReader( stream );
		return StateMap.Load( reader, store.NameOf );
	}

	void SaveWorld( string key, WorldMap map )
	{
		var parts = 0;
		using ( var stream = new SavingParts( SavedPart, part => FileSystem.Cache.Set( $"{key}:{parts++}", part ) ) )
		using ( var writer = new BinaryWriter( stream ) ) StateMap.Save( map, writer );
		// Last, so what's only there in part never counts
		FileSystem.Cache.Set( key, BitConverter.GetBytes( parts ) );
	}

	internal override WorldFile FindWorldFile( WorldKind kind )
	{
		// A few that only cast a shadow don't say so
		if ( kind.Name.Contains( "shad_proxy" ) || kind.Name.Contains( "shadowbox" ) || kind.Name.Contains( "shadowproxy" ) ) return null;
		var file = kind.Dictionary != 0 ? store.Find( kind.Dictionary, ".ydd" ) : null;
		file ??= store.Find( kind.Hash, kind.Form == 1 ? ".yft" : ".ydr" ) ?? store.Find( kind.Hash, kind.Form == 1 ? ".ydr" : ".yft" ) ?? store.Find( kind.Hash, ".ydd" );
		return file is null ? null : new( file, kind.Hash, TexturesOf( kind.Textures ) ) { Tint = kind.Tint };
	}

	internal override Skies ReadSkies() => StateSkies.Read( name => Data( $"timecycle/w_{name}", ".xml" ) is { } file ? Encoding.UTF8.GetString( file.Read() ) : null, (Open.Hour, Open.Weather) );
	internal override (RageTexture, RageTexture) ReadSkyPictures()
	{
		if ( store.Find( "textures/skydome", ".ytd" ) is not { } file || Try( file.Name, () => TextureReader.ReadDictionary( file.ReadResource(), Game ) ) is not { } pictures ) return default;
		RageTexture Any( params string[] names ) => names.Select( x => pictures.GetValueOrDefault( x ) ).FirstOrDefault( x => x is not null );
		return (Any( "moon-new", "moon", "moon_new" ), Any( "starfield", "starfield_pack", "stars" ));
	}
	/// <summary>How far to show grass, for how far the game says. Its last thirty metres are hardly there.</summary>
	const float GrassReach = 0.7f;
	/// <summary>How much of a tuft's own colour, which is that of the ground, is left in it.</summary>
	const float Grounded = 0.55f;

	RdrField[] grass;
	/// <summary>Over three hundred pieces that only have grass in them, twenty million tufts in all. The game's list says where each can be seen from.</summary>
	internal override IReadOnlyList<RdrField> Fields => grass ??= InYankton ? [] : Try<RdrField[]>( "its grass", () =>
	{
		if ( Data( "gta5_cache_y", ".dat" ) is not { } cache ) return [];
		var where = new Dictionary<uint, (RVec3 Min, RVec3 Max)>();
		foreach ( var (name, min, max) in Map7Reader.ReadExtents( cache.Read() ) ) where[name] = (min, max);
		// Those are as far as they're seen from, and this is as far as anyone here has to be from one
		const float within = 60;
		return [.. store.All( ".ymap" ).Select( x => x.Path[..^5] ).Where( x => x.Contains( "_grass_", StringComparison.OrdinalIgnoreCase ) ).Distinct( StringComparer.OrdinalIgnoreCase )
			.Where( x => where.ContainsKey( RageHash.Of( x ) ) ).Select( x => (Name: x, Box: where[RageHash.Of( x )]) ).Where( x => x.Box.Max.X - x.Box.Min.X > within * 2 && x.Box.Max.Y - x.Box.Min.Y > within * 2 )
			.Select( x => new RdrField( x.Name, true, x.Box.Min.X + within, x.Box.Min.Y + within, x.Box.Max.X - x.Box.Min.X - within * 2, x.Box.Max.Y - x.Box.Min.Y - within * 2 ) )];
	}, [] );

	internal override List<PlantPatch> ReadField( RdrField field ) => store.Find( field.File, ".ymap" ) is not { } file ? [] : Try( file.Name, () => file.Take( r =>
	{
		var made = new List<PlantPatch>();
		foreach ( var one in Map7Reader.ReadGrass( r ) )
		{
			// Only a few of these are ever close enough at once, so until then they stay as small as they are in the file
			var tufts = r.Slice( one.At, one.Count * Map7Reader.TuftSize, "grass" ).ToArray();
			made.Add( new( $"{one.Type:x8}", true, (one.Min + one.Max) * 0.5f, MathF.Sqrt( (one.Max - one.Min).LengthSquared ) / 2, [] ) { Reach = one.Reach * GrassReach, Count = one.Count, Later = () => Tufts( one, tufts ) } );
		}
		return made;
	} ), [] );

	/// <summary>A tuft is a place in a box, two parts of which way the ground faces there, a colour, how big it is and how dark.</summary>
	static List<RdrPlant> Tufts( Grass7 patch, byte[] from )
	{
		var made = new List<RdrPlant>( patch.Count );
		var size = patch.Max - patch.Min;
		for ( var i = 0; i < patch.Count; i++ )
		{
			var one = from.AsSpan( i * Map7Reader.TuftSize, Map7Reader.TuftSize );
			float Part( ReadOnlySpan<byte> d, int axis ) => BitConverter.ToUInt16( d[(axis * 2)..] ) / 65535f;
			float x = Part( one, 0 ), y = Part( one, 1 ), z = Part( one, 2 );
			// Any number that's the same every time
			var chance = x * 7919.13f + y * 104.729f;
			chance -= MathF.Floor( chance );
			float leanX = (one[6] / 127.5f - 1) * patch.Leans, leanY = (one[7] / 127.5f - 1) * patch.Leans;
			var (sin, cos) = MathF.SinCos( chance * MathF.PI );
			// Turned any which way, and then over as far as the ground is
			var over = new RQuat( -leanY, leanX, 0, 1 + MathF.Sqrt( MathF.Max( 0, 1 - leanX * leanX - leanY * leanY ) ) ).Normalized();
			var large = (patch.Sizes.X + (patch.Sizes.Y - patch.Sizes.X) * one[11] / 255f) * (1 + patch.Sizes.Z * (chance * 2 - 1));
			uint Mixed( int c, float dark ) => (uint)Math.Clamp( 255 * (1 - Grounded + Grounded * c / 120f) * dark, 0, 255 );
			var open = 0.4f + 0.6f * one[12] / 255f;
			made.Add( new( null, patch.Min + new RVec3( x * size.X, y * size.Y, z * size.Z ), over * new RQuat( 0, 0, sin, cos ), MathF.Max( 0.05f, large ), Mixed( one[8], open ) << 16 | Mixed( one[9], open ) << 8 | Mixed( one[10], open ) ) );
		}
		return made;
	}

	internal override WorldFile FindPlant( string model )
	{
		if ( !uint.TryParse( model, System.Globalization.NumberStyles.HexNumber, null, out var name ) ) return null;
		// Sixty of the hundred thousand it knows
		if ( grown is null )
		{
			var had = types is not null;
			grown = Types().Values.Where( x => x.Kind == 2 && x.Dictionary == 0 && x.Radius is > 0.2f and < 4 && x.Reach <= 120 ).ToDictionary( x => x.Name, x => x.Textures );
			if ( !had ) lock ( mapLock ) types = null;
		}
		return store.Find( name, ".ydr" ) is { } file ? new( file, name, TexturesOf( grown.GetValueOrDefault( name, name ) ) ) : null;
	}
	Dictionary<uint, uint> grown;

	/// <summary>Two parts across and three down, each cut into 64 pieces.</summary>
	internal override MapSheet MapSheet => mapSheet ??= (InYankton ? YanktonSheet() : store.Find( "minimap_sea_0_0", ".ytd" ) is null ? null : new( StateSheet.West, StateSheet.North, StateSheet.Part / StateSheet.Cuts, StateSheet.Columns, StateSheet.Rows, ( x, y ) => StateSheet.Piece( SheetPart( x / StateSheet.Cuts, y / StateSheet.Cuts ), x, y ) ))
		is { } sheet ? sheet with
		{
			Picture = name => name is null ? null : StateSheet.Mark( name ), Front = "ring", Arrow = "arrow",
			Inner = 0.477f, Ring = 0.455f, ArrowSize = 0.24f, Near = 130, Far = 260, Empty = InYankton ? new Color( 0.133f, 0.133f, 0.133f ) : new Color( 0.231f, 0.286f, 0.318f )
		} : null;
	MapSheet mapSheet;
	(int Column, int Row, RageTexture Picture) sheetPart = (-1, -1, null);
	/// <summary>One of the six it comes in. The next piece is almost always from the same.</summary>
	RageTexture SheetPart( int column, int row )
	{
		lock ( worldLock )
		{
			if ( (sheetPart.Column, sheetPart.Row) == (column, row) ) return sheetPart.Picture;
			var name = $"minimap_sea_{row}_{column}";
			var made = store.Find( name, ".ytd" ) is { } file ? TextureReader.ReadDictionary( file.ReadResource(), Game ).Values.FirstOrDefault() : null;
			sheetPart = (column, row, made);
			return made;
		}
	}

	/// <summary>What people and bullets go through though it's in there: whoever walks into a bush only makes it move.</summary>
	static readonly HashSet<string> thin = new( StringComparer.OrdinalIgnoreCase ) { "BUSHES", "BUSHES_NOINST", "LEAVES", "TWIGS", "PUDDLE" };
	internal override string[] ReadSolidNames() => Data( "materials/materials", ".dat" ) is { } file ? [.. SolidKinds.ReadList( Encoding.UTF8.GetString( file.Read() ) ).Select( x => thin.Contains( x ) ? "air" : x )] : [];

	internal override SolidMap OpenSolids( WorldMap map )
	{
		// The streets, the ground and the buildings are pieces of their own, and everything else brings what it has along. Some of
		// the pieces are only for bullets, and those for a building's inside are listed as if it stood in the middle of the map.
		var inside = map.Rooms.Select( x => x.Model ).ToHashSet();
		const uint shots = 1;
		// Of the other map only what one version of it has
		var there = InYankton ? SolidsOf( Open.Pieces ) : null;
		if ( !InYankton ) inside.UnionWith( SolidsOf( Excluded ) );
		var pieces = Data( "gta5_cache_y", ".dat" ) is { } cache ? Map7Reader.ReadSolids( cache.Read() ).Where( x => x.Layer != shots && !inside.Contains( x.Name ) && (there is null || there.Contains( x.Name )) ).ToArray() : [];
		if ( pieces.Length == 0 ) Warn( "it doesn't say where the ground is" );
		// Index prop centres once instead of scanning the entire city per streamed square.
		var standing = StandingOn( map, i => map.Kinds[i] is { Solid: true, IsFar: false, Door: false } );
		return new SolidMap( map, square =>
		{
			float x = square.X * SolidMap.Size, y = square.Y * SolidMap.Size;
			bool Here( RVec3 min, RVec3 max ) => min.X < x + SolidMap.Size && max.X > x && min.Y < y + SolidMap.Size && max.Y > y;
			SolidSource Piece( uint name, string key, RVec3 at, RQuat turn ) => new( key, () => store.Find( name, ".ybn" ) is { } file ? Try( file.Name, () => { using var resource = file.OpenResource(); return RageBounds.ReadPiece7( resource ); } ) : null, at, turn, false );
			var found = new List<SolidSource>();
			foreach ( var (name, min, max, _) in pieces ) if ( Here( min, max ) ) found.Add( Piece( name, $"{name:x8}", RVec3.Zero, RQuat.Identity ) );
			foreach ( var r in map.Rooms ) if ( Here( r.Middle - r.Half, r.Middle + r.Half ) ) found.Add( Piece( r.Model, $"{r.Model:x8}@{r.Position.X:0}_{r.Position.Y:0}_{r.Position.Z:0}", r.Position, r.Rotation ) );
			if ( standing.TryGetValue( square, out var nearby ) )
			foreach ( var i in nearby )
			{
				var node = map.Nodes[i];
				found.Add( Prop( map.Kinds[node.Kind], node ) );
			}
			return found;
		} );

		// Apart from the loop above, as what it hands on would otherwise be made for everything in the city, wanted or not
		SolidSource Prop( WorldKind kind, WorldNode node ) => new( $"{kind.Hash:x8}", () => FindWorldFile( kind ) is { File: var file } && file.Extension is ".ydr" or ".yft" ? Try( file.Name, () => { using var resource = file.OpenResource(); return RageBounds.ReadProp7( resource, file.Extension ); } ) : null, node.Position, node.Rotation, true );
	}

	internal override RoadMap ReadRoads()
	{
		var roads = RoadMap.ReadState( area => store.Find( $"nodes{area}", ".ynd" ) is { } file ? Try( file.Name, file.OpenResource ) : null );
		Say( $"{roads.Nodes.Length} road nodes and {roads.Links.Length} links between them" );
		return roads;
	}

	internal override WalkMap OpenWalks() => new( false, WalkTile.StateSize, WalkTile.StateNumber, number => store.Find( WalkTile.StateFile( number ), ".ynv" ) is { } file ? Try( file.Name, () => { using var resource = file.OpenResource(); return WalkTile.ReadState( resource ); } ) : null );

	/// <summary>Both missions send everybody home before they go to North Yankton, so nobody's about there.</summary>
	internal override Func<RVec3, Crowd> ReadPopulace()
	{
		if ( InYankton ) return null;
		RageFile Level( string name ) => store.Find( $"x64/levels/gta5/{name}", ".ymt" ) ?? store.Find( $"levels/gta5/{name}", ".ymt" );
		if ( Level( "zonebind" ) is not { } binds || Level( "popgroups" ) is not { } groups ) return null;
		// Birds and fish are in the same groups, and those don't walk
		var names = Models.Where( x => !x.Value.Tame ).ToDictionary( x => RageHash.Of( x.Key ), x => x.Key );
		string Text( string name, string extension ) => Data( $"levels/gta5/{name}", extension ) is { } file ? Encoding.UTF8.GetString( file.Read() ) : "";
		var people = new StatePopulace( Text( "popzone", ".ipl" ), Text( "popcycle", ".dat" ), new( binds.Read() ), new( groups.Read() ), names.GetValueOrDefault );
		Say( $"who's about in {people.Zones} places, by {people.Timetables} timetables" );
		return place => people.At( place, Gameplay.RageSystem.Hour is >= 0 and var hour ? hour : 12 );
	}
}

/// <summary>Reads what's in several pieces as if it was one, and never has more than one of them.</summary>
sealed class SavedParts( int count, Func<int, byte[]> read ) : Stream
{
	byte[] part = [];
	int next, at;
	public override int Read( byte[] buffer, int offset, int length ) => Read( buffer.AsSpan( offset, length ) );
	public override int Read( Span<byte> into )
	{
		if ( into.Length == 0 ) return 0;
		if ( at == part.Length )
		{
			if ( next == count ) return 0;
			(part, at) = (read( next++ ) ?? throw new IOException( "part of what was saved is gone" ), 0);
		}
		var some = Math.Min( into.Length, part.Length - at );
		part.AsSpan( at, some ).CopyTo( into );
		at += some;
		return some;
	}
	public override bool CanRead => true;
	public override bool CanSeek => false;
	public override bool CanWrite => false;
	public override long Length => throw new NotSupportedException();
	public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
	public override void Flush() { }
	public override long Seek( long offset, SeekOrigin origin ) => throw new NotSupportedException();
	public override void SetLength( long value ) => throw new NotSupportedException();
	public override void Write( byte[] buffer, int offset, int length ) => throw new NotSupportedException();
}

/// <summary>Writes something in pieces, and gives each away once it's full.</summary>
sealed class SavingParts( int size, Action<byte[]> done ) : Stream
{
	readonly byte[] part = new byte[size];
	int at;
	public override void Write( byte[] buffer, int offset, int length ) => Write( buffer.AsSpan( offset, length ) );
	public override void Write( ReadOnlySpan<byte> from )
	{
		while ( from.Length > 0 )
		{
			var some = Math.Min( from.Length, size - at );
			from[..some].CopyTo( part.AsSpan( at ) );
			from = from[some..];
			if ( (at += some) == size ) Give();
		}
	}
	void Give() { if ( at > 0 ) done( part[..at] ); at = 0; }
	protected override void Dispose( bool disposing ) { if ( disposing ) Give(); base.Dispose( disposing ); }
	public override bool CanRead => false;
	public override bool CanSeek => false;
	public override bool CanWrite => true;
	public override long Length => throw new NotSupportedException();
	public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
	public override void Flush() { }
	public override int Read( byte[] buffer, int offset, int length ) => throw new NotSupportedException();
	public override long Seek( long offset, SeekOrigin origin ) => throw new NotSupportedException();
	public override void SetLength( long value ) => throw new NotSupportedException();
}
