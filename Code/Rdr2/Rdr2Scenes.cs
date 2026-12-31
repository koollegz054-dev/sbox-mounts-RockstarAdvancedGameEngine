using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Driving;
using RageMounts.Core.Io;
using RageMounts.Mounting;

namespace RageMounts.Rdr2;

public sealed partial class Rdr2Mount
{
	/// <summary>For the scene that was read last, which animations each of its parts plays and where they are.</summary>
	(string Scene, List<Dictionary<uint, HashSet<uint>>> Parts) playing;
	/// <summary>What that scene says of its music.</summary>
	List<(float At, uint What)> music;
	/// <summary>Where another scene comes in between that isn't in its recording: how far into that, and for how long.</summary>
	List<(float At, float Seconds)> pauses = [];

	/// <summary>
	/// What Arthur sees as he goes, which its mission plays once the scene is through: a deer for a good man, and a coyote for
	/// one who wasn't. Both of the ways it ends are in the one scene, so each comes after its own.
	/// </summary>
	static readonly (string Scene, int After, uint Dream, string Animal, string Wears)[] Dreams =
	[
		("fin1_ext", 3, 0xB4F80A8C, "a_c_buck_01", "meta_outfit_animal_spirit_buck"),
		("fin1_ext", 5, 0x27A0872E, "a_c_coyote_01", "meta_outfit_animal_spirit_coyote_a")
	];

	void Dream( CutsceneDescription scene, List<Dictionary<uint, HashSet<uint>>> clips, Func<uint, string> modelOf )
	{
		// A local honor score selects just one of the optional inserts.
		var high = Gameplay.RageSystem.Honor >= 0;
		foreach ( var (_, after, what, animal, wears) in Dreams.Where( x => x.Scene.Equals( scene.Name, StringComparison.OrdinalIgnoreCase ) && (x.After == 3) == high ) )
		{
			if ( scene.Sections.Count < after || store.Find( what, "yas" ) is not { } file )
			{
				Warn( $"{scene.Name}: missing {animal} insert or its section boundary." );
				continue;
			}
			var (dream, more) = Try( file.Name, () => YasReader.Read( file.Read(), scene.Name, null, hash => hash == RageHash.Of( animal ) ? animal : modelOf( hash ), NamesOf, keepUnnamed: true ) );
			if ( dream is null ) continue;
			var actors = dream.Sections.SelectMany( x => x.Actors ).ToArray();
			if ( !actors.Any( x => string.Equals( x.Model, animal, StringComparison.OrdinalIgnoreCase ) ) )
			{
				// A single unlabelled animated ped in the animal insert can still use the selected outfit.
				var anonymous = actors.Where( x => x.Model?.StartsWith( "0x" ) == true && more.Cast.TryGetValue( x.Index, out var entry ) && YasReader.IsPerson( entry ) ).ToArray();
				if ( anonymous.Select( x => x.Index ).Distinct().Count() == 1 )
					foreach ( var actor in anonymous ) actor.Model = animal;
				else Warn( $"{scene.Name}: the {animal} insert has no matching animated animal." );
			}
			for ( var i = 0; i < dream.Sections.Count; i++ )
			{
				var section = dream.Sections[i];
				section.ClipDictionary = $"{scene.Name}#{clips.Count + i}";
				section.Recordings.Clear();
				foreach ( var actor in section.Actors ) if ( string.Equals( actor.Model, animal, StringComparison.OrdinalIgnoreCase ) && actor.Wears == 0 ) actor.Wears = RageHash.Of( wears );
			}
			clips.AddRange( more.Clips );
			var at = after < scene.Sections.Count ? scene.Sections[after].Start : scene.Duration;
			var heard = scene.Sections.LastOrDefault( x => x.Start <= at && x.Recordings.Count > 0 ) is { } from ? from.Recordings[0].Skip + at - from.Start : at;
			// The part after it happens instead, so there it's as it was at first
			if ( after < scene.Sections.Count ) scene.Skies.Insert( scene.Skies.FindLastIndex( x => x.Start < at ) + 1, new( at, at, float.NaN, float.NaN, 0 ) );
			pauses.Insert( 0, (heard, dream.Duration) );
			// Explicit recording seeks also address the padded track.
			foreach ( var part in scene.Sections.Skip( after ) )
				for ( var i = 0; i < part.Recordings.Count; i++ )
				{
					var cue = part.Recordings[i];
					if ( cue.Name == scene.Name && cue.Skip >= heard ) part.Recordings[i] = cue with { Skip = cue.Skip + dream.Duration };
				}
			for ( var i = 0; i < scene.Music.Count; i++ ) if ( scene.Music[i].At >= heard ) scene.Music[i] = (scene.Music[i].At + dream.Duration, scene.Music[i].What);
			scene.Insert( dream, after );
		}
	}
	readonly object sceneLock = new();
	bool propsOpen;

