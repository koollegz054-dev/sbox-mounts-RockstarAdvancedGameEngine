using System.Globalization;
using System.Text;
using Gta4SBoxCompatibility.Mounting;
using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaIv;

/// <summary>
/// Grand Theft Auto IV: weapons, vehicles, characters, sounds, cutscenes and Liberty City itself from the user's own
/// install. What's on the map is only read when the map or a cutscene asks for it.
/// </summary>
public sealed partial class Gta4Mount : RageGameMount
{
	const int AppId = 12210;
	/// <summary>Metres around a cutscene, and models at most, that count as its set.</summary>
	const float SetRadius = 50f;
	const int SetBudget = 600;
	/// <summary>How far away a building's own position can be while its walls are still in reach.</summary>
	const float LargestModel = 130f;

	// Newer installs keep the game in a subfolder
	static readonly string[] Roots = ["", "GTAIV"];

	/// <summary>
	/// The base game or one of its episodes. An episode is mostly the base game's files with some added or replaced, among
	/// them the player, who's stored under the same names in all three.
	/// </summary>
	sealed class Edition( string name, params string[] layers )
	{
		public string Name => name;
		/// <summary>Its folders, later ones win.</summary>
		public string[] Layers => layers;
		public readonly RageFileIndex Files = new();
		public readonly RageFileIndex Player = new();
		public MapDefinitions Map;
		public RageFileIndex MapFiles;
		public PlacementIndex Placements;
	}

	// The base game comes last so its files win where nothing says which edition is meant
	readonly Edition[] editions = [new( "TBoGT", "TBoGT/", "update/TBoGT/" ), new( "TLAD", "TLAD/", "update/TLAD/" ), new( "", "", "update/" )];
	Edition Base => editions[^1];
	Edition EditionOf( CutsceneDescription scene ) => editions.FirstOrDefault( x => x.Name == scene?.Episode ) ?? Base;

	public override string Ident => "gtaiv";
	public override string Title => "GTA IV";
	public override long? SteamAppId => AppId;
	internal override RageGame Game => RageGame.GtaIv;
	internal override RageAxes Axes => RageAxes.ZUp;
	internal override string[] DefaultCharacters => ["player", "ig_niko", "cs_niko", "ig_roman", "m_y_business_01"];

	readonly RageFileIndex audio = new();
	/// <summary>Whose hats some characters use, for those who don't have their own.</summary>
	readonly Dictionary<string, string> propsOf = new( StringComparer.OrdinalIgnoreCase ), walkOf = new( StringComparer.OrdinalIgnoreCase );
	readonly object mapLock = new();
	byte[] key;
	bool keySearched;

	protected override void Initialize( InitializeContext context )
	{
		var files = context.GetFileSystem( AppId );
		var root = files is { IsValid: true } ? Array.Find( Roots, x => files.DirectoryExists( x.Length == 0 ? "pc" : $"{x}/pc" ) ) : null;
		IsInstalled = root is not null;
		Storage = IsInstalled ? new MountStorage( files, root ) : null;
	}

