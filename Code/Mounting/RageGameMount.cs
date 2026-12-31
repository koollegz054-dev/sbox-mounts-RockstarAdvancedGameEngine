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
using RageMounts.Gameplay;

namespace RageMounts.Mounting;

/// <summary>What the Q menu and the gameplay components can ask for by name.</summary>
internal enum AssetKind { Weapon, Vehicle, Character }

/// <summary>A model the mount offers, and where its files are.</summary>
internal sealed record ModelAsset( AssetKind Kind, string Name, RageFile File, RageFile Textures, RageFile Skeleton )
{
	/// <summary>Texture dictionaries it shares with other models.</summary>
	public IReadOnlyList<RageFile> Shared { get; init; } = [];
	/// <summary>How an RDR1 character's face moves.</summary>
	public RageFile Face { get; init; }
	/// <summary>GTA IV's hats and glasses for this character, and their textures.</summary>
	public RageFile Props { get; init; }
	public RageFile PropTextures { get; init; }
	/// <summary>Set for the player characters of GTA IV, who are stored as loose clothes and body parts.</summary>
	public RageFileIndex Pieces { get; init; }
	/// <summary>The same for a good many of GTA V's, looked for once they're needed. And the hats and glasses they have that way.</summary>
	public Func<RageFileIndex> Wardrobe { get; init; }
	public Func<RageFileIndex> Trinkets { get; init; }
	/// <summary>For GTA V's people who are all in one file, how their loose clothes hang.</summary>
	public RageFile Cloth { get; init; }
	/// <summary>Whether it's an animal of GTA V's, which nothing here can have walk about yet.</summary>
	public bool Tame { get; init; }
	/// <summary>Whether it's a thing of the map's that a scene uses, and nobody's body.</summary>
	public bool Prop { get; init; }
	/// <summary>For GTA V's guns, the models that go on them, and which bone each goes on.</summary>
	public IReadOnlyList<(string Bone, ModelAsset Asset)> Attached { get; init; } = [];
	/// <summary>For RDR1's horses, what they have on.</summary>
	public Tack Tack { get; init; }
}

/// <summary>One model of a cutscene's set, and everywhere it stands around the scene's origin.</summary>
/// <param name="Hash">Which model to take when the file holds several.</param>
/// <param name="Textures">Where to look for textures it doesn't have itself, in order.</param>
internal sealed record SetModel( string Name, uint Hash, RageFile File, IReadOnlyList<RageFile> Textures, List<Transform> Places )
{
	public string Path( RageGameMount mount ) => $"{mount.Ident}/set/{Name}.vmdl";
	/// <summary>How large it looks at most, as its size over how far away it is, or 1 if nobody knows.</summary>
	public float Size { get; init; } = 1;
	/// <summary>Which of the ways it can be coloured, for GTA V's.</summary>
	public int Tint { get; init; }
	/// <summary>
	/// For grass and bushes, of which there are thousands: every place one stands, nearest first. They're joined into one model
	/// that then goes in the only one of <see cref="Places"/>.
	/// </summary>
	public List<Transform> Scattered { get; init; }
}

/// <summary>How the map that's open differs from what a cutscene has around it.</summary>
/// <param name="Lacks">What isn't there, or not like that.</param>
/// <param name="Hidden">Which of the map's nodes shouldn't be there while it plays.</param>
internal sealed record MapChanges( List<SetModel> Lacks, IReadOnlyCollection<int> Hidden );

/// <summary>Where one of the open world's models is.</summary>
/// <param name="Hash">Which model to take when the file holds several.</param>
/// <param name="Textures">Where to look for textures it doesn't have itself, in order.</param>
internal sealed record WorldFile( RageFile File, uint Hash, IReadOnlyList<RageFile> Textures )
{
	/// <summary>Which of the ways it can be coloured, for GTA V's.</summary>
	public int Tint { get; init; }
	/// <summary>Lamps it has that its own file says nothing of.</summary>
	public IReadOnlyList<RageLight> Lights { get; init; } = [];
}

/// <summary>A cutscene's recording, read but not yet turned into a sound. Has one or the other.</summary>
internal sealed record Recording( RagePcm Pcm, OpusRecording Opus, Mp3Recording Mp3 = null );

/// <summary>
/// Shared by both games. A subclass indexes its archives and describes its assets, everything after that (models,
/// textures, clips, prefabs, cutscenes) works from the same neutral data.
/// </summary>
public abstract class RageGameMount : BaseGameMount
{
	internal abstract RageGame Game { get; }
	internal abstract RageAxes Axes { get; }
	internal IRageStorage Storage { get; private protected set; }
	internal RageFileIndex Files { get; } = new();
	internal Dictionary<string, ModelAsset> Models { get; } = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Everything that can be fought with, by its model.</summary>
	internal Dictionary<string, WeaponSpec> Weapons { get; } = new( StringComparer.OrdinalIgnoreCase );
	internal CarColours Paint { get; } = new();
	private protected Dictionary<string, VehicleSpec> Vehicles { get; } = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What the game says about one of its vehicles, or a fair guess.</summary>
	internal abstract VehicleSpec SpecOf( string vehicle );
	internal List<string> Cutscenes { get; } = [];
	/// <summary>The sounds its own list describes.</summary>
	internal ScriptSounds Sounds => sounds ??= new( this );
	ScriptSounds sounds;
	/// <summary>Reads the lists of what sounds are made of, and of what things sound like. The ones to go by first.</summary>
	internal abstract (List<SoundTable> Sounds, List<SoundTable> Things) ReadSoundLists();
	/// <summary>What everybody in it has to say.</summary>
	internal Voices Voices => voices ??= new( this );
	Voices voices;
	/// <summary>Whether somebody is a woman, as far as the game says.</summary>
	internal bool IsWoman( string character ) => Manner( character ).Woman;
	/// <summary>The game's list of everybody's lines, or null. Any thread.</summary>
	internal abstract byte[] ReadSpeechList();
	/// <summary>Some of what a voice has to say in one situation, for a game that keeps those by name in a file for each voice. Null for one that has a list of them instead.</summary>
	/// <param name="pick">Any number, to have others every time.</param>
	internal virtual List<Core.Audio.Awc7Sound> ReadLines( string voice, string situation, int most, int pick ) => null;
	/// <summary>Reads some of the recordings in a file.</summary>
	/// <param name="bank">What the list of sounds calls the file, with its folder.</param>
	/// <param name="wanted">The hashes of the recordings' names.</param>
	internal abstract List<(uint Wave, short[] Samples, int Rate, float Loud, int Loop)> ReadSounds( string bank, HashSet<uint> wanted );