	/// <summary>Nearly everything people hold or sit on in a scene is in one archive of the map's. It's only opened once there's a scene.</summary>
	const string PropsAt = "levels_3.rpf";
	void OpenProps()
	{
		lock ( sceneLock )
		{
			if ( propsOpen ) return;
			propsOpen = true;
			var read = store.Every( RageHash.Of( "_manifest" ), "ymf" ).Count;
			// What the updates have still wins, as this counts for less than any
			if ( Storage.FileExists( PropsAt ) ) Try( PropsAt, () => { store.Add( PropsAt, 5, Matters ); return true; } );
			ReadPlaces( 0 );
		}
	}

	internal override CutsceneDescription ReadCutscene( string name )
	{
		if ( store.Find( $"cutscene@{name}", "yas" ) is not { } file ) return null;
		OpenProps();
		var (scene, more) = Try( file.Name, () => YasReader.Read( file.Read(), name, name, x => people.GetValueOrDefault( x )?.Name, NamesOf ) );
		if ( scene is null ) return null;
		foreach ( var note in scene.Notes.Take( 3 ) ) Warn( $"{name}: {note}" );
		pauses = [];
		Dream( scene, more.Clips, x => people.GetValueOrDefault( x )?.Name );
		ForgetSceneClips( name );
		lock ( mixed ) mixed.Clear();
		lock ( sceneLock ) (playing, music) = ((name, more.Clips), scene.Music);
		foreach ( var actor in scene.Sections.SelectMany( x => x.Actors ) ) actor.Face = Face8.In( name, actor.Model );
		Speak( scene );
		return scene;
	}

	/// <summary>What the animations in a file are called, by the hashes of those.</summary>
	IReadOnlyDictionary<uint, string> NamesOf( uint dictionary )
	{
		lock ( sceneLock )
		{
			if ( clipNames.TryGetValue( dictionary, out var known ) ) return known;
			return clipNames[dictionary] = store.Find( dictionary, "ycd" ) is not { } file ? [] : Try( file.Name, () => file.Take( r => Clip8Reader.Names( r ).ToDictionary( x => x.Key, x => x.Value.Name ) ), [] );
		}
	}
	readonly Dictionary<uint, Dictionary<uint, string>> clipNames = [];

	/// <summary>Finds what's said, in the lists of texts the scene names.</summary>
	void Speak( CutsceneDescription scene )
	{
		var said = new Dictionary<uint, string>();
		foreach ( var name in scene.TextFiles )
			if ( store.Find( name, "yldb" ) is { } file ) Try( file.Name, () => { foreach ( var (id, text) in file.Take( Texts8.Read ) ) said.TryAdd( id, text ); return true; } );
		var lines = new List<SceneLine>();
		foreach ( var line in scene.Lines )
			if ( said.TryGetValue( RageHash.Of( line.Name ), out var text ) ) lines.AddRange( Texts8.Parts( text, line.Start, line.Stop ).Select( x => new SceneLine( x.Start, x.Stop, line.Name, x.Text ) ) );
			else lines.Add( line );
		scene.Lines = lines;
	}