	protected override Task Mount( MountContext context )
	{
		var times = new LoadTimes();
		var archives = 0;
		foreach ( var edition in editions )
			foreach ( var layer in edition.Layers )
			{
				void Keep( RageFile file ) { edition.Files.Add( file ); Files.Add( file ); }
				foreach ( var folder in new[] { "pc/anim", "pc/models/cdimages" } )
					foreach ( var path in Storage.Find( layer + folder, "*.img" ).Concat( Storage.Find( layer + folder, "*.rpf" ) ) )
						// The player's parts have names like "head_000_r", which mean nothing outside their own archive
						if ( times.Measure( "archives", () => IndexArchive( path, IsPlayer( path ) ? edition.Player.Add : Keep ) ) ) archives++;
				foreach ( var path in Storage.Find( layer + "pc/textures", "*.wtd" ).Concat( Storage.Find( layer + "pc/models", "*.wtd" ) ) ) AddLoose( Keep, path );
				foreach ( var path in Storage.Find( layer + "pc/audio/sfx", "*.rpf" ) ) times.Measure( "sound archives", () => IndexArchive( path, audio.Add ) );
			}

		ReadWeaponStats();
		ReadPropNames();
		// The base game's colours come first, as an episode's carry on from them
		foreach ( var layer in editions.Reverse().SelectMany( x => x.Layers ) )
			if ( ReadText( $"{layer}common/data/carcols.dat" ) is { } colours ) Paint.Add( colours );
		foreach ( var file in Files.All.ToArray() ) Describe( file );
		foreach ( var edition in editions )
			if ( PlayerOf( edition ) is { } player ) Models[player.Name] = player;
		ReadHandling();
		Cutscenes.AddRange( Files.WithExtension( ".cut" ).Select( x => x.Stem ).Order() );
		Register( context );
		foreach ( var file in audio.All )
		{
			var archive = file.Source.Split( '|' )[0];
			context.Add( ResourceType.Sound, $"sounds/{System.IO.Path.GetFileNameWithoutExtension( archive )}/{file.Stem}", new RageSoundLoader( file ) );
		}

		int Count( AssetKind kind ) => Models.Values.Count( x => x.Kind == kind );
		Say( $"{archives} archives, {Count( AssetKind.Weapon )} weapons, {Count( AssetKind.Vehicle )} vehicles, {Count( AssetKind.Character )} characters, {Cutscenes.Count} cutscenes, {audio.Count} sound files. Nothing was copied or changed." );
		Say( $"v42 mounted in {times}" );
		IsMounted = Models.Count > 0;
		if ( !IsMounted ) Warn( "no models were found. Run the probe in tests/ to see which archives didn't read." );
		return Task.CompletedTask;
	}

	byte[] Key()
	{
		if ( keySearched ) return key;
		keySearched = true;
		if ( Storage.FileExists( ExecutableKey.GtaIv.FileName ) )
		{
			using var exe = Storage.Open( ExecutableKey.GtaIv.FileName );
			key = ExecutableKey.GtaIv.Find( exe );
		}
		if ( key is null ) Warn( "the archive key wasn't found in GTAIV.exe, encrypted archives will be skipped" );
		return key;
	}

	static bool IsPlayer( string path ) => System.IO.Path.GetFileNameWithoutExtension( path ).Equals( "playerped", StringComparison.OrdinalIgnoreCase );

	/// <summary>Niko, Johnny or Luis.</summary>
	ModelAsset PlayerOf( Edition edition ) => edition.Player.Get( "player", ".wft" ) is { } skeleton
		? new( AssetKind.Character, edition.Name.Length == 0 ? "player" : $"player_{edition.Name.ToLowerInvariant()}", skeleton, null, skeleton ) { Pieces = edition.Player } : null;

	bool IndexArchive( string path, Action<RageFile> add ) => Try( path, () =>
	{
		using var stream = Storage.Open( path );
		if ( path.EndsWith( ".img", StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var entry in Img3Archive.ReadIndex( stream, Key ).Entries )
				if ( entry.RawLength > 0 ) add( new RageFile( $"{path}|{entry.Name}", System.IO.Path.GetFileName( entry.Name ), () => ReadRange( path, entry.Offset, entry.RawLength ), () => Borrow( path, entry.Offset, entry.RawLength ) ) );
			return true;
		}
		using var exe = Storage.Open( ExecutableKey.GtaIv.FileName );
		var rpf = Rpf2ArchiveIndexReader.Read( stream, exe );
		// Hashed names can repeat between archives, so those are told apart by where they came from
		var prefix = System.IO.Path.GetFileNameWithoutExtension( path );
		foreach ( var entry in rpf.Files )
			if ( entry.StoredSize > 0 ) add( new RageFile( $"{path}|{entry.Path}", rpf.Header.HasHashedNames ? $"{prefix}_{entry.Path.Replace( '/', '_' )}" : entry.Name, () => ReadRpf( path, rpf, entry ),
				rpf.Header.AreFilesEncrypted || !entry.IsResource && entry.IsCompressed || entry.StoredSize != entry.LogicalSize ? null : () => Borrow( path, entry.DataOffset, (int)entry.StoredSize ) ) );
		return true;
	} );

	void AddLoose( Action<RageFile> add, string path ) => add( new RageFile( path, System.IO.Path.GetFileName( path ), () => ReadRange( path, 0, -1 ) ) );

