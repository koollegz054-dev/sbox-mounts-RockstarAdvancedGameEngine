using System.Threading;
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

namespace RageMounts.Rdr1;

/// <summary>
/// Red Dead Redemption (PC). Shares every loader with GTA IV. Its archives only hold name hashes, so what things are
/// called, and therefore how they're sorted, depends on how many names <see cref="Rdr1Names"/> can recover.
/// </summary>
public sealed partial class Rdr1Mount : RageGameMount
{
	const int AppId = 2668510;
	const int Readers = 4;
	/// <summary>Metres around a cutscene, and models at most, that count as its set.</summary>
	const float SetRadius = 60f, GroundRadius = 110f;
	const int SetBudget = 700;
	/// <summary>Metres around a cutscene that trees and grass are put in, and how many of a kind before they're joined into one.</summary>
	const float TreeRadius = 110f, GrassRadius = 45f;
	const int MostApart = 24;
	/// <summary>Lights to use for a scene, and how much brighter s&amp;box needs them.</summary>
	const int MaxLights = 24;
	const float LightScale = 5f;

	/// <summary>Every file by the hash of its name, as that's all the archives store. The same name can be in several folders.</summary>
	readonly Dictionary<uint, List<(uint Folder, string Path, Rpf6Entry Entry)>> byHash = [];
	/// <summary>Which texture files models and sectors share. Sectors have a dollar sign in front.</summary>
	Dictionary<string, string[]> sharedTextures = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, RdrSector> places = new( StringComparer.OrdinalIgnoreCase );
	readonly object placeLock = new();

	public override string Ident => "rdr1";
	public override string Title => "RDR1";
	public override long? SteamAppId => AppId;
	internal override RageGame Game => RageGame.Rdr1;
	internal override RageAxes Axes => RageAxes.YUp;
	internal override string[] DefaultCharacters => ["player_default", "player_default_cs"];

	static readonly string[] VehicleWords = ["wagon", "coach", "cart", "buggy", "truck", "train", "car0", "raft", "canoe", "steamer", "passenger0", "baggage0", "caboose"];
	static readonly string[] WeaponWords = ["revolver", "pistol", "rifle", "repeater", "carbine", "shotgun", "knife", "tomahawk", "dynamite", "gatling", "lasso", "cannon", "mauser", "schofield", "winchester", "throw_molotov", "melee_torch"];

	protected override void Initialize( InitializeContext context )
	{
		var files = context.GetFileSystem( AppId );
		IsInstalled = files is { IsValid: true } && files.FileExists( ExecutableKey.Rdr1.FileName ) && files.DirectoryExists( "game" );
		Storage = IsInstalled ? new MountStorage( files, "" ) : null;
	}