	internal override RageFile FindClips( string name ) => name is null ? null : store.Find( HashOf( name ), "ycd" );

	/// <summary>Those that aren't in a file of their own are in a bundle, and the archives' lists say which. An update can leave some of a bundle out, and then the one before counts.</summary>
	private protected override List<RageClip> ReadFrom( string name, Func<string, bool> wanted, Action<string> report = null )
	{
		if ( name is null ) return null;
		if ( FindClips( name ) is not null ) return base.ReadFrom( name, wanted, report );
		uint bundle;
		lock ( places ) if ( !places.TryGetValue( HashOf( name ), out bundle ) ) return null;
		var files = store.Every( bundle, "ycd" );
		for ( var i = files.Count - 1; i >= 0; i-- )
			if ( Try( $"animations '{name}'", () => files[i].Take( r => Clip8Reader.Holds( r, name ) ? RageClip.ReadDictionary( r, Game, report, wanted, name ) : null ) ) is { } found ) return found;
		return null;
	}

	/// <summary>
	/// The animations of one part of a scene. A file has those of the whole scene, but what they move is in another for every
	/// part, so all that gets read is one of those, and in there only what this part plays. A shot that takes minutes has more of
	/// them, one for every 16 seconds. The later ones are read while it's already playing.
	/// </summary>
	private protected override List<RageClip> ReadAll( string name )
	{
		if ( name.LastIndexOf( '#' ) is not (> 0 and var cut) || !int.TryParse( name.AsSpan( cut + 1 ), out var number ) ) return base.ReadAll( name );
		Dictionary<uint, HashSet<uint>> requests;
		lock ( sceneLock )
		{
			if ( !name.AsSpan( 0, cut ).Equals( playing.Scene, StringComparison.OrdinalIgnoreCase ) || number >= playing.Parts.Count ) return [];
			requests = playing.Parts[number];
		}
		var result = new List<RageClip>();
		foreach ( var (file, wanted) in requests ) result.AddRange( SectionClips( name, file, wanted ) );
		return result;
	}

	List<RageClip> SectionClips( string name, uint inside, HashSet<uint> wanted )
	{
		if ( store.Find( inside, "ycd" ) is not { } file ) { Warn( $"the animations of '{name}' weren't found" ); return []; }
		return Try( file.Name, () => file.Take( r =>
		{
			var names = Clip8Reader.Names( r );
			var needed = wanted.Where( names.ContainsKey ).SelectMany( x => names[x].Plays ).Where( x => x.Animation != 0 && x.Start < Soon ).Select( x => x.Animation ).ToHashSet();
			var called = wanted.Where( names.ContainsKey ).Select( x => names[x].Name ).ToHashSet();
			var moves = new Dictionary<uint, RageClip>();
			var index = IndexOf( inside, r );
			Dictionary<uint, RageClip> Read( uint beside, HashSet<uint> some ) => store.Find( beside, "yad" ) is not { } part ? []
				: Try( part.Name, () => part.Take( x => Clip8Reader.ReadAnimations( x, y => Warn( $"{name}: {y}" ), some.Contains ) ), [] );
			foreach ( var beside in needed.Select( x => index.GetValueOrDefault( x ) ).Where( x => x != 0 ).Distinct() )
				foreach ( var (hash, clip) in Read( beside, needed ) ) moves.TryAdd( hash, clip );
			var rest = new List<(uint Animation, Action<RageClip> Put)>();
			var clips = Clip8Reader.ReadDictionary( r, x => Warn( $"{name}: {x}" ), called.Contains, x => moves.GetValueOrDefault( x ), ( x, put ) => rest.Add( (x, put) ) );
			if ( rest.Count > 0 ) _ = GameTask.RunInThreadAsync( () =>
			{
				foreach ( var file in rest.GroupBy( x => index.GetValueOrDefault( x.Animation ) ).Where( x => x.Key != 0 ) )
				{
					var found = Read( file.Key, [.. file.Select( x => x.Animation )] );
					foreach ( var (animation, put) in file ) if ( found.TryGetValue( animation, out var clip ) ) put( clip );
				}
			} );
			return clips;
		} ), [] );
	}
	/// <summary>How many seconds of a part have to be there before it starts.</summary>
	const float Soon = 16.5f;

