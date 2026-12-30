using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Core.Missions;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>Something that's against the law.</summary>
internal enum Deed { Fire, Menace, Hit, Wound, Kill, RunOver, StealCar, StealHorse, HurtAnimal, KillAnimal, WreckCar }

/// <summary>
/// The law on a game's map: it hears of what the player does, and sends people after them. How it finds out, how badly it
/// wants somebody and how they get rid of it is another matter in each game, so <see cref="StarLaw"/> is GTA IV's and
/// <see cref="BountyLaw"/> is Red Dead Redemption's. This is what they share: the officers, and what those can see.
/// </summary>
[Title( "RAGE Law" ), Category( "RAGE" ), Icon( "local_police" )]
public abstract class RageLaw : Rung4
{
	private protected const float Inch = RageAxes.InchesPerMetre;

	internal static RageLaw Current { get; private set; }
	/// <summary>Whether somebody's being taken away right now, and can't do anything about it.</summary>
	internal static bool Holds => Current.IsValid() && Current.taking;

	/// <summary>Has the law know of something the player did, if anybody there would tell.</summary>
	internal static void Tell( Deed deed, Vector3 place, RageBody victim = null )
	{
		if ( Current is { } law && law.IsValid() && law.Works ) law.Note( deed, place, victim );
	}

	internal RageWorld World { get; private set; } = RageWorld.Current;
	internal RageGameMount Host { get; private set; }
	/// <summary>Whether something that's going on can't do without them, whatever's been set.</summary>
	internal static bool Needed { get; set; }
	/// <summary>Whether they're to look the other way for now, as some missions have it.</summary>
	internal static bool Blind { get; set; }
	/// <summary>What it's doing, for the RAGE page.</summary>
	internal abstract string Status { get; }
	/// <summary>Whether they've found out enough to begin.</summary>
	internal bool Ready => Host is not null;
	/// <summary>Whether they're wanted right now.</summary>
	internal abstract bool Wanted { get; }

	/// <summary>Whoever is being played, or null while they're dead.</summary>
	private protected PlayerController You { get; private set; }
	private protected GameTexts Texts { get; private set; }
	bool Works => Host is not null && !Blind && You.IsValid() && !taking && !RageCutscenePlayer.Showing;

	// ---- The officers

	/// <summary>Some of them who came together: in a car, on a horse, or on foot.</summary>
	private protected sealed class Patrol
	{
		public RageVehicle Car;
		public RageAnimal Horse;
		public string[] Names;
		public int Level;
		public readonly List<RagePerson> Men = [];
		public Pilot Pilot;
		/// <summary>Whether everyone's in or on it, and whether they've left it again.</summary>
		public bool Aboard, Out;
		public float Age, Idle, Flash;
		public PointLight Red, Blue;
		public SoundHandle Siren;
		public RageBody Ride => Car as RageBody ?? Horse;
		public bool Alive => Men.Count == 0 ? !Aboard : Men.Any( x => x.IsValid() && !x.Dead );
	}
	private protected readonly List<Patrol> patrols = [];
	/// <summary>Everyone who's here because of them and can still do something about it.</summary>
	private protected IEnumerable<RagePerson> Men => patrols.SelectMany( x => x.Men ).Where( x => x.IsValid() && !x.Dead );
	/// <summary>Officers killed since they were last left alone.</summary>
	private protected int Fallen { get; private set; }

	/// <summary>Whether any of them can see the player, where that was last, and how long ago.</summary>
	private protected bool Seen { get; private set; }
	private protected Vector3 Known { get; set; }
	private protected float Unseen { get; private set; }

	/// <summary>What the officers are to do with somebody they find.</summary>
	private protected abstract Intent Orders { get; }
	/// <summary>How well they shoot, from 0 to 1.</summary>
	private protected abstract float Skill { get; }

	// ---- What each of them is made of

	/// <summary>Something's been done that the law might want to know about.</summary>
	private protected abstract void Note( Deed deed, Vector3 place, RageBody victim );
	/// <summary>Goes on by one frame.</summary>
	private protected abstract void Think( float delta );
	/// <summary>Forgets everything they've done, as when they've died or been to jail.</summary>
	internal abstract void Forget();
	private protected abstract void Draw( CameraComponent camera );
	/// <summary>Where they're let out again, and which way that faces.</summary>
	private protected abstract (RVec3 Place, float Heading)[] Jails { get; }
	private protected abstract (string Label, string Otherwise, Color Colour) Caught { get; }