	/// <summary>Reads some of the parts of what the game has written down, or null if it can't. Only what the missions need of it.</summary>
	internal virtual Core.Missions.GameTexts ReadTexts( string[] parts ) => null;
	/// <summary>The models of people and vehicles that come and go while playing.</summary>
	internal ModelShelf Shelf => shelf ??= new( this );
	ModelShelf shelf;

	readonly object cacheLock = new();
	readonly Dictionary<(RageTexture, RVec3), RageTexture> masks = [];
	readonly Dictionary<string, Lazy<Dictionary<string, RageTexture>>> dictionaries = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<RageClip>> clips = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Characters to try, in order, when the controller hasn't been given one.</summary>
	internal abstract string[] DefaultCharacters { get; }

	internal abstract CutsceneDescription ReadCutscene( string name );
	/// <summary>The clip dictionary file a cutscene section or movement set names.</summary>
	internal abstract RageFile FindClips( string name );
	/// <summary>The recording for a cutscene section, or null. <see cref="RageSoundLoader.Create"/> turns it into a sound.</summary>
	internal abstract Recording ReadCutsceneAudio( string name );

	/// <summary>Whose face to go by for someone in a scene who has none of their own. They're all built alike.</summary>
	private protected virtual RageFile UsualFace => null;

	/// <summary>How somebody's face moves, or null if it doesn't.</summary>
	/// <param name="scene">Whether they're in a cutscene, where everyone's does.</param>
	internal FaceControls ReadFace( ModelAsset asset, bool scene )
	{
		FaceControls Read( RageFile file ) => file is null ? null : Try( file.Name, () => file.Take( r => FaceControls.Read( r ) ) );
		return Read( asset.Face ) ?? (scene ? Read( UsualFace ) : null);
	}

	/// <summary>Everything a gun does that can be heard, or null if there's no telling. Only RDR1's scenes need it.</summary>
	internal virtual List<RdrSound> ReadGun( string model ) => null;
	/// <summary>Notes in the log what the game's sound settings have on a recording, to tell how close a worked out start is.</summary>
	internal virtual void NoteSoundSettings( string name ) { }
	/// <summary>Finds the models that make up the interior or map piece around a cutscene. Nothing is loaded yet.</summary>
	internal abstract List<SetModel> FindSet( CutsceneDescription scene, CutsceneSection section );
	/// <summary>
	/// The same for a scene that plays on the map itself, which has nearly all of that already. Also finds what the scene takes
	/// off the map, mostly because it brings its own to break or pick up.
	/// </summary>
	internal abstract MapChanges FindChanges( WorldMap map, CutsceneDescription scene, CutsceneSection section );
	/// <summary>Lights the map keeps for this scene. GTA IV animates its scene lights instead.</summary>
	internal virtual List<StageLight> FindLights( CutsceneDescription scene, CutsceneSection section ) => [];
	/// <summary>The files for a cutscene's actor. Props aren't offered in the menu, but a scene can still use them.</summary>
	internal abstract ModelAsset FindActor( CutsceneDescription scene, string name );

	/// <summary>The files for something a character wears, such as a hat, or null. Only RDR1 keeps those apart.</summary>
	internal virtual ModelAsset FindExtra( string name ) => null;