	/// <summary>Which of the files beside one with a scene's animations each of those is in. It doesn't say, but there are only a few and they're small.</summary>
	Dictionary<uint, uint> IndexOf( uint dictionary, RageResource r )
	{
		lock ( sceneLock )
		{
			if ( indexed.File == dictionary ) return indexed.Index;
			var index = new Dictionary<uint, uint>();
			var beside = Clip8Reader.Beside( r );
			var has = new uint[beside.Count][];
			SideBySide( has.Length, i => has[i] = store.Find( beside[i], "yad" ) is { } file ? Try( file.Name, () => file.Take( Clip8Reader.Has ), [] ) : [] );
			for ( var i = 0; i < has.Length; i++ ) foreach ( var hash in has[i] ) index.TryAdd( hash, beside[i] );
			indexed = (dictionary, index);
			return index;
		}
	}
	(uint File, Dictionary<uint, uint> Index) indexed;

	// ---- Sounds

	readonly HashSet<string> soundsOpen = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Opens one of the archives of sounds, by its name.</summary>
	void OpenSounds( string name )
	{
		lock ( soundsOpen )
		{
			var path = name == "audio_rel" ? $"x64/audio/{name}.rpf" : $"x64/audio/sfx/{name}.rpf";
			if ( soundsOpen.Add( name ) && Storage.FileExists( path ) ) Try( path, () => { sounds.Add( path, 0, ( _, _ ) => true ); return true; } );
		}
	}

	internal override Recording ReadCutsceneAudio( string name )
	{
		OpenSounds( "CUTSCENE_MASTERED_ONLY" );
		if ( (sounds.Find( $"{name}_mastered_only.awc" ) ?? sounds.Find( $"{name}.awc" )) is not { } file ) { Warn( $"no recording was found for '{name}'" ); return null; }
		lock ( mixed )
			// Every part of a scene that doesn't simply go on asks for all of it again
			if ( mixed.TryGetValue( name, out var known ) && known.TryGetTarget( out var before ) ) return before;
		return Try( file.Name, () =>
		{
			if ( file.Look( x => Awc8.ReadRecording( x ) ) is not { } pcm ) return null;
			// Avoid doubling a baked score. Some installations have dialogue-only masters,
			// so allow opting back into separate score playback on the next scene.
			var recording = Paused( name, pcm );
			var mastered = file.Name.EndsWith( "_mastered_only.awc", StringComparison.OrdinalIgnoreCase );
			// The finale's master has dialogue and effects. Its existing score is separate.
			var finale = name.StartsWith( "fin1_ext", StringComparison.OrdinalIgnoreCase );
			var made = new Recording( mastered && !finale && !Gameplay.RageSystem.SeparateScore ? recording : Scored( name, recording ), null );
			lock ( mixed ) mixed[name] = new( made );
			return made;
		} );
	}
	readonly Dictionary<string, WeakReference<Recording>> mixed = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Leaves quiet in a recording for as long as something else is seen.</summary>
	RagePcm Paused( string name, RagePcm heard )
	{
		List<(float At, float Seconds)> all;
		lock ( sceneLock ) all = playing.Scene == name ? pauses : [];
		if ( all.Count == 0 ) return heard;
		using var made = new System.IO.MemoryStream( heard.Samples.Length );
		int frame = heard.Channels * 2, from = 0;
		foreach ( var (at, seconds) in all )
		{
			var to = Math.Clamp( (int)(at * heard.Rate) * frame, from, heard.Samples.Length / frame * frame );
			made.Write( heard.Samples, from, to - from );
			// It can end before the picture does
			made.Write( new byte[(Math.Max( 0, (int)(at * heard.Rate) - to / frame ) + (int)(seconds * heard.Rate)) * frame] );
			from = to;
		}
		made.Write( heard.Samples, from, heard.Samples.Length - from );
		return heard with { Samples = made.ToArray() };
	}

