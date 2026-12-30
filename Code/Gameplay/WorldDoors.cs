using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.World;

namespace RageMounts.Gameplay;

/// <summary>
/// The doors and gates of a map. As in both games there's no button for them: they swing away from whoever walks, rides or
/// drives into them, whichever side that's from, and fall shut again behind them. Garage doors go up for whoever's in front.
/// Where a door hangs isn't written anywhere, but its model says: it was made around its hinges.
/// </summary>
internal sealed class WorldDoors( RageWorld world )
{
	/// <summary>On whatever moves out of the way by itself, so nobody has to walk around it.</summary>
	public const string Tag = "ragedoor";

	/// <summary>Seconds between looking for who's near which door, and how near that is.</summary>
	const float LookEvery = 0.25f, Near = 320, Solid = 2400;
	/// <summary>Degrees a door opens at most, and goes in a second when it's pushed.</summary>
	const float Widest = 96, Pushed = 420;
	/// <summary>Seconds a door stays where it was left before it falls shut.</summary>
	const float Lingers = 0.45f;
	/// <summary>How hard the hinges pull it shut, and what stops it. A saloon's swing through a few times.</summary>
	const float Pull = 16, Brake = 6.5f, SaloonPull = 46, SaloonBrake = 2.6f;
	/// <summary>Inches in front of a garage that open it, on foot and in a car, and the seconds that takes.</summary>
	const float GarageReach = 90, GarageCarReach = 330, GarageTakes = 1.6f;
	const float LeastThickness = 2.5f;

	internal sealed class Door
	{
		public int Node;
		public string Name;
		/// <summary>Where it is when it's shut.</summary>
		public Transform At;
		public BBox Box;
		/// <summary>Where it turns, in its own space, how wide and thick it is, and the angle it lies at when it's shut.</summary>
		public Vector3 Hinge;
		public float Width, Thick, Lies;
		public DoorShape Shape;
		public bool Saloon;
		/// <summary>How far it's open: degrees, or for a garage from 0 to 1.</summary>
		public float Open, Speed, Left = 99;
		/// <summary>Which way a garage door tips.</summary>
		public float Way = 1;
		public GameObject Body;
		public SceneObject[] Seen;
	}

	/// <summary>Somebody or something that opens doors by going through them.</summary>
	sealed class Pusher
	{
		public GameObject Who;
		public float Radius, Height;
		public float[] Along;
		public bool Drives;
		public Vector3 Was, Speed;
		public bool Known;
	}

	readonly Dictionary<int, Door> doors = [];
	readonly List<Door> near = [];
	readonly Dictionary<GameObject, Pusher> pushers = [];
	readonly HashSet<string> told = [];
	float next;

	public int Count => doors.Count;
	internal IEnumerable<Door> All => doors.Values;

	/// <summary>Takes charge of a door that's been put in the scene.</summary>
	public void Add( int node, string name, Transform at, BBox box, params SceneObject[] seen )
	{
		if ( doors.ContainsKey( node ) || box.Size.Length < 1 ) return;
		var door = new Door { Node = node, Name = name, At = at, Box = box, Seen = seen, Saloon = name.Contains( "saloon" ) };
		(door.Shape, door.Hinge, door.Width, door.Thick, door.Lies) = Hang( box );
		// A hatch or something lying about isn't hung like a door
		if ( Vector3.Dot( at.Rotation.Up, Vector3.Up ) < 0.95f ) door.Shape = DoorShape.Fixed;
		doors[node] = door;
		if ( told.Add( name ) && told.Count <= 40 && (door.Shape != DoorShape.Hinged || world.Host.Game == RageGame.Rdr1) )
			world.Host.Say( $"door '{name}' is {box.Size.x / RageAxes.InchesPerMetre:0.00} by {box.Size.y / RageAxes.InchesPerMetre:0.00} by {box.Size.z / RageAxes.InchesPerMetre:0.00} m around {box.Center.x / RageAxes.InchesPerMetre:0.00}, {box.Center.y / RageAxes.InchesPerMetre:0.00}, and {(door.Shape == DoorShape.Fixed ? "stays shut" : "goes up")}" );
	}

