using RageMounts.Core;
using RageMounts.Core.Missions;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What a mission is called and where it's from.</summary>
/// <param name="Name">What the game calls its script.</param>
/// <param name="Label">Where the game's texts have its title.</param>
/// <param name="Title">The same in English, for a list of them.</param>
/// <param name="Tune">The music the game plays when it's been passed, as it calls that.</param>
internal sealed record MissionInfo( string Mount, string Name, string Label, string Title, string Tune, Func<GameObject, RageMission> Make );

/// <summary>
/// One of a game's missions, played on that game's map from the scene that begins it to the one that ends it. It only exists
/// while it's on: whatever it brought goes with it, and the time and weather are what they were before. This is what all of them
/// have in common, and how each goes is in a class of its own, written after the game's own script for it.
/// </summary>
[Title( "RAGE Mission" ), Category( "RAGE" ), Icon( "flag" )]
public abstract class RageMission : Rung4, ICameraModifier
{
	/// <summary>Every mission there is.</summary>
	internal static readonly MissionInfo[] All =
	[
		new( "gtaiv", "roman1", "M_1", "The Cousins Bellic", "MISSION_COMPLETE_52", x => x.AddComponent<CousinsBellic>() ),
		new( "gtaiv", "roman5", "M_5", "Easy Fare", "MISSION_COMPLETE_50", x => x.AddComponent<EasyFare>() ),
		new( "gtaiv", "roman6", "M_6", "Jamaican Heat", "MISSION_COMPLETE_52", x => x.AddComponent<JamaicanHeat>() ),
		new( "rdr1", "intro01", null, "Exodus in America", "ftr_mission_complete_song_01", x => x.AddComponent<ExodusInAmerica>() )
	];

	/// <summary>Metres from the place they're told to go to that count as there, as in GTA IV.</summary>
	internal const float Close = 2.5f;
	/// <summary>Metres to somebody they've left behind that are too far, and the ones that are after a few minutes.</summary>
	const float TooFar = 100, Far = 50, FarFor = 180;
	/// <summary>Seconds that somebody has to ask for it again.</summary>
	const float Asks = 20;

	/// <summary>The one that's on, or null.</summary>
	internal static RageMission Current { get; private set; }
	internal MissionInfo Info { get; set; }
	/// <summary>How it's going, for the RAGE page.</summary>
	internal string Status { get; private protected set; } = "getting ready";
	/// <summary>Whether the screen is dark for now, so a cutscene needn't say that it's loading.</summary>
	internal bool IsDark => hud.Dark > 0.95f;
	/// <summary>Whether nobody should be walking or driving about right now. Sandbox gives its player the controls again every frame, so that can't be asked of it.</summary>
	internal static bool Holds => holds && Current.IsValid() || RageLaw.Holds;

	internal RageGameMount Host { get; private set; }
	internal RageWorld World { get; private set; }
	private protected MissionTalk Talk { get; private set; }
	private protected MissionGuide Guide { get; private set; }
	readonly MissionHud hud = new();
	readonly List<GameObject> made = [];
	/// <summary>The same as people, animals and vehicles, which take a moment to load.</summary>
	readonly List<RageBody> bodies = [];

	/// <summary>Whoever was playing when it began. If they're gone, they died.</summary>
	PlayerController you;
	static bool holds;
	(float Hour, string Weather, bool Passes)? usual;
	string showing;

	enum Ending { None, Passed, Failed }
	Ending ending;
	List<Words> why;

	/// <summary>What it's seen from, if the mission has a camera of its own right now, with the angle from top to bottom.</summary>
	private protected (Vector3 Position, Rotation Rotation, float Fov)? Shot { get; set; }
	/// <summary>Where that is, and which way it looks.</summary>
	internal Vector3? Eye => Shot?.Position;
	internal Vector3? Gaze => Shot?.Rotation.Forward;
	/// <summary>Whether somebody in it is saying something right now.</summary>
	internal bool Speaking => Talk?.Busy == true;
	/// <summary>Whether there's something of its own to see, instead of a dark screen or whatever the player's looking at.</summary>
	internal bool Shows => Shot is not null && !IsDark;

	// After the player's own view and any vehicle's, but not over a cutscene's
	int ICameraModifier.CameraOrder => 9000;

	// ---- What each mission is made of

