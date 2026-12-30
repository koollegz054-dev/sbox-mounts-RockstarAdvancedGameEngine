using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Audio;

/// <summary>
/// The music of Red Dead Redemption 2's cutscenes. Their recordings have none: a scene, or the mission it's in, only says which of
/// the game's three thousand small instructions for its music to carry out and when. Those start a song, or a short piece on top of
/// it, or change which of up to twelve layers of the song can be heard. All of that is worked out ahead and put in with the voices.
/// </summary>
internal static class SceneMusic
{
	const int Start = 74, Halt = 75, Change = 76, Several = 78, Once = 82, Mood = 73, Mix = 68, Layers = 12;
	/// <summary>
	/// How loud a song gets under the voices, which are about a tenth, and a short piece, which has a quiet moment to itself. None is
	/// ever louder than it was made. Then how much smaller they're kept while layers are put together, so there's room for all of them.
	/// </summary>
	const float Under = 0.068f, Alone = 0.1f, Most = 0.8f, Room = 0.4f;
	const int Window = 1024;

	/// <summary>One channel of a song: what it's called, which layer it belongs to and which side it's on.</summary>
	public readonly record struct Channel( uint Name, int Layer, float Left, float Right );

	/// <summary>A song or a short piece, for as long as it plays.</summary>
	/// <param name="At">When it starts, in seconds into the recording.</param>
	public sealed record Track( uint Song, string File, Channel[] Channels, float At, bool Short )
	{
		/// <summary>How far into it to begin.</summary>
		public float Skip { get; init; }
		/// <summary>When it's gone, and how long it takes to go before that.</summary>
		public float Until = float.MaxValue, Going = 0;
		/// <summary>How loud each layer is from when on, and how long it takes to get there.</summary>
		public readonly List<(float From, float Over, float[] Loud)> Moods = [];

		/// <summary>How loud a layer is at a time.</summary>
		public float Loud( int layer, float time )
		{
			var now = Short ? 1f : 0f;
			foreach ( var (from, over, loud) in Moods )
			{
				if ( time < from ) break;
				now += (loud[layer] - now) * (over <= 0 ? 1 : Math.Min( 1, (time - from) / over ));
			}
			if ( time > Until - Going ) now *= Going <= 0 ? time < Until ? 1 : 0 : Math.Clamp( (Until - time) / Going, 0, 1 );
			return now;
		}
	}

	/// <summary>Whether a scene has any music at all, going by its name and what it says itself.</summary>
	public static bool Has( string scene, IReadOnlyList<(float At, uint What)> own ) => own.Count > 0 || started.ContainsKey( scene ) || Credits( scene ) > 0;

	/// <summary>The little scenes shown between the names at the very end, which go on under the last song. They're numbered, from the third.</summary>
	static int Credits( string scene ) => scene.StartsWith( "fin2_ext_p", StringComparison.OrdinalIgnoreCase ) && int.TryParse( scene.AsSpan( 10 ), out var part ) && part > 2 ? part - 2 : 0;

