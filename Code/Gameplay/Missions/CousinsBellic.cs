using RageMounts.Core;

namespace RageMounts.Gameplay;

/// <summary>
/// The Cousins Bellic, GTA IV's first mission. It follows the game's own script for it, roman1.sco: the places, the times, what's
/// said when and what can go wrong are the ones from there. After the scene at the docks Niko is at the wheel of Roman's cab,
/// with Roman beside him, and drives them to the apartment. Everything written or said is read from the player's own copy.
/// </summary>
[Title( "The Cousins Bellic" ), Category( "RAGE" ), Icon( "local_taxi" )]
public sealed class CousinsBellic : RageMission
{
	const string Cab = "rom", Roman = "ig_roman";
	/// <summary>What the script paints it: black, with nothing else on it.</summary>
	const string Black = "0,0,1";
	const float CabHeading = 338;
	static readonly RVec3 CabAt = new( 757.0331f, -215.885f, 4.6191f );
	static readonly RVec3 Home = new( 903.045f, -504.248f, 16.358f );
	static readonly RVec3 Depot = new( 814.3076f, -258.4709f, 22.0634f );
	/// <summary>In the apartment, where the last scene leaves them.</summary>
	static readonly RVec3 Room = new( 891.4139f, -499.3775f, 18.416f );
	const float RoomHeading = 65;

	/// <summary>The camera that watches them arrive, which goes from the first to the second in twenty seconds.</summary>
	static readonly (RVec3 Place, float Up) High = (new( 919.4166f, -485.7049f, 20.7403f ), -7.2865f), Low = (new( 919.8483f, -485.3047f, 16.1378f ), 3.1413f);
	const float LooksTo = 132.8657f, Zoom = 35, Sinks = 20;

	/// <summary>What the script calls each conversation: the way there, along the way, passing his cab office, being left alone, off again, and arriving.</summary>
	const string Directions = "R1_DIR", OnTheWay = "R1_B1AV1B", CabOffice = "R1_DEPOT", ComeBack = "R1_BACK", OffAgain = "R1_GO", Arriving = "R1_SAFE";

	RageVehicle cab;
	RagePerson roman;

	private protected override (RVec3 Place, float Heading) Start => (new( 758.4702f, -216.8504f, 4.8188f ), CabHeading);
	private protected override (string Scene, float Hour) Opening => ("intro", 5.25f);

	bool Aboard => You.IsValid() && cab.IsValid() && cab.Wheel?.Chair is { } chair && chair.IsValid() && chair.GetOccupant() == You;
	bool Both => Aboard && roman.IsValid() && roman.Chair.IsValid();

	private protected override async Task<bool> SetUp()
	{
		var texts = Texts is null ? Talk.Load( ["MAIN", "ROMAN1", "R1AUD"], [Directions, OnTheWay, CabOffice, ComeBack, OffAgain, Arriving], ["NIKO", "ROMAN"] ) : Task.CompletedTask;
		var world = World;
		var roads = GameTask.RunInThreadAsync( () => { Guide.Read( world ); return true; } );
		cab = Spawn<RageVehicle>( Cab, CabAt, CabHeading );
		cab.Paint = Black;
		// The script makes it a strong one
		cab.Health = 1600;
		roman = Spawn<RagePerson>( Roman, CabAt, CabHeading );
		(roman.Idles, roman.Health) = (false, 200);
		if ( !await Until( () => !cab.IsValid() || !roman.IsValid() || cab.Ready && roman.Ready, 60 ) || !cab.IsValid() || !roman.IsValid() ) return false;
		cab.Fill( cab.Seats.FirstOrDefault( x => !x.Driver && !x.Rear ) ?? cab.Seats.Last(), roman );
		// The scene brings a cab and a Roman of its own
		Hide( true );
		await texts;
		await roads;
		// It settles on its wheels
		await Pause( 0.8f );
		return true;
	}

	void Hide( bool hidden )
	{
		foreach ( var one in new[] { cab.GameObject, roman.GameObject, roman.Renderer.GameObject } )
			if ( hidden ) one.Tags.Add( Clearing.Offstage ); else one.Tags.Remove( Clearing.Offstage );
	}

