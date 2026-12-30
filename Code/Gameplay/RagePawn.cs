using RageMounts.Core.Animation;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The character being played: an object of its own, with its own size, gravity and collisions. s&amp;box's player isn't part
/// of it, <see cref="RageController"/> only passes on which keys are down.
/// </summary>
[Title( "RAGE Pawn" ), Category( "RAGE" ), Icon( "directions_walk" )]
public sealed class RagePawn : Rung4
{
	const float Gravity = 800, StandingHeight = 70, CrouchedHeight = 46;

	internal RageActor Actor { get; private set; }
	internal SkinnedModelRenderer Renderer { get; private set; }
	CharacterController body;

	/// <summary>Something they're standing on that might move, and where on it they are.</summary>
	GameObject floor;
	Vector3 onFloor, floorAt;

	public Vector3 Velocity => body.IsValid() ? body.Velocity : default;
	public bool Grounded => body.IsValid() && body.IsOnGround;
	public float Height => body.IsValid() ? body.Height : StandingHeight;
	public float Yaw => Actor?.Motion?.Yaw ?? 0;
	/// <summary>Which way they're facing.</summary>
	public Rotation Facing => Rotation.FromYaw( Yaw );
	internal bool Ready => Actor.IsValid() && Actor.Ready;
	internal Locomotion Motion => Actor.Motion;

	/// <summary>They hit the ground after falling this far, this fast.</summary>
	internal Action<float, Vector3> Landed { get; set; }
	float highest;
	/// <summary>How far the body still is from where they are, just after a step up or down.</summary>
	float behind;

	internal static async Task<RagePawn> Create( Scene scene, string mount, Model model, Vector3 position, float yaw )
	{
		var root = scene.CreateObject( false );
		root.Name = "RAGE Character";
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		root.Tags.Add( "player" );
		root.WorldPosition = position;
		var pawn = root.AddComponent<RagePawn>();
		pawn.body = root.AddComponent<CharacterController>();
		(pawn.body.Radius, pawn.body.Height, pawn.body.StepHeight, pawn.body.GroundAngle, pawn.body.Bounciness) = (11, StandingHeight, 18, 47, 0);
		// The player that isn't being played is here too
		pawn.body.IgnoreLayers = new TagSet { "player", "trigger", WorldDoors.Tag };

		// Turned on its own, as what's above stays upright and square to the world
		var figure = new GameObject( root, true, "Body" );
		pawn.Renderer = figure.AddComponent<SkinnedModelRenderer>();
		pawn.Renderer.UseAnimGraph = false;
		pawn.Renderer.Model = model;
		pawn.Actor = figure.AddComponent<RageActor>();
		(pawn.Actor.Renderer, pawn.Actor.Mount, pawn.Actor.Stepped) = (pawn.Renderer, mount, pawn.Step);
		await pawn.Actor.Learn();
		if ( !pawn.IsValid() ) return null;
		if ( !pawn.Actor.Ready ) { root.Destroy(); return null; }
		pawn.Motion.Reset( yaw );
		root.Enabled = true;
		return pawn;
	}

	/// <summary>Moves by one frame.</summary>
	internal void Advance( Wish wish, float delta )
	{
		if ( delta <= 0 ) return;
		// On a map that's still coming in there may be nothing under them yet
		if ( RageWorld.Current is { } world && world.IsValid() && !world.IsSolidAt( WorldPosition ) ) { body.Velocity = 0; Show(); return; }
		RideAlong();
		var stood = body.IsOnGround ? WorldPosition.z : float.NaN;
		var falling = body.IsOnGround ? 0 : Math.Max( 0, -body.Velocity.z );
		// Nobody can stand up under a low ceiling
		if ( Motion.Crouched && !wish.Crouch && !Room( StandingHeight ) ) wish = wish with { Crouch = true };
		Motion.Advance( delta, wish, new Footing( body.IsOnGround, falling, Blocked( wish ) ) );
		body.Height = Motion.Crouched ? CrouchedHeight : StandingHeight;

		var (x, y) = Motion.Velocity;
		var was = body.IsOnGround;
		if ( Motion.Up > 0 )
		{
			body.Velocity = new Vector3( x, y, 0 );
			body.Punch( Vector3.Up * Motion.Up );
		}
		else if ( body.IsOnGround ) body.Velocity = new Vector3( x, y, 0 );
		else
		{
			// Hitting a wall in the air ends going that way
			var flat = body.Velocity.WithZ( 0 );
			if ( Motion.State is not Locomotion.Doing.Airborne ) flat = new Vector3( x, y, 0 );
			body.Velocity = flat.WithZ( body.Velocity.z - Gravity * delta );
		}
		var before = body.Velocity;
		body.Move();
		if ( body.IsOnGround && !was )
		{
			var height = highest - WorldPosition.z;
			if ( height > 1 ) Landed?.Invoke( height, before );
			Footfalls( Math.Clamp( before.z / -400, 0.4f, 1.6f ) );
			Motion.Touch( wish, -before.z );
		}
		highest = body.IsOnGround ? WorldPosition.z : Math.Max( highest, WorldPosition.z );
		// A stair is climbed all at once, so let what's seen catch up with it
		var climbed = WorldPosition.z - stood;
		if ( body.IsOnGround && MathF.Abs( climbed ) > 1 + body.Velocity.Length * delta ) behind -= climbed;
		behind = Math.Clamp( behind.LerpTo( 0, Math.Min( 1, delta * 11 ) ), -20, 20 );
		(floor, onFloor, floorAt) = body.IsOnGround && body.GroundObject.IsValid() ? (body.GroundObject, body.GroundObject.WorldTransform.PointToLocal( WorldPosition ), WorldPosition) : default;
		Show();
	}

