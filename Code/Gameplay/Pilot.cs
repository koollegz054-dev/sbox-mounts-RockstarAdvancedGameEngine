using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.World;

namespace RageMounts.Gameplay;

/// <summary>
/// Drives a car, or steers a horse, to somewhere that can keep moving. It takes the streets while that's far off, slows down
/// for corners and whatever's in front, backs out when it's stuck, and goes straight there once nothing's in between.
/// </summary>
internal sealed class Pilot
{
	const float Inch = RageAxes.InchesPerMetre;

	readonly RageVehicle car;
	readonly RageAnimal horse;
	RageBody Body => car as RageBody ?? horse;

	/// <summary>Where to, and how fast at most, in metres a second.</summary>
	public Vector3 To { get; set; }
	public float Top { get; set; } = 24;
	/// <summary>Metres from it to stop at. Nothing doesn't stop at all, and runs into whatever's there.</summary>
	public float Stop { get; set; } = 7;
	/// <summary>Whether to keep to the streets even when it could go straight there.</summary>
	public bool Polite { get; set; }
	public float Away => Body.IsValid() ? (To - Body.WorldPosition).WithZ( 0 ).Length / Inch : float.MaxValue;
	/// <summary>Seconds it hasn't got anywhere, although it should have.</summary>
	public float Stuck { get; private set; }
	public bool There => Stop > 0 && Away < Stop + 1.5f;

	RoadRoute route;
	readonly List<(float X, float Y)> rest = [];
	Vector3 end;
	bool asking, direct, gliding, fresh;
	/// <summary>Metres along the way, and metres a second, for as long as it only glides along it.</summary>
	float gone, pace;
	float ask, look, backs, blocked, still, swerve, astray, side = 1;

	public Pilot( RageVehicle car ) => this.car = car;
	public Pilot( RageAnimal horse ) => this.horse = horse;

	float Speed => car.IsValid() ? car.Speed : horse.Speed;

