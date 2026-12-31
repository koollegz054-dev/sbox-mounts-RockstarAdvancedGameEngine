using RageMounts.Core;
using RageMounts.Core.Driving;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Fills the map that's open with its game's own traffic and people. They go where they go in the games: cars keep to the
/// lanes and stop at the lights of GTA IV's road network, riders and wagons follow Red Dead's roads and trails, and people
/// find their way over the same walkable areas. Who turns up depends on the neighbourhood.
/// </summary>
[Title( "RAGE Traffic" ), Category( "RAGE" ), Icon( "traffic" )]
public sealed class RageTraffic : Rung7
{
	const float Inch = RageAxes.InchesPerMetre;
	/// <summary>How near and far things turn up, and where they go again, in metres.</summary>
	const float NearestCar = 45, FurthestCar = 150, LosesCars = 200, NearestWalker = 16, FurthestWalker = 72, LosesWalkers = 95;
	/// <summary>How many different people and vehicles there are at a time. Each takes memory, on a PC that also has a city in it.</summary>
	const int DifferentPeople = 12, DifferentVehicles = 12;

	/// <summary>Something in the way: where it is, how far it reaches ahead, behind and to each side, and whose it is.</summary>
	/// <param name="Going">How it's moving, in inches a second.</param>
	readonly record struct Blob( Vector3 Place, Vector3 Way, float Ahead, float Behind, float Aside, object Of, Vector3 Going = default );

	/// <summary>Somebody on the road.</summary>
	sealed class Traveller
	{
		public RageBody Body;
		public RageVehicle Vehicle;
		public RageAnimal Horse;
		public RagePerson Rider;
		public string Who;
		public TrafficTrack Track;
		/// <summary>How far along it they are, how fast they're going, and how fast they like to.</summary>
		public float Along, Speed, Likes;
		/// <summary>How much room there is ahead, and how long they've been held up.</summary>
		public float Room = 1e6f, Held, Honks;
		/// <summary>Who or what they're waiting for.</summary>
		public object For;
		public bool Settled, Loose, Behind, Placed;
		/// <summary>How far it still is from where it should be, after getting back into its lane.</summary>
		public Vector3 Shift;
		/// <summary>Where it was told to be, which it isn't if something's holding it back.</summary>
		public Vector3 Told;
		/// <summary>Seconds it's been off its lane, or kept to it again.</summary>
		public float Off, On;
		/// <summary>Where it was when it last got anywhere, how long ago that was, how long it still has to back up, and how often it has.</summary>
		public Vector3 Reached;
		public float Since, Backing;
		public int Tries;
		public float Base, Front;
		/// <summary>When it was asked for.</summary>
		public float Made;
	}

	sealed class Walker
	{
		public RagePerson Person;
		public List<Vector3> Way = [];
		public bool Asking;
		public float Waits;
	}

	RageWorld world;
	RageGameMount host;
	RoadMap roads;
	WalkMap walks;
	Func<RVec3, Crowd> populace;
	bool ready;
	RVec3 brought = new( 1e9f, 0, 0 );
	bool bringing;
	int asking;

	readonly List<Traveller> travellers = [];
	readonly List<Walker> walkers = [];
	readonly List<RageAnimal> wild = [];
	/// <summary>What the player took or wrecked, which goes once nobody's near it.</summary>
	readonly List<GameObject> left = [];
	/// <summary>Cars that whoever drove them gave up on, which go as soon as nobody's looking.</summary>
	readonly List<GameObject> dropped = [];
	readonly List<Blob> blobs = [];
	readonly List<string> people = [], vehicles = [];
	float nextCar, nextWalker, nextLook, nextFace, nextWild, clock;
	int looking;

	/// <summary>What it's doing, for the RAGE page.</summary>
	public string Status { get; private set; } = "starting";

	RageAxes Axes => host.Axes;
	Vector3 There( RVec3 metres ) => ModelFactory.ToVector( Axes.Position( metres ) );
	RVec3 Metres( Vector3 place ) => Axes.FromPosition( new( place.x, place.y, place.z ) );
	static float Rand() => Game.Random.Float();

	protected override void OnStart() => _ = Prepare();

	async Task Prepare()
	{
		world = RageWorld.Current;
		if ( !world.IsValid() || !world.Ready ) { Status = "no map is open"; return; }
		host = world.Host;
		var (source, streets) = (host, world.Streets);
		Status = "reading the game's roads";
		var made = await GameTask.RunInThreadAsync( () => source.Try( "traffic", () =>
		{
			source.ReadWorld();
			return (Roads: streets.Roads, Walks: streets.Walks, Who: source.ReadPopulace());
		} ) );
		if ( !this.IsValid() ) return;
		if ( made.Roads is null ) { Status = "the game's roads couldn't be read"; return; }
		if ( made.Who is null ) { Status = "nobody lives here, as in the game"; return; }
		(roads, walks, populace) = made;
		ready = true;
		source.Say( "traffic is on. The first people and vehicles take a moment to load" );
	}

