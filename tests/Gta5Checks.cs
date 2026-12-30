using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;
using RageMounts.GtaV;

/// <summary>Checks for GTA V's formats, with tiny made up files.</summary>
static class Gta5Checks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "GTA V's archives open, with others inside them", Archives ),
		( "GTA V's locks open, with made up keys", Locks ),
		( "GTA V's resources say how big they are", Pages ),
		( "GTA V's textures read, in both of its editions", Textures ),
		( "GTA V's models read, in both of its editions", Models ),
		( "GTA V's animations unpack every kind of channel", Animations ),
		( "GTA V's cutscenes say who's in them, when and where", Cutscenes ),
		( "GTA V's lights go on and off with each shot", Lamps ),
		( "GTA V's hair is drawn without the shells around it", Hair ),
		( "GTA V's bones that clothes hang on come first", Bones ),
		( "GTA V's packed settings read like those written out", Settings ),
		( "GTA V's display has its pictures cut out along their edges", Display ),
		( "GTA V's letters are drawn from what's around them", Letters ),
		( "GTA V's wheel has every weapon where the game does", Wheel ),
		( "GTA V's guns look for their animations where the game does", Sets ),
		( "GTA V's map comes together, and back from where it's saved", Map ),
		( "GTA V's people are out where and when the game has them", Folk ),
		( "GTA V's colours for one of several houses are the right ones", Tints ),
		( "Models left on old pages are moved, and only when it's worth it", Moving )
	];

	static void Map()
	{
		RVec3 one = new( 1, 1, 1 );
		Type7 Kind( uint name, float radius, float reach, uint flags = 0 ) => new( name, 5, 0, 2, one * -radius, one * radius, default, radius, reach, 0, flags ) { Solid = true };
		var types = new[] { Kind( 10, 40, 900 ), Kind( 11, 20, 200 ), Kind( 12, 1, 60, 1 << 26 ) }.ToDictionary( x => x.Name );
		// A row of houses from afar that stands in for two of them, in the piece of the map above theirs
		Thing7 Thing( uint type, RVec3 at, int parent, bool above, int level, float within = 0, byte tint = 0 ) => new( PackedNode.Of( at, new RQuat( 0, 0, 0.6f, 0.8f ), 1.5f, 1, -1, 0 ), type, parent, above, true, (sbyte)level, within, tint );
		List<Piece7> pieces =
		[
			new( 1, 0, false, [Thing( 10, new( 100, 200, 30 ), -1, false, 1, 150 )], [], [] ),
			new( 2, 1, false, [Thing( 11, new( 90, 200, 30 ), 0, true, 0, 0, 3 ), Thing( 11, new( 110, 200, 30 ), 0, true, 0 ), Thing( 12, new( 95, 190, 30 ), -1, false, 5 )], [], [new( new( 1, 2, 3 ), new( 4, 5, 6 ), 0, 1 )] )
		];
		var map = StateMap.Build( types, pieces, _ => false, x => $"m{x}" );
		string Told( WorldMap from ) => string.Join( " ", Enumerable.Range( 0, from.Nodes.Length ).Select( i => (Node: from.Nodes[i], I: i) ).Where( x => x.Node.Kind >= 0 )
			.Select( x => $"{from.Kinds[x.Node.Kind].Hash}.{from.Kinds[x.Node.Kind].Tint}@{x.Node.Position.X:0},{x.Node.Position.Y:0}*{x.Node.Scale:0.0}{(from.Kinds[x.Node.Kind].Door ? "d" : "")}" ).Order() );
		Check.Equal( "10.0@100,200*1.5 11.0@110,200*1.5 11.3@90,200*1.5 12.0@95,190*1.5d", Told( map ) );
		Check.Equal( 1, map.Walls.Length );
		using var file = new MemoryStream();
		StateMap.Save( map, new BinaryWriter( file ) );
		file.Position = 0;
		var again = StateMap.Load( new BinaryReader( file ), x => $"m{x}" );
		Check.Equal( Told( map ), Told( again ) );
		Check.Equal( (map.Roots.Length, map.Walls[0]), (again.Roots.Length, again.Walls[0]) );
		// Turned as it was, to within what's kept of that
		for ( var i = 0; i < map.Nodes.Length; i++ ) Check.Equal( map.Nodes[i], again.Nodes[i] );
		file.Position = 0;
		file.Write( [1, 2, 3, 4] );
		file.Position = 0;
		Check.True( StateMap.Load( new BinaryReader( file ), x => "" ) is null );
	}

	static void Folk()
	{
		uint H( string name ) => RageHash.Of( name );
		(string, byte, byte, int, uint) Named = ("Name", 11, 7, 0, 0);
		PsoFile Groups()
		{
			var file = new Described().Shape( "CPopGroupList", 32, ("", 12, 0, 0, PsoFile.Hash( "CPopulationGroup" )), ("pedGroups", 13, 0, 8, 0) )
				.Shape( "CPopulationGroup", 32, Named, ("", 12, 0, 0, PsoFile.Hash( "CPopModelAndVariations" )), ("models", 13, 0, 8, 1) ).Shape( "CPopModelAndVariations", 8, Named );
			uint Who( params string[] who ) => file.Block( PsoFile.Hash( "CPopModelAndVariations" ), Described.Fields( who.Length * 8, [.. who.Select( ( x, i ) => (i * 8, (object)H( x )) )] ) );
			uint office = Who( "a_m_y_business_01", "a_f_y_business_01" ), birds = Who( "a_c_pigeon" );
			var groups = file.Block( PsoFile.Hash( "CPopulationGroup" ), Described.Fields( 64, (0, H( "Office" )), (8, office), (16, (ushort)2), (32, H( "Birds" )), (40, birds), (48, (ushort)1) ) );
			return new( file.File( file.Block( PsoFile.Hash( "CPopGroupList" ), Described.Fields( 32, (8, groups), (16, (ushort)2) ) ) ) );
		}
		PsoFile Binds()
		{
			var file = new Described().Shape( "Zones", 16, ("", 12, 0, 0, PsoFile.Hash( "Bind" )), ("zones", 13, 0, 0, 0) ).Shape( "Bind", 16, ("zoneName", 11, 7, 0, 0), ("spName", 11, 7, 8, 0) );
			var all = file.Block( PsoFile.Hash( "Bind" ), Described.Fields( 32, (0, H( "Z_MID" )), (8, H( "DOWNTOWN" )), (16, H( "Z_FAR" )), (24, H( "HILLS" )) ) );
			return new( file.File( file.Block( PsoFile.Hash( "Zones" ), Described.Fields( 16, (0, all), (8, (ushort)2) ) ) ) );
		}
		string Rows( string day, string night ) => string.Join( "\n", Enumerable.Range( 0, 12 ).Select( x => x is >= 4 and < 10 ? day : night ) );
		var cycle = $"// what's what\nPOP_SCHEDULE:\nDOWNTOWN\n// Weekday\n{Rows( "16 40 80 0 0 0 0 0 0 0 peds Office 70 Birds 30 cars VEH_MID 5", "02 04 10 0 0 0 0 0 0 0 peds Birds 9 cars VEH_MID 5" )}\n// Weekend\n{Rows( "1 1 1", "1 1 1" )}\nEND_POP_SCHEDULE\nPOP_SCHEDULE:\nHILLS\n{Rows( "1 1 1 peds Birds 1 cars", "1 1 1 peds Birds 1 cars" )}\nEND_POP_SCHEDULE\n";
		var zones = "zone\nZ_MID, 0.0, 0.0, 0.0, 100.0, 100.0, 50.0, Mid, 0\nZ_FAR, 0.0, 0.0, 0.0, 1000.0, 1000.0, 50.0, Far, 0\nZ_NONE, 0, 0, 0, 5, 5, 5, None, 0\nend\n";
		var known = new[] { "a_m_y_business_01", "a_f_y_business_01" }.ToDictionary( H );
		var people = new RageMounts.Core.World.StatePopulace( zones, cycle, Binds(), Groups(), known.GetValueOrDefault );
		Check.Equal( (2, 2), (people.Zones, people.Timetables) );
		var noon = people.At( new( 50, 50, 10 ), 12 );
		Check.Equal( (56, 80, "a_m_y_business_01=35 a_f_y_business_01=35"), (noon.People, noon.Vehicles, string.Join( " ", noon.Walkers.Select( x => $"{x.Name}={x.Share:0}" ) )) );
		Check.Equal( (6, 0), (people.At( new( 50, 50, 10 ), 2 ).People, people.At( new( 50, 50, 10 ), 2 ).Walkers.Count) );
		// Out here it's the larger one's
		Check.Equal( 2, people.At( new( 500, 500, 10 ), 12 ).People );
	}

	static void Tints()
	{
		// Four pixels across, and two ways to colour it
		var palette = new RageTexture { Name = "pal", Width = 4, Height = 2, Mips = 1, Format = RageTextureFormat.Bgra8, Data = [.. Enumerable.Range( 0, 8 ).SelectMany( x => new byte[] { (byte)(x * 10 + 2), (byte)(x * 10 + 1), (byte)(x * 10), 255 } )] };
		var mesh = new RageMesh { Vertices = (RageVertex[])[new RageVertex { B = 0 }, new RageVertex { B = 129 }, new RageVertex { B = 255 }], Indices = (int[])[0, 1, 2] };
		var colours = palette.Data;
		Palettes7.Tint( mesh, palette, colours, 1 );
		Check.Equal( "40 60 70", string.Join( " ", mesh.Vertices.Select( x => $"{x.R}" ) ) );
	}

	static void Moving()
	{
		const long mb = 1 << 20;
		var book = new RageMounts.Gameplay.PageBook();
		for ( var i = 0; i < 100; i++ ) book.Add( i, mb );
		Check.Equal( (100 * mb, false), (book.Live, book.IsWasteful) );
		Check.Equal( 0, book.Worst( _ => true ).Length );
		// Nearly all of it goes, but for one on each page
		for ( var i = 0; i < 100; i++ ) if ( i % 12 != 5 ) book.Remove( i );
		Check.Equal( (8 * mb, 8 * RageMounts.Gameplay.PageBook.Page, true), (book.Live, book.Held, book.IsWasteful) );
		var moved = 0;
		while ( book.Worst( x => x != 17 ) is { Length: > 0 } worst ) foreach ( var x in worst ) { Check.True( x != 17 ); book.Add( x, mb ); moved++; }
		Check.True( moved is > 3 and < 8 );
		Check.Equal( 8 * mb, book.Live );
		Check.True( book.Held <= 5 * RageMounts.Gameplay.PageBook.Page );
	}

	static void Sets()
	{
		uint H( string name ) => RageHash.Of( name );
		var file = new Described().Shape( "fwClipSetManager", 32, ("clipSets", 16, 1, 0, 0) ).Shape( "Pair", 16, ("Key", 11, 7, 0, 0), ("Item", 12, 3, 8, 0) ).Shape( "fwClipSet", 16, ("fallbackId", 11, 7, 0, 0), ("clipDictionaryName", 11, 7, 8, 0) );
		string[] known = ["weapons@submg@advanced_rifle", "weapons@submg@", "weapons@holster_2h"];
		var each = known.Select( ( x, i ) => file.Block( PsoFile.Hash( "fwClipSet" ), Described.Fields( 16, (0, i + 1 < known.Length ? H( known[i + 1] ) : 0u), (8, H( x )) ) ) ).ToArray();
		var pairs = file.Block( PsoFile.Hash( "Pair" ), Described.Fields( 48, [.. each.SelectMany( ( x, i ) => new (int, object)[] { (i * 16, H( known[i] )), (i * 16 + 8, x) } )] ) );
		var root = file.Block( PsoFile.Hash( "fwClipSetManager" ), Described.Fields( 32, (8, pairs), (16, (ushort)3) ) );
		var sets = new ClipSets7();
		sets.Add( new PsoFile( file.File( root ) ) );
		// An addition's are written out, and go on to those of the main list. The second file isn't there
		sets.Add( MetaText.Read( """
			<fwClipSetManager><clipSets>
			<Item type="fwClipSet" key="anim@weapons@submg@bullpup_rifle"><fallbackId>weapons@submg@</fallbackId><clipDictionaryName>anim@weapons@submg@bullpup_rifle</clipDictionaryName></Item>
			<Item type="fwClipSet" key="round"><fallbackId>round</fallbackId><clipDictionaryName>round_and_round</clipDictionaryName></Item>
			</clipSets></fwClipSetManager>
			""" ) );
		string Files( string set ) => string.Join( " ", sets.Files( set, x => known.FirstOrDefault( name => H( name ) == x ) ) );
		Check.Equal( 5, sets.Count );
		Check.Equal( "weapons@submg@advanced_rifle weapons@submg@ weapons@holster_2h", Files( "weapons@submg@advanced_rifle" ) );
		Check.Equal( "anim@weapons@submg@bullpup_rifle weapons@submg@ weapons@holster_2h", Files( "anim@weapons@submg@bullpup_rifle" ) );
		Check.Equal( "round_and_round", Files( "round" ) );
		Check.Equal( "", Files( null ) );
		// One that's on no list goes by its name
		Check.Equal( "anim@weapons@rifle@lo@pdw weapons@rifle@lo@ weapons@rifle@", Files( "anim@weapons@rifle@lo@pdw" ) );
	}

	/// <summary>Writes numbers in as few bits as a movie does.</summary>
	sealed class MovieWriter
	{
		readonly List<byte> all = [];
		int used;
		public MovieWriter Put( int value, int bits )
		{
			for ( var i = bits - 1; i >= 0; i--, used = (used + 1) % 8 )
			{
				if ( used == 0 ) all.Add( 0 );
				all[^1] |= (byte)((value >> i & 1) << 7 - used);
			}
			return this;
		}
		public MovieWriter Whole() { used = 0; return this; }
		public MovieWriter Bytes( params byte[] bytes ) { Whole(); all.AddRange( bytes ); return this; }
		public MovieWriter Short( int value ) => Bytes( (byte)value, (byte)(value >> 8) );
		public MovieWriter Text( string text ) => Bytes( [.. Encoding.Latin1.GetBytes( text ), 0] );
		/// <summary>All in twentieths, with 16 bits for each.</summary>
		public MovieWriter Box( int left, int right, int top, int bottom ) => Whole().Put( 16, 5 ).Put( left, 16 ).Put( right, 16 ).Put( top, 16 ).Put( bottom, 16 ).Whole();
		public MovieWriter Place( int x, int y, float scale = 1 ) { Whole(); if ( scale == 1 ) Put( 0, 1 ); else Put( 1, 1 ).Put( 24, 5 ).Put( (int)(scale * 65536), 24 ).Put( (int)(scale * 65536), 24 ); return Put( 0, 1 ).Put( 16, 5 ).Put( x, 16 ).Put( y, 16 ).Whole(); }
		public byte[] Done => [.. all];
	}
	static byte[] Movie( params (int Kind, byte[] Data)[] tags ) => [.. Encoding.ASCII.GetBytes( "GFX\b" ), .. new byte[4], 0, 0, 30, 1, 0, .. Tagged( tags ), 0, 0];
	static byte[] Tagged( params (int Kind, byte[] Data)[] tags ) => [.. tags.SelectMany( x => (byte[])[.. BitConverter.GetBytes( (ushort)(x.Kind << 6 | 63) ), .. BitConverter.GetBytes( x.Data.Length ), .. x.Data] )];

	static void Display()
	{
		// A sheet of 16 by 8 that's red up to its middle and blue after it, and a triangle that's cut from the red half: its corners are the upper left, the lower left and the lower right
		var sheet = Enumerable.Range( 0, 16 * 8 ).SelectMany( i => i % 16 < 8 ? new byte[] { 0, 0, 255, 255 } : [255, 0, 0, 255] ).ToArray();
		var shape = new MovieWriter().Short( 10 ).Box( 0, 160, 0, 160 ).Bytes( 1, 0x41 ).Short( 5 ).Place( 0, 0, 20 ).Bytes( 0 ).Put( 1, 4 ).Put( 0, 4 )
			.Put( 0, 1 ).Put( 0b00101, 5 ).Put( 9, 5 ).Put( 0, 9 ).Put( 0, 9 ).Put( 1, 1 )
			.Put( 0b11, 2 ).Put( 7, 4 ).Put( 0, 1 ).Put( 1, 1 ).Put( 160, 9 ).Put( 0b11, 2 ).Put( 7, 4 ).Put( 0, 1 ).Put( 0, 1 ).Put( 160, 9 ).Put( 0b11, 2 ).Put( 7, 4 ).Put( 1, 1 ).Put( -160, 9 ).Put( -160, 9 ).Put( 0, 6 ).Done;
		byte[] Shown( int id, int x ) => new MovieWriter().Bytes( 6 ).Short( 1 ).Short( id ).Place( x, 0 ).Done;
		var one = Tagged( (26, Shown( 10, 0 )), (1, []) );
		var list = Tagged( (1, []), (43, new MovieWriter().Text( $"INT{(int)RageHash.Of( "WEAPON_PISTOL" )}" ).Done), (26, Shown( 11, 40 )), (1, []), (28, [1, 0]), (1, []) );
		var movie = GfxMovie.Open( Movie( (1009, [5, 0, 0, 0, 14, 0, 16, 0, 8, 0, 5, .. Encoding.ASCII.GetBytes( "Sheet" ), 0] ), (2, shape), (39, [11, 0, 1, 0, .. one]), (39, [12, 0, 3, 0, .. list]), (56, new MovieWriter().Short( 1 ).Short( 12 ).Text( "SLOT_WEAPONS_0" ).Done) ) );
		var pieces = movie.Pieces( "SLOT_WEAPONS_0", $"INT{(int)RageHash.Of( "weapon_pistol" )}" );
		Check.Equal( ("Sheet", 2f, 0), (pieces.Single().Sheet, pieces[0].At.X, movie.Pieces( "SLOT_WEAPONS_0", "INT5" ).Count) );
		var picture = FiveDial.Picture( movie, "WEAPON_PISTOL", ( name, from, to ) => (sheet, 16, 0, 8) );
		Check.Equal( (20, 20, true), (picture.Width, picture.Height, FiveDial.Picture( movie, "WEAPON_BAT", null ) is null) );
		string At( int x, int y ) => string.Join( ",", picture.Data.Skip( (y * 20 + x) * 4 ).Take( 4 ) );
		// Red where the triangle is, nothing above it, and nothing of the blue beside it
		Check.Equal( ("0,0,255,255", "0,0,0,0", "0,0,255,255"), (At( 4, 14 ), At( 14, 4 ), At( 12, 16 )) );
		Check.Equal( true, GfxMovie.Open( [1, 2, 3] ) is null );
	}

	static void Letters()
	{
		// A figure that's a plain block of 10 by 20 on the line, once drawn and nine times only pointed at, and a comma that hangs below it with a bend
		const string name = "Made Up";
		byte Small( int value ) => (byte)(value << 1);
		var start = name.Length + 1 + 18;
		byte[] block = [Small( 2 ), Small( -20 ), Small( 12 ), Small( 0 ), Small( 1 ), Small( 2 ), Small( -20 ), 8 << 2, 0 | 10 << 4, 0, 2 | 20 << 4 & 255, 1, 0 | (-10 & 15) << 4, 0xFF, 2 | (-20 & 15) << 4, 0xFE];
		var edges = start + 7;
		byte[] again = [Small( 2 ), Small( -20 ), Small( 12 ), Small( 0 ), Small( 1 ), Small( 2 ), Small( -20 ), (byte)((edges << 1 | 1) << 2 | 1), (byte)((edges << 1 | 1) >> 6)];
		// Down by eight, then back with a bend to the right: the first part has six bits for each, and the second five
		byte[] comma = [Small( 0 ), Small( 0 ), Small( 8 ), Small( 8 ), Small( 1 ), Small( 0 ), Small( 0 ), 4 << 2, 2 | 8 << 4 & 255, 0, 8 | 8 << 4, (byte)(8 >> 4 | (-4 & 31) << 1 | (-8 & 3) << 6), (byte)((-8 & 31) >> 2 | (-4 & 31) << 3)];
		var bytes = new List<byte>();
		var list = new List<byte>();
		void Add( char letter, int step, byte[] shape ) { list.AddRange( BitConverter.GetBytes( (ushort)letter ) ); list.AddRange( BitConverter.GetBytes( (short)step ) ); list.AddRange( BitConverter.GetBytes( start + bytes.Count ) ); bytes.AddRange( shape ); }
		Add( '0', 14, block );
		for ( var figure = '1'; figure <= '9'; figure++ ) Add( figure, 14, again );
		Add( ',', 9, comma );
		var font = OutlineFont.Open( Movie( (1005, [1, 0, .. Encoding.Latin1.GetBytes( name ), 0, 0, 96, 0, 1, 20, 0, 5, 0, 1, 0, .. BitConverter.GetBytes( 11 ), .. BitConverter.GetBytes( bytes.Count ), .. bytes, .. list]) ), name );
		Check.Equal( new OutlineFont.Letter( 2, -20, 12, 0, 14 ), font['7'] );
		Check.Equal( (200, 200), ((int)MathF.Round( font.Fill( '0', 0, -20, 1, 16, 20 ).Sum() ), (int)MathF.Round( font.Fill( '7', 0, -20, 1, 16, 20 ).Sum() )) );
		// A bend that's pulled 8 to the side over a height of 8 has two thirds of the triangle in it
		Check.Equal( 21, (int)MathF.Round( font.Fill( ',', 0, 0, 4, 40, 40 ).Sum() / 16 ) );
		var letters = LetterSheet.Open( font );
		Check.Equal( (20, 26, 42), (letters.Font.Tall, letters.Margin, letters.Font.Measure( "111" ) + 2) );
		var drawn = letters.Cut( '8', 1, Ink.White );
		string At( int x, int y ) => string.Join( ",", drawn.Data.Skip( (y * drawn.Width + x) * 4 ).Take( 4 ) );
		// White inside, dark right beside it, and nothing in the corner
		Check.Equal( ("255,255,255,255", true, "0,0,0,0"), (At( 26 + 6, 26 + 10 ), At( 26, 26 + 10 ).StartsWith( "0,0,0," ) && At( 26, 26 + 10 ) != "0,0,0,0", At( 0, 0 )) );
		Check.Equal( true, OutlineFont.Open( Movie(), name ) is null );
	}

	static void Wheel()
	{
		WeaponSpec Gun( WeaponKind kind, string type = "WEAPON_PISTOL", int clip = 10 ) => new( RageGame.GtaV, "w", type, "", kind ) { Clip = clip };
		Check.Equal( "0 1 2 3 4 4 5 6 7 7 6", string.Join( " ", new[] { WeaponKind.Pistol, WeaponKind.Smg, WeaponKind.Rifle, WeaponKind.Sniper, WeaponKind.Knife, WeaponKind.Club, WeaponKind.Shotgun, WeaponKind.Launcher, WeaponKind.Grenade, WeaponKind.Fire }.Select( x => FiveDial.Of( Gun( x ) ) ).Append( FiveDial.Of( Gun( WeaponKind.Rifle, "WEAPON_MINIGUN" ) ) ) ) );
		// Its own say so themselves
		Check.Equal( (1, FiveDial.Bare), (FiveDial.Of( Gun( WeaponKind.Rifle ) with { Wheel = FiveDial.Named( "WHEEL_SMG" ) } ), FiveDial.Of( null )) );
		for ( var i = 0; i < FiveDial.Slots; i++ ) Check.Equal( i, FiveDial.Towards( FiveDial.Place( i ).X, FiveDial.Place( i ).Y ) );
		const string colours = "# comment\r\nHUD_COLOUR_MICHAEL_DARK\tRGBA\t1 2 3 255\r\nHUD_COLOUR_MICHAEL\t\tRGBA\t102\t51\t255\t255\r\nHUD_COLOUR_FREEMODE HUD_COLOUR_MICHAEL";
		Check.Equal( ((0.4f, 0.2f, 1f), (0.94f, 0.94f, 0.94f)), (FiveDial.Colour( colours, "Player_Zero" ), FiveDial.Colour( colours, "a_m_y_hipster_01" )) );
		// The part at the top, at three dots each: solid between its two edges, and nothing in the middle of the wheel or past its side
		var back = FiveDial.Parts( 3 ).First( x => x.Name == FiveDial.Back );
		int Solid( float x, float y ) => back.Data[((int)((y + FiveDial.Up) * 3) * back.Width + (int)((x + FiveDial.Wide / 2) * 3)) * 4 + 3];
		Check.Equal( (77, 0, 0, 77, 0), (Solid( 0, -160 ), Solid( 0, -120 ), Solid( 0, -204 ), Solid( 60, -170 ), Solid( 75, -150 )) );
	}

	static void Lamps()
	{
		var light = new ListedLight( new StageLight( default, default, new( 1, 1, 1 ), 1, 3, 40 ), null, [31, 36.3f, 50], [36.3f, 44.6f] );
		Check.Equal( (false, true, true, true, false, true), (light.IsOn( 30 ), light.IsOn( 31 ), light.IsOn( 36.3f ), light.IsOn( 40 ), light.IsOn( 45 ), light.IsOn( 90 )) );
		Check.Equal( (false, true, false, true), (light.IsOnBetween( 0, 31 ), light.IsOnBetween( 0, 32 ), light.IsOnBetween( 44.7f, 50 ), light.IsOnBetween( 44.7f, 51 )) );
	}

	static void Hair()
	{
		bool Gone( string shader, float order ) { var m = new RageMaterial { Shader = shader }; Shaders7.Classify( m, 0, order ); return m.Unseen; }
		Check.Equal( (false, true, true), (Gone( "ped_hair_spiked", 0 ), Gone( "ped_hair_spiked", 1 ), Gone( "ped_hair_spiked", 2 )) );
		Check.Equal( false, Gone( "ped", 1 ) );
	}

	static void Bones()
	{
		RageBone Bone( ushort id, int parent ) => new() { Name = $"b{id}", Id = id, Parent = parent };
		var all = new RageSkeleton { Bones = [Bone( 0, -1 ), Bone( 1, 0 ), Bone( 2, 1 ), Bone( 3, 0 ), Bone( 4, 3 )] };
		var sorted = all.WornFirst( x => x == 4 );
		Check.Equal( "0 3 4 1 2", string.Join( " ", sorted.Bones.Select( x => x.Id ) ) );
		Check.Equal( "-1 0 1 0 3", string.Join( " ", sorted.Bones.Select( x => x.Parent ) ) );
	}

	static void Settings()
	{
		var file = new List<byte>( "RBF0"u8.ToArray() );
		var names = new List<string>();
		void Name( string name, byte kind )
		{
			var i = names.IndexOf( name );
			if ( i >= 0 ) { file.Add( (byte)i ); file.Add( kind ); return; }
			file.Add( (byte)names.Count ); file.Add( kind ); names.Add( name );
			file.AddRange( BitConverter.GetBytes( (ushort)name.Length ) ); file.AddRange( Encoding.UTF8.GetBytes( name ) );
		}
		void Open( string name ) { Name( name, 0 ); file.AddRange( new byte[6] ); }
		void Shut() { file.Add( 0xFF ); file.Add( 0xFF ); }
		void Words( string text ) { file.Add( 0xFD ); file.Add( 0xFF ); file.AddRange( BitConverter.GetBytes( text.Length + 1 ) ); file.AddRange( Encoding.UTF8.GetBytes( text ) ); file.Add( 0 ); }
		Open( "CMapParentTxds" );
		foreach ( var (parent, child) in new[] { ("road", "road_dirt"), ("road", "road_wet") } )
		{
			Open( "item" );
			Open( "parent" ); Words( parent ); Shut();
			Open( "child" ); Words( child ); Shut();
			Shut();
		}
		Shut();
		string Pairs( MetaText text ) => string.Join( " ", (text.Name == "CMapParentTxds" ? text : text.Inside.First()).Inside.Select( x => string.Join( ">", x.Inside.Select( y => y.Text ) ) ) );
		var packed = file.ToArray();
		Check.Equal( true, MetaText.IsPacked( packed ) );
		Check.Equal( "road>road_dirt road>road_wet", Pairs( MetaText.Read( packed ) ) );
		var written = MetaText.Read( Encoding.UTF8.GetBytes( "<CMapParentTxds><item><parent>road</parent><child>road_dirt</child></item></CMapParentTxds>" ) );
		Check.Equal( "road>road_dirt", Pairs( written ) );
	}

	/// <summary>Bytes that can be written anywhere, and grow as needed.</summary>
	sealed class Page
	{
		public byte[] Bytes = new byte[64];
		public int End;
		public Page At( int at, params object[] values )
		{
			foreach ( var value in values )
			{
				byte[] next = value switch
				{
					byte b => [b],
					ushort s => BitConverter.GetBytes( s ),
					short s => BitConverter.GetBytes( s ),
					int i => BitConverter.GetBytes( i ),
					uint u => BitConverter.GetBytes( u ),
					float f => BitConverter.GetBytes( f ),
					string t => [.. Encoding.Latin1.GetBytes( t ), 0],
					byte[] all => all,
					_ => throw new ArgumentException( value.GetType().Name )
				};
				if ( at + next.Length > Bytes.Length ) Array.Resize( ref Bytes, (at + next.Length) * 2 );
				next.CopyTo( Bytes, at );
				at += next.Length;
				End = Math.Max( End, at );
			}
			return this;
		}
		/// <summary>Room for something after everything else, and where that is as a pointer.</summary>
		public uint New( int size, int step = 16 ) { End = (End + step - 1) / step * step; var at = End; End += size; if ( End > Bytes.Length ) Array.Resize( ref Bytes, End * 2 ); return RageResource.VirtualBase + (uint)at; }
		public Page To( uint pointer, params object[] values ) => At( (int)(pointer - RageResource.VirtualBase), values );
		public byte[] Whole => Bytes[..End];
	}

	static byte[] Deflated( byte[] data )
	{
		using var output = new MemoryStream();
		using ( var deflate = new DeflateStream( output, CompressionLevel.Fastest, leaveOpen: true ) ) deflate.Write( data );
		return output.ToArray();
	}

	/// <summary>A resource with one page of the smallest size that fits.</summary>
	static byte[] Resource( Page page, int version )
	{
		var size = 0;
		while ( 512 << size + 4 < page.End ) size++;
		// The largest kind of page comes to sixteen of the smallest here
		var flags = (uint)(size | 1 << 17);
		var data = Deflated( [.. page.Whole, .. new byte[(512 << size + 4) - page.End]] );
		var file = new byte[16 + data.Length];
		RageResource.WriteHeader( file, flags | (uint)(version >> 4) << 28, (uint)(version & 15) << 28 );
		data.CopyTo( file, 16 );
		return file;
	}

	static byte[] Archive( params (string Name, byte[] Data, int Kind, uint A, uint B)[] files )
	{
		var names = new Page();
		names.At( 0, "" );
		int Name( string text ) { var at = names.End; names.At( at, text ); return at; }
		// The top folder has one inside it, which has everything
		var list = new Page();
		list.At( 0, 0, 0x7FFFFF00, 1, 1 ).At( 16, Name( "Stuff" ), 0x7FFFFF00, 2, files.Length );
		var blocks = new Page();
		var first = 512 / 512 * 2;
		for ( var i = 0; i < files.Length; i++ )
		{
			var (name, data, kind, a, b) = files[i];
			blocks.End = (blocks.End + 511) / 512 * 512;
			var place = first + blocks.End / 512 | (kind == 2 ? 0x800000 : 0);
			var stored = kind == 0 ? 0 : data.Length;
			blocks.At( blocks.End, data );
			list.At( 32 + i * 16, (ushort)Name( name ), (byte)stored, (byte)(stored >> 8), (byte)(stored >> 16), (byte)place, (byte)(place >> 8), (byte)(place >> 16), a, b );
		}
		var result = new Page().At( 0, 0x52504637, files.Length + 2, names.End, 0x4E45504F ).At( 16, list.Whole ).At( 16 + list.End, names.Whole ).At( first * 512, blocks.Whole );
		return result.Whole;
	}

	static void Archives()
	{
		var text = Encoding.Latin1.GetBytes( string.Concat( Enumerable.Repeat( "San Andreas ", 40 ) ) );
		var page = new Page().At( 0, 1234 );
		var resource = Resource( page, 46 );
		uint flags = BinaryPrimitives.ReadUInt32LittleEndian( resource.AsSpan( 8 ) ), other = BinaryPrimitives.ReadUInt32LittleEndian( resource.AsSpan( 12 ) );
		// Archives have something else where a resource's header should be
		var scrambled = resource.ToArray();
		scrambled.AsSpan( 0, 16 ).Fill( 0xAB );
		var inner = Archive( ("Deep.txt", text, 0, (uint)text.Length, 0) );
		var file = Archive( ("Packed.meta", Deflated( text ), 1, (uint)text.Length, 0), ("Plain.txt", text, 0, (uint)text.Length, 0), ("Moves.ycd", scrambled, 2, flags, other), ("Inner.rpf", inner, 0, (uint)inner.Length, 0) );
		using var stream = new MemoryStream( file );
		var entries = Rpf7Archive.Read( stream, 0, file.Length, "test.rpf", null );
		Check.Equal( "stuff/inner.rpf stuff/moves.ycd stuff/packed.meta stuff/plain.txt", string.Join( " ", entries.Select( x => x.Path ).Order() ) );
		Rpf7Entry Get( string name ) => entries.Single( x => x.Name == name );
		Check.True( Rpf7Archive.ReadFile( stream, Get( "packed.meta" ), null ).SequenceEqual( text ) );
		Check.True( Rpf7Archive.ReadFile( stream, Get( "plain.txt" ), null ).SequenceEqual( text ) );
		var moves = RageResource.Load( Rpf7Archive.ReadFile( stream, Get( "moves.ycd" ), null ) );
		Check.Equal( 46u, moves.Type );
		Check.Equal( 1234, moves.I32( moves.Root ) );
		Check.True( Get( "inner.rpf" ).IsArchive && !Get( "packed.meta" ).IsArchive );
		var within = Get( "inner.rpf" );
		var deep = Rpf7Archive.Read( stream, within.Offset, within.Length, within.Name, null ).Single();
		Check.True( Rpf7Archive.ReadFile( stream, deep, null ).SequenceEqual( text ) );
		Check.Throws<RageFormatException>( () => Rpf7Archive.Read( stream, 0, 40, "test.rpf", null ) );
	}

	/// <summary>Numbers that look random and are always the same.</summary>
	static uint[] Words( uint seed, int count )
	{
		var result = new uint[count];
		uint Next() => (seed = seed * 1103515245 + 12345) >> 16;
		for ( var i = 0; i < count; i++ ) { var high = Next() << 16; result[i] = high | Next(); }
		return result;
	}

	static void Locks()
	{
		// What another reader makes of the same
		byte[] data = [.. Words( 3, 33 ).SelectMany( BitConverter.GetBytes ), .. "xyz"u8];
		var keys = Rpf7Keys.Made( new byte[32], Words( 1, 101 * 68 ), Words( 2, 17 * 16 * 256 ) );
		keys.OpenNamed( data, "Weapons.rpf", 123456 );
		Check.Equal( "10534BBF31C7A111CEC9980C4BD467B53F2B6FC6", Convert.ToHexString( System.Security.Cryptography.SHA1.HashData( data ) ) );
		if ( Environment.GetEnvironmentVariable( "LOCKED" ) is not { } file ) return;
		// The same keys, locked up the way the real ones are
		var opened = Rpf7Keys.Open( [.. Words( 4, 8 ).SelectMany( BitConverter.GetBytes )], File.ReadAllBytes( file ) );
		data = [.. Words( 3, 33 ).SelectMany( BitConverter.GetBytes ), .. "xyz"u8];
		opened.OpenNamed( data, "Weapons.rpf", 123456 );
		Check.Equal( "10534BBF31C7A111CEC9980C4BD467B53F2B6FC6", Convert.ToHexString( System.Security.Cryptography.SHA1.HashData( data ) ) );
		Check.Equal( "9 8 7 6", string.Join( " ", opened.Sound ) );
	}

	static void Pages()
	{
		Check.Equal( 512L, RageResource.PagesOf( 1u << 27 ) );
		Check.Equal( 512L * 16 * 5, RageResource.PagesOf( 5u << 17 ) );
		Check.Equal( 1024L * (256 + 128 + 64 + 32 + 16 + 8 + 4 + 2 + 1), RageResource.PagesOf( 1u << 27 | 1u << 26 | 1u << 25 | 1u << 24 | 1u << 17 | 1u << 11 | 1u << 7 | 1u << 5 | 1u << 4 | 1 ) );
	}

	/// <summary>Writes a texture and gives where it is.</summary>
	static uint Texture( Page page, bool enhanced, string name, int width, int height, int mips, uint format, byte[] pixels )
	{
		uint text = page.New( name.Length + 1 ), data = page.New( pixels.Length ), at = page.New( 0x90 );
		page.To( text, name ).To( data, pixels ).To( at + 0x28, text );
		if ( enhanced ) page.To( at + 0x18, (ushort)width, (ushort)height ).To( at + 0x1F, (byte)format ).To( at + 0x22, (byte)mips ).To( at + 0x38, data );
		else page.To( at + 0x50, (ushort)width, (ushort)height ).To( at + 0x58, format ).To( at + 0x5D, (byte)mips ).To( at + 0x70, data );
		return at;
	}

	static void Textures()
	{
		foreach ( var enhanced in new[] { true, false } )
		{
			var page = new Page();
			page.New( 0x40 );
			var pixels = Enumerable.Range( 0, 40 ).Select( x => (byte)x ).ToArray();
			uint small = Texture( page, enhanced, "Bricks_D", 8, 8, 2, enhanced ? 0x47 : 0x31545844u, pixels ), unknown = Texture( page, enhanced, "odd", 4, 4, 1, 0x99, new byte[16] ), list = page.New( 16 );
			page.To( list, small, 0, unknown, 0 ).At( 0x30, list, 0, (ushort)2, (ushort)2 );
			var read = Texture7Reader.ReadDictionary( RageResource.Load( Resource( page, enhanced ? 5 : 13 ) ) );
			Check.Equal( "bricks_d", string.Join( " ", read.Keys ) );
			var bricks = read["bricks_d"];
			Check.Equal( (8, 8, 2, RageTextureFormat.Dxt1), (bricks.Width, bricks.Height, bricks.Mips, bricks.Format) );
			Check.True( bricks.Data.SequenceEqual( pixels ) );
		}
	}

	static void Models()
	{
		foreach ( var enhanced in new[] { true, false } )
		{
			var page = new Page();
			page.New( 0xD0 );
			uint Pointers( params uint[] to ) { var at = page.New( to.Length * 8 ); for ( var i = 0; i < to.Length; i++ ) page.To( at + (uint)i * 8, to[i], 0 ); return at; }
			uint Text( string text ) { var at = page.New( text.Length + 1 ); page.To( at, text ); return at; }
			// Two bones, the second a metre above the first
			uint bones = page.New( 160 ), skeleton = page.New( 0x70 );
			page.To( bones, 0f, 0f, 0f, 1f, 0f, 0f, 0f ).To( bones + 0x32, (short)-1 ).To( bones + 0x38, Text( "SKEL_ROOT" ) ).To( bones + 0x44, (ushort)0 );
			page.To( bones + 80, 0f, 0f, 0f, 1f, 0f, 0f, 1f ).To( bones + 80 + 0x32, (short)0 ).To( bones + 80 + 0x38, Text( "SKEL_Head" ) ).To( bones + 80 + 0x44, (ushort)31086 );
			page.To( skeleton + 0x20, bones ).To( skeleton + 0x5E, (ushort)2 );
			// One surface with one texture
			uint wall = page.New( 0x60 ), shader = page.New( 0x40 );
			page.To( wall + 0x28, Text( "wall_d" ) );
			if ( enhanced )
			{
				uint list = page.New( 32 );
				page.To( list, (byte)0, (byte)1, (byte)0, (byte)0, (byte)1 ).To( list + 7, (byte)1 ).To( list + 8, RageHash.Of( "DiffuseTex" ), 0u );
				page.To( shader, RageHash.Of( "normal_spec_decal" ) ).To( shader + 0x10, Pointers( wall ) ).To( shader + 0x20, list ).To( shader + 0x39, (byte)2 );
			}
			else
			{
				uint list = page.New( 32 );
				page.To( list, (byte)0 ).To( list + 8, wall ).To( list + 16, RageHash.Of( "DiffuseSampler" ) );
				page.To( shader, list ).To( shader + 8, RageHash.Of( "normal_spec_decal" ) ).To( shader + 0x10, (byte)1, (byte)2 );
			}
			uint group = page.New( 0x30 );
			page.To( group + 0x10, Pointers( shader ), 0, (ushort)1 );
			// A triangle: each corner has a place, a colour, texture coordinates and the second bone
			const int stride = 12 + 4 + 4 + 4 + 8;
			uint corners = page.New( stride * 3 ), layout = page.New( 320 ), vb = page.New( 0x40 ), ib = page.New( 0x40 ), indices = page.New( 6 );
			// The editions put them in a different order
			var (weights, slots, colour) = (12, 16, 20);
			for ( uint i = 0; i < 3; i++ )
				page.To( corners + i * stride, i == 1 ? 1f : 0f, i == 2 ? 1f : 0f, 0f ).To( corners + i * stride + (uint)weights, (byte)255, (byte)0, (byte)0, (byte)0 ).To( corners + i * stride + (uint)slots, (byte)1, (byte)0, (byte)0, (byte)0 )
					.To( corners + i * stride + (uint)colour, (byte)10, (byte)20, (byte)30, (byte)40 ).To( corners + i * stride + 24, i * 0.5f, 1f );
			page.To( indices, (ushort)0, (ushort)1, (ushort)2 );
			if ( enhanced )
			{
				foreach ( var (slot, offset, format) in new[] { (0, 0, 6), (16, weights, 28), (20, slots, 30), (24, colour, 28), (28, 24, 16) } )
					page.To( layout + (uint)slot * 4, offset ).To( layout + 208 + (uint)slot, (byte)stride ).To( layout + 260 + (uint)slot, (byte)format );
				page.To( vb + 8, 3, (ushort)stride ).To( vb + 0x18, corners ).To( vb + 0x38, layout ).To( ib + 8, 3, (ushort)2 ).To( ib + 0x18, indices );
			}
			else
			{
				// Bits for what there is, then four bits each for how it's kept
				page.To( layout, 0b1010111 ).To( layout + 8, 6u | 9u << 4 | 9u << 8 | 9u << 16 | 5u << 24, 0u );
				page.To( vb + 8, (ushort)stride ).To( vb + 0x10, corners ).To( vb + 0x18, 3 ).To( vb + 0x30, layout ).To( ib + 8, 3 ).To( ib + 0x10, indices );
			}
			uint palette = page.New( 4 ), geometry = page.New( 0x98 ), model = page.New( 0x30 ), mapping = page.New( 2 ), lod = page.New( 16 );
			page.To( palette, (ushort)0, (ushort)1 ).To( geometry + 0x18, vb ).To( geometry + 0x38, ib ).To( geometry + 0x58, 3 ).To( geometry + 0x68, palette ).To( geometry + 0x72, (ushort)2 );
			page.To( model + 8, Pointers( geometry ), 0, (ushort)1 ).To( model + 0x20, mapping ).To( model + 0x28, 0x100u, (ushort)0xFF );
			page.To( lod, Pointers( model ), 0, (ushort)1 );
			page.At( 0x10, group ).At( 0x18, skeleton ).At( 0x50, lod ).At( 0x70, 60f );

			var read = Drawable7Reader.ReadDrawable( RageResource.Load( Resource( page, enhanced ? 159 : 165 ) ), "thing" );
			Check.Equal( "SKEL_ROOT:0:-1 SKEL_Head:31086:0", string.Join( " ", read.Skeleton.Bones.Select( x => $"{x.Name}:{x.Id}:{x.Parent}" ) ) );
			Check.Equal( (1, 1, 60f), (read.Lods.Count, read.Materials.Length, read.LodDistances[0]) );
			Check.Equal( ("wall_d", "normal_spec_decal", true, false), (read.Materials[0].Diffuse, read.Materials[0].Shader, read.Materials[0].Transparent, read.Materials[0].AlphaTest) );
			var mesh = read.Lods[0].Single();
			Check.Equal( "0 1 2", string.Join( " ", mesh.Indices ) );
			Check.True( mesh.Skinned );
			var corner = mesh.Vertices[2];
			Check.Equal( (new RVec3( 0, 1, 0 ), 1f, 1f, (byte)10, (byte)40, (byte)1, (byte)255), (corner.Position, corner.U, corner.V, corner.R, corner.A, corner.Bone0, corner.Weight0) );
		}
	}

	/// <summary>Bits one after another, lowest first.</summary>
	sealed class BitWriter
	{
		readonly List<bool> bits = [];
		public int Count => bits.Count;
		public BitWriter Add( uint value, int count ) { for ( var i = 0; i < count; i++ ) bits.Add( (value >> i & 1) != 0 ); return this; }
		public byte[] Bytes( int step = 4 )
		{
			var result = new byte[(bits.Count + step * 8 - 1) / (step * 8) * step];
			for ( var i = 0; i < bits.Count; i++ ) if ( bits[i] ) result[i / 8] |= (byte)(1 << i % 8);
			return result;
		}
	}

	static void Animations()
	{
		// Five frames of a bone that goes along x by steps, along y evenly and is always at the same height, that turns, and
		// of a camera whose angle is one of a few
		const int frames = 5;
		float[] along = [0, 1, 2, 4, 7];
		int[] even = [2, 4, 6, 8, 10];
		var numbers = new Page();
		// Still
		numbers.At( 0, 7f );
		// Whole: nothing here. Steps:
		numbers.At( 4, 4, 0.5f, 0f );
		// Two more, for the turn: x and y are always nothing, and z changes
		numbers.At( 16, 8, 1 / 255f, 0f );
		// Listed: two bits a frame into a list of three, eight bits each
		numbers.At( 28, 2, 8, 1, 1f, 40f, new byte[] { 0, 5, 10, 0 } );
		// Slopes: starts from 2, then two more each time, so the change only changes once
		var slopes = new BitWriter().Add( 0, 1 ).Add( 2, 4 );
		for ( var i = 1; i < frames; i++ ) { var change = i == 1 ? 2u : 0; slopes.Add( change & 1, 1 ).Add( 0, (int)(change >> 1) ).Add( 1, 1 ); if ( change != 0 ) slopes.Add( 0, 1 ); }
		var packed = slopes.Bytes();
		numbers.At( numbers.End, 4 + packed.Length / 4, 1 | 4 << 8 | 1 << 16, 1f, 0f, packed );
		var perFrame = numbers.End;
		int[] listed = [0, 1, 2, 1, 0];
		for ( var i = 0; i < frames; i++ ) numbers.At( perFrame + i * 4, new BitWriter().Add( (uint)(along[i] * 2), 4 ).Add( (uint)(i * 40), 8 ).Add( (uint)listed[i], 2 ).Bytes() );
		// How many of each kind, then for each which track it's for and which part of it.
		var counts = perFrame + frames * 4;
		ushort Item( int track, int part ) => (ushort)(track << 2 | part);
		numbers.At( counts, (ushort)0, (ushort)0, (ushort)3, (ushort)0, (ushort)2, (ushort)1, (ushort)1, (ushort)1, (ushort)0 );
		numbers.At( counts + 18, Item( 0, 2 ), Item( 1, 0 ), Item( 1, 1 ), (ushort)0, Item( 0, 0 ), Item( 1, 2 ), (ushort)0, (ushort)0, Item( 2, 0 ), (ushort)0, (ushort)0, (ushort)0, Item( 0, 1 ), (ushort)0, (ushort)0, (ushort)0, Item( 1, 3 ), (ushort)0, (ushort)0, (ushort)0 );
		// Two more still ones go in front, for the turn
		var data = new Page().At( 0, 7f, 0f, 0f ).At( 12, numbers.Whole[4..] );
		perFrame += 8;

		var page = new Page();
		page.New( 0x40 );
		uint sequence = page.New( 0x20 + data.End ), ids = page.New( 12 ), list = page.New( 8 ), animation = page.New( 0x60 );
		page.To( sequence + 4, data.End ).To( sequence + 0x0C, perFrame ).To( sequence + 0x16, (ushort)frames, (ushort)4 ).To( sequence + 0x1E, (byte)64, (byte)0 ).To( sequence + 0x20, data.Whole );
		page.To( ids, (ushort)31086, (byte)0, (byte)0, (ushort)31086, (byte)1, (byte)1, (ushort)0, (byte)2, (byte)27 ).To( list, sequence );
		page.To( animation + 0x14, (ushort)frames, (ushort)64, 4 / 30f, 99u ).To( animation + 0x40, list, 0, (ushort)1, (ushort)1 ).To( animation + 0x50, ids, 0, (ushort)3, (ushort)3 );
		uint name = page.New( 32 ), clip = page.New( 0x70 ), entry = page.New( 0x20 ), buckets = page.New( 8 );
		page.To( name, "pack:/Player_Zero_dual-3.clip" ).To( clip + 0x10, 1 ).To( clip + 0x18, name ).To( clip + 0x50, animation ).To( clip + 0x58, 0f, 4 / 30f, 1f );
		page.To( entry, 77u, 0, clip ).To( buckets, entry ).At( 0x28, buckets, 0, (ushort)1 );
		var read = Clip7Reader.ReadDictionary( RageResource.Load( Resource( page, 46 ) ), x => throw new Exception( x ) ).Single();
		Check.Equal( ("player_zero_dual-3", 77u, frames), (read.Name, read.Hash, read.Frames) );
		for ( var i = 0; i < frames; i++ )
		{
			var place = read.PositionAtFrame( TrackId.BonePosition, 31086, i ).Value;
			Check.Equal( (along[i], (float)even[i], 7f), (place.X, place.Y, place.Z) );
			var turn = read.RotationAtFrame( TrackId.BoneRotation, 31086, i ).Value;
			Check.Near( i * 40 / 255f, turn.Z );
			Check.Near( MathF.Sqrt( 1 - turn.Z * turn.Z ), turn.W );
			Check.Equal( 40f + listed[i] * 5, read.Value( TrackId.CameraFov, 0, i / read.FrameRate ) );
		}
		Check.Equal( read, RageClip.Find( [read], "player_zero" ) );
		// Part of it is a clip of its own
		var part = read.Named( "part", 1, 2 / 30f, 4 / 30f );
		Check.Equal( (3, 3f), (part.Frames, part.PositionAtFrame( TrackId.BonePosition, 31086, 0 ).Value.X + 1) );
	}

	/// <summary>A file that describes itself, from what kinds of thing there are and one block for each thing.</summary>
	sealed class Described
	{
		readonly List<(string Name, int Size, (string Name, byte Type, byte Kind, int Offset, uint More)[] Entries)> shapes = [];
		readonly List<(uint Name, byte[] Data)> blocks = [];
		public Described Shape( string name, int size, params (string, byte, byte, int, uint)[] entries ) { shapes.Add( (name, size, entries) ); return this; }
		public uint Block( uint name, byte[] data ) { blocks.Add( (name, data) ); return (uint)blocks.Count; }
		static byte[] Big( params object[] values ) => [.. values.SelectMany( x => { var b = x switch { uint u => BitConverter.GetBytes( u ), int i => BitConverter.GetBytes( i ), float f => BitConverter.GetBytes( f ), ushort s => BitConverter.GetBytes( s ), byte one => [one], _ => throw new ArgumentException() }; Array.Reverse( b ); return b; } )];
		public static byte[] Fields( int size, params (int At, object Value)[] values )
		{
			var result = new byte[size];
			foreach ( var (at, value) in values ) Big( value ).CopyTo( result, at );
			return result;
		}
		public byte[] File( uint root, params string[] names )
		{
			static byte[] Section( string name, byte[] data ) => [.. Encoding.Latin1.GetBytes( name ), .. Big( data.Length + 8 ), .. data];
			List<byte> data = [.. new byte[8]], map = [.. Big( root, (ushort)blocks.Count, (ushort)0x7070 )];
			foreach ( var (name, bytes) in blocks ) { map.AddRange( Big( name, data.Count + 8, 0, bytes.Length ) ); data.AddRange( bytes ); }
			List<byte> index = [.. Big( shapes.Count )], bodies = [];
			foreach ( var (name, size, entries) in shapes )
			{
				index.AddRange( Big( PsoFile.Hash( name ), 8 + 4 + shapes.Count * 8 + bodies.Count ) );
				bodies.AddRange( Big( (uint)entries.Length, size, 0 ) );
				foreach ( var e in entries ) bodies.AddRange( Big( e.Name.Length == 0 ? 0x100 : PsoFile.Hash( e.Name ), e.Type, e.Kind, (ushort)e.Offset, e.More ) );
			}
			return [.. Section( "PSIN", [.. data] ), .. Section( "PMAP", [.. map] ), .. Section( "PSCH", [.. index, .. bodies] ), .. Section( "STRF", Encoding.Latin1.GetBytes( string.Join( '\0', names ) + "\0" ) )];
		}
	}

	static void Cutscenes()
	{
		var file = new Described();
		(string, byte, byte, int, uint) Id = ("iObjectId", 5, 0, 8, 0), Name = ("cName", 11, 7, 40, 0), Streamed = ("StreamingName", 11, 7, 48, 0), Each = ("", 12, 3, 0, 0), Number = ("", 7, 0, 0, 0);
		file.Shape( "rage__cutfCutsceneFile2", 200, ("fTotalDuration", 7, 0, 8, 0), ("vOffset", 9, 0, 16, 0), ("fRotation", 7, 0, 32, 0), Each, ("pCutsceneObjects", 13, 0, 48, 3), ("pCutsceneLoadEventList", 13, 0, 64, 3), ("pCutsceneEventList", 13, 0, 80, 3), ("pCutsceneEventArgsList", 13, 0, 96, 3), Number, ("cameraCutList", 13, 0, 112, 8) );
		file.Shape( "rage__cutfPedModelObject", 64, Id, Name, Streamed ).Shape( "rage__cutfCameraObject", 64, Id, Name ).Shape( "rage__cutfAudioObject", 64, Id, Name, ("fOffset", 7, 0, 56, 0) );
		file.Shape( "rage__cutfObjectIdEvent", 56, ("fTime", 7, 0, 16, 0), ("iEventId", 5, 0, 20, 0), ("iEventArgsIndex", 5, 0, 24, 0), ("iObjectId", 5, 0, 48, 0) );
		file.Shape( "rage__cutfObjectVariationEventArgs", 56, ("iObjectId", 5, 0, 32, 0), ("iComponent", 5, 0, 40, 0), ("iDrawable", 5, 0, 44, 0), ("iTexture", 5, 0, 48, 0) );
		uint H( string name ) => RageHash.Of( name );
		uint Thing( string kind, int size, params (int, object)[] fields ) => file.Block( PsoFile.Hash( kind ), Described.Fields( size, fields ) );
		uint michael = Thing( "rage__cutfPedModelObject", 64, (8, 1), (48, H( "player_zero" )) ), guard = Thing( "rage__cutfPedModelObject", 64, (8, 2), (48, H( "s_m_m_security_01" )) ), guard2 = Thing( "rage__cutfPedModelObject", 64, (8, 3), (48, H( "s_m_m_security_01" )) );
		uint camera = Thing( "rage__cutfCameraObject", 64, (8, 4), (40, H( "ExportCamera" )) ), sound = Thing( "rage__cutfAudioObject", 64, (8, 5), (40, H( "heist_int.wav" )), (56, 1.5f) );
		uint play = Thing( "rage__cutfObjectIdEvent", 56, (16, 0f), (20, 28), (24, -1), (48, 5) ), dress = Thing( "rage__cutfObjectIdEvent", 56, (16, 3f), (20, 34), (24, 0), (48, 1) );
		uint outfit = Thing( "rage__cutfObjectVariationEventArgs", 56, (32, 1), (40, 3), (44, 27), (48, 2) );
		uint List( params uint[] to ) => file.Block( 12, Described.Fields( to.Length * 8, [.. to.Select( ( x, i ) => (i * 8, (object)x) )] ) );
		uint things = List( michael, guard, guard2, camera, sound ), events = List( dress, play ), more = List( outfit ), cuts = file.Block( 7, Described.Fields( 8, (0, 4f), (4, 9f) ) );
		uint root = Thing( "rage__cutfCutsceneFile2", 200, (8, 12f), (16, 100f), (20, 200f), (24, 30f), (32, 90f), (48, things), (56, (ushort)5), (80, events), (88, (ushort)2), (96, more), (104, (ushort)1), (112, cuts), (120, (ushort)2) );
		var known = new[] { "player_zero", "s_m_m_security_01" }.ToDictionary( H );
		var scene = Cut7Reader.Read( file.File( root, "ExportCamera", "heist_int.wav" ), "heist_int", known.GetValueOrDefault, x => x != "heist_int-1" );

		Check.Equal( (12f, 3, "there's no 'heist_int-1'"), (scene.Duration, scene.Sections.Count, scene.Notes.Single()) );
		Check.Equal( "0:4:heist_int-0 4:5:heist_int-1 9:3:heist_int-2", string.Join( " ", scene.Sections.Select( x => $"{x.Start}:{x.Duration}:{x.ClipDictionary}" ) ) );
		var first = scene.Sections[0];
		Check.Equal( "1:player_zero:player_zero 2:s_m_m_security_01:s_m_m_security_01 3:s_m_m_security_01:s_m_m_security_01^1", string.Join( " ", first.Actors.Select( x => $"{x.Index}:{x.Model}:{x.Clip}" ) ) );
		Check.Equal( (new RVec3( 100, 200, 30 ), 90f, "exportcamera"), (first.Offset, first.Heading, first.CameraClip) );
		Check.Equal( new SceneRecording( 0, "heist_int", 1.5f ), first.Recordings.Single() );
		Check.Equal( 0, scene.Sections[1].Recordings.Count );
		// What he puts on after three seconds
		Check.Equal( 0, first.Actors[0].Outfit( 2 ).Count );
		Check.Equal( new PedPiece( 27, 2 ), first.Actors[0].Outfit( 3 )[3] );
	}
}