	protected override void OnEnabled()
	{
		Current = this;
		_ = Open();
	}

	async Task Open()
	{
		if ( !World.IsValid() ) return;
		var host = World.Host;
		// Nobody can be sent anywhere without knowing the streets
		var texts = await GameTask.RunInThreadAsync( () =>
		{
			host.Try( "its roads", () => { _ = World.Streets.Roads; _ = World.Streets.Walks; return true; } );
			return host.Try( "its texts", () => host.ReadTexts( host.Game == RageGame.GtaIv ? ["MAIN"] : ["global"] ) );
		} );
		if ( !this.IsValid() ) return;
		Texts = texts;
		await Learn( host );
		if ( this.IsValid() ) Host = host;
	}

	/// <summary>Reads whatever else it needs.</summary>
	private protected virtual Task Learn( RageGameMount host ) => Task.CompletedTask;

	protected override void OnDisabled()
	{
		if ( Current == this ) Current = null;
		RageMinimap.Zone = null;
		RageMinimap.Others.Clear();
		foreach ( var patrol in patrols ) Remove( patrol );
		patrols.Clear();
	}

	protected override void OnUpdate()
	{
		if ( !World.IsValid() || !World.Ready ) { GameObject.Destroy(); return; }
		if ( Host is null ) return;
		var you = Foe.Player( Scene );
		if ( you != You )
		{
			// Dying settles it, in both games
			if ( You is not null && !taking ) { Forget(); Disband(); }
			You = you;
		}
		RageMinimap.Others.Clear();
		RageMinimap.Zone = null;
		if ( RageCutscenePlayer.Showing ) return;
		if ( taking ) { LawHud.Say( Scene.Camera, caught, Caught.Colour, dark, said ); return; }
		if ( !You.IsValid() ) return;
		var delta = Time.Delta;
		if ( Wanted || patrols.Count > 0 ) World.Streets.Bring( You.WorldPosition );
		Patrols( delta );
		Look( delta );
		Think( delta );
		if ( Wanted && Orders == Intent.Arrest ) Corner( delta );
		foreach ( var man in Men )
			if ( Wanted && man.Ready && man.WorldPosition.Distance( You.WorldPosition ) < 130 * Inch ) { var (e, n) = MapSheet.Flat( man.WorldPosition ); RageMinimap.Others.Add( new( e, n, Badge ) ); }
		Draw( Scene.Camera );
	}

	protected override void OnFixedUpdate()
	{
		foreach ( var patrol in patrols ) if ( patrol is { Aboard: true, Out: false, Car: not null } ) patrol.Pilot.Glide( Time.Delta );
	}

	/// <summary>The colour they have on the small map.</summary>
	private protected abstract Color Badge { get; }

	void Look( float delta )
	{
		Seen = false;
		foreach ( var man in Men )
		{
			if ( man.Fight is not { Sees: true } ) continue;
			Seen = true;
			break;
		}
		if ( Seen ) (Known, Unseen) = (You.WorldPosition, 0); else Unseen += delta;
		// They tell each other
		foreach ( var man in Men ) man.Fight?.Tell( Known );
	}

	/// <summary>Whether anybody from the law who has nothing to do with this yet is about, as the games have them walk their beat.</summary>
	private protected RagePerson Officer( Vector3 place, float metres )
	{
		foreach ( var person in Scene.GetAllComponents<RagePerson>() )
			if ( person.Ready && !person.Dead && person.Temper == Temper.Law && person.WorldPosition.Distance( place ) < metres * Inch && Notices( person, metres * 0.4f ) ) return person;
		return null;
	}

	/// <summary>Whether somebody sees or hears what the player's up to.</summary>
	/// <param name="hears">Metres from which they don't have to see it.</param>
	private protected bool Notices( RagePerson person, float hears )
	{
		var (eye, chest) = (person.Middle + Vector3.Up * 14, Foe.Chest( You.GameObject ));
		if ( eye.Distance( chest ) < hears * Inch ) return true;
		if ( Vector3.Dot( Rotation.FromYaw( person.Yaw ).Forward, (chest - eye).Normal ) < -0.2f ) return false;
		var trace = Scene.Trace.Ray( eye, chest ).IgnoreGameObjectHierarchy( person.GameObject ).IgnoreGameObjectHierarchy( You.GameObject ).WithoutTags( "trigger", "player", "playerclip", "ragefolk" );
		if ( Foe.Seat( You.GameObject ) is { } seat ) trace = trace.IgnoreGameObjectHierarchy( seat.GameObject );
		return !trace.Run().Hit;
	}