	protected override void OnDestroy()
	{
		foreach ( var x in travellers ) Remove( x );
		foreach ( var x in walkers ) if ( x.Person.IsValid() ) x.Person.GameObject.Destroy();
		foreach ( var x in wild ) if ( x.IsValid() ) x.GameObject.Destroy();
		foreach ( var x in left.Concat( dropped ) ) if ( x.IsValid() && !Occupied( x ) ) x.Destroy();
	}

	static bool Occupied( GameObject what ) => what.GetComponentInChildren<PlayerController>().IsValid();

	// ---- Keeping it going

	Vector3 Eye => Scene.Camera is { } camera && camera.IsValid() ? camera.WorldPosition : WorldPosition;

	/// <summary>Whether something there could be seen coming or going.</summary>
	bool Seen( Vector3 place, float clear )
	{
		if ( Scene.Camera is not { } camera || !camera.IsValid() ) return false;
		var way = place - camera.WorldPosition;
		if ( way.Length > clear ) return false;
		return way.Normal.Dot( camera.WorldRotation.Forward ) > 0.5f;
	}

	protected override void OnUpdate()
	{
		if ( !ready ) return;
		if ( !world.IsValid() || !world.Ready ) { GameObject.Destroy(); return; }
		if ( RageCutscenePlayer.Playing( Scene ) ) return;
		clock += Time.Delta;
		var eye = Eye;
		var here = Metres( eye );
		Bring( here );

		var crowd = populace( here );
		if ( crowd is null ) return;
		var busy = Math.Clamp( RageSystem.TrafficAmount, 0, 2 ) * (host.LowMemory ? 0.5f : 1);
		var frontier = host.Game == Core.Graphics.RageGame.Rdr1;
		Recast( crowd );
		Tidy( eye );

		var cars = (int)(frontier ? 9 * busy : Math.Clamp( crowd.Vehicles * 0.8f, 5, 18 ) * busy);
		if ( (nextCar -= Time.Delta) <= 0 )
		{
			nextCar = 0.35f;
			if ( travellers.Count < cars ) NewTraveller( crowd, here, eye, frontier, cars );
		}
		var most = (int)(Math.Clamp( crowd.People * (frontier ? 1 : 0.45f), 6, 22 ) * busy);
		if ( (nextWalker -= Time.Delta) <= 0 )
		{
			nextWalker = 0.3f;
			if ( walkers.Count < most ) NewWalker( here, eye );
		}
		if ( frontier && (nextWild -= Time.Delta) <= 0 ) { nextWild = 4; if ( wild.Count < (int)(4 * busy) ) NewAnimal( crowd, here, eye ); }
		foreach ( var x in walkers ) Guide( x );
		Status = $"{travellers.Count( x => x.Settled )} on the road, {walkers.Count( x => x.Person.IsValid() && x.Person.Ready )} on foot{(host.Shelf.Reading > 0 ? ", loading more" : "")}";
	}

	/// <summary>Reads where people can walk around here, before anybody needs to.</summary>
	void Bring( RVec3 here )
	{
		if ( bringing || (here - brought).LengthSquared < 625 ) return;
		(bringing, brought) = (true, here);
		_ = Read();
		async Task Read()
		{
			try { await GameTask.RunInThreadAsync( () => host.Try( "where people walk", () => { walks.Bring( here, 110 ); return true; } ) ); }
			finally { bringing = false; }
		}
	}

	/// <summary>Changes who's about, one at a time, as they move into another neighbourhood or just now and then.</summary>
	void Recast( Crowd crowd )
	{
		if ( (nextFace -= Time.Delta) > 0 ) return;
		nextFace = people.Count < DifferentPeople || vehicles.Count < DifferentVehicles ? 0.5f : 25;
		if ( host.Shelf.Reading > 1 ) return;
		Change( people, [.. crowd.Walkers, .. crowd.Drivers], DifferentPeople );
		Change( vehicles, [.. crowd.Driven.Where( x => host.SpecOf( x.Name ).Kind is VehicleKind.Car or VehicleKind.Bike or VehicleKind.Wagon ), .. crowd.Ridden.Select( x => (x.Name, x.Share * 40) )], DifferentVehicles );

		void Change( List<string> cast, List<(string Name, float Share)> from, int most )
		{
			cast.RemoveAll( host.Shelf.Failed );
			from.RemoveAll( x => host.Shelf.Failed( x.Name ) );
			if ( from.Count == 0 ) return;
			// Those who don't belong here go first
			if ( cast.Count >= Math.Min( most, from.Select( x => x.Name ).Distinct().Count() ) ) cast.RemoveAt( cast.FindIndex( x => !from.Any( f => f.Name == x ) ) is var foreign and >= 0 ? foreign : 0 );
			var name = Crowd.Pick( from, Rand() );
			// The city has three kinds of taxi and drives them a lot, but it isn't all taxis
			if ( name is not null && !cast.Contains( name ) && cast.Count( x => Sort( x ) == Sort( name ) ) < Math.Max( 1, most / 5 ) ) cast.Add( name );
		}
	}

	/// <summary>What anybody looking at it would call it.</summary>
	static string Sort( string name ) => name.StartsWith( "taxi", StringComparison.Ordinal ) || name == "cabby" ? "taxi" : name;

