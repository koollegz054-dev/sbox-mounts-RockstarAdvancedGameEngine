using RageMounts.Core;
using RageMounts.Core.Weapons;

namespace RageMounts.Gameplay;

/// <summary>
/// Jamaican Heat, after the game's script roman6.sco: Little Jacob needs a lift to a meeting, and somebody to keep an eye on it
/// from up on the scaffolding with the gun he brings along. The others have come to do more than talk.
/// </summary>
[Title( "Jamaican Heat" ), Category( "RAGE" ), Icon( "local_taxi" )]
public sealed class JamaicanHeat : CabMission
{
	const string Jacob = "ig_liljacob", Leader = "m_m_gjam_hi_01", Heavy = "m_y_gjam_lo_01", Gun = "w_glock";
	/// <summary>Outside the Homebrew Café.</summary>
	static readonly RVec3 Waits = new( 976.9584f, -74.5885f, 24 );
	static readonly RVec3 Schottler = new( 1311.597f, 93.3199f, 34.121f ), Lookout = new( 1303.1174f, 76.8981f, 38.8475f ), Meeting = new( 1306.1605f, 55.8705f, 33.7244f ), Passage = new( 1305.1797f, 63.9357f, 33.7317f );
	static readonly RVec3 Cafe = new( 1482.9558f, 50.5106f, 24.4291f );
	/// <summary>Where each of them comes from and goes to.</summary>
	static readonly (string Name, RVec3 From, RVec3 To)[] Others =
	[
		(Leader, new( 1307.7396f, 77.5892f, 34 ), new( 1303.5359f, 63.9387f, 32.6944f )), (Heavy, new( 1307.8387f, 79.036f, 34 ), new( 1306.5f, 63.6404f, 32.79f )),
		(Heavy, new( 1307.8491f, 80.4579f, 34 ), new( 1305.9156f, 68.2798f, 33.2674f ))
	];
	/// <summary>One more of them, who's on the same level as they are.</summary>
	static readonly (RVec3 From, RVec3 To) Last = (new( 1314.4858f, 70.3636f, 40.93f ), new( 1311.3738f, 71.2825f, 40.2861f ));

	const string OnTheWay = "R6_BANT1V1", Arrives = "R6_ARR", Meets = "R6_MEET1", Above = "R6_ABOVE", Back = "R6_BACK", Home = "R6_BANT2V1", Thanks = "R6_END", Greets = "R6_GREET";

	private protected override (string, string, string, string, string) Says => ("ROM6_21", "ROM6_18", null, null, "ROM6_18");
	private protected override string Who => "Little Jacob";
	private protected override bool AnyCar => true;
	private protected override (RVec3 Place, float Heading) Start => (new( 812.336f, -260.3792f, 14.3379f ), 13);
	private protected override (string Scene, float Hour) Opening => ("rom6_a", 15);

	private protected override async Task<bool> SetUp()
	{
		Mate = null;
		var texts = Texts is null ? Talk.Load( ["MAIN", "ROMAN6", "R6AUD"], [OnTheWay, Arrives, Meets, Above, Back, Home, Thanks, Greets], ["NIKO", "JACOB"] ) : Task.CompletedTask;
		var world = World;
		var roads = GameTask.RunInThreadAsync( () => { Guide.Read( world ); return true; } );
		if ( !await PutCab() ) return false;
		await texts;
		await roads;
		await Pause( 0.8f );
		return true;
	}

	private protected override void Begin() => (RageSystem.Hour, RageSystem.TimePasses) = (15, true);

	private protected override async Task Play()
	{
		if ( !await Take( Waits, 'b', "ROM6_01", "Go and pick up Little Jacob.", () =>
		{
			if ( Mate is null && Off( Waits ) < 70 ) { Mate = Spawn<RagePerson>( Jacob, Waits, 90 ); (Mate.Idles, Mate.Health, Mate.Spared) = (false, 400, 0.14f); }
		}, 13 ) ) return;
		if ( Mate is null ) { Mate = Spawn<RagePerson>( Jacob, Waits, 90 ); (Mate.Idles, Mate.Health, Mate.Spared) = (false, 400, 0.14f); }
		if ( !await Till( () => Mate.Ready, 30 ) && IsOver || !await PickUp() ) return;

		if ( !await Take( Schottler, 'y', "ROM6_11", "Go to Schottler.", Chat( OnTheWay ) ) ) return;
		if ( !await Post() || !await Fight() ) return;

		Status = "on the way back";
		Mate.Send( null );
		// He follows them to whatever they came in
		Print( "ROM6_02", 7.5f, "Get Little Jacob back to the cafe." );
		if ( !await Till( () => { Guide.At( Car.GameObject, Tint( 'b' ) ); Lead(); Follow(); return Driving; } ) || !await PickUp() ) return;
		if ( !await Take( Cafe, 'y', "ROM6_02", "Get Little Jacob back to the cafe.", Chat( Home ) ) ) return;
		Talk.Stop();
		Let( false );
		if ( !await Hear( Thanks ) ) return;
		SetDown( Cafe + new RVec3( 3, 6, 0 ) );
		await For( 2 );
		Let( true );
		Pass();
	}

