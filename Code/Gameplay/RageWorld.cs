using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Keeps the part of a game's map that's around the camera in the scene, and lets go of the rest. Everything is read from
/// the installed game as it's needed: worked out and converted on other threads, then handed to s&amp;box a little each frame.
/// <see cref="WorldLook"/> says what to show, <see cref="WorldStore"/> holds what's loaded and <see cref="WorldGround"/>
/// takes care of what's solid.
/// </summary>
[Title( "RAGE World" ), Category( "RAGE" ), Icon( "public" )]
public sealed class RageWorld : Rung7
{
	/// <summary>Files to read at once, and more while there's a loading screen up or somebody goes fast.</summary>
	const int Readers = 4, LoadingReaders = 6, HurryingReaders = 6;
	/// <summary>Models read and not yet built at most, so memory doesn't fill up with them, and how badly one is needed to be read anyway.</summary>
	const int MostWaiting = 80;
	const float CantWait = 6;
	/// <summary>Milliseconds of each frame to spend on new models, on showing and hiding them, and on collision.</summary>
	const double BuildTime = 2.5, ShowTime = 1.5, SolidTime = 1.5;
	/// <summary>The least of them, whatever else there was to do, and how long all of it may take, also when something's late.</summary>
	const double LeastBuildTime = 1, LeastShowTime = 0.6, FrameTime = 4, LateFrameTime = 6.5;
	/// <summary>Seconds between working out what to show, and to keep something that isn't needed any more, also with lots of room.</summary>
	const float LookEvery = 0.1f, KeepFor = 12, KeepWithRoom = 60;
	/// <summary>Seconds something stays in the scene after it's gone behind something bigger.</summary>
	const float BehindFor = 20;
	/// <summary>Metres further to load all round while there's plenty of room.</summary>
	const float RoomyMetres = 25;
	/// <summary>Seconds to load nothing once the PC has run out of memory, and to show less for after that.</summary>
	const float RestFor = 5, CarefulFor = 90;
	/// <summary>Metres somebody has to be put away for the place they were in to go before the next one comes, and seconds that has to itself.</summary>
	const float Elsewhither = 400, Clearing = 1.2f;
	/// <summary>The longest to hold up the loading screen, in seconds.</summary>
	const float LongestWait = 60;
	/// <summary>Things smaller than this many metres don't throw a shadow anyone would notice.</summary>
	const float SmallestShadow = 0.6f;
	/// <summary>Seconds something takes to appear, and longer for what's far off.</summary>
	const float FadeTime = 0.4f, FarFadeTime = 1.2f;
	/// <summary>How big something has to be for how far away it is, for anyone to see it appear.</summary>
	const float Noticeable = 0.008f;
	/// <summary>Seconds ahead to have things loaded for, and the most metres that can come to.</summary>
	const float LookAhead = 4, MostAhead = 180;

	/// <summary>Which game's map this is, by the name of its mount.</summary>
	[Property] public string Mount { get; set; } = "";
	/// <summary>Which of the game's maps, if it has several.</summary>
	[Property] public int Which { get; set; }

	/// <summary>The one that's open, if any.</summary>
	public static RageWorld Current { get; private set; }

	RageGameMount game;
	WorldMap map;
	WorldLook look;
	WorldStore store;
	WorldGround ground;
	WorldPlants plants;
	WorldLamps lamps;
	WorldDoors doors;
	SceneObject water;
	Material surface;

	/// <summary>One of the map's models, or one of its plants, that's loaded.</summary>
	internal sealed class Loaded
	{
		public WorldModel Model;
		/// <summary>How many things in the scene are made of it.</summary>
		public int Users;
		public float LastNeeded;
		/// <summary>For a plant, metres off which it's gone.</summary>
		public float Reach, Thinning;
	}

	/// <summary>How far along each model is. The map's own come first, then a place for each plant that turns up.</summary>
	WorldState[] states = [];
	Loaded[] loaded = [];
	WorldFile[] files = [];
	bool[] reading = [];
	float[] reach = [];
	readonly List<int> resident = [];
	readonly List<string> plantNames = [];
	readonly Dictionary<string, int> plantNumbers = new( StringComparer.OrdinalIgnoreCase );
	const int MostPlants = 1024;

	/// <summary>What's in the scene, by its place on the map.</summary>
	readonly Dictionary<int, (SceneObject Solid, SceneObject Clear)> shown = [];
	/// <summary>The last look each placement was part of, and when it was last not behind something bigger.</summary>
	int[] seen = [];
	float[] inView = [];
	/// <summary>When it was last behind something bigger. What comes out from there was there all along.</summary>
	float[] behind = [];
	int looks;
	readonly Queue<int> toShow = new();
	readonly List<int> toHide = [];
	/// <summary>
	/// What's new. s&amp;box has the graphics card go through everything that stays put by itself, which costs next to nothing however
	/// much it is, but it makes that list again from the start for each thing that comes or goes. So what's new is drawn by itself at
	/// first, and joins the others together with everything else that's new.
	/// </summary>
	readonly Queue<int> fresh = new();
	/// <summary>Seconds between the times that happens, and the milliseconds it may take.</summary>
	const float TurnEvery = 0.5f;
	const double TurnTime = 5;
	/// <summary>Whether it's this frame, for whatever else can wait for it.</summary>
	bool turn;
	float nextTurn;
	/// <summary>What's appearing, and when that's done.</summary>
	readonly Queue<(int Node, SceneObject Solid, SceneObject Clear, float Done)> arriving = new();
	/// <summary>What's been replaced: when it can go, and whether it's disappearing already.</summary>
	readonly Dictionary<int, (float Due, bool Fading)> leaving = [];
	readonly List<int> left = [];
	float arrived;

	Task looking;
	readonly Dictionary<int, float> wanted = [];
	WorldState[] known = [];
	RVec3 lookedFrom;
	RVec3 lookedAt;
	float lookedDetail, lookedSight;
	int lookedHour = -1;
	/// <summary>Some things are only there at some hours, such as lit windows.</summary>
	static int HourNow => WorldAir.Current is { Hour: >= 0 } air ? (int)air.Hour % 24 : 12;
	/// <summary>Where the camera is, which way it looks, and how many metres it goes in a second.</summary>
	RVec3 eye, gaze, drift;
	float pace;
	bool changed = true;
	float nextLook, nextTidy, nextStatus;

	int busy;
	readonly List<WorldModel> waiting = [];
	/// <summary>Fresh from other threads.</summary>
	readonly System.Collections.Concurrent.ConcurrentQueue<WorldModel> finished = new();
	WorldModel building;
	IEnumerator<long> steps;
	/// <summary>How far to show things, turned down if there's more than fits on the graphics card.</summary>
	float fit = 1;
	int shortages;
	float restUntil, carefulUntil, movedUntil;
	bool opening, closed, loading;

