using RageMounts.Core.Driving;

namespace RageMounts.Gameplay;

/// <summary>What the driver is doing with the controls.</summary>
/// <param name="Throttle">From -1, full reverse or braking, to 1.</param>
/// <param name="Steer">From -1, all the way right, to 1, left.</param>
internal readonly record struct Controls( float Throttle, float Steer, bool Handbrake );

/// <summary>How a body is moving, in the world.</summary>
internal readonly record struct Moving( Transform Place, Vector3 Balance, Vector3 Velocity, Vector3 Spin )
{
	public Vector3 At( Vector3 point ) => Velocity + Vector3.Cross( Spin, point - Balance );
}

/// <summary>The ground under a wheel.</summary>
internal readonly record struct Contact( bool Hit, Vector3 Place, Vector3 Normal, float Distance, float Grip );

/// <summary>
/// The wheels, springs, engine and tyres of a vehicle, worked out from its game's own figures. It only says how hard to
/// push where. <see cref="RageVehicle"/> asks s&amp;box what's under each wheel and does the pushing.
/// </summary>
internal sealed class Chassis
{
	const float Inch = Core.RageAxes.InchesPerMetre;
	/// <summary>Everything is as big as it is in the games, so things fall as they do there and not as s&amp;box's players do.</summary>
	public const float Gravity = 9.81f * 1.2f * Inch;

	public sealed class Wheel
	{
		public string Bone;
		/// <summary>Where the middle of it is on the model, with the vehicle standing still.</summary>
		public Transform Rest;
		public float Radius;
		public bool Front, Left;
		/// <summary>How far up it is from there, and how fast it's turning, in radians a second.</summary>
		public float Travel, Turning, Angle;
		public bool Down;
		/// <summary>How fast it slides over the ground, for smoke and squeals.</summary>
		public float Slip;
		internal float Load, Seen;
	}

	public CarHandling Handling { get; }
	public IReadOnlyList<Wheel> Wheels { get; }
	readonly float wheelbase;
	/// <summary>The share of its weight on the front wheels when it isn't moving.</summary>
	readonly float weightFront;

	/// <summary>How far the front wheels are turned, in degrees to the left.</summary>
	public float Steering { get; private set; }
	/// <summary>How much quicker than usual it answers to the wheel, and it holds the road a little better then too.</summary>
	public float Nimble { get; set; } = 1;
	public int Gear { get; private set; }
	public bool Reversing { get; private set; }
	public bool Braking { get; private set; }
	/// <summary>From 0, ticking over, to 1.</summary>
	public float Revs { get; private set; }
	/// <summary>Inches a second forwards.</summary>
	public float Speed { get; private set; }
	public int Grounded { get; private set; }
	float gearFor;

	/// <param name="balance">Where the weight is on the model, in s&amp;box's axes.</param>
	public Chassis( CarHandling handling, IReadOnlyList<Wheel> wheels, Vector3 balance )
	{
		(Handling, Wheels) = (handling, wheels);
		var front = wheels.Where( x => x.Front ).Select( x => x.Rest.Position.x ).DefaultIfEmpty( 50 ).Average();
		var back = wheels.Where( x => !x.Front ).Select( x => x.Rest.Position.x ).DefaultIfEmpty( -50 ).Average();
		wheelbase = Math.Max( 20, front - back );
		weightFront = Math.Clamp( (balance.x - back) / wheelbase, 0.2f, 0.8f );
	}

	/// <summary>The most the front wheels can usefully turn at a speed. Any further and they'd only slide.</summary>
	public float LockAt( float speed )
	{
		var held = MathF.Atan( wheelbase * Handling.Grip * Gravity / Math.Max( 1, speed * speed ) ) * (180 / MathF.PI);
		return Math.Min( Handling.Lock, Handling.Leans ? held * 0.7f + 0.5f : held + Handling.SlipAngle * 0.6f );
	}

	/// <summary>How far to turn the wheel, from -1 to 1, to go round a circle. Positive is to the left.</summary>
	public float SteerFor( float radius ) => Math.Clamp( MathF.Atan( wheelbase / radius ) * (180 / MathF.PI) / LockAt( MathF.Abs( Speed ) ), -1, 1 );