	byte[] ReadRange( string path, long offset, int length )
	{
		using var stream = Storage.Open( path );
		if ( length < 0 ) length = checked( (int)stream.Length );
		var data = new byte[length];
		stream.Position = offset;
		stream.ReadExactly( data );
		return data;
	}

	(byte[], int) Borrow( string path, long offset, int length )
	{
		using var stream = Storage.Open( path );
		var block = RagePool.Rent( length );
		stream.Position = offset;
		stream.ReadExactly( block, 0, length );
		return (block, length);
	}

	byte[] ReadRpf( string path, Rpf2ArchiveIndex rpf, Rpf2Entry entry )
	{
		using var stream = Storage.Open( path );
		if ( !rpf.Header.AreFilesEncrypted ) return Rpf2ArchiveIndexReader.ReadPayload( stream, rpf, entry, null );
		using var exe = Storage.Open( ExecutableKey.GtaIv.FileName );
		return Rpf2ArchiveIndexReader.ReadPayload( stream, rpf, entry, exe );
	}

	/// <summary>Which archive a model came from says what it is.</summary>
	void Describe( RageFile file )
	{
		var archive = System.IO.Path.GetFileNameWithoutExtension( file.Source.Split( '|' )[0] ).ToLowerInvariant();
		AssetKind? kind = (archive, file.Extension) switch
		{
			("vehicles", ".wft") => AssetKind.Vehicle,
			("weapons", ".wdr" or ".wft") => AssetKind.Weapon,
			("componentpeds" or "cutsprops", ".wdd") => AssetKind.Character,
			_ => null
		};
		// Cutscene archives also hold props, which aren't characters
		if ( kind is null || (archive == "cutsprops" && !file.Stem.StartsWith( "cs_" )) ) return;
		// The weapons archive also holds what passers-by carry, like clipboards and shopping
		if ( kind == AssetKind.Weapon && !file.Stem.StartsWith( "w_" ) && !Weapons.ContainsKey( file.Stem ) && !Weapons.Values.Any( x => x.Missile == file.Stem ) ) return;
		Models[file.Stem] = Asset( kind.Value, file );
	}

	ModelAsset Asset( AssetKind kind, RageFile file, Edition edition = null )
	{
		RageFile Find( string extension ) => edition?.Files.Get( file.Stem, extension ) ?? Files.Get( file.Stem, extension );
		var props = kind == AssetKind.Character ? propsOf.GetValueOrDefault( file.Stem, $"{file.Stem}_p" ) : null;
		RageFile FindProps( string extension ) => props is null ? null : edition?.Files.Get( props, extension ) ?? Files.Get( props, extension );
		return new( kind, file.Stem, file, Find( ".wtd" ), file.Extension == ".wdd" ? Find( ".wft" ) : null )
		{
			Props = FindProps( ".wdd" ),
			PropTextures = FindProps( ".wtd" ),
			Shared = kind == AssetKind.Vehicle ? [.. new[] { "vehshare.wtd", "vehshare_truck.wtd" }.Select( Files.Get ).OfType<RageFile>()] : []
		};
	}

	internal override ModelAsset FindActor( CutsceneDescription scene, string name )
	{
		var edition = EditionOf( scene );
		if ( name == "player" ) return PlayerOf( edition ) ?? PlayerOf( Base );
		foreach ( var index in new[] { edition.Files, Files } )
			foreach ( var extension in new[] { ".wdd", ".wdr", ".wft" } )
				if ( index.Get( name, extension ) is { } file ) return Asset( file.Source.Contains( "/vehicles.", StringComparison.OrdinalIgnoreCase ) ? AssetKind.Vehicle : AssetKind.Character, file, edition );
		return null;
	}

	string ReadText( string path )
	{
		if ( !Storage.FileExists( path ) ) return null;
		return Try( path, () => Encoding.Latin1.GetString( ReadRange( path, 0, -1 ) ) );
	}