	/// <summary>Somebody nearby who saw it and is in a state to tell, or null. Whoever it happened to is one of them if they're alive.</summary>
	private protected RagePerson Witness( Vector3 place, float metres, float hears )
	{
		var tries = 0;
		foreach ( var person in Scene.GetAllComponents<RagePerson>().Where( x => x.Ready && !x.Dead && x.Health > 0 && !x.Down && x.Temper is not (Temper.Law or Temper.Gang) && x.WorldPosition.Distance( place ) < metres * Inch ).OrderBy( x => x.WorldPosition.Distance( place ) ) )
			if ( Notices( person, hears ) ) return person; else if ( ++tries > 6 ) break;
		return null;
	}

	// ---- Sending somebody

	T Make<T>( string name, Vector3 place, float yaw ) where T : RageBody, new()
	{
		var tr = Scene.Trace.Ray( place + Vector3.Up * 80, place - Vector3.Up * 160 ).WithTag( "world" ).Run();
		if ( tr.Hit && !tr.StartedSolid ) place = tr.HitPosition;
		var made = Scene.CreateObject( false );
		made.Name = $"Law {name}";
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		made.WorldTransform = new Transform( place + (typeof( T ) == typeof( RageVehicle ) ? Vector3.Up * 28 : 0), Rotation.FromYaw( yaw ) );
		var body = made.AddComponent<T>();
		(body.Mount, body.Named) = (Host.Ident, name);
		made.Enabled = true;
		return body;
	}

	/// <summary>Whether a model's here. If it isn't it will be, some time later.</summary>
	private protected bool Here( string name )
	{
		if ( Host.Shelf.Ready( name ) is not null ) return true;
		if ( !Host.Shelf.Failed( name ) && Host.Shelf.Reading < 2 ) _ = Host.Shelf.Fetch( name );
		return false;
	}

	/// <summary>Whether something there could be seen appearing.</summary>
	private protected bool InView( Vector3 place, float clear )
	{
		if ( Scene.Camera is not { } camera || !camera.IsValid() ) return false;
		var way = place - camera.WorldPosition;
		if ( way.Length > clear * Inch || way.Normal.Dot( camera.WorldRotation.Forward ) < 0.45f ) return false;
		return !Scene.Trace.Ray( camera.WorldPosition, place + Vector3.Up * 60 ).WithTag( "world" ).Run().Hit;
	}

	/// <summary>Sends some of them from somewhere out of sight.</summary>
	/// <param name="ride">The car or horse they come in or on, or null to come on foot.</param>
	/// <param name="from">Metres from the player.</param>
	/// <returns>False if there's nowhere for them right now.</returns>
	private protected bool Send( string ride, bool horse, string[] names, int level, float from, float to )
	{
		if ( ride is not null && !Here( ride ) || names.Any( x => !Here( x ) ) ) return false;
		var places = World.Streets.Around( Known, from, to );
		if ( places.Count == 0 ) places = World.Streets.Around( You.WorldPosition, from, to );
		// Somebody driving off is better met than followed
		var way = Foe.Velocity( You.GameObject ).WithZ( 0 );
		if ( way.Length > 200 && places.Where( x => Vector3.Dot( (x.Place - You.WorldPosition).WithZ( 0 ).Normal, way.Normal ) > 0.3f ).ToList() is { Count: > 3 } met ) places = met;
		for ( var tries = 0; tries < 10 && places.Count > 0; tries++ )
		{
			var (place, yaw) = places[Game.Random.Int( places.Count - 1 )];
			if ( ride is null && !World.IsSolidAt( place ) || place.Distance( You.WorldPosition ) < from * 0.8f * Inch || InView( place, 150 ) ) continue;
			if ( patrols.Any( x => x.Ride.IsValid() && x.Ride.WorldPosition.Distance( place ) < 9 * Inch ) ) continue;
			var patrol = new Patrol { Names = names, Level = level };
			if ( ride is null )
			{
				foreach ( var name in names ) patrol.Men.Add( Make<RagePerson>( name, place + Vector3.Random.WithZ( 0 ) * 50, yaw ) );
				(patrol.Aboard, patrol.Out) = (true, true);
			}
			else if ( horse ) patrol.Pilot = new Pilot( patrol.Horse = Make<RageAnimal>( ride, place, yaw ) );
			else patrol.Pilot = new Pilot( patrol.Car = Make<RageVehicle>( ride, place, yaw ) );
			patrols.Add( patrol );
			return true;
		}
		return false;
	}