	/// <summary>Works out from a door's shape how it hangs.</summary>
	internal static (DoorShape Shape, Vector3 Hinge, float Width, float Thick, float Lies) Hang( BBox box )
	{
		const float metre = RageAxes.InchesPerMetre;
		var size = box.Size;
		var alongX = size.x >= size.y;
		var (width, thick) = alongX ? (size.x, size.y) : (size.y, size.x);
		var (low, high, middle) = alongX ? (box.Mins.x, box.Maxs.x, box.Center.y) : (box.Mins.y, box.Maxs.y, box.Center.x);
		if ( thick > 0.62f * metre || width < 0.4f * metre || width > 9.5f * metre || size.z < 0.6f * metre ) return (DoorShape.Fixed, default, width, thick, 0);
		var centred = MathF.Abs( low + high ) < width * 0.3f;
		// Nothing that wide swings on one side of it
		if ( centred && width > 2.3f * metre ) return (DoorShape.Lifts, default, width, thick, alongX ? 0 : 90);
		var atLow = centred || MathF.Abs( low ) <= MathF.Abs( high );
		var edge = atLow ? low : high;
		// Handles and hinges can stick out a little past where it turns
		if ( MathF.Abs( edge ) < width * 0.12f ) edge = 0;
		// Its hinges are at its own middle, unless it was made beside itself
		if ( MathF.Abs( middle ) < thick ) middle = 0;
		var hinge = alongX ? new Vector3( edge, middle, 0 ) : new Vector3( middle, edge, 0 );
		return (DoorShape.Hinged, hinge, atLow ? high - edge : edge - low, thick, alongX ? atLow ? 0 : 180 : atLow ? 90 : -90);
	}

	/// <summary>It's made of something else now that looks the same. See <see cref="PageBook"/>.</summary>
	public void Renew( int node, params SceneObject[] seen ) { if ( doors.TryGetValue( node, out var door ) ) door.Seen = seen; }

	public void Remove( int node )
	{
		if ( !doors.Remove( node, out var door ) ) return;
		near.Remove( door );
		door.Body?.Destroy();
	}

	public void Update( Vector3 eye )
	{
		if ( RealTime.Now > next ) { next = RealTime.Now + LookEvery; Look( eye ); }
		if ( near.Count == 0 ) return;
		var delta = Math.Clamp( Time.Delta, 0.001f, 0.1f );
		foreach ( var one in pushers.Values )
		{
			if ( !one.Who.IsValid() ) continue;
			var at = one.Who.WorldPosition;
			var speed = (at - one.Was) / delta;
			// Whoever is put somewhere else didn't run there
			(one.Speed, one.Was, one.Known) = (one.Known && speed.Length < 3000 ? Vector3.Lerp( one.Speed, speed, 0.5f ) : default, at, true);
		}
		foreach ( var door in near ) if ( door.Shape == DoorShape.Lifts ) Lift( door, delta ); else if ( door.Shape == DoorShape.Hinged ) Swing( door, delta );
	}

	/// <summary>Finds out who's around and which doors they're near, and gives those something to bump into.</summary>
	void Look( Vector3 eye )
	{
		var scene = world.Scene;
		foreach ( var gone in pushers.Where( x => !x.Key.IsValid() || !x.Key.Active ).Select( x => x.Key ).ToArray() ) pushers.Remove( gone );
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
			// In a car, it's the car that opens them
			if ( player.GetComponentInParent<BaseChair>() is null ) Know( player.GameObject, 15, 72, false, 0 ); else pushers.Remove( player.GameObject );
		foreach ( var pawn in scene.GetAllComponents<RagePawn>() ) Know( pawn.GameObject, 13, pawn.Height, false, 0 );
		foreach ( var person in scene.GetAllComponents<RagePerson>() )
			if ( person.Dead || person.Chair.IsValid() ) pushers.Remove( person.GameObject ); else Know( person.GameObject, 13, 70, false, 0 );
		foreach ( var animal in scene.GetAllComponents<RageAnimal>() ) if ( animal.Dead ) pushers.Remove( animal.GameObject ); else Know( animal.GameObject, 17, 80, false, -34, 0, 34 );
		foreach ( var car in scene.GetAllComponents<RageVehicle>() )
			if ( car.Ready ) { var half = car.Width / 2; Know( car.GameObject, half, 70, true, half - car.Tail, 0, car.Nose - half ); }

		near.Clear();
		foreach ( var door in doors.Values )
		{
			var place = door.At.PointToWorld( door.Box.Center );
			if ( door.Body is null && (place - eye).Length < Solid ) Embody( door );
			var busy = door.Open != 0 || door.Speed != 0;
			if ( !busy ) foreach ( var one in pushers.Values ) if ( (one.Who.WorldPosition - place).Length < Near + door.Width + (one.Drives ? GarageCarReach : 0) ) { busy = true; break; }
			if ( busy ) near.Add( door );
		}
	}