	/// <summary>What the game's whole map is called.</summary>
	internal abstract string WorldName { get; }
	/// <summary>The map as something to pick from the list of maps, and the name of its file there. Null if the game's map isn't here.</summary>
	private protected abstract (string File, ResourceLoader Loader)? WorldScene { get; }
	/// <summary>Others it has, or the same one at another time.</summary>
	private protected virtual IEnumerable<(string File, ResourceLoader Loader)> MoreScenes => [];
	/// <summary>Which of its maps is open, if it has several. Everything here about the map is about that one.</summary>
	internal virtual int Part { get => 0; set { } }
	internal virtual string NameOf( int part ) => WorldName;
	internal virtual RVec3 StartOf( int part ) => WorldStart;
	/// <summary>Whether a place is on the one that's open, and if it's for a cutscene, whether that belongs there.</summary>
	internal virtual bool Covers( RVec3 place, string scene = null ) => true;
	/// <summary>A picture the game has of its map, or null. Main thread only.</summary>
	internal virtual Texture WorldPicture() => null;
	/// <summary>Metres it's usual to see on it, where the haze has become the only thing there is.</summary>
	internal abstract float Sight { get; }
	/// <summary>How much further than the game itself to show its map in full, as the older two were made for much less.</summary>
	internal virtual float Generous => 1.25f;
	/// <summary>The colour of water that has none of its own.</summary>
	internal virtual (byte Red, byte Green, byte Blue) Sea => (52, 62, 60);
	/// <summary>What its skies are like, or null if that's not to be found. Any thread.</summary>
	internal abstract Skies ReadSkies();
	/// <summary>The hour and the weather a cutscene is made for, or null if it takes whatever there is.</summary>
	internal virtual (float? Hour, string Weather)? SkyOf( string scene, (float? Hour, uint Weather) said, Skies skies )
	{
		var weather = said.Weather == 0 ? null : skies.Weathers.FirstOrDefault( x => RageHash.Of( x ) == said.Weather );
		return said.Hour is null && weather is null ? null : (said.Hour, weather);
	}
	/// <summary>Where the weather is always the same. Safe on any thread.</summary>
	internal virtual IReadOnlyList<WeatherZone> WeatherZones => [];
	/// <summary>Where snow can lie on the map, as a picture of all of it from above, and what it looks like close up. Null if it never snows.</summary>
	internal virtual (PreparedTexture Map, PreparedTexture Bump)? Snow => null;
	/// <summary>Its pictures of the moon and the stars, either of which can be null. Any thread.</summary>
	internal virtual (RageTexture Moon, RageTexture Stars) ReadSkyPictures() => default;
	/// <summary>The drawing it has of its map, or null if that isn't here.</summary>
	internal virtual MapSheet MapSheet => null;
	/// <summary>Where on it to start, in its own metres. A little above the ground is fine.</summary>
	internal abstract RVec3 WorldStart { get; }
	/// <summary>
	/// Everything there is on the game's map and where, but nothing of what it looks like. Takes a moment the first time, so
	/// do it off the main thread.
	/// </summary>
	internal abstract WorldMap ReadWorld();
	/// <summary>The files of one of the map's models, or null if the game hasn't got it.</summary>
	internal abstract WorldFile FindWorldFile( WorldKind kind );
	/// <summary>What the numbers on the map's collision mean.</summary>
	internal abstract string[] ReadSolidNames();
	/// <summary>Finds out where everything solid is. Call <see cref="ReadWorld"/> first.</summary>
	internal abstract SolidMap OpenSolids( WorldMap map );
	/// <summary>The squares of the map where something grows. Only RDR1's trees and grass are apart from the rest.</summary>
	internal virtual IReadOnlyList<RdrField> Fields => [];
	internal virtual List<PlantPatch> ReadField( RdrField field ) => [];
	internal virtual WorldFile FindPlant( string model ) => null;

	/// <summary>Every road the game's own traffic uses. Reads files, so do it off the main thread.</summary>
	internal abstract RoadMap ReadRoads();
	/// <summary>Where the game's own people walk.</summary>
	internal abstract WalkMap OpenWalks();
	/// <summary>Finds who and what belongs at a place, in the game's metres. Call <see cref="ReadWorld"/> first.</summary>
	internal abstract Func<RVec3, Crowd> ReadPopulace();
	/// <summary>Whether there are people walking about at a place, or only passing through.</summary>
	internal virtual bool IsLived( RVec3 place ) => true;

	/// <summary>Which of a map's placements stand on each square of its collision.</summary>
	/// <param name="solid">Whether one of its models can be bumped into.</param>
	private protected static Dictionary<(int X, int Y), List<int>> StandingOn( WorldMap map, Func<int, bool> solid )
	{
		var result = new Dictionary<(int, int), List<int>>();
		for ( var i = 0; i < map.Nodes.Length; i++ )
		{
			var node = map.Nodes[i];
			if ( node.Kind < 0 || !solid( node.Kind ) ) continue;
			var (a, b) = map.Flat( node.Middle );
			var square = ((int)MathF.Floor( a / SolidMap.Size ), (int)MathF.Floor( b / SolidMap.Size ));
			if ( !result.TryGetValue( square, out var list ) ) result[square] = list = [];
			list.Add( i );
		}
		return result;
	}

	/// <summary>
	/// Does many small jobs on this thread and a few others. Helpers that never get to start aren't waited for, so this
	/// can't hang when every other thread is busy.
	/// </summary>
	private protected static void SideBySide( int count, Action<int> job )
	{
		if ( count == 0 ) return;
		int next = -1, done = 0;
		var finished = new TaskCompletionSource();
		for ( var i = 1; i < 4; i++ ) _ = GameTask.RunInThreadAsync( Work );
		Work();
		finished.Task.Wait();

		void Work()
		{
			for ( int i; (i = System.Threading.Interlocked.Increment( ref next )) < count; )
				try { job( i ); }
				finally { if ( System.Threading.Interlocked.Increment( ref done ) == count ) finished.SetResult(); }
		}
	}

	/// <summary>Set when the PC ran out of memory while loading, so whatever can be left out is.</summary>
	internal bool LowMemory { get; set; }

	/// <summary>How many times it has. Whoever sees this change can let go of what it doesn't need, and try again later.</summary>
	internal int Shortages => shortages;
	int shortages;

	/// <summary>Whether something went wrong only because the PC had no memory left. s&amp;box doesn't let addons name this kind of error.</summary>
	internal static bool IsShortage( Exception e ) => e is not null && (e.Message.Contains( "OutOfMemory" ) || e.Message.Contains( "Insufficient system resources" ) || IsShortage( e.InnerException ));

	/// <summary>Notes that the PC ran out of memory, and says so the first time.</summary>
	internal void RanShort( string what )
	{
		System.Threading.Interlocked.Increment( ref shortages );
		if ( !LowMemory ) Warn( $"the PC ran out of memory reading '{what}', so less is shown for a while. Closing other programs helps" );
		LowMemory = true;
	}

	/// <summary>How many files still to be read want each texture dictionary, so it can go after the last of them.</summary>
	readonly Dictionary<string, int> wanted = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Says which texture dictionaries are about to be used. <see cref="ReadSetModels"/> lets go of them again.</summary>
	internal void Expect( IEnumerable<SetModel> models )
	{
		lock ( cacheLock ) foreach ( var file in models.SelectMany( x => x.Textures ).DistinctBy( x => x.Source ) ) wanted[file.Source] = wanted.GetValueOrDefault( file.Source ) + 1;
	}