	/// <summary>Puts some of them right there, as a mission can want.</summary>
	internal bool Bring( string ride, string[] names, int level, Vector3 place, float yaw )
	{
		if ( Host is null || !Host.Models.ContainsKey( ride ) ) return false;
		var patrol = new Patrol { Names = names, Level = level };
		patrol.Pilot = new Pilot( patrol.Car = Make<RageVehicle>( ride, place, yaw ) );
		patrols.Add( patrol );
		return true;
	}

	/// <summary>Has somebody who was already there join in.</summary>
	private protected void Enlist( RagePerson person, int level )
	{
		if ( patrols.Any( x => x.Men.Contains( person ) ) ) return;
		var patrol = new Patrol { Names = [person.Named], Level = level, Aboard = true, Out = true };
		patrol.Men.Add( person );
		patrols.Add( patrol );
	}

	void Patrols( float delta )
	{
		for ( var i = patrols.Count - 1; i >= 0; i-- )
		{
			var patrol = patrols[i];
			patrol.Age += delta;
			if ( patrol.Ride is null && !patrol.Out || patrol.Ride is { } ride && !ride.IsValid() && !patrol.Out ) { Remove( patrol ); patrols.RemoveAt( i ); continue; }
			if ( !patrol.Aboard ) { Board( patrol ); continue; }
			foreach ( var man in patrol.Men ) if ( man.IsValid() && man.Ready && !man.Dead ) Order( patrol, man );
			Fallen += patrol.Men.RemoveAll( x => !x.IsValid() || x.Dead );
			var at = patrol.Men.Count > 0 ? patrol.Men[0].WorldPosition : patrol.Ride.IsValid() ? patrol.Ride.WorldPosition : You.WorldPosition;
			var away = at.Distance( You.WorldPosition ) / Inch;
			if ( patrol.Men.Count == 0 )
			{
				// What they came in stays until nobody's looking
				Quiet( patrol );
				patrol.Idle += delta;
				if ( !patrol.Ride.IsValid() || patrol.Idle > 20 && away > 60 && !InView( at, 200 ) ) { if ( patrol.Ride.IsValid() && !Foe.IsPlayer( Rider( patrol ) ) ) patrol.Ride.GameObject.Destroy(); patrols.RemoveAt( i ); }
				continue;
			}
			// Lost them for good, stuck somewhere that nobody can see, or nothing left to do
			if ( !patrol.Out && patrol.Pilot is { Stuck: > 6 } && away > 35 && !InView( at, 220 ) || away > (patrol.Ride is null ? 140 : patrol.Out ? 75 : 260) && !InView( at, 260 ) || !Wanted && away > 45 && !InView( at, 120 ) ) { Remove( patrol ); patrols.RemoveAt( i ); continue; }
			if ( !patrol.Out ) Ride( patrol, delta, away );
			else Quiet( patrol );
		}
	}

	static GameObject Rider( Patrol patrol ) => patrol.Car.IsValid() && patrol.Car.Aboard is { } driver ? driver.GameObject : null;

	/// <summary>Puts everyone in the car or on the horse, once that's there.</summary>
	void Board( Patrol patrol )
	{
		if ( patrol.Age > 20 ) { patrol.Aboard = true; return; }
		if ( !patrol.Ride.IsValid() || !patrol.Ride.Ready ) return;
		if ( patrol.Horse is { } horse )
		{
			if ( !horse.Rideable ) return;
			var man = Make<RagePerson>( patrol.Names[0], horse.WorldPosition, horse.WorldRotation.Yaw() );
			patrol.Men.Add( man );
			horse.Mounted( man );
			horse.Upset = _ => { };
		}
		else
			foreach ( var (seat, name) in patrol.Car.Seats.Zip( patrol.Names ) )
			{
				var man = Make<RagePerson>( name, patrol.Car.WorldPosition, patrol.Car.WorldRotation.Yaw() );
				patrol.Men.Add( man );
				patrol.Car.Fill( seat, man );
			}
		patrol.Aboard = true;
	}