	/// <summary>Works out what plays when.</summary>
	/// <param name="own">What the scene says itself.</param>
	/// <param name="things">The game's lists of anything that isn't a sound, and those of sounds.</param>
	/// <param name="length">How long the recording is, in seconds.</param>
	public static List<Track> Plan( string scene, IReadOnlyList<(float At, uint What)> own, IReadOnlyList<SoundTable> things, IReadOnlyList<SoundTable> sounds, float length )
	{
		var result = new List<Track>();
		Track song = null;
		var cues = own.ToList();
		var skip = 0f;
		if ( started.TryGetValue( scene, out var more ) ) cues.InsertRange( 0, more.Select( x => (0f, RageHash.Of( x )) ) );
		if ( Credits( scene ) is > 0 and var part )
		{
			cues.Insert( 0, (0, RageHash.Of( "FIN3_END_CREDITS" )) );
			// How long the names take in between isn't written anywhere, so it's about right
			skip = 45f * part;
		}
		foreach ( var (at, what) in cues.OrderBy( x => x.At ) ) Do( what, at, 0 );
		// The rest is over before anybody hears it
		return [.. result.Where( x => x.At < length && x.Until > x.At )];

		ReadOnlySpan<byte> Record( uint name )
		{
			foreach ( var list in things ) if ( list.Has( name ) ) return list.Record( name );
			return default;
		}
		// Names of things are written the other way around than those of sounds
		uint Named( ReadOnlySpan<byte> record, int at )
		{
			if ( at + 4 > record.Length ) return 0;
			var turned = BinaryPrimitives.ReadUInt32BigEndian( record[at..] );
			return things.Any( x => x.Has( turned ) ) ? turned : BinaryPrimitives.ReadUInt32LittleEndian( record[at..] );
		}

		void Do( uint what, float at, int depth )
		{
			var record = Record( what );
			if ( record.Length < 8 || depth > 3 ) return;
			switch ( record[0] )
			{
				case Several:
				{
					var count = Math.Min( I32( record, 4 ), 16 );
					var steps = new List<uint>();
					for ( var i = 0; i < count && 12 + i * 4 <= record.Length; i++ ) steps.Add( Named( record, 8 + i * 4 ) );
					// One that starts a song and one that changes it can come either way around
					foreach ( var step in steps.OrderBy( x => Record( x ) is { Length: > 0 } one && one[0] == Change ? 1 : 0 ) ) Do( step, at, depth + 1 );
					break;
				}
				case Start when record.Length >= 44:
				{
					var name = (uint)I32( record, 28 );
					at += Math.Clamp( F32( record, 24 ), 0, 120 );
					var over = Fade( I32( record, 40 ), 2 );
					if ( song?.Song != name || at >= song.Until )
					{
						if ( Open( name, at, false ) is not { } next ) return;
						if ( song is not null ) Stop( song, at, Math.Max( over, 1 ) );
						result.Add( song = next with { Skip = skip } );
					}
					Set( song, Named( record, 32 ), at, over );
					break;
				}
				case Change when record.Length >= 44:
				{
					at += Math.Clamp( F32( record, 24 ), 0, 120 );
					// It's been going since before the scene
					if ( song is null && already.TryGetValue( scene, out var before ) && Open( before, at, false ) is { } going ) result.Add( song = going );
					if ( song is not null && at < song.Until ) Set( song, Named( record, 28 ), at, Fade( I32( record, 36 ), 3 ) );
					break;
				}
				case Halt when record.Length >= 32:
					if ( song is not null ) Stop( song, at + Math.Clamp( F32( record, 24 ), 0, 120 ), Fade( I32( record, 28 ), 3 ) );
					break;
				case Once when record.Length >= 32:
					if ( Open( (uint)I32( record, 28 ), at + Math.Clamp( F32( record, 24 ), 0, 120 ), true ) is { } piece ) result.Add( piece );
					break;
			}
		}

		void Stop( Track one, float at, float over ) { if ( at + over < one.Until ) (one.Until, one.Going) = (at + over, over); }

		// Which layers there are, one after the other for as long as each says
		void Set( Track one, uint mood, float at, float over )
		{
			var record = Record( mood );
			if ( record.Length < 156 || record[0] != Mood ) return;
			one.Moods.RemoveAll( x => x.From >= at );
			var first = true;
			for ( var i = 152; i + 24 <= record.Length && at < length; i += 32 )
			{
				var mix = Record( Named( record, i ) );
				if ( mix.Length < 4 + Layers * 2 || mix[0] != Mix ) continue;
				var loud = new float[Layers];
				for ( var k = 0; k < Layers; k++ ) loud[k] = I16( mix, 4 + k * 2 ) is > -9900 and var level ? MathF.Pow( 10, Math.Min( 0, (int)level ) / 2000f ) : 0;
				one.Moods.Add( (at, first ? over : Math.Clamp( F32( record, i + 16 ), 0.02f, 60 ), loud) );
				first = false;
				at += Math.Max( 0, F32( record, i + 8 ) );
			}
		}

		Track Open( uint name, float at, bool once )
		{
			var channels = new List<Channel>();
			string file = null;
			// A song is one thing around as many pairs as it has layers. A short piece is the pair alone, or has that around it too.
			var layer = 0;
			Go( name, 0 );
			return file is null || channels.Count == 0 ? null : new( name, file, [.. channels], at, once );

			void Go( uint sound, int depth )
			{
				ReadOnlySpan<byte> record = default;
				foreach ( var list in sounds ) if ( list.Has( sound ) ) { record = list.Record( sound ); break; }
				if ( record.Length < 12 || depth > 5 ) return;
				if ( record[0] == 12 )
				{
					if ( record.Length < 21 || !files.TryGetValue( (uint)I32( record, 13 ), out var known ) || file is not null && known != file ) return;
					file = known;
					// Where it comes from, in degrees to the right
					var way = I16( record, 9 ) is >= 0 and <= 360 and var degrees ? degrees : 0;
					var (left, right) = way switch { > 180 and < 360 => (1f, 0f), > 0 and < 180 => (0f, 1f), _ => (0.7f, 0.7f) };
					channels.Add( new( Awc7.IdOf( (uint)I32( record, 17 ) ), Math.Min( layer, Layers - 1 ), left, right ) );
					return;
				}
				for ( var i = 8; i + 4 <= record.Length; i++ )
				{
					var next = BinaryPrimitives.ReadUInt32BigEndian( record[i..] );
					if ( next <= 0xFFFFFF || !sounds.Any( x => x.Has( next ) ) ) continue;
					var had = channels.Count;
					Go( next, depth + 1 );
					if ( depth == 0 && channels.Count > had ) layer++;
					if ( channels.Count > had ) i += 3;
				}
			}
		}
	}