	public void Update( float delta )
	{
		if ( !Body.IsValid() || !Body.Ready || delta <= 0 || RageWorld.Current?.Streets is not { } streets ) return;
		var here = Body.WorldPosition;
		var ahead = car.IsValid() ? car.WorldRotation.Forward.WithZ( 0 ).Normal : Rotation.FromYaw( horse.Motion.Yaw ).Forward;
		var speed = Speed;
		ask -= delta;
		look -= delta;
		if ( look <= 0 )
		{
			look = 0.2f;
			direct = Away < (Polite ? Stop + 6 : 60) && Open( here, To, 26 );
			if ( route is not null && (astray = streets.Follow( route, here, rest )) > 14 ) (route, astray) = (null, 0);
			Watch( here, ahead, speed );
		}
		if ( gliding ) direct = false;
		if ( !direct && !asking && ask <= 0 && streets.Free && (route is null || end.Distance( To ) > Math.Max( 25 * Inch, (To - here).Length * 0.2f )) ) _ = Ask( streets, here, ahead );

		if ( gliding ) { (Stuck, still, backs) = (0, 0, 0); return; }
		if ( horse.IsValid() ) horse.Level = route is null ? null : streets.On( route, route.Gone ).z;
		// Nothing to drive on yet, and no way that leads anywhere
		if ( car.IsValid() && !RageWorld.Current.IsSolidAt( here ) ) { Stuck += delta; car.Controls = new( 0, 0, true ); return; }
		// Some way ahead on it, further the faster it goes
		var reach = (car.IsValid() ? 7 : 4) + MathF.Abs( speed ) / Inch * 0.55f;
		var target = To;
		var sharp = 0f;
		if ( !direct && route is not null && rest.Count > 1 )
		{
			target = Along( streets, reach, here.z );
			var first = (Along( streets, 5, here.z ) - here).WithZ( 0 );
			foreach ( var further in new[] { 14f, 26, 40 } )
			{
				var bend = (Along( streets, further + 6, here.z ) - Along( streets, further, here.z )).WithZ( 0 );
				if ( bend.Length > 1 && first.Length > 1 ) sharp = Math.Max( sharp, MathF.Abs( Angle( first, bend ) ) * (further / Math.Max( 8, MathF.Abs( speed ) / Inch * 1.5f ) > 1.4f ? 0.5f : 1) );
			}
		}
		var off = (target - here).WithZ( 0 );
		var turn = off.Length > 1 ? Angle( ahead, off ) : 0;
		sharp = Math.Max( sharp, MathF.Abs( turn ) );
		var wanted = Math.Min( Top, blocked ) * Inch;
		wanted = Math.Min( wanted, MathX.Lerp( Top, 6.5f, Math.Clamp( (sharp - 12) / 65, 0, 1 ) ) * Inch );
		// Back lanes are only just wide enough for it
		if ( !direct && route is not null ) wanted = Math.Min( wanted, MathX.Lerp( Top, 7, Math.Clamp( (astray - 1.5f) / 4, 0, 1 ) ) * Inch );
		if ( !direct && MathF.Abs( turn ) > 80 ) wanted = Math.Min( wanted, 4.5f * Inch );
		if ( Stop > 0 ) wanted = Away < Stop ? 0 : Math.Min( wanted, MathF.Sqrt( 2 * 5.5f * Math.Max( 0.2f, Away - Stop ) ) * Inch );

		var going = wanted > 60 && MathF.Abs( speed ) < 40;
		still = going ? still + delta : Math.Max( 0, still - delta * 2 );
		Stuck = going || backs > 0 ? Stuck + delta : 0;
		if ( horse.IsValid() )
		{
			if ( still > 1.2f ) (still, swerve, side) = (0, 1.4f, -side);
			swerve -= delta;
			horse.Told = (horse.Motion.Yaw + Math.Clamp( swerve > 0 ? 80 * side : turn, -120, 120 ), wanted);
			return;
		}
		// The same way twice running wouldn't get it anywhere either
		if ( still > 1.5f && backs <= 0 ) (side, still, backs) = (backs > -8 ? -side : 1, 0, 1.5f);
		// Turning round takes it back and forth where the street isn't wide enough
		var round = !direct && route is not null && MathF.Abs( turn ) > 65;
		if ( round && backs < -1.4f && astray > 4.2f ) (backs, side) = (1.7f, 1);
		if ( backs > 0 )
		{
			backs -= delta;
			// Away from whatever it is, with the wheels the other way so it ends up pointing past it
			car.Controls = new( speed < -4.5f * Inch ? 0 : -0.8f, (turn > 0 ? -1 : 1) * side, false );
			return;
		}
		backs -= delta;
		var lag = MathF.Max( 1, off.Length );
		var bends = MathF.Abs( turn ) < 1 ? 1e6f : lag / (2 * MathF.Abs( MathF.Sin( Math.Clamp( turn, -89, 89 ).DegreeToRadian() ) ));
		var steer = car.Chassis.SteerFor( bends ) * MathF.Sign( turn );
		if ( swerve != 0 ) steer = Math.Clamp( steer + swerve, -1, 1 );
		car.Controls = wanted <= 0 && speed < 60 ? new( 0, steer, true ) : new( Math.Clamp( (wanted - speed) / (3.5f * Inch), -1, 1 ), steer, false );
	}

	/// <summary>Takes a car along the streets by itself for as long as it's where the map has no ground yet, as that only comes near the player. Call it every physics step.</summary>
	public void Glide( float delta )
	{
		if ( !car.IsValid() || !car.Ready || delta <= 0 || RageWorld.Current is not { Streets: { } streets } world ) return;
		var ahead = car.WorldRotation.Forward;
		if ( world.IsSolidAt( car.WorldPosition ) && world.IsSolidAt( car.WorldPosition + ahead * 9 * Inch ) )
		{
			if ( gliding ) car.Loosen();
			gliding = false;
			return;
		}
		if ( route is null || !car.Wheel.Rider.IsValid() ) return;
		var first = !gliding;
		if ( first ) (gliding, pace) = (true, Math.Max( 0, car.Speed / Inch ));
		if ( first || fresh ) gone = route.Gone;
		fresh = false;
		var (here, next) = (streets.On( route, gone ), streets.On( route, gone + 4 ));
		var bend = streets.On( route, gone + 16 ) - streets.On( route, gone + 12 );
		var way = next - here;
		if ( way.Length < 1 ) { car.Rail( car.WorldTransform.WithScale( 1 ), 0, 0, false ); return; }
		var turn = bend.Length > 1 ? Angle( way, bend ) : 0;
		var wanted = MathX.Lerp( Top * 0.8f, 7, Math.Clamp( MathF.Abs( turn ) / 60, 0, 1 ) );
		if ( !first && MathF.Abs( Angle( ahead, way ) ) > 50 ) (wanted, pace) = (4, Math.Min( pace, 6 ));
		pace += Math.Clamp( wanted - pace, -9 * delta, 5 * delta );
		gone = Math.Min( gone + pace * delta, Math.Max( 0, route.Length - 1 ) );
		var rotation = Rotation.Slerp( first ? Rotation.LookAt( way.Normal ) : car.WorldRotation, Rotation.LookAt( way.Normal ), Math.Min( 1, delta * 6 ) );
		var stands = car.Chassis.Wheels.Count > 0 ? car.Chassis.Wheels.Min( w => w.Rest.Position.z - w.Radius ) : 0;
		car.Rail( new Transform( here - Vector3.Up * stands, rotation ), pace * Inch, Math.Clamp( turn, -30, 30 ), first );
	}