	protected override Task Mount( MountContext context )
	{
		var times = new LoadTimes();
		byte[] key;
		using ( var exe = Storage.Open( ExecutableKey.Rdr1.FileName ) ) key = Try( ExecutableKey.Rdr1.FileName, () => ExecutableKey.Rdr1.Find( exe ) );
		if ( key is null )
		{
			Warn( "the archive key wasn't found in rdr.exe, this build isn't supported yet" );
			return Task.CompletedTask;
		}

		var archives = new List<(string Path, Rpf6Archive Archive)>();
		var names = new Rdr1Names();
		foreach ( var path in Storage.Find( "game", "*.rpf" ) )
		{
			var archive = times.Measure( "archives", () => Try( path, () => { using var stream = Storage.Open( path ); return Rpf6Archive.Read( stream, key ); } ) );
			if ( archive is null ) continue;
			foreach ( var entry in archive.Entries )
			{
				if ( entry.IsDirectory || entry.Size <= 0 ) continue;
				if ( !byHash.TryGetValue( entry.NameHash, out var same ) ) byHash[entry.NameHash] = same = [];
				same.Add( (entry.Parent >= 0 ? archive.Entries[entry.Parent].NameHash : 0, path, entry) );
			}
			// Territory archives are the open world. Only the place around a cutscene is ever read from them, and the game's
			// own index says what's in each, so there are no names to work out.
			if ( path.Contains( "/territory", StringComparison.OrdinalIgnoreCase ) ) continue;
			archives.Add( (path, archive) );
			foreach ( var entry in archive.Entries ) names.Want( entry );
		}
		Array.Clear( key );
		RecoverNames( archives, names, times );
		// Existing name caches can predate the final intro scenes. Offer these on warm loads too.
		foreach ( var scene in new[] { "intro_b_seq", "intro01_cs02", "intro01_cs03", "intro_01_cs03", "intro_02", "intro_sequence_4" } )
			names.Offer( scene );

		if ( Find( "smictofragmap.txt" ) is { } list ) sharedTextures = Try( list.Name, () => RdrSharedTextures.Read( list.Read() ), sharedTextures );
		foreach ( var (path, archive) in archives )
			foreach ( var entry in archive.Entries )
				if ( !entry.IsDirectory && entry.Size > 0 ) Add( path, archive, entry, names );
		ReadWeapons();
		foreach ( var asset in Models.Values.Where( x => x.Kind == AssetKind.Character ).ToArray() ) Models[asset.Name] = Detailed( asset );
		foreach ( var asset in Models.Values.ToArray() ) Models[asset.Name] = asset with { Shared = SharedBy( asset.Name ) };

		Cutscenes.Sort( StringComparer.OrdinalIgnoreCase );
		Register( context );
		int Count( AssetKind kind ) => Models.Values.Count( x => x.Kind == kind );
		Say( $"{archives.Count} archives, {names.Known} of {names.Wanted} names recovered, {Count( AssetKind.Weapon )} weapons, {Count( AssetKind.Vehicle )} vehicles, {Count( AssetKind.Character )} characters, {Cutscenes.Count} cutscenes. Nothing was copied or changed." );
		Say( $"v42 mounted in {times}" );
		IsMounted = archives.Count > 0;
		return Task.CompletedTask;
	}

	/// <summary>
	/// Searching the archives for names takes a while and always finds the same ones, so the list is saved in s&amp;box's
	/// cache. It holds names only, and is made again if the game's archives change.
	/// </summary>
	void RecoverNames( List<(string Path, Rpf6Archive Archive)> archives, Rdr1Names names, LoadTimes times )
	{
		var cacheKey = $"rage:{Ident}:names:v3:{Convert.ToHexString( names.Fingerprint() )}";
		if ( Try( "saved names", () => FileSystem.Cache.TryGet( cacheKey, out var saved ) ? saved : null ) is { } known )
		{
			names.Import( known );
			if ( names.Known > 0 ) return;
		}

		var timer = System.Diagnostics.Stopwatch.StartNew();
		foreach ( var (path, _) in archives ) names.Offer( path );
		var pending = new List<(string Path, Rpf6Entry Entry)>();
		foreach ( var (path, archive) in archives )
			foreach ( var entry in archive.Entries )
				if ( !entry.IsDirectory && !entry.IsResource && entry.Size is not 0 and <= 4 * 1024 * 1024 ) pending.Add( (path, entry) );

		Search( pending, names );
		names.OfferRelated();
		times.Add( "recovering names, saved for next time", timer.Elapsed );
		Try( "saving names", () => { FileSystem.Cache.Set( cacheKey, names.Export() ); return true; } );
	}

	/// <summary>
	/// Splits the search between this thread and some helpers. Helpers that never get to start aren't waited for, so
	/// this can't hang when every other thread is itself waiting for the mount.
	/// </summary>
	void Search( List<(string Path, Rpf6Entry Entry)> pending, Rdr1Names names )
	{
		if ( pending.Count == 0 ) return;
		var next = -1;
		var done = 0;
		var finished = new TaskCompletionSource();
		for ( var i = 1; i < Readers; i++ ) _ = GameTask.RunInThreadAsync( Work );
		Work();
		finished.Task.Wait();

		void Work()
		{
			var mine = names.Fork();
			var handled = 0;
			try
			{
				for ( int i; (i = Interlocked.Increment( ref next )) < pending.Count; )
				{
					handled++;
					if ( Try( pending[i].Path, () => Read( pending[i].Path, pending[i].Entry ) ) is { } data ) mine.Harvest( data );
				}
			}
			finally
			{
				// Counted even after an error, or the mount would wait for it forever
				if ( handled > 0 )
					lock ( pending )
					{
						names.Merge( mine );
						if ( (done += handled) == pending.Count ) finished.SetResult();
					}
			}
		}
	}