	/// <summary>Lets go of the decoded textures that only this model uses.</summary>
	internal void Forget( ModelAsset asset ) => Forget( asset.Shared.Where( x => x.Stem.StartsWith( asset.Name, StringComparison.OrdinalIgnoreCase ) ).Append( asset.Textures ).OfType<RageFile>() );

	/// <summary>Lets go of decoded textures. Any that are on the graphics card stay there.</summary>
	internal void Forget( IEnumerable<RageFile> files )
	{
		lock ( cacheLock )
			foreach ( var file in files )
			{
				var left = wanted.GetValueOrDefault( file.Source ) - 1;
				if ( left > 0 ) { wanted[file.Source] = left; continue; }
				wanted.Remove( file.Source );
				foreach ( var most in new[] { 0, ForPicture, ForThings } ) dictionaries.Remove( KeyOf( file, most ) );
			}
	}

	/// <summary>Reads set models that share a <see cref="SetModel.File"/>, so it's only opened once.</summary>
	internal IEnumerable<PreparedModel> ReadSetModels( IReadOnlyList<SetModel> models )
	{
		// Not for all of this at once, as whoever asked gets to do other things on this thread in between
		RageTexture.Limit? Limit() => Game == RageGame.GtaV && Gameplay.Room.IsSmall ? new( ForThings ) : null;
		var file = models[0].File;
		Dictionary<uint, RageModel> found = null;
		if ( file.Extension is ".wdd" or ".wvd" or ".ydd" )
		{
			var wanted = models.Select( x => x.Hash ).ToHashSet();
			found = Try( file.Name, () => { using var limit = Limit(); return file.Take( r => DrawableReader.ReadDictionary( r, Game, file.Stem, Warn, wanted ) ); }, [] ).GroupBy( x => x.Hash ).ToDictionary( x => x.Key, x => x.First().Model );
		}
		foreach ( var model in models )
			if ( Try( model.Name, () => Read( model ) ) is { } ready ) yield return ready;
		Forget( models.SelectMany( x => x.Textures ).DistinctBy( x => x.Source ) );

		PreparedModel Read( SetModel model )
		{
			using var limit = Limit();
			var source = found is not null ? found.GetValueOrDefault( model.Hash )
				: file.Extension is ".wft" or ".yft" ? file.Take( r => DrawableReader.ReadFragment( r, Game, model.Name ) ) : file.Take( r => DrawableReader.ReadDrawable( r, Game, model.Name ) );
			var ready = source is null ? null : ModelFactory.Prepare( this, model.Path( this ), [source], source.Skeleton, model.Textures, Outline.None, forScene: true );
			if ( ready is not null && model.Scattered is not null ) ready = ready.Repeated( model.Scattered );
			if ( ready is not null ) ready.Settles = true;
			return ready;
		}
	}

	internal void Warn( string message ) => Log.Warning( $"{Title}: {message}" );
	internal void Say( string message ) => Log.Info( $"{Title}: {message}" );

	/// <summary>Runs one step of loading. A bad file is reported and skipped, it never takes the mount down.</summary>
	internal T Try<T>( string what, Func<T> action, T fallback = default )
	{
		try { return action(); }
		catch ( Exception e ) when ( IsShortage( e ) )
		{
			// Whatever this was for is better missing than taking the game down
			RanShort( what );
			return fallback;
		}
		catch ( Exception e ) when ( e is IOException or ArithmeticException )
		{
			Warn( $"{what}: {e.Message}" );
			return fallback;
		}
	}