	/// <summary>Tells one of them what to do.</summary>
	void Order( Patrol patrol, RagePerson man )
	{
		if ( !Wanted ) { if ( man.Fight is { Foe: not null } done ) { done.Foe = null; man.Idles = true; } return; }
		if ( man.Fight is not { } fight )
		{
			if ( man.Down ) return;
			fight = man.Hate( You.GameObject, Tempers.Weapon( Host, man.Named, patrol.Level ) );
			man.Idles = false;
		}
		(fight.Foe, fight.Wants, fight.Skill, fight.Tires) = (You.GameObject, Orders, Skill, float.MaxValue);
	}

	/// <summary>Drives or rides after them, and gets off where that's no more use.</summary>
	void Ride( Patrol patrol, float delta, float away )
	{
		var pilot = patrol.Pilot;
		if ( !Wanted ) { (pilot.Top, pilot.Stop, pilot.Polite) = (9, 4, true); if ( pilot.There ) pilot.To = You.WorldPosition + Vector3.Random.WithZ( 0 ).Normal * 9000; pilot.Update( delta ); Quiet( patrol ); return; }
		var speed = Foe.Velocity( You.GameObject ).Length / Inch;
		var fleeing = Foe.Seat( You.GameObject ) is not null && speed > 3;
		pilot.Polite = false;
		pilot.To = Seen || Unseen < 2 ? You.WorldPosition + Foe.Velocity( You.GameObject ) * 0.35f : Known;
		// Each from a side of their own, or they'd all end up in the same place
		if ( patrol.Horse is not null || !fleeing ) pilot.To += Rotation.FromYaw( patrols.IndexOf( patrol ) * 137 ).Forward * 4.5f * Inch;
		pilot.Top = patrol.Horse is not null ? 11 : 27 + patrol.Level * 2;
		pilot.Stop = patrol.Horse is not null ? 9 : fleeing && Orders == Intent.Attack ? 0 : fleeing ? 5 : 11;
		pilot.Update( delta );
		if ( patrol.Car is { } car )
		{
			Alarm( patrol, delta );
			var close = away < (Orders == Intent.Attack ? 26 : 15);
			if ( car.Wrecked || !car.Wheel.Rider.IsValid() || car.Wheel.Rider.Dead || !fleeing && close && MathF.Abs( car.Speed ) < 130 && (Seen || Unseen < 6) || pilot.Stuck > 5 && away < 90 || !fleeing && pilot.There && Unseen > 1 )
			{
				foreach ( var seat in car.Seats ) if ( seat.Rider.IsValid() && !seat.Rider.Dead ) car.LetOut( seat );
				patrol.Out = true;
				car.Controls = new( 0, 0, true );
			}
			else if ( !fleeing && close ) (pilot.Stop, pilot.To) = (away + 3, You.WorldPosition);
		}
		else if ( patrol.Horse is { } horse && (!horse.Rider.IsValid() || !fleeing && away < 14 && horse.Speed < 60 || pilot.Stuck > 8 && away < 60) )
		{
			horse.Told = null;
			if ( horse.Rider.IsValid() ) horse.Unseat( thrown: false );
			patrol.Out = true;
		}
	}

	/// <summary>What the siren sounds like, if the game has one.</summary>
	private protected uint Wail { get; set; }

	/// <summary>Blue and red lights, and the siren.</summary>
	void Alarm( Patrol patrol, float delta )
	{
		var car = patrol.Car;
		patrol.Flash += delta;
		if ( !patrol.Red.IsValid() )
		{
			(patrol.Red, patrol.Blue) = (Lamp( new Color( 1, 0.1f, 0.08f ), 14 ), Lamp( new Color( 0.12f, 0.25f, 1 ), -14 ));
			PointLight Lamp( Color colour, float side )
			{
				var lamp = new GameObject( car.GameObject, true, "Siren" ).AddComponent<PointLight>( false );
				lamp.GameObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				lamp.LocalPosition = new Vector3( 0, side, car.Rig.Shell.Maxs.z + 7 );
				(lamp.LightColor, lamp.Radius, lamp.Shadows) = (colour * 9, 520, false);
				return lamp;
			}
		}
		var beat = (int)(patrol.Flash * 7) % 4;
		(patrol.Red.Enabled, patrol.Blue.Enabled) = (beat < 2, beat >= 2);
		if ( Wail == 0 || patrol.Siren.IsValid() && patrol.Siren.IsPlaying ) { if ( patrol.Siren.IsValid() ) patrol.Siren.Position = car.WorldPosition; return; }
		// Three at once are as loud as it should get
		if ( patrols.Count( x => x.Siren.IsValid() && x.Siren.IsPlaying ) < 3 ) patrol.Siren = Host.Sounds.Play( Wail, car.WorldPosition, 0.6f, 9000 );
	}