	/// <summary>Puts the music in with a scene's recording.</summary>
	/// <param name="find">Gives a file by the archive it's in and its name there, or null.</param>
	/// <param name="say">Told about each song, for finding out what's wrong with one.</param>
	public static RagePcm Add( RagePcm voices, List<Track> tracks, Func<string, string, RageFile> find, Action<string> say = null )
	{
		if ( voices is null || tracks.Count == 0 ) return voices;
		var sound = voices.Channels == 2 ? voices.Samples : Both( voices.Samples );
		var frames = sound.Length / 4;
		var quieter = Aside( sound, frames, voices.Rate );
		foreach ( var track in tracks )
		{
			var first = (int)(track.At * voices.Rate);
			var length = Math.Min( frames / (float)voices.Rate, track.Until ) - track.At;
			var parts = track.File.Split( '/' );
			if ( length <= 0 || find( parts[0], parts[1] ) is not { } file ) { if ( length > 0 ) say?.Invoke( $"'{track.File}' wasn't found" ); continue; }
			// Only what can be heard at some time is unpacked
			var heard = track.Channels.Where( x => track.Short || track.Moods.Any( m => m.From < track.At + length && m.Loud[x.Layer] > 0.004f ) ).ToArray();
			if ( heard.Length == 0 ) continue;
			var names = heard.Select( x => x.Name ).ToArray();
			var piece = new short[Math.Min( (int)(length * voices.Rate) + 1, frames - first ) * 2];
			float whole;
			void Hear( int which, short[] some, int to, int rate ) => Put( piece, voices.Rate, track, heard[which], some, to, rate );
			if ( file.Part is { } part && file.Length > 0 ) whole = Awc8.Follow( part, file.Length, names, track.Skip, length, Hear );
			else { var all = file.Read(); whole = Awc8.Follow( Awc8.Bites( all ), all.Length, names, track.Skip, length, Hear ); }
			var loud = Math.Min( Most, (track.Short ? Alone : Under) / Math.Max( 0.001f, Loudness( piece, voices.Rate ) ) ) / Room;
			for ( var i = 0; i < piece.Length; i++ )
			{
				if ( piece[i] == 0 ) continue;
				var at = first * 2 + i;
				var spot = sound.AsSpan( at * 2, 2 );
				BinaryPrimitives.WriteInt16LittleEndian( spot, ChannelMix.Sample( BinaryPrimitives.ReadInt16LittleEndian( spot ) + piece[i] * loud * quieter[at / 2 / Window] ) );
			}
			say?.Invoke( $"'{track.File}' from {track.At:0.0} s, {heard.Length} of {track.Channels.Length} channels, {Math.Min( length, whole ):0} s of {whole:0}, {loud * Room:0.00} times as loud" );
		}
		return voices with { Channels = 2, Samples = sound };
	}