	/// <summary>A file by its full name, wherever it is. Doesn't need the name to have been recovered.</summary>
	/// <param name="folder">The folder it's in, for names that several have.</param>
	RageFile Find( string name, string folder = null )
	{
		if ( string.IsNullOrEmpty( name ) || !byHash.TryGetValue( RageHash.Of( name ), out var same ) ) return null;
		var hash = folder is null ? 0 : RageHash.Of( folder );
		var index = folder is null ? same.Count - 1 : same.FindIndex( x => x.Folder == hash );
		if ( index < 0 ) return null;
		var (_, path, entry) = same[index];
		return new RageFile( $"{path}|{(folder is null ? "" : $"{folder}/")}{name}", name, () => Read( path, entry ), entry.IsResource ? () => Borrow( path, entry ) : null );
	}

	internal override (string File, string Name) Sitting => ("gent", "gent_wag_drv_hnd_sit");

	/// <summary>The names of the women in Red Dead Redemption don't all say so.</summary>
	static readonly string[] Women = ["female", "woman", "women", "girl", "wife", "daughter", "prostitute", "nun_", "nun0", "sister", "widow", "bonnie", "matronly", "_mom", "_jenny", "_mrs", "_miss", "_clara", "_eva", "amb_f", "_loa"];

	private protected override (string Style, bool Woman, bool Lead) Manner( string character ) =>
		(null, Women.Any( x => $"{character}_".Contains( x, StringComparison.OrdinalIgnoreCase ) ), character.StartsWith( "player", StringComparison.OrdinalIgnoreCase ));

	/// <summary>
	/// The texture files a model or sector takes from, apart from its own. Vehicles, animals and props come with textures of
	/// a few pixels and have the proper ones beside them, and what several people have in common, such as their skin and
	/// saddles, is in one file for all of them.
	/// </summary>
	RageFile[] SharedBy( string name ) => [.. (sharedTextures.GetValueOrDefault( name ) ?? []).Select( x => Find( $"{x}.wtd" ) ).Prepend( Find( $"{name}_hilod.wtd" ) ).Append( Find( "fragmenttexturelist.wtd" ) ).Append( Common ).OfType<RageFile>()];

	internal override VehicleSpec SpecOf( string vehicle )
	{
		lock ( Vehicles )
		{
			if ( Vehicles.TryGetValue( vehicle, out var known ) ) return known;
			string Text( string extension ) => Find( $"{vehicle}{extension}" ) is { } file ? Try( file.Name, () => System.Text.Encoding.UTF8.GetString( file.Read() ) ) : null;
			return Vehicles[vehicle] = VehicleSpec.ReadRdr( vehicle, Text( ".vehsim" ), Text( ".vehdraft" ) );
		}
	}

	byte[] Read( string path, Rpf6Entry entry )
	{
		using var stream = Storage.Open( path );
		return Rpf6Archive.ReadPayload( stream, entry );
	}

	(byte[], int) Borrow( string path, Rpf6Entry entry )
	{
		using var stream = Storage.Open( path );
		var block = RagePool.Rent( (int)entry.Size );
		stream.Position = entry.Offset;
		stream.ReadExactly( block, 0, (int)entry.Size );
		return (block, (int)entry.Size);
	}