	private protected override void Begin()
	{
		Hide( false );
		cab.Lit = true;
		cab.Board( You );
		// Before dawn, and it gets light on the way
		(RageSystem.Hour, RageSystem.TimePasses) = (4.5f, true);
	}

	/// <summary>Whether they're in it now, as far as the texts and the map know.</summary>
	bool riding;
	/// <summary>Whether they've been told where to go since, and to come back.</summary>
	bool told, called;
	/// <summary>Whether the conversation was cut short by getting out, and whether it began at all.</summary>
	bool cut, begun;
	/// <summary>Coming up to the cab office, he stops talking about anything else.</summary>
	bool near, passed, after;
	/// <summary>How far the explanations have got.</summary>
	int step;
	/// <summary>The script's two clocks, as when each was last set to nothing.</summary>
	float clockA, clockB;
	float A => Time.Now - clockA;
	float B => Time.Now - clockB;

	private protected override async Task Play()
	{
		(riding, told, called, cut, begun, near, passed, after, step) = (false, true, false, false, false, false, false, false, 0);
		clockA = clockB = Time.Now;
		(rolled, sided, jammed) = (0, 0, 0);
		// They're put in it in this frame or the next
		await Until( () => Aboard, 3 );
		while ( !IsOver )
		{
			Check();
			if ( IsOver ) return;
			WatchDoor();
			if ( Both && IsAt( cab.WorldPosition, Home, Close, Close, 4 ) && Upright > 0.95f ) break;
			PassOffice();
			Explain();
			if ( Aboard ) Guide.Update( cab.WorldPosition, cab.WorldRotation.Forward );
			else Guide.Update( You.IsValid() ? You.WorldPosition : 0, 0 );
			await Frame();
		}
		if ( !IsOver ) await Arrive();
	}

	// ---- On the way

	/// <summary>Getting in and out, with what's on the map and what he has to say about that.</summary>
	void WatchDoor()
	{
		if ( Aboard )
		{
			if ( !riding )
			{
				Guide.To( Home, Tint( 'y' ) );
				if ( !told ) Talk.Say( OffAgain );
				(riding, called, clockB) = (true, false, Time.Now);
			}
			if ( !cut || Talk.Busy || B < 0.2f ) return;
			if ( !told ) { TellWhere(); return; }
			if ( B < 3 ) return;
			if ( begun ) Talk.Resume( OnTheWay );
			cut = false;
			return;
		}
		if ( riding )
		{
			if ( Talk.Is( OnTheWay ) ) Talk.Hold();
			ClearPrints();
			Guide.At( cab.GameObject, Tint( 'b' ) );
			Talk.Say( ComeBack );
			(cut, riding, told, called, clockB) = (true, false, false, false, Time.Now);
		}
		else if ( !called && !Talk.Is( ComeBack ) && B > 0.5f )
		{
			Print( "GODTEXT3", 7.5f, "Get back in the cab." );
			(called, clockB) = (true, Time.Now);
		}
	}

	void TellWhere()
	{
		Print( "GODTEXT2", 7.5f, "Take Roman home." );
		(told, clockB) = (true, Time.Now);
	}

	/// <summary>He has something to say about his cab office, and goes on with the rest after it.</summary>
	void PassOffice()
	{
		if ( !Both ) return;
		if ( !passed )
		{
			if ( IsAt( cab.WorldPosition, Depot, 30, 20, 10 ) )
			{
				if ( !near ) { if ( Talk.Is( OnTheWay ) ) Talk.Hold(); near = true; }
				else if ( !Talk.Busy ) { Talk.Say( CabOffice ); (passed, clockB) = (true, Time.Now); }
			}
			else if ( near && !Talk.Busy ) { if ( begun ) Talk.Resume( OnTheWay ); near = false; }
		}
		else if ( !after && B > 7.5f && !Talk.Busy ) { if ( begun ) Talk.Resume( OnTheWay ); after = true; }
	}