	/// <summary>
	/// Someone from the cast who belongs with the others in a list. How common they are has already had its say in who's in
	/// the cast, so from there on it's whoever there's fewest of: one that happened to load first would be all there is.
	/// </summary>
	/// <param name="about">Everyone there is of them now.</param>
	/// <param name="most">How many there will be altogether.</param>
	string FromCast( List<string> cast, List<(string Name, float Share)> among, IEnumerable<string> about, int most, int different )
	{
		var known = cast.Where( x => among.Any( a => a.Name == x ) ).ToList();
		if ( known.Count == 0 ) return null;
		var many = about.GroupBy( Sort ).ToDictionary( x => x.Key, x => x.Count() );
		int Many( string name ) => many.GetValueOrDefault( Sort( name ) );
		var enough = Math.Max( 2, 1 + (int)MathF.Ceiling( most / (float)Math.Min( different, among.Select( x => x.Name ).Distinct().Count() ) ) );
		var loaded = known.Where( x => host.Shelf.Ready( x ) is not null ).ToList();
		// Nothing else is asked for while there's a queue
		var fresh = host.Shelf.Reading > 1 ? [] : known.Except( loaded ).ToList();
		var from = fresh.Count > 0 && (Rand() < 0.4f || !loaded.Any( x => Many( x ) < enough )) ? fresh : loaded.Where( x => Many( x ) < enough ).ToList();
		return from.Count == 0 ? null : Crowd.Pick( [.. from.Select( x => (x, 1f / ((1 + Many( x )) * (1 + Many( x )))) )], Rand() );
	}

	/// <summary>Everyone there is, on foot or on the road.</summary>
	IEnumerable<string> Everyone => walkers.Where( x => x.Person.IsValid() ).Select( x => x.Person.Named ).Concat( travellers.Select( x => x.Who ) );

	void Tidy( Vector3 eye )
	{
		for ( var i = travellers.Count - 1; i >= 0; i-- )
		{
			var x = travellers[i];
			var gone = !x.Body.IsValid();
			var away = gone ? 0 : x.Body.WorldPosition.Distance( eye ) / Inch;
			// One that never got here keeps others from coming
			var lost = !gone && !x.Body.Ready && clock - x.Made > 20 && host.Shelf.Ready( x.Body.Named ) is null && host.Shelf.Reading == 0;
			if ( !gone && !lost && away < LosesCars && !(x.Track.Over && x.Along > x.Track.End - 80 && !Seen( x.Body.WorldPosition, 90 * Inch )) && !(x.Held > 25 && !Seen( x.Body.WorldPosition, 120 * Inch )) ) continue;
			Remove( x );
			travellers.RemoveAt( i );
		}
		for ( var i = walkers.Count - 1; i >= 0; i-- )
		{
			var person = walkers[i].Person;
			if ( person.IsValid() && person.WorldPosition.Distance( eye ) < LosesWalkers * Inch && !(person.Dead && !Seen( person.WorldPosition, 40 * Inch )) ) continue;
			if ( person.IsValid() ) person.GameObject.Destroy();
			walkers.RemoveAt( i );
		}
		for ( var i = wild.Count - 1; i >= 0; i-- )
		{
			if ( wild[i].IsValid() && wild[i].WorldPosition.Distance( eye ) < 170 * Inch ) continue;
			if ( wild[i].IsValid() ) wild[i].GameObject.Destroy();
			wild.RemoveAt( i );
		}
		for ( var i = left.Count - 1; i >= 0; i-- )
		{
			if ( left[i].IsValid() && (Occupied( left[i] ) || left[i].WorldPosition.Distance( eye ) < 220 * Inch) ) continue;
			if ( left[i].IsValid() ) left[i].Destroy();
			left.RemoveAt( i );
		}
		for ( var i = dropped.Count - 1; i >= 0; i-- )
		{
			if ( dropped[i].IsValid() && Occupied( dropped[i] ) ) { left.Add( dropped[i] ); dropped.RemoveAt( i ); continue; }
			if ( dropped[i].IsValid() && (dropped[i].WorldPosition.Distance( eye ) < 25 * Inch || Seen( dropped[i].WorldPosition, 110 * Inch )) ) continue;
			if ( dropped[i].IsValid() ) dropped[i].Destroy();
			dropped.RemoveAt( i );
		}
	}

	static void Remove( Traveller x )
	{
		if ( x.Rider.IsValid() && x.Rider.Chair is null ) x.Rider.GameObject.Destroy();
		if ( x.Body.IsValid() ) x.Body.GameObject.Destroy();
	}

	T Spawn<T>( string name, Vector3 place, float yaw ) where T : RageBody, new()
	{
		var made = Scene.CreateObject( false );
		made.Name = name;
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		made.Tags.Add( "ragetraffic" );
		made.WorldTransform = new Transform( place, Rotation.FromYaw( yaw ) );
		var body = made.AddComponent<T>();
		(body.Mount, body.Named) = (host.Ident, name);
		made.Enabled = true;
		return body;
	}

	// ---- On the road