	void Know( GameObject who, float radius, float height, bool drives, params float[] along )
	{
		if ( !pushers.TryGetValue( who, out var known ) ) pushers[who] = known = new() { Who = who };
		(known.Radius, known.Height, known.Along, known.Drives) = (radius, height, along, drives);
	}

	/// <summary>Makes it solid. It's a thing of its own rather than a part of the ground, as it moves.</summary>
	void Embody( Door door )
	{
		var body = new GameObject( world.GameObject, false, "Door" );
		body.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		// One that never opens is a wall like any other, and a garage's takes a moment
		body.Tags.Add( door.Shape switch { DoorShape.Hinged => Tag, DoorShape.Lifts => "solid", _ => "world" } );
		body.WorldTransform = Now( door );
		var box = body.AddComponent<BoxCollider>();
		(box.Center, box.Scale) = (door.Box.Center, new Vector3( Math.Max( door.Box.Size.x, LeastThickness ), Math.Max( door.Box.Size.y, LeastThickness ), door.Box.Size.z ));
		box.Static = door.Shape == DoorShape.Fixed;
		box.Surface = Surface.FindByName( door.Name.Contains( "gate" ) || door.Name.Contains( "gar" ) || door.Name.Contains( "gdoor" ) || door.Name.Contains( "pris" ) ? "metal" : "wood" );
		body.Enabled = true;
		door.Body = body;
	}

	void Swing( Door door, float delta )
	{
		var (from, held) = (door.Open, false);
		var wanted = door.Open;
		foreach ( var one in pushers.Values )
		{
			if ( !one.Who.IsValid() ) continue;
			foreach ( var along in one.Along )
			{
				if ( Push( door, one, along, wanted ) is not { } angle ) continue;
				(wanted, held) = (angle, true);
			}
		}
		if ( held )
		{
			door.Left = 0;
			door.Open += Math.Clamp( wanted - door.Open, -Pushed * delta, Pushed * delta );
			door.Speed = (door.Open - from) / delta * 0.35f;
		}
		else if ( (door.Left += delta) > (door.Saloon ? 0 : Lingers) && (door.Open != 0 || door.Speed != 0) )
		{
			var (pull, brake) = door.Saloon ? (SaloonPull, SaloonBrake) : (Pull, Brake);
			door.Speed += (-door.Open * pull - door.Speed * brake) * delta;
			door.Open = Math.Clamp( door.Open + door.Speed * delta, -Widest, Widest );
			// Only a saloon's go past the middle
			if ( !door.Saloon && from != 0 && MathF.Sign( door.Open ) != MathF.Sign( from ) || MathF.Abs( door.Open ) < 0.3f && MathF.Abs( door.Speed ) < 4 ) (door.Open, door.Speed) = (0, 0);
		}
		if ( door.Open != from ) Place( door );
	}

	/// <summary>The angle a door has to be at for somebody to have room, or null if they aren't in its way.</summary>
	static float? Push( Door door, Pusher one, float along, float open )
	{
		var world = one.Who.WorldPosition + one.Who.WorldRotation.Forward * along;
		var here = door.At.PointToLocal( world );
		if ( here.z > door.Box.Maxs.z - 4 || here.z + one.Height < door.Box.Mins.z + 4 ) return null;
		var speed = door.At.Rotation.Inverse * one.Speed;
		var off = new Vector2( here.x - door.Hinge.x, here.y - door.Hinge.y );
		var moves = new Vector2( speed.x, speed.y );
		return Angle( off, moves, one.Radius, door.Lies, door.Width, door.Thick, open );
	}