	static void Quiet( Patrol patrol )
	{
		if ( patrol.Siren.IsValid() ) patrol.Siren.Stop( 0.3f );
		patrol.Siren = null;
		if ( patrol.Car.IsValid() && !patrol.Car.Wrecked && patrol.Red.IsValid() && patrol.Men.Count > 0 ) return;
		if ( patrol.Red.IsValid() ) (patrol.Red.Enabled, patrol.Blue.Enabled) = (false, false);
	}

	void Remove( Patrol patrol )
	{
		if ( patrol.Siren.IsValid() ) patrol.Siren.Stop( 0.1f );
		foreach ( var man in patrol.Men ) if ( man.IsValid() ) man.GameObject.Destroy();
		if ( patrol.Ride.IsValid() && !(patrol.Car.IsValid() && patrol.Car.Aboard is not null) && !(patrol.Horse.IsValid() && patrol.Horse.Ridden) ) patrol.Ride.GameObject.Destroy();
	}

	/// <summary>Sends everyone home.</summary>
	private protected void Disband()
	{
		foreach ( var patrol in patrols ) Remove( patrol );
		patrols.Clear();
		Fallen = 0;
		(Seen, Unseen) = (false, 99);
	}
	private protected void Mourn() => Fallen = 0;

	// ---- Being caught

	float cornered, dark, said;
	string caught;
	bool taking;

	/// <summary>Whether one of them has got hold of somebody who isn't doing anything about it.</summary>
	void Corner( float delta )
	{
		var slow = Foe.Velocity( You.GameObject ).Length < 45;
		var close = slow && Men.Any( x => x.Ready && !x.Down && x.Chair is null && x.Fight is { Sees: true } && x.WorldPosition.Distance( You.WorldPosition ) < 2.4f * Inch );
		cornered = close ? cornered + delta : Math.Max( 0, cornered - delta * 2 );
		if ( cornered > 1.6f ) _ = Take();
	}

	/// <summary>Takes them away, and lets them out again some hours later without what they carried.</summary>
	private protected async Task Take()
	{
		if ( taking ) return;
		(taking, cornered, dark, said) = (true, 0, 0, 0);
		var (label, otherwise, _) = Caught;
		caught = Texts?[label] ?? otherwise;
		var you = You;
		try
		{
			for ( var t = 0f; t < 3.2f; t += Time.Delta ) { (said, dark) = (Math.Clamp( t / 0.5f, 0, 1 ), Math.Clamp( (t - 1.9f) / 1.2f, 0, 1 )); await Task.FrameEnd(); }
			(dark, said) = (1, 0);
			if ( you.IsValid() )
			{
				if ( you.GetComponentInParent<BaseChair>() is { } chair )
				{
					if ( chair.GetComponentInParent<RageVehicle>() is { } car ) car.Release(); else chair.Eject( you );
					await Task.FrameEnd();
				}
				Forget();
				Disband();
				RageArms.TakeAll();
				var here = Host.Axes.FromPosition( new( you.WorldPosition.x, you.WorldPosition.y, you.WorldPosition.z ) );
				var (place, heading) = Jails.MinBy( x => (x.Place - here).LengthSquared );
				var travel = RageSystem.Get( Scene );
				travel.Take( ModelFactory.ToVector( Host.Axes.Position( place ) ) + Vector3.Up * 24, heading );
				if ( RageSystem.Hour >= 0 ) RageSystem.Hour = (RageSystem.Hour + 6) % 24;
				await Task.FrameEnd();
				for ( var until = RealTime.Now + 25; travel.Travelling && RealTime.Now < until; ) await Task.FrameEnd();
			}
			for ( var t = 0f; t < 1; t += Time.Delta ) { dark = 1 - t; await Task.FrameEnd(); }
		}
		catch ( TaskCanceledException ) { }
		finally { (taking, dark, said) = (false, 0, 0); }
	}
}
