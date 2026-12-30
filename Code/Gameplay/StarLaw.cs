using RageMounts.Core;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// How Liberty City's police want somebody: from one to six stars. The first star only gets them arrested, and from the second
/// on they're shot at. The police look for them in a circle around where they were last seen, which gets wider with every star,
/// and once they've left it and nobody has seen them for a while they're forgotten.
/// </summary>
public sealed class StarLaw : RageLaw
{
	/// <summary>Metres from the middle of that circle to its edge for each star, as the game has them.</summary>
	static readonly float[] Radius = [0, 145, 227.5f, 300, 430, 650, 850];
	/// <summary>How much trouble it takes for each star.</summary>
	static readonly float[] Trouble = [0, 40, 200, 420, 850, 1700, 3000];
	/// <summary>How many of them are after somebody at once, on foot and in cars.</summary>
	static readonly int[] Officers = [0, 2, 4, 6, 8, 9, 10], Cars = [0, 1, 2, 3, 3, 4, 4];

	int stars;
	float trouble, clear, next = 1, flash, shown, told, tip = 3;
	/// <summary>A passer-by who's on the phone to the police, how much longer that takes, and what it'll add.</summary>
	(RagePerson Who, float Left, float Much)? call;
	Vector3 middle;
	readonly Dictionary<Deed, float> last = [];

	/// <summary>From nothing to six.</summary>
	internal int Stars
	{
		get => stars;
		set
		{
			value = Math.Clamp( value, 0, 6 );
			if ( value == stars ) return;
			if ( value > stars ) flash = 2.4f;
			stars = value;
			trouble = value == 0 ? 0 : Math.Max( trouble, Trouble[value] );
			if ( value < 6 ) trouble = Math.Min( trouble, Trouble[value + 1] - 1 );
			(clear, call) = (0, null);
			if ( You.IsValid() ) Known = middle = You.WorldPosition;
			next = Math.Min( next, 1.5f );
			if ( value == 0 ) Mourn();
		}
	}

	internal override bool Wanted => stars > 0;
	/// <summary>Whether they've got away from the circle, and only have to stay out of sight.</summary>
	bool Outside => stars > 0 && !Seen && You.WorldPosition.WithZ( 0 ).Distance( middle.WithZ( 0 ) ) > Radius[stars] * Inch;
	private protected override Intent Orders => stars == 1 ? Intent.Arrest : Intent.Attack;
	private protected override float Skill => 0.22f + stars * 0.1f;
	private protected override Color Badge => (int)(RealTime.Now * 3) % 2 == 0 ? new Color( 0.35f, 0.5f, 1 ) : new Color( 1, 0.3f, 0.28f );
	private protected override (string, string, Color) Caught => ("BUSTED", "BUSTED", new Color( 0.45f, 0.62f, 0.92f ));
	/// <summary>In front of every police station, as the game's own script has them.</summary>
	private protected override (RVec3 Place, float Heading)[] Jails { get; } =
	[
		(new( 896.84f, -355.57f, 16.64f ), 317.9f), (new( 1232.19f, 517.29f, 27.57f ), 176.1f), (new( 2172.3f, 449.19f, 5.08f ), 271.4f), (new( 991.07f, 1877.5f, 22.89f ), 25.9f),
		(new( 435.26f, 1594.45f, 15.33f ), 9.2f), (new( 85.57f, 1189.13f, 13.76f ), 203.2f), (new( -416.84f, 1102.4f, 10.72f ), 201.7f), (new( 48.42f, 679.95f, 13.66f ), 88.6f),
		(new( -416.18f, 278.28f, 10.95f ), 200.6f), (new( 224.55f, -215.17f, 9.74f ), 205.2f), (new( -378.14f, -263.87f, 10.04f ), 245), (new( -924.12f, 1265.74f, 23.57f ), 137.2f),
		(new( -1716.64f, 276.69f, 21.2f ), 250), (new( -1223.24f, -233.32f, 2.03f ), 308.3f)
	];

	internal override string Status => stars == 0 ? call is null ? "" : "somebody is calling the police" : $"{stars} {(stars == 1 ? "star" : "stars")}, {(Seen ? "they can see you" : Outside ? "nearly lost them" : "they're looking for you")}";

	private protected override async Task Learn( RageGameMount host )
	{
		Wail = RageHash.Of( "SIRENS_COP_SIREN_LOOP" );
		await host.Sounds.Fetch( [Wail] );
	}

	/// <summary>How much trouble something is, and how often it counts while it goes on.</summary>
	static (float Much, float Again) Of( Deed deed, bool law ) => deed switch
	{
		Deed.Fire => (22, 3), Deed.Menace => (law ? 40 : 8, 4), Deed.Hit => (law ? 60 : 16, 1), Deed.Wound => (law ? 95 : 45, 0.4f), Deed.Kill => (law ? 165 : 70, 0),
		Deed.RunOver => (law ? 60 : 24, 0.8f), Deed.StealCar => (law ? 80 : 42, 0), Deed.WreckCar => (law ? 120 : 65, 0), _ => (0, 0)
	};