	RageAxes Axes => game.Axes;
	internal RageGameMount Host => game;
	internal bool Ready => map is not null && !closed;
	internal WorldMap Map => map;
	internal int CountShown => shown.Count;
	internal WorldDoors Doors => doors;

	/// <summary>How far to show things, compared to the game, which was made for consoles of twenty years ago.</summary>
	float Detail
	{
		get
		{
			var usual = Math.Clamp( RageSystem.Detail, 0.5f, 2 ) * Generous * fit * swift;
			// Whatever the settings say, a cutscene has its surroundings in full. Only running out of memory comes before that, and
			// close-ups only get more than that while the PC keeps up.
			return film is null ? usual : Math.Max( usual, Generous * fit * Math.Max( 1, film.Detail * swift ) );
		}
	}
	float Generous => game.Generous;

	/// <summary>Turned down while the PC can't keep up, as long as that helps.</summary>
	float swift = 1;
	/// <summary>Seconds a frame takes on average, and what that was before anything was turned down.</summary>
	float usual = 1 / 60f, before = 1;
	float nextSwift = -1;

	/// <summary>Shows a little less far if frames take too long, and as far as ever again once there's time for it.</summary>
	void KeepUp()
	{
		const float slow = 1 / 40f, fast = 1 / 57f, step = 0.08f, least = 0.68f;
		// One long frame says nothing about the others
		usual += (Math.Clamp( RealTime.Delta, 0.002f, 0.06f ) - usual) * Math.Min( 1, RealTime.Delta * 0.8f );
		if ( nextSwift < 0 ) nextSwift = RealTime.Now + 12;
		if ( RealTime.Now < nextSwift ) return;
		nextSwift = RealTime.Now + 5;
		if ( usual > slow && swift > least )
		{
			if ( swift == 1 ) before = usual;
			// It's something else that takes so long, so there's no point
			else if ( swift < 0.8f && usual > before * 0.95f ) { (swift, changed, nextSwift) = (1, true, RealTime.Now + 180); return; }
			(swift, changed) = (Math.Max( least, swift - step ), true);
		}
		else if ( usual < fast && swift < 1 ) (swift, changed) = (Math.Min( 1, swift + step / 2 ), true);
	}
	/// <summary>Metres past which the haze hides everything.</summary>
	float Sight => WorldAir.Sight( game );
	/// <summary>How full what a map may use is.</summary>
	float Filled => Room.Filled( store.TextureBytes, store.ModelBytes, pages.Wasted );

	protected override void OnEnabled() => Current = this;

	protected override async Task OnLoad( LoadingContext context )
	{
		if ( Scene.IsEditor || string.IsNullOrEmpty( Mount ) || opening ) return;
		opening = true;
		context.Title = "Reading the map";
		if ( await Sandbox.Mounting.Directory.Mount( Mount ) is not RageGameMount { IsMounted: true } mount || !await mount.PrepareAsync() ) { Log.Warning( $"'{Mount}' isn't installed, so its map can't be shown" ); return; }
		game = mount;
		game.Part = Which;
		// It would only cover the little that's here at the start
		if ( Scene.NavMesh is not null ) Scene.NavMesh.IsEnabled = false;
		if ( await GameTask.RunInThreadAsync( () => mount.Try( mount.WorldName, mount.ReadWorld ) ) is not { } read || !this.IsValid() ) return;

		map = read;
		look = new WorldLook( map, frontier: game.Game == RageGame.Rdr2 );
		store = new WorldStore( mount );
		var count = map.Kinds.Length + MostPlants;
		(states, loaded, files, reading, reach) = (new WorldState[count], new Loaded[count], new WorldFile[count], new bool[count], new float[count]);
		for ( var i = 0; i < map.Nodes.Length; i++ ) if ( map.Nodes[i] is { Kind: >= 0 } node ) reach[node.Kind] = Math.Max( reach[node.Kind], node.Reach );
		(seen, inView, behind) = (new int[map.Nodes.Length], new float[map.Nodes.Length], new float[map.Nodes.Length]);
		Array.Fill( behind, -100 );
		plants = new WorldPlants( this );
		lamps = new WorldLamps( this );
		doors = new WorldDoors( this );
		ground = await WorldGround.Open( this );
		if ( !this.IsValid() ) { Close(); return; }
		MakeWater();
		var air = Scene.GetAllComponents<WorldAir>().FirstOrDefault()?.Begin();
		await Settle( context );
		if ( air is not null ) await air;
	}

	/// <summary>Its roads, and where people can walk on it.</summary>
	internal Streets Streets => streets ??= new( Host );
	Streets streets;

	/// <summary>Holds up the loading screen until everything near the start is there.</summary>
	async Task Settle( LoadingContext context )
	{
		loading = true;
		var start = Axes.Position( game.WorldStart ) is var at ? new Vector3( at.X, at.Y, at.Z ) : default;
		RealTimeSince since = 0;
		int most = 0, still = 0;
		while ( this.IsValid() && since < LongestWait )
		{
			Advance( start, Vector3.Forward, 25 );
			var left = wanted.Keys.Count( x => states[x] == WorldState.Missing ) + waiting.Count;
			most = Math.Max( most, left );
			context.Title = looks == 0 ? $"Finding a way to {game.WorldName}" : $"Building {game.WorldName}: {most - left} of {most}";
			// What's loaded can turn out to need more
			still = looks > 2 && left == 0 && busy == 0 && building is null && ground.IsSettled && plants.IsSettled && toShow.Count == 0 && leaving.Count == 0 ? still + 1 : 0;
			if ( still > 6 ) break;
			await Task.DelayRealtime( 1 );
		}
		loading = false;
		if ( !this.IsValid() ) return;
		store.Forget();
		game.Say( $"{game.WorldName} was ready in {(float)since:0.0} s: {shown.Count} things to see from here, {store.TextureCount} textures of {store.TextureBytes >> 20} MB, models of {store.ModelBytes >> 20} MB" );
	}

