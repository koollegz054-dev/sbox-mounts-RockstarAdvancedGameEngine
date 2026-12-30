using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// How the law works in Red Dead Redemption: every crime has a price, and it's added to the one on somebody's head once the law
/// knows of it. That takes a lawman who saw it, or a witness who gets to one, and a witness can be stopped or paid to forget
/// it. Lawmen shoot on sight, but somebody they've lost sight of for long enough isn't being hunted any more. What they owe
/// stays, and brings bounty hunters, until it's paid off or they've been to jail for it.
/// </summary>
public sealed class BountyLaw : RageLaw
{
	/// <summary>One kind of crime, by the game's own list: where its texts have it, what that says, and what it costs.</summary>
	readonly record struct Crime( string Label, string Title, int Price );

	static readonly Crime
		Assault = new( "CRM_ASSLT", "Assault", 20 ), AssaultLaw = new( "CRM_ASSLT_LAW", "Assaulting a Lawman", 20 ),
		Murder = new( "CRM_MURDR", "Murder", 40 ), MurderLaw = new( "CRM_MURDR_LAW", "Murder of a Lawman", 50 ),
		HurtHorse = new( "CRM_ASSLT_HORSE", "Animal Cruelty", 5 ), KillHorse = new( "CRM_MURDR_HORSE", "Killing a Horse", 20 ), KillCow = new( "CRM_MURDR_COW", "Killing Cattle", 20 ), KillAnimal = new( "CRM_MURDR_ANI", "Killing an Animal", 5 ),
		TakeHorse = new( "CRM_STEAL_HORSE", "Horse Theft", 20 ), TakeWagon = new( "CRM_STEAL_CAR", "Vehicle Theft", 20 ),
		Threat = new( "CRM_THREAT_LAW", "Threatening a Lawman", 5 ), Wrecking = new( "CRM_PRPDEST_CAR", "Destroying Property", 10 );

	/// <summary>Seconds that nobody knows of a crime before it's forgotten, that lawmen need to notice they've lost somebody, and that the same crime against the same person counts as one.</summary>
	const float Forgotten = 15, Notice = 5, Once = 30;
	/// <summary>How much on their head has a posse come instead of whoever's on duty.</summary>
	const int Posse = 150;

	/// <summary>In dollars. It's for as long as the game runs, wherever they go.</summary>
	internal static int Bounty { get; set; }

	sealed class Report { public Crime What; public RageBody Victim; public Vector3 Place; public float Age; }
	/// <summary>What the law hasn't heard about yet.</summary>
	readonly List<Report> open = [];
	/// <summary>Whoever is on the way to tell them, for how long, and where that is.</summary>
	RagePerson teller;
	float telling;
	Vector3 office;

	bool wanted;
	string crime;
	float shown, next, hunters = 240, giving, unseen, since;
	/// <summary>Whether any of them have got here yet.</summary>
	bool arrived;
	/// <summary>How many of them are still to come.</summary>
	int reserves;
	Func<RVec3, Crowd> populace;

	internal override bool Wanted => wanted;
	private protected override Intent Orders => giving > 1.2f ? Intent.Arrest : Intent.Attack;
	private protected override float Skill => Math.Clamp( 0.3f + Bounty / 2000f, 0.3f, 0.7f );
	private protected override Color Badge => new( 0.86f, 0.2f, 0.14f );
	private protected override (string, string, Color) Caught => ("BUSTED", "ARRESTED", new Color( 0.74f, 0.16f, 0.12f ));
	private protected override (RVec3 Place, float Heading)[] Jails { get; } =
	[
		(new( -2085.44f, 16.96f, 2603.18f ), 116.3f), (new( -823.85f, 93.78f, 2428.42f ), -13.7f), (new( 763.83f, 79.45f, 1235.2f ), 90), (new( -718.18f, 63.26f, 3288.94f ), 0)
	];

	/// <summary>Seconds they have to stay out of sight, which is longer the more they owe, and short once nobody's left to look for them.</summary>
	float Hides => !Men.Any() && reserves <= 0 ? 10 : Math.Clamp( 22 + Math.Max( 0, Bounty - 70 ) / 13.043f, 22, 45 );

	internal override string Status => wanted ? $"wanted for ${Bounty}, {(Seen || unseen < Notice ? "they know where you are" : "they've lost you")}"
		: teller.IsValid() ? "a witness is on the way to the law" : Bounty > 0 ? $"${Bounty} on your head" : "";

	private protected override async Task Learn( RageGameMount host )
	{
		populace = await GameTask.RunInThreadAsync( () => host.Try( "who lives where", () => { host.ReadWorld(); return host.ReadPopulace(); } ) );
	}

