using System.Text;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaV;

/// <summary>
/// Grand Theft Auto V: Michael, Franklin and Trevor, everyone else, the weapons and the cutscenes, from the user's own
/// install of the Enhanced edition. Los Santos itself isn't here yet, only what stands around a cutscene.
/// </summary>
public sealed partial class Gta5Mount : RageGameMount
{
	const int AppId = 3240220;
	const string Executable = "GTA5_Enhanced.exe";

	public override string Ident => "gtav";
	public override string Title => "GTA V";
	public override long? SteamAppId => AppId;
	internal override RageGame Game => RageGame.GtaV;
	internal override RageAxes Axes => RageAxes.ZUp;
	/// <summary>Franklin wasn't in North Yankton.</summary>
	internal override string[] DefaultCharacters => InYankton ? ["player_zero", "player_two", "player_one"] : ["player_one", "player_zero", "player_two"];

	Rpf7Keys keys;
	Rpf7Store store;
	/// <summary>The archives of sounds, each only opened once something in it is wanted.</summary>
	Rpf7Store sounds;
	readonly HashSet<string> soundsOpen = new( StringComparer.OrdinalIgnoreCase );
	string[] soundFiles = [];
	readonly object soundLock = new();
	Dictionary<uint, PedNote> people = [];
	Dictionary<uint, string> texts = [];

	protected override void Initialize( InitializeContext context )
	{
		var files = context.GetFileSystem( AppId );
		IsInstalled = files is { IsValid: true } && files.FileExists( Executable ) && files.FileExists( "x64a.rpf" );
		Storage = IsInstalled ? new MountStorage( files, "" ) : null;
	}