	protected override void OnUpdate()
	{
		if ( !Ready || loading ) return;
		// However it ended, nothing of a cutscene's outlives it
		if ( film is not null && !film.By.IsValid() ) Release( film.By );
		var camera = Scene.Camera;
		if ( !camera.IsValid() )
		{
			// Nobody's looking on a server of its own, but people still need something to stand on
			if ( Scene.GetAllComponents<PlayerController>().FirstOrDefault() is { } someone ) ground.Advance( Axes.FromPosition( new( someone.WorldPosition.x, someone.WorldPosition.y, someone.WorldPosition.z ) ), SolidTime );
			return;
		}
		// It stops at 250 metres on its own. Past the haze there's nothing to see.
		var furthest = (Sight * WorldLook.Furthest + 200) * RageAxes.InchesPerMetre;
		if ( MathF.Abs( camera.ZFar - furthest ) > 1 ) camera.ZFar = furthest;
		try
		{
			// A mission can have it seen from somewhere else than where the player is
			if ( film is null ) Advance( RageMission.Current?.Eye ?? camera.WorldPosition, RageMission.Current?.Gaze ?? camera.WorldRotation.Forward, BuildTime );
			else Advance( ModelFactory.ToVector( Axes.Position( film.From[0] ) ), ModelFactory.ToVector( Axes.Direction( film.Towards ) ), hurried ? HurriedTime : BuildTime );
			ground.Hold();
		}
		catch ( Exception e ) when ( RageGameMount.IsShortage( e ) ) { game.RanShort( "the map" ); }
	}

	/// <summary>Moves everything along by one frame.</summary>
	void Advance( Vector3 at, Vector3 forward, double buildTime )
	{
		store.Clean();
		if ( game.Shortages != shortages ) Ease();
		var from = Axes.FromPosition( new( at.x, at.y, at.z ) );
		var step = MathF.Sqrt( (from - eye).LengthSquared );
		// Further than anything goes is somebody being put somewhere else
		var (delta, still) = (Math.Max( 0.002f, RealTime.Delta ), loading || film is not null || step > 25);
		if ( step > Elsewhither && !loading ) Leave();
		pace = still ? 0 : pace + (step / delta - pace) * Math.Min( 1, delta * 3 );
		drift = still ? default : drift + ((from - eye) * (1 / delta) - drift) * Math.Min( 1, delta * 3 );
		(eye, gaze) = (from, Axes.FromDirection( new( forward.x, forward.y, forward.z ) ));
		// What's underfoot matters more than what's to be seen, and all of it together may only take so much of a frame
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var late = look.Late > 0 || waiting.Count > 20;
		double Left( double least, double most ) => loading ? 50 : hurried ? HurriedTime : Math.Clamp( (late ? LateFrameTime : FrameTime) - timer.Elapsed.TotalMilliseconds, least, most );
		ground.Advance( from, loading ? 25 : hurried ? HurriedTime / 2 : SolidTime, film?.From );
		while ( finished.TryDequeue( out var one ) ) waiting.Add( one );
		Look( from, gaze );
		Turn();
		Show( Left( LeastShowTime, late ? ShowTime * 2 : ShowTime ) );
		Fade();
		lamps.Update( at, forward );
		doors.Update( at );
		plants.Advance( film?.From ?? [from], Detail, Sight, turn, loading || hurried ? 50 : TurnTime, pace );
		ReadMore();
		Move();
		Build( loading ? buildTime : Left( LeastBuildTime, late ? buildTime * 2 : buildTime ) );
		if ( !loading && !hurried ) { Watch( timer.Elapsed.TotalMilliseconds ); KeepUp(); }
		if ( RealTime.Now > nextTidy ) { nextTidy = RealTime.Now + 0.5f; Tidy(); }
		if ( RealTime.Now > nextStatus ) { nextStatus = RealTime.Now + 0.5f; Report(); }
	}

	/// <summary>
	/// Somebody's put somewhere else altogether. What was around them goes first, as both places together can be more than there's room for.
	/// </summary>
	void Leave()
	{
		var now = RealTime.Now;
		(restUntil, movedUntil, changed) = (Math.Max( restUntil, now + Clearing ), now + 15, true);
		while ( finished.TryDequeue( out var one ) ) waiting.Add( one );
		foreach ( var model in waiting ) { reading[model.Order.Number] = false; renewed.Remove( model.Order.Number ); store.Abandon( model ); }
		waiting.Clear();
		store.Forget();
		game.Shelf.Tidy();
	}

	/// <summary>
	/// The PC has no memory left. Lets go of everything that isn't on screen, doesn't load more for a moment, and then shows
	/// less until it has gone well for a while. What couldn't be read is tried again.
	/// </summary>
	void Ease()
	{
		shortages = game.Shortages;
		var now = RealTime.Now;
		// It comes in bursts, and one of those counts once
		if ( now > restUntil ) { fit = Math.Max( 0.45f, fit * 0.8f ); Room.RanOut(); }
		(restUntil, carefulUntil, changed) = (now + RestFor, now + RestFor + CarefulFor, true);
		while ( finished.TryDequeue( out var one ) ) waiting.Add( one );
		foreach ( var model in waiting ) { reading[model.Order.Number] = false; renewed.Remove( model.Order.Number ); store.Abandon( model ); }
		waiting.Clear();
		store.Forget();
		game.Shelf.Tidy();
		Tidy();
	}

	/// <summary>Works out what should be seen from here on another thread, and takes in the answer when it's done.</summary>
	void Look( RVec3 from, RVec3 towards )
	{
		if ( looking is { IsCompleted: true } )
		{
			var failed = looking.IsFaulted;
			if ( failed ) game.Warn( $"couldn't work out what to show: {looking.Exception?.InnerException?.Message}" );
			looking = null;
			if ( !failed ) TakeIn();
		}
		// The last answer has to be in the scene before the next one, as going back and forth would leave gaps
		if ( looking is not null || toShow.Count > 0 || toHide.Count > 0 || RealTime.Now < nextLook && !loading ) return;
		var (detail, sight) = (Detail, Sight);
		var quick = MathF.Sqrt( drift.LengthSquared );
		var going = quick < 0.5f ? default : drift * (Math.Min( MostAhead, quick * LookAhead ) / quick);
		var spare = Roomy ? RoomyMetres : 0;
		var moved = detail != lookedDetail || sight != lookedSight || (from - lookedFrom).LengthSquared > 0.25f || (towards - lookedAt).LengthSquared > 0.04f;
		if ( !moved && !changed && lookedHour == HourNow ) return;
		lookingFor = film?.Version ?? 0;
		var also = film is null ? null : film.From[1..];
		(lookedFrom, lookedAt, lookedDetail, lookedSight, changed, nextLook) = (from, towards, detail, sight, false, RealTime.Now + LookEvery);
		// Only one look at a time, so they can share this
		if ( known.Length != states.Length ) known = new WorldState[states.Length];
		states.CopyTo( known, 0 );
		var hour = lookedHour = HourNow;
		looking = GameTask.RunInThreadAsync( () => look.Look( from, towards, detail, known, sight, going, spare, also, hour ) );
	}