	private protected override void Note( Deed deed, Vector3 place, RageBody victim )
	{
		var law = victim is RagePerson { Temper: Temper.Law };
		// Nobody minds what happens to outlaws, or to something wild
		if ( victim is RagePerson { Temper: Temper.Gang } || victim is RageAnimal { Rideable: false } beast && !beast.Named.Contains( "cow" ) && !beast.Named.Contains( "dog" ) ) return;
		Crime? found = deed switch
		{
			Deed.Kill => law ? MurderLaw : Murder,
			Deed.Hit or Deed.Wound or Deed.RunOver => law ? AssaultLaw : Assault,
			Deed.Menace when law => Threat,
			Deed.StealCar => TakeWagon, Deed.StealHorse => TakeHorse, Deed.WreckCar => Wrecking,
			Deed.HurtAnimal => HurtHorse,
			Deed.KillAnimal => victim is RageAnimal { Rideable: true } ? KillHorse : victim?.Named.Contains( "cow" ) == true ? KillCow : KillAnimal,
			_ => null
		};
		if ( found is not { } what ) return;
		// Hurting somebody goes on until it's murder, and only that counts then
		if ( what == Murder || what == MurderLaw ) open.RemoveAll( x => x.Victim == victim );
		if ( open.Any( x => x.What == what && (x.Victim == victim || what == Assault && x.Age < 3) ) || done.Any( x => x.What == what && x.Victim == victim && Time.Now - x.At < Once ) ) return;
		open.Add( new Report { What = what, Victim = victim, Place = place } );
		var officer = law && victim is RagePerson { Dead: false } hurt ? hurt : Seen ? Men.FirstOrDefault() : Officer( place, 60 );
		if ( officer is not null )
		{
			Hear();
			Enlist( officer, 1 );
			return;
		}
		if ( teller.IsValid() || wanted && unseen < Notice ) return;
		if ( Witness( place, 40, deed is Deed.Kill or Deed.Wound ? 22 : 7 ) is { } who && who.Chair is null ) Send( who );
	}
	readonly List<(Crime What, RageBody Victim, float At)> done = [];

	/// <summary>The law knows of everything there is to know now.</summary>
	void Hear()
	{
		if ( open.Count == 0 ) return;
		foreach ( var x in open ) { Bounty += x.What.Price; done.Add( (x.What, x.Victim, Time.Now) ); }
		done.RemoveAll( x => Time.Now - x.At > Once );
		var worst = open.MaxBy( x => x.What.Price ).What;
		crime = Texts?[worst.Label] is { Length: > 0 } called ? Core.Missions.Wording.Plain( called ) : worst.Title;
		var place = open[^1].Place;
		open.Clear();
		Hunt( place );
	}

	void Hunt( Vector3 place )
	{
		if ( !wanted )
		{
			(wanted, arrived, since) = (true, false, 0);
			Mourn();
			reserves = Bounty < Posse ? 3 : Bounty < 1700 ? 4 : Bounty < 3700 ? 7 : Bounty < 5000 ? 10 : Bounty < 7000 ? 13 : 16;
			(next, Known) = (1, place);
		}
		unseen = 0;
	}

	/// <summary>Owes that much from now on.</summary>
	internal void Owe( int dollars )
	{
		Bounty = Math.Max( 0, dollars );
		if ( Bounty == 0 ) { Forget(); return; }
		crime = null;
		if ( You.IsValid() ) Hunt( You.WorldPosition );
	}

	internal override void Forget()
	{
		Bounty = 0;
		Lose();
		open.Clear();
		Stop();
	}

	/// <summary>They've lost track of them for now.</summary>
	void Lose()
	{
		(wanted, reserves, unseen, giving) = (false, 0, 0, 0);
		hunters = Game.Random.Float( 200, 420 );
	}

	// ---- Witnesses

	/// <summary>Has somebody go and tell.</summary>
	void Send( RagePerson who )
	{
		(teller, telling) = (who, 0);
		who.Resolved = true;
		who.Say( Topic.Help, true );
		// To whoever of them is closest, or else down the road to somebody who'll pass it on
		var near = Scene.GetAllComponents<RagePerson>().Where( x => x.Ready && !x.Dead && x.Temper == Temper.Law ).OrderBy( x => x.WorldPosition.Distance( who.WorldPosition ) ).FirstOrDefault();
		var away = (who.WorldPosition - You.WorldPosition).WithZ( 0 ).Normal;
		office = near.IsValid() && near.WorldPosition.Distance( who.WorldPosition ) < 160 * Inch ? near.WorldPosition
			: World.Streets.Around( who.WorldPosition, 45, 95 ).Select( x => x.Place ).OrderByDescending( x => Vector3.Dot( (x - who.WorldPosition).WithZ( 0 ).Normal, away ) ).FirstOrDefault( who.WorldPosition + away * 70 * Inch );
	}

	void Stop()
	{
		if ( teller.IsValid() ) { teller.Resolved = false; teller.Send( null ); }
		teller = null;
	}

	/// <summary>Whether somebody's on the way to tell on the player, who could be talked out of it.</summary>
	internal bool IsTelling( RagePerson who ) => who.IsValid() && teller == who;

	/// <summary>Pays them to forget what they saw.</summary>
	internal void Bribe()
	{
		teller?.Say( Topic.Goodbye, true );
		open.Clear();
		Stop();
	}