	/// <summary>Where the player is when it begins, or after it went wrong, and which way that's facing.</summary>
	private protected abstract (RVec3 Place, float Heading) Start { get; }
	/// <summary>The scene that begins it, or null, and what time it is in that.</summary>
	private protected abstract (string Scene, float Hour) Opening { get; }
	/// <summary>What there is before that, if anything, with the screen dark on both ends. It's only shown once.</summary>
	private protected virtual Task Prelude() => Task.CompletedTask;
	/// <summary>Reads and puts out everything it needs, while the screen is dark. False if that didn't work.</summary>
	private protected abstract Task<bool> SetUp();
	/// <summary>Everything between the first scene and the last. It's over once this is, or once <see cref="IsOver"/>.</summary>
	private protected abstract Task Play();
	/// <summary>Has everything ready the moment the first scene is over, or instead of it.</summary>
	private protected abstract void Begin();

	// ---- From start to end

	protected override void OnEnabled()
	{
		Current = this;
		_ = Run();
	}

	async Task Run()
	{
		try { await Go(); }
		catch ( TaskCanceledException ) { }
		catch ( Exception e ) { Log.Warning( e, $"The mission '{Info?.Title}' can't go on: {e.Message}" ); }
		if ( this.IsValid() ) GameObject.Destroy();
	}