	/// <summary>Adds a scene's music to its recording, which only has what's said and done in it. It's as it was if there's none, or that can't be read.</summary>
	RagePcm Scored( string name, RagePcm voices )
	{
		IReadOnlyList<(float, uint)> own = Array.Empty<(float, uint)>();
		lock ( sceneLock ) if ( playing.Scene == name && music is not null ) own = music;
		if ( !SceneMusic.Has( name, own ) ) return voices;
		return Try( $"the music of '{name}'", () =>
		{
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var (script, things) = Sounds.Lists;
			var tracks = SceneMusic.Plan( name, own, things, script.Lists, voices.Samples.Length / 2f / voices.Channels / voices.Rate );
			var result = SceneMusic.Add( voices, tracks, ( archive, song ) => { OpenSounds( archive ); return sounds.Find( $"{song}.awc" ); }, x => Say( $"{name}: {x}" ) );
			if ( tracks.Count > 0 ) Say( $"{name} has {tracks.Count} pieces of music, put in within {clock.ElapsedMilliseconds} ms" );
			return result;
		}, voices );
	}

	/// <summary>The files of sounds that what anybody does is made of, but for the shots of most guns.</summary>
	static readonly string[] Resident =
	[
		"RDR3.Resident/weapons", "RDR3.Resident/foley", "RDR3.Resident/frontend", "RDR3.Resident/general", "RESIDENT/melee", "RESIDENT/explosions", "RESIDENT/movement", "RESIDENT/collision",
		"RESIDENT/feet_materials", "RESIDENT/feet_resident"
	];
	/// <summary>
	/// Which file each gun's shots are in. The lists have hashes of names with the archive's in front and the archive has ones
	/// without, so neither says anything about the other. Which recordings are in each does.
	/// </summary>
	static readonly Dictionary<uint, uint> Shots = new()
	{
		[0x83136936] = 0x1055CE41, [0x3D9AB9DF] = 0x2423D8A4, [0x6350D4AE] = 0x2D3AD37C, [0x16C5BAAF] = 0x366BFE0A, [0x8E1EF46C] = 0x4053E585, [0x3F4F69D3] = 0x42FD18D8, [0x91907217] = 0x4636405B, [0xAA005E42] = 0x471423AE,
		[0x5C0136D7] = 0x65652671, [0x65DEA746] = 0x757E2C3B, [0xDA8E3D06] = 0x81A026B4, [0x136C583D] = 0x85CA4B45, [0xFBCC5F8E] = 0xA10B8644, [0x439AF092] = 0xC03C341C, [0x9568DC86] = 0xC49A59AF, [0x64CC9B45] = 0xC67190D8,
		[0xD9B1AA92] = 0xD63D76AD, [0x2FD8B28A] = 0xF4BA5BA1
	};

	internal override (List<SoundTable> Sounds, List<SoundTable> Things) ReadSoundLists()
	{
		OpenSounds( "audio_rel" );
		List<SoundTable> Read( params uint[] names ) => [.. names.Select( x => sounds.Find( x, "" ) ).OfType<RageFile>().Select( x => Try( x.Name, () => new SoundTable( x.Read(), hashed: true, red: true ) ) ).OfType<SoundTable>()];
		var lists = (Sounds: Read( 0x5F029518, 0x5755B81D ), Things: Read( 0x2E014B0D ));
		if ( lists.Sounds.Count == 0 || lists.Things.Count == 0 ) Warn( "its lists of sounds weren't found, so weapons will be silent" );
		else
		{
			foreach ( var name in Resident ) lists.Sounds[0].Banks[RageHash.Of( name )] = name;
			foreach ( var (list, file) in Shots ) lists.Sounds[0].Banks[list] = $"WEAPONS_PLAYER/0x{file:x8}";
		}
		return lists;
	}
	/// <summary>Only the leads have anything to say so far, and where that is is known.</summary>
	internal override byte[] ReadSpeechList() => null;