	void TakeIn()
	{
		looks++;
		(lookedFor, missing) = (lookingFor, look.Gaps + look.Late);
		var now = RealTime.Now;
		wanted.Clear();
		foreach ( var (kind, urgency) in look.Wanted ) wanted[kind] = urgency;
		foreach ( var node in look.Shown )
		{
			(seen[node], inView[node]) = (looks, now);
			if ( !shown.TryGetValue( node, out var there ) ) toShow.Enqueue( node );
			// It's one of those that are drawn by themselves by then
			else if ( leaving.Remove( node, out var state ) && state.Fading ) { Settle( there.Solid ); Settle( there.Clear ); fresh.Enqueue( node ); }
		}
		// Walking down a street, things go behind others and come out again all the time. Those stay for a bit.
		foreach ( var node in look.Hidden ) { behind[node] = now; if ( now - inView[node] < BehindFor ) seen[node] = looks; }
		foreach ( var node in shown.Keys ) if ( seen[node] != looks && !leaving.ContainsKey( node ) ) toHide.Add( node );
		foreach ( var kind in wanted.Keys ) if ( loaded[kind] is { } model ) model.LastNeeded = now;
	}

	/// <summary>Puts what's new in the scene, and once all of that is there takes out what it replaces.</summary>
	void Show( double time )
	{
		if ( toShow.Count == 0 && toHide.Count == 0 ) return;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		while ( toShow.TryDequeue( out var number ) )
		{
			var node = map.Nodes[number];
			if ( loaded[node.Kind] is not { } model ) { changed = true; continue; }
			var kind = map.Kinds[node.Kind];
			var at = ModelFactory.ToTransform( Axes, node.Position, node.Rotation );
			// Both of the ways across are the same, so it doesn't matter which is which
			if ( node.Up > 0 && (node.Scale != 1 || node.Up != 1) ) at = at.WithScale( new Vector3( node.Scale, node.Scale, node.Up ) );
			var shadows = !kind.IsFar && model.Model.Radius > SmallestShadow;
			// While nothing moves, or there's nothing to be seen yet, there's no hurry with anything else
			var apart = !loading && !hurried || kind.Door;
			var (solid, clear) = shown[number] = (Place( model.Model.Solid, at, shadows, apart ), Place( model.Model.Clear, at, false, apart ));
			if ( apart && !kind.Door ) fresh.Enqueue( number );
			model.Users++;
			lamps.Add( number, at, model.Model.Lights );
			if ( kind.Door ) doors.Add( number, kind.Name, at, model.Model.Box, solid, clear );
			if ( gone.Contains( number ) ) Veil( number, true );
			// Whatever comes out from behind a building was there all along, as far as anybody knows
			if ( RealTime.Now - behind[number] > 1.5f && FadeFor( node, model ) is > 0 and var takes )
			{
				Appear( solid, takes, false );
				Appear( clear, takes, false );
				arriving.Enqueue( (number, solid, clear, RealTime.Now + takes + 0.05f) );
				appears[number] = RealTime.Now + takes;
				arrived = Math.Max( arrived, RealTime.Now + takes );
			}
			if ( timer.Elapsed.TotalMilliseconds > time ) return;
		}
		// They wait until what comes instead has appeared
		foreach ( var number in toHide ) leaving[number] = (arrived, false);
		toHide.Clear();
	}

	/// <summary>
	/// Now and then has everything that's new join what the graphics card goes through by itself, and takes out all that's gone, in
	/// one go. Doing that for each of them as it comes was most of what a frame took.
	/// </summary>
	void Turn()
	{
		var now = RealTime.Now;
		// What has only just appeared can't yet, and what it replaces waits for it, so it's best right after that
		turn = loading || hurried || now > nextTurn && (now > arrived || now > nextTurn + TurnEvery);
		if ( !turn ) return;
		nextTurn = now + TurnEvery;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		for ( var i = fresh.Count; i > 0; i-- )
		{
			if ( timer.Elapsed.TotalMilliseconds > TurnTime && !loading ) break;
			var number = fresh.Dequeue();
			if ( map.Kinds[map.Nodes[number].Kind].Door || !shown.TryGetValue( number, out var there ) || leaving.TryGetValue( number, out var state ) && state.Fading ) continue;
			if ( !joins.Add( number ) ) continue;
			// Still on its way in
			if ( appears.TryGetValue( number, out var done ) && done > now ) { fresh.Enqueue( number ); continue; }
			appears.Remove( number );
			var solid = Join( there.Solid );
			var clear = Join( there.Clear );
			shown[number] = (solid, clear);
			if ( gone.Contains( number ) ) Veil( number, true );
		}
		joins.Clear();
		Exchange();
	}
	readonly HashSet<int> joins = [];

	/// <summary>Which models share a page on the graphics card, those that are being read again to be moved off one, and those that have been and wait for everything made of them to change over.</summary>
	readonly PageBook pages = new();
	readonly Queue<int> moving = new();
	readonly HashSet<int> renewed = [];
	readonly Dictionary<int, WorldModel> outdated = [];
	/// <summary>Seconds between looking for a page that's worth emptying.</summary>
	const float MoveEvery = 0.5f;
	float nextMove;

	/// <summary>Whether a model can be exchanged for another one just like it.</summary>
	bool CanMove( int number ) => loaded[number] is not null && !outdated.ContainsKey( number );

	/// <summary>Reads a few models again that are nearly all that's left on their page. See <see cref="PageBook"/>.</summary>
	void Move()
	{
		var now = RealTime.Now;
		if ( loading || film is not null || hurried || now < restUntil || now < carefulUntil ) return;
		if ( moving.Count == 0 )
		{
			if ( now < nextMove || outdated.Count > 0 || renewed.Count > 0 ) return;
			nextMove = now + MoveEvery;
			foreach ( var number in pages.Worst( CanMove ) ) moving.Enqueue( number );
		}
		// What's needed comes first, unless there's soon no room for that
		if ( busy >= (pages.Wasted > pages.Held * 0.4f ? MostBusy : 1) || waiting.Count > 4 ) return;
		while ( moving.TryDequeue( out var number ) )
		{
			if ( !CanMove( number ) || reading[number] || FileOf( number ) is not { } file ) continue;
			// If nothing's made of it, it's just as well gone
			if ( loaded[number].Users == 0 && !wanted.ContainsKey( number ) ) { Drop( number ); continue; }
			reading[number] = true;
			renewed.Add( number );
			_ = Read( file.File, [new( number, NameOf( number ), file, number < map.Kinds.Length ? reach[number] : float.MaxValue, number >= map.Kinds.Length )] );
			return;
		}
	}

