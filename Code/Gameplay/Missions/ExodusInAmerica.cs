using RageMounts.Core;
using RageMounts.Core.Missions;

namespace RageMounts.Gameplay;

/// <summary>
/// Exodus in America, after Red Dead Redemption's script intro01: how Marston is taken off the ship at Blackwater and put on
/// the train to Armadillo, and has somebody waiting for him in the saloon there. Jake, who's been hired for it, then rides
/// ahead of him to Fort Mercer, and has something to say about most things on the way.
/// </summary>
[Title( "Exodus in America" ), Category( "RAGE" ), Icon( "landscape" )]
public sealed class ExodusInAmerica : RageMission
{
	const string Companion = "anc_jake";
	/// <summary>Where the script has everybody, with the way they look.</summary>
	static readonly (RVec3 Place, float Heading) You1 = (new( -2168.982f, 16.9f, 2596.703f ), -210.774f), Jake1 = (new( -2169.528f, 16.9f, 2598.747f ), -224.604f), Hitched = (new( -2159.783f, 16.358f, 2608.148f ), 28.503f), His = (new( -2162.2f, 16.368f, 2608.313f ), -5.75f);
	/// <summary>Where he goes to get on his horse, where he waits for them within sight of the fort, where he goes from there, and the fort's gate.</summary>
	static readonly RVec3 AtHorses = new( -2163.777f, 16.214f, 2608.544f ), AboveFort = new( -2610.28f, 71.29f, 3361.24f ), Leaving = new( -2560, 71, 3320 ), Gateway = new( -2639.019f, 67.215f, 3407.012f );
	/// <summary>Metres that he lets them fall behind before he slows down, and before he stops for them, and that they can get ahead.</summary>
	const float Behind = 22, FarBehind = 48, Ahead = 52;

	// ---- Before it

	/// <summary>Where they're put down off the train, the saloon with how far its walls are from the middle, and the middle of where they can go before that.</summary>
	static readonly (RVec3 Place, float Heading) Station = (new( -2208.91f, 16.506f, 2605.41f ), 259.75f), Engine = (new( 651.88f, 77.957f, 1318.641f ), 186.49f);
	static readonly RVec3 Saloon = new( -2165.902f, 16.565f, 2593.829f ), AtDoor = new( -2171.5f, 16.874f, 2600.8f ), Town = new( -2182, 16.31f, 2607.4f );
	/// <summary>What the scripts show between the scenes, in the order they do: the ship coming in, the docks with their crane, and the train.</summary>
	static readonly (View, View, float)[] Ship = [(new( new( 917.558f, 81.946f, 1347.476f ), 0.042f, 0.901f, 47.307f ), new( new( 916.031f, 82.456f, 1328.127f ), 0.055f, 1.001f, 47.307f ), 6.5f)],
		Docks = [(new( new( 810.891f, 79.815f, 1285.717f ), 0.304f, -0.328f, 47.382f ), new( new( 811.541f, 79.893f, 1285.677f ), 0.313f, -0.41f, 47.382f ), 3),
			(new( new( 826.103f, 84.972f, 1285.981f ), -0.555f, 1.113f, 39.461f ), new( new( 824.939f, 84.407f, 1285.706f ), -0.492f, 1.798f, 39.461f ), 7.5f)],
		Train = [(new( new( 655.994f, 79.766f, 1326.426f ), 0.042f, 0.675f, 55.284f ), new( new( 655.51f, 79.757f, 1327.081f ), 0.196f, 1.004f, 55.284f ), 4),
			(new( new( 659.737f, 85.238f, 1282.028f ), -0.107f, 2.809f, 49.16f ), new( new( 657.508f, 87.625f, 1282.128f ), -0.005f, 2.747f, 49.16f ), 8.5f)];
	/// <summary>What the train is made of, from the front.</summary>
	static readonly string[] Cars = ["steamer01x", "woodcar01x", "passenger01x", "baggage01x", "boxcar01x", "boxcar02x", "caboose01x"];

	// ---- The mission

	const string Mounts = "Intro01_mount", Leaves = "Intro01_leave";
	/// <summary>What they talk about on the way, in the script's order: 1 is Jake, and 0 is Marston.</summary>
	static readonly string[] Banter = ["Intro01_longbanter_v1", "Intro01_ride_V1", "Intro01_ride_V2", "Intro01_shortbanter_V1", "Intro01_shortbanter_V2", "Intro01_shortbanter_V3", "Intro01_shortbanter_V4", "Intro01_shortbanter_V5", "Intro01_shortbanter_V6"];