	void NewTraveller( Crowd crowd, RVec3 here, Vector3 eye, bool frontier, int most )
	{
		var riding = frontier && Rand() < 0.6f;
		var name = FromCast( vehicles, riding ? crowd.Ridden : crowd.Driven, travellers.Where( x => x.Body.IsValid() ).Select( x => x.Body.Named ), most, DifferentVehicles );
		var who = FromCast( people, crowd.Drivers, Everyone, 26, DifferentPeople );
		if ( name is null || who is null ) return;
		var nodes = roads.Around( here, NearestCar, FurthestCar );
		for ( var tries = 0; tries < 12 && nodes.Count > 0; tries++ )
		{
			var node = nodes[Game.Random.Int( nodes.Count - 1 )];
			if ( !roads.Connected[node] || !riding && !roads.Paved( node ) || roads.Degree( node ) == 0 ) continue;
			var link = roads.First[node] + Game.Random.Int( roads.Degree( node ) - 1 );
			if ( roads.Links[link].Out == 0 ) continue;
			var track = new TrafficTrack( roads, Axes, node, link, Game.Random.Int( roads.Links[link].Out - 1 ), !riding && frontier, Rand );
			track.Extend( 60 * Inch );
			if ( track.End < 25 * Inch ) continue;
			var (place, way) = track.At( 14 * Inch );
			if ( Seen( place, 85 * Inch ) || place.Distance( eye ) < NearestCar * Inch * 0.8f ) continue;
			// Above and below each other on a bridge is fine
			if ( travellers.Any( x => x.Body.IsValid() && (x.Body.WorldPosition - place) is var off && MathF.Abs( off.z ) < 200 && off.Length < (frontier ? 25 : 14) * Inch ) ) continue;
			if ( blobs.Any( x => (x.Place - place).Length < 10 * Inch ) ) continue;

			// On whatever's there already, if the map has got that far
			var tr = Scene.Trace.Ray( place + Vector3.Up * 60, place - Vector3.Up * 120 ).WithTag( "world" ).Run();
			if ( tr.Hit ) place = tr.HitPosition;
			var made = new Traveller { Track = track, Along = 14 * Inch, Who = who, Made = clock };
			if ( riding ) made.Body = made.Horse = Spawn<RageAnimal>( name, place, way.EulerAngles.yaw );
			else made.Body = made.Vehicle = Spawn<RageVehicle>( name, place + Vector3.Up * 30, way.EulerAngles.yaw );
			var spec = riding ? null : host.SpecOf( name );
			made.Likes = (riding ? 3.6f + Rand() * 2 : spec.Kind == VehicleKind.Wagon ? 3.4f + Rand() * 1.4f : frontier ? 6.5f : 10.5f + Rand() * 3) * Inch;
			travellers.Add( made );
			return;
		}
	}

	/// <summary>Puts somebody at the wheel or in the saddle, once there is one.</summary>
	void Settle( Traveller x )
	{
		x.Settled = true;
		x.Rider = Spawn<RagePerson>( x.Who, x.Body.WorldPosition, x.Body.WorldRotation.Yaw() );
		x.Rider.Idles = false;
		if ( x.Vehicle is { } vehicle )
		{
			vehicle.Fill( vehicle.Wheel, x.Rider );
			vehicle.Disturbed = _ => Disturb( x );
			var fronts = vehicle.Chassis.Wheels.Where( w => w.Front ).ToArray();
			var backs = vehicle.Chassis.Wheels.Where( w => !w.Front ).ToArray();
			x.Front = fronts.Length > 0 ? fronts.Average( w => w.Rest.Position.x ) : 40;
			x.Base = Math.Max( 30, x.Front - (backs.Length > 0 ? backs.Average( w => w.Rest.Position.x ) : -40) );
		}
		else if ( x.Horse is { } horse && horse.Rideable )
		{
			horse.Mounted( x.Rider );
			horse.Upset = _ => Disturb( x );
		}
		x.Rider.Upset = _ => Disturb( x );
	}

	/// <summary>Something happened to them. If the player has taken what they were driving it's not traffic any more.</summary>
	void Disturb( Traveller x )
	{
		if ( !travellers.Contains( x ) ) return;
		x.Loose = true;
		(x.Off, x.On, x.Since, x.Backing, x.Tries) = (0, 0, 0, 0, 0);
		var still = x.Vehicle is { } vehicle ? vehicle.Wheel.Rider.IsValid() : x.Horse?.Rider.IsValid() ?? false;
		if ( still ) { if ( x.Vehicle.IsValid() ) x.Vehicle.Disturbed = _ => Disturb( x ); return; }
		travellers.Remove( x );
		if ( x.Body.IsValid() ) left.Add( x.Body.GameObject );
		// Whoever was thrown out of it carries on on foot
		if ( x.Rider.IsValid() ) { x.Rider.Upset = null; walkers.Add( new() { Person = x.Rider, Waits = 12 } ); }
	}

	/// <summary>Which of the two sets of traffic lights has red. Each has eleven seconds of green in twenty-eight.</summary>
	bool Red( byte set ) => (clock + (set == 2 ? 14 : 0)) % 28 > 11.5f;