	/// <summary>Works out one step of the physics.</summary>
	/// <param name="ground">What's below a point, along a direction, for a distance.</param>
	/// <param name="push">Called with where to push and how hard.</param>
	/// <param name="twist">Called with how hard to turn it, and about what.</param>
	public void Step( in Moving body, float mass, Controls controls, float delta, Func<Vector3, Vector3, float, Contact> ground, Action<Vector3, Vector3> push, Action<Vector3> twist )
	{
		var (up, ahead, left) = (body.Place.Rotation.Up, body.Place.Rotation.Forward, body.Place.Rotation.Left);
		Speed = Vector3.Dot( body.Velocity, ahead );
		var speed = MathF.Abs( Speed );
		var wanted = controls.Steer * LockAt( speed );
		// Quicker back to the middle than away from it
		var turning = delta * 110 * Nimble;
		Steering += Math.Clamp( wanted - Steering, -turning, turning ) * (wanted * Steering < 0 || MathF.Abs( wanted ) < MathF.Abs( Steering ) ? 1.6f : 1);

		var (pull, brake) = Work( controls, delta );
		Grounded = 0;
		var level = Vector3.Zero;
		int fronts = Wheels.Count( x => x.Front ), backs = Wheels.Count - fronts;
		foreach ( var wheel in Wheels )
		{
			var share = wheel.Front ? weightFront / Math.Max( 1, fronts ) : (1 - weightFront) / Math.Max( 1, backs );
			if ( fronts == 0 || backs == 0 ) share = 1f / Wheels.Count;
			var weight = mass * Gravity * share;
			float highest = Handling.Up * Inch, lowest = Handling.Down * Inch;
			var from = body.Place.PointToWorld( wheel.Rest.Position ) + up * highest;
			var under = ground( from, -up, highest + lowest + wheel.Radius );
			var travel = under.Hit ? Math.Min( highest, highest - (under.Distance - wheel.Radius) ) : -lowest;
			var closing = (travel - wheel.Travel) / delta;
			wheel.Travel = travel;
			wheel.Down = under.Hit;
			var spins = wheel.Front ? Handling.DrivesFront > 0 : Handling.DrivesFront < 1;
			if ( !under.Hit )
			{
				wheel.Slip = 0;
				wheel.Load = 0;
				// Runs free in the air
				if ( spins && pull != 0 ) wheel.Turning = wheel.Turning.LerpTo( MathF.Sign( pull ) * 60, delta * 2 );
				continue;
			}
			Grounded++;
			level += under.Normal;

			// Stands level by itself, and hangs with nothing on it at the end of its reach
			var beats = MathF.Sqrt( Handling.Spring ) * MathF.Tau;
			var sag = Math.Min( lowest, Gravity / (beats * beats) );
			var stiff = weight / sag;
			var damping = 2 * MathF.Sqrt( stiff * mass * share ) * (closing > 0 ? Handling.DampIn : Handling.DampOut) * 0.32f;
			var sink = Vector3.Dot( body.At( under.Place ), up );
			var load = stiff * (travel + sag) - damping * sink;
			// The stops
			if ( travel > highest * 0.8f ) load += stiff * 6 * (travel - highest * 0.8f) - damping * 2 * Math.Min( 0, sink );
			load = Math.Clamp( load, 0, weight * 6 );
			wheel.Load = load;

			var heading = wheel.Front ? Turned( ahead, left, Steering ) : ahead;
			var normal = under.Normal;
			heading = (heading - normal * Vector3.Dot( heading, normal )).Normal;
			var side = Vector3.Cross( normal, heading );
			var velocity = body.At( under.Place );
			float along = Vector3.Dot( velocity, heading ), across = Vector3.Dot( velocity, side );

			var grips = load * under.Grip * (Nimble > 1 ? 1.15f : 1) * (wheel.Front ? Handling.GripsFront : 1 - Handling.GripsFront) * 2;
			var carried = mass * share;
			// What it takes to stop it going sideways altogether
			var hold = MathF.Abs( across ) * carried / delta * 0.55f;
			var angle = MathF.Atan2( MathF.Abs( across ), Math.Max( 40, MathF.Abs( along ) ) ) * (180 / MathF.PI);
			var most = grips * (angle < Handling.SlipAngle ? Handling.Grip : Handling.Grip + (Handling.Slide - Handling.Grip) * Math.Min( 1, (angle - Handling.SlipAngle) / (Handling.SlipAngle * 1.5f) ));
			var sideways = Math.Min( hold, angle < Handling.SlipAngle && MathF.Abs( along ) > 150 ? grips * Handling.Grip * MathF.Sin( angle / Handling.SlipAngle * MathF.PI / 2 ) : most );

			var drives = !spins || backs == 0 || fronts == 0 ? 0 : wheel.Front ? Handling.DrivesFront / fronts : (1 - Handling.DrivesFront) / backs;
			if ( fronts == 0 || backs == 0 ) drives = 1f / Wheels.Count;
			var forwards = pull * mass * Gravity * drives;
			var stops = brake * mass * Gravity * (wheel.Front ? Handling.BrakesFront / Math.Max( 1, fronts ) : (1 - Handling.BrakesFront) / Math.Max( 1, backs ));
			var locked = controls.Handbrake && !wheel.Front;
			// Left standing it stays there, whatever the slope
			var parked = controls.Handbrake && speed < 100;
			if ( locked ) stops = Math.Max( stops, Math.Max( Handling.Handbrake, controls.Throttle == 0 ? 0.6f : 0 ) * load * 1.4f );
			if ( parked ) stops = Math.Max( stops, load * 1.3f );
			// Tyres and gears slow it down a little by themselves
			stops += carried * Gravity * (pull == 0 ? 0.035f : 0.008f);
			forwards -= MathF.Sign( along ) * Math.Min( stops, MathF.Abs( along ) * carried / delta * 0.8f );
			// What a slope pulls it by while it's held
			var slopes = carried * Gravity;
			if ( parked || Braking && speed < 60 ) forwards += slopes * heading.z;
			var leans = speed < 200 ? slopes * side.z : 0;

			var wants = MathF.Sqrt( forwards * forwards + sideways * sideways );
			var limit = Math.Max( most, 1 );
			var scale = wants > limit ? limit / wants : 1;
			if ( locked && MathF.Abs( along ) > 60 ) { sideways *= 0.55f; limit *= 0.9f; }
			var force = heading * (forwards * scale) - side * ((MathF.Sign( across ) * sideways - leans) * scale);

			wheel.Slip = MathF.Abs( across ) * (angle > Handling.SlipAngle * 0.7f ? 1 : 0) + (locked ? MathF.Abs( along ) : 0) + (scale < 0.8f && pull != 0 ? (1 - scale) * 200 : 0);
			var rolling = along / wheel.Radius;
			wheel.Turning = locked ? 0 : scale < 0.8f && pull != 0 && drives > 0 ? wheel.Turning.LerpTo( rolling + MathF.Sign( pull ) * 25, delta * 8 ) : rolling;

			push( under.Place, up * load );
			// The higher tyres push, the less it rolls over
			var arm = Math.Max( 0, Vector3.Dot( body.Balance - under.Place, up ) );
			push( under.Place + up * (arm * 0.45f), force );
		}

		if ( Handling.Leans ) Balance( body, mass, ahead, left, up, twist );
		// Up on its side or its roof, rocking it with the wheel gets it back over
		else if ( up.z < 0.5f && Grounded < 2 && speed < 300 ) twist( ahead * (-controls.Steer * mass * Gravity * wheelbase * 0.16f) );
		// In the air it can be steadied a little
		else if ( Grounded == 0 )
		{
			var steady = mass * wheelbase * wheelbase * 0.08f;
			twist( ahead * (-controls.Steer * steady * 2.2f - Vector3.Dot( body.Spin, ahead ) * steady * 0.8f) + left * (controls.Throttle * steady * 0.8f - Vector3.Dot( body.Spin, left ) * steady * 0.6f) );
		}

		if ( Handling.Steady > 0 && up.z > 0.3f )
		{
			var heavy = mass * wheelbase * wheelbase * 0.15f;
			var tilting = body.Spin - up * Vector3.Dot( body.Spin, up );
			twist( Vector3.Cross( up, level.Length > 0.1f ? level.Normal : Vector3.Up ) * (Handling.Steady * heavy) - tilting * (MathF.Sqrt( Handling.Steady ) * heavy * 0.9f) );
		}

		// Air
		var wind = body.Velocity.Length / Inch;
		push( body.Balance, body.Velocity * (-wind * Handling.Drag * 1e-4f * mass) );
	}