	static float Angle( Vector3 from, Vector3 to ) => MathX.DeltaDegrees( MathF.Atan2( from.y, from.x ).RadianToDegree(), MathF.Atan2( to.y, to.x ).RadianToDegree() );

	/// <summary>Where it'll be after so many metres of what's left of the way.</summary>
	Vector3 Along( Streets streets, float metres, float height )
	{
		for ( var i = 1; i < rest.Count; i++ )
		{
			var (a, b) = (rest[i - 1], rest[i]);
			var length = MathF.Sqrt( (b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y) );
			if ( length >= metres ) { var t = metres / Math.Max( 0.01f, length ); return streets.Point( (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t), height ); }
			metres -= length;
		}
		return To;
	}

	/// <summary>Whether nothing solid stands between two places.</summary>
	bool Open( Vector3 from, Vector3 to, float wide )
	{
		if ( MathF.Abs( from.z - to.z ) > 160 ) return false;
		return !Body.Scene.Trace.Ray( from + Vector3.Up * 38, to + Vector3.Up * 38 ).Radius( wide ).WithTag( "world" ).Run().Hit;
	}

	/// <summary>Slows it down for whatever's right in front, or steers round that.</summary>
	void Watch( Vector3 here, Vector3 ahead, float speed )
	{
		(blocked, swerve) = (float.MaxValue, car.IsValid() ? 0 : swerve);
		if ( car is null || speed < 60 ) return;
		var from = here + Vector3.Up * 26 + ahead * car.Nose;
		var reach = Math.Clamp( speed * 0.9f, 120, 1100 );
		var tr = Body.Scene.Trace.Ray( from, from + ahead * reach ).Radius( car.Width * 0.42f ).IgnoreGameObjectHierarchy( car.GameObject ).WithoutTags( "trigger", "ragefolk", "player", WorldDoors.Tag ).Run();
		if ( !tr.Hit || tr.StartedSolid || tr.Normal.z > 0.6f ) return;
		// Whoever it's after may well be hit
		if ( Stop <= 0 && tr.HitPosition.Distance( To ) < 6 * Inch ) return;
		var its = tr.Component?.GetComponentInParent<RageVehicle>() is { Body: { } other } && other.IsValid() ? Math.Max( 0, Vector3.Dot( other.Velocity, ahead ) ) : 0;
		blocked = Math.Max( 3, (its + tr.Distance * 0.8f) / Inch );
		// Walls are gone round by keeping to the road, and only what stands on that by leaving it
		if ( tr.Component?.GetComponentInParent<RageVehicle>() is null ) return;
		var right = Rotation.FromYaw( -90 ) * ahead;
		var clear = new[] { 1f, -1 }.Where( x => !Body.Scene.Trace.Ray( from + right * x * car.Width, from + right * x * car.Width * 1.15f + ahead * reach ).Radius( car.Width * 0.4f ).IgnoreGameObjectHierarchy( car.GameObject ).WithoutTags( "trigger", "ragefolk", "player", WorldDoors.Tag ).Run().Hit ).ToArray();
		// Steering to the left is positive
		if ( clear.Length > 0 ) swerve = -0.4f * clear[0];
	}

	async Task Ask( Streets streets, Vector3 here, Vector3 ahead )
	{
		(asking, ask) = (true, 2);
		try
		{
			var to = To;
			var found = await streets.Drive( here, ahead, to );
			(route, end) = (found, to);
			if ( found is not null ) (astray, fresh) = (streets.Follow( found, Body.IsValid() ? Body.WorldPosition : here, rest ), true);
		}
		finally { asking = false; }
	}
}