	protected override Task Mount( MountContext context )
	{
		var times = new LoadTimes();
		keys = times.Measure( "keys", Unlock );
		if ( keys is null ) return Task.CompletedTask;
		store = new( Storage, keys );
		sounds = new( Storage, keys );
		foreach ( var (path, rank) in Archives() ) times.Measure( "archives", () => Try( path, () => { store.Add( path, rank, x => Opens( x, rank ) ); return true; } ) );
		foreach ( var problem in store.Problems.Take( 6 ) ) Warn( problem );

		times.Measure( "lists", () => { ReadTexts(); ReadPeople(); ReadPaint(); ReadWeapons(); return true; } );
		times.Measure( "characters", () => { Describe(); return true; } );
		Cutscenes.AddRange( store.All( ".cut" ).Select( x => System.IO.Path.GetFileNameWithoutExtension( x.Path ) ).Where( x => !IsSample( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).Order() );
		Register( context );

		int Count( AssetKind kind ) => Models.Values.Count( x => x.Kind == kind );
		Say( $"{store.Archives} archives with {store.Count} files, {Weapons.Count} weapons, {Count( AssetKind.Character )} characters, {Cutscenes.Count} cutscenes. Nothing was copied from the game" );
		Say( $"v39 mounted in {times}" );
		IsMounted = Models.Count > 0;
		if ( !IsMounted ) Warn( "no models were found" );
		return Task.CompletedTask;
	}

	Rpf7Keys Unlock()
	{
		byte[] main = null;
		using ( var exe = Storage.Open( Executable ) ) main = Try( Executable, () => ExecutableKey.GtaV.Find( exe ) );
		if ( main is null ) { Warn( $"the archive key wasn't found in {Executable}, so nothing in this game can be read. An update may have moved it" ); return null; }
		if ( Rpf7Locked.Data.Length == 0 ) { Warn( "CodeWalker's file with this game's other keys isn't here. Run Install RAGE again while you're online" ); return null; }
		return Try( "the other keys", () => Rpf7Keys.Open( main, Convert.FromBase64String( Rpf7Locked.Data ) ) );
	}

	/// <summary>Every archive on disk that could have something for this, and how much its files count for. Updates win over what they update.</summary>
	IEnumerable<(string Path, int Rank)> Archives()
	{
		for ( var c = 'a'; c <= 'w'; c++ ) if ( Storage.FileExists( $"x64{c}.rpf" ) ) yield return ($"x64{c}.rpf", 10);
		if ( Storage.FileExists( "common.rpf" ) ) yield return ("common.rpf", 11);
		foreach ( var path in Storage.Find( "update", "*.rpf" ).OrderBy( x => x, StringComparer.OrdinalIgnoreCase ) )
		{
			var parts = path.ToLowerInvariant().Split( '/' );
			if ( parts.Length == 2 ) { yield return (path, 50); continue; }
			yield return (path, RankOf( parts.Length >= 4 ? parts[3] : "" ));
		}
	}

	/// <summary>How much one of the game's additions counts for, by its name, such as "patchday8ng" or "patch2024_01_g9ec".</summary>
	static int RankOf( string pack )
	{
		if ( !pack.StartsWith( "patch" ) ) return pack.StartsWith( "sp" ) ? 5 : 1;
		// What only this edition has comes after what it replaces
		var own = pack.Contains( "g9ec" ) ? 1 : 0;
		int Number( ref int at ) { var n = 0; for ( ; at < pack.Length && char.IsAsciiDigit( pack[at] ) && n < 10000; at++ ) n = n * 10 + pack[at] - '0'; return n; }
		var from = pack.StartsWith( "patchday" ) ? 8 : 5;
		var first = Number( ref from );
		if ( first == 0 ) return 9000 + own;
		if ( first < 1000 ) return 100 + first * 2 + own;
		from++;
		return 4000 + ((first - 2000) * 20 + Number( ref from )) * 2 + own;
	}

	/// <summary>
	/// Which archives inside others are opened to begin with: animations, people, weapons and texts. Everything on the map
	/// waits until a cutscene wants it. Of what's only in the online part of the game, just the weapons are.
	/// </summary>
	static bool Opens( string path, int rank )
	{
		bool Has( string part ) => path.Contains( part, StringComparison.OrdinalIgnoreCase );
		if ( Has( "/weapons.rpf" ) || Has( "clip_weapons" ) ) return true;
		if ( rank < 5 || Has( "dlc_patch/" ) ) return false;
		return Has( "/anim/" ) || Has( "scaleform_generic" ) || Has( "cutspeds" ) || Has( "american" ) || Has( "/models/cdimages/" ) && !Has( "vehicle" ) && !Has( "mugshot" );
	}

	/// <summary>Leftovers from making the game, and what's only for playing online.</summary>
	static bool IsSample( string scene ) => scene.StartsWith( "mp_" ) || scene.StartsWith( "mph_" ) || scene.StartsWith( "test" ) || scene.StartsWith( "cut_test" );

	string ReadText( RageFile file ) => file is null ? null : Try( file.Name, () => Encoding.UTF8.GetString( file.Read() ).TrimStart( (char)0xFEFF ) );
	/// <summary>One of its lists. An update has all of the newest there is.</summary>
	RageFile Data( string name, string extension ) => store.Find( $"common/data/{name}", extension ) ?? store.Find( $"data/{name}", extension );

	void ReadTexts()
	{
		foreach ( var (archive, path) in store.All( ".gxt2" ).Where( x => x.Archive.Contains( "american_rel" ) && x.Path is "global.gxt2" ).ToArray() )
			if ( store.Find( "global", ".gxt2" ) is { } file ) { texts = Try( file.Name, () => Texts7.Read( file.Read() ), texts ); break; }
	}

	void ReadPeople()
	{
		if ( store.Find( "x64/data/peds", ".ymt" ) is { } file ) people = Try( file.Name, () => PedNote.Read( file.Read() ), people );
	}

	/// <summary>The colours cars can have, and which ones each comes in.</summary>
	void ReadPaint()
	{
		if ( store.Find( "x64/data/carcols", ".ymt" ) is { } colours )
			Try( colours.Name, () =>
			{
				foreach ( var x in new PsoFile( colours.Read() ).Root.Items( "Colors" ) )
				{
					var c = (uint)x.Int( "color" );
					Paint.Colours.Add( new( (c >> 16 & 0xFF) / 255f, (c >> 8 & 0xFF) / 255f, (c & 0xFF) / 255f ) );
				}
				return true;
			} );
		if ( store.Find( "x64/data/carvariations", ".ymt" ) is { } cars )
			Try( cars.Name, () =>
			{
				foreach ( var x in new PsoFile( cars.Read() ).Root.Items( "variationData" ) )
					if ( x.Text( "modelName" ) is { Length: > 0 } name ) Paint.Cars[name] = [.. x.Items( "colors" ).Select( z => z.Ints( "indices" ) ).Where( z => z.Length > 0 )];
				return true;
			} );
	}

	void ReadWeapons()
	{
		var list = new Gta5Weapons();
		// The main lists first, so what's added later doesn't replace what they say
		var files = store.All( ".meta" ).Where( x => x.Path.Contains( "/ai/weapon" ) ).Select( x => x.Path[..^5] ).Distinct().OrderBy( x => x.StartsWith( "common/" ) || x.StartsWith( "data/" ) ? 0 : 1 ).ThenBy( x => x ).ToList();
		// An update's replaces the one the game came with
		if ( files.Contains( "common/data/ai/weapons" ) ) files.RemoveAll( x => x.StartsWith( "data/ai/" ) );
		foreach ( var name in files )
		{
			// Many of them are called the same, and each has only what one addition brought
			foreach ( var file in store.Every( name, ".meta" ) ) if ( ReadText( file ) is { } text ) Try( name, () =>
			{
				if ( text.Contains( "<CWeaponInfoBlob" ) ) list.AddWeapons( text );
				else if ( text.Contains( "<CWeaponComponentInfoBlob" ) ) list.AddPieces( text );
				else if ( text.Contains( "<CWeaponAnimationsSets" ) ) list.AddMoves( text );
				return true;
			} );
		}
		foreach ( var spec in list.All( x => texts.GetValueOrDefault( RageHash.Of( x ) ), x => GunFile( x ) is not null ) )
		{
			Weapons[spec.Model] = spec;
			Models[spec.Model] = Gun( spec.Model ) with { Attached = [.. spec.Attached.Select( x => (x.Bone, Gun( x.Model )) )] };
			if ( spec.Missile is not null ) Models.TryAdd( spec.Missile, Gun( spec.Missile ) );
		}
	}

	// ---- What it has on the screen

	readonly object screen = new();
	bool looked;
	GfxMovie display;
	/// <summary>The sheets its weapons are drawn on, packed as they were. Together they're three megabytes.</summary>
	readonly Dictionary<string, RageTexture> sheets = new( StringComparer.OrdinalIgnoreCase );

	/// <returns>Null if it can't be read.</returns>
	GfxMovie Display()
	{
		lock ( screen )
		{
			if ( looked ) return display;
			looked = true;
			if ( store.Find( "hud", ".ytd" ) is { } pictures )
				Try( pictures.Name, () =>
				{
					foreach ( var (name, sheet) in TextureReader.ReadDictionary( pictures.ReadResource(), Game ) )
						if ( name.StartsWith( "weapons", StringComparison.OrdinalIgnoreCase ) && sheet.Format == RageTextureFormat.Dxt5 )
							sheets[name] = new() { Name = name, Width = sheet.Width, Height = sheet.Height, Mips = 1, Format = sheet.Format, Data = sheet.Pixels[..(sheet.Width * sheet.Height)].ToArray() };
					return true;
				} );
			return display = store.Find( "hud", ".gfx" ) is { } file ? Try( file.Name, () => GfxMovie.Open( file.Read() ) ) : null;
		}
	}

	/// <summary>Some rows of a sheet. Four of them are packed together.</summary>
	(byte[] Dots, int Width, int First, int Count) Rows( string name, int from, int to )
	{
		if ( sheets.GetValueOrDefault( name ) is not { } sheet ) return default;
		(from, to) = (Math.Clamp( from, 0, sheet.Height - 4 ) / 4 * 4, Math.Clamp( (to + 3) / 4 * 4, 4, sheet.Height ));
		if ( from >= to ) return default;
		var into = RagePool.Rent( sheet.Width * (to - from) * 4 );
		return (TextureMask.Unpack( sheet.Format, sheet.Width, to - from, sheet.Pixels[(from * sheet.Width)..(to * sheet.Width)], into ), sheet.Width, from, to - from);
	}

	internal override RageTexture ReadIcon( string weapon )
	{
		var type = weapon is null ? null : Weapons.GetValueOrDefault( weapon )?.Type;
		return weapon is not null && type is null || Display() is not { } shown ? null : FiveDial.Picture( shown, type, Rows );
	}
	internal override LetterSheet ReadLetters() => store.Find( "font_lib_efigs", ".gfx" ) is { } file ? Try( file.Name, () => LetterSheet.Open( OutlineFont.Open( file.Read(), OutlineFont.Narrow ) ) ) : null;
	internal override string ReadColours() => ReadText( store.Find( "common/data/ui/hudcolor", ".dat" ) );

	RageFile GunFile( string model ) => store.Find( model, ".ydr" ) ?? store.Find( model, ".yft" );
	ModelAsset Gun( string model ) => new( AssetKind.Weapon, model, GunFile( model ), store.Find( model, ".ytd" ), null );

	/// <summary>Everyone there is. Most are in one file, and the rest are a folder of pieces with a skeleton beside it.</summary>
	void Describe()
	{
		foreach ( var (archive, path) in store.All( ".yft" ) )
		{
			if ( path.Contains( '/' ) || !archive.Contains( "peds", StringComparison.OrdinalIgnoreCase ) || archive.Contains( "pedprops", StringComparison.OrdinalIgnoreCase ) ) continue;
			var name = path[..^4];
			// There's one of nobody, for how big people and animals are from afar
			if ( Models.ContainsKey( name ) || name.StartsWith( "slod_" ) || Person( name ) is not { } made ) continue;
			Models[name] = made;
		}
	}

	ModelAsset Person( string name )
	{
		var skeleton = store.Find( name, ".yft" );
		var whole = store.Find( name, ".ydd" );
		if ( whole is null && !store.HasFolder( name ) ) return null;
		var about = people.GetValueOrDefault( RageHash.Of( name ) );
		var props = about?.Props ?? $"{name}_p";
		return new( AssetKind.Character, name, whole ?? skeleton, store.Find( name, ".ytd" ), skeleton )
		{
			Wardrobe = whole is null ? () => store.Folder( name ) : null,
			Trinkets = store.HasFolder( props ) ? () => store.Folder( props ) : null,
			Face = FaceOf( name, about ),
			Cloth = whole is null ? null : store.Find( name, ".yld" ),
			Tame = about?.Animal ?? name.StartsWith( "a_c_", StringComparison.OrdinalIgnoreCase )
		};
	}

	/// <summary>What works out somebody's face, and the twist of their arms.</summary>
	RageFile FaceOf( string name, PedNote about ) => store.Find( name, ".yed" ) ?? (about is { Face: not 0 } ? store.Find( about.Face, ".yed" ) : null)
		?? store.Find( name switch { "player_zero" => "p_m_zero", "player_one" => "p_m_one", "player_two" => "p_m_two", _ => "default" }, ".yed" );

	internal override ModelAsset FindActor( CutsceneDescription scene, string name )
	{
		if ( Models.GetValueOrDefault( name ) is { } known ) return known;
		if ( Person( name ) is { } person ) return person;
		var vehicle = store.Find( name, ".yft" );
		if ( vehicle is not null && FindType( RageHash.Of( name ) ) is null )
			return new( AssetKind.Vehicle, name, vehicle, store.Find( name, ".ytd" ), null ) { Shared = [.. new[] { "vehshare", "vehshare_truck", "vehshare_worn", "vehshare_army" }.Select( x => store.Find( x, ".ytd" ) ).OfType<RageFile>()] };
		return ThingOf( RageHash.Of( name ), name ) is { } thing ? new( AssetKind.Character, name, thing.File, thing.Textures.FirstOrDefault(), null ) { Shared = [.. thing.Textures.Skip( 1 )], Prop = true } : null;
	}

	internal override VehicleSpec SpecOf( string vehicle ) => new( vehicle, VehicleKind.Car, new CarHandling() );

	internal override CutsceneDescription ReadCutscene( string name )
	{
		if ( store.Find( name, ".cut" ) is not { } file ) return null;
		OpenMap();
		var scene = Try( file.Name, () => Cut7Reader.Read( file.Read(), name, store.NameOf, x => store.Has( x, ".ycd" ) ) );
		if ( scene is null ) return null;
		foreach ( var note in scene.Notes.Take( 3 ) ) Warn( $"{name}: {note}" );
		string playing = null;
		foreach ( var section in scene.Sections )
		{
			// It says to start again at every new place, but the recording has all of them one after the other
			section.Recordings.RemoveAll( x => x.Name == playing );
			if ( section.Recordings.Count > 0 ) playing = section.Recordings[^1].Name;
		}
		return scene;
	}

	internal override RageFile FindClips( string name ) => store.Find( name, ".ycd" );
	internal override List<string> FilesOf( string set )
	{
		lock ( screen )
		{
			if ( clipSets is null )
			{
				clipSets = new();
				if ( store.Find( "x64/data/anim/clip_sets/clip_sets", ".ymt" ) is { } main ) Try( main.Name, () => { clipSets.Add( new PsoFile( main.Read() ) ); return true; } );
				if ( clipSets.Count == 0 ) Warn( "the list of which animations belong together couldn't be read, so some weapons can be held oddly" );
				foreach ( var name in store.All( ".xml" ).Select( x => x.Path[..^4] ).Where( x => x.EndsWith( "/clip_sets" ) ).Distinct().OrderBy( x => x.StartsWith( "common/" ) ? 0 : 1 ).ToList() )
					foreach ( var file in store.Every( name, ".xml" ) ) if ( ReadText( file ) is { } text ) Try( name, () => { clipSets.Add( MetaText.Read( text ) ); return true; } );
			}
			return clipSets.Files( set, store.NameOf );
		}
	}
	ClipSets7 clipSets;
	internal override (string File, string Name) Sitting => ("veh@std@ds@base", "sit");
	internal override (string File, string Name) Astride => ("veh@bike@sport@front@base", "sit");

	private protected override (string Style, bool Woman, bool Lead) Manner( string character )
	{
		var about = people.GetValueOrDefault( RageHash.Of( character ) );
		var lead = character.StartsWith( "player_", StringComparison.OrdinalIgnoreCase );
		var style = about?.Moves.Select( x => store.Find( x, ".ycd" ) ).FirstOrDefault( x => x is not null )?.Stem;
		if ( lead ) style = character.ToLowerInvariant() switch { "player_zero" => "move_p_m_zero", "player_one" => "move_p_m_one", _ => "move_p_m_two" };
		return (style, about?.Woman ?? character.Contains( "_f_", StringComparison.OrdinalIgnoreCase ), lead);
	}

	// ---- Sounds

	/// <summary>Opens the archives of sounds with a name.</summary>
	void OpenSounds( Func<string, bool> wanted )
	{
		lock ( soundLock )
		{
			if ( soundFiles.Length == 0 ) soundFiles = [.. Storage.Find( "x64/audio/sfx", "*.rpf" )];
			foreach ( var path in soundFiles )
				if ( wanted( System.IO.Path.GetFileNameWithoutExtension( path ).ToLowerInvariant() ) && soundsOpen.Add( path ) ) Try( path, () => { sounds.Add( path, 0, _ => true ); return true; } );
		}
	}

	internal override Recording ReadCutsceneAudio( string name )
	{
		OpenSounds( x => x is "cutscene_mastered_only" or "prologue" );
		var file = new[] { $"{name}_mastered_only", name, $"{name}_seq_mastered_only", $"{name}_seq" }.Select( x => sounds.Find( x, ".awc" ) ).FirstOrDefault( x => x is not null );
		if ( file is null ) { Warn( $"no recording was found for '{name}'" ); return null; }
		return Try( file.Name, () =>
		{
			var channels = file.Look( x => Awc7.Read( x, keys.Sound ) );
			if ( channels.Count == 0 ) return null;
			// The first is the voices, if there are three
			var volumes = ChannelMix.Volumes( [.. channels.Select( x => x.Louder )] );
			if ( channels.All( x => x.Mp3 is not null ) ) return new Recording( null, null, new( channels[0].Rate, [.. channels.Select( x => x.Mp3 )], volumes ) );
			return channels.All( x => x.Samples is not null ) ? new Recording( RdrAudio.Join( 0, channels[0].Rate, [.. channels.Select( x => x.Samples )], volumes ), null ) : null;
		} );
	}

	internal override (List<SoundTable> Sounds, List<SoundTable> Things) ReadSoundLists()
	{
		List<SoundTable> Read( params string[] names ) => [.. names.Select( x => store.Find( $"x64/audio/config/{x}", ".rel" ) ).Where( x => x is not null ).Select( x => Try( x.Name, () => new SoundTable( x.Read(), hashed: true ) ) ).OfType<SoundTable>()];
		return (Read( "sounds.dat54", "sp_sounds.dat54" ), Read( "game.dat151", "sp_game.dat151" ));
	}
	internal override byte[] ReadSpeechList() => null;

	/// <summary>Some of the sounds in a file, by their ids. Reads as little of it as it can.</summary>
	List<Awc7Sound> SomeOf( RageFile file, Func<uint, bool> wanted ) =>
		(file.Part is { } part ? Awc7.ReadSome( part, keys.Sound, wanted ) : null) ?? file.Look( x => Awc7.Read( x, keys.Sound, wanted ) );

	/// <summary>Which lines there are in the files of its voices, by what they're called. A file has a few hundred, and only those that are wanted are read.</summary>
	readonly Dictionary<string, HashSet<uint>> spoken = [];

	/// <summary>
	/// What the three of them say. Each has their everyday voice in three files and another for when they've had enough, and
	/// every line is called after what it's for and a number.
	/// </summary>
	internal override List<Awc7Sound> ReadLines( string voice, string situation, int most, int pick )
	{
		var who = voice.ToLowerInvariant();
		var cries = who.StartsWith( "pain_" );
		string[] files = cries ? [.. Enumerable.Range( 1, 4 ).Select( x => $"{who}_{x:00}" )]
			: who.EndsWith( "_normal" ) ? [.. Enumerable.Range( 1, 3 ).Select( x => $"{who[..^7]}_{x}_normal" )] : [who];
		var pack = cries ? "PAIN" : "S_MISC";
		OpenSounds( x => x.Equals( pack, StringComparison.OrdinalIgnoreCase ) );
		var names = Enumerable.Range( 1, 30 ).Select( x => RageHash.Of( $"{situation}_{x:00}" ) ).ToDictionary( Awc7.IdOf );
		var all = new List<(string File, uint Line)>();
		foreach ( var name in files )
		{
			HashSet<uint> has;
			lock ( spoken )
				if ( !spoken.TryGetValue( name, out has ) )
				{
					spoken[name] = has = [];
					var list = has;
					if ( sounds.Find( name, ".awc" ) is { } file ) Try( file.Name, () => SomeOf( file, x => { list.Add( x ); return false; } ) );
				}
			foreach ( var id in names.Keys ) if ( has.Contains( id ) ) all.Add( (name, id) );
		}
		var random = new Random( pick );
		var result = new List<Awc7Sound>();
		foreach ( var file in all.OrderBy( _ => random.Next() ).Take( most ).GroupBy( x => x.File ) )
		{
			var some = file.Select( x => x.Line ).ToHashSet();
			result.AddRange( SomeOf( sounds.Find( file.Key, ".awc" ), some.Contains ) );
		}
		return result;
	}

	internal override List<(uint Wave, short[] Samples, int Rate, float Loud, int Loop)> ReadSounds( string bank, HashSet<uint> wanted )
	{
		if ( bank.Split( '\\', '/' ) is not [.., var pack, var name] ) return [];
		OpenSounds( x => x.Equals( pack, StringComparison.OrdinalIgnoreCase ) );
		if ( sounds.Find( name, ".awc" ) is not { } file ) { SayOnce( $"there's no '{bank}' among its sounds" ); return []; }
		// Its own list only has most of each name's hash
		var asked = wanted.GroupBy( Awc7.IdOf ).ToDictionary( x => x.Key, x => x.First() );
		var found = SomeOf( file, asked.ContainsKey );
		return [.. found.Where( x => x.Samples is { Length: > 0 } && asked.ContainsKey( x.Id ) ).Select( x => (asked[x.Id], x.Samples, x.Rate, MathF.Pow( 10, x.Louder / 2000f ), x.Loop) )];
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		store?.Clear();
		sounds?.Clear();
		soundsOpen.Clear();
		lock ( spoken ) spoken.Clear();
		(store, sounds, keys, soundFiles) = (null, null, null, []);
		(people, texts) = ([], []);
		lock ( mapLock ) { (types, boxes, interiors, parents, mapOpen) = (null, null, null, null, false); read.Clear(); }
		lock ( worldLock ) world = null;
	}
}