	/// <summary>Moves them a little without a step, as far as there's room.</summary>
	internal void Slide( Vector3 to )
	{
		if ( (to - WorldPosition).Length < 0.02f ) return;
		body.MoveTo( to, false );
		if ( floor.IsValid() ) (onFloor, floorAt) = (floor.WorldTransform.PointToLocal( WorldPosition ), WorldPosition);
	}

	/// <summary>Turns the body the way they face, and poses it.</summary>
	internal void Show()
	{
		var place = new Transform( WorldPosition + Vector3.Up * behind, Rotation.FromYaw( Yaw ) * Rotation.FromAxis( Vector3.Forward, -Motion.Lean ) );
		Actor.Pose( place, body.IsOnGround );
	}

	/// <summary>Goes along with a moving vehicle or lift they're standing on.</summary>
	void RideAlong()
	{
		if ( !floor.IsValid() ) return;
		var moved = floor.WorldTransform.PointToWorld( onFloor ) - floorAt;
		// It being put somewhere else altogether isn't a ride
		if ( moved.Length is > 0.01f and < 100 ) body.MoveTo( WorldPosition + moved, false );
	}

	bool Room( float height ) => !Scene.Trace.Ray( WorldPosition + Vector3.Up * CrouchedHeight * 0.5f, WorldPosition + Vector3.Up * (height - 11) ).Radius( 10 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( body.IgnoreLayers ).Run().Hit;

	/// <summary>Whether they'd walk into something solid. Loose things get a shove instead.</summary>
	bool Blocked( Wish wish )
	{
		if ( wish.Pace == 0 || !body.IsOnGround ) return false;
		var ahead = Rotation.FromYaw( wish.Yaw ).Forward;
		var from = WorldPosition + Vector3.Up * (Height * 0.55f);
		var tr = Scene.Trace.Ray( from, from + ahead * 16 ).Radius( 10 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( body.IgnoreLayers ).Run();
		if ( !tr.Hit || tr.Normal.Dot( ahead ) > -0.75f ) return false;
		if ( tr.Component?.GetComponentInParent<Rigidbody>() is not { MotionEnabled: true, Mass: < 400 } loose ) return true;
		loose.ApplyImpulseAt( tr.HitPosition, ahead * Math.Min( loose.Mass, 100 ) * 60 * Time.Delta );
		return false;
	}

	/// <summary>Throws them into the air, as explosions do.</summary>
	internal void Throw( Vector3 push )
	{
		var velocity = body.Velocity + push;
		body.Velocity = velocity.WithZ( 0 );
		body.Punch( Vector3.Up * Math.Max( 120, velocity.z ) );
		Motion.Throw( (velocity.x, velocity.y) );
	}

	/// <summary>Puts them somewhere without walking there.</summary>
	internal void Place( Vector3 position, float yaw )
	{
		WorldPosition = position;
		Transform.ClearInterpolation();
		body.Velocity = 0;
		(body.IsOnGround, floor, highest, behind) = (false, null, position.z, 0);
		Motion.Reset( yaw );
	}

	/// <summary>Follows along while something else moves them, such as noclip.</summary>
	internal void Float( Vector3 position, float yaw )
	{
		if ( Motion.State is not Locomotion.Doing.Airborne ) Motion.Throw( (0, 0) );
		WorldPosition = position;
		(body.IsOnGround, body.Velocity, floor, highest) = (false, 0, null, position.z);
		Motion.Yaw = yaw;
		Motion.Advance( Time.Delta, default, new Footing( false, 100, false ) );
		Show();
	}

	void Step( int side, Vector3 place, float volume ) => Footstep( side, place, volume * Math.Clamp( Velocity.WithZ( 0 ).Length / 200, 0.25f, 1 ) );

	void Footfalls( float volume )
	{
		for ( var side = 0; side < 2; side++ ) Footstep( side, WorldPosition, volume );
		Actor.Down();
	}

	/// <summary>s&amp;box knows what every surface sounds like, so the ground makes its own noise.</summary>
	void Footstep( int side, Vector3 place, float volume )
	{
		if ( Motion.Crouched ) volume *= 0.4f;
		var tr = Scene.Trace.Ray( place + Vector3.Up * 10, place - Vector3.Up * 12 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( body.IgnoreLayers ).Run();
		if ( !tr.Hit || !tr.Surface.IsValid() ) return;
		var sound = side == 0 ? tr.Surface.SoundCollection.FootLeft : tr.Surface.SoundCollection.FootRight;
		if ( sound is null ) return;
		var handle = Sound.Play( sound, tr.HitPosition );
		if ( handle.IsValid() ) handle.Volume *= volume;
	}
}