	/// <summary>Has everything that's made of the old one of a model made of the new one, all in one frame so nobody can tell.</summary>
	void Exchange()
	{
		if ( outdated.Count == 0 ) return;
		var later = new HashSet<int>();
		var those = new List<int>();
		foreach ( var number in shown.Keys )
		{
			var kind = map.Nodes[number].Kind;
			if ( !outdated.ContainsKey( kind ) ) continue;
			// On its way in or out it's best left alone
			if ( appears.ContainsKey( number ) || leaving.TryGetValue( number, out var state ) && state.Fading ) later.Add( kind );
			else those.Add( number );
		}
		foreach ( var number in those )
		{
			var kind = map.Nodes[number].Kind;
			if ( later.Contains( kind ) ) continue;
			var (from, now) = (shown[number], loaded[kind].Model);
			var door = kind < map.Kinds.Length && map.Kinds[kind].Door;
			SceneObject Again( SceneObject old, Model model )
			{
				if ( old is null || !old.IsValid() || old.Model == model ) return old;
				var made = Place( model, old.Transform, old.Flags.CastShadows, door );
				old.Delete();
				return made;
			}
			var (solid, clear) = shown[number] = (Again( from.Solid, now.Solid ), Again( from.Clear, now.Clear ));
			if ( door ) doors.Renew( number, solid, clear );
			if ( gone.Contains( number ) ) Veil( number, true );
		}
		foreach ( var kind in outdated.Keys.Where( x => !later.Contains( x ) ).ToList() )
		{
			if ( kind >= map.Kinds.Length ) plants.Renew( kind, loaded[kind].Model.Solid );
			outdated.Remove( kind, out var old );
			store.Release( old );
		}
	}

	/// <summary>Until when something's still appearing.</summary>
	readonly Dictionary<int, float> appears = [];

	/// <summary>
	/// The same thing again, but as one of those that stay put. s&amp;box doesn't take one in that ever had anything set on it, so it
	/// has to be another one.
	/// </summary>
	SceneObject Join( SceneObject from )
	{
		if ( from is null || !from.IsValid() || from.Flags.IsStatic ) return from;
		var made = Place( from.Model, from.Transform, from.Flags.CastShadows, false );
		from.Delete();
		return made;
	}

	/// <summary>Whether anyone would see this appear or disappear, and if so how many seconds that should take.</summary>
	float FadeFor( in WorldNode node, Loaded model )
	{
		if ( loading || hurried || !RageSystem.Fades ) return 0;
		var towards = node.Middle - eye;
		var away = MathF.Sqrt( towards.LengthSquared );
		var radius = Math.Max( model.Model.Radius, 0.1f );
		if ( towards.X * gaze.X + towards.Y * gaze.Y + towards.Z * gaze.Z < -radius || radius < away * Noticeable ) return 0;
		return away > Sight * 0.5f ? FarFadeTime : FadeTime;
	}

	static void Appear( SceneObject one, float takes, bool backwards )
	{
		if ( one is null ) return;
		one.Attributes.SetCombo( "D_RAGE_ARRIVES", 1 );
		one.Attributes.Set( "RageArrived", new Vector4( Time.Now, 1 / takes, backwards ? 1 : 0, 0 ) );
		// It would leave holes in what's behind it otherwise
		one.Flags.WantsPrePass = false;
	}

	static void Settle( SceneObject one )
	{
		if ( one is null || !one.IsValid() ) return;
		one.Attributes.Clear();
		one.Flags.WantsPrePass = true;
	}

	/// <summary>Finishes what has appeared, and takes out what's been replaced.</summary>
	void Fade()
	{
		var now = RealTime.Now;
		for ( var i = 0; i < 24 && arriving.TryPeek( out var next ) && (next.Done < now || !RageSystem.Fades); i++ )
		{
			arriving.Dequeue();
			if ( leaving.TryGetValue( next.Node, out var state ) && state.Fading ) continue;
			Settle( next.Solid );
			Settle( next.Clear );
		}
		// They go together too. That's right after what comes instead is all there.
		if ( leaving.Count == 0 || !turn ) return;
		left.Clear();
		foreach ( var (number, (due, fading)) in leaving ) if ( due <= now ) left.Add( number );
		foreach ( var number in left )
		{
			if ( !shown.TryGetValue( number, out var gone ) ) { leaving.Remove( number ); continue; }
			var model = loaded[map.Nodes[number].Kind];
			if ( !leaving[number].Fading && model is not null && FadeFor( map.Nodes[number], model ) is > 0 and var takes )
			{
				gone = shown[number] = (Part( gone.Solid ), Part( gone.Clear ));
				Appear( gone.Solid, takes, true );
				Appear( gone.Clear, takes, true );
				leaving[number] = (now + takes, true);
				continue;
			}
			leaving.Remove( number );
			shown.Remove( number );
			appears.Remove( number );
			lamps.Remove( number );
			doors.Remove( number );
			gone.Solid?.Delete();
			gone.Clear?.Delete();
			if ( model is not null ) model.Users--;
		}
	}

	/// <summary>The same thing again, but drawn by itself, as it's about to disappear.</summary>
	SceneObject Part( SceneObject from )
	{
		if ( from is null || !from.IsValid() || !from.Flags.IsStatic ) return from;
		var made = Place( from.Model, from.Transform, from.Flags.CastShadows, true );
		from.Delete();
		return made;
	}

	/// <param name="apart">Whether it's drawn by itself, as it's new, or a door that moves.</param>
	SceneObject Place( Model model, Transform at, bool shadows, bool apart )
	{
		if ( model is null ) return null;
		var made = new SceneObject( Scene.SceneWorld, model, at );
		// What never moves is left to the graphics card, which works out by itself what's off screen or behind something
		made.Flags.IsStatic = !apart;
		made.Flags.CastShadows = shadows;
		// Only having these keeps it out of that, even with nothing in them
		if ( apart ) _ = made.Attributes;
		return made;
	}

	/// <summary>Where the files of a model are. Null if the game hasn't got them.</summary>
	WorldFile FileOf( int number ) => files[number] ??= number < map.Kinds.Length ? game.FindWorldFile( map.Kinds[number] ) : game.FindPlant( plantNames[number - map.Kinds.Length] );
	string NameOf( int number ) => number < map.Kinds.Length ? map.Kinds[number].Name : plantNames[number - map.Kinds.Length];

	/// <summary>The number of a plant's model, or negative if there are more than there's room for.</summary>
	internal int PlantNumber( string name )
	{
		if ( plantNumbers.TryGetValue( name, out var known ) ) return known;
		if ( plantNames.Count == MostPlants ) return -1;
		plantNames.Add( name );
		return plantNumbers[name] = map.Kinds.Length + plantNames.Count - 1;
	}