	/// <summary>Each conversation the way the script puts it together.</summary>
	static readonly (string Name, (int Speaker, string Line)[] Lines)[] Said =
	[
		(Mounts, [(1, "Intro01_mount_01")]), (Leaves, [(1, "Intro01_leave_01")]),
		(Banter[0], [(1, "_AA"), (0, "_AB"), (1, "_AC1"), (1, "_AC2"), (0, "_AD"), (1, "_AE1"), (1, "_AE2"), (0, "_AF"), (1, "_AG1"), (1, "_AG2"), (1, "SFX_PAUSE_1200"), (1, "_AH"), (0, "_AI"), (1, "_AJ1"), (1, "_AJ2"), (1, "_AJ3"), (0, "_AK")]),
		(Banter[1], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (0, "_AD")]),
		(Banter[2], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (0, "_AD"), (1, "_AE")]),
		(Banter[3], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (1, "_AD"), (0, "_AE")]),
		(Banter[4], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (0, "_AD")]),
		(Banter[5], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (0, "_AD")]),
		(Banter[6], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (0, "_AD")]),
		(Banter[7], [(1, "_AA"), (0, "_AB"), (1, "_AC1"), (1, "_AC2"), (1, "_AD"), (0, "_AE"), (1, "_AF")]),
		(Banter[8], [(1, "_AA"), (0, "_AB"), (1, "_AC"), (0, "_AD"), (1, "_AE")]),
		("Intro01_FarBehind_01", [(1, "Intro01_FarBehind_01")]), ("Intro01_FarBehind_02", [(1, "Intro01_FarBehind_02")]), ("Intro01_FarBehind_03", [(1, "Intro01_FarBehind_03")]),
		("Intro01_FarAhead_01", [(1, "Intro01_FarAhead_01")]), ("Intro01_FarAhead_02", [(1, "Intro01_FarAhead_02")]), ("Intro01_FarAhead_03", [(1, "Intro01_FarAhead_03")]),
		("Intro01_ComesBack_01", [(1, "Intro01_ComesBack_01")]), ("Intro01_ComesBack_02", [(1, "Intro01_ComesBack_02")]), ("Intro01_ComesBack_03", [(1, "Intro01_ComesBack_03")])
	];

	RageAnimal horse, his;
	RagePerson jake;
	Pilot leads;
	/// <summary>Whether he has gone his own way, and whether they've yet to meet him.</summary>
	bool left, alone;

	private protected override (RVec3 Place, float Heading) Start => You1;
	private protected override (string Scene, float Hour) Opening => ("intro_01", 18);
	private protected override Vector3? Mouth( int speaker ) => speaker == 1 && jake.IsValid() ? jake.WorldPosition + Vector3.Up * (jake.Chair is null ? 64 : 90) : null;
	bool Mounted => You.IsValid() && horse.IsValid() && Foe.Seat( You.GameObject ) == horse;

	Task Read() => Texts is null ? Talk.Load( ["intro01", "global"], [.. Said.Select( x => (x.Name, x.Lines.Select( l => (l.Speaker, l.Line.StartsWith( '_' ) ? x.Name + l.Line : l.Line) ).ToArray()) )], "intro01" ) : Task.CompletedTask;

	/// <summary>
	/// The three scenes that the game begins with, which one song goes on through, and what they have to do themselves until
	/// the one that begins the mission: walk from the station to the saloon.
	/// </summary>
	private protected override async Task Prelude()
	{
		alone = true;
		try
		{
			Status = "arriving in America";
			var texts = Read();
			// So that they're there once the last of it is over
			await PutPlayer( Station.Place, Station.Heading );
			await BeTheLead();
			Score.Kept = true;
			await Score.Fetch( Host, Core.Cutscenes.CutsceneScore.Opening, 0 );
			Score.Stop( await Arrive() ? 5 : 0.5f );
			if ( Shot is not null )
			{
				// They were still looking at something else, so the station isn't there yet
				await Dim( 1, 0.3f );
				Shot = null;
				await PutPlayer( Station.Place, Station.Heading );
			}
			await texts;
			await Meet();
		}
		finally { (Score.Kept, alone, Shot) = (false, false, null); Score.Stop( 2 ); }
	}

	/// <summary>Shows the scenes. Whoever skips one of them has skipped them all, as in the game.</summary>
	/// <returns>False if somebody did that.</returns>
	async Task<bool> Arrive()
	{
		void Next( (View From, View To, float)[] moves ) { if ( RageCutscenePlayer.Skipped ) Shot = null; else Aim( moves[0].From, moves[0].To, 0 ); }
		const float morning = 10, evening = 17;
		if ( !await Show( "intro_sequence_1", morning, () => Next( Docks ), () => Pan( Ship, Core.Cutscenes.CutsceneScore.Ship, () => Score.Begin() ) ) || RageCutscenePlayer.Skipped ) return false;
		var train = Couple();
		if ( !await Show( "intro_sequence_2", morning, () => Next( Train ), () => Pan( Docks, Core.Cutscenes.CutsceneScore.Docks ) ) || RageCutscenePlayer.Skipped ) return false;
		var cars = await train;
		var way = There( Engine.Place + new RVec3( -MathF.Sin( Engine.Heading.DegreeToRadian() ), 0, -MathF.Cos( Engine.Heading.DegreeToRadian() ) ) ) - There( Engine.Place );
		var stood = cars.Select( x => x.WorldPosition ).ToArray();
		var stayed = await Show( "intro_sequence_3", morning, () => (Shot, RageSystem.Hour) = (null, evening), () => Pan( Train, Core.Cutscenes.CutsceneScore.Train, during: since =>
		{
			// It pulls away
			const float from = 1, to = 10, faster = 1.25f;
			var gained = Math.Min( since, (to - from) / faster );
			var gone = from * gained + faster / 2 * gained * gained + to * (since - gained);
			for ( var i = 0; i < stood.Length; i++ ) if ( cars[i].IsValid() ) cars[i].WorldPosition = stood[i] + way * gone;
		} ), through => RageSystem.Hour = morning + (evening - morning) * through ) && !RageCutscenePlayer.Skipped;
		foreach ( var car in cars ) if ( car.IsValid() ) car.Destroy();
		return stayed;
	}

	/// <summary>Puts the train together where the script has it, each car right behind the one before.</summary>
	async Task<List<GameObject>> Couple()
	{
		const float gap = 0.5f * RageAxes.InchesPerMetre;
		var cars = new List<GameObject>();
		var behind = 0f;
		foreach ( var name in Cars )
		{
			if ( await Put( name, Engine.Place, Engine.Heading ) is not { } car ) continue;
			var box = car.GetComponent<ModelRenderer>().Model.Bounds;
			// The script puts the middle of the engine there
			if ( cars.Count > 0 ) behind += box.Maxs.x + gap;
			car.WorldPosition -= car.WorldRotation.Forward * behind;
			behind -= box.Mins.x;
			cars.Add( car );
		}
		if ( cars.Count < Cars.Length ) Host.SayOnce( $"the train has {cars.Count} of its {Cars.Length} cars" );
		return cars;
	}

	/// <summary>They have the town to themselves, but somebody's waiting.</summary>
	async Task Meet()
	{
		const float warned = 45, tooFar = 90;
		(RageSystem.Hour, RageSystem.TimePasses) = (17, true);
		Let( true );
		await Dim( 0, 1 );
		Status = "meeting Jake at the saloon";
		Print( "INTRO01_OBJ00", 7.5f, "Do not leave your contact waiting, join him at the Saloon." );
		var told = false;
		if ( !await Till( () =>
		{
			Guide.To( AtDoor, Tint( 'y' ) );
			Guide.Update( You.WorldPosition, 0 );
			var away = Off( Town );
			if ( away > tooFar ) Fail( "INTRO01_OBJ00_FAIL", "You left your contact waiting." );
			else if ( away > warned != told ) { told = !told; if ( told ) Print( "INTRO01_OBJ00_RETURN", 7.5f, "Return to the Saloon." ); }
			return IsAt( You.WorldPosition, Saloon, 8.4f, 3.1f, 8.9f );
		} ) ) return;
		Guide.Clear();
		ClearPrints();
		Let( false );
		await Dim( 1, 0.8f );
	}

	private protected override void Begin() => (RageSystem.Hour, RageSystem.TimePasses) = (18, true);

	private protected override async Task<bool> SetUp()
	{
		left = false;
		var texts = Read();
		var world = World;
		var roads = GameTask.RunInThreadAsync( () => { Guide.Read( world ); return true; } );
		// Two that don't look the same, out of those the game has people ride
		var horses = Host.Models.Keys.Where( x => x.StartsWith( "horsestandard", StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x, StringComparer.Ordinal ).ToArray();
		if ( horses.Length == 0 || !Host.Models.ContainsKey( Companion ) ) return false;
		horse = Spawn<RageAnimal>( horses[0], Hitched.Place, Hitched.Heading );
		his = Spawn<RageAnimal>( horses[Math.Min( 1, horses.Length - 1 )], His.Place, His.Heading );
		jake = Spawn<RagePerson>( Companion, Jake1.Place, Jake1.Heading );
		(jake.Idles, jake.Health, jake.Spared) = (false, 200, 0.3f);
		if ( !await Until( () => horse.Ready && his.Ready && jake.Ready && his.Rideable, 60 ) ) return false;
		(horse.Health, his.Health) = (600, 600);
		(horse.Stays, his.Stays) = (true, true);
		leads = new Pilot( his );
		await texts;
		await roads;
		await Pause( 0.8f );
		return true;
	}

	private protected override void Watch()
	{
		if ( alone ) return;
		if ( !left && (!jake.IsValid() || jake.Dead) ) { Fail( "INTRO01_COMPANION_DEAD", "You killed Jake." ); return; }
		if ( !horse.IsValid() || horse.Dead || !left && (!his.IsValid() || his.Dead) ) { Fail( "INTRO01_HORSE_DEAD", "Your horse is dead." ); return; }
		if ( Left( left ? horse : jake, left && Mounted ) ) Fail( left ? "INTRO01_ABANDONED_HORSE" : null, left ? "You left your horse." : "You left Jake behind." );
	}

	private protected override async Task Play()
	{
		// He goes ahead to where they've tied up
		Status = "following Jake to the horses";
		Print( "INTRO01_OBJ02", 7.5f, "Follow Jake to the horses." );
		var walks = Time.Now + 1;
		if ( !await Till( () =>
		{
			Point( jake.GameObject );
			if ( Time.Now > walks && !jake.Boards && jake.Chair is null )
			{
				if ( Off( Metres( jake.WorldPosition ) ) > 14 ) { jake.Send( null ); return false; }
				if ( (There( AtHorses ) - jake.WorldPosition).WithZ( 0 ).Length > 60 ) { if ( !jake.Sent ) jake.Send( There( AtHorses ) ); }
				else { jake.Send( null ); jake.GetOn( his ); }
			}
			return jake.Chair is not null || Mounted;
		} ) ) return;

		Talk.Say( Mounts );
		Status = "getting on";
		if ( !await Till( () => { Point( horse.GameObject ); return !Talk.Busy || Mounted; } ) ) return;
		Print( "INTRO01_OBJ03", 7.5f, "Mount your horse." );
		if ( !await Till( () =>
		{
			Point( Mounted ? his.GameObject : horse.GameObject );
			if ( jake.Chair is null && !jake.Boards ) jake.GetOn( his );
			return Mounted && jake.Chair is not null;
		} ) ) return;

		Status = "riding to Fort Mercer";
		Print( "INTRO01_OBJ04", 7.5f, "Accompany Jake to Fort Mercer." );
		if ( Button( "run" ) is { } spur ) Help( ("Hold ", 's'), (spur, 'h'), (" to have your horse gallop. Tap it twice to spur it on.", 's') );
		var (began, last, next, nags, off, strays) = (Time.Now, Time.Now, 0, 0, 0f, false);
		var told = true;
		if ( !await Till( () =>
		{
			var there = There( AboveFort );
			var apart = his.WorldPosition.Distance( horse.WorldPosition ) / RageAxes.InchesPerMetre;
			if ( !Mounted )
			{
				Point( horse.GameObject );
				if ( told && (off += Time.Delta) > 1 ) { told = false; Talk.Hold(); Print( "INTRO01_RETURN_TO_HORSE", 7.5f, "Return to your horse." ); }
				Ride( AboveFort, 0 );
				return false;
			}
			if ( !told ) { told = true; Print( "INTRO01_OBJ04", 7.5f, "Accompany Jake to Fort Mercer." ); }
			off = 0;
			Point( his.GameObject );

			// He keeps an eye on them: slower when they fall behind, and faster if they'd rather race him there
			var ahead = horse.WorldPosition.Distance( there ) < his.WorldPosition.Distance( there ) - 4 * RageAxes.InchesPerMetre;
			var hurry = ahead ? 11 : apart > FarBehind ? 0 : apart > Behind ? 3.2f : MathX.Lerp( 9.5f, 6, Math.Clamp( (apart - 6) / 12, 0, 1 ) );
			// Not on the way out of town
			if ( Off( His.Place ) < 60 && !ahead ) hurry = Math.Min( hurry, 4 );
			Ride( AboveFort, Time.Now - began < 1.5f ? 0 : hurry );
			var strayed = apart > (ahead ? Ahead : FarBehind);
			if ( strayed && (!strays || Time.Now - last > 14) )
			{
				(strays, last) = (true, Time.Now);
				Talk.Hold();
				Talk.Say( $"Intro01_{(ahead ? "FarAhead" : "FarBehind")}_0{1 + nags++ % 3}" );
			}
			else if ( strays && apart < Behind ) { strays = false; Talk.Hold(); Talk.Say( $"Intro01_ComesBack_0{1 + nags % 3}" ); }
			else if ( !strays && !Talk.Busy && Time.Now - last > (next == 0 ? 8 : 5) )
			{
				if ( next <= Banter.Length ) Talk.Say( next == 0 ? Leaves : Banter[next - 1] );
				next++;
				last = Time.Now;
			}
			else if ( Talk.Busy && !strays ) last = Time.Now;
			return his.WorldPosition.Distance( there ) < 7 * RageAxes.InchesPerMetre;
		} ) ) return;

		// He's as far as he'll go
		Status = "stopping at the fort";
		Print( "INTRO01_STOP_NEXT_TO_JAKE", 7.5f, "Stop your horse next to Jake." );
		if ( !await Till( () => { Point( his.GameObject ); Ride( AboveFort, 0 ); return You.WorldPosition.Distance( his.WorldPosition ) < 9 * RageAxes.InchesPerMetre && (!Mounted || horse.Speed < 60); } ) ) return;
		Talk.Stop();
		// Some editions number the scenes differently. Identify the confrontation by cast.
		var host = Host;
		var bill = await GameTask.RunInThreadAsync( () =>
		{
			foreach ( var name in host.Cutscenes.Where( x => x.StartsWith( "intro01_", StringComparison.OrdinalIgnoreCase ) || x.StartsWith( "intro_01_", StringComparison.OrdinalIgnoreCase ) ).OrderByDescending( x => x == "intro01_cs03" ) )
			{
				var description = host.ReadCutscene( name );
				if ( description is not null && description.Sections.SelectMany( x => x.Actors ).Any( x => x.Model?.Contains( "firstoldfriend", StringComparison.OrdinalIgnoreCase ) == true || x.Model?.Contains( "williamson", StringComparison.OrdinalIgnoreCase ) == true ) ) return name;
			}
			return "intro01_cs03";
		} );
		if ( !this.IsValid() ) return;
		if ( !bill.Equals( "intro01_cs02", StringComparison.OrdinalIgnoreCase ) && Host.Cutscenes.Contains( "intro01_cs02", StringComparer.OrdinalIgnoreCase ) )
		{
			Let( false );
			await Dim( 1, 0.8f );
			await Show( "intro01_cs02", 19, () => { } );
			await Dim( 0, 0.5f );
			Let( true );
		}
		left = true;
		Status = "going up to the fort";
		Print( "INTRO01_OBJ06", 7.5f, "Approach Fort Mercer." );
		if ( !await Till( () =>
		{
			Guide.To( Gateway, Tint( 'y' ) );
			Guide.Update( You.WorldPosition, 0 );
			if ( his.IsValid() && !his.Dead ) Ride( Leaving, 5 );
			return Off( Gateway ) < 7;
		} ) ) return;
		Guide.Clear();
		Let( false );
		await Dim( 1, 0.8f );
		if ( !await Show( bill, 19, () => { } ) ) host.Warn( $"Fort Mercer scene '{bill}' could not be played" );
		Let( true );
		Pass();
	}

	/// <summary>Has the map and the mark over them show one of them.</summary>
	void Point( GameObject what )
	{
		Guide.At( what, Tint( 'b' ) );
		Guide.Update( You.IsValid() ? You.WorldPosition : what.WorldPosition, Mounted ? horse.WorldRotation.Forward : 0 );
	}

	/// <summary>Has Jake ride there, no faster than that in metres a second.</summary>
	void Ride( RVec3 to, float fast )
	{
		if ( !his.IsValid() || !his.Rider.IsValid() ) return;
		if ( fast <= 0 ) { his.Told = (his.Motion.Yaw, 0); return; }
		(leads.To, leads.Top, leads.Stop) = (There( to ), fast, 3);
		leads.Update( Time.Delta );
	}
}