	void ReadWeaponStats()
	{
		foreach ( var edition in editions )
			foreach ( var layer in edition.Layers )
				foreach ( var name in new[] { "WeaponInfo.xml", "weaponinfo.xml" } )
				{
					if ( ReadText( $"{layer}common/data/{name}" ) is not { } xml ) continue;
					foreach ( var weapon in Try( $"{layer}{name}", () => GtaWeapons.Read( xml, edition.Name ).ToList(), [] ) ) Weapons[weapon.Model] = weapon;
					break;
				}
	}

	internal override LetterSheet ReadLetters() => Base.Files.Get( "fonts.wtd" ) is { } file && Decode( file )?.GetValueOrDefault( "font1" ) is { } sheet
		? Try( file.Name, () => LetterSheet.Open( GameFont.Heading( BaseText( "common/data/fonts.dat" ) ), sheet ) ) : null;
	/// <summary>Each gun has its own among the textures of its model. Bare hands have theirs with the rest of the display.</summary>
	internal override RageTexture ReadIcon( string weapon )
	{
		if ( weapon is null ) return Base.Files.Get( "hud.wtd" ) is { } display ? Decode( display )?.GetValueOrDefault( "fist_icon" ) : null;
		return Models.GetValueOrDefault( weapon )?.Textures is { } file ? Decode( file )?.Values.FirstOrDefault( x => x.Name.EndsWith( "icon", StringComparison.OrdinalIgnoreCase ) ) : null;
	}

	internal override (List<SoundTable> Sounds, List<SoundTable> Things) ReadSoundLists()
	{
		var (sounds, things) = (new List<SoundTable>(), new List<SoundTable>());
		// An episode's own come first, as they're only what it has besides the rest
		foreach ( var (layer, prefix) in new[] { ("TBoGT/", "EP2_"), ("TLAD/", "EP1_"), ("", "") } )
			foreach ( var (into, name) in new[] { (sounds, "SOUNDS.DAT15"), (things, "GAME.DAT16") } )
				if ( Storage.Find( $"{layer}pc/audio/config", "*.*" ).FirstOrDefault( x => System.IO.Path.GetFileName( x ).Equals( prefix + name, StringComparison.OrdinalIgnoreCase ) ) is { } path
					&& Try( path, () => new SoundTable( ReadRange( path, 0, -1 ) ) ) is { } list ) into.Add( list );
		return (sounds, things);
	}

	internal override byte[] ReadSpeechList() => Storage.Find( "pc/audio/config", "speech.dat" ).FirstOrDefault() is { } path ? ReadRange( path, 0, -1 ) : null;

	/// <summary>In English, or whatever language there is.</summary>
	internal override Core.Missions.GameTexts ReadTexts( string[] parts )
	{
		var files = Storage.Find( "common/text", "*.gxt" ).OrderBy( x => x, StringComparer.OrdinalIgnoreCase ).ToArray();
		var path = files.FirstOrDefault( x => x.EndsWith( "american.gxt", StringComparison.OrdinalIgnoreCase ) ) ?? files.FirstOrDefault();
		return path is null ? null : new( ReadRange( path, 0, -1 ), parts );
	}

	internal override List<(uint Wave, short[] Samples, int Rate, float Loud, int Loop)> ReadSounds( string bank, HashSet<uint> wanted )
	{
		// Their archives only keep hashes of the names inside them
		var parts = bank.Split( '\\', '/' );
		var hash = RageHash.Of( parts[^1] ).ToString( "x8" );
		var file = audio.All.FirstOrDefault( x => x.Name.StartsWith( parts[0], StringComparison.OrdinalIgnoreCase ) && System.IO.Path.GetFileNameWithoutExtension( x.Name ).EndsWith( hash, StringComparison.OrdinalIgnoreCase ) );
		if ( file is null ) { SayOnce( $"there's no '{bank}' among the sound files" ); return []; }
		return [.. file.Look( all => GtaAudio.ReadBank( all, x => SayOnce( $"{bank}: {x}" ), wanted.Contains ) ).Select( x =>
		{
			var samples = new short[x.Samples.Length / 2];
			for ( var i = 0; i < samples.Length; i++ ) samples[i] = BitConverter.ToInt16( x.Samples, i * 2 );
			return (x.Hash, samples, x.Rate, x.Loud, x.Loop);
		} )];
	}