	static byte[] Both( byte[] one )
	{
		var two = new byte[one.Length * 2];
		for ( var i = 0; i + 1 < one.Length; i += 2 ) (two[i * 2], two[i * 2 + 1], two[i * 2 + 2], two[i * 2 + 3]) = (one[i], one[i + 1], one[i], one[i + 1]);
		return two;
	}

	/// <summary>How much of the music to leave while somebody's talking, for every so many samples. It makes way a little, as it does in the game.</summary>
	static float[] Aside( byte[] sound, int frames, int rate )
	{
		const float leave = 0.68f, talking = 0.014f;
		var result = new float[frames / Window + 1];
		var now = 1f;
		float soon = Window / (rate * 0.12f), late = Window / (rate * 0.9f);
		for ( var i = 0; i < result.Length; i++ )
		{
			double sum = 0;
			int from = i * Window, to = Math.Min( frames, from + Window );
			for ( var k = from; k < to; k += 4 ) { var v = BinaryPrimitives.ReadInt16LittleEndian( sound.AsSpan( k * 4 ) ) / 32768.0; sum += v * v; }
			var talks = to > from && Math.Sqrt( sum / ((to - from + 3) / 4) ) > talking;
			now += ((talks ? leave : 1) - now) * Math.Min( 1, talks ? soon : late );
			result[i] = now;
		}
		return result;
	}

	/// <summary>How loud a piece is where it's loud, from 0 to 1, by the average over a fifth of a second.</summary>
	static float Loudness( short[] piece, int rate )
	{
		var size = Math.Max( 2, rate / 5 * 2 );
		var parts = new List<float>();
		for ( var from = 0; from + size <= piece.Length; from += size )
		{
			double sum = 0;
			for ( var i = from; i < from + size; i += 3 ) sum += (double)piece[i] * piece[i];
			if ( (float)Math.Sqrt( sum / (size / 3) ) / 32768 / Room is > 0.001f and var loud ) parts.Add( loud );
		}
		if ( parts.Count == 0 ) return 0;
		parts.Sort();
		return parts[parts.Count * 4 / 5];
	}

	/// <summary>Adds a few seconds of one channel where they belong.</summary>
	static void Put( short[] piece, int rate, Track track, Channel channel, short[] some, int to, int own )
	{
		const int step = 64;
		// Where these go, with the start of the piece as nothing
		var start = (long)Math.Ceiling( (to / (double)own - track.Skip) * rate );
		var end = Math.Min( piece.Length / 2, (long)Math.Floor( ((to + some.Length - 1) / (double)own - track.Skip) * rate ) + 1 );
		for ( var at = Math.Max( 0, start ); at < end; at += step )
		{
			var stop = Math.Min( end, at + step );
			float a = track.Loud( channel.Layer, track.At + at / (float)rate ) * Room, b = track.Loud( channel.Layer, track.At + stop / (float)rate ) * Room;
			if ( a <= 0 && b <= 0 ) continue;
			var climb = (b - a) / (stop - at);
			for ( var i = at; i < stop; i++, a += climb )
			{
				var place = (i / (double)rate + track.Skip) * own - to;
				var before = (int)place;
				if ( before < 0 || before >= some.Length ) continue;
				var value = (before + 1 >= some.Length ? some[before] : some[before] + (some[before + 1] - some[before]) * (float)(place - before)) * a;
				if ( channel.Left > 0 ) piece[i * 2] = ChannelMix.Sample( piece[i * 2] + value * channel.Left );
				if ( channel.Right > 0 ) piece[i * 2 + 1] = ChannelMix.Sample( piece[i * 2 + 1] + value * channel.Right );
			}
		}
	}