	internal void Register( MountContext context )
	{
		foreach ( var asset in Models.Values )
		{
			var folder = asset.Kind switch { AssetKind.Weapon => "weapons", AssetKind.Vehicle => "vehicles", _ => "characters" };
			context.Add( ResourceType.Model, $"models/{folder}/{asset.Name}", new RageModelLoader( asset ) );
			// What they carry but can't fight with is only something to put down somewhere
			if ( asset.Tame || asset.Kind == AssetKind.Weapon && !Weapons.ContainsKey( asset.Name ) ) continue;
			if ( asset.Kind != AssetKind.Weapon ) context.Add( ResourceType.Model, $"models/previews/{asset.Name}", new RagePreviewLoader( asset ) { Flags = ResourceFlags.DeveloperOnly } );
			ResourceLoader prefab = asset.Kind switch
			{
				AssetKind.Weapon => new WeaponPrefabLoader( asset ),
				AssetKind.Vehicle => new VehiclePrefabLoader( asset ),
				_ => new CharacterPrefabLoader( asset )
			};
			prefab.Tags.Add( asset.Kind switch { AssetKind.Weapon => "weapon", AssetKind.Vehicle => "item", _ => "npc" } );
			// So the RAGE page can leave them out of who there is to play as
			if ( asset.Kind == AssetKind.Character && (Game == RageGame.Rdr1 ? AnimalMoves.Is( asset.Name ) : asset.Name.StartsWith( "a_c_", StringComparison.OrdinalIgnoreCase ) || Game == RageGame.Rdr2 && asset.Name.Contains( "_saddle_" )) ) prefab.Tags.Add( "animal" );
			context.Add( ResourceType.PrefabFile, $"entities/{folder}/{asset.Name}", prefab );
			if ( asset.Kind != AssetKind.Weapon ) continue;
			context.Add( ResourceType.PrefabFile, $"entities/weapons/world/{asset.Name}", new WeaponModelPrefabLoader( asset, firstPerson: false ) { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.PrefabFile, $"entities/weapons/view/{asset.Name}", new WeaponModelPrefabLoader( asset, firstPerson: true ) { Flags = ResourceFlags.DeveloperOnly } );
		}
		if ( WorldScene is { } map )
			foreach ( var (file, loader) in MoreScenes.Prepend( map ) ) context.Add( ResourceType.Scene, $"maps/{file}", loader );
		foreach ( var name in Cutscenes )
		{
			var loader = new CutscenePrefabLoader( name );
			// What the RAGE page looks for. They're not things to spawn, so the stock Entities tab doesn't list them.
			loader.Tags.Add( "cutscene" );
			context.Add( ResourceType.PrefabFile, $"entities/cutscenes/{name}", loader );
		}
	}

	internal static string ModelPath( RageGameMount mount, string name ) => mount.Models.TryGetValue( name, out var asset )
		? $"mount://{mount.Ident}/models/{(asset.Kind switch { AssetKind.Weapon => "weapons", AssetKind.Vehicle => "vehicles", _ => "characters" })}/{asset.Name}.vmdl"
		: null;

	// A different honor choice can bind the same scene section number to a different file.
	private protected void ForgetSceneClips( string scene )
	{
		var prefix = scene + "#";
		lock ( cacheLock )
			foreach ( var key in clips.Keys.Where( x => x.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ).ToArray() ) clips.Remove( key );
	}

	internal List<RageClip> Clips( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return [];
		lock ( cacheLock ) if ( clips.TryGetValue( name, out var known ) ) return known;
		var loaded = ReadAll( name );
		lock ( cacheLock ) clips[name] = loaded;
		return loaded;
	}

	/// <summary>Reads all of a file's animations.</summary>
	private protected virtual List<RageClip> ReadAll( string name )
	{
		if ( ReadFrom( name, null, x => Warn( $"{name}: {x}" ) ) is { } found ) return found;
		Warn( $"animation dictionary '{name}' wasn't found" );
		return [];
	}

	/// <summary>Those of a file's animations that are wanted, or null if there's no such file.</summary>
	/// <param name="wanted">Which to read, by name, or null for all of them.</param>
	/// <param name="report">Told of any that can't be read.</param>
	private protected virtual List<RageClip> ReadFrom( string name, Func<string, bool> wanted, Action<string> report = null )
		=> FindClips( name ) is not { } file ? null : Try( $"animations '{name}'", () => file.Take( r => RageClip.ReadDictionary( r, Game, report, wanted ) ), [] );

	/// <summary>How somebody moves: the style their game gives them, and whether they're a woman or one of the leads.</summary>
	private protected abstract (string Style, bool Woman, bool Lead) Manner( string character );

	/// <summary>The animation of someone sitting in a driver's seat.</summary>
	internal abstract (string File, string Name) Sitting { get; }
	/// <summary>The same on a motorbike, if there is one.</summary>
	internal virtual (string File, string Name) Astride => default;

	/// <summary>One of somebody standing about that has their fingers too, for a game where hardly any do.</summary>
	internal virtual (string File, string Name) Hands => default;

	/// <summary>Reads a single animation out of a file, or null.</summary>
	internal RageClip ReadClip( string name, string clip ) => ReadFrom( name, x => x == clip )?.FirstOrDefault();

	/// <summary>
	/// One of the game's animations by its name, looked for in several files, first ones first. Null if none has it. What's
	/// been asked for is kept, as people in cars all sit alike. Reads files, so do it off the main thread.
	/// </summary>
	internal RageClip Action( string name, params string[] files )
	{
		foreach ( var file in files )
		{
			if ( string.IsNullOrEmpty( file ) ) continue;
			RageClip known;
			var key = $"{file}/{name}".ToLowerInvariant();
			lock ( actions )
				if ( !actions.TryGetValue( key, out known ) )
				{
					bool Is( string x ) => x.Equals( name, StringComparison.OrdinalIgnoreCase );
					known = actions[key] = ReadFrom( file, Is )?.FirstOrDefault( x => Is( x.Name ) || x.Aliases.Any( a => Is( a.Name ) ) );
				}
			if ( known is not null ) return known;
		}
		return null;
	}
	readonly Dictionary<string, RageClip> actions = [];

	/// <summary>
	/// Everything somebody can do on foot. Reading and measuring it takes a moment, so do it off the main thread. It's kept
	/// with their rig.
	/// </summary>
	internal MoveSet MovesOf( string character, RageRig rig )
	{
		lock ( rig )
		{
			if ( rig.Moves is not null ) return rig.Moves;
			// Animals have animations of their own, and people's would only tie them in knots
			if ( rig.Feet == 0 || Game == RageGame.Rdr1 && AnimalMoves.Is( character ) ) return rig.Moves = new MoveSet();
			var manner = Manner( character );
			MoveSet set;
			// Most people of a kind move alike, so they share what's been read
			lock ( moveSets )
				if ( !moveSets.TryGetValue( manner, out set ) )
				{
					set = moveSets[manner] = MoveSet.Build( Game, Axes, rig.Skeleton, name => ReadFrom( name, x => MoveSet.Wanted( Game, x ), x => Warn( $"{name}: {x}" ) ), manner.Style, manner.Woman, manner.Lead );
					if ( set.Idle is null || set.Gaits.Length < 3 ) Warn( $"'{character}' can't do everything on foot, as these animations weren't found: {string.Join( ", ", set.Missing.Take( 12 ) )}" );
				}
			if ( Hands is { File: not null } hands ) rig.Unclench( Action( hands.Name, hands.File ) );
			rig.Lift = rig.Standing( set.Idle?.Clip );
			return rig.Moves = set;
		}
	}
	readonly Dictionary<(string Style, bool Woman, bool Lead), MoveSet> moveSets = [];

	/// <summary>The same with something in their hands. Off the main thread too.</summary>
	internal MoveSet MovesOf( string character, RageRig rig, WeaponSpec spec )
	{
		var usual = MovesOf( character, rig );
		var carry = spec.Carry;
		if ( carry == Carry.Nothing ) return usual;
		var (style, woman, _) = Manner( character );
		// GTA V says for each gun, and most of those end up with one of a few
		var held = Game == RageGame.GtaV ? ArmSet.Carried( spec, FilesOf, name => ReadClips( name, MoveSet.Carries, "carrying" ) ) : null;
		lock ( armedSets )
		{
			if ( armedSets.TryGetValue( (style, woman, carry, held), out var known ) ) return known;
			var made = MoveSet.Build( Game, Axes, rig.Skeleton, name => name == held ? ReadClips( name, MoveSet.Carries, "carrying" ) : ReadClips( name, x => MoveSet.Wanted( Game, x, carry ), $"moves {carry}" ), style, woman, true, carry, held );
			return armedSets[(style, woman, carry, held)] = made.Idle is null ? usual : made;
		}
	}
	readonly Dictionary<(string Style, bool Woman, Carry Carry, string Held), MoveSet> armedSets = [];

	/// <summary>The files with the animations of a set, best first. Only GTA V has those.</summary>
	internal virtual List<string> FilesOf( string set ) => [];

	/// <summary>What somebody does with a weapon, or with their bare hands if it's null. Off the main thread.</summary>
	internal ArmSet ArmsOf( RageRig rig, WeaponSpec spec )
	{
		var key = spec is null ? "" : $"{spec.Game}/{spec.Group}/{spec.Loading}/{spec.Kind}/{spec.Interval < 0.6f}/{spec.Endless}";
		lock ( armSets )
		{
			if ( armSets.TryGetValue( key, out var known ) ) return known;
			return armSets[key] = Try( $"animations for '{spec?.Title ?? "bare hands"}'", () => ArmSet.Build( Game, Axes, rig.Skeleton, spec, ( name, wanted ) => ReadClips( name, wanted, "arms" ), FilesOf ) );
		}
	}
	readonly Dictionary<string, ArmSet> armSets = [];

	/// <summary>What somebody of this game does behind cover with a weapon, or with nothing in their hands if it's null. Off the main thread.</summary>
	internal CoverSet CoverOf( WeaponSpec spec )
	{
		var key = string.Join( '|', CoverSet.Names( Game, new( false, true, true ), spec ) is var (files, rest, _, blind) ? [.. files, rest, blind] : Array.Empty<string>() );
		lock ( covers )
		{
			if ( covers.TryGetValue( key, out var known ) ) return known;
			return covers[key] = Try( "animations for taking cover", () => CoverSet.Build( Game, spec, ( name, files ) => files.Select( x => ReadClips( x, CoverSet.Wanted, "cover" )?.FirstOrDefault( c => c.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) ).FirstOrDefault( x => x is not null ) ) );
		}
	}
	readonly Dictionary<string, CoverSet> covers = [];

	/// <summary>What Red Dead marks people with in Dead Eye, a few that are all a little different. The other game has nothing of the sort.</summary>
	internal virtual List<RageTexture> ReadMarks() => [];

	/// <summary>One of the pictures with the game's name or who made it on it. Only Red Dead shows those over its cutscenes.</summary>
	internal virtual RageTexture ReadTitle( string name ) => null;
	/// <summary>Everybody who's in the game's credits, for the end of Red Dead.</summary>
	internal virtual List<Core.Cutscenes.CreditLine> ReadCredits() => [];

	/// <summary>The letters it has on the screen while playing, and the sheet they're on, or null if they can't be read.</summary>
	internal virtual LetterSheet ReadLetters() => null;
	/// <summary>Its own picture of a weapon for the screen, by the name of its model, or null for what bare hands have.</summary>
	internal virtual RageTexture ReadIcon( string weapon ) => null;
	/// <summary>The parts of the wheel weapons are picked with, for Red Dead.</summary>
	internal virtual List<RageTexture> ReadDial() => [];
	/// <summary>The list of what colours it has on the screen. Only GTA V has everybody's own.</summary>
	internal virtual string ReadColours() => null;

	/// <summary>Some of the animations in a file, or null if there's no such file. Guns of a kind share most of theirs, so they're kept.</summary>
	/// <param name="why">What they're for, as others can want different ones from the same file.</param>
	List<RageClip> ReadClips( string name, Func<string, bool> wanted, string why )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		lock ( some )
		{
			if ( some.TryGetValue( (name, why), out var known ) ) return known;
			return some[(name, why)] = ReadFrom( name, wanted, x => Warn( $"{name}: {x}" ) );
		}
	}
	readonly Dictionary<(string Name, string Why), List<RageClip>> some = [];