	/// <summary>
	/// Works out how far a door has to turn for a round thing beside it.
	/// </summary>
	/// <param name="off">Where it is from the hinges.</param>
	/// <param name="moves">Where it goes in a second.</param>
	internal static float? Angle( Vector2 off, Vector2 moves, float radius, float lies, float width, float thick, float open )
	{
		var (sin, cos) = MathF.SinCos( (lies + open).DegreeToRadian() );
		// How far beside the door it is, and which side it came from
		float Beside( Vector2 p ) => cos * p.y - sin * p.x;
		var room = radius + Math.Min( thick, 5 ) / 2 + 3;
		var side = Beside( off - moves * 0.12f ) >= 0 ? 1 : -1;
		var soon = off + moves * 0.09f;
		// It's in the way now or in a moment, or went through it since the last time
		if ( Beside( off ) * side > room && Beside( soon ) * side > room ) return null;
		var place = Beside( soon ) * side < Beside( off ) * side ? soon : off;
		var out1 = cos * place.x + sin * place.y;
		if ( out1 < -radius * 0.3f || out1 > width + radius * 0.5f || (cos * off.x + sin * off.y) is var out2 && (out2 < -radius * 1.5f || out2 > width + radius * 1.5f) ) return null;
		var away = place.Length;
		if ( away < 0.1f ) return null;
		var there = MathF.Atan2( place.y, place.x ).RadianToDegree() - lies;
		var clear = MathF.Asin( Math.Clamp( room / away, 0, 1 ) ).RadianToDegree();
		// From one side it turns one way, and from the other the other
		var angle = Math.Clamp( Turned( there - side * clear, open ), -Widest, Widest );
		return side > 0 ? Math.Min( open, angle ) : Math.Max( open, angle );
	}

	/// <summary>The same angle, as near to another as it gets.</summary>
	static float Turned( float angle, float to )
	{
		while ( angle - to > 180 ) angle -= 360;
		while ( angle - to < -180 ) angle += 360;
		return angle;
	}

	void Lift( Door door, float delta )
	{
		var wanted = false;
		foreach ( var one in pushers.Values )
		{
			if ( !one.Who.IsValid() ) continue;
			var here = door.At.PointToLocal( one.Who.WorldPosition );
			var (along, beside) = door.Lies == 0 ? (here.x - door.Box.Center.x, here.y - door.Box.Center.y) : (here.y - door.Box.Center.y, here.x - door.Box.Center.x);
			if ( MathF.Abs( along ) > door.Width / 2 + 20 || here.z > door.Box.Maxs.z || here.z < door.Box.Mins.z - 90 || MathF.Abs( beside ) > (one.Drives ? GarageCarReach : GarageReach) ) continue;
			// Traffic that only passes by doesn't live there
			if ( one.Drives && one.Speed.Length > 40 && !Player( one.Who ) ) continue;
			wanted = true;
			// It tips away from whoever wants in
			if ( door.Open == 0 ) door.Way = beside > 0 ? -1 : 1;
		}
		if ( wanted ) door.Left = 0; else door.Left += delta;
		var before = door.Open;
		door.Open = Math.Clamp( door.Open + (wanted ? delta : door.Left > 1.5f ? -delta : 0) / GarageTakes, 0, 1 );
		if ( door.Open != before ) Place( door );
	}

	static bool Player( GameObject car ) => car.GetComponentInChildren<PlayerController>() is not null;

	/// <summary>Where a door is, as far as it's open now.</summary>
	static Transform Now( Door door )
	{
		if ( door.Open == 0 || door.Shape == DoorShape.Fixed ) return door.At;
		var (hinge, turn) = (door.Hinge, Rotation.FromYaw( door.Open ));
		if ( door.Shape == DoorShape.Lifts )
		{
			// Round its upper edge, a little below the ceiling
			var angle = MathX.Lerp( 0, 86, door.Open * door.Open * (3 - 2 * door.Open) ) * door.Way;
			hinge = door.Box.Center.WithZ( door.Box.Maxs.z - 3 );
			turn = door.Lies == 0 ? Rotation.FromRoll( angle ) : Rotation.FromPitch( -angle );
		}
		return new Transform( door.At.PointToWorld( hinge - turn * hinge ), door.At.Rotation * turn );
	}

	static void Place( Door door )
	{
		var at = Now( door );
		foreach ( var one in door.Seen ) if ( one is not null && one.IsValid() ) one.Transform = at;
		if ( door.Body.IsValid() ) door.Body.WorldTransform = at;
	}

	public void Close()
	{
		foreach ( var door in doors.Values ) door.Body?.Destroy();
		doors.Clear();
		near.Clear();
		pushers.Clear();
	}
}

/// <summary>How a door opens.</summary>
internal enum DoorShape { Hinged, Lifts, Fixed }