	protected override void OnFixedUpdate()
	{
		if ( !ready || !world.IsValid() ) return;
		if ( (nextLook -= Time.Delta) <= 0 ) { nextLook = 0.12f; Notice(); }
		// Nobody needs to look where they're going more than a few times a second
		for ( var i = 0; i < Math.Min( 4, travellers.Count ); i++ ) LookAhead( travellers[looking++ % travellers.Count] );
		foreach ( var x in travellers.ToArray() )
		{
			if ( !x.Body.IsValid() || !x.Body.Ready ) continue;
			if ( !x.Settled ) Settle( x );
			if ( x.Vehicle is not null ) Drive( x ); else if ( x.Horse is not null ) Ride( x );
		}
	}

	/// <summary>Notes where everything is that could be driven into.</summary>
	void Notice()
	{
		blobs.Clear();
		foreach ( var x in Scene.GetAllComponents<RageVehicle>() )
			if ( x.Ready ) blobs.Add( new( x.WorldPosition, x.WorldRotation.Forward.WithZ( 0 ).Normal, x.Nose, x.Tail, x.Width * 0.5f, x, x.WorldRotation.Forward.WithZ( 0 ) * x.Speed ) );
		foreach ( var x in Scene.GetAllComponents<RageAnimal>() ) if ( x.Ready ) blobs.Add( new( x.WorldPosition, x.WorldRotation.Forward, 50, 45, 14, x ) );
		foreach ( var x in Scene.GetAllComponents<RagePerson>() ) if ( x.Ready && x.Chair is null && !x.Dead ) blobs.Add( new( x.WorldPosition, Vector3.Forward, 14, 14, 14, x ) );
		foreach ( var x in Scene.GetAllComponents<PlayerController>() ) if ( x.GetComponentInParent<BaseChair>() is null ) blobs.Add( new( x.WorldPosition, Vector3.Forward, 20, 20, 20, x ) );
	}

	/// <summary>Finds how much room there is on the way ahead.</summary>
	void LookAhead( Traveller x )
	{
		if ( !x.Settled || !x.Body.IsValid() ) return;
		float nose = x.Vehicle is { } v ? v.Nose - x.Front : 55, half = (x.Vehicle?.Width ?? 26) * 0.5f + 8;
		var reach = x.Speed * x.Speed / (2 * 3.2f * Inch) + x.Speed * 0.9f + 5 * Inch;
		(x.Room, x.For) = (1e6f, null);
		x.Behind = false;
		foreach ( var blob in blobs )
		{
			if ( ReferenceEquals( blob.Of, x.Body ) || ReferenceEquals( blob.Of, x.Rider ) ) continue;
			var off = blob.Place - x.Body.WorldPosition;
			if ( off.Length > reach + nose + blob.Ahead + 100 || MathF.Abs( off.z ) > 130 ) continue;
			for ( var d = 0f; d < Math.Min( reach, x.Room ); d += 45 )
			{
				var at = (x.Track.At( x.Along + nose + d ).Place - blob.Place).WithZ( 0 );
				float along = at.Dot( blob.Way ), aside = MathF.Abs( at.Dot( new Vector3( -blob.Way.y, blob.Way.x, 0 ) ) );
				if ( along > blob.Ahead + 12 || along < -blob.Behind - 12 || aside > blob.Aside + half ) continue;
				(x.Room, x.For) = (d, blob.Of);
				// Someone in front going the same way will move on, so there's nothing to sound the horn at
				x.Behind = blob.Of is RageVehicle or RageAnimal && x.Body.WorldRotation.Forward.Dot( blob.Way ) > 0.6f;
				break;
			}
		}
		if ( x.Vehicle is null || x.Held > 5 ) return;
		// Anyone turning lets those go first who'd be there at the same time
		var facing = x.Body.WorldRotation.Forward.WithZ( 0 ).Normal;
		foreach ( var blob in blobs )
		{
			if ( blob.Going.Length < 90 || ReferenceEquals( blob.Of, x.Body ) || facing.Dot( blob.Way ) > 0.75f || (blob.Place - x.Body.WorldPosition) is var off && (off.Length > 55 * Inch || MathF.Abs( off.z ) > 130) ) continue;
			for ( var d = 40f; d < Math.Min( 16 * Inch, x.Room ); d += 45 )
			{
				var (at, way) = x.Track.At( x.Along + nose + d );
				var when = (d + nose) / Math.Max( x.Speed, 4 * Inch );
				if ( when > 3 ) break;
				if ( way.WithZ( 0 ).Normal.Dot( facing ) > 0.9f ) continue;
				var apart = (at - blob.Place - blob.Going * when).WithZ( 0 );
				if ( apart.Dot( blob.Way ) is var along && (along > blob.Ahead + 70 || along < -blob.Behind - 30) || MathF.Abs( apart.Dot( new Vector3( -blob.Way.y, blob.Way.x, 0 ) ) ) > blob.Aside + half ) continue;
				// Before the turn, not in the middle of whoever's lane it is
				(x.Room, x.For) = (Math.Max( 0, Math.Min( x.Room, d - 60 ) ), blob.Of);
				break;
			}
		}
	}

