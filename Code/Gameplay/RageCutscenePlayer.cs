using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Mounting;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace RageMounts.Gameplay;

/// <summary>Starts a cutscene for whoever spawned it, then removes itself.</summary>
[Title( "RAGE Cutscene" ), Category( "RAGE" ), Icon( "movie" )]
public sealed class RageCutsceneTrigger : Component
{
	[Property] public string Cutscene { get; set; }

	protected override void OnStart()
	{
		// Menus run prefabs in a scene of their own to draw their icons, and nobody is there to watch
		if ( IsProxy || !Scene.GetAllComponents<PlayerController>().Any() ) return;
		RageSystem.Cutscene = Cutscene;
		GameObject.Destroy();
	}
}

/// <summary>
/// Plays one cutscene. With the map of the same game open it plays right where it happens, at the place and heading its file
/// gives, and the map is its set: that's how the games do it. Anywhere else it gets a private stage high above everything, with
/// only the interior or map piece around it. While one section plays the next is read on worker threads and built a little each
/// frame, and each is released when the scene leaves it. Exists only on this machine.
/// </summary>
public sealed class RageCutscenePlayer : Component, ICameraModifier
{
	/// <summary>Clear of any map, and of the player.</summary>
	static readonly Vector3 Stage = new( 0, 0, 30000 );
	/// <summary>Seconds to wait for the map before the first shot, and before one somewhere else or in the same place. After that it goes on without.</summary>
	const float LongestWait = 45, LongestHold = 5, ShortHold = 0.4f;
	/// <summary>Metres that make it somewhere else, and that the map of either game doesn't reach.</summary>
	const float Elsewhere = 60, OffTheMap = 12_000;
	/// <summary>Seconds ahead that the map is made ready for the camera, and for the next section or the player before those are up.</summary>
	const float LookAhead = 7, SectionAhead = 15, HomeAhead = 10;
	/// <summary>How many places that can be, and how many metres they are from each other.</summary>
	const int MostPlaces = 6;
	const float PlacesApart = 3.5f;

	/// <summary>Threads reading models at once, and how many models can wait to be built before they pause.</summary>
	const int Readers = 2, MostWaiting = 6;
	/// <summary>Milliseconds a frame to spend on the next section. Less once the scene is playing, so it stays smooth.</summary>
	double Budget => started ? 2 : 6;

	internal static readonly string[] Games = ["gtaiv", "rdr1", "gtav", "rdr2"];

	/// <summary>Whether the next one is only to get ready, as there's something else to see until then.</summary>
	internal static bool Held { get; set; }
	/// <summary>Whether it's as good as playing, and only waits for that.</summary>
	internal static bool Waits { get; private set; }
	/// <summary>Whether somebody had seen enough of the last one.</summary>
	internal static bool Skipped { get; private set; }
	/// <summary>How far through the one that's playing is, from 0 to 1.</summary>
	internal static float Through { get; private set; }

	/// <summary>Whether one is on, or about to be. Nobody should be walking about meanwhile.</summary>
	internal static bool Playing( Scene scene ) => scene.GetAllComponents<RageCutscenePlayer>().Any();

	/// <summary>Where on the game's map the one that's on happens, in its own metres, or null if none is.</summary>
	internal static RVec3? Setting { get; private set; }

	/// <summary>Whether there's a picture on, which has all of its own sound and nobody else's.</summary>
	internal static bool Showing => Setting is not null;
	/// <summary>What the scene that's on is called.</summary>
	internal static string Named { get; private set; }
	/// <summary>The hour it says it is there, and the hash of the weather, or nothing if it doesn't.</summary>
	internal static (float? Hour, uint Weather) Sky { get; private set; }

	/// <summary>What's still being loaded for one that hasn't started, or null.</summary>
	internal static string Progress { get; private set; }

	/// <summary>Which game the scene is from. Null looks for it in each.</summary>
	public string Mount { get; set; }
	public string SceneName { get; set; }

	sealed class Performer
	{
		public CutsceneActor Info;
		public GameObject Object;
		/// <summary>Where the pose on screen is relative to.</summary>
		public Transform Root;
		public SkinnedModelRenderer Renderer;
		public RageRig Rig;
		public Slack Cloth;
		public List<TimedClip> Clips;
		public RageClip Face;
		/// <summary>Models to change into, when someone changes clothes or gets hurt.</summary>
		public List<(float Start, Model Model)> Looks = [];
		/// <summary>Paths of those, and whoever it was in the section before, who only carries on.</summary>
		public string Wears;
		public Performer Before;
	}

	sealed class Loaded
	{
		public CutsceneSection Info;
		public GameObject Root;
		/// <summary>What the set is in. Sections in the same place have one between them.</summary>
		public GameObject Set;
		/// <summary>Everything of the set by its model and place, and those that the section before didn't have.</summary>
		public Dictionary<(string Path, Transform Place), GameObject> Pieces = [];
		public List<GameObject> Fresh = [];
		/// <summary>Its number in <see cref="around"/>, if that has its set instead.</summary>
		public int Around;
		public List<Performer> Performers = [];
		public List<TimedClip> Camera;
		public List<(float Delay, SoundFile Sound)> Recordings = [];
		public List<(RageClip Clip, SpotLight Spot, PointLight Point)> Lights = [];
		/// <summary>Those that go on and off with every cut, which are GTA V's.</summary>
		public List<(ListedLight Light, GameObject At)> Timed = [];
		public GameObject Fill;
		public SceneEffects Effects;
		/// <summary>Paths of the models this uses.</summary>
		public HashSet<string> Models = [];
		/// <summary>For one on the map: which of its nodes aren't there meanwhile, and where nobody else can be.</summary>
		public IReadOnlyCollection<int> Hidden = [];
		public List<BBox> Spot = [];
		/// <summary>Where on the map it's seen from when, in the game's metres, and how much its lens magnifies.</summary>
		public List<(float Time, RVec3 Place)> Path = [];
		public List<float> Zooms = [];
	}

	/// <summary>Built models by path. Sections in the same place share most of theirs.</summary>
	readonly Dictionary<string, Model> models = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>How many sections there have been, and which of them last used each model.</summary>
	readonly Dictionary<string, int> used = new( StringComparer.OrdinalIgnoreCase );
	int shown;
	/// <summary>The set of one of GTA V's, which comes while the scene plays.</summary>
	SceneSet around;
	/// <summary>Whether it has run out of memory, so there had better not be anything that isn't needed.</summary>
	bool strained;
	/// <summary>Sections to keep a model for that nothing needs. The camera often comes back to what it has just turned away from.</summary>
	const int Spare = 2;
	/// <summary>Where the next section waits: far enough not to be seen, but in the world, so it's on the graphics card by the time it's shown.</summary>
	static readonly Vector3 Aside = Vector3.Right * 40000;

	/// <summary>Where on whom effects have drawn blood, on top of what the scene lists. In inches, as they were modelled.</summary>
	readonly List<(float Start, int Actor, Vector3 Place)> drawn = [];