	void Add( string path, Rpf6Archive archive, Rpf6Entry entry, Rdr1Names names )
	{
		var name = names.Resolve( entry.NameHash );
		if ( !names.IsKnown( entry.NameHash ) || !name.Contains( '.' ) )
			name += Rpf6Archive.ExtensionOf( entry.ResourceType );
		if ( entry.ResourceType == 31 && name.StartsWith( "dict-" ) && entry.Parent >= 0 ) name = $"{names.Resolve( archive.Entries[entry.Parent].NameHash )}_{name}";
		var file = new RageFile( $"{path}|{name}", name, () => Read( path, entry ) );
		Files.Add( file );

		if ( path.EndsWith( "/cutscene.rpf", StringComparison.OrdinalIgnoreCase ) && file.Extension is ".cutbin" or ".cut" or ".rbf" ) Cutscenes.Add( file.Stem );
		if ( file.Extension != ".wft" ) return;
		AssetKind? kind = Rdr1Names.IsCharacter( file.Stem ) ? AssetKind.Character : Any( VehicleWords ) && !file.Stem.StartsWith( "p_" ) && !file.Stem.Contains( "_fragment" ) ? AssetKind.Vehicle : Any( WeaponWords ) ? AssetKind.Weapon : null;
		if ( kind is not null ) Models[file.Stem] = new ModelAsset( kind.Value, file.Stem, file, null, null );
		bool Any( string[] words ) => words.Any( file.Stem.Contains );
	}

	/// <summary>Characters keep their best detail level in a file of its own, and only fall back to the fragment.</summary>
	ModelAsset Detailed( ModelAsset asset )
	{
		asset = asset with { Face = Find( $"{asset.Name}_fexp.wedt" ) ?? Find( $"{asset.Name}.wedt" ) };
		return (Find( $"{asset.Name}_hilod.wfd" ) ?? Find( $"{asset.Name}.wfd" )) is { } detailed ? asset with { File = detailed, Skeleton = Find( $"{asset.Name}.wft" ) } : asset;
	}

	internal override ModelAsset FindActor( CutsceneDescription scene, string name )
	{
		return RdrActorNames.Candidates( name ).Select( FindExtra ).FirstOrDefault( x => x is not null );
	}

	internal override ModelAsset FindExtra( string name ) => Models.TryGetValue( name, out var known ) ? known :
		Detailed( new ModelAsset( AssetKind.Character, name, Find( $"{name}.wft" ), null, null ) ) is { File: not null } found ? found with { Shared = SharedBy( name ) } : null;

	internal CutsceneDescription ReadCast( string name )
	{
		var file = Files.Get( name, ".cutbin" ) ?? Files.Get( name, ".cut" ) ?? Files.Get( name, ".rbf" );
		if ( file is null ) return null;
		return Try( file.Name, () => RdrCutReader.Read( file.Read(), name ) );
	}

	internal override CutsceneDescription ReadCutscene( string name )
	{
		var scene = ReadCast( name );
		if ( scene is null ) return null;
		var lengths = new List<float>();
		while ( FindClips( RdrCutReader.DictionaryName( name, lengths.Count ) ) is { } part )
			lengths.Add( Try( part.Name, () => Core.Animation.RageClip.ReadLength( part.ReadResource(), Game ) ) );
		RdrCutReader.Choose( scene, x => Find( $"{x}.awc" ) is { } recording ? Try( recording.Name, () => RdrAudio.Read( recording.Read() ).Seconds ) : null );
		RdrCutReader.Split( scene, lengths );
		foreach ( var text in scene.TextFiles.Select( x => Find( $"subtitle_{x}_win32.strtbl" ) ).OfType<RageFile>() )
			if ( Try( text.Name, () => RdrText.Read( text.Read() ) ) is { } said )
				scene.Lines = [.. scene.Lines.Select( x => said.TryGetValue( RageHash.Of( x.Name ), out var line ) ? x with { Text = RdrText.Plain( line ) } : x )];
		foreach ( var note in scene.Notes ) Warn( $"{name}: {note}" );
		return scene;
	}

	/// <summary>What the game has written down, out of the files that are asked for: one for each mission, and "global" for everything else.</summary>
	internal override Core.Missions.GameTexts ReadTexts( string[] parts )
	{
		var all = new Dictionary<uint, string>();
		foreach ( var part in parts )
		{
			if ( Find( $"{part}_win32.strtbl" ) is not { } file ) { SayOnce( $"there's no '{part}' among its texts" ); continue; }
			foreach ( var (label, text) in Try( file.Name, () => RdrText.Read( file.Read() ) ) ?? [] ) all[label] = text;
		}
		return all.Count == 0 ? null : new( all );
	}