	/// <summary>How fast they go next, given everything ahead of them.</summary>
	float Pace( Traveller x, float picks, float brakes )
	{
		x.Track.Extend( x.Along + 90 * Inch );
		x.Track.Forget( x.Along - 40 * Inch );
		var likes = x.Likes * (x.Vehicle is not null && x.Track.Lanes >= 3 && x.Track.OneWay ? 1.5f : 1);
		var most = Math.Min( x.Track.Allows( x.Along, likes, brakes, Red ), MathF.Sqrt( 2 * brakes * Math.Max( 0, x.Room - 3.2f * Inch ) ) );
		x.Speed = x.Speed < most ? Math.Min( most, x.Speed + picks * Time.Delta ) : Math.Max( most, x.Speed - Math.Max( brakes * 1.6f, (x.Speed - most) * 6 ) * Time.Delta );
		if ( x.Speed < 4 && most < 4 ) x.Speed = 0;
		x.Held = x.Speed < 6 && x.Room < 8 * Inch ? x.Held + Time.Delta : Math.Max( 0, x.Held - Time.Delta * 3 );
		return x.Speed;
	}

	void Drive( Traveller x )
	{
		var car = x.Vehicle;
		if ( !x.Rider.IsValid() || x.Rider.Dead )
		{
			if ( car.Railed ) car.Loosen();
			car.Controls = new( 0, 0, true );
			if ( (x.Off += Time.Delta) < 8 || !travellers.Remove( x ) ) return;
			car.Disturbed = null;
			dropped.Add( car.GameObject );
			return;
		}
		var wagon = car.Spec.Kind == VehicleKind.Wagon;
		if ( x.Loose ) { Recover( x, wagon ); return; }
		// Up against something it can't push aside, it waits there instead of leaning on it
		if ( x.Placed && car.WorldPosition.Distance( x.Told ) is > 24 and < 200 )
		{
			var nose = car.WorldPosition + car.WorldRotation.Forward * x.Front;
			x.Along = x.Track.Nearest( nose, x.Along );
			(x.Speed, x.Held, x.Shift) = (0, x.Held + Time.Delta, (nose - x.Track.At( x.Along ).Place).WithZ( 0 ));
		}
		var speed = Pace( x, (wagon ? 1.2f : 2.8f) * Inch, (wagon ? 1.8f : 3.6f) * Inch );
		x.Honks = x.Held > 3 && !x.Behind && !wagon ? x.Honks + Time.Delta : 0;
		if ( x.Honks > 0 && !car.Honking && x.Honks < 0.7f ) x.Rider.Say( Core.Audio.Topic.Blocked );
		car.Honking = x.Honks is > 0 and < 0.7f || x.Honks % 7 is > 5.5f and < 5.9f;
		x.Along += speed * Time.Delta;

		var (front, way) = x.Track.At( x.Along );
		var (back, _) = x.Track.At( x.Along - x.Base );
		front = OnGround( front + x.Shift, out var one );
		back = OnGround( back + x.Shift, out var two );
		var heading = (front - back).Normal;
		if ( heading.IsNearZeroLength ) heading = way;
		var up = (one + two).Normal;
		var rotation = Rotation.LookAt( heading, up );
		// Its wheels stand where it was modelled standing
		var wheel = car.Chassis.Wheels[0];
		var stands = car.Chassis.Wheels.Min( w => w.Rest.Position.z - w.Radius );
		var place = front - rotation.Forward * x.Front - rotation.Up * stands;
		if ( x.Shift.Length > 0.5f )
		{
			rotation = Rotation.Slerp( car.WorldRotation, rotation, Time.Delta * 5 );
			// As fast as it's driving, or it would be sliding sideways
			x.Shift *= 1 - Math.Min( 1, Time.Delta * (0.15f + speed / 260) );
		}
		var ahead = x.Track.At( x.Along + 70 ).Way;
		var steering = Core.Animation.Degrees.Wrap( ahead.EulerAngles.yaw - rotation.Yaw() );
		car.Rail( new Transform( place, rotation ), speed, Math.Clamp( steering, -40, 40 ), !x.Placed );
		(x.Placed, x.Told) = (true, place);
	}

	/// <summary>The road itself, which isn't always quite where its nodes are.</summary>
	Vector3 OnGround( Vector3 place, out Vector3 up )
	{
		up = Vector3.Up;
		var tr = Scene.Trace.Ray( place + Vector3.Up * 50, place - Vector3.Up * 70 ).WithTag( "world" ).Run();
		if ( !tr.Hit || tr.StartedSolid || tr.Normal.z < 0.7f ) return place;
		up = tr.Normal;
		return tr.HitPosition;
	}