	/// <summary>Most characters' hats are in a file named after them, and the game's list says so for the rest.</summary>
	void ReadPropNames()
	{
		foreach ( var layer in editions.SelectMany( x => x.Layers ) )
			foreach ( var line in (ReadText( $"{layer}common/data/peds.ide" ) ?? "").Split( '\n' ) )
			{
				var v = line.Split( ',', 5, StringSplitOptions.TrimEntries );
				if ( v.Length < 3 || v[0].Length == 0 || v[0][0] == '#' ) continue;
				if ( v[1].EndsWith( "_p", StringComparison.OrdinalIgnoreCase ) ) propsOf[v[0]] = v[1];
				// The list also says how each of them walks
				if ( v.Length > 3 && v[3].StartsWith( "move_", StringComparison.OrdinalIgnoreCase ) ) walkOf[v[0]] = v[3];
			}
	}

	internal override (string File, string Name) Sitting => ("veh@std", "sit_drive");

	private protected override (string Style, bool Woman, bool Lead) Manner( string character )
	{
		var style = walkOf.GetValueOrDefault( character );
		return (style, style?.StartsWith( "move_f", StringComparison.OrdinalIgnoreCase ) ?? character.StartsWith( "f_", StringComparison.OrdinalIgnoreCase ), character.StartsWith( "player", StringComparison.OrdinalIgnoreCase ));
	}

	static string Attribute( string text, string name )
	{
		for ( var at = 0; (at = text.IndexOf( name, at, StringComparison.OrdinalIgnoreCase )) >= 0; at += name.Length )
		{
			if ( at > 0 && !char.IsWhiteSpace( text[at - 1] ) ) continue;
			var rest = text.AsSpan( at + name.Length ).TrimStart();
			if ( rest.Length < 3 || rest[0] != '=' ) continue;
			rest = rest[1..].TrimStart();
			if ( rest.Length == 0 || rest[0] is not ('"' or '\'') ) continue;
			var end = rest[1..].IndexOf( rest[0] );
			return end < 0 ? null : rest.Slice( 1, end ).ToString();
		}
		return null;
	}

	static float Number( string text, string name, float fallback ) =>
		float.TryParse( Attribute( text, name ), NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) && v > 0 ? v : fallback;

	void ReadHandling()
	{
		var handling = new Dictionary<string, CarHandling>( StringComparer.OrdinalIgnoreCase );
		foreach ( var layer in editions.SelectMany( x => x.Layers ) )
			foreach ( var line in (ReadText( $"{layer}common/data/handling.dat" ) ?? "").Split( '\n' ) )
				if ( CarHandling.Read( line ) is { } read ) handling[read.Name] = read.Handling;
		foreach ( var layer in editions.SelectMany( x => x.Layers ) )
			foreach ( var vehicle in VehicleSpec.ReadGta( ReadText( $"{layer}common/data/vehicles.ide" ), handling ) ) Vehicles[vehicle.Name] = vehicle;
	}

	internal override VehicleSpec SpecOf( string vehicle ) => Vehicles.GetValueOrDefault( vehicle ) ?? new VehicleSpec( vehicle, VehicleKind.Car, new CarHandling() );

	internal override CutsceneDescription ReadCutscene( string name )
	{
		var scene = Files.Get( name, ".cut" ) is { } file ? Try( file.Name, () => GtaCutReader.Read( file.Read(), name ) ) : null;
		if ( scene is not null ) scene.Episode = (editions.LastOrDefault( x => x.Files.Get( name, ".cut" ) is not null ) ?? Base).Name;
		RageFile playing = null;
		foreach ( var section in scene?.Sections.Where( x => x.Audio is not null ) ?? [] )
		{
			var recording = RecordingOf( section.Audio );
			// The next section of a scene carries on with the same recording instead of starting it again
			if ( recording is not null && recording == playing ) section.Audio = null;
			else playing = recording;
		}
		return scene;
	}

	internal override RageFile FindClips( string name ) => Files.Get( name, ".wad" );

	internal override Recording ReadCutsceneAudio( string name )
	{
		var file = RecordingOf( name );
		if ( file is null ) Warn( $"no recording was found for '{name}'" );
		return file is null ? null : Try( name, () => new Recording( RageSoundLoader.Read( file, 0 ), null ) );
	}