	/// <summary>Jacob goes to his meeting, and they climb up to where they can see it.</summary>
	async Task<bool> Post()
	{
		Status = "on the lookout";
		Talk.Stop();
		Let( false );
		if ( !await Hear( Arrives ) ) return false;
		SetDown( Passage );
		Hand( Gun );
		Help( "ROM6_19" );
		if ( !await For( 1.2f ) ) return false;
		Let( true );
		Print( "ROM6_10", 7.5f, "Go to the lookout spot." );
		var (began, helped, met) = (Time.Now, 0, false);
		return await Till( () =>
		{
			Guide.To( Lookout, Tint( 'y' ) );
			Lead();
			if ( !met && !Mate.Sent && Mate.Chair is null ) { met = true; Mate.Send( There( Meeting ) ); }
			if ( Time.Now - began > 8 && helped == 0 ) { helped++; Help( "ROM6_17" ); }
			if ( Time.Now - began > 17 && helped == 1 ) { helped++; Help( "ROM6_22" ); }
			return IsAt( You.WorldPosition, Lookout, 1.8f, 1.8f, 1.8f );
		} );
	}

	readonly List<RagePerson> enemies = [];

	/// <summary>They come, say what they've come for, and go for him.</summary>
	async Task<bool> Fight()
	{
		Status = "keeping Jacob alive";
		RageLaw.Blind = true;
		Guide.Clear();
		ClearPrints();
		enemies.Clear();
		Print( "ROM6_03", 7.5f, "Wait for Little Jacob to get into position." );
		if ( Mate.WorldPosition.Distance( There( Meeting ) ) > 120 ) Mate.Send( There( Meeting ), 2 );
		foreach ( var (name, from, _) in Others ) Put( name, from );
		if ( !await Till( () => enemies.All( x => !x.IsValid() || x.Ready ), 30 ) && IsOver ) return false;
		for ( var i = 0; i < Others.Length; i++ ) if ( enemies[i].IsValid() ) enemies[i].Send( There( Others[i].To ) );
		await Till( () => enemies.Any( x => x.Fight is not null ) || enemies.All( x => !x.Sent ), 12 );
		if ( IsOver ) return false;
		if ( enemies.All( x => x.Fight is null ) ) { Talk.Say( Meets ); await Till( () => !Talk.Busy || enemies.Any( x => x.Fight is not null ), 20 ); }
		if ( IsOver ) return false;
		foreach ( var one in enemies ) Set( one, Mate.GameObject );
		if ( enemies.FirstOrDefault( x => x.IsValid() && !x.Dead ) is { } nearest ) Mate.Hate( nearest.GameObject, Host.Weapons.GetValueOrDefault( Gun ) ).Skill = 0.25f;
		Help( "ROM6_7" );
		var late = false;
		if ( !await Till( () =>
		{
			Guide.Update( You.WorldPosition, 0 );
			var left = enemies.Count( x => x.IsValid() && !x.Dead );
			// He goes for whoever is left
			if ( Mate.Fight is { Foe: null } his && enemies.FirstOrDefault( x => x.IsValid() && !x.Dead ) is { } next ) his.Foe = next.GameObject;
			if ( !late && left <= 1 )
			{
				late = true;
				var one = Put( Heavy, Last.From );
				Talk.Say( Above );
				Help( "ROM6_09" );
				_ = Arm( one );
				return false;
			}
			return left == 0;
		} ) ) return false;
		RageLaw.Blind = false;
		if ( Mate.Fight is not null ) Mate.Forgive();
		Mate.Idles = false;
		await Hear( Back, 12 );
		Help( "ROM6_25" );
		return !IsOver;

		async Task Arm( RagePerson one )
		{
			if ( await Until( () => !one.IsValid() || one.Ready, 20 ) && one.IsValid() && You.IsValid() ) Set( one, You.GameObject );
		}
	}

	RagePerson Put( string name, RVec3 at )
	{
		var one = Spawn<RagePerson>( name, at, 202 );
		(one.Idles, one.Health) = (false, 130);
		enemies.Add( one );
		Guide.Others.Add( (one.GameObject, Tint( 'r' )) );
		return one;
	}

	void Set( RagePerson one, GameObject on )
	{
		if ( !one.IsValid() || one.Dead ) return;
		var fight = one.Hate( on, Host.Weapons.GetValueOrDefault( Gun ) );
		(fight.Foe, fight.Skill, fight.Reach, fight.Tires) = (on, 0.2f, 45, float.MaxValue);
	}

	/// <summary>Stays close to them on the way back to the car.</summary>
	void Follow()
	{
		if ( !Mate.IsValid() || Mate.Chair is not null || Mate.Boards ) return;
		var away = Mate.WorldPosition.Distance( You.WorldPosition );
		Mate.Send( away > 160 ? You.WorldPosition : null, away > 400 ? 3 : 1 );
	}
}