	/// <summary>Drives by hand after being knocked out of its lane, until it's back in it.</summary>
	void Recover( Traveller x, bool wagon )
	{
		var car = x.Vehicle;
		x.Off += Time.Delta;
		var place = car.WorldPosition + car.WorldRotation.Forward * x.Front;
		x.Along = x.Track.Nearest( place, x.Along );
		x.Track.Extend( x.Along + 90 * Inch );
		// They take a moment to get over it
		if ( x.Off < 1.6f ) { car.Controls = new( car.Speed > 40 ? -1 : 0, 0, car.Speed <= 40 ); (x.Speed, x.Reached) = (0, place); return; }
		var (lane, way) = x.Track.At( x.Along );
		var over = place - lane;
		var far = over.WithZ( 0 ).Length;
		var facing = car.WorldRotation.Forward.WithZ( 0 ).Normal.Dot( way.WithZ( 0 ).Normal );
		var level = car.WorldRotation.Up.z > 0.85f;
		// Not on another street above or below its own, nor with something between them
		var reaches = level && MathF.Abs( over.z ) < 80;
		// Close by and facing the right way, it can simply drive on, and ease over into its lane while it does
		if ( reaches && far < 150 && facing > 0.8f && MathF.Abs( car.Speed ) < 420 && Clear( place, lane + way * 60 ) )
		{
			(x.Loose, x.Held, x.Speed) = (false, 0, Math.Max( 0, car.Speed ));
			(x.Shift, x.Told) = (over.WithZ( 0 ), car.WorldPosition);
			return;
		}
		// On its side, fallen off its street, or getting nowhere: whoever's in it leaves it there
		if ( !level && x.Off > 5 || !reaches && x.Off > 9 || x.Tries > 3 || x.Off > 30 ) { Abandon( x ); return; }
		if ( !level ) { car.Controls = new( 0, 0, true ); return; }

		if ( place.Distance( x.Reached ) > 60 ) (x.Reached, x.Since) = (place, 0);
		else if ( (x.Since += Time.Delta) > 2.2f && x.Backing <= 0 && x.Room > 4 * Inch ) { (x.Since, x.Backing) = (0, 1.3f); x.Tries++; }

		var target = x.Track.At( x.Along + Math.Clamp( car.Speed * 0.9f, 170, 500 ) ).Place;
		var local = car.WorldTransform.PointToLocal( target );
		var behind = local.x < 0;
		var steer = car.Chassis.SteerFor( (local.x * local.x + local.y * local.y) / (2 * (MathF.Abs( local.y ) < 1 ? 1 : local.y)) );
		var most = Math.Min( x.Likes * 0.45f, MathF.Sqrt( 2 * 3 * Inch * Math.Max( 0, x.Room - 2 * Inch ) ) );
		if ( wagon ) { car.Controls = car.Rein( behind || x.Backing > 0 ? -60 : Math.Min( most, 180 ), behind ? -steer : steer ); x.Backing -= Time.Delta; return; }
		// Facing the wrong way or up against something, back up and turn round. Nobody drives on into a wall.
		var nose = car.WorldPosition + car.WorldRotation.Forward * car.Nose;
		if ( x.Backing <= 0 && car.Speed < 80 && !Clear( car.WorldPosition, nose + car.WorldRotation.Forward * 45 ) ) { x.Backing = 1.1f; x.Tries++; }
		x.Backing -= Time.Delta;
		var tail = car.WorldPosition - car.WorldRotation.Forward * (car.Tail + 50);
		if ( (behind || x.Backing > 0) && car.Speed < 80 ) car.Controls = Clear( car.WorldPosition, tail ) ? new( car.Speed < -110 ? 0 : -0.5f, -MathF.Sign( local.y ), false ) : new( 0.4f, MathF.Sign( local.y ), false );
		else car.Controls = new( Math.Clamp( (most - car.Speed) / 90, -1, 0.6f ), steer, false );
	}

	/// <summary>Whether there's nothing solid between two places a car might drive between.</summary>
	bool Clear( Vector3 from, Vector3 to )
	{
		var tr = Scene.Trace.Ray( from + Vector3.Up * 30, to + Vector3.Up * 30 ).WithTag( "world" ).Run();
		return !tr.Hit || tr.Normal.z > 0.6f;
	}

	/// <summary>Has the driver get out and walk away from it.</summary>
	void Abandon( Traveller x )
	{
		var car = x.Vehicle;
		car.Controls = new( 0, 0, true );
		car.Disturbed = null;
		travellers.Remove( x );
		dropped.Add( car.GameObject );
		if ( car.Wheel.Rider.IsValid() ) car.Empty( car.Wheel, thrown: false );
		if ( !x.Rider.IsValid() ) return;
		x.Rider.Upset = null;
		walkers.Add( new() { Person = x.Rider, Waits = 1 } );
	}

	void Ride( Traveller x )
	{
		var horse = x.Horse;
		if ( !x.Rider.IsValid() || x.Rider.Dead || !horse.Rider.IsValid() ) { horse.Told = null; if ( !x.Loose ) Disturb( x ); return; }
		if ( x.Loose ) { x.Off += Time.Delta; if ( x.Off > 9 ) (x.Loose, horse.Told) = (false, (horse.Motion.Yaw, 0)); else { horse.Told = null; return; } }
		x.Along = x.Track.Nearest( horse.WorldPosition, x.Along );
		var speed = Pace( x, 1.6f * Inch, 2.4f * Inch );
		var target = x.Track.At( x.Along + 90 + speed * 0.5f ).Place - horse.WorldPosition;
		horse.Told = (MathF.Atan2( target.y, target.x ).RadianToDegree(), speed);
		horse.Level = x.Track.At( x.Along ).Place.z;
	}

	// ---- On foot

