using System.Buffers.Binary;
using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;
using RageMounts.Rdr2;

/// <summary>Checks for what's only in Red Dead Redemption 2, with nothing of the game's in them.</summary>
static class Rdr2Checks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "Red Dead 2's wheel has every weapon somewhere, and points at it", Wheel ),
		( "Red Dead 2's cores have a picture for however full they are", Cores ),
		( "Red Dead 2's leads have something to say in a fight, and nobody else", Lines ),
		( "Red Dead 2's leads have their hair and beards, and Arthur is ill only at the end", Faces ),
		( "Red Dead 2's scenes have their music, and layers of it come and go", Music ),
		( "A picture that's packed in a way that isn't known comes out empty", Unknown ),
		( "Red Dead 2's ground is read its own way, without what's only for bullets", Ground ),
		( "A scene can come in between another's parts, with a sky of its own", Between ),
		( "Red Dead 2's map is as it is early in the story", Early ),
		( "Red Dead 2's files that are damaged are turned down", Damaged )
	];

	static WeaponSpec Gun( WeaponKind kind ) => new( RageGame.Rdr2, "w", "WEAPON_W", "W", kind );

	static void Wheel()
	{
		for ( var i = 0; i < RedDial.Slots; i++ )
		{
			var (x, y) = RedDial.Place( i );
			Check.Equal( i, RedDial.Towards( x, y ) );
			// What's painted for it is on the same side as what it's for
			var part = RedDial.Part( i );
			Check.Equal( true, part.X * x + part.Y * y > 0 );
		}
		Check.Equal( "0 0 5 3 3 3 4 4 4 2 2", string.Join( " ", Enum.GetValues<WeaponKind>().Select( x => RedDial.Of( Gun( x ) ) ) ) );
		Check.Equal( RedDial.Bare, RedDial.Of( null ) );
		Check.Equal( ("weapon_unarmed", "weapon_w"), (RedDial.Drawing( null ), RedDial.Drawing( "WEAPON_W" )) );
	}

	static void Faces()
	{
		const string who = "player_zero";
		static uint Of( string name ) => RageHash.Of( name );
		Piece8 Piece( string name, string picture ) => new( Of( name ), Of( picture ), 0, 0, 0, 0, 0, 0 );
		var bald = new Outfit8( 1, [Piece( "player_zero_head_000", "player_zero_head_000_c0_000_ab" ), Piece( "player_zero_hat_000", "hat" )], [] );
		var usual = Face8.Finish( who, bald );
		// Hair, and three pieces of a beard
		Check.Equal( 6, usual.Pieces.Length );
		Check.Equal( 2, bald.Pieces.Length );
		Check.Equal( true, usual.Pieces.Any( x => x.Drawable == Of( "player_zero_beard_shv_chin_000_03" ) ) );
		// Doing it twice doesn't give him two of them
		Check.Equal( 6, Face8.Finish( who, usual ).Pieces.Length );
		// One that's only clothes has no face to put a beard on, and neither does anybody else
		Check.Equal( 1, Face8.Finish( who, new( 2, [Piece( "coat", "coat" )], [] ) ).Pieces.Length );
		Check.Equal( 2, Face8.Finish( "cs_dutch", bald ).Pieces.Length );

		var ill = Of( "player_zero_headbald_000_c2_000_ab" );
		Check.Equal( (ill, ill, 0u, 0u, 0u), (Face8.In( "fin1_ext", who ), Face8.In( "FIN1_EXT2", who ), Face8.In( "fin1_mcs9", who ), Face8.In( "fin1_ext", "cs_dutch" ), Face8.In( null, null )) );
		var end = Face8.Finish( who, bald, ill );
		Check.Equal( (5, true, false), (end.Pieces.Length, end.Pieces.Any( x => x.Albedo == ill ), end.Pieces.Any( x => x.Drawable == Of( "player_zero_hat_000" ) )) );
	}

	static void Music()
	{
		Check.Equal( (true, true, false, false), (SceneMusic.Has( "trn1_int", [] ), SceneMusic.Has( "fin2_ext_p12", [] ), SceneMusic.Has( "fin2_ext_p2", [] ), SceneMusic.Has( "mud4_int", [] )) );
		Check.Equal( true, SceneMusic.Has( "mud4_int", [(1, 5)] ) );
		// Nothing in the lists means nothing to play, and not an error
		Check.Equal( 0, SceneMusic.Plan( "trn1_int", [(2, 7)], [], [], 60 ).Count );

		var song = new SceneMusic.Track( 1, "SCORE_01/a", [], 10, false );
		float[] first = [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], second = [0, 0.5f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
		song.Moods.Add( (10, 2, first) );
		song.Moods.Add( (20, 4, second) );
		Check.Equal( (0f, 0.5f, 1f, 1f), (song.Loud( 0, 10 ), song.Loud( 0, 11 ), song.Loud( 0, 15 ), song.Loud( 0, 20 )) );
		Check.Equal( (0f, 0f, 0.25f, 0.5f), (song.Loud( 0, 24 ), song.Loud( 1, 19 ), song.Loud( 1, 22 ), song.Loud( 1, 30 )) );
		(song.Until, song.Going) = (40, 5);
		Check.Equal( (0.5f, 0.25f, 0f), (song.Loud( 1, 35 ), song.Loud( 1, 37.5f ), song.Loud( 1, 41 )) );

		var voices = new RagePcm( 0, 48000, 2, new byte[400] );
		Check.Equal( true, ReferenceEquals( voices, SceneMusic.Add( voices, [], ( _, _ ) => null ) ) );
	}

	static void Unknown()
	{
		var junk = Enumerable.Range( 0, 16 ).Select( x => (byte)(x * 37 + 11) ).ToArray();
		Check.Equal( (true, false), (TextureMask.Opens( RageTextureFormat.Dxt5 ), TextureMask.Opens( RageTextureFormat.Bc7 )) );
		Check.Equal( 0, TextureMask.Unpack( RageTextureFormat.Bc7, 4, 4, junk ).Max( x => (int)x ) );
		Check.Equal( true, TextureMask.Unpack( RageTextureFormat.Dxt5, 4, 4, junk ).Max( x => (int)x ) > 0 );
	}

	static void Cores()
	{
		Check.Equal( ("a/core_state_0", "a/core_state_1", "a/core_state_15", "a/core_state_15"), (RedDial.Core( "a", 0 ), RedDial.Core( "a", 0.01f ), RedDial.Core( "a", 1 ), RedDial.Core( "a", 7 )) );
		Check.Equal( ("rpg_meter/rpg_meter_0", "rpg_meter/rpg_meter_99"), (RedDial.Around( -1 ), RedDial.Around( 1 )) );
		Check.Equal( (true, true, false, true), (RedDial.Drawn( RedDial.Under ) > 0, RedDial.Drawn( RedDial.Around( 0.5f ) ) > 0, RedDial.Drawn( "rpg_meter_track/rpg_meter_track_3" ) > 0, RedDial.Drawn( RedDial.Whole ) > RedDial.Drawn( RedDial.Stroke )) );
	}

	static void Lines()
	{
		Check.Equal( ("ARTHUR", "JOHN_PLAYER", true), (LeadLines.Of( RageGame.Rdr2, "player_zero" ).Voice, LeadLines.Of( RageGame.Rdr2, "Player_Three" ).Voice, LeadLines.Of( RageGame.Rdr2, "cs_dutch" ) is null) );
		foreach ( var moment in new[] { Moment.Shoots, Moment.Menaces, Moment.Cries, Moment.Screams, Moment.Strains, Moment.Empty, Moment.Wins } )
			Check.Equal( true, LeadLines.Situations( RageGame.Rdr2, moment, Rival.Law ).Length > 0 );
	}

	static void Ground()
	{
		var file = new byte[16 + 0x1000];
		void Word( int at, uint value ) => BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 16 + at ), value );
		void Half( int at, int value ) => BinaryPrimitives.WriteInt16LittleEndian( file.AsSpan( 16 + at ), (short)value );
		void Real( int at, params float[] values ) { for ( var i = 0; i < values.Length; i++ ) BinaryPrimitives.WriteSingleLittleEndian( file.AsSpan( 16 + at + i * 4 ), values[i] ); }
		const uint here = 0x50000000;
		"RSC8"u8.CopyTo( file );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 8 ), 0x1000 );
		// Three parts: triangles for bullets, the same for everyone, and a box
		file[16 + 0x10] = 6;
		(uint, int)[] places = [(0x70, 0x180), (0x88, 0x1C0)];
		foreach ( var (at, to) in places ) Word( (int)at, here + (uint)to );
		Half( 0x98, 3 );
		Half( 0x9A, 3 );
		uint[] uses = [2, 0x3E, 0x3C];
		for ( var i = 0; i < 3; i++ )
		{
			var part = 0x200 + i * 0x200;
			Word( 0x180 + i * 8, here + (uint)part );
			Word( 0x1C0 + i * 16, uses[i] );
			file[16 + part + 0x10] = (byte)(i == 2 ? 3 : 5);
			Real( part + 0x20, 1, 1, 1 );
			Real( part + 0x30, -1, -1, -1 );
			if ( i == 2 ) { Word( part + 0x4C, 0x71DD ); continue; }
			Real( part + 0x90, 0.5f, 0.5f, 0.5f );
			Real( part + 0xA0, 10, 0, 0 );
			Word( part + 0x88, here + 0x900 );
			Word( part + 0xB0, here + 0xA00 );
			Word( part + 0xD0, 3 );
			Word( part + 0xD4, 1 );
			Word( part + 0xF0, here + 0xB00 );
			file[16 + part + 0x120] = 1;
		}
		// Which kind it is is in the fourth byte, and what's in the first isn't that
		file[16 + 0x900] = 0xFF;
		Half( 0x904, 0 ); Half( 0x906, 1 ); Half( 0x908, 2 );
		Half( 0xA06, 4 ); Half( 0xA0E, 4 );
		Word( 0xB00, 0x092D );
		var solid = RageBounds.ReadPiece7( RageResource.Load( file ) );
		Check.Equal( 13, solid.Count );
		Check.Equal( ("snow", "grass"), (RageBounds.Made8[solid.Materials[0]], RageBounds.Made8[solid.Materials[^1]]) );
		Check.Equal( (new RVec3( 10, 0, 0 ), new RVec3( 12, 0, 0 ), new RVec3( 10, 2, 0 )), (solid.Corners[0], solid.Corners[1], solid.Corners[2]) );
	}

	static void Between()
	{
		static CutsceneSection Part( float start, float length, string clip ) => new() { Start = start, Duration = length, ClipDictionary = clip, CameraCues = [new( start, "a" ), new( start + 1, "b", start + 2 )], Actors = [new() { Index = 1, Cues = [new( start, "c", start + 1 )] }] };
		var scene = new CutsceneDescription { Name = "x", Sections = [Part( 0, 10, "x#0" ), Part( 10, 5, "x#1" )], Lines = [new( 1, 2, "one" ), new( 11, 12, "two" )], Fades = [new( 12, 1, true )], Skies = [new( 2, 6, 4, 6, 0 ), new( 10, 10, float.NaN, float.NaN, 0 )] };
		scene.Insert( new() { Name = "y", Sections = [Part( 0, 7, "x#2" )], Lines = [new( 3, 4, "between" )], Skies = [new( 0, 7, 0, 0, 5 ), new( 0, 7, 17, 17, 0 )] }, 1 );
		Check.Equal( "x#0 0 x#2 10 x#1 17", string.Join( " ", scene.Sections.Select( x => $"{x.ClipDictionary} {x.Start}" ) ) );
		Check.Equal( (22f, 13f, 19f), (scene.Duration, scene.Lines[1].Start, scene.Fades[0].Start) );
		Check.Equal( (18f, 19f, 17f, 18f), (scene.Sections[2].CameraCues[1].Time, scene.Sections[2].CameraCues[1].Stop, scene.Sections[2].Actors[0].Cues[0].Time, scene.Sections[2].Actors[0].Cues[0].Stop) );
		// Nobody in it is taken for somebody who was there before
		Check.Equal( false, scene.Sections[1].Actors[0].Index == scene.Sections[0].Actors[0].Index );
		Check.Equal( ((float?)null, 0u), scene.SkyAt( 1 ) );
		Check.Equal( ((float?)5, 0u), scene.SkyAt( 4 ) );
		Check.Equal( ((float?)6, 0u), scene.SkyAt( 9 ) );
		Check.Equal( ((float?)17, 5u), scene.SkyAt( 12 ) );
		Check.Equal( ((float?)null, 0u), scene.SkyAt( 18 ) );
	}

	static void Early()
	{
		static bool There( string name ) => Start8.Pieces.Contains( RageHash.Of( name ) );
		Check.Equal( (true, true, false, false), (There( "bra_mansion_01" ), There( "bra_mansion_01_lod" ), There( "bra_mansion_burn" ), There( "des_trn3_bridge_end" )) );
		Check.Equal( true, There( "des_trn3_bridge_start" ) );
	}

	static void Damaged()
	{
		var random = new Random( 11 );
		(string What, Action<byte[]> Read)[] readers =
		[
			("sounds", x => Awc8.Read( x )), ("a recording", x => Awc8.ReadRecording( x )), ("how a sound is packed", x => Vorbis.Open( x )), ("settings", x => _ = new PsoFile( x )),
			("a cutscene", x => YasReader.Read( x, "x", null, _ => null, _ => null )), ("packed", x => OodleDecoder.Decode( x, new byte[4096], 0, 4096, 4096 )), ("lists of sounds", x => _ = new SoundTable( x, hashed: true, red: true )),
			("ground", x => RageBounds.ReadPiece7( RageResource.Load( x ) )), ("a piece of the map", x => { var r = RageResource.Load( x ); Map7Reader.Measure( r ); Map7Reader.ReadPiece( r ); Map7Reader.ReadGroves( r ); Map7Reader.ReadGrass( r ); Map7Reader.ReadTypes( r ); })
		];
		foreach ( var (what, read) in readers )
			for ( var i = 0; i < 3000; i++ )
			{
				var bad = new byte[random.Next( 0, 600 )];
				random.NextBytes( bad );
				// Most would stop at the first word otherwise
				if ( bad.Length > 16 && i % 2 == 0 )
					if ( what is "sounds" or "a recording" ) { BinaryPrimitives.WriteUInt32LittleEndian( bad, 0x54414441 ); BinaryPrimitives.WriteUInt32LittleEndian( bad.AsSpan( 8 ), (uint)random.Next( 0, 6 ) ); BinaryPrimitives.WriteUInt32LittleEndian( bad.AsSpan( 12 ), (uint)random.Next( 16, 600 ) ); }
					else if ( what is "settings" or "a cutscene" ) { "PSIN"u8.CopyTo( bad ); BinaryPrimitives.WriteUInt32BigEndian( bad.AsSpan( 4 ), (uint)random.Next( 8, 600 ) ); }
					else if ( what is "ground" or "a piece of the map" ) { "RSC8"u8.CopyTo( bad ); BinaryPrimitives.WriteUInt32LittleEndian( bad.AsSpan( 8 ), (uint)bad.Length - 16 ); if ( bad.Length > 40 ) { bad[32] = (byte)random.Next( 0, 9 ); BinaryPrimitives.WriteUInt32LittleEndian( bad.AsSpan( 32 ), what == "ground" ? bad[32] : 0x50524430u ); } }
					else if ( what == "packed" ) bad[0] = (byte)(random.Next( 2 ) == 0 ? 0x8C : 0xCC);
					else if ( what == "lists of sounds" ) { BinaryPrimitives.WriteUInt32LittleEndian( bad, 98 ); BinaryPrimitives.WriteUInt32LittleEndian( bad.AsSpan( 4 ), (uint)random.Next( 0, 600 ) ); }
				try { read( bad ); }
				catch ( Exception e ) when ( e is IOException or ArithmeticException ) { }
				catch ( Exception e ) { throw new Exception( $"{what}, {bad.Length} bytes: {e.GetType().Name} {e.StackTrace?.Split( '\n' ).FirstOrDefault( x => x.Contains( "RageMounts" ) )?.Trim()}" ); }
			}
	}
}