	internal override RageFile FindClips( string name ) => Files.Get( name, ".was" ) ?? Files.Get( name, ".wcdt" );

	internal override Recording ReadCutsceneAudio( string name )
	{
		var file = Find( $"{name}.awc" );
		if ( file is null ) Warn( $"no recording was found for '{name}'" );
		return file is null ? null : Try( name, () => new Recording( null, RdrAudio.Read( file.Read() ) ) );
	}

	private protected override RageFile UsualFace => Find( "player_default_cs_fexp.wedt" );

	internal override List<RdrSound> ReadGun( string model )
	{
		if ( GunSounds.Files( model ).Select( x => Find( $"{x}.awc" ) ).FirstOrDefault( x => x is not null ) is not { } file ) { SayOnce( $"no sounds were found for '{model}'" ); return null; }
		var skipped = new Dictionary<string, int>();
		var sounds = Try( file.Name, () => RdrAudio.ReadAll( file.Read(), x => skipped[x] = skipped.GetValueOrDefault( x ) + 1 ) );
		foreach ( var (why, times) in skipped ) SayOnce( $"{file.Name}: {times} skipped, {why}" );
		return sounds;
	}

	void ReadWeapons()
	{
		var texts = new Dictionary<string, string>();
		string Text( string name ) => texts.TryGetValue( name, out var known ) ? known : texts[name] = Find( name ) is { } file ? Try( name, () => System.Text.Encoding.Latin1.GetString( file.Read() ) ) : null;
		foreach ( var asset in Models.Values.Where( x => x.Kind == AssetKind.Weapon ) )
			if ( Try( asset.Name, () => RdrWeapons.For( asset.Name, Text ) ) is { } weapon ) Weapons[asset.Name] = weapon;
	}

	internal override (List<SoundTable> Sounds, List<SoundTable> Things) ReadSoundLists()
	{
		List<SoundTable> Read( params string[] names ) => names.Select( x => Find( x ) ).FirstOrDefault( x => x is not null ) is { } file && Try( file.Name, () => new SoundTable( file.Read() ) ) is { } list ? [list] : [];
		return (Read( "sounds.dat20" ), Read( "game.dat46", "game.dat45" ));
	}

	/// <summary>They're six brush strokes in the file its whole display is in, and the only pictures of that size there.</summary>
	internal override List<RageTexture> ReadMarks() => Find( "mp_hud.wsf" ) is not { } file ? [] : Try( file.Name, () =>
		TextureReader.Search( file.ReadResource(), Game, ( name, width, height ) => name.StartsWith( "mp_hud_" ) && width == 96 && height == 96 ), [] );

	/// <summary>All of its letters are in one file, each kind on a sheet of its own, and most of them for languages far from this one.</summary>
	internal override LetterSheet ReadLetters() => Find( "fontTexDict.wtd" ) is not { } file ? null : Try( file.Name, () =>
	{
		using var sheets = file.OpenResource();
		return LetterSheet.Open( GameFont.Narrow, TextureReader.ReadOne( sheets, Game, "rdr2narrow.charset_0" ) );
	} );
	internal override RageTexture ReadIcon( string weapon ) => WeaponDial.Picture( weapon ) is { } name && Find( $"{name}.wtd" ) is { } file ? Decode( file )?.Values.FirstOrDefault() : null;
	internal override List<RageTexture> ReadDial() => Find( "mp_hud.wsf" ) is not { } file ? [] : Try( file.Name, () => { using var display = file.OpenResource(); return WeaponDial.Parts( display ); }, [] );

	/// <summary>The credits' own screen has the game's name in it, and everybody else's.</summary>
	const string CreditsScreen = "credits.wsf";

	internal override RageTexture ReadTitle( string name )
	{
		if ( name == CutsceneScore.Name )
			return Find( CreditsScreen ) is not { } screen ? null : Try( screen.Name, () => TextureReader.Search( screen.ReadResource(), Game, ( _, width, height ) => width == 1024 && height == 512 ), [] ).FirstOrDefault();
		return Find( $"{name}.wtd" ) is { } file ? Decode( file )?.Values.FirstOrDefault() : null;
	}