	async Task Go()
	{
		World = RageWorld.Current;
		Host = World.Host;
		(Talk, Guide) = (new( Host ), new( this ));
		Host.Say( $"mission '{Info.Title}' starts" );
		_ = FindTune();
		RageSystem.Cutscene = "";
		Let( false );
		hud.Waiting = $"{Info.Title}\nGetting ready";
		await Dim( 1, 0.5f );
		usual = (RageSystem.Hour, RageSystem.Weather, RageSystem.TimePasses);
		// It's the lead's mission, in his own clothes
		(RageSystem.Controller, RageSystem.Character) = (Host.Ident, "");
		you = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		var read = false;
		for ( var again = false; ; again = true )
		{
			(ending, why) = (Ending.None, null);
			if ( !again )
			{
				// Whatever goes wrong before it, the mission itself can still be played
				try { await Prelude(); }
				catch ( Exception e ) when ( e is not TaskCanceledException )
				{
					Host.Warn( $"what comes before '{Info.Title}' couldn't be shown: {e.Message}" );
					(Shot, RageCutscenePlayer.Held, RageSystem.Cutscene, showing) = (null, false, "", null);
					Clear();
					Let( false );
					await Dim( 1, 0.3f );
				}
			}
			if ( !IsOver )
			{
				hud.Waiting = $"{Info.Title}\nGetting ready";
				await PutPlayer( Start.Place, Start.Heading );
				await BeTheLead();
				if ( !await SetUp() ) { Host.Warn( $"'{Info.Title}' can't be played, as something it needs couldn't be loaded" ); await Dim( 0, 0.5f ); return; }
				if ( !read ) { read = true; RageSystem.Weather = ""; }
				// The first scene is only shown once, however many tries it takes
				if ( again || !await Show( Opening.Scene, Opening.Hour, Begin ) ) Begin();
				Let( true );
				_ = Dim( 0, 1 );
				hud.Title( Words( Info.Label, Info.Title ), 6 );
				Status = "on";
				await Play();
			}
			Talk.Stop();
			Guide.Clear();
			if ( ending != Ending.Failed ) break;

			Host.Say( $"'{Info.Title}' failed: {string.Concat( (why ?? []).Select( x => x.Text ) )}" );
			Status = "failed";
			hud.Clear();
			hud.Print( why, 7 );
			hud.Title( [new( Texts?["MISSION_FAILED"] ?? "MISSION FAILED", 'r' )], 6 );
			await Pause( 2.4f );
			hud.Waiting = null;
			await Dim( 1, 1 );
			Guide.Others.Clear();
			if ( RageLaw.Current is { } law && law.IsValid() ) law.Forget();
			RageLaw.Blind = false;
			Clear();
			(Shot, you) = (null, Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy ));
			// Whoever died is back in a moment
			await Until( () => (you = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy )).IsValid(), 15 );
			Let( false );
			await PutPlayer( Start.Place, Start.Heading );
			Let( true );
			await Dim( 0, 0.8f );
			hud.Help( [new( "Press ", 's' ), new( Button( "reload" ) ?? "Reload", 'h' ), new( $" to try {Info.Title} again.", 's' )], Asks );
			if ( !await Until( () => reloaded, Asks ) ) return;
			hud.Clear();
			hud.Waiting = $"{Info.Title}\nGetting ready";
			Let( false );
			await Dim( 1, 0.4f );
		}
		if ( ending != Ending.Passed ) return;
		Host.Say( $"'{Info.Title}' passed" );
		Status = "passed";
		GiveBack();
		Cheer();
		hud.Title( [new( Texts?["MISSION_PASSED"] ?? Texts?["MISSION_COMPLETE"] ?? "MISSION PASSED", 'y' )], 7 );
		await Dim( 0, 1 );
		await Pause( 6.5f );
	}

	/// <summary>Waits until the player is whoever the game is about.</summary>
	private protected async Task BeTheLead() => await Until( () => RageController.Current is { } lead && lead.IsValid() && lead.Mount == Host.Ident && string.IsNullOrEmpty( lead.Character ), 40 );

	SoundFile tune;

	/// <summary>Reads the music for passing it, so that it's there when that happens. GTA IV has it in its list of sounds and Red Dead Redemption has a recording for each part of its map.</summary>
	async Task FindTune()
	{
		var (host, name) = (Host, Info.Tune);
		if ( name is null ) return;
		var found = host.Game == Core.Graphics.RageGame.GtaIv ? (await host.Sounds.Files( RageHash.Of( name ) )).FirstOrDefault()
			: await RageSoundLoader.Create( await GameTask.RunInThreadAsync( () => host.ReadCutsceneAudio( name ) ), $"{host.Ident}/tunes/{name}.vsnd" );
		if ( found is null ) host.SayOnce( $"there's no '{name}' to play for passing a mission" );
		tune = found;
	}

	/// <summary>Plays it. It goes on after the mission itself is gone.</summary>
	void Cheer()
	{
		if ( tune is null || Sound.PlayFile( tune ) is not { } handle || !handle.IsValid() ) return;
		handle.ListenLocal = true;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = handle.OcclusionEnabled = handle.ReverbEnabled = handle.AirAbsorption = false;
		handle.Volume = 0.8f;
	}

	protected override void OnDisabled()
	{
		if ( Current == this ) (Current, RageLaw.Needed, RageLaw.Blind, RageCutscenePlayer.Held) = (null, false, false, false);
		Talk?.Stop();
		Guide?.Others.Clear();
		Guide?.Clear();
		Shot = null;
		Clear();
		GiveBack();
		if ( showing is not null && RageSystem.Cutscene == showing ) RageSystem.Cutscene = "";
	}

	/// <summary>The time, the weather and the controls are theirs again.</summary>
	void GiveBack()
	{
		if ( usual is { } was ) (RageSystem.Hour, RageSystem.Weather, RageSystem.TimePasses) = was;
		usual = null;
		Let( true );
	}

	/// <summary>Takes away everything the mission put out.</summary>
	private protected void Clear()
	{
		Shot = null;
		foreach ( var one in made )
		{
			if ( !one.IsValid() ) continue;
			one.GetComponent<RageVehicle>()?.Release();
			one.Destroy();
		}
		made.Clear();
		bodies.Clear();
	}

	/// <summary>What's being pressed in this frame, asked for when s&amp;box says it can be.</summary>
	private protected bool Jumped { get; private set; }
	private protected float Pushing { get; private set; }
	bool reloaded;

	protected override void OnUpdate()
	{
		(Jumped, reloaded, Pushing) = (Input.Pressed( "jump" ), Input.Pressed( "reload" ), Input.AnalogMove.x);
		if ( !World.IsValid() || !World.Ready ) { GameObject.Destroy(); return; }
		if ( !RageCutscenePlayer.Showing )
		{
			Talk?.Update( Mouth, ( text, seconds ) => { if ( RageSystem.Subtitles ) hud.Print( [new( text, 's' )], Math.Max( seconds, 1.2f ) ); } );
			if ( RageCutscenePlayer.Progress is { } progress && IsDark ) hud.Waiting = $"{Info.Title}\n{progress}";
		}
		// A scene has the whole screen to itself
		if ( !RageCutscenePlayer.Showing ) hud.Draw( Scene.Camera, wide: Shot is not null && Host.Game == Core.Graphics.RageGame.GtaIv );
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( Shot is not { } shot || Scene.Camera != camera || RageCutscenePlayer.Showing ) return;
		(view.Position, view.Rotation) = (shot.Position, shot.Rotation);
		view.FieldOfView = camera.FovAxis == CameraComponent.Axis.Vertical ? shot.Fov : 2 * MathF.Atan( MathF.Tan( shot.Fov.DegreeToRadian() / 2 ) * Screen.Aspect ).RadianToDegree();
	}

	// ---- What their scripts can do

	private protected GameTexts Texts => Talk?.Texts;
	private protected PlayerController You => you;
	/// <summary>Whether it has been passed or has failed.</summary>
	private protected bool IsOver => ending != Ending.None;
	private protected void Pass() { if ( !IsOver ) ending = Ending.Passed; }

	/// <summary>It can't be passed any more.</summary>
	/// <param name="label">Where the game says why.</param>
	private protected void Fail( string label, string otherwise ) { if ( !IsOver ) (ending, why) = (Ending.Failed, Words( label, otherwise, 'r' )); }

	/// <summary>Where one of the people in a conversation is talking from, or null if they're right here.</summary>
	private protected virtual Vector3? Mouth( int speaker ) => null;

	internal Vector3 There( RVec3 metres ) => ModelFactory.ToVector( Host.Axes.Position( metres ) );
	internal RVec3 Metres( Vector3 place ) => Host.Axes.FromPosition( new( place.x, place.y, place.z ) );

	/// <summary>Waits for the next frame.</summary>
	private protected async Task Frame() => await Task.FrameEnd();
	private protected async Task Pause( float seconds ) { for ( var until = Time.Now + seconds; Time.Now < until; ) await Frame(); }

	/// <summary>Waits for something to be so, but only that long. False if it isn't.</summary>
	private protected async Task<bool> Until( Func<bool> so, float longest )
	{
		for ( var until = RealTime.Now + longest; RealTime.Now < until; await Frame() ) if ( so() ) return true;
		return so();
	}

	/// <summary>What has to be seen to in every frame of <see cref="Till"/>, which includes whatever can go wrong.</summary>
	private protected virtual void Watch() { }

	/// <summary>Goes on until something's so. False if it went wrong or took too long.</summary>
	private protected async Task<bool> Till( Func<bool> done, float longest = float.MaxValue )
	{
		for ( var until = Time.Now + longest; !IsOver; await Frame() )
		{
			if ( !you.IsValid() ) { Fail( null, "You died." ); return false; }
			// Not to be taken for dead
			if ( bodies.Find( x => !x.IsValid() && !x.Ready ) is { } lost ) { Fail( null, $"The game's model '{lost.Named}' couldn't be loaded." ); return false; }
			Watch();
			if ( IsOver ) return false;
			if ( done() ) return true;
			if ( Time.Now >= until ) return false;
		}
		return false;
	}

	/// <summary>Goes on for so many seconds. False if it went wrong.</summary>
	private protected async Task<bool> For( float seconds ) { await Till( () => false, seconds ); return !IsOver; }

	/// <summary>Has a conversation, and goes on once that's over.</summary>
	private protected async Task<bool> Hear( string conversation, float longest = 60 ) { Talk.Say( conversation ); await Till( () => !Talk.Busy, longest ); return !IsOver; }

	/// <summary>Metres between the player and a place, across the ground.</summary>
	private protected float Off( RVec3 place ) => you.IsValid() ? (There( place ) - you.WorldPosition).WithZ( 0 ).Length / RageAxes.InchesPerMetre : float.MaxValue;

	/// <summary>Gives the player a weapon and has them take it out.</summary>
	private protected void Hand( string model )
	{
		if ( Host.Weapons.GetValueOrDefault( model ) is not { } spec ) return;
		var given = RageArms.Give( Host, spec );
		if ( RageController.Current is { Arms: { } arms } ) arms.Choose( given );
	}

	/// <summary>Has the screen go dark, or back.</summary>
	private protected async Task Dim( float dark, float seconds )
	{
		hud.Fade( dark, seconds );
		await Until( () => !hud.Fading, seconds + 2 );
	}

	/// <summary>A text of the game's own, or else what it means.</summary>
	List<Words> Words( string label, string otherwise, char colour = 's' ) => (label is null || Texts?[label] is not { } text ? null : Wording.Read( text, Key )) ?? [new( otherwise, colour )];

	/// <summary>Says what to do.</summary>
	private protected void Print( string label, float seconds, string otherwise ) => hud.Print( Words( label, otherwise ), seconds );
	/// <summary>Explains something in the corner. Nothing if the game's text is about a key that there isn't here.</summary>
	private protected void Help( params (string Text, char Colour)[] words ) => hud.Help( [.. words.Select( x => new Words( x.Text, x.Colour ) )], 8 );
	private protected void Help( string label ) { if ( Texts?[label] is { } text && Wording.Read( text, Key ) is { } words ) hud.Help( words, 8 ); }
	private protected void ClearPrints() => hud.Clear();
	/// <summary>The colours its marks and texts have.</summary>
	private protected static Color Tint( char colour ) => MissionHud.Tint( colour );

	private protected static string Button( string action ) => Input.GetButtonOrigin( action )?.ToUpperInvariant();

	/// <summary>What a button of the game's is called on this keyboard.</summary>
	static string Key( string mark )
	{
		if ( Input.UsingController ) return mark.Contains( "LSTICK" ) || mark.Contains( "VEH_ACCELERATE" ) || mark.Contains( "VEH_BRAKE" ) ? "the left stick" : null;
		if ( mark.Contains( "LSTICK_LEFTRIGHT" ) ) return $"{Button( "left" )} and {Button( "right" )}";
		return mark.Contains( "VEH_ACCELERATE" ) ? Button( "forward" ) : mark.Contains( "VEH_BRAKE" ) ? Button( "backward" ) : null;
	}

	/// <summary>Whether the player has the controls.</summary>
	private protected static void Let( bool free ) => holds = !free;

	/// <summary>Puts out one of the game's people or vehicles, which goes again with the mission.</summary>
	private protected T Spawn<T>( string name, RVec3 at, float heading ) where T : RageBody, new()
	{
		var there = There( at );
		// On whatever's there, if the map has got that far
		var tr = Scene.Trace.Ray( there + Vector3.Up * 40, there - Vector3.Up * 120 ).WithTag( "world" ).Run();
		if ( tr.Hit && !tr.StartedSolid ) there = tr.HitPosition;
		var one = Scene.CreateObject( false );
		one.Name = $"Mission {name}";
		one.Tags.Add( "ragemission" );
		one.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		one.WorldTransform = new Transform( there + (typeof( T ) == typeof( RageVehicle ) ? Vector3.Up * 28 : 0), Rotation.FromYaw( heading ) );
		var body = one.AddComponent<T>();
		(body.Mount, body.Named) = (Host.Ident, name);
		one.Enabled = true;
		made.Add( one );
		bodies.Add( body );
		return body;
	}

	/// <summary>Puts the player somewhere, and waits for there to be something to stand on.</summary>
	private protected async Task<bool> PutPlayer( RVec3 at, float heading )
	{
		if ( !you.IsValid() ) return false;
		if ( you.GetComponentInParent<BaseChair>() is { } chair )
		{
			if ( chair.GetComponentInParent<RageVehicle>() is { } car ) car.Release(); else chair.Eject( you );
			await Frame();
		}
		var travel = RageSystem.Get( Scene );
		// Their scripts say where the ground is, and it's looked for from a little above
		travel.Take( There( at ) + Vector3.Up * 24, heading );
		await Frame();
		return await Until( () => !travel.Travelling, 25 );
	}

	/// <summary>Shows one of the game's cutscenes from beginning to end.</summary>
	/// <param name="after">What to do the moment it's over, while it's still dark.</param>
	/// <param name="before">What there is to see while it gets ready, and that it waits for. False if they'd rather skip all of it.</param>
	/// <param name="during">Called while it's on, with how far through it is.</param>
	/// <returns>False if there was nothing to show, and that wasn't done.</returns>
	private protected async Task<bool> Show( string scene, float hour, Action after, Func<Task<bool>> before = null, Action<float> during = null )
	{
		if ( scene is null || !Host.Cutscenes.Contains( scene, StringComparer.OrdinalIgnoreCase ) ) return false;
		(RageSystem.Hour, RageSystem.TimePasses) = (hour, false);
		RageCutscenePlayer.Held = before is not null;
		RageSystem.Cutscene = showing = $"{Host.Ident}/{scene}";
		Status = "playing a scene";
		if ( !await Until( () => RageCutscenePlayer.Playing( Scene ), 5 ) ) { showing = null; RageCutscenePlayer.Held = false; return false; }
		if ( before is not null )
		{
			var goes = await before();
			if ( !goes )
			{
				(RageSystem.Cutscene, showing) = ("", null);
				await Until( () => !RageCutscenePlayer.Playing( Scene ), 5 );
			}
			RageCutscenePlayer.Held = false;
			if ( !goes ) return false;
		}
		var shown = false;
		// It ends with the screen dark, and light again once whatever's behind it is there
		while ( RageCutscenePlayer.Playing( Scene ) && !(shown && !RageCutscenePlayer.Showing) )
		{
			if ( RageCutscenePlayer.Showing && !shown ) { shown = true; hud.Waiting = null; hud.Fade( 0, 0.01f ); }
			if ( shown ) during?.Invoke( RageCutscenePlayer.Through );
			await Frame();
		}
		if ( !shown ) { showing = null; return false; }
		after();
		await Until( () => !RageCutscenePlayer.Playing( Scene ), 20 );
		showing = null;
		return true;
	}

	/// <summary>A place the scripts have a camera in, with how far it looks up and round, as they have it, and how wide.</summary>
	private protected readonly record struct View( RVec3 Place, float Up, float Way, float Fov );

	/// <summary>Has it all seen from there, or from somewhere in between two of them.</summary>
	private protected void Aim( View from, View to, float share )
	{
		float Mix( float a, float b ) => a + (b - a) * share;
		Shot = (There( from.Place + (to.Place - from.Place) * share ), Rotation.From( -Mix( from.Up, to.Up ).RadianToDegree(), Mix( from.Way, to.Way ).RadianToDegree(), 0 ), Mix( from.Fov, to.Fov ));
	}

	/// <summary>Shows these one after another while a scene gets ready, and the last for as long as that takes.</summary>
	/// <param name="moves">Where the camera goes from and to, and how many seconds that takes.</param>
	/// <param name="least">Seconds it goes on for even if the scene is ready.</param>
	/// <param name="begins">What to do as it begins. If the screen is dark, that's only once everything is there.</param>
	/// <param name="during">Called in every frame, with the seconds since.</param>
	/// <returns>False if somebody has seen enough of it.</returns>
	private protected async Task<bool> Pan( (View From, View To, float Seconds)[] moves, float least, Action begins = null, Action<float> during = null )
	{
		bool Ready() => RageCutscenePlayer.Waits || !RageCutscenePlayer.Playing( Scene );
		Aim( moves[0].From, moves[0].To, 0 );
		if ( IsDark )
		{
			await Until( () => Ready() || Jumped, 150 );
			if ( Jumped ) return false;
			hud.Waiting = null;
			_ = Dim( 0, 1.2f );
		}
		begins?.Invoke();
		for ( var since = 0f; since < least || !Ready(); since += Time.Delta )
		{
			if ( Jumped ) return false;
			var (left, which) = (since, 0);
			while ( which < moves.Length - 1 && left >= moves[which].Seconds ) left -= moves[which++].Seconds;
			Aim( moves[which].From, moves[which].To, Math.Clamp( left / moves[which].Seconds, 0, 1 ) );
			during?.Invoke( since );
			await Frame();
		}
		return true;
	}

	/// <summary>Puts one of the game's models there, only to be looked at. It goes again with the mission. Null if there's no such model.</summary>
	private protected async Task<GameObject> Put( string name, RVec3 at, float heading )
	{
		if ( RageGameMount.ModelPath( Host, name ) is not { } path || await Model.LoadAsync( path ) is not { IsError: false } model || !this.IsValid() ) return null;
		var one = Scene.CreateObject( true );
		one.Name = $"Mission {name}";
		one.Tags.Add( "ragemission" );
		one.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		one.WorldTransform = new Transform( There( at ), Rotation.FromYaw( heading ) );
		one.AddComponent<ModelRenderer>().Model = model;
		made.Add( one );
		return one;
	}

	/// <summary>Whether the player has gone off without somebody. They can go a little way for a while, but not for ever.</summary>
	private protected bool Left( RageBody one, bool with )
	{
		if ( with || !you.IsValid() || !one.IsValid() ) { stayed = Time.Now; return false; }
		var away = you.WorldPosition.Distance( one.WorldPosition ) / RageAxes.InchesPerMetre;
		if ( away <= Far ) stayed = Time.Now;
		return away > TooFar || Time.Now - stayed >= FarFor;
	}
	float stayed = Time.Now;

	/// <summary>Whether somebody is that close to a place, measured along each axis as the game does.</summary>
	private protected bool IsAt( Vector3 place, RVec3 there, float east, float north, float up )
	{
		var off = Metres( place ) - there;
		return MathF.Abs( off.X ) <= east && MathF.Abs( off.Y ) <= north && MathF.Abs( off.Z ) <= up;
	}
}