	void Follow( float delta )
	{
		if ( !teller.IsValid() || teller.Dead || teller.Down || teller.Chair is not null ) { Stop(); return; }
		telling += delta;
		if ( Wanted && unseen < 1 ) { Stop(); return; }
		var here = teller.WorldPosition;
		if ( here.Distance( office ) < 4 * Inch || telling > 45 || telling > 12 && here.Distance( You.WorldPosition ) > 110 * Inch )
		{
			Stop();
			Hear();
			return;
		}
		if ( !teller.Sent ) teller.Send( office, 3 );
		if ( (int)(RealTime.Now * 4) % 2 == 0 ) { var (e, n) = MapSheet.Flat( here ); RageMinimap.Others.Add( new( e, n, new Color( 1, 0.82f, 0.3f ) ) ); }
	}

	// ---- Every frame

	private protected override void Think( float delta )
	{
		foreach ( var x in open ) x.Age += delta;
		if ( teller is not null ) Follow( delta );
		else open.RemoveAll( x => x.Age > Forgotten );
		shown = Math.Clamp( shown + delta * (wanted ? 4 : -0.7f), 0, 1 );
		if ( !wanted )
		{
			// Word gets around
			if ( Bounty >= 60 && (hunters -= delta) <= 0 && !Host.IsLived( Host.Axes.FromPosition( new( You.WorldPosition.x, You.WorldPosition.y, You.WorldPosition.z ) ) ) ) { crime = null; Hunt( You.WorldPosition ); }
			return;
		}
		since += delta;
		arrived |= Seen || since > 40 || Men.Any( x => x.Ready && x.WorldPosition.Distance( You.WorldPosition ) < 70 * Inch );
		// They aren't lost to anybody who isn't here yet, and who's told where to go
		unseen = Seen ? 0 : arrived ? unseen + delta : Math.Min( unseen + delta, Notice * 0.9f );
		if ( !arrived ) Known = You.WorldPosition;
		// Standing still with nothing in their hands, they give themselves up
		var arms = RageController.Current.IsValid() ? RageController.Current.Arms : null;
		giving = arms is { Armed: false } && Foe.Seat( You.GameObject ) is null && Foe.Velocity( You.GameObject ).Length < 12 && Seen ? giving + delta : Math.Max( 0, giving - delta * 3 );
		if ( unseen > Notice + Hides ) { Lose(); return; }

		var nearest = Men.Where( x => x.Ready ).OrderBy( x => x.WorldPosition.Distance( You.WorldPosition ) ).FirstOrDefault();
		var (e, n) = MapSheet.Flat( nearest.IsValid() && nearest.WorldPosition.Distance( You.WorldPosition ) < 200 * Inch ? nearest.WorldPosition : Known );
		RageMinimap.Zone = (e, n, nearest.IsValid() ? 112 : 50, unseen > Notice ? new Color( 0.1f, 0.1f, 0.1f, 0.5f ) : new Color( 0.64f, 0.22f, 0.26f, 0.5f ));
		if ( (next -= delta) <= 0 ) Dispatch();
	}

	void Dispatch()
	{
		next = 1.2f;
		var most = Host.LowMemory ? 3 : 5;
		if ( reserves <= 0 || Men.Count() + patrols.Count( x => !x.Aboard ) >= most ) return;
		var here = Host.Axes.FromPosition( new( You.WorldPosition.x, You.WorldPosition.y, You.WorldPosition.z ) );
		var crowd = populace?.Invoke( here );
		var mexico = crowd is { Walkers: { Count: > 0 } walkers } && walkers.Sum( x => x.Name.StartsWith( "amb_mh" ) || x.Name.StartsWith( "amb_fh" ) ? x.Share : -x.Share ) > 0;
		var modern = World.Map.Places.Any( x => x.Name.Contains( "Blackwater", StringComparison.OrdinalIgnoreCase ) && (x.Position - here).LengthSquared < 500 * 500 );
		var kind = mexico ? Bounty < Posse ? "law_mexcorruptofficial" : "arm_hispanic" : modern ? "misc_policeman" : Bounty >= 1700 && reserves % 2 == 0 ? "law_caucasianmarshall" : Bounty < Posse ? "law_caucasiansheriff" : "law_caucasiantownposse";
		// Only a few faces at a time, as each has to be read first
		var faces = Host.Models.Keys.Where( x => x.StartsWith( kind, StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x, StringComparer.Ordinal ).Take( 2 ).ToArray();
		if ( faces.Length == 0 ) { reserves = 0; return; }
		var horses = crowd?.Ridden.Select( x => x.Name ).Where( x => !Host.Shelf.Failed( x ) ).ToArray() ?? [];
		var horse = horses.FirstOrDefault( x => Host.Shelf.Ready( x ) is not null ) ?? horses.FirstOrDefault();
		// In town they come running, and anywhere else they ride
		var town = Host.IsLived( here );
		if ( Send( town || horse is null ? null : horse, true, [faces[reserves % faces.Length]], Bounty >= Posse ? 2 : 1, town ? 40 : 60, town ? 85 : 130 ) ) reserves--;
	}

	private protected override void Draw( CameraComponent camera ) =>
		LawHud.Bounty( camera, "WANTED", crime, Bounty, wanted && unseen > Notice ? 1 - (unseen - Notice) / Hides : null, shown );
}