	internal override List<CreditLine> ReadCredits() => Find( CreditsScreen ) is not { } file ? [] : Try( file.Name, () =>
	{
		// What everybody did is written in the player's own language, with all of the game's other texts
		var texts = ReadTexts( ["global"] );
		var movie = file.ReadResource();
		return RdrCredits.Read( movie.Slice( RageResource.VirtualBase, movie.Available( RageResource.VirtualBase ), "credits" ), x => x.StartsWith( "Credit" ) ? texts?[x] : null );
	}, [] );

	internal override byte[] ReadSpeechList() => Find( "speech.dat" )?.Read();

	internal override List<(uint Wave, short[] Samples, int Rate, float Loud, int Loop)> ReadSounds( string bank, HashSet<uint> wanted )
	{
		var name = $"{bank.Split( '\\', '/' )[^1].ToLowerInvariant()}.awc";
		if ( !byHash.TryGetValue( RageHash.Of( name ), out var same ) ) { SayOnce( $"there's no '{name}' among the sound files" ); return []; }
		var (_, path, entry) = same[^1];
		// Ids in the file have a few bits less than the names have
		var ids = wanted.GroupBy( x => (int)(x & 0x1FFFFFFF) ).ToDictionary( x => x.Key, x => x.First() );
		var found = new List<RdrSound>();
		void Report( string why ) => SayOnce( $"{name}: {why}" );
		if ( entry.IsCompressed ) found = RdrAudio.ReadAll( Read( path, entry ), Report, ids.ContainsKey );
		else
		{
			// The largest has thousands of them in it, so only what's wanted is read
			using var stream = Storage.Open( path );
			found = RdrAudio.ReadSome( ( at, size ) =>
			{
				if ( at < 0 || size < 0 || at + size > entry.Size ) throw new RageFormatException( "sound file is truncated" );
				var part = new byte[size];
				stream.Position = entry.Offset + at;
				stream.ReadExactly( part );
				return part;
			}, Report, ids.ContainsKey );
		}
		return [.. found.Where( x => x.Samples is not null ).Select( x => (ids[x.Id], x.Samples, x.Rate, x.Volume, -1) )];
	}

	private protected override RageFile FindEffectPicture( string name ) => Find( $"{name}.dds" );

	internal override void NoteSoundSettings( string name )
	{
		if ( Find( "sounds.dat20" ) is not { } file || Try( file.Name, file.Read ) is not { } settings ) return;
		var wanted = BitConverter.GetBytes( RageHash.Of( name ) );
		var at = 0;
		for ( var found = 0; found < 3 && settings.AsSpan( at ).IndexOf( wanted ) is var next && next >= 0; found++ )
		{
			at += next;
			var from = Math.Max( 0, at - 48 );
			Say( $"sound settings for '{name}' at {at}: {Convert.ToHexString( settings, from, Math.Min( 128, settings.Length - from ) )}" );
			at += 4;
		}
	}

	/// <summary>A place's index, read once. Null if it's missing or doesn't read.</summary>
	RdrSector Place( string name )
	{
		lock ( placeLock )
		{
			if ( places.TryGetValue( name, out var known ) ) return known;
			var file = Find( $"{name}.wsi" );
			return places[name] = file is null ? null : Try( file.Name, () => RdrSector.Read( file.ReadResource() ) );
		}
	}

	/// <summary>The places whose bounds a cutscene is in or next to, from the game's index of the whole map.</summary>
	List<(string Name, RdrSector Sector)> PlacesAround( RVec3 point )
	{
		var result = new List<(string, RdrSector)>();
		void Look( string name, int depth )
		{
			if ( Place( name ) is not { } sector ) return;
			if ( sector.Places.Count == 0 ) { result.Add( (name, sector) ); return; }
			// The map's index lists places, and its terrain is one that lists more
			if ( depth < 3 )
				foreach ( var place in sector.Places )
					if ( place.Name != name && !IsAlternative( place.Name ) && RdrSector.Distance( place.Min, place.Max, point ) <= SetRadius ) Look( place.Name, depth + 1 );
		}
		Look( "swall", 0 );
		return result;
	}