	/// <summary>Tells the graphics card how far off a plant is gone, in metres, and how much sooner than that some of them are.</summary>
	internal void SetReach( Loaded plant, float reach, float thinning )
	{
		if ( plant.Reach == reach ) return;
		(plant.Reach, plant.Thinning) = (reach, thinning);
		store.Set( plant.Model, "g_flReach", reach * RageAxes.InchesPerMetre );
		store.Set( plant.Model, "g_flThinning", thinning );
		store.Set( plant.Model, "g_flTinted", 1f );
	}

	/// <summary>A model if it's there, and if not asks for it.</summary>
	/// <param name="urgency">How soon it's needed. Less is sooner.</param>
	internal Loaded Want( int number, float urgency )
	{
		if ( loaded[number] is { } model ) { model.LastNeeded = RealTime.Now; return model; }
		if ( states[number] == WorldState.Missing && (!wanted.TryGetValue( number, out var known ) || urgency < known) ) wanted[number] = urgency;
		return null;
	}

	/// <summary>Seconds between looking for what to read next.</summary>
	const float ReadEvery = 0.03f;
	float nextRead;
	int MostBusy => loading ? LoadingReaders : hurried || pace > 9 ? HurryingReaders : Readers;

	/// <summary>Starts reading what's needed most, along with whatever else is in the same file.</summary>
	void ReadMore()
	{
		if ( RealTime.Now < restUntil || busy >= MostBusy || wanted.Count == 0 || RealTime.Now < nextRead && !loading && !hurried ) return;
		nextRead = RealTime.Now + ReadEvery;
		var candidates = wanted.Where( x => states[x.Key] == WorldState.Missing && !reading[x.Key] && (waiting.Count < MostWaiting || x.Value <= CantWait) )
			.OrderBy( x => x.Value ).Take( game.Game == RageGame.Rdr2 ? 24 * (MostBusy - busy) : 400 ).Select( x => x.Key ).ToArray();
		// Standalone models only need their own file. Build the shared-file lookup lazily,
		// once per dispatch, only for formats that can hold several drawables.
		System.Linq.ILookup<string, int> batches = null;
		foreach ( var number in candidates )
		{
			if ( busy >= MostBusy ) break;
			if ( reading[number] ) continue;
			var file = FileOf( number );
			if ( file is null ) { states[number] = WorldState.Hopeless; changed = true; continue; }
			List<WorldOrder> together = [Order( number, file )];
			reading[number] = true;
			if ( game.Game == RageGame.Rdr2 && file.File.Extension == ".ydd" && number < map.Kinds.Length && map.Kinds[number].Dictionary is > 0 and var group )
			{
				// Resolve only siblings of a file we are about to read, never every visible dictionary.
				foreach ( var other in candidates )
				{
					if ( reading[other] || other >= map.Kinds.Length || map.Kinds[other].Dictionary != group ) continue;
					if ( FileOf( other ) is not { Hash: not 0 } sibling || sibling.File.Source != file.File.Source ) continue;
					together.Add( Order( other, sibling ) );
					reading[other] = true;
					if ( together.Count == 24 ) break;
				}
			}
			else if ( game.Game != RageGame.Rdr2 && file.Hash != 0 && (file.File.Extension is ".wdd" or ".wvd" or ".ydd") )
			{
				batches ??= candidates.Where( x => !reading[x] && x < map.Kinds.Length &&
					(map.Kinds[x].Dictionary != 0 || game.Game is RageGame.GtaIv or RageGame.Rdr1 || files[x] is not null) )
					.Select( x => (Index: x, File: FileOf( x )) ).Where( x => x.File is { Hash: not 0 } )
					.ToLookup( x => x.File.File.Source, x => x.Index );
				foreach ( var other in batches[file.File.Source] )
				{
					if ( reading[other] ) continue;
					together.Add( Order( other, files[other] ) );
					reading[other] = true;
					if ( together.Count == 24 ) break;
				}
			}
			_ = Read( file.File, together );
		}

		WorldOrder Order( int i, WorldFile file ) => new( i, NameOf( i ), file, i < map.Kinds.Length ? reach[i] : float.MaxValue, i >= map.Kinds.Length );
	}

	async Task Read( RageFile file, List<WorldOrder> orders )
	{
		busy++;
		var before = game.Shortages;
		var made = new HashSet<int>();
		RealTimeSince since = 0;
		try { await GameTask.RunInThreadAsync( () => store.Read( file, orders, model => { made.Add( model.Order.Number ); finished.Enqueue( model ); } ) ); }
		catch ( Exception e ) when ( RageGameMount.IsShortage( e ) ) { game.RanShort( file.Name ); }
		catch ( Exception e ) when ( e is not OperationCanceledException ) { game.Warn( $"{file.Name}: {e.Message}" ); }
		busy--;
		(readFiles, readModels, readTime) = (readFiles + 1, readModels + made.Count, readTime + since);
		if ( closed ) { while ( finished.TryDequeue( out var model ) ) store.Abandon( model ); store.Clean( now: true ); return; }
		foreach ( var order in orders )
		{
			// Until it's built there's no need to read it again
			if ( made.Contains( order.Number ) ) continue;
			reading[order.Number] = false;
			// There still is the one it was to replace
			if ( renewed.Remove( order.Number ) ) continue;
			// It isn't hopeless if there just wasn't any room for it
			if ( game.Shortages == before ) states[order.Number] = WorldState.Hopeless;
			changed = true;
		}
	}

	int readFiles, readModels, builtModels, lateFrames, frames, mostLate;
	float readTime, nextWatch = -1;
	double spent, mostSpent;

	/// <summary>Whether there's lots of room left on the graphics card.</summary>
	bool Roomy => fit >= 1 && RealTime.Now > carefulUntil && Filled < 0.55f;

	/// <summary>Says in the log now and then how loading keeps up, if it doesn't quite.</summary>
	void Watch( double took )
	{
		(frames, spent, mostSpent) = (frames + 1, spent + took, Math.Max( mostSpent, took ));
		if ( look.Late > 0 ) (lateFrames, mostLate) = (lateFrames + 1, Math.Max( mostLate, look.Late ));
		if ( nextWatch < 0 ) nextWatch = RealTime.Now + 30;
		if ( RealTime.Now < nextWatch ) return;
		if ( lateFrames > frames / 50 )
			game.Say( $"part of what's close by was still simple in {100f * lateFrames / frames:0}% of the last {frames} frames, {mostLate} places at most. Read {readModels} models from {readFiles} files, {1000 * readTime / Math.Max( 1, readFiles ):0} ms each; built {builtModels}, {waiting.Count} waiting; {spent / frames:0.0} ms a frame, {mostSpent:0} at most; {store.TextureBytes + store.ModelBytes >> 20} MB, going {pace:0} m/s" );
		(readFiles, readModels, builtModels, lateFrames, frames, mostLate, readTime, spent, mostSpent, nextWatch) = (0, 0, 0, 0, 0, 0, 0, 0, 0, RealTime.Now + 60);
	}

