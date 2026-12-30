using RageMounts.Core;

namespace RageMounts.Gameplay;

/// <summary>
/// Easy Fare, after the game's script roman5.sco: one of Roman's customers wants to be driven to his lock-up, where the police
/// are waiting for him. It's where the game explains how to get rid of them, in its own words.
/// </summary>
[Title( "Easy Fare" ), Category( "RAGE" ), Icon( "local_taxi" )]
public sealed class EasyFare : CabMission
{
	const string Jermaine = "m_y_streetblk_03", Police = "police", Officer = "m_y_cop";
	static readonly RVec3 Pickup = new( 946.087f, 330.26f, 32.435f ), Waits = new( 937.7001f, 335.4184f, 32.4561f );
	static readonly RVec3 Lockup = new( 962.2993f, -367.0351f, 17.675f ), Door = new( 957.7662f, -371.8246f, 15.543f );
	static readonly RVec3 Garage = new( 1065.238f, -275.883f, 22.464f ), Home = new( 1077.4611f, -293.0624f, 20.3216f );
	const float WaitsHeading = 244;
	/// <summary>Where the two police cars turn up, and which way they face.</summary>
	static readonly (RVec3 Place, float Heading)[] Cars = [(new( 951.5198f, -371.2484f, 15.5424f ), 270), (new( 986.3333f, -389.7054f, 15.786f ), 60)];

	/// <summary>What the script calls each conversation.</summary>
	const string Asks = "R5_GO1", Agrees = "R5_DIRECT", OnTheWay = "R5_CAR1", LooksInside = "R5_LOCK1", RunsBack = "R5_LOCK2", Chased = "R5_WANT", After = "R5_CAR3", Thanks = "R5_FIX";

	private protected override (string, string, string, string, string) Says => ("INT4_CR", "INT4_MF2", "INT4_MF", "INT4_MF3", "INT4_MF4");
	private protected override string Who => "Jermaine";
	private protected override (RVec3 Place, float Heading) Start => (new( 810.9634f, -259.9856f, 14.3377f ), 145);
	private protected override (string Scene, float Hour) Opening => ("Rom5_a", 11);

	private protected override async Task<bool> SetUp()
	{
		RageLaw.Needed = true;
		Mate = null;
		var texts = Texts is null ? Talk.Load( ["MAIN", "ROMAN5", "R5AUD"], [Asks, Agrees, OnTheWay, LooksInside, RunsBack, Chased, After, Thanks], ["NIKO", "JERMAINE"] ) : Task.CompletedTask;
		var world = World;
		var roads = GameTask.RunInThreadAsync( () => { Guide.Read( world ); return true; } );
		if ( !await PutCab() ) return false;
		await texts;
		await roads;
		await Pause( 0.8f );
		return true;
	}

	private protected override void Begin() => (RageSystem.Hour, RageSystem.TimePasses) = (11, true);

	private protected override async Task Play()
	{
		// He's only there once the street he waits in is
		if ( !await Take( Pickup, 'y', "INT4_26", "Drive to Rotterdam Hill and meet Roman's customer.", () =>
		{
			if ( Mate is null && Off( Waits ) < 70 ) { Mate = Spawn<RagePerson>( Jermaine, Waits, WaitsHeading ); (Mate.Idles, Mate.Health, Mate.Spared) = (false, 200, 0.3f); }
		} ) ) return;
		if ( Mate is null ) { Mate = Spawn<RagePerson>( Jermaine, Waits, WaitsHeading ); Mate.Idles = false; }
		if ( !await Till( () => Mate.Ready, 30 ) && IsOver || !await PickUp() ) return;
		if ( !await Hear( Asks ) || !await Hear( Agrees ) ) return;

		if ( !await Take( Lockup, 'y', "INT4_01", "Take Jermaine to Masterson Street.", Chat( OnTheWay ) ) ) return;
		if ( !await Ambush() || !await Escape() ) return;

		if ( !await Take( Garage, 'y', "INT4_B6", "You have lost your wanted level, take Jermaine to Gibson Street.", Chat( After, 7 ) ) ) return;
		Talk.Stop();
		Let( false );
		if ( !await Hear( Thanks ) ) return;
		SetDown( Home );
		await For( 2.4f );
		Let( true );
		Pass();
	}

	/// <summary>He has a look at his lock-up, and comes back faster than he went.</summary>
	async Task<bool> Ambush()
	{
		Status = "at the lock-up";
		Talk.Stop();
		Let( false );
		if ( !await Hear( LooksInside ) ) return false;
		SetDown( Door );
		Help( "VL2_10" );
		if ( !await For( 3.6f ) ) return false;
		// They come round the corner from both ends of the street
		if ( RageLaw.Current is { Ready: true } law ) foreach ( var (place, heading) in Cars ) law.Bring( Police, [Officer, Officer], 2, There( place ), heading );
		if ( !await For( 1.2f ) || !Mate.IsValid() ) return false;
		Mate.Send( null );
		if ( !await PickUp() ) return false;
		Talk.Say( RunsBack );
		Help( "VL2_28" );
		if ( RageLaw.Current is StarLaw { Ready: true } police ) police.Stars = 2;
		Let( true );
		return true;
	}

	/// <summary>Gets away from the police, while the game says how that's done.</summary>
	async Task<bool> Escape()
	{
		Status = "getting away";
		if ( RageLaw.Current is not StarLaw { Wanted: true } ) return true;
		var (step, since, talked, told) = (0, Time.Now, false, false);
		string[] explains = ["VL2_29", "VL2_30", "VL2_31"];
		if ( !await Till( () =>
		{
			if ( Both ) Guide.Clear(); else Guide.At( Driving ? Mate.GameObject : Car.GameObject, Tint( 'b' ) );
			Lead();
			if ( step < explains.Length && Time.Now - since > 9 ) { Help( explains[step++] ); since = Time.Now; }
			if ( !Talk.Busy )
			{
				if ( !told ) { told = true; Print( "INT4_02", 7.5f, "Lose your wanted level." ); }
				else if ( !talked && step > 0 ) { talked = true; Talk.Say( Chased ); }
			}
			return RageLaw.Current is not { Wanted: true };
		} ) ) return false;
		Talk.Stop();
		Help( "VL2_EVADE" );
		Status = "on";
		return true;
	}
}
