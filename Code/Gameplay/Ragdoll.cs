using RageMounts.Core.Animation;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Somebody who's gone limp. Both games leave falling over to physics, so there's no animation of it to play: their body is
/// a handful of parts joined together, as heavy as those are and bending as far as those do, and s&amp;box does the rest.
/// </summary>
internal sealed class Ragdoll
{
	readonly RageRig rig;
	readonly (Core.RVec3, Core.RQuat)[] held;
	readonly Rigidbody[] bodies;
	readonly Transform[] parts;
	readonly float raised;

	/// <param name="who">Who it is. Their parts belong to them, but go where they like.</param>
	/// <param name="root">Where they've just been shown. The skeleton has to be as it was then.</param>
	public Ragdoll( GameObject who, RageRig rig, Transform root )
	{
		this.rig = rig;
		held = rig.Held();
		var limbs = rig.Limbs;
		(bodies, parts) = (new Rigidbody[limbs.Count], new Transform[limbs.Count]);
		raised = ModelFactory.BindPose( rig.Axes, rig.Skeleton )[limbs[0].Bone].Position.z;
		for ( var i = 0; i < limbs.Count; i++ )
		{
			var limb = limbs[i];
			var part = new GameObject( who, true, limb.Name );
			part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
			part.Tags.Add( "ragdoll" );
			part.WorldTransform = root.ToWorld( rig.Bone( limb.Bone ) );
			var shape = part.AddComponent<CapsuleCollider>( false );
			(shape.Start, shape.End, shape.Radius) = (ModelFactory.ToVector( limb.From ), ModelFactory.ToVector( limb.To ), limb.Radius);
			shape.Surface = Surface.FindByName( "flesh" );
			shape.Enabled = true;
			var body = bodies[i] = part.AddComponent<Rigidbody>( false );
			(body.MassOverride, body.LinearDamping, body.AngularDamping, body.EnableImpactDamage) = (limb.Mass, 0.1f, 1.2f, false);
			body.Enabled = true;
		}
		for ( var i = 0; i < limbs.Count; i++ )
		{
			var limb = limbs[i];
			if ( limb.Parent < 0 ) continue;
			Joint joint;
			if ( limb.Hinge )
			{
				var bends = bodies[limb.Parent].AddComponent<HingeJoint>( false );
				(bends.LimitEnabled, bends.MinAngle, bends.MaxAngle) = (true, limb.Least, limb.Most);
				joint = bends;
			}
			else
			{
				var turns = bodies[limb.Parent].AddComponent<BallJoint>( false );
				(turns.SwingLimitEnabled, turns.SwingLimit) = (true, new Vector2( 0, limb.Swing ));
				(turns.TwistLimitEnabled, turns.TwistLimit) = (true, new Vector2( limb.Least, limb.Most ));
				joint = turns;
			}
			joint.Body = bodies[i].GameObject;
			joint.Attachment = Joint.AttachmentMode.LocalFrames;
			joint.LocalFrame1 = Frame( limb.OnParent );
			joint.LocalFrame2 = Frame( limb.OnSelf );
			joint.EnableCollision = false;
			joint.Enabled = true;
		}

		static Transform Frame( (Core.RVec3 Position, Core.RQuat Rotation) at ) => new( ModelFactory.ToVector( at.Position ), ModelFactory.ToRotation( at.Rotation ) );
	}

	/// <summary>Where their hips are.</summary>
	public Vector3 Hips => bodies[0].WorldPosition;
	/// <summary>Whether they're lying on their back, going by which way their chest faces.</summary>
	public bool OnBack => (bodies[2].WorldRotation * Ahead( 2 )).z > 0;
	/// <summary>Which way their head is from their hips, in degrees.</summary>
	public float Yaw => (bodies[3].WorldPosition - Hips) is var way ? MathF.Atan2( way.y, way.x ).RadianToDegree() : 0;
	/// <summary>Whether they've come to rest.</summary>
	public bool Still => bodies.All( x => !x.IsValid() || x.Sleeping || x.Velocity.Length < 12 );

	/// <summary>Whether physics has stopped working out where they are, as nothing about that changes any more.</summary>
	public bool Asleep => bodies.All( x => !x.IsValid() || x.Sleeping );

	/// <summary>Forwards as they were made, from one of their parts.</summary>
	Vector3 Ahead( int part ) => ModelFactory.BindPose( rig.Axes, rig.Skeleton )[rig.Limbs[part].Bone].Rotation.Inverse * Vector3.Forward;

	/// <summary>Whether that's part of their head.</summary>
	public bool IsHead( Vector3 place ) => Nearest( place ) == 3;

	int Nearest( Vector3 place )
	{
		var (best, away) = (0, float.MaxValue);
		for ( var i = 0; i < bodies.Length; i++ )
		{
			if ( !bodies[i].IsValid() ) continue;
			var limb = rig.Limbs[i];
			var middle = bodies[i].WorldTransform.PointToWorld( ModelFactory.ToVector( (limb.From + limb.To) * 0.5f ) );
			if ( middle.Distance( place ) - limb.Radius is var here && here < away ) (best, away) = (i, here);
		}
		return best;
	}

	/// <summary>Sends all of them flying.</summary>
	/// <param name="low">How much more of it their legs get than their head, for what hits them down there.</param>
	public void Throw( Vector3 velocity, float low = 0 )
	{
		var hips = Hips.z;
		foreach ( var body in bodies )
			if ( body.IsValid() ) body.Velocity += velocity * (1 + Math.Clamp( (hips - body.WorldPosition.z) / 40, -1, 1 ) * low);
	}

	/// <summary>Hits them in one place.</summary>
	public void Hit( Vector3 place, Vector3 blow )
	{
		var body = bodies[Nearest( place )];
		if ( !body.IsValid() ) return;
		// Nobody's head should fly off faster than this
		var most = body.Mass * 260;
		body.ApplyImpulseAt( place, blow.Length > most ? blow.Normal * most : blow );
	}

	/// <summary>Stops them where they are, or lets them go on.</summary>
	public bool Held
	{
		set { if ( stopped == value ) return; stopped = value; foreach ( var body in bodies ) if ( body.IsValid() ) body.MotionEnabled = !value; }
	}
	bool stopped;

	/// <summary>Works out every bone from where the parts are now.</summary>
	/// <returns>Where to show them.</returns>
	public Transform Pose()
	{
		// Somebody squeezed in between two solid things can be shot out of there. Nothing in either game throws anybody any faster than this.
		const float fastest = 1500;
		foreach ( var body in bodies )
			if ( body.IsValid() && body.Velocity.Length > fastest ) body.Velocity = body.Velocity.Normal * fastest;
		var root = new Transform( Hips - Vector3.Up * raised, Rotation.Identity );
		for ( var i = 0; i < bodies.Length; i++ ) if ( bodies[i].IsValid() ) parts[i] = root.ToLocal( bodies[i].WorldTransform );
		rig.Limp( held, parts );
		return root;
	}

	public void Remove()
	{
		foreach ( var body in bodies ) if ( body.IsValid() ) body.GameObject.Destroy();
	}
}