	/// <summary>Which files each of the leads' voices is in, with what they say in a fight first.</summary>
	static readonly Dictionary<string, string[]> Spoken = new( StringComparer.OrdinalIgnoreCase )
	{
		["ARTHUR"] = ["arthur_normal_combat", "arthur_combat", "arthur_normal_01", "arthur_normal_02", "arthur_normal_03", "arthur_normal_04", "arthur_normal_05", "arthur_normal_06"],
		["JOHN_PLAYER"] = ["john_player_ai_nz", "john_player_ai_im", "john_player_ai_am", "john_player_af"]
	};
	/// <summary>Which lines each of those has, and which files have the cries of either.</summary>
	readonly Dictionary<uint, HashSet<uint>> said = [];
	(RageFile[] Arthur, RageFile[] John)? cries;

	/// <summary>
	/// Nothing says what the files are called that have only cries in them, but what's in them does. Only Arthur can sound
	/// ill, and only John's others also have one for a shot that went right past him.
	/// </summary>
	RageFile[] CriesOf( bool arthur )
	{
		lock ( said )
		{
			if ( cries is null )
			{
				OpenSounds( "S_VOFX" );
				static uint Id( string name ) => Awc7.IdOf( RageHash.Of( name ) );
				uint ill = Id( "PAIN_LOW_SICK_01" ), past = Id( "PAIN_NEAR_MISS_01" ), low = Id( "PAIN_LOW_01" );
				var all = sounds.In( "x64/audio/sfx/S_VOFX.rpf" ).Select( x => (File: x, Has: LinesIn( x )) ).Where( x => x.Has.Contains( low ) && x.Has.Contains( past ) ).ToArray();
				cries = ([.. all.Where( x => x.Has.Contains( ill ) ).Select( x => x.File )], [.. all.Where( x => !x.Has.Contains( ill ) ).Select( x => x.File )]);
			}
			return arthur ? cries.Value.Arthur : cries.Value.John;
		}
	}
	HashSet<uint> LinesIn( RageFile file )
	{
		lock ( said )
		{
			if ( said.TryGetValue( RageHash.Of( file.Name ), out var has ) ) return has;
			var list = said[RageHash.Of( file.Name )] = [];
			Try( file.Name, () => SomeOf( file, x => { list.Add( x ); return false; } ) );
			return list;
		}
	}

	internal override List<Awc7Sound> ReadLines( string voice, string situation, int most, int pick )
	{
		IEnumerable<RageFile> files;
		if ( Spoken.TryGetValue( voice, out var names ) ) { OpenSounds( "S_MISC" ); files = names.Select( x => sounds.Find( $"{x}.awc" ) ).OfType<RageFile>(); }
		else files = CriesOf( voice.EndsWith( "ARTHUR", StringComparison.OrdinalIgnoreCase ) );
		string[] ways = situation.Contains( '*' ) ? [situation.Replace( "*", "POS" ), situation.Replace( "*", "NEG" )] : [situation];
		var wanted = ways.SelectMany( way => Enumerable.Range( 1, 20 ).Select( x => Awc7.IdOf( RageHash.Of( $"{way}_{x:00}" ) ) ) ).ToHashSet();
		var all = new List<(RageFile File, uint Line)>();
		foreach ( var file in files )
		{
			foreach ( var id in LinesIn( file ) ) if ( wanted.Contains( id ) ) all.Add( (file, id) );
			// All of what they say about one thing is in the same file, but for a few where half of it is in the next
			if ( names is not null && all.Count >= (ways.Length > 1 ? 11 : 1) ) break;
		}
		var random = new Random( pick );
		var result = new List<Awc7Sound>();
		foreach ( var file in all.OrderBy( _ => random.Next() ).Take( most ).GroupBy( x => x.File ) )
		{
			var some = file.Select( x => x.Line ).ToHashSet();
			result.AddRange( Try( file.Key.Name, () => SomeOf( file.Key, some.Contains ), [] ) );
		}
		return result;
	}