	RageGameMount source;
	CutsceneDescription scene;
	Loaded current;
	Task<Loaded> next;
	CutsceneSection nextInfo;
	SoundHandle sound;
	/// <summary>What each gun sounds like, by what the scene calls it.</summary>
	readonly Dictionary<string, SoundFile[]> guns = [];
	/// <summary>Seconds into the scene that guns have been fired up to.</summary>
	float fired = -1;
	/// <summary>Seconds into the scene, and the time the current recording started.</summary>
	float time, soundStart;
	/// <summary>Where the recording had got to when last looked at, and when that last changed.</summary>
	float heard, heardAt;
	/// <summary>Shown while there's nothing else to look at.</summary>
	string status = "";
	/// <summary>Seconds into the section that are on screen. The camera and everyone in front of it have to agree.</summary>
	float moment;
	bool started;
	PlayerController frozen;
	(bool Input, bool Look) controls;

	/// <summary>The map it's on, or null if it has a stage of its own.</summary>
	RageWorld map;
	Clearing clearing;
	/// <summary>Where the map has to be ready for next, which section that's for already, and how close up it's seen.</summary>
	List<RVec3> soon = [];
	Loaded planned;
	float closeness = 1, nextPlan;
	/// <summary>Since when it has been waiting for the next section, and when it was over. Negative if that's not so.</summary>
	float held = -1, over = -1;

	/// <summary>The music that isn't in its recordings, what's written over it, and since when the credits have been rolling.</summary>
	CutsceneScore score;
	Titles titles;
	float rolling = -1;
	/// <summary>Whether the music is this one's own to start and stop.</summary>
	bool Conducts => score is not null && !Score.Kept;

	// Above everything else that wants the camera
	int ICameraModifier.CameraOrder => 10000;

	protected override void OnEnabled()
	{
		WorldPosition = Stage;
		(Waits, Skipped, Through) = (false, false, 0);
		_ = Begin();
	}

	protected override void OnDisabled()
	{
		sound?.Stop( 0.2f );
		sound = null;
		Strike( current );
		current = null;
		around?.Dispose();
		around = null;
		(Setting, Progress, Waits, WorldAir.Ending) = (null, null, false, false);
		if ( Conducts ) Score.Stop( 1 );
		if ( frozen.IsValid() ) (frozen.UseInputControls, frozen.UseLookControls) = controls;
		frozen = null;
		// However it ends, the map and everyone on it are as they were
		clearing?.Restore();
		if ( map.IsValid() ) map.Release( this );
		map = null;
		models.Clear();
		source?.ReleaseDecoded();
	}

	async Task Begin()
	{
		try { await Start(); }
		catch ( Exception e ) when ( e is not OperationCanceledException ) { Fail( $"'{SceneName}' couldn't be loaded: {e.Message}" ); }
	}

	async Task Start()
	{
		status = "Reading the game's archives";
		foreach ( var ident in Mount is null ? Games : [Mount] )
		{
			// Mounts it if it isn't already, and waits for its files to be indexed
			if ( await Sandbox.Mounting.Directory.Mount( ident ) is not RageGameMount { IsMounted: true } game ) continue;
			source = game;
			if ( game.Cutscenes.Contains( SceneName, StringComparer.OrdinalIgnoreCase ) ) break;
		}
		if ( !this.IsValid() ) return;
		if ( source is null ) { Fail( $"{(Mount is null ? "neither game" : $"'{Mount}'")} could be mounted" ); return; }
		if ( !source.Cutscenes.Contains( SceneName, StringComparer.OrdinalIgnoreCase ) ) { Fail( $"there's no cutscene called '{SceneName}'. Enter rage.cutscenes to list them" ); return; }
		Mount = source.Ident;
		source.LowMemory = false;
		status = "Finding the scene's surroundings";
		scene = await GameTask.RunInThreadAsync( () => source.ReadCutscene( SceneName ) );
		if ( !this.IsValid() ) return;
		if ( scene is null || scene.Duration <= 0 ) { Fail( $"'{SceneName}' couldn't be read" ); return; }
		await ReadScore();
		if ( !this.IsValid() ) return;
		if ( RageSystem.CutsceneOnMap && RageWorld.Current is { } open && open.IsValid() && open.Ready && open.Host == source && scene.Sections.All( x => IsPlace( x.Offset ) && source.Covers( x.Offset, SceneName ) ) ) map = open;

		var first = await Load( scene.Sections[0] );
		if ( !this.IsValid() ) { Strike( first ); return; }
		if ( first is null ) { Fail( $"'{SceneName}' has nothing to show" ); return; }

		frozen = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( frozen.IsValid() )
		{
			controls = (frozen.UseInputControls, frozen.UseLookControls);
			(frozen.UseInputControls, frozen.UseLookControls) = (false, false);
			frozen.WishVelocity = 0;
		}
		// s&box sends models to the graphics card a few at a time once they're in the scene, so without waiting the first shot
		// would start empty and fill in
		status = "Getting everyone in place";
		nextPlan = 0;
		planned = first;
		RealTimeSince since = 0;
		// What's only just out of sight can come later, if there's a lot of it
		while ( since < 1.5f || map is not null && since < LongestWait && (!map.IsThere || map.Coming > 0 && since < LongestWait / 3) )
		{
			if ( map is not null && map.Coming is > 0 and var coming ) status = $"Loading the place itself, {coming} models to go";
			await Task.DelaySeconds( 0.05f );
			if ( !this.IsValid() ) return;
		}
		if ( map is not null ) source.Say( $"'{SceneName}' plays where it happens, at {Where( first.Info.Offset )}. The map was ready for it in {(float)since:0.0} s{(map.IsThere ? "" : ", but not all of it")}" );
		// Without this whatever the sun doesn't reach is pitch black. It takes the place of all other light from the sky though,
		// everywhere in the scene, so not where one of the games' own skies sees to that.
		if ( !Scene.GetAllComponents<WorldAir>().Any() )
			{
				var stage = new GameObject( GameObject, true, "Sky" );
				stage.AddComponent<AmbientLight>().Color = new Color( 0.30f, 0.34f, 0.40f );
				if ( source.Game == RageGame.Rdr2 && !Scene.GetAllComponents<Bloom>().Any() )
				{
					stage.AddComponent<PostProcessVolume>().SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
					var glow = stage.AddComponent<Bloom>();
					(glow.Threshold, glow.Strength, glow.SoftKnee, glow.Scatter) = (0.68f, 1.05f, 0.6f, 0.72f);
				}
			}
		for ( Waits = true; Held; await Task.FrameEnd() ) if ( !this.IsValid() ) return;
		if ( !this.IsValid() ) return;
		Waits = false;
		Show( first );
		moment = Moment();
		Pose();
		(started, Progress) = (true, null);
		if ( Conducts ) Score.Begin();
	}

	/// <summary>Has what the game's scripts add to this one ready. None of it is worth failing for.</summary>
	async Task ReadScore()
	{
		status = "Finding its music";
		var game = source;
		score = await GameTask.RunInThreadAsync( () => CutsceneScore.For( game.Game, SceneName, x => game.ReadCutscene( x )?.Duration ?? 0 ) );
		if ( score is null ) return;
		try
		{
			titles = await Titles.Read( game, score, scene.Duration );
			if ( Conducts && !await Score.Fetch( game, score.Song, score.From ) ) game.SayOnce( $"there's no '{score.Song}' to play in '{SceneName}'" );
		}
		catch ( Exception e ) when ( e is not OperationCanceledException ) { game.Warn( $"what goes with '{SceneName}' couldn't be read: {e.Message}" ); }
	}