	/// <summary>Keeps a motorbike up, and leans it into a corner by as much as the corner needs.</summary>
	void Balance( in Moving body, float mass, Vector3 ahead, Vector3 left, Vector3 up, Action<Vector3> twist )
	{
		var turning = Vector3.Dot( body.Spin, Vector3.Up );
		var lean = Math.Clamp( MathF.Atan( Speed * turning / Gravity ), -0.95f, 0.95f );
		// How far it leans to the left now
		var now = MathF.Atan2( -left.z, up.z );
		var heavy = mass * 14 * 14;
		const float stiff = 160, damping = 22;
		twist( ahead * (-(lean - now) * stiff * heavy - Vector3.Dot( body.Spin, ahead ) * damping * heavy) );
		if ( Grounded > 0 ) twist( up * ((Speed * MathF.Tan( Steering * MathF.PI / 180 ) / wheelbase - Vector3.Dot( body.Spin, up )) * heavy * 14) );
		else twist( left * ((up.z > 0 ? ahead.z : 0) * heavy * 60 - Vector3.Dot( body.Spin, left ) * heavy * 12) );
	}

	static Vector3 Turned( Vector3 ahead, Vector3 left, float degrees )
	{
		var (sin, cos) = MathF.SinCos( degrees * MathF.PI / 180 );
		return ahead * cos + left * sin;
	}