	static float Fade( int thousandths, float otherwise ) => thousandths < 0 ? otherwise : Math.Clamp( thousandths / 1000f, 0.02f, 60 );
	static int I32( ReadOnlySpan<byte> record, int at ) => at + 4 <= record.Length ? BinaryPrimitives.ReadInt32LittleEndian( record[at..] ) : 0;
	static short I16( ReadOnlySpan<byte> record, int at ) => at + 2 <= record.Length ? BinaryPrimitives.ReadInt16LittleEndian( record[at..] ) : (short)0;
	static float F32( ReadOnlySpan<byte> record, int at ) => at + 4 <= record.Length && BinaryPrimitives.ReadSingleLittleEndian( record[at..] ) is var v && float.IsFinite( v ) ? v : 0;

	static string[] Words( string text ) => text.Split( [' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries );

	/// <summary>By the hash the lists of sounds have for each: its archive, and what it's called in there.</summary>
	static readonly Dictionary<uint, string> files = Named();
	static Dictionary<uint, string> Named()
	{
		var made = new Dictionary<uint, string>();
		var archive = "";
		foreach ( var word in Words( Files ) )
		{
			if ( word.StartsWith( "SCORE_", StringComparison.Ordinal ) ) { archive = word; continue; }
			var name = $"{archive}/{(word[0] == '=' ? word[1..] : "bob_" + word)}";
			made[RageHash.Of( name )] = name;
		}
		return made;
	}
	static readonly Dictionary<string, string[]> started = Words( Started ).Select( x => x.Split( '=' ) ).ToDictionary( x => x[0], x => x[1].Split( '+' ), StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, uint> already = Words( Already ).Select( x => x.Split( '=' ) ).SelectMany( x => x[1].Split( '+' ).Select( scene => (scene, Convert.ToUInt32( x[0], 16 )) ) ).ToDictionary( x => x.scene, x => x.Item2, StringComparer.OrdinalIgnoreCase );

	/// <summary>The files those songs are in, without the "bob_" most begin with. The lists only have the hashes of these.</summary>
	const string Files = """
		SCORE_01 12_misty_cove 19_canteen 22_sadie_3_outro_oneshot_2 29_abandoned_mine 29_amb_ow 29_trelawny_1 30_industry_3 gunslinger_duels mudtown_1_native mudtown_3 mudtown_3b_oneshot_2
		mudtown_3b_oneshot_3 mudtown_3b_oneshot_5 mudtown_4_oneshot_6 winter_1 winter_2 winter_4 winter_4_song_2 winter_4_transition_oneshot_1
		SCORE_02 59_cattle_drive 62_odrisc_1_outro_timelapse_oneshot_1 abigail_1 fussar_1_oneshot_1 fussar_1_oneshot_6 fussar_1_pt1 gang_2 gang_2_oneshot_2 gang_3 guarma2_oneshot_1 guarma_2
		guarma_3_oneshot_1 gunslinger_5 mob3 mob3_oneshot_2 mob3_oneshot_opening_cs_2 mob3_part_two mob_5_oneshot_3 native_son_1 native_son_1_oneshot_1 native_son_1_oneshot_6 native_son_3
		SCORE_03 116_braithwaites_3 braithwaites_1 guarma_3 marston_6 marston_6_train_oneshot_1 marston_7 marston_7_oneshot_1 marston_8 mob_1 mob_2 mob_2_oneshot_1 mudtown_2 mudtown_2_oneshot_2
		mudtown_2_oneshot_5 mudtown_5 mudtown_5_oneshot_6 native_3 native_3_oneshot_2_and_5_ic_combo native_3_oneshot_3 native_rc_oneshot_4
		SCORE_04 gang_1_update rc_odd_fellows_1 rc_odd_fellows_1_oneshot_2 rc_odd_fellows_1_oneshot_3 rc_odd_fellows_2 rc_serial_killer_1_oneshot_4 sadie_3 sadie_3_oneshot_10_cs sadie_3_oneshot_3
		sadie_3_oneshot_4 sadie_3_oneshot_9_cs sadie_4 sadie_4_oneshot1 sadie_4_oneshot2 saloon_1 saloon_1_oneshot_2 serial_killer_1_part_2 st_denis_1 st_denis_1_oneshot_11 train_robbery_1
		train_robbery_4 train_robbery_4_oneshot_4
		SCORE_05 dutch_oneshot_2 fin1_option_a_high fin1_option_a_low fin1_option_b_high fin1_option_b_low finale_1_a finale_1_b finale_1_b_money finale_1_b_money_oneshot_1
		finale_1_b_money_oneshot_2 finale_1_b_money_oneshot_3 finale_1_b_money_oneshot_4 finale_1_oneshot_1 finale_1_oneshot_2 finale_1_oneshot_3 finale_1_oneshot_4 finale_1b_oneshot_1 finale_2
		finale_2_oneshot_11 finale_2_oneshot_12 finale_2_oneshot_13 finale_2_oneshot_3 finale_2_oneshot_4 finale_2_oneshot_5 finale_2_oneshot_6 finale_2_oneshot_7 finale_2_oneshot_8
		finale_2_oneshot_9 finale_oneshot_14 industry_3_timelapse2_oneshot industry_3_timelapse_oneshot laramie_1 laramie_1_oneshot_1 marston_2 marston_4 marston_51 odrisc_1_oneshot_1 odriscolls_1
		odriscolls_4 odriscolls_4_oneshot_4 odriscolls_5 odriscolls_5_oneshot_1 odriscolls_5_oneshot_3 utopia_2 war_veteran_1_oneshot_2 war_veteran_2_oneshot_3 war_veteran_3 war_veteran_4_os1
		SCORE_06 edith_downes_21_os2 edith_downes_21_os3 edith_downes_22_os2 endless_summer_2_ct epilogue_pt1_ct fin3_end_credits fussar_2_pt_1 heartlands_3_ct here_kitty_5 lemoyne_4_ct
		marston_53_os1 mary_3 rc_obrother_1 rc_obrother_2 rc_obrother_3 rc_obrother_3_oneshot_2 rc_obrother_3_oneshot_3 rc_obrother_oneshot_2 spirit_animal_high spirit_animal_low stdenis_2 utopia_1
		winter_1_ct
		""";

	/// <summary>What the missions' own scripts start with a scene that says nothing of its music, going by the names of both.</summary>
	const string Started = """
		bou1_mcs2=BOU1_CLIFF_CS brt1_mcs_1=BRT1_BRAITHWAITE_CS brt3_ext=BRT3_FINAL_CS brt3_int=BRT3_START_CS fin1_mcs11=FIN1_MICAH_POUNCE fin1_mcs2=FIN1_SNIPE_OVER_CS fin1_mcs8=FIN1_DUTCH_FLEE_CS
		fus1_int=FUS1_START_CS fus2_mcs3=FUS2_FREE_CS gng1_int=GNG1_START_CS gng2_mcs3=GNG2_SADIE_CS gng3_mcs1=GNG3_BOAT_CS gng3_mcs3=GNG3_AT_PRISON_CS gng3_mcs4=GNG3_HOSTAGE_CS
		gua3_mcs2=GUA3_CAPTAIN_CS ind3_mcs5=IND3_SCUFFLE_CS mar2_mcs4=MAR2_JACK_CS mar5_mcs4=MAR51_ABIGAIL_CS mar6_rsc3=MAR6_TRAIN_CS_OS mar7_mcs2=MAR7_AMBUSH_CS
		mar7_mcs3=MAR7_AMBUSH_ENEMIES_DEAD_CS mob1_mcs2=MOB1_ASK_URCHINS_CS mob1_mcs3a=MOB1_URCHINS_CS mob2_mcs_1=MOB2_INVESTIGATE_NOISE_CS mob5_ext=MOB5_BRONTE_CS_OS mry3_mcs1=MRY3_FATHER_CS
		mry3_mcs2=MRY3_BUYER_CS mud1_mcs_2b=MUD1_WAGON_CS mud2_mcs_1=MUD2_BIG_GUY_CS+MUD2_BIG_GUY_CS_OS mud4_mcs4=MUD4_STOW_ON_HORSE_CS mud5_mcs1=MUD5_ARRIVED_CS nts1_mcs1=NTS1_GET_IN_CANOES_CS
		odr4_int=ODR4_START_CS rabi1_rsc2=RAB1_MILTON_CS rgun2_s1_mcs1=RGUN2_DUEL_CS_START rgun5_s1_int=RGUN5_CS_START rktty_s5_int=RKTTY5_CS_START rmayr_s4_mcs1=RMAYR4_RETURN_CS
		rwarv_s3_mcs1=RWARV3_ALPHA_CS sad4_mcs2=SAD4_BEAR_DEFEATED_CS sal1_mcs2=SAL1_FIND_LENNY_1_CS sal1_mcs3=SAL1_FIND_LENNY_2_CS tre1_mcs0=TRE1_ARRIVE_FIELD_CS trn1_int=TRN1_START_CS
		trn1_mcs1=TRN1_TRAIN_CUTSCENE trn1_mcs2=TRN1_HORSES_CUTSCENE trn4_int=TRN4_START_CS trn4_mcs1=TRN4_TRAIN_CS trn4_mcs4=TRN4_MONEY_GRAB_CS utp1_ext=UTP1_CLOSING_CS utp1_int=UTP1_SHERRIF_CS
		utp1_mcs_1=UTP1_MICAH_CS utp1_mcs_1a=UTP1_BUSTING_OUT_MICAH_CS wnt1_mcs2=WNT1_FIRE_CS wnt2_mcs_2=WNT2_JOHN_CS
		""";

	/// <summary>The song that has been going since before a scene that only has it change, by its hash.</summary>
	const string Already = """
		9be4244c=bou1_mcs2 9597a9f1=ind3_mcs5 31bed540=wnt2_mcs_2 cb926773=mud1_int d45ed113=fus1_mcs1 bb28aeb2=gng2_mcs3 cf031702=gng3_mcs1+gng3_mcs3+gng3_mcs4 9dd5cfa8=brt1_mcs_1
		55a504aa=gua3_mcs2 9990099c=mob1_mcs2+mob1_mcs3a 7534dc8b=mud2_mcs_1 80edbb66=roddf_s2_int 09512d1a=sad3_mcs3+sad3_mcs4+sad3_mcs5 d8a72a11=sad4_mcs1 2ac071f9=sal1_mcs3 601cbfb6=rsklr_s1_ext
		13f8c042=nbd1_mcs3 f17f0f18=fin1_mcs1+fin1_mcs2+fin1_mcs4+fin1_mcs5+fin1_mcs8 034e32b6=fin1_mcs11 9b3c06be=fin2_mcs2+fin2_mcs3 167f12be=mar2_mcs4 dc7ac910=mar5_mcs4 f56d2323=utp2_mcs2
		836dcc87=rwarv_s3_mcs1+rwarv_s4_mcs1 62ccae97=fus2_mcs3 7e0a90c2=mry3_mcs1+mry3_mcs2 8ae6e697=robt_s3_int 6a308187=utp1_ext+utp1_int+utp1_mcs_1+utp1_mcs_1a
		""";
}