	/// <summary>Whether a scene says where on the map it is. Without that it would be in the middle of the sea.</summary>
	static bool IsPlace( RVec3 at ) => at.IsFinite && at.LengthSquared is > 1 and < OffTheMap * OffTheMap;

	static string Where( RVec3 at ) => string.Create( System.Globalization.CultureInfo.InvariantCulture, $"{at.X:0.0}, {at.Y:0.0}, {at.Z:0.0}" );

	void Fail( string reason )
	{
		Log.Warning( $"RAGE cutscene: {reason}" );
		if ( this.IsValid() ) GameObject.Destroy();
	}

	/// <summary>Loads everything one section needs, and nothing past its set.</summary>
	async Task<Loaded> Load( CutsceneSection section )
	{
		var times = new LoadTimes();
		var result = new Loaded { Info = section };
		Task<T> Read<T>( string part, Func<T> action ) => GameTask.RunInThreadAsync( () => times.Measure( part, action ) );

		// None of these need each other, so they're all read at once
		var reading = Read( "animations", () => source.Clips( section.ClipDictionary ) );
		var listening = section.Recordings.Select( x => Read( "sound", () => source.ReadCutsceneAudio( x.Name ) ) ).ToArray();
		// The map has all of it already, but for what an episode has different
		var changes = map is null ? null : await Read( "finding what's different", () => source.FindChanges( map.Map, scene, section ) );
		if ( changes is not null ) result.Hidden = changes.Hidden;
		var set = changes?.Lacks ?? await Read( "finding the set", () => source.FindSet( scene, section ) );
		if ( !this.IsValid() ) return null;
		var many = set.Sum( x => x.Places.Count );
		if ( source.Game == RageGame.GtaV && map is null )
		{
			around ??= new SceneSet( source, GameObject, OriginOf( section ) );
			(result.Around, set) = (around.Add( set ), []);
		}
		var clips = await reading;
		for ( var i = 0; i < listening.Length; i++ )
		{
			var recording = await listening[i];
			if ( !this.IsValid() ) return null;
			var (delay, name, skip, unsure) = section.Recordings[i];
			if ( recording is not null && await RageSoundLoader.Create( recording, $"{Mount}/cutscene/{name}.vsnd", skip, unsure ? ( voices, rate ) => times.Measure( "lining up the sound", () => LineUp( section, name, voices, rate ) ) : null ) is { } made ) result.Recordings.Add( (delay, made) );
		}
		if ( !this.IsValid() ) return null;
		result.Camera = CutsceneTimeline.Resolve( clips, section.CameraClip, section.CameraCues, section );
		if ( result.Camera.Count == 0 && clips.FirstOrDefault( x => x.HasTrack( TrackId.CameraPosition ) ) is { } anyCamera ) result.Camera.Add( new( 0, anyCamera ) );
		if ( result.Camera.Count == 0 ) source.Warn( $"'{SceneName}' has no camera in '{section.ClipDictionary}'" );

		var timelines = section.Actors.ToDictionary( x => x, x => CutsceneTimeline.Resolve( clips, x.Clip, x.Cues, section ) );
		var actors = section.Actors.Where( x => !section.OnlyAnimated || timelines[x].Count > 0 ).ToArray();
		if ( actors.Length == 0 && section.Actors.Count > 0 ) source.Warn( $"'{SceneName}' has no animation for any of its {section.Actors.Count} actors in '{section.ClipDictionary}'" );

		result.Models.UnionWith( actors.SelectMany( x => x.Looks( section ).Select( look => ActorPath( x, look.Outfit ) ) ).Concat( set.Select( x => x.Path( source ) ) ) );
		var fresh = await BuildModels( Missing(), times );
		// Memory frees up as things reach the graphics card, so have another go at whatever didn't fit
		for ( var tries = 0; source.LowMemory && tries < 3; tries++ )
		{
			strained = true;
			source.ReleaseDecoded();
			source.LowMemory = false;
			await Task.DelaySeconds( 1.5f );
			if ( !this.IsValid() ) return null;
			fresh += await BuildModels( Missing(), times );
		}
		if ( source.LowMemory ) source.ReleaseDecoded();
		source.LowMemory = false;
		if ( !this.IsValid() ) return null;

		// Everything that hasn't been built yet, actors first
		List<Func<IEnumerable<PreparedModel>>> Missing()
		{
			var jobs = new List<Func<IEnumerable<PreparedModel>>>();
			var asked = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			bool Wanted( string path ) => models.GetValueOrDefault( path ) is null && asked.Add( path );
			foreach ( var actor in actors )
				foreach ( var (_, outfit) in actor.Looks( section ) )
					if ( Wanted( ActorPath( actor, outfit ) ) ) jobs.Add( () => [ReadActor( actor, outfit )] );
			// Pieces that share textures are read one after another, so those can be let go of sooner
			foreach ( var file in set.Where( x => Wanted( x.Path( source ) ) ).GroupBy( x => x.File ).OrderBy( x => x.First().Textures.FirstOrDefault()?.Source ) )
			{
				SetModel[] pieces = [.. file];
				source.Expect( pieces );
				jobs.Add( () => source.LowMemory ? [] : source.ReadSetModels( pieces ) );
			}
			return jobs;
		}

		// GTA V cuts its scenes up every ten seconds, with all of the same people and nearly all of the same set. Taking those away
		// to put the same back would hold everything up, so whatever is there already stays and only gets passed on.
		var before = current;
		var same = before is not null && before.Set.IsValid() && (OriginOf( before.Info ) - OriginOf( section )).LengthSquared < 0.0001f;
		result.Root = new GameObject( GameObject, true, "Section" ) { LocalPosition = Aside };
		result.Set = same ? before.Set : new GameObject( GameObject, true, "Set" ) { LocalPosition = Aside };
		var frame = Stopwatch.StartNew();
		// Whether to go on, after waiting for the next frame if this one has had enough
		async Task<bool> Breathe( string part )
		{
			if ( frame.Elapsed.TotalMilliseconds < Budget ) return true;
			times.Add( part, frame.Elapsed );
			await Task.FrameEnd();
			frame.Restart();
			return this.IsValid();
		}
		foreach ( var piece in set )
		{
			var path = piece.Path( source );
			if ( models.GetValueOrDefault( path ) is not { } model ) continue;
			foreach ( var place in piece.Places )
			{
				if ( result.Pieces.ContainsKey( (path, place) ) ) continue;
				if ( same && before.Pieces.TryGetValue( (path, place), out var there ) && there.IsValid() ) { result.Pieces[(path, place)] = there; continue; }
				if ( !await Breathe( "placing the set" ) ) return null;
				var made = new GameObject( same ? result.Root : result.Set, true, "Set" ) { LocalTransform = place };
				var renderer = made.AddComponent<ModelRenderer>( false );
				renderer.Model = model;
				// Thousands of blades of grass each casting a shadow costs more than it adds
				if ( piece.Scattered is not null ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				renderer.Enabled = true;
				result.Pieces[(path, place)] = made;
				if ( same ) result.Fresh.Add( made );
			}
		}
		AddLights( result, clips );
		foreach ( var gun in scene.Shots.Where( x => x.Start >= section.Start && x.Start < section.Start + section.Duration ).Select( x => x.Gun ).Distinct().ToArray() )
		{
			if ( guns.ContainsKey( gun ) ) continue;
			guns[gun] = await RageSoundLoader.Shots( source, gun );
			if ( !this.IsValid() ) return null;
		}
		result.Effects = new SceneEffects( source, scene, section, result.Root );
		await Read( "effects", () => { result.Effects.Read( clips ); return true; } );
		if ( !this.IsValid() ) return null;

		foreach ( var info in actors )
		{
			var looks = info.Looks( section ).Select( x => (x.Start, Model: models.GetValueOrDefault( ActorPath( info, x.Outfit ) )) ).Where( x => x.Model is not null ).ToList();
			if ( looks.Count == 0 ) { source.Warn( $"'{SceneName}' is missing actor '{info.Model}'" ); continue; }
			var model = looks[0].Model;
			if ( timelines[info].Count == 0 ) source.Warn( $"'{SceneName}' has no clip '{info.Clip}' for '{info.Model}'" );
			var wears = string.Join( '|', info.Looks( section ).Select( x => ActorPath( info, x.Outfit ) ) );
			var old = before?.Performers.Find( x => x.Info.Index == info.Index && x.Wears == wears && x.Object.IsValid() );
			if ( old is not null && result.Performers.Any( x => x.Before == old ) ) old = null;
			GameObject made = null;
			SkinnedModelRenderer renderer = null;
			if ( old is null )
			{
				if ( !await Breathe( "placing the people" ) ) return null;
				made = new GameObject( result.Root, true, info.Model );
				renderer = made.AddComponent<SkinnedModelRenderer>( false );
				renderer.UseAnimGraph = false;
				renderer.Model = model;
				renderer.Enabled = true;
			}
			result.Performers.Add( new Performer { Info = info, Object = made, Renderer = renderer, Wears = wears, Before = old, Rig = RageRig.For( model )?.Instance(), Clips = timelines[info], Face = info.FaceClip is null ? null : RageClip.Find( clips, info.FaceClip ), Looks = looks } );
		}
		if ( map is not null ) await Read( "where it's seen from", () => { Survey( result ); return true; } );
		if ( !this.IsValid() ) return null;
		if ( result.Around > 0 )
		{
			// A scene that's playing only stops for what would leave a hole in the picture, and not for long
			RealTimeSince waited = 0, late = 0;
			while ( !around.IsReady( result.Around, started ? 0.06f : 0.02f ) )
			{
				if ( started && time < section.Start - 0.05f ) late = 0;
				if ( started ? late > 0.7f || late > 0 && around.IsReady( result.Around, 0.3f ) : waited > 40 ) break;
				if ( !started && around.Progress( result.Around ) is var (done, all) ) status = $"Loading what's around it, {done} of {all}";
				await Task.FrameEnd();
				if ( !this.IsValid() ) return null;
			}
			times.Add( "waiting for the set", TimeSpan.FromSeconds( waited ) );
		}
		source.Say( $"'{SceneName}' part {scene.Sections.IndexOf( section ) + 1} of {scene.Sections.Count}: {actors.Length} actors, {many} {(map is null ? "set pieces" : $"pieces the map lacks and {result.Hidden.Count} hidden")}, {fresh} new models. Loaded in {times}" );
		return result;
	}

	/// <summary>Seconds into a recording that a part of the scene starts, for one that doesn't say.</summary>
	/// <param name="section">The first of that part.</param>
	float LineUp( CutsceneSection section, string name, short[] voices, int rate )
	{
		// It plays until another one starts
		var last = scene.Sections.FindIndex( x => x.Start > section.Start && x.Recordings.Count > 0 );
		CutsceneSection[] shown = [.. scene.Sections.Where( ( x, i ) => x.Start >= section.Start && (last < 0 || i < last) )];
		var seconds = shown.Sum( x => x.Duration );
		var movement = new float[(int)(seconds * 30)];
		foreach ( var x in shown ) SpeechFinder.AddMovement( x, source.Clips( x.ClipDictionary ), movement, (int)MathF.Round( (x.Start - section.Start) * 30 ) );
		var found = SpeechFinder.Find( SpeechFinder.Loudness( voices, rate ), movement );
		// The spare sound is mostly before it on the scenes that say
		var skip = found ?? Math.Max( 0, voices.Length / (float)rate - seconds ) * 0.8f;
		source.Say( $"'{name}' starts {skip:0.0}s in{(found is null ? ", which is a guess as nobody's talking" : "")}" );
		source.NoteSoundSettings( name );
		return skip;
	}

	/// <summary>
	/// Reads models on worker threads and builds them here, a few milliseconds a frame so the game keeps running.
	/// Returns how many were built.
	/// </summary>
	async Task<int> BuildModels( List<Func<IEnumerable<PreparedModel>>> jobs, LoadTimes times )
	{
		var ready = new ConcurrentQueue<PreparedModel>();
		var next = -1;
		var built = 0;
		var readers = GameTask.WhenAll( Enumerable.Range( 0, Math.Min( Readers, jobs.Count ) ).Select( _ => GameTask.RunInThreadAsync( async () =>
		{
			for ( int i; this.IsValid() && (i = Interlocked.Increment( ref next )) < jobs.Count; )
			{
				times.Measure( "reading models", () =>
				{
					foreach ( var model in jobs[i]() ) if ( model is not null ) 
					{
						// From here, as the main thread would have to wait for each of its textures
						source.Try( model.Path, () => model.Send() );
						ready.Enqueue( model );
					}
					return true;
				} );
				// Each holds its textures until it's built, so don't get far ahead
				while ( ready.Count > MostWaiting && this.IsValid() ) await GameTask.Delay( 5 );
			}
		} ) ).ToArray() );

		while ( true )
		{
			// Asked before emptying the queue, so nothing added in between is left behind
			var finished = readers.IsCompleted;
			var frame = Stopwatch.StartNew();
			while ( frame.Elapsed.TotalMilliseconds < Budget && ready.TryDequeue( out var model ) )
			{
				models[model.Path] = source.Try( model.Path, model.Build );
				built++;
			}
			if ( frame.Elapsed.TotalMilliseconds > 0.05 ) times.Add( "building a few each frame", frame.Elapsed );
			if ( !started ) status = $"Loading models, {Math.Min( next + 1, jobs.Count )} of {jobs.Count}";
			if ( finished && ready.IsEmpty ) break;
			await Task.FrameEnd();
			if ( !this.IsValid() ) return built;
		}
		await readers;
		return built;
	}

	/// <summary>The same person in the same clothes is one model, however many sections they're in. So is a car in one colour.</summary>
	string ActorPath( CutsceneActor info, Dictionary<int, PedPiece> outfit ) => $"{Mount}/cutscene/{scene.Episode}{info.Model}{(info.Bandana ? "_masked" : "")}{(info.Bareheaded ? "_nohat" : "")}"
		+ string.Concat( outfit.OrderBy( x => x.Key ).Select( x => $"_{x.Key}-{x.Value.Drawable}-{x.Value.Texture}" ) ) + string.Concat( info.Props.Select( x => $"_prop{x.Where}-{x.Which}" ) )
		+ (info.Paint is null ? "" : $"_paint{string.Join( '-', info.Paint )}") + (info.Wears == 0 ? "" : $"_wears{info.Wears:x}") + (info.Face == 0 ? "" : $"_face{info.Face:x}") + ".vmdl";

	PreparedModel ReadActor( CutsceneActor info, Dictionary<int, PedPiece> outfit )
	{
		if ( source.FindActor( scene, info.Model ) is not { } asset ) return null;
		var made = source.Try( info.Model, () => RageModelLoader.Prepare( source, asset, ActorPath( info, outfit ), outfit, info ) );
		if ( asset.Textures is not null ) source.Forget( [asset.Textures] );
		return made;
	}

	/// <summary>
	/// The scene's own lights, animated in GTA IV, part of the map in RDR1 and listed for every shot in GTA V. A faint one by the camera keeps faces
	/// readable, since the game's bounced light isn't mounted.
	/// </summary>
	void AddLights( Loaded section, List<RageClip> clips )
	{
		const int withShadows = 4;
		var made = 0;
		void Add( StageLight light, RageClip clip )
		{
			var at = new GameObject( section.Root, true, "Light" );
			Light component;
			if ( light.Cone > 0 ) component = at.AddComponent<SpotLight>(); else component = at.AddComponent<PointLight>();
			component.Shadows = made++ < withShadows;
			Place( light, at, component as SpotLight, component as PointLight, clip is null ? Rotation.Identity : Rotation.FromYaw( section.Info.Heading ) );
			if ( clip is not null ) section.Lights.Add( (clip, component as SpotLight, component as PointLight) );
		}

		foreach ( var name in section.Info.Lights )
			if ( RageClip.Find( clips, name ) is { } clip && StageLight.Read( clip, 0 ) is { } light ) Add( light, clip );
		foreach ( var light in source.FindLights( scene, section.Info ) ) Add( light, null );

		// GTA V lights every shot anew, with half a dozen of them each
		var end = section.Info.Start + section.Info.Duration;
		var strong = new List<ListedLight>();
		foreach ( var light in section.Info.SceneLights.Where( x => x.Light is { Strength: > 0, Range: > 0 } && x.IsOnBetween( section.Info.Start, end ) ).OrderByDescending( x => x.Light.Strength * x.Light.Range ) )
		{
			var at = new GameObject( section.Root, false, "Light" );
			Light component = light.Light.Cone > 0 ? at.AddComponent<SpotLight>() : at.AddComponent<PointLight>();
			// Only the strongest two that are ever on at once
			component.Shadows = light.Light.Range > 2.4f && strong.Count( x => x.On.Any( light.IsOn ) || light.On.Any( x.IsOn ) ) < 2;
			if ( component.Shadows ) strong.Add( light );
			Place( light.Light, at, component as SpotLight, component as PointLight, Rotation.FromYaw( section.Info.Heading ) );
			section.Timed.Add( (light, at) );
		}

		var fill = new GameObject( section.Root, true, "Fill" );
		var soft = fill.AddComponent<PointLight>();
		soft.Shadows = false;
		soft.LightColor = new Color( 1f, 0.96f, 0.9f ) * 0.5f;
		soft.Radius = 500;
		section.Fill = fill;
	}

	/// <param name="turn">GTA IV's lights are laid out with the actors, RDR1's with the map.</param>
	void Place( StageLight light, GameObject at, SpotLight spot, PointLight point, Rotation turn )
	{
		at.LocalPosition = turn * ModelFactory.ToVector( source.Axes.Position( light.Position ) );
		if ( light.Direction.LengthSquared > 0.01f ) at.LocalRotation = turn * Rotation.LookAt( ModelFactory.ToVector( source.Axes.Direction( light.Direction ) ) );
		var color = new Color( light.Colour.X, light.Colour.Y, light.Colour.Z ) * (source.Game == RageGame.GtaV ? Math.Min( light.Strength, 8 ) : light.Strength) * source.Game switch { RageGame.GtaIv => 0.35f, RageGame.Rdr2 => 0.7f, _ => 1 };
		var radius = Math.Clamp( light.Range * RageAxes.InchesPerMetre, 1, 4000 );
		if ( spot.IsValid() ) { spot.LightColor = color; spot.Radius = radius; spot.ConeOuter = Math.Clamp( light.Cone / 2, 1, 88 ); spot.ConeInner = spot.ConeOuter * 0.6f; }
		if ( point.IsValid() ) { point.LightColor = color; point.Radius = radius; }
	}

	/// <summary>Takes a section away, and its set with it.</summary>
	/// <param name="next">Another that goes on with whatever they both have.</param>
	static void Strike( Loaded section, Loaded next = null )
	{
		if ( section is null ) return;
		if ( next is not null )
			foreach ( var one in next.Performers )
			{
				if ( one.Before is not { } old ) continue;
				(one.Object, one.Renderer, one.Before) = (old.Object, old.Renderer, null);
				one.Object.SetParent( next.Root, false );
				// They may have changed clothes since
				if ( one.Looks.Count > 0 && one.Renderer.Model != one.Looks[0].Model ) one.Rig = RageRig.For( one.Renderer.Model )?.Instance();
			}
		section.Root?.Destroy();
		if ( next is null || next.Set != section.Set ) { section.Set?.Destroy(); return; }
		foreach ( var made in next.Fresh ) if ( made.IsValid() ) made.SetParent( next.Set, false );
		next.Fresh.Clear();
		foreach ( var (place, piece) in section.Pieces ) if ( !next.Pieces.ContainsKey( place ) ) piece.Destroy();
	}

	void Show( Loaded section )
	{
		Strike( current, section );
		var moved = current is null || (current.Info.Offset - section.Info.Offset).LengthSquared > 25;
		current = section;
		(Setting, Named, Sky) = (section.Info.Offset, SceneName, scene.SkyAt( Math.Max( time, section.Info.Start ) ));
		clearing ??= new( Scene );
		clearing.Update( GameObject, section.Spot, Origin, [], early: moved );
		if ( map is not null ) map.Hide( this, section.Hidden );
		Snow.Stage( Scene, section.Info.Offset );
		// The map sees to this itself, but there might not be one
		if ( !Scene.GetAllComponents<WorldAir>().Any() ) Snow.Lie( Scene, source );
		section.Root.WorldPosition = Origin;
		if ( section.Around > 0 ) around?.Show( section.Around );
		if ( section.Set.WorldPosition != Origin ) section.Set.WorldPosition = Origin;
		// Nothing is loading at this point, so whatever hasn't been needed for a while can go
		shown++;
		foreach ( var path in section.Models ) used[path] = shown;
		foreach ( var path in models.Keys.Where( x => used.GetValueOrDefault( x ) < shown - (moved || Room.IsSmall && strained ? 0 : Spare) ).ToArray() ) { models.Remove( path ); used.Remove( path ); }
		source.ReleaseDecoded();
	}

	/// <summary>Starts each recording when it's due, and keeps the picture with it.</summary>
	void Listen()
	{
		var local = time - current.Info.Start;
		while ( current.Recordings.Count > 0 && current.Recordings[0].Delay <= local )
		{
			var (delay, file) = current.Recordings[0];
			current.Recordings.RemoveAt( 0 );
			sound?.Stop();
			sound = Sound.PlayFile( file );
			if ( sound is null ) continue;
			soundStart = current.Info.Start + delay;
			(heard, heardAt) = (0, RealTime.Now);
			// Heard as it was recorded. Placed in the world it would be muffled, as the stage is far above everything.
			sound.ListenLocal = true;
			sound.SpacialBlend = 0;
			sound.DistanceAttenuation = sound.OcclusionEnabled = sound.ReverbEnabled = sound.AirAbsorption = false;
		}
		if ( sound is not { IsPlaying: true, Paused: false } || sound.Time <= 0 ) return;
		if ( sound.Time != heard ) (heard, heardAt) = (sound.Time, RealTime.Now);
		// A recording that isn't getting anywhere mustn't hold the picture back with it
		if ( RealTime.Now - heardAt > 0.5f ) return;
		var drift = sound.Time - (time - soundStart);
		// Small differences are eased out, a hitch is caught up at once
		time += MathF.Abs( drift ) > 0.25f ? drift : drift * Math.Min( 1, Time.Delta * 4 );
	}

	// ---- On the map

	RVec3 Metres( Vector3 place ) => source.Axes.FromPosition( new( place.x, place.y, place.z ) );

	/// <summary>Finds out where a section is seen from all the way through, and who's where in it. Safe on any thread.</summary>
	void Survey( Loaded section )
	{
		const float every = 0.25f;
		// The angle people usually see the map at, from top to bottom
		var usual = MathF.Tan( 25f.DegreeToRadian() );
		for ( var time = 0f; time <= section.Info.Duration; time += every )
		{
			if ( ReadCamera( section, time ) is not { } shot ) continue;
			section.Path.Add( (time, Metres( shot.Transform.Position )) );
			section.Zooms.Add( usual / MathF.Tan( shot.Fov.DegreeToRadian() / 2 ) );
		}

		var placement = PlacementOf( section.Info );
		Vector3 There( RVec3 metres ) => ModelFactory.ToVector( source.Axes.Position( section.Info.Offset + metres ) );
		foreach ( var (min, max) in section.Info.Closed ) section.Spot.Add( BBox.FromPoints( [There( min ), There( max )] ) );
		foreach ( var performer in section.Performers )
		{
			// What somebody holds is where they are
			if ( performer.Info.AttachedTo >= 0 ) continue;
			var places = new List<Vector3>();
			for ( var time = 0f; time <= section.Info.Duration; time += every * 2 )
				if ( CutsceneTimeline.At( performer.Clips, time ) is { } playing )
					places.Add( placement.PointToWorld( performer.Rig?.Middle( playing.Clip, time - playing.Start ) ?? ModelFactory.ToVector( source.Axes.Position( playing.Clip.Position( TrackId.BonePosition, 0, time - playing.Start ) ?? default ) ) ) );
			if ( places.Count > 0 ) section.Spot.Add( BBox.FromPoints( places ) );
		}
	}

	/// <summary>Has the map ready around wherever the scene is seen from, now and in a moment.</summary>
	/// <param name="waiting">Whether the scene can't go on without.</param>
	void Follow( bool waiting )
	{
		if ( map is null || !map.IsValid() || !Scene.Camera.IsValid() ) return;
		// A mission can have it seen from somewhere else than where the player is
		var home = Metres( RageMission.Current?.Eye ?? Scene.Camera.WorldPosition );
		var shot = started && over < 0 ? ReadCamera( current, moment ) : null;
		var eye = shot is { } seen ? Metres( seen.Transform.Position ) : home;
		var towards = source.Axes.FromDirection( ToRage( shot?.Transform.Rotation.Forward ?? RageMission.Current?.Gaze ?? Scene.Camera.WorldRotation.Forward ) );
		if ( RealTime.Now > nextPlan ) Plan( home );
		map.Attend( this, [eye, .. soon], towards, closeness, waiting );
	}

	static RVec3 ToRage( Vector3 v ) => new( v.x, v.y, v.z );

	/// <summary>Works out where the map has to be ready for next.</summary>
	void Plan( RVec3 home )
	{
		var upcoming = next is { IsCompletedSuccessfully: true, Result: { } early } && early != current ? early : null;
		var left = started ? current.Info.Duration - moment : 0;
		// Changing it now would only keep the next section waiting
		if ( over < 0 && started && left < 1.2f && upcoming is not null && planned == upcoming && held < 0 ) return;
		nextPlan = RealTime.Now + 0.4f;
		soon = [];
		closeness = 1;
		void Add( Loaded section, float from, float span, int most )
		{
			soon.AddRange( CameraPath.Ahead( section.Path, from, span, most, PlacesApart ) );
			for ( var i = 0; i < section.Path.Count; i++ )
				if ( section.Path[i].Time >= from && section.Path[i].Time <= from + span ) closeness = Math.Max( closeness, section.Zooms[i] );
		}
		if ( over >= 0 ) return;
		if ( !started )
		{
			if ( planned is { Path.Count: > 0 } ) Add( planned, 0, LookAhead, MostPlaces );
			// Nothing's known yet but where it is
			else if ( scene is not null ) soon.Add( scene.Sections[0].Offset + (source.Axes == RageAxes.ZUp ? new RVec3( 0, 0, 1.6f ) : new RVec3( 0, 1.6f, 0 )) );
		}
		else
		{
			Add( current, moment, LookAhead, MostPlaces );
			if ( upcoming is not null && (left < SectionAhead || (upcoming.Info.Offset - current.Info.Offset).LengthSquared < Elsewhere * Elsewhere) ) { Add( upcoming, 0, 3, 3 ); planned = upcoming; }
			if ( scene.Duration - time < HomeAhead ) soon.Add( home );
		}
		// In a few steps, or the slightest zoom would have all of it worked out again
		closeness = Math.Min( 1.3f, MathF.Ceiling( closeness * 10 ) / 10 );
	}

	/// <summary>Whether the map is ready for a section, or has had long enough to be.</summary>
	bool IsMapReady( Loaded section )
	{
		if ( map is null || section is null || !map.IsValid() ) return true;
		if ( planned == section && map.IsThere ) return true;
		if ( held < 0 ) (held, nextPlan) = (RealTime.Now, 0);
		Follow( true );
		return RealTime.Now - held > ((section.Info.Offset - current.Info.Offset).LengthSquared < Elsewhere * Elsewhere ? ShortHold : LongestHold);
	}

	/// <summary>It's over, or somebody has seen enough of it. On the map, that first has to be there again where the player is.</summary>
	void End()
	{
		if ( map is null || !map.IsValid() ) { GameObject.Destroy(); return; }
		sound?.Stop( source?.Game == RageGame.Rdr2 ? 0.9f : 0.2f );
		sound = null;
		if ( Conducts ) Score.Stop( 1 );
		WorldAir.Ending = false;
		Strike( current );
		(over, nextPlan, Setting) = (RealTime.Now, 0, null);
		clearing.Restore();
		map.Hide( this, [] );
	}

	/// <summary>Keeps the screen dark until the player's own surroundings are back, and then gives it back to them.</summary>
	void Leave()
	{
		const float longest = 8, takes = 0.35f;
		Follow( true );
		var waited = RealTime.Now - over;
		if ( lit < 0 && (waited > longest || waited > 0.1f && map.IsThere) ) lit = RealTime.Now;
		var dark = lit < 0 ? 1 : 1 - (RealTime.Now - lit) / takes;
		if ( dark <= 0 ) { GameObject.Destroy(); return; }
		if ( Scene.Camera.IsValid() ) Scene.Camera.Hud.DrawRect( new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( dark ) );
	}
	float lit = -1;

	protected override void OnUpdate()
	{
		around?.Tick( Budget );
		if ( map is not null && (!map.IsValid() || !map.Ready) ) { GameObject.Destroy(); return; }
		if ( over >= 0 ) { Leave(); return; }
		if ( !started )
		{
			// A mission that begins with it says so itself, or has something of its own to show meanwhile
			var mission = RageMission.Current;
			Follow( mission is not { Shows: true } );
			Progress = status;
			if ( Scene.Camera.IsValid() && mission is not { IsDark: true } and not { Shows: true } )
				Scene.Camera.Hud.DrawText( $"Loading '{SceneName}'\n{status}", 26, Color.White, new Rect( 0, Screen.Height * 0.72f, Screen.Width, 120 ), TextFlag.Center );
			return;
		}
		if ( Input.Pressed( "jump" ) ) { Skipped = true; End(); return; }
		if ( rolling >= 0 ) { Roll(); return; }
		// The game stops two pictures before the end, so that there's something to see behind its name
		if ( titles is { HasCredits: true } && time >= scene.Duration - 2 / 30f ) { (rolling, WorldAir.Ending) = (RealTime.Now, true); Roll(); return; }
		if ( time >= scene.Duration ) { End(); return; }
		Through = Math.Clamp( time / scene.Duration, 0, 1 );
		Sky = scene.SkyAt( time );

		var wanted = scene.At( time );
		if ( wanted != current.Info )
		{
			if ( nextInfo != wanted ) { next = Load( wanted ); nextInfo = wanted; }
			// Hold on the last frame until the next set is ready, then carry on
			if ( !next.IsCompleted || next is { IsCompletedSuccessfully: true, Result: { } coming } && !IsMapReady( coming ) ) { if ( sound is not null ) sound.Paused = true; return; }
			if ( sound is not null ) sound.Paused = false;
			(held, nextPlan) = (-1, 0);
			if ( next.IsCompletedSuccessfully && next.Result is { } ready ) Show( ready );
			else { Log.Warning( $"RAGE cutscene: part of '{SceneName}' couldn't be loaded, ending it" ); GameObject.Destroy(); return; }
		}
		else if ( nextInfo is null || nextInfo.Start <= current.Info.Start )
		{
			// Get a head start on the next section
			var upcoming = scene.Sections.FirstOrDefault( x => x.Start > current.Info.Start );
			if ( upcoming is not null ) { next = Load( upcoming ); nextInfo = upcoming; }
		}

		time += Time.Delta;
		Listen();
		moment = Moment();
		Pose();
		Follow( false );
		if ( !Scene.Camera.IsValid() ) return;
		var hud = Scene.Camera.Hud;
		if ( scene.Darkness( current.Info.Start + moment ) is var dark && dark > 0 ) hud.DrawRect( new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( dark ) );
		titles?.Draw( Scene.Camera, time );
		if ( RageSystem.Subtitles && scene.Subtitle( time ) is { Length: > 0 } said )
		{
			var place = new Rect( Screen.Width * 0.15f, Screen.Height * 0.8f, Screen.Width * 0.7f, Screen.Height * 0.14f );
			var size = Screen.Height * 0.026f;
			var edge = MathF.Max( 1, size * 0.07f );
			hud.DrawText( said, size, Color.Black, new Rect( place.Left + edge, place.Top + edge, place.Width, place.Height ), TextFlag.CenterBottom | TextFlag.WordWrap );
			hud.DrawText( said, size, Color.White, place, TextFlag.CenterBottom | TextFlag.WordWrap );
		}
	}

	/// <summary>The credits, after which it's over.</summary>
	void Roll()
	{
		var since = RealTime.Now - rolling;
		if ( since > Titles.Dark ) WorldAir.Ending = false;
		if ( Conducts && score.Then is { } then && Score.Left <= 0 ) { score = score with { Then = null }; _ = PlayOn( then ); }
		if ( !Scene.Camera.IsValid() || !titles.Roll( Scene.Camera, since ) ) End();
	}

	async Task PlayOn( string song )
	{
		if ( await Score.Fetch( source, song, 0 ) && this.IsValid() && rolling >= 0 && over < 0 ) Score.Begin();
	}

	/// <summary>Seconds into the section to show, which waits for a change of shot instead of blending across it.</summary>
	float Moment()
	{
		var local = Math.Clamp( time - current.Info.Start, 0, current.Info.Duration );
		return CutsceneTimeline.At( current.Camera, local ) is { } playing ? playing.Start + CameraShot.HoldBeforeCut( playing.Clip, local - playing.Start ) : local;
	}

	/// <summary>Where a section's origin goes: where its file says on the map, and otherwise the middle of the stage.</summary>
	Vector3 OriginOf( CutsceneSection section ) => map is null ? Stage : ModelFactory.ToVector( source.Axes.Position( section.Offset ) );
	Vector3 Origin => OriginOf( current.Info );

	/// <summary>Everything in a scene is relative to that, and turned by its heading.</summary>
	Transform PlacementOf( CutsceneSection section ) => new( OriginOf( section ), Rotation.FromYaw( section.Heading ) );
	Transform Placement => PlacementOf( current.Info );

	void Pose()
	{
		var placement = Placement;
		foreach ( var performer in current.Performers )
		{
			var playing = CutsceneTimeline.At( performer.Clips, moment );
			// Someone whose first animation hasn't started isn't in the scene yet
			var present = playing is not null || performer.Clips.Count == 0;
			if ( performer.Object.Enabled != present ) performer.Object.Enabled = present;
			if ( !present ) continue;
			var into = moment - (playing?.Start ?? 0);
			var root = placement;
			if ( performer.Info.AttachedTo >= 0 && current.Performers.FirstOrDefault( x => x.Info.Index == performer.Info.AttachedTo ) is { Rig: not null } parent && parent != performer )
			{
				var bone = parent.Rig.IndexOf( performer.Info.AttachedBone );
				if ( bone >= 0 ) root = placement.ToWorld( parent.Rig.Bone( bone ) );
			}

			if ( performer.Looks.LastOrDefault( x => x.Start <= moment ).Model is { } look && look != performer.Renderer.Model )
			{
				performer.Renderer.Model = look;
				performer.Rig = RageRig.For( look )?.Instance();
			}
			if ( performer.Rig is null )
			{
				// A prop in one piece
				performer.Object.WorldTransform = root.ToWorld( ModelFactory.ToTransform( source.Axes, playing?.Clip.Position( TrackId.BonePosition, 0, into ) ?? default, playing?.Clip.Rotation( TrackId.BoneRotation, 0, into ) ?? RQuat.Identity ) );
				continue;
			}
			performer.Rig.Evaluate( playing?.Clip, into, performer.Face );
			// Keeps the object with its bones, or it would be culled by where it was made
			performer.Object.WorldTransform = root.ToWorld( performer.Rig.Bone( 0 ) );
			performer.Root = root;
			if ( source.Game == RageGame.Rdr2 && performer.Rig.Feet == 2 )
				(performer.Cloth ??= new Slack()).Drape( performer.Rig, root, Time.Delta );
			performer.Rig.Apply( performer.Renderer, root );
		}

		current.Effects?.Update( moment, placement, at => Draw( at, placement ) );
		Shoot( placement );
		foreach ( var performer in current.Performers ) Bleed( performer, current.Info.Start + moment );

		foreach ( var (clip, spot, point) in current.Lights )
			if ( StageLight.Read( clip, moment ) is { } light ) Place( light, (spot.IsValid() ? spot.GameObject : point.GameObject), spot, point, Rotation.FromYaw( current.Info.Heading ) );
		foreach ( var (light, at) in current.Timed ) if ( light.IsOn( current.Info.Start + moment ) is var lit && at.Enabled != lit ) at.Enabled = lit;
		if ( ReadCamera( current, moment ) is not { } view ) return;
		if ( current.Fill.IsValid() ) current.Fill.WorldPosition = view.Transform.Position + Vector3.Up * 12;
		cast.Clear();
		if ( map is not null ) foreach ( var performer in current.Performers ) if ( performer.Object.Enabled && performer.Rig is { Spine.Length: > 0 } rig ) cast.Add( performer.Root.PointToWorld( rig.Bone( rig.Spine[0] ).Position ) );
		clearing.Update( GameObject, current.Spot, view.Transform.Position, cast );
	}
	/// <summary>Where everybody is who's in the picture.</summary>
	readonly List<Vector3> cast = [];

	/// <summary>Fires the guns that are due. The recordings leave their sound out, as the game makes it here too.</summary>
	void Shoot( Transform placement )
	{
		foreach ( var shot in scene.Shots )
		{
			// One that was due while the scene was held up is let go
			if ( shot.Start <= fired || shot.Start > time || time - shot.Start > 0.5f ) continue;
			if ( guns.GetValueOrDefault( shot.Gun ) is { Length: > 0 } sounds && Sound.PlayFile( Game.Random.FromArray( sounds ) ) is { } bang )
			{
				bang.ListenLocal = true;
				bang.SpacialBlend = 0;
				bang.DistanceAttenuation = bang.OcclusionEnabled = bang.ReverbEnabled = bang.AirAbsorption = false;
			}
			if ( current.Performers.FirstOrDefault( x => x.Info.Index == shot.Actor ) is { Rig: not null } gun && gun.Object.Enabled ) current.Effects?.Shoot( shot, gun.Root.ToWorld( gun.Rig.Muzzle() ) );
		}
		fired = Math.Max( fired, time );
	}

	/// <summary>How many wounds the shader has room for on one person.</summary>
	const int MostWounds = 8;
	static readonly string[] WoundNames = [.. Enumerable.Range( 1, MostWounds ).Select( x => $"RageWound{x}" )];

	/// <summary>Leaves blood on whoever is closest to where an effect just drew some.</summary>
	void Draw( Vector3 at, Transform placement )
	{
		const float reach = 16;
		Performer closest = null;
		var (nearest, best) = (0, reach);
		foreach ( var performer in current.Performers )
			if ( performer is { Rig: { HasSpine: true } rig } && performer.Object.Enabled && rig.Closest( performer.Root.PointToLocal( at ), out var bone ) is var away && away < best ) (closest, nearest, best) = (performer, bone, away);
		if ( closest is null ) return;
		drawn.Add( (current.Info.Start + moment, closest.Info.Index, closest.Rig.Unposed( nearest, closest.Root.PointToLocal( at ) )) );
	}

	/// <summary>Tells someone's shader where they're bleeding and how far it has soaked in.</summary>
	void Bleed( Performer performer, float now )
	{
		if ( performer.Rig is null || !performer.Object.Enabled ) return;
		var index = 0;
		Vector3 Inches( RVec3 place ) => ModelFactory.ToVector( source.Axes.Position( place ) );
		void Add( Vector3 at, float since, float least, float most )
		{
			if ( since < 0 || index >= MostWounds ) return;
			performer.Renderer.Attributes.Set( WoundNames[index++], new Vector4( at.x, at.y, at.z, least + (most - least) * MathF.Sqrt( Math.Clamp( since / 12, 0, 1 ) ) ) );
		}
		foreach ( var wound in scene.Wounds ) if ( wound.Actor == performer.Info.Index ) Add( Inches( wound.Position ), now - wound.Start, 1.2f, 4.8f );
		foreach ( var wound in drawn ) if ( wound.Actor == performer.Info.Index ) Add( wound.Place, now - wound.Start, 1, 3.4f );
		if ( EffectLooks.IsDead( performer.Info.Model ) ) foreach ( var shot in EffectLooks.Shot ) Add( Inches( shot ), 12, 0, 3.1f );
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !started || over >= 0 || current is null || Scene.Camera != camera ) return;
		if ( ReadCamera( current, moment ) is not { } shot ) return;
		view.Position = shot.Transform.Position;
		view.Rotation = shot.Transform.Rotation;
		// The games give the angle from top to bottom. A camera here can be set to either.
		view.FieldOfView = camera.FovAxis == CameraComponent.Axis.Vertical ? shot.Fov : 2 * MathF.Atan( MathF.Tan( shot.Fov.DegreeToRadian() / 2 ) * Screen.Aspect ).RadianToDegree();
		view.ZNear = 1;
	}

	(Transform Transform, float Fov)? ReadCamera( Loaded section, float moment )
	{
		if ( CutsceneTimeline.At( section.Camera, moment ) is not { } playing || CameraShot.Read( playing.Clip, source.Game, moment - playing.Start ) is not { } shot ) return null;
		var forward = ModelFactory.ToVector( source.Axes.Direction( shot.Forward ) );
		var up = ModelFactory.ToVector( source.Axes.Direction( shot.Up ) );
		var placed = PlacementOf( section.Info ).ToWorld( new Transform( ModelFactory.ToVector( source.Axes.Position( shot.Position ) ), Rotation.LookAt( forward, up ) ) );
		return (placed, Math.Clamp( shot.FieldOfView, 5, 120 ));
	}
}
