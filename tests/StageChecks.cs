using System.Buffers.Binary;
using System.Text;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;

/// <summary>Checks for what goes with the cutscenes, for cover, and for what's on the map besides walls, all made up here.</summary>
static class StageChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "RDR1's credits are read out of the script that lists them", Credits ),
		( "Only the cutscenes that have a song of their own get one", Scores ),
		( "Cover has a name in both games for what's in their hands", CoverNames ),
		( "Doors are told apart, and some things are only out at night", Doors ),
		( "The leads have something to say about each thing in a fight", Lines ),
		( "GTA IV's figures are found with its own list of them", Figures ),
		( "Red Dead's letters are only used off the sheet they were measured on", Letters ),
		( "Every weapon has a place on the wheel, and every place can be pointed at", Wheel ),
		( "A picture that's made smaller stays the same picture", Smaller )
	];

	/// <summary>The part of a Flash movie that matters: the words it uses, and what its script does with them.</summary>
	sealed class Movie( params string[] words )
	{
		readonly List<byte> script = [];

		static byte[] Short( int value ) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian( b, (ushort)value ); return b; }
		void Push( IEnumerable<byte> values ) { byte[] all = [.. values]; script.AddRange( [0x96, .. Short( all.Length ), .. all] ); }
		byte[] Word( string text ) => Array.IndexOf( words, text ) is >= 0 and var at ? [8, (byte)at] : [0, .. Encoding.UTF8.GetBytes( text ), 0];

		/// <summary>list[place].displayName = name, and its type after that, the way the game's own script says it.</summary>
		public Movie Add( int list, int place, string name, string type )
		{
			foreach ( var (what, value) in new[] { ("displayName", name), ("displayType", type) } )
			{
				Push( Word( $"displayOrderObjects{list}" ) );
				script.Add( 0x4E );
				var number = new byte[4];
				BinaryPrimitives.WriteInt32LittleEndian( number, place );
				Push( [7, .. number] );
				script.Add( 0x4E );
				Push( [.. Word( what ), .. Word( value )] );
				script.Add( 0x4F );
			}
			return this;
		}

		public byte[] Done()
		{
			byte[] pool = [.. Short( words.Length ), .. words.SelectMany( x => (byte[])[.. Encoding.UTF8.GetBytes( x ), 0] )];
			// Something that only looks like it comes first
			return [0x88, 0xFF, 0xFF, 1, 0, .. "nothing"u8, 0x88, .. Short( pool.Length ), .. pool, .. script, 0, 0x96, 1];
		}
	}

	static void Credits()
	{
		var movie = new Movie( "displayOrderObjects1", "displayName", "displayType", "EMPLOYEE", "ROLE", "Credit_Makers" )
			.Add( 1, 0, "A STUDIO", "STUDIO_ONE" ).Add( 1, 1, "Credit_Makers", "ROLE" ).Add( 1, 2, "Somebody", "EMPLOYEE" )
			.Add( 1, 3, "Credit_Hero", "CHARACTER" ).Add( 1, 4, "An Actor", "CAST" ).Add( 1, 5, "Left", "EMPLOYEE_DUAL" ).Add( 1, 6, "Right", "EMPLOYEE_DUAL" ).Add( 1, 7, "Alone", "EMPLOYEE_DUAL" )
			.Add( 2, 0, "40", "SPACE" ).Add( 2, 1, "Last", "EMPLOYEE" ).Done();
		var lines = RdrCredits.Read( movie, x => x == "Credit_Makers" ? "Made by" : null );
		Check.Equal( "Studio:A STUDIO,Role:Made by,Name:Somebody,Pair:Hero/An Actor,Pair:Left/Right,Pair:Alone/,Gap:,Name:Last",
			string.Join( ',', lines.Select( x => $"{x.Kind}:{x.Left}{(x.Right is null ? "" : "/" + x.Right)}" ) ) );
		Check.Near( 40, lines[6].Height );
		Check.Near( 64, lines[1].Height );
		Check.Equal( 0, RdrCredits.Read( [1, 2, 3, 0x88, 200, 0], _ => null ).Count );
		Check.Equal( 0, RdrCredits.Read( [], _ => null ).Count );
	}

	static void Scores()
	{
		float Length( string scene ) => scene == "intro_sequence_1" ? 60 : 100;
		CutsceneScore Of( string scene, RageGame game = RageGame.Rdr1 ) => CutsceneScore.For( game, scene, Length );
		Check.Near( 5.5f, Of( "INTRO_Sequence_1" ).From );
		Check.Near( 75.5f, Of( "intro_sequence_2" ).From );
		Check.Near( 187.5f, Of( "intro_sequence_3" ).From );
		Check.True( Of( "intro_sequence_2" ).Titles.Count == 3 && Of( "intro_sequence_1" ).Titles.Count == 0, "the titles are over the wrong one" );
		Check.True( Of( "RCM32_CS04_END" ) is { Credits: true, From: 0 } && Of( "rcm_32_cs04_end" ) is not null, "the last one has no credits" );
		Check.True( Of( "intro_01" ) is null && Of( "intro_sequence_1", RageGame.GtaIv ) is null, "one that needs no song got one" );
	}

	static void CoverNames()
	{
		var pistol = new WeaponSpec( RageGame.GtaIv, "w_glock", "PISTOL", "Pistol", WeaponKind.Pistol );
		var (files, wait, look, blind) = CoverSet.Names( RageGame.GtaIv, new( High: false, Left: true, Edge: true ), pistol );
		Check.Equal( "cover_l_low_corner pistol_idle pistol_peek pistol_blindfire", $"{files[0]} {wait} {look} {blind}" );
		// In the middle of a tall wall there's nothing to look round or fire over
		(files, wait, look, blind) = CoverSet.Names( RageGame.GtaIv, new( High: true, Left: false, Edge: false ), pistol );
		Check.Equal( "cover_r_high_centre pistol_idle", $"{files[0]} {wait}" );
		Check.True( look is null && blind is null, "somebody looks through a wall" );
		var rifle = new WeaponSpec( RageGame.Rdr1, "rifle01x", "RIFLE", "Rifle", WeaponKind.Rifle );
		(files, wait, _, blind) = CoverSet.Names( RageGame.Rdr1, new( High: false, Left: true, Edge: true ), rifle );
		Check.Equal( "rfl_cov gent_col_rfl_lft_stn_look_alert gent_col_rfl_lft_bln_mid_aim", $"{files[0]} {wait} {blind}" );
		foreach ( var name in new[] { wait, blind, "pistol_idle", "rifle_blindfire" } ) Check.True( CoverSet.Wanted( name ), $"'{name}' isn't kept" );
	}

	static void Doors()
	{
		foreach ( var door in new[] { "p_gen_doorstandard32x", "p_arm_doorsaloon01x", "p_gen_gate01x" } ) Check.True( FrontierMap.IsDoor( door ), $"'{door}' isn't a door" );
		foreach ( var other in new[] { "p_gen_vaultdoor01x", "p_gen_doorframe01x", "p_gen_chair03x" } ) Check.True( !FrontierMap.IsDoor( other ), $"'{other}' is a door" );
		var places = new MapDefinitions();
		places.AddIde( Encoding.Latin1.GetBytes( "objs\nbigdoor, shop, 50, 67108864, 0, -1, -1, -1, 1, 1, 1, 0, 0, 0, 2, null\nend\ntobj\nsign, shop, 80, 0, 0, -1, -1, -1, 1, 1, 1, 0, 0, 0, 2, null, 15728703\nend\n" ) );
		var made = places.Archetypes.Values.ToDictionary( x => x.Name );
		Check.True( (made["bigdoor"].Flags & Archetype.Swings) != 0 && made["bigdoor"].Hours == 0, "a door that's always there isn't one" );
		// From eight in the evening until six in the morning
		Check.True( (made["sign"].Hours & 1 << 23) != 0 && (made["sign"].Hours & 1 << 3) != 0 && (made["sign"].Hours & 1 << 12) == 0, $"a sign that's lit at night has {made["sign"].Hours:x}" );
	}

	static void Lines()
	{
		Check.Equal( "PLAYER", LeadLines.Of( RageGame.Rdr1, "player_default" )?.Voice );
		Check.Equal( "PLAYER_JACK", LeadLines.Of( RageGame.Rdr1, "player_jack_default" )?.Voice );
		Check.Equal( "NIKO_NORMAL NIKO_ANGRY", LeadLines.Of( RageGame.GtaIv, "player" ) is { } niko ? $"{niko.Voice} {niko.Angry}" : null );
		foreach ( var pick in new[] { 0, 14, 15, -7, 1000 } ) Check.True( LeadLines.Of( RageGame.GtaIv, "ig_niko", pick ).Cry is var cry && int.Parse( cry[^2..] ) is >= 1 and <= 15, "he cries out in a voice there isn't" );
		Check.True( LeadLines.Of( RageGame.GtaIv, "m_y_cop" ) is null && LeadLines.Of( RageGame.Rdr1, "anc_jake" ) is null && LeadLines.Of( RageGame.Rdr1, null ) is null, "somebody else has a lead's voice" );
		foreach ( var moment in Enum.GetValues<Moment>() )
			foreach ( var rival in Enum.GetValues<Rival>() )
				Check.True( LeadLines.Situations( RageGame.Rdr1, moment, rival ).All( x => x.StartsWith( "PLAYER_" ) || x.StartsWith( "PAIN_" ) || x.StartsWith( "EXERT_" ) ), $"{moment} of {rival} isn't Marston's" );
		Check.Equal( "PLAYER_GUNFIGHT_LAW", LeadLines.Situations( RageGame.Rdr1, Moment.Shoots, Rival.Law )[0] );
		Check.True( LeadLines.Situations( RageGame.GtaIv, Moment.Focused, Rival.Many ).Length == 0, "Niko talks about Dead Eye" );
	}

	static void Figures()
	{
		// Two fonts, of which only the first counts, and only the second part of that
		string Row( IEnumerable<int> numbers ) => string.Join( ' ', numbers );
		var list = $"""
			# made up
			[WHITESPACE]
			8
			[FONT_ID]
			0
			[MAP]
			# A   B  and so on
			{Row( Enumerable.Range( 65, 16 ) )}
			#
			 65 66 67 68 48 49 50 51 52 53 54 55 56 57 45 58
			[/MAP]
			[SUBFONT_1]
			20 31
			[PROP]
			{Row( Enumerable.Repeat( 9, 16 ) )}
			9 9 9 9 14 22 14 14 14 14 14 14 14 14 20 26
			[/PROP]
			[SPACE_BETWEEN_CHARS]
			0 -2 0
			[FONT_ID]
			1
			[SUBFONT_1]
			0 4
			""";
		var font = GameFont.Heading( list.Replace( "\n", "\r\n" ) );
		Check.True( font is not null, "the list wasn't understood" );
		Check.Equal( 11, font.Count );
		Check.Equal( new GameFont.Glyph( 4 * 64, 80, 36, 80, 80, 32 ), font['0'].Value );
		Check.True( font['A'] is null && font[':'] is null, "it has letters of another font" );
		// A narrow one, then one that isn't followed by anything
		Check.Equal( 16 + 36, font.Measure( "10" ) );
		Check.Equal( 0, font.Measure( "" ) );
		Check.True( GameFont.Heading( "[MAP]\n1 2 3\n[/MAP]" ) is null && GameFont.Heading( null ) is null, "something else was taken for the list" );
		// The right part of the sheet, and none of what's next to it
		var sheet = new RageTexture { Name = "font1", Width = 1024, Height = 1024, Mips = 1, Format = RageTextureFormat.Bgra8, Data = new byte[1024 * 1024 * 4] };
		for ( var y = 80; y < 160; y++ ) for ( var x = 0; x < 1024; x++ ) sheet.Data.AsSpan( (y * 1024 + x) * 4, 4 ).Fill( x is >= 256 and < 292 ? (byte)255 : (byte)90 );
		var cut = LetterSheet.Open( font, sheet ).Cut( '0', 0.5f, Ink.White );
		Check.True( cut is { Width: 18, Height: 40 } && cut.Data.All( x => x == 255 ), "a figure isn't cut out right" );
		Check.True( LetterSheet.Open( font, sheet ).Cut( 'A', 1, Ink.White ) is null, "there's a letter it hasn't got" );
	}

	static void Letters()
	{
		var font = GameFont.Narrow;
		Check.True( font.Has( "Double-barreled Shotgun" ) && font.Has( "0123456789/" ), "it lacks letters that are needed" );
		RageTexture Sheet( int moved )
		{
			var made = new RageTexture { Name = "narrow", Width = 1024, Height = 1024, Mips = 1, Format = RageTextureFormat.L8, Data = new byte[1024 * 1024] };
			// Solid blocks do, as long as they're where the letters are
			foreach ( var letter in "0123456789/HgQ" )
			{
				var g = font[letter].Value;
				for ( var y = g.Y; y < g.Y + g.Height; y++ ) for ( var x = g.X; x < g.X + g.Width; x++ ) made.Data[(y + moved) * 1024 + x] = 250;
			}
			return made;
		}
		var sheet = LetterSheet.Open( font, Sheet( 0 ) );
		Check.True( sheet is not null && LetterSheet.Open( font, Sheet( 6 ) ) is null && LetterSheet.Open( font, null ) is null, "it doesn't tell its sheet from others" );
		var letter = sheet.Cut( 'H', 1, Ink.Black );
		int At( int x, int y ) => letter.Data[(y * letter.Width + x) * 4 + 3] << 8 | letter.Data[(y * letter.Width + x) * 4];
		Check.Equal( font['H'].Value.Width + 2 * sheet.Margin, letter.Width );
		Check.True( At( letter.Width / 2, letter.Height / 2 ) == 0xFF00, "the letter isn't black" );
		Check.True( At( 0, 0 ) >> 8 == 0, "there's something in its corner" );
		// All letters stand on one line, and those with a tail reach under it
		Check.True( font['g'].Value is var tail && tail.Up < tail.Height && font['H'].Value is var plain && plain.Up == plain.Height, "they don't stand on a line" );
	}

	static void Wheel()
	{
		for ( var i = 0; i < WeaponDial.Slots; i++ )
		{
			var (x, y) = WeaponDial.Place( (DialSlot)i );
			Check.Equal( (DialSlot)i, WeaponDial.Towards( x * 0.03f, y * 0.03f ) );
			// A little to either side is still that one
			foreach ( var turn in new[] { -0.3f, 0.3f } ) Check.Equal( (DialSlot)i, WeaponDial.Towards( x * MathF.Cos( turn ) - y * MathF.Sin( turn ), x * MathF.Sin( turn ) + y * MathF.Cos( turn ) ) );
		}
		WeaponSpec Of( string model, WeaponKind kind, RageGame game = RageGame.Rdr1 ) => new( game, model, "", "", kind );
		Check.Equal( DialSlot.Fists, WeaponDial.Of( null ) );
		Check.Equal( DialSlot.Rifle, WeaponDial.Of( Of( "repeater_henry01x", WeaponKind.Rifle ) ) );
		Check.Equal( DialSlot.Sniper, WeaponDial.Of( Of( "rifle_explosive01x", WeaponKind.Rifle ) ) );
		Check.Equal( DialSlot.Pistol, WeaponDial.Of( Of( "w_uzi", WeaponKind.Smg, RageGame.GtaIv ) ) );
		Check.Equal( DialSlot.Thrown, WeaponDial.Of( Of( "melee_tomahawk01x", WeaponKind.Blade ) ) );
		foreach ( var kind in Enum.GetValues<WeaponKind>() ) Check.True( WeaponDial.Of( Of( "x", kind ) ) is >= DialSlot.Melee and <= DialSlot.Shotgun and not DialSlot.Fists, $"{kind} has no place" );
		Check.Equal( "radial_rev_lamat", WeaponDial.Picture( "revolver_lemat01x" ) );
		Check.Equal( WeaponDial.Fist, WeaponDial.Picture( null ) );
		Check.True( WeaponDial.Picture( "p_gen_chair01x" ) is null, "a chair has a picture there" );
	}

	static void Smaller()
	{
		var data = new byte[8 * 4 * 4];
		// The left half is blue and solid, and what's clear next to it is red, which mustn't show
		for ( var y = 0; y < 4; y++ ) for ( var x = 0; x < 8; x++ ) (data[(y * 8 + x) * 4], data[(y * 8 + x) * 4 + 2], data[(y * 8 + x) * 4 + 3]) = x < 3 ? ((byte)200, (byte)0, (byte)255) : ((byte)0, (byte)200, (byte)0);
		var small = HudPicture.Fit( new RageTexture { Name = "x", Width = 8, Height = 4, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data }, 4, 2 );
		Check.True( small is { Width: 4, Height: 2, Data.Length: 32 }, "it's another size" );
		Check.Equal( "200 0 255, 200 0 128, 0 0 0", string.Join( ", ", Enumerable.Range( 0, 3 ).Select( x => $"{small.Data[x * 4]} {small.Data[x * 4 + 2]} {small.Data[x * 4 + 3]}" ) ) );
		var tall = new RageTexture { Name = "y", Width = 1, Height = 10, Mips = 1, Format = RageTextureFormat.Bgra8, Data = new byte[40] };
		tall.Data[3 * 4 + 3] = 255;
		Check.Near( 0.4f, HudPicture.Bottom( tall ) );
	}
}