	/// <summary>Some places have a second version for after a mission, and the zombie story brings its own.</summary>
	bool IsAlternative( string place ) => place.StartsWith( "dlc" ) || place.EndsWith( "after" ) && Find( $"{place[..^5]}before.wsi" ) is not null;

	internal override List<SetModel> FindSet( CutsceneDescription scene, CutsceneSection section )
	{
		_ = Snow;
		var found = new List<(string Name, uint Hash, RageFile File, IReadOnlyList<RageFile> Textures, RVec3 Position, RQuat Rotation, float Distance)>();
		var missing = new HashSet<string>();
		foreach ( var (place, whole) in PlacesAround( section.Offset ) )
		{
			var common = Find( $"{place}.wvd" );
			foreach ( var sector in whole.Current() )
			{
				var away = sector.DistanceTo( section.Offset );
				if ( sector.Pieces.Count == 0 || away > SetRadius ) continue;
				// Towns can hold extra props for multiplayer games
				if ( sector.Name.Contains( "_ffa0" ) || sector.Name.Contains( "_base0" ) ) continue;
				var file = Find( $"{sector.Name}.wvd" ) ?? Find( $"{sector.Name}_non-terrain.wvd" );
				List<RageFile> textures = [.. new[] { common }.OfType<RageFile>(), .. SharedBy( $"${sector.Name}" ), .. SharedBy( $"${sector.Name}_non-terrain" )];
				foreach ( var piece in sector.Pieces )
				{
					var distance = MathF.Sqrt( (piece.Position - section.Offset).LengthSquared );
					if ( piece.IsProp )
					{
						if ( distance > SetRadius * 0.7f || section.Hidden.Any( h => h.Model == piece.Name && (h.Position + section.Offset - piece.Position).LengthSquared <= h.Radius * h.Radius ) ) continue;
						if ( Find( $"{piece.Name}.wft" ) is not { } prop ) { missing.Add( piece.Name ); continue; }
						found.Add( (piece.Name, 0, prop, [.. SharedBy( piece.Name ), .. textures], piece.Position, piece.Rotation, distance) );
					}
					else if ( file is not null )
						// A building's own position is often far from its walls, so those go by how close the building is. They come
						// before the small things around them.
						found.Add( ($"{sector.Name}_{piece.Name}", RageHash.Of( piece.Name ), file, textures, piece.Position, piece.Rotation, sector.Name.Contains( "props" ) || sector.Name.EndsWith( "_x" ) ? distance : away * 0.3f) );
				}
			}
		}
		if ( missing.Count > 0 ) Warn( $"'{scene.Name}' has no file for {missing.Count} props, such as {string.Join( ", ", missing.Take( 5 ) )}" );

		var result = found.Where( x => x.Distance <= SetRadius ).OrderBy( x => x.Distance ).Take( SetBudget ).GroupBy( x => (x.Name, x.File.Source) )
			.Select( x => new SetModel( x.Key.Name, x.First().Hash, x.First().File, x.First().Textures, [.. x.Select( p => ModelFactory.ToTransform( Axes, p.Position - section.Offset, p.Rotation ) )] ) ).ToList();
		result.AddRange( Ground( section ) );
		result.AddRange( Plants( scene, section ) );
		return result;
	}

	/// <summary>There's only the one map, so it has all of it.</summary>
	internal override MapChanges FindChanges( WorldMap map, CutsceneDescription scene, CutsceneSection section )
	{
		var hidden = new HashSet<int>();
		if ( section.Hidden.Count == 0 ) return new( [], hidden );
		var spot = new WorldSpot( map, section.Offset, SetRadius );
		foreach ( var (place, model, radius) in section.Hidden ) foreach ( var node in spot.At( RageHash.Of( model ), section.Offset + place, radius ) ) spot.Add( node, hidden );
		return new( [], hidden );
	}