	/// <summary>What the engine and brakes do, in times the vehicle's own weight.</summary>
	(float Pull, float Brake) Work( Controls controls, float delta )
	{
		var metres = Speed / Inch;
		gearFor += delta;
		Braking = controls.Throttle != 0 && MathF.Abs( metres ) > 1 && controls.Throttle * metres < 0;
		if ( Braking ) { Rev( metres, 0, delta ); return (0, Handling.Brake * 4 * MathF.Abs( controls.Throttle )); }
		Reversing = controls.Throttle < 0 || controls.Throttle == 0 && metres < -1;
		if ( Reversing )
		{
			Gear = 0;
			Rev( metres, controls.Throttle, delta );
			var most = Handling.Limit( 0 ) * 1.1f;
			return (controls.Throttle * Handling.Pull * Handling.Ratio( 0 ) * 0.7f * Math.Clamp( (most + metres) * 0.5f, 0, 1 ), 0);
		}

		if ( metres > Handling.Limit( Gear ) && Gear < Handling.Gears - 1 && gearFor > 0.35f ) (Gear, gearFor) = (Gear + 1, 0);
		else if ( Gear > 0 && metres < Handling.Limit( Gear - 1 ) * 0.7f ) (Gear, gearFor) = (Gear - 1, 0);
		Rev( metres, controls.Throttle, delta );
		// It lets go for a moment while changing up
		var pull = controls.Throttle * Handling.Pull * Handling.Ratio( Gear ) * (gearFor < 0.12f && Gear > 0 ? 0.3f : 1);
		return (pull * Math.Clamp( (Handling.TopSpeed * 1.12f - metres) * 0.35f, 0, 1 ), 0);
	}

	void Rev( float metres, float throttle, float delta )
	{
		var turning = Math.Clamp( MathF.Abs( metres ) / Math.Max( 1, Handling.Limit( Gear ) * 1.05f ), 0, 1 );
		// Slips the clutch when setting off
		var wanted = Math.Max( turning, MathF.Abs( throttle ) * (MathF.Abs( metres ) < 4 ? 0.45f : 0.15f) );
		Revs = Revs.LerpTo( wanted, Math.Min( 1, delta * (wanted > Revs ? 7 : 4) ) );
	}

	/// <summary>Turns the wheels and lets the springs settle, for drawing.</summary>
	public void Roll( float delta )
	{
		foreach ( var wheel in Wheels )
		{
			wheel.Angle = (wheel.Angle + wheel.Turning * delta) % MathF.Tau;
			wheel.Seen = wheel.Seen.LerpTo( wheel.Travel, Math.Min( 1, delta * 25 ) );
		}
	}

	/// <summary>Moves it along without any physics, for traffic that keeps to its lane.</summary>
	public void Glide( float speed, float steering, float delta )
	{
		(Speed, Steering, Grounded, Braking, Reversing) = (speed, Steering.LerpTo( steering, Math.Min( 1, delta * 8 ) ), Wheels.Count, false, false);
		foreach ( var wheel in Wheels ) (wheel.Travel, wheel.Turning, wheel.Slip, wheel.Down) = (0, speed / wheel.Radius, 0, true);
		var metres = speed / Inch;
		while ( Gear < Handling.Gears - 1 && metres > Handling.Limit( Gear ) ) Gear++;
		while ( Gear > 0 && metres < Handling.Limit( Gear - 1 ) * 0.7f ) Gear--;
		Rev( metres, speed > 5 ? 0.4f : 0, delta );
	}

	/// <summary>Where a wheel is on the model now.</summary>
	public Transform Place( Wheel wheel )
	{
		var turn = Rotation.FromYaw( wheel.Front ? Steering : 0 ) * Rotation.FromPitch( wheel.Angle * (180 / MathF.PI) );
		return new Transform( wheel.Rest.Position + Vector3.Up * wheel.Seen, turn * wheel.Rest.Rotation );
	}
}