	/// <summary>Hands what's been read to the graphics card, for as long as there's time.</summary>
	void Build( double time )
	{
		if ( steps is null && waiting.Count == 0 ) return;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		do
		{
			if ( steps is null )
			{
				if ( waiting.Count == 0 ) return;
				var best = 0;
				var soonest = float.MaxValue;
				for ( var i = 0; i < waiting.Count; i++ )
					if ( wanted.GetValueOrDefault( waiting[i].Order.Number, float.MaxValue ) is var urgency && urgency < soonest ) (best, soonest) = (i, urgency);
				building = waiting[best];
				waiting.RemoveAt( best );
				if ( soonest == float.MaxValue && !loading && !renewed.Contains( building.Order.Number ) )
				{
					// Already far behind
					reading[building.Order.Number] = false;
					store.Abandon( building );
					building = null;
					continue;
				}
				steps = store.Build( building, SwitchAt ).GetEnumerator();
			}
			if ( Step() ) continue;
			var number = building.Order.Number;
			reading[number] = false;
			var fresh = new Loaded { Model = building, LastNeeded = RealTime.Now };
			if ( renewed.Remove( number ) && loaded[number] is { } old )
			{
				// The same again, so nothing changes but where it is
				(fresh.LastNeeded, fresh.Users) = (old.LastNeeded, old.Users);
				(loaded[number], outdated[number]) = (fresh, old.Model);
				pages.Add( number, building.Bytes );
				if ( old.Reach > 0 ) SetReach( fresh, old.Reach, old.Thinning );
				(steps, building) = (null, null);
				continue;
			}
			loaded[number] = fresh;
			pages.Add( number, building.Bytes );
			states[number] = building.Solid is null && building.Clear is null ? WorldState.Hopeless : WorldState.Ready;
			resident.Add( number );
			// RDR1's map doesn't say how far its props can be seen
			if ( number < map.Kinds.Length && map.Kinds[number].Radius == 1 ) map.Kinds[number].Limit = Math.Clamp( building.Radius * 45, 14, 220 );
			(steps, building, changed) = (null, null, true);
			builtModels++;
		}
		while ( timer.Elapsed.TotalMilliseconds < time );
	}

	/// <summary>Whether there's more to do for the model that's being built.</summary>
	bool Step()
	{
		try { return steps.MoveNext(); }
		catch ( Exception e ) when ( RageGameMount.IsShortage( e ) )
		{
			game.RanShort( building.Order.Name );
			store.Release( building );
			renewed.Remove( building.Order.Number );
			reading[building.Order.Number] = false;
			(steps, building, changed) = (null, null, true);
			return true;
		}
		catch ( Exception e )
		{
			// It's better missing than holding up everything behind it
			game.Warn( $"'{building.Order.Name}' couldn't be built: {e.Message}" );
			store.Release( building );
			if ( !renewed.Remove( building.Order.Number ) ) return false;
			reading[building.Order.Number] = false;
			(steps, building) = (null, null);
			return true;
		}
	}

	/// <summary>
	/// What s&amp;box wants instead of the distance where a simpler version takes over: a hundredth of how much of the screen's
	/// width something an inch across there takes up, turned upside down.
	/// </summary>
	float SwitchAt( float metres )
	{
		var camera = Scene.Camera;
		var angle = camera.IsValid() ? camera.FieldOfView : 80;
		var width = Math.Max( Screen.Width, 640 );
		return 100 * metres * RageAxes.InchesPerMetre * MathF.Tan( angle * MathF.PI / 360 ) / width;
	}

	/// <summary>Lets go of what hasn't been needed for a while, or straight away if there's no room for it.</summary>
	void Tidy()
	{
		var used = Filled;
		var now = RealTime.Now;
		Room.Tick();
		// The PC ran out of memory a moment ago, so nothing is kept just in case
		var careful = now < carefulUntil;
		if ( !careful && game.LowMemory ) game.LowMemory = false;
		var (full, roomy) = (used > 1, Roomy);
		var spare = resident.Where( x => loaded[x].Users == 0 && !outdated.ContainsKey( x ) && !wanted.ContainsKey( x ) && now - loaded[x].LastNeeded > (full || careful || now < movedUntil ? 1 : roomy ? KeepWithRoom : KeepFor) ).OrderBy( x => loaded[x].LastNeeded ).ToList();
		foreach ( var number in spare ) Drop( number );
		// Too much even without those, so see a little less far
		if ( full && spare.Count == 0 && fit > 0.45f ) { fit = Math.Max( 0.45f, fit - 0.05f ); changed = true; }
		else if ( !careful && used < 0.75f && fit < 1 ) { fit = Math.Min( 1, fit + 0.02f ); changed = true; }
	}

	/// <summary>Lets go of a model that nothing's made of.</summary>
	void Drop( int number )
	{
		store.Release( loaded[number].Model );
		loaded[number] = null;
		pages.Remove( number );
		resident.Remove( number );
		if ( states[number] == WorldState.Ready ) states[number] = WorldState.Missing;
	}

	void Report()
	{
		if ( loading ) return;
		var left = wanted.Keys.Count( x => states[x] == WorldState.Missing );
		RageSystem.WorldStatus = $"{shown.Count + plants.Count:N0} things shown, {store.TextureBytes + store.ModelBytes >> 20} of {Room.Card >> 20} MB{(lamps.Count > 0 ? $", {lamps.Count} lights on" : "")}{(fit < 1 ? $", seeing {fit:P0} as far to fit" : swift < 1 ? $", seeing {swift:P0} as far to keep up" : "")}{(left > 0 ? $", {left} loading" : "")}";
	}