	RageFile RecordingOf( string name ) => GtaAudio.RecordingNames( name ).Select( FindRecording ).FirstOrDefault( x => x is not null );

	/// <summary>Speech and effects archives could hold the same hash, the cutscene one is the right one.</summary>
	RageFile FindRecording( string name )
	{
		var suffix = $"_{RageHash.Of( name ):x8}";
		return audio.All.Where( x => x.Stem.EndsWith( suffix ) ).OrderByDescending( x => x.Stem.StartsWith( "cut" ) ).FirstOrDefault();
	}

	/// <summary>
	/// Reads an edition's map definitions and placements once, the first time one of its cutscenes needs its surroundings.
	/// </summary>
	void PrepareMap( Edition edition )
	{
		if ( edition != Base ) PrepareMap( Base );
		lock ( mapLock )
		{
			if ( edition.Map is not null ) return;
			var times = new LoadTimes();
			var definitions = new MapDefinitions( edition == Base ? null : Base.Map );
			var files = new RageFileIndex();
			var found = new List<RageFile>();
			foreach ( var layer in edition.Layers )
			{
				foreach ( var path in Storage.Find( layer + "common/data", "*.ide" ).Concat( Storage.Find( layer + "pc/data/maps", "*.ide" ) ) )
					times.Measure( "definitions", () => Try( path, () => { definitions.AddIde( ReadRange( path, 0, -1 ) ); return true; } ) );
				// Some that the game never opens are still there, with broken old copies of things in them. What it does open counts.
				var opens = ReadText( layer + "common/data/images.txt" );
				bool Opens( string path ) => opens is null || opens.Contains( path[(layer.Length + 2)..^4].Replace( '\\', '/' ), StringComparison.OrdinalIgnoreCase );
				foreach ( var path in Storage.Find( layer + "pc/data/maps", "*.img" ).OrderBy( Opens ) ) times.Measure( "archives", () => IndexArchive( path, files.Add ) );
				// Textures that many map models fall back to
				var shared = layer + "pc/data/cdimages/gtxd.img";
				if ( Storage.FileExists( shared ) ) times.Measure( "archives", () => IndexArchive( shared, files.Add ) );
				foreach ( var path in Storage.Find( layer + "pc/data/maps", "*.wpl" ) ) found.Add( new RageFile( path, System.IO.Path.GetFileName( path ), () => ReadRange( path, 0, -1 ) ) );
			}
			found.AddRange( files.WithExtension( ".wpl" ) );
			// An episode's folders have more parts of the city than it changes, and it says which it does
			if ( edition != Base && ListedAreas( edition ) is { Count: > 0 } listed ) found.RemoveAll( x => !listed.Contains( PlacementIndex.AreaOf( x.Stem ) ) );
			var index = new PlacementIndex();
			var read = found.Select( file => (file.Stem, Data: times.Measure( "placements", () => Try( file.Name, () => { var data = file.Read(); MapDefinitions.CheckWpl( data ); return data; } ) )) );
			index.Add( read.Where( x => x.Data is not null ) );
			(edition.MapFiles, edition.Placements, edition.Map) = (files, index, definitions);
			Say( $"indexed {index.Count} map placements{(edition == Base ? "" : $" from {edition.Name}")} in {times}" );
		}
	}

	internal override List<SetModel> FindSet( CutsceneDescription scene, CutsceneSection section )
	{
		var edition = EditionOf( scene );
		var chosen = PlacedAround( edition, section.Offset, SetRadius, SetBudget );
		chosen.RemoveAll( p => IsHidden( section, p ) );
		return SetOf( edition, scene, section, chosen );
	}

