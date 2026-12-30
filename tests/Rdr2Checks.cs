using System.Buffers.Binary;
using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;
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

	static void Damaged()
	{
		var random = new Random( 11 );
		(string What, Action<byte[]> Read)[] readers =
		[
			("sounds", x => Awc8.Read( x )), ("a recording", x => Awc8.ReadRecording( x )), ("how a sound is packed", x => Vorbis.Open( x )), ("settings", x => _ = new PsoFile( x )),
			("a cutscene", x => YasReader.Read( x, "x", null, _ => null, _ => null )), ("packed", x => OodleDecoder.Decode( x, new byte[4096], 0, 4096, 4096 )), ("lists of sounds", x => _ = new SoundTable( x, hashed: true, red: true ))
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
					else if ( what == "packed" ) bad[0] = (byte)(random.Next( 2 ) == 0 ? 0x8C : 0xCC);
					else if ( what == "lists of sounds" ) { BinaryPrimitives.WriteUInt32LittleEndian( bad, 98 ); BinaryPrimitives.WriteUInt32LittleEndian( bad.AsSpan( 4 ), (uint)random.Next( 0, 600 ) ); }
				try { read( bad ); }
				catch ( Exception e ) when ( e is IOException or ArithmeticException ) { }
				catch ( Exception e ) { throw new Exception( $"{what}, {bad.Length} bytes: {e.GetType().Name} {e.StackTrace?.Split( '\n' ).FirstOrDefault( x => x.Contains( "RageMounts" ) )?.Trim()}" ); }
			}
	}
}