	/// <summary>Trees, bushes and loose rocks around a scene, and grass close to it.</summary>
	List<SetModel> Plants( CutsceneDescription scene, CutsceneSection section )
	{
		var found = new List<RdrPlant>();
		void Read( IEnumerable<string> names, Func<RageResource, List<RdrPlant>> read )
		{
			// Squares with nothing in them have no file
			foreach ( var file in names.Select( x => Find( x ) ).OfType<RageFile>() ) found.AddRange( Try( file.Name, () => read( file.ReadResource() ), [] ) );
		}
		Read( RdrPlants.TreeFiles( section.Offset, TreeRadius ), x => RdrPlants.ReadTrees( x, section.Offset, TreeRadius ) );
		Read( RdrPlants.GrassFiles( section.Offset, GrassRadius ), x => RdrPlants.ReadGrass( x, section.Offset, GrassRadius ) );

		var result = new List<SetModel>();
		var missing = new List<string>();
		foreach ( var kind in found.GroupBy( x => x.Model ) )
		{
			// Some of the snow's grass is listed but was never made, so the game has nothing there either
			if ( Find( $"{kind.Key}.wft" ) is not { } file ) { missing.Add( kind.Key ); continue; }
			var places = kind.OrderBy( x => (x.Position - section.Offset).LengthSquared )
				.Select( x => ModelFactory.ToTransform( Axes, x.Position - section.Offset, x.Rotation ).WithScale( x.Scale ) ).ToList();
			// Joined ones belong to this spot, so another scene can't share them
			result.Add( places.Count <= MostApart ? new SetModel( kind.Key, 0, file, SharedBy( kind.Key ), places )
				: new SetModel( $"{kind.Key}_{section.Offset.X:0}_{section.Offset.Z:0}", 0, file, SharedBy( kind.Key ), [Transform.Zero] ) { Scattered = places } );
		}
		if ( missing.Count > 0 ) Warn( $"'{scene.Name}' has no file for {missing.Count} plants, such as {string.Join( ", ", missing.Take( 5 ) )}" );
		return result;
	}

	/// <summary>Every square of ground on the map, read once.</summary>
	List<RdrGround> GroundSquares()
	{
		lock ( placeLock ) return ground ??= Find( "lod.wtl" ) is { } index ? Try( index.Name, () => RdrTerrain.Read( index.ReadResource() ), [] ) : [];
	}
	List<RdrGround> ground;

	/// <summary>The ground is one map-wide system of its own, with its corners already where they belong.</summary>
	IEnumerable<SetModel> Ground( CutsceneSection section )
	{
		var squares = RdrTerrain.Near( GroundSquares(), section.Offset, GroundRadius );
		var at = ModelFactory.ToTransform( Axes, RVec3.Zero - section.Offset, RQuat.Identity );
		return squares.Select( x => (Square: x, File: Find( x.File, x.Folder )) ).Where( x => x.File is not null )
			.Select( x => new SetModel( $"ground_{x.Square.Model:x8}", x.Square.Model, x.File, [.. x.Square.Textures.Select( t => Find( $"{t}.wtd" ) ).OfType<RageFile>()], [at] ) );
	}

	internal override List<StageLight> FindLights( CutsceneDescription scene, CutsceneSection section )
	{
		var hash = RageHash.Of( scene.Name );
		float Away( RdrLight x ) => MathF.Sqrt( (x.Position - section.Offset).LengthSquared );
		return [.. PlacesAround( section.Offset ).SelectMany( x => x.Sector.All() ).SelectMany( x => x.Lights )
			// Those kept for this scene first, then ordinary lamps nearby
			.Where( x => x.Intensity > 0.01f && x.Range > 0.1f && (x.Scene == hash || x.Scene == 0 && Away( x ) < 20) ).OrderBy( x => x.Scene != hash ).ThenBy( Away ).Take( MaxLights )
			.Select( x => new StageLight( x.Position - section.Offset, x.Direction, x.Colour, x.Intensity * LightScale, x.Range, x.IsSpot ? x.Cone : 0 ) )];
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		byHash.Clear();
		sharedTextures.Clear();
		lock ( placeLock ) { places.Clear(); ground = null; }
		lock ( worldLock ) (world, frontier) = (null, null);
	}
}