	private protected override void Note( Deed deed, Vector3 place, RageBody victim )
	{
		var law = victim is RagePerson { Temper: Temper.Law } || victim?.Named is { } name && name.StartsWith( "pol", StringComparison.OrdinalIgnoreCase );
		var (much, again) = Of( deed, law );
		if ( much <= 0 || last.TryGetValue( deed, out var at ) && Time.Now - at < again ) return;
		last[deed] = Time.Now;
		var loud = deed is Deed.Fire or Deed.Wound or Deed.Kill or Deed.WreckCar;
		// Whatever happens to one of their own they all know of
		var officer = law && victim is RagePerson { Dead: false } hurt ? hurt : Seen ? Men.FirstOrDefault() : Officer( place, loud ? 60 : 35 );
		if ( officer is not null || law && stars > 0 )
		{
			Add( much );
			if ( officer is not null && stars > 0 ) Enlist( officer, stars );
			return;
		}
		if ( stars > 0 ) { if ( loud && Unseen < 20 ) Known = You.WorldPosition; trouble = Math.Min( trouble + much * 0.5f, Trouble[Math.Min( 6, stars + 1 )] - 1 ); return; }
		// Somebody might call them. A shot alone, or a scuffle, isn't worth it to anybody.
		trouble = Math.Min( trouble + much, 400 );
		if ( call is not null || trouble < Trouble[1] || Witness( place, loud ? 45 : 25, loud ? 25 : 6 ) is not { } who ) return;
		call = (who, Game.Random.Float( 5, 10 ), trouble);
	}

	void Add( float much )
	{
		trouble += much;
		var now = Array.FindLastIndex( Trouble, x => trouble >= x );
		if ( now > stars ) { var had = trouble; Stars = now; trouble = Math.Max( trouble, had ); }
	}

	internal override void Forget() => (Stars, trouble, call) = (0, 0, null);

	private protected override void Think( float delta )
	{
		flash -= delta;
		next -= delta;
		shown = Math.Clamp( shown + delta * (stars > 0 ? 4 : -0.8f), 0, 1 );
		if ( stars == 0 )
		{
			trouble = Math.Max( 0, trouble - delta * 1.5f );
			if ( call is not { } on ) return;
			if ( !on.Who.IsValid() || on.Who.Dead || on.Who.Down ) { call = null; return; }
			call = (on.Who, on.Left - delta, on.Much);
			if ( on.Left > 0 ) return;
			call = null;
			trouble = Math.Max( trouble, on.Much );
			// What a passer-by has to say about it isn't worth more than two
			Stars = trouble >= Trouble[2] ? 2 : 1;
			return;
		}
		if ( Seen ) (middle, clear) = (You.WorldPosition, 0);
		else if ( Outside ) clear += delta; else clear = Math.Max( 0, clear - delta );
		if ( clear > 4 + stars * 2.5f ) { Forget(); return; }
		// Somebody's always telling them which way they went, for as long as it's somewhere they're looking
		if ( !Seen && !Outside && (tip -= delta) <= 0 )
		{
			tip = 6.5f - stars * 0.6f;
			Known = You.WorldPosition + Vector3.Random.WithZ( 0 ) * 40 * Inch;
		}
		var (e, n) = MapSheet.Flat( middle );
		var blue = (int)(RealTime.Now * 2.5f) % 2 == 0;
		RageMinimap.Zone = (e, n, Radius[stars], Outside ? new Color( 0.6f, 0.6f, 0.6f, 0.22f ) : blue ? new Color( 0.2f, 0.36f, 1, 0.34f ) : new Color( 1, 0.16f, 0.14f, 0.34f ));
		if ( next <= 0 ) Dispatch();
		// They let everybody know once in a while
		if ( (told -= delta) <= 0 && Seen ) { told = Game.Random.Float( 9, 16 ); Men.OrderBy( _ => Game.Random.Float() ).FirstOrDefault()?.Say( stars == 1 ? Core.Audio.Topic.Arrest : Core.Audio.Topic.Chase ); }
	}

	void Dispatch()
	{
		next = 2.5f;
		var here = Men.Count();
		var most = Host.LowMemory ? Math.Min( 4, Officers[stars] ) : Officers[stars];
		if ( here >= most || patrols.Count( x => x.Car.IsValid() && !x.Car.Wrecked && !x.Out ) >= Cars[stars] || patrols.Count( x => x.Ride.IsValid() ) > 6 ) return;
		// Each star brings somebody new, and the PC only has to know two kinds of them at a time
		var (car, who) = stars switch
		{
			>= 5 when Fallen % 2 == 0 => ("fbi", "m_m_fbi"),
			>= 4 => (Fallen % 3 == 2 ? "nstockade" : "noose", "m_y_swat"),
			_ => (stars == 3 && Fallen % 2 == 1 ? "police2" : "police", "m_y_cop")
		};
		if ( !Host.Models.ContainsKey( car ) ) car = "police";
		if ( !Host.Models.ContainsKey( who ) ) who = "m_y_cop";
		var several = Math.Clamp( most - here, 1, stars >= 4 ? 3 : 2 );
		if ( Send( car, false, [.. Enumerable.Repeat( who, several )], stars, 75, 170 ) ) next = Math.Max( 3, 9 - stars );
		else next = 0.6f;
	}

	private protected override void Draw( CameraComponent camera ) => LawHud.Stars( camera, stars, flash > 0 && (int)(flash * 5) % 2 == 1 || Outside && (int)(RealTime.Now * 3) % 2 == 0, shown );
}