	/// <summary>The parts of the city an episode has its own version of, by the name of their placement files.</summary>
	HashSet<string> ListedAreas( Edition edition ) => edition.Layers.Select( x => ReadText( x + "content.dat" ) ).OfType<string>().SelectMany( x => x.Split( '\n' ) ).Select( x => x.Trim() )
		.Where( x => x.StartsWith( "IPL", StringComparison.OrdinalIgnoreCase ) ).Select( x => System.IO.Path.GetFileNameWithoutExtension( x.Replace( '\\', '/' ) ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );

	static bool IsHidden( CutsceneSection section, Placement p ) => section.Hidden.Any( h => RageHash.Of( h.Model ) == p.Model && (h.Position - p.Position).LengthSquared <= h.Radius * h.Radius );

	/// <summary>
	/// Everything on an edition's map around a point. An episode has its own version of some parts of the city, which are
	/// complete, so nothing from the base game's belongs there any more.
	/// </summary>
	List<Placement> PlacedAround( Edition edition, RVec3 middle, float radius, int budget )
	{
		PrepareMap( edition );
		// Look a lot wider, as buildings and interiors can be placed by a point outside it
		var near = edition.Placements.Near( middle, radius + LargestModel );
		if ( edition != Base ) near.AddRange( Base.Placements.Near( middle, radius + LargestModel, edition.Placements.Areas ) );
		return edition.Map.Expand( near, middle, radius, budget );
	}

	internal override MapChanges FindChanges( WorldMap map, CutsceneDescription scene, CutsceneSection section )
	{
		var edition = EditionOf( scene );
		var spot = new WorldSpot( map, section.Offset, SetRadius + 10 );
		var hidden = new HashSet<int>();
		// The map is always the base game's, without what only its missions bring in, such as the ship out at sea that Niko
		// arrives on
		var here = PlacedAround( edition, section.Offset, SetRadius, int.MaxValue );
		// An episode only has files for what it changes
		bool Changed( uint model ) => edition != Base && edition.Map.FindArchetype( model ) is { } type && (edition.MapFiles.Get( type.Dictionary ?? type.Name, type.Dictionary is null ? ".wdr" : ".wdd" ) ?? edition.MapFiles.Get( type.Name, ".wft" )) is not null;
		var (missing, extra) = spot.Compare( here, Changed, x => MathF.Sqrt( (x.Middle - section.Offset).LengthSquared ) - x.Radius < SetRadius - 0.5f );
		missing.RemoveAll( p => IsHidden( section, p ) );
		var lacks = SetOf( edition, scene, section, [.. missing.Take( SetBudget )] );
		if ( edition != Base ) foreach ( var node in extra ) spot.Add( node, hidden );
		foreach ( var (place, model, radius) in section.Hidden ) foreach ( var node in spot.At( RageHash.Of( model ), place, radius ) ) spot.Add( node, hidden );
		return new( lacks, hidden );
	}

	/// <summary>The files for what stands around a scene.</summary>
	List<SetModel> SetOf( Edition edition, CutsceneDescription scene, CutsceneSection section, List<Placement> chosen )
	{
		var chain = edition == Base ? new[] { Base } : [edition, Base];
		RageFile Find( string stem, string extension ) => stem is null ? null : chain.Select( x => x.MapFiles.Get( stem, extension ) ?? x.Files.Get( stem, extension ) ).FirstOrDefault( x => x is not null );
		var result = new List<SetModel>();
		var missing = new List<string>();
		foreach ( var group in chosen.GroupBy( x => x.Model ) )
		{
			var type = edition.Map.FindArchetype( group.Key );
			var file = Find( type.Dictionary, ".wdd" ) ?? Find( type.Name, ".wdr" ) ?? Find( type.Name, ".wft" );
			if ( file is null ) { missing.Add( type.Name ); continue; }
			result.Add( new SetModel( $"{edition.Name}{type.Name}", group.Key, file, [.. edition.Map.TextureChain( type.Textures ).Select( x => Find( x, ".wtd" ) ).OfType<RageFile>()],
				[.. group.Select( p => ModelFactory.ToTransform( Axes, p.Position - section.Offset, p.Rotation ) )] ) );
		}
		if ( missing.Count > 0 ) Warn( $"'{scene.Name}' has no file for {missing.Count} set models, such as {string.Join( ", ", missing.Take( 5 ) )}" );
		return result;
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		audio.Clear();
		propsOf.Clear();
		walkOf.Clear();
		foreach ( var edition in editions )
		{
			edition.Files.Clear();
			edition.Player.Clear();
			(edition.Map, edition.MapFiles, edition.Placements) = (null, null, null);
		}
		lock ( worldLock ) world = null;
		if ( key is not null ) Array.Clear( key );
		key = null;
		keySearched = false;
	}
}