	/// <summary>All the seas, rivers and lakes that aren't part of another model, as one thing.</summary>
	void MakeWater()
	{
		var corners = new List<WorldVertex>();
		var indices = new List<int>();
		var level = CornerFrame.Pack( Vector3.Up, new Vector4( 1, 0, 0, 1 ) );
		void Corner( RVec3 at )
		{
			var p = Axes.Position( at );
			corners.Add( new WorldVertex { Position = new( p.X, p.Y, p.Z ), Frame = level, TexCoord = new Vector2( p.X / 512, p.Y / 512 ), Color = new Color32( 255, 255, 255, 255 ) } );
		}
		void Triangle( int a, int b, int c )
		{
			// Whichever way round it was listed, it's seen from above
			Vector3 side = corners[b].Position - corners[a].Position, next = corners[c].Position - corners[a].Position;
			indices.AddRange( side.x * next.y - side.y * next.x > 0 ? [a, b, c] : [a, c, b] );
		}
		if ( map.Shores is { } shores )
		{
			shores.Corners.ForEach( Corner );
			for ( var i = 0; i < shores.Count; i++ ) Triangle( shores.Triangles[i * 3], shores.Triangles[i * 3 + 1], shores.Triangles[i * 3 + 2] );
		}
		else
			foreach ( var (a, b, c, d) in map.Water )
			{
				var first = corners.Count;
				foreach ( var corner in new[] { a, b, c, d } ) Corner( corner );
				Triangle( first, first + 1, first + 2 );
				Triangle( first, first + 2, first + 3 );
			}
		if ( indices.Count == 0 ) return;
		surface = PreparedModel.Create( game, new PreparedMaterial( false, false, false, null, null, null ) { Water = true }, null );
		var mesh = new Mesh( surface ) { Bounds = BBox.FromPoints( corners.Select( x => x.Position ) ) };
		mesh.CreateVertexBuffer( corners.Count, corners );
		mesh.CreateIndexBuffer( indices.Count, indices );
		var model = Model.Builder.WithName( $"{game.Ident}/world/water.vmdl" ).AddMesh( mesh ).Create();
		ModelFactory.Hold( model, [surface] );
		water = Place( model, global::Transform.Zero, false, false );
	}

	/// <summary>Whether what's solid around a point is there yet. Without it anyone there would fall through the world.</summary>
	internal bool IsSolidAt( Vector3 position ) => !Ready || ground is null || ground.Has( Axes.FromPosition( new( position.x, position.y, position.z ) ) );

	/// <summary>Makes sure a place is loaded soon, even if nobody's there yet.</summary>
	internal void Expect( Vector3 position ) => ground?.Expect( Axes.FromPosition( new( position.x, position.y, position.z ) ) );

	// ---- For a cutscene that plays on it

	/// <summary>What one asks for.</summary>
	sealed class Film
	{
		public Component By;
		/// <summary>Where it's seen from now, followed by where it soon will be.</summary>
		public RVec3[] From = [];
		public RVec3 Towards;
		public float Detail = 1;
		/// <summary>Goes up when the places after the first change.</summary>
		public int Version;
	}

	/// <summary>Milliseconds of each frame to spend while a cutscene waits for its surroundings, as nothing is moving then.</summary>
	const double HurriedTime = 14;
	/// <summary>Metres one of those places has to be from where it was to count as another.</summary>
	const float Elsewhere = 0.5f;
	Film film;
	bool hurried;
	int versions, lookingFor, lookedFor, missing;
	/// <summary>What's out of the way for it. Those are still in the scene and only aren't drawn, so they're back at once.</summary>
	readonly HashSet<int> gone = [];

	/// <summary>
	/// Has the map around somewhere else than the camera. A cutscene's picture is taken from places of its own, and jumps
	/// between them, so all of the ones that are coming up are taken care of together.
	/// </summary>
	/// <param name="by">Who's asking. When it's gone, so is what it asked for.</param>
	/// <param name="from">Where it's seen from, in the game's metres, and after that where it will be soon.</param>
	/// <param name="detail">How far to show things in full at least, compared to what's usual.</param>
	/// <param name="waiting">Whether it can't go on without, so everything else can wait.</param>
	internal void Attend( Component by, RVec3[] from, RVec3 towards, float detail, bool waiting )
	{
		if ( !Ready || from.Length == 0 || film is not null && film.By != by && film.By.IsValid() ) return;
		film ??= new Film { By = by, Version = ++versions };
		var same = film.From.Length == from.Length;
		for ( var i = 1; same && i < from.Length; i++ ) same = (film.From[i] - from[i]).LengthSquared < Elsewhere * Elsewhere;
		if ( !same || film.Detail != detail ) (film.Version, changed) = (++versions, true);
		(film.By, film.From, film.Towards, film.Detail, hurried) = (by, same && from.Length > 1 ? [from[0], .. film.From[1..]] : from, towards, detail, waiting);
	}

	/// <summary>Whether everything that's to be seen from those places is there, in full, and solid.</summary>
	internal bool IsThere => film is not null && lookedFor == film.Version && missing == 0 && toShow.Count == 0 && plants.IsSettled && film.From.All( ground.Has );

	/// <summary>How many models are still to come.</summary>
	internal int Coming => wanted.Keys.Count( x => states[x] == WorldState.Missing );

	/// <summary>Takes some of the map out of the picture, and puts back whatever was before.</summary>
	internal void Hide( Component by, IReadOnlyCollection<int> nodes )
	{
		if ( !Ready || film is not null && film.By != by && film.By.IsValid() ) return;
		var before = gone.ToArray();
		gone.Clear();
		gone.UnionWith( nodes );
		foreach ( var node in before ) if ( !gone.Contains( node ) ) Veil( node, false );
		foreach ( var node in gone ) Veil( node, true );
	}

	void Veil( int node, bool hidden )
	{
		lamps.Hide( node, hidden );
		if ( !shown.TryGetValue( node, out var there ) ) return;
		if ( there.Solid is { } solid && solid.IsValid() ) solid.RenderingEnabled = !hidden;
		if ( there.Clear is { } clear && clear.IsValid() ) clear.RenderingEnabled = !hidden;
	}

	/// <summary>Has the map as it was, around whoever's playing.</summary>
	internal void Release( Component by )
	{
		if ( film is not null && film.By != by ) return;
		foreach ( var node in gone ) Veil( node, false );
		gone.Clear();
		(film, hurried, changed, nextSwift) = (null, false, true, RealTime.Now + 12);
	}

	void Close()
	{
		if ( closed ) return;
		closed = true;
		film = null;
		gone.Clear();
		foreach ( var (solid, clear) in shown.Values ) { solid?.Delete(); clear?.Delete(); }
		shown.Clear();
		arriving.Clear();
		leaving.Clear();
		fresh.Clear();
		appears.Clear();
		water?.Delete();
		surface?.ReleaseCopy();
		plants?.Close();
		lamps?.Close();
		doors?.Close();
		ground?.Close();
		if ( store is null ) return;
		foreach ( var number in resident ) store.Release( loaded[number].Model );
		foreach ( var old in outdated.Values ) store.Release( old );
		outdated.Clear();
		if ( building is not null ) store.Release( building );
		while ( finished.TryDequeue( out var one ) ) waiting.Add( one );
		foreach ( var model in waiting ) store.Abandon( model );
		resident.Clear();
		waiting.Clear();
		store.Forget();
		store.Clean( now: true );
		RageSystem.WorldStatus = "";
	}

	protected override void OnDestroy()
	{
		Close();
		if ( Current == this ) Current = null;
	}
}