	/// <summary>Reads what an animal can do, or gives null if it isn't one or can't do anything.</summary>
	internal AnimalMoves AnimalOf( string name, RageRig rig )
	{
		if ( Game != RageGame.Rdr1 || AnimalMoves.Files( name ) is not { Length: > 0 } files ) return null;
		lock ( rig )
		{
			if ( rig.Animal is not null ) return rig.Animal;
			AnimalMoves made;
			lock ( animals )
				if ( !animals.TryGetValue( files[0], out made ) )
					made = animals[files[0]] = AnimalMoves.Build( Axes, [.. files.Select( x => FindClips( x ) is not { } file ? []
						: Try( $"animations '{x}'", () => file.Take( r => RageClip.ReadDictionary( r, Game, y => Warn( $"{x}: {y}" ), AnimalMoves.Wanted ) ), [] ) )], rig.Fits );
			if ( made.Stand is null && made.Gaits.Length == 0 ) return null;
			return rig.Animal = made;
		}
	}
	readonly Dictionary<string, AnimalMoves> animals = [];

	/// <summary>What somebody does when they stand about, or null for what doesn't stand.</summary>
	internal RageClip StandOf( string character, RageRig rig ) => AnimalOf( character, rig )?.Stand?.Clip ?? MovesOf( character, rig ).Idle?.Clip;