	/// <summary>Where to, how to drive, and what's on the map. After the first of that they get to talking.</summary>
	void Explain()
	{
		if ( !Both ) return;
		void Next() => (step, clockA) = (step + 1, Time.Now);
		switch ( step )
		{
			case 0 when A >= 1.7f: Talk.Say( Directions ); clockB = Time.Now; Next(); break;
			case 1 when A >= 0.5f && !Talk.Busy: TellWhere(); Next(); break;
			case 2 when A >= 3: Help( "HELP4" ); Next(); break;
			case 3 when A >= 9: Help( "HELP1" ); Next(); break;
			case 4 when A >= 9: if ( RageSystem.Minimap ) { Help( "HELP6" ); Guide.RouteFlashes = true; } Next(); break;
			case 5 when A >= 9: if ( RageSystem.Minimap ) { Help( "HELP2" ); (Guide.RouteFlashes, Guide.MarkFlashes) = (false, true); } Next(); break;
			case 6 when A >= 9: Guide.MarkFlashes = false; Next(); break;
		}
		if ( begun || cut || step <= 3 || Talk.Busy ) return;
		Talk.Say( OnTheWay );
		begun = true;
	}

	// ---- What can go wrong

	/// <summary>Seconds that it's been on its roof, on its side, or not going anywhere however much they try.</summary>
	float rolled, sided, jammed;
	float Upright => cab.IsValid() ? cab.WorldRotation.Up.z : 1;

	void Check()
	{
		if ( !You.IsValid() ) { Fail( null, "You died." ); return; }
		if ( !roman.IsValid() || roman.Dead ) { Fail( "FAIL1", "Roman died." ); return; }
		if ( !cab.IsValid() || cab.Wrecked ) { Fail( "FAIL2", "The cab is wrecked." ); return; }
		if ( Left( cab, Aboard ) ) { Fail( "FAIL4", "You left Roman behind." ); return; }
		rolled = Upright < -0.5f ? rolled + Time.Delta : 0;
		sided = Upright < 0.35f ? sided + Time.Delta : 0;
		jammed = Aboard && MathF.Abs( Pushing ) > 0.3f && MathF.Abs( cab.Speed ) < 12 ? jammed + Time.Delta : 0;
		if ( rolled > 5 || sided > 40 || jammed > 60 ) Fail( "FAIL3", "The cab can't get out of there." );
	}

	// ---- Arriving

	private protected override Vector3? Mouth( int speaker ) => Aboard && Shot is null ? null
		: speaker == 1 && roman.IsValid() ? roman.WorldPosition + Vector3.Up * 50 : null;

	async Task Arrive()
	{
		Guide.Clear();
		ClearPrints();
		Let( false );
		Talk.Stop();
		Status = "arriving";
		var began = Time.Now;
		var skipped = false;
		// Watches until something's done, or somebody has seen enough
		async Task<bool> Watch( Func<bool> done, float longest )
		{
			for ( var until = Time.Now + longest; Time.Now < until && !done(); await Frame() )
			{
				Look( Time.Now - began );
				if ( Jumped && Time.Now - began > 0.5f ) skipped = true;
				if ( skipped ) return false;
			}
			return true;
		}
		if ( await Watch( () => false, 0.9f ) )
		{
			Talk.Say( Arriving );
			if ( await Watch( () => !Talk.Busy, 25 ) && await Watch( () => false, 0.4f ) )
			{
				if ( cab.IsValid() && You.IsValid() && Aboard ) cab.Wheel.Chair.Eject( You );
				if ( cab.IsValid() && roman.IsValid() ) cab.LetOut( cab.Seats.First( x => x.Rider == roman ) );
				await Watch( () => false, 1.5f );
			}
		}
		var dark = Dim( 1, skipped ? 0.5f : 1 );
		while ( !dark.IsCompleted ) { Look( Time.Now - began ); await Frame(); }
		Talk.Stop();
		ClearPrints();
		// The last scene is in the apartment, so that's where they are when it's over
		if ( You.IsValid() ) await PutPlayer( Room, RoomHeading );
		Clear();
		await Show( "Rom1_b", 5, () => { } );
		Pass();
	}

	/// <summary>Has the camera where it is so many seconds after they've arrived.</summary>
	void Look( float since )
	{
		var share = Math.Clamp( since / Sinks, 0, 1 );
		share = share * share * (3 - 2 * share);
		var up = High.Up + (Low.Up - High.Up) * share;
		Shot = (There( High.Place + (Low.Place - High.Place) * share ), Rotation.From( -up, LooksTo, 0 ), Zoom);
	}
}