	/// <summary>Some of the sounds in a file, by their ids. Reads as little of it as it can.</summary>
	static List<Awc7Sound> SomeOf( RageFile file, Func<uint, bool> wanted ) => file.Part is { } part ? Awc8.Read( part, long.MaxValue, wanted ) : Awc8.Read( file.Read(), wanted );

	internal override List<(uint Wave, short[] Samples, int Rate, float Loud, int Loop)> ReadSounds( string bank, HashSet<uint> wanted )
	{
		if ( bank.Split( '/' ) is not [var pack, var name] ) return [];
		OpenSounds( pack );
		if ( (name.StartsWith( "0x" ) ? sounds.Find( HashOf( name ), "" ) : sounds.Find( $"{name}.awc" )) is not { } file ) { SayOnce( $"there's no '{bank}' among its sounds" ); return []; }
		var asked = wanted.GroupBy( Awc7.IdOf ).ToDictionary( x => x.Key, x => x.First() );
		return [.. SomeOf( file, asked.ContainsKey ).Where( x => x.Samples is { Length: > 0 } && asked.ContainsKey( x.Id ) ).Select( x => (asked[x.Id], x.Samples, x.Rate, MathF.Pow( 10, x.Louder / 2000f ), x.Loop) )];
	}

	internal override VehicleSpec SpecOf( string vehicle ) => new( vehicle, VehicleKind.Car, new CarHandling() );
	internal override (string File, string Name) Sitting => default;
	internal override (string File, string Name) Hands => ("mech_loco_m@character@arthur@normal@unarmed@idle_inspection", "idle");
	/// <summary>Those who have a walk of their own. Its list of people says nothing about that for any of them.</summary>
	static readonly Dictionary<string, string> Walks = new( StringComparer.OrdinalIgnoreCase )
	{
		["player_zero"] = "m|arthur", ["player_three"] = "m|john_marston", ["cs_johnmarston"] = "m|john_marston", ["cs_billwilliamson"] = "m|bill", ["cs_charlessmith"] = "m|charles", ["cs_dutch"] = "m|dutch",
		["cs_hoseamatthews"] = "m|hosea", ["cs_jackmarston"] = "m|jack", ["cs_jackmarston_teen"] = "m|jack_teen", ["cs_javierescuella"] = "m|javier", ["cs_kieran"] = "m|kieran", ["cs_micahbell"] = "m|micah",
		["cs_mrpearson"] = "m|pearson", ["cs_sean"] = "m|sean", ["cs_uncle"] = "m|uncle", ["cs_evelynmiller"] = "m|evelyn_miller",
		["cs_abigailroberts"] = "f|abigail", ["cs_karen"] = "f|karen", ["cs_marybeth"] = "f|marybeth", ["cs_mrsadler"] = "f|sadie", ["cs_susangrimshaw"] = "f|susan_grimshaw", ["cs_tilly"] = "f|tilly"
	};
	private protected override (string Style, bool Woman, bool Lead) Manner( string character )
	{
		var woman = IsWomanly( character );
		var style = Walks.TryGetValue( character, out var own ) ? $"mech_loco_{own[..1]}@character@{own[2..]}" : woman ? "mech_loco_f@generic" : "mech_loco_m@generic";
		return (style, woman, character.StartsWith( "player_", StringComparison.OrdinalIgnoreCase ));
	}
	bool IsWomanly( string character ) => people.GetValueOrDefault( RageHash.Of( character ) ) is { } one && one.Kind.Contains( "female", StringComparison.OrdinalIgnoreCase );
}