	void NewWalker( RVec3 here, Vector3 eye )
	{
		if ( Spot( here, NearestWalker, FurthestWalker ) is not { } spot || FromCast( people, populace( here ).Walkers, Everyone, 26, DifferentPeople ) is not { } who ) return;
		var place = There( spot.Place );
		if ( Seen( place, 42 * Inch ) || !world.IsSolidAt( place ) || walkers.Any( x => x.Person.IsValid() && x.Person.WorldPosition.Distance( place ) < 90 ) ) return;
		var tr = Scene.Trace.Ray( place + Vector3.Up * 40, place - Vector3.Up * 60 ).WithTag( "world" ).Run();
		if ( !tr.Hit || tr.StartedSolid ) return;
		var person = Spawn<RagePerson>( who, tr.HitPosition, Rand() * 360 );
		person.Idles = false;
		walkers.Add( new() { Person = person, Waits = Rand() * 2 } );
	}

	/// <summary>Picks somewhere to stand: a pavement in the city, and in a town or village on the frontier.</summary>
	(RVec3 Place, (int, int) Piece)? Spot( RVec3 around, float nearest, float furthest )
	{
		var squares = walks.Squares;
		if ( squares.Length == 0 ) return null;
		var frontier = host.Game == Core.Graphics.RageGame.Rdr1;
		for ( var tries = 0; tries < 40; tries++ )
		{
			var square = squares[Game.Random.Int( squares.Length - 1 )];
			if ( walks.Tile( square ) is not { Pieces.Length: > 0 } tile ) continue;
			var piece = Game.Random.Int( tile.Pieces.Length - 1 );
			if ( tile.Pieces[piece].Count < 3 || !frontier && tile.Pieces[piece].Kind != 1 ) continue;
			var middle = tile.Middle( piece );
			var away = (middle - around).LengthSquared;
			if ( away < nearest * nearest || away > furthest * furthest || tile.Area( piece, frontier ) < 1.2f ) continue;
			if ( frontier && (!host.IsLived( middle ) || walks.Level( tile, piece ) < 0.96f || middle.Y > around.Y + 9) ) continue;
			return (middle, (square, piece));
		}
		return null;
	}

	/// <summary>Sees to it that somebody has somewhere to go.</summary>
	void Guide( Walker x )
	{
		if ( !x.Person.IsValid() || !x.Person.Ready || x.Person.Dead || x.Person.Down || x.Person.Fleeing ) { x.Way.Clear(); return; }
		if ( x.Person.Arrived is null ) x.Person.Arrived = ( _, there ) => { if ( there && x.Way.Count > 0 ) x.Way.RemoveAt( 0 ); else if ( !there ) { x.Way.Clear(); x.Waits = 0.5f; } };
		if ( x.Person.Goal is not null ) return;
		if ( x.Way.Count > 0 ) { x.Person.Pace = 1; x.Person.Goal = x.Way[0]; if ( x.Way.Count == 1 ) x.Waits = Rand() < 0.6f ? 0.2f : 2 + Rand() * 9; return; }
		x.Waits -= Time.Delta;
		if ( x.Waits > 0 || x.Asking || asking >= 2 ) return;

		var here = Metres( x.Person.WorldPosition );
		if ( walks.At( here, 1.6f ) is not { } start || Spot( here, 14, 60 ) is not { } goal ) { x.Waits = 1.5f; x.Person.Idles = walks.At( here, 1.6f ) is null; return; }
		(x.Asking, asking) = (true, asking + 1);
		_ = Ask();

		async Task Ask()
		{
			var (map, frontier) = (walks, host.Game == Core.Graphics.RageGame.Rdr1);
			List<RVec3> way = null;
			try
			{
				way = await GameTask.RunInThreadAsync( () => host.Try( "finding the way", () => map.Route( here, start, goal.Place, goal.Piece,
					// They'll cross the street, but would rather not walk down the middle of it
					( tile, piece ) => frontier ? map.Level( tile, piece ) < 0.8f ? 0 : 1 : tile.Pieces[piece].Kind == 1 ? 1 : 8 ) ) );
			}
			finally { x.Asking = false; asking--; }
			if ( way is null || !this.IsValid() ) { x.Waits = 1 + Rand() * 2; return; }
			x.Way = [.. way.Skip( 1 ).Select( There )];
		}
	}

	/// <summary>An animal going about its business, well away from any town.</summary>
	void NewAnimal( Crowd crowd, RVec3 here, Vector3 eye )
	{
		if ( crowd.Wild.Count == 0 || host.IsLived( here ) || host.Shelf.Reading > 0 ) return;
		var turn = Rotation.FromYaw( Rand() * 360 ).Forward;
		var place = eye + turn * (50 + Rand() * 35) * Inch;
		if ( host.IsLived( Metres( place ) ) || Seen( place, 70 * Inch ) || !world.IsSolidAt( place ) ) return;
		var tr = Scene.Trace.Ray( place + Vector3.Up * 2500, place - Vector3.Up * 2500 ).WithTag( "world" ).Run();
		if ( !tr.Hit || tr.Normal.z < 0.85f || Crowd.Pick( crowd.Wild, Rand() ) is not { } name ) return;
		if ( host.Shelf.Ready( name ) is null && wild.Select( x => x.IsValid() ? x.Named : null ).Distinct().Count() > 2 ) return;
		wild.Add( Spawn<RageAnimal>( name, tr.HitPosition, Rand() * 360 ) );
	}
}