	/// <summary>Finds a texture in the model, then in each dictionary it can use. Safe on any thread.</summary>
	/// <param name="mask">For textures that pack several shapes together, which one to take out.</param>
	internal PreparedTexture FindTexture( string name, RageModel model, IReadOnlyList<RageFile> dictionaries, RVec3? mask = null )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var source = model.Textures.GetValueOrDefault( name );
		RageFile from = null;
		// Red Dead's models carry tiny copies of textures that a file beside them has in full
		var compare = Game is RageGame.Rdr1 or RageGame.Rdr2;
		foreach ( var file in dictionaries )
		{
			if ( source is not null && (!compare || RageTexture.Most > 0 && Math.Max( source.Width, source.Height ) >= RageTexture.Most) ) break;
			if ( Dictionary( file )?.GetValueOrDefault( name ) is not { } other ) continue;
			if ( source is null || other.Area > source.Area ) (source, from) = (other, file);
		}
		if ( source is null ) { Missing( name, model.Name ); return null; }
		if ( mask is not { } channels ) return new PreparedTexture( source );
		lock ( cacheLock ) if ( masks.TryGetValue( (source, channels), out var known ) ) return new PreparedTexture( known );
		// Another model may have sent the whole texture to the graphics card already, and nothing keeps a copy
		if ( Look( source, from, name, ( texture, pixels ) => TextureMask.Extract( texture, channels, pixels ) ) is not { } made ) return null;
		lock ( cacheLock ) masks[(source, channels)] = made;
		return new PreparedTexture( made );
	}

	/// <summary>
	/// Does something with a texture's pixels, whether or not it's gone to the graphics card since. They're only there for as long
	/// as that takes, since their memory gets used again.
	/// </summary>
	private protected T Look<T>( RageTexture texture, RageFile from, string name, Func<RageTexture, byte[], T> with )
	{
		// Whoever sends it to the graphics card has to wait until this is done
		lock ( texture ) if ( texture.Data is { } pixels ) return with( texture, pixels );
		if ( from is null || Decode( from ) is not { } again ) return default;
		try { return again.GetValueOrDefault( name ) is { Data: { } pixels } ? with( texture, pixels ) : default; }
		finally { foreach ( var one in again.Values ) one.Drop(); }
	}

	/// <summary>The same for a texture by its name. Safe on any thread.</summary>
	internal T Look<T>( string name, RageModel model, IReadOnlyList<RageFile> dictionaries, Func<RageTexture, byte[], T> with )
	{
		if ( string.IsNullOrEmpty( name ) ) return default;
		if ( model.Textures.GetValueOrDefault( name ) is { Data: not null } own ) return Look( own, null, name, with );
		foreach ( var file in dictionaries )
			if ( Dictionary( file )?.GetValueOrDefault( name ) is { } known ) return Look( known, file, name, with );
		return default;
	}

	/// <summary>Puts together somebody who's nothing but pieces, for Red Dead Redemption 2. Any thread.</summary>
	/// <param name="actor">For a cutscene, which says what they have on.</param>
	internal virtual PreparedModel ReadBody( ModelAsset asset, string path, bool forScene, CutsceneActor actor ) => null;
	/// <summary>Adds the files with the textures some models name, for a game that has those all over the place.</summary>
	internal virtual void FindTextures( IReadOnlyList<RageModel> parts, List<RageFile> dictionaries ) { }

	/// <summary>Some map textures have a separate dictionary named for the texture itself.</summary>
	internal virtual (RageFile Fine, RageFile[] Other) PicturesOf( string name ) => (null, []);

	/// <summary>A grey texture with its colours, or null if it hasn't got any. Safe on any thread.</summary>
	internal virtual PreparedTexture Dyed( RageMaterial material, RageModel model, IReadOnlyList<RageFile> dictionaries ) =>
		Look( material.Diffuse, model, dictionaries, ( grey, greys ) =>
		{
			lock ( cacheLock ) if ( dyed.TryGetValue( grey, out var known ) ) return new PreparedTexture( known );
			if ( Look( material.Palette, model, dictionaries, ( palette, colours ) => Palettes7.Dye( grey, greys, palette, colours ) ) is not { } made ) return null;
			lock ( cacheLock ) return new PreparedTexture( dyed.TryAdd( grey, made ) ? made : dyed[grey] );
		} );
	readonly Dictionary<RageTexture, RageTexture> dyed = [];

	readonly HashSet<string> missing = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Says which textures couldn't be found, once each and not endlessly.</summary>
	internal void Missing( string name, string model )
	{
		lock ( cacheLock ) if ( missing.Count >= 40 || !missing.Add( name ) ) return;
		Warn( $"texture '{name}' for '{model}' wasn't found" );
	}

	/// <summary>Says something that would otherwise be said over and over.</summary>
	internal void SayOnce( string message )
	{
		lock ( cacheLock ) if ( !said.Add( message ) ) return;
		Say( message );
	}
	readonly HashSet<string> said = [];

	/// <summary>The names in a texture dictionary.</summary>
	internal IEnumerable<string> TextureNames( RageFile file ) => Dictionary( file )?.Keys ?? Enumerable.Empty<string>();

	/// <summary>Small versions of its textures are kept apart, or whoever needs the big ones at the same time would get those.</summary>
	static string KeyOf( RageFile file, int most ) => most == 0 ? file.Source : $"{file.Source}|{most}";
	/// <summary>Pixels across for a small picture of something, and for things on a PC without much memory.</summary>
	internal const int ForPicture = 128, ForThings = 1024;

	Dictionary<string, RageTexture> Dictionary( RageFile file )
	{
		if ( file is null ) return null;
		// Models being read side by side often share a dictionary. The first decodes it and the others wait for that.
		Lazy<Dictionary<string, RageTexture>> entry;
		lock ( cacheLock )
			if ( !dictionaries.TryGetValue( KeyOf( file, RageTexture.Most ), out entry ) )
				dictionaries[KeyOf( file, RageTexture.Most )] = entry = new( () => Decode( file ) );
		return entry.Value;
	}

	/// <summary>Reads all of a texture dictionary, without keeping it.</summary>
	internal Dictionary<string, RageTexture> Decode( RageFile file ) => Try( file.Name, () => { using var resource = file.OpenResource(); return ListTextures( file, resource, copy: true ); } );

	/// <summary>The textures in a file that's open.</summary>
	/// <param name="copy">Whether to take their pixels too, rather than only say where they are.</param>
	internal Dictionary<string, RageTexture> ListTextures( RageFile file, RageResource resource, bool copy ) => file.Extension == ".wvd"
		? DrawableReader.ReadSharedTextures( resource, x => Warn( $"{file.Name}: {x}" ), copy )
		: TextureReader.ReadDictionary( resource, Game, x => Warn( $"{file.Name}: {x}" ), copy );

	/// <summary>
	/// Puts a texture on the graphics card, once however many models use it. Safe on any thread, and better on any but the main
	/// one: that has to wait until each has arrived, and from anywhere else they go along with the next frame.
	/// </summary>
	internal Texture Upload( PreparedTexture texture )
	{
		if ( texture is null ) return null;
		var t = texture.Source;
		if ( t.Uploaded is Texture known ) return known;
		lock ( t )
		{
			if ( t.Uploaded is Texture other ) return other;
			if ( t.Data is null ) return null;
			var made = Texture.Create( t.Width, t.Height, t.Format switch
			{
				RageTextureFormat.Dxt1 => ImageFormat.DXT1,
				RageTextureFormat.Dxt3 => ImageFormat.DXT3,
				RageTextureFormat.Dxt5 => ImageFormat.DXT5,
				RageTextureFormat.Bgra8 => ImageFormat.BGRA8888,
				RageTextureFormat.Rgba8 => ImageFormat.RGBA8888,
				RageTextureFormat.A8 => ImageFormat.A8,
				RageTextureFormat.Bc4 => ImageFormat.ATI1N,
				RageTextureFormat.Bc5 => ImageFormat.ATI2N,
				RageTextureFormat.Bc7 => ImageFormat.BC7,
				_ => ImageFormat.I8
			// Without this s&box makes something to draw onto, which it refuses to do with compressed formats
			} ).WithStaticUsage().WithMips( t.Mips ).WithData( t.SmallestFirst( out var extra ), t.Pixels.Length ).Finish();
			// Asking for its number is what has s&box send it off. Otherwise that waits until something's drawn with it, and then
			// the whole frame waits for that.
			if ( made is not null && !ThreadSafe.IsMainThread ) _ = made.Index;
			// s&box has taken a copy
			RagePool.Return( extra );
			t.Drop();
			t.Uploaded = made;
			return made;
		}
	}

	/// <summary>The pictures smoke, dust and blood are made of, which every scene uses the same few of.</summary>
	readonly Dictionary<(string Name, int Cell), PreparedTexture> pictures = [];

	/// <summary>One of those, or null if the game hasn't got it. Safe on any thread.</summary>
	/// <param name="across">How many share its sheet, from side to side.</param>
	internal PreparedTexture EffectPicture( string name, int across, int cell )
	{
		lock ( cacheLock ) if ( pictures.TryGetValue( (name, cell), out var known ) ) return known;
		var texture = FindEffectPicture( name ) is { } file ? Try( file.Name, () => EffectPictures.Read( file.Read(), name, across, cell ) ) : EffectPictures.Made( name, cell );
		var made = texture is null ? null : new PreparedTexture( texture );
		lock ( cacheLock ) return pictures.TryAdd( (name, cell), made ) ? made : pictures[(name, cell)];
	}

	/// <summary>Only RDR1's effects are shown.</summary>
	private protected virtual RageFile FindEffectPicture( string name ) => null;

	/// <summary>
	/// Drops decoded source data once part of a cutscene is on screen or it ends. Textures still used by live materials
	/// stay valid, whatever needs them next just decodes its own again.
	/// </summary>
	internal void ReleaseDecoded()
	{
		lock ( cacheLock ) { dictionaries.Clear(); clips.Clear(); masks.Clear(); dyed.Clear(); wanted.Clear(); }
	}

	protected override void Shutdown()
	{
		ReleaseDecoded();
		lock ( cacheLock ) pictures.Clear();
		lock ( moveSets ) moveSets.Clear();
		lock ( animals ) animals.Clear();
		lock ( actions ) actions.Clear();
		lock ( armedSets ) armedSets.Clear();
		lock ( armSets ) armSets.Clear();
		lock ( some ) some.Clear();
		Sounds.Clear();
		Voices.Clear();
		Files.Clear();
		Models.Clear();
		Weapons.Clear();
		lock ( Vehicles ) Vehicles.Clear();
		Shelf.Clear();
		Paint.Clear();
		Cutscenes.Clear();
	}
}

/// <summary>The installed game through s&amp;box's read-only filesystem, optionally from a folder inside it.</summary>
internal sealed class MountStorage( BaseFileSystem files, string root ) : IRageStorage
{
	string Full( string path ) => root.Length == 0 ? path : $"{root}/{path}";
	public bool FileExists( string path ) => files.FileExists( Full( path ) );
	public bool DirectoryExists( string path ) => files.DirectoryExists( Full( path ) );
	public IEnumerable<string> Find( string folder, string pattern ) => DirectoryExists( folder )
		? files.FindFile( Full( folder ), pattern, recursive: true ).Select( x => $"{folder}/{x.Replace( '\\', '/' ).TrimStart( '/' )}" ).ToArray()
		: [];
	public Stream Open( string path ) => files.OpenRead( Full( path ), FileMode.Open );
}
