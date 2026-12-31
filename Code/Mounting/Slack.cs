using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Graphics;

namespace RageMounts.Mounting;

/// <summary>
/// How somebody breathes, looks at things and gives way when a gun kicks. In Red Dead Redemption 2 a shot only throws the hand back,
/// and hardly an animation says where their head goes. The game works out what that does to the rest of them, and without it they
/// stand there like a statue with a revolver.
/// </summary>
internal sealed class Slack
{
	/// <summary>
	/// Something that's thrown one way and comes back, a little too far at first if it's loose. Every one is made so that a
	/// throw of one takes it to one.
	/// </summary>
	struct Spring( float speed, float loose )
	{
		readonly float gain = speed * MathF.Exp( loose / MathF.Sqrt( 1 - loose * loose ) * MathF.Acos( loose ) );
		public float At;
		float moving;

		public void Throw( float much ) => moving += much * gain;
		public void Step( float delta )
		{
			// Small steps, as a hitch would have it fly apart
			for ( delta = Math.Min( delta, 0.1f ); delta > 0; delta -= 0.004f )
			{
				var part = Math.Min( delta, 0.004f );
				moving += (-speed * speed * At - 2 * loose * speed * moving) * part;
				At += moving * part;
			}
		}
	}

	/// <summary>The arm with the gun, their back, and the arm that only hangs there, which is last to find out.</summary>
	Spring arm = new( 24, 0.6f ), back = new( 13, 0.55f ), free = new( 8, 0.3f );
	float breath = Random.Shared.NextSingle() * 10, rushed;
	float lastYaw, lastSpeed, stride;
	Vector3 previousHip;
	bool sampled;
	Spring lean = new( 14, 0.51f );
	Spring sway = new( 11, 0.62f );
	/// <summary>How many seconds a breath takes at ease, and how much shorter it is when they've been running.</summary>
	const float Breath = 4.2f, Rushed = 0.5f;

	/// <summary>A gun went off in their hands.</summary>
	/// <param name="hard">How hard it kicks, with a revolver as one.</param>
	public void Shot( float hard )
	{
		hard = Math.Clamp( hard, 0.2f, 2.4f );
		// Firing fast doesn't have them fall over
		var less = 1 / (1 + 1.5f * Math.Max( 0, arm.At ));
		arm.Throw( hard * less );
		back.Throw( hard * less );
		free.Throw( hard * less );
	}

	/// <param name="busy">How fast they're going, from standing at 0 to sprinting at 1.</param>
	public void Step( float delta, float busy )
	{
		arm.Step( delta );
		back.Step( delta );
		free.Step( delta );
		rushed += (Math.Clamp( busy, 0, 1 ) - rushed) * Math.Min( 1, delta * (busy > rushed ? 0.25f : 0.08f) );
		breath += delta / (Breath * (1 - Rushed * rushed));
	}

	/// <summary>Shows it, once they're otherwise as they're going to be.</summary>
	/// <param name="busy">As for <see cref="Step"/>. What they do when they run is more than breathing already.</param>
	/// <param name="both">Whether the gun's in both their hands, so that neither can go anywhere without the other.</param>
	public void Show( RageRig rig, float busy, bool both )
	{
		if ( rig.Spine.Length < 6 ) return;
		if ( parts?.Rig != rig ) parts = new( rig );
		var facing = Rotation.FromYaw( rig.Chest ?? rig.Facing );
		Vector3 left = facing.Left, ahead = facing.Forward;

		// In a little quicker than out
		var phase = breath * MathF.PI * 2;
		var air = MathF.Sin( phase + 0.35f * MathF.Sin( phase ) ) * (1 + 0.9f * rushed) * (1 - 0.7f * Math.Clamp( busy, 0, 1 ));
		var chest = rig.Spine[^3];
		rig.Turn( chest, left, -0.55f * air - 1.9f * back.At );
		if ( back.At != 0 ) rig.Turn( chest, Vector3.Up, -2.6f * back.At );
		// Their head stays about where it was, looking the same way
		rig.Turn( parts.Neck, left, 0.5f * air + 1.3f * back.At );
		if ( back.At != 0 ) rig.Turn( parts.Neck, Vector3.Up, 1.8f * back.At );
		if ( both ) return;
		rig.Turn( parts.LeftShoulder, ahead, 0.75f * air );
		rig.Turn( parts.RightShoulder, ahead, -0.5f * air );
		if ( MathF.Abs( arm.At ) > 0.002f )
		{
			// Up from wherever it points, which isn't where their chest does
			var way = rig.Bone( parts.RightElbow ).Position - rig.Bone( parts.RightArm ).Position;
			var across = way.WithZ( 0 ).Length > 3 ? Rotation.FromYaw( RageRig.Way( way ).Yaw ).Left : left;
			rig.Turn( parts.RightArm, across, -3.4f * arm.At );
			rig.Turn( parts.RightElbow, across, -5.5f * arm.At );
		}
		if ( MathF.Abs( free.At ) > 0.002f )
		{
			// Thrown forward as their other shoulder goes back, and it swings a while
			rig.Turn( parts.LeftArm, left, -6.5f * free.At );
			rig.Turn( parts.LeftArm, ahead, 2.2f * free.At );
			rig.Turn( parts.LeftElbow, left, -7.5f * free.At );
		}
	}

	/// <summary>Turns their head to something, as far as a neck goes. It's how anybody looks alive while the rest of them stands still.</summary>
	/// <param name="at">What they look at, in model space, or null for nothing in particular.</param>
	/// <param name="share">How much of the way they bother to.</param>
	public void Look( RageRig rig, Vector3? at, float share, float delta )
	{
		const float most = 62, further = 115, up = 28, quick = 7;
		if ( rig.Spine.Length < 6 || rig.Chest is not { } chest ) return;
		if ( parts?.Rig != rig ) parts = new( rig );
		if ( parts.Head < 0 ) return;
		var (yaw, pitch) = RageRig.Way( rig.Way( parts.Head ) );
		var own = Degrees.Wrap( yaw - chest );
		var (toYaw, toPitch) = (0f, 0f);
		if ( at is { } thing )
		{
			var (y, p) = RageRig.Way( thing - rig.Bone( parts.Head ).Position );
			var off = Degrees.Wrap( y - chest );
			// What's behind them they don't look at
			var much = share * Math.Clamp( (further + 25 - MathF.Abs( off )) / 25, 0, 1 );
			toYaw = (Math.Clamp( off, -most, most ) - own) * much;
			toPitch = (Math.Clamp( p, -up, up ) - pitch) * much;
		}
		var part = 1 - MathF.Exp( -quick * delta );
		looking = (looking.Yaw + (toYaw - looking.Yaw) * part, looking.Pitch + (toPitch - looking.Pitch) * part);
		var across = Rotation.FromYaw( chest + own + looking.Yaw ).Left;
		foreach ( var (bone, much) in new[] { (parts.Neck, 0.4f), (parts.Head, 0.6f) } )
		{
			rig.Turn( bone, Vector3.Up, looking.Yaw * much );
			rig.Turn( bone, across, -looking.Pitch * much );
		}
	}
	(float Yaw, float Pitch) looking;

	/// <summary>Apply inertia after the authored pose. Use the actual hip displacement so seated
	/// and cinematic movement work even when there is no locomotion controller.</summary>
	public void Drape( RageRig rig, Transform root, float delta )
	{
		if ( rig.Feet != 2 || rig.Chest is not { } chest ) return;
		if ( parts?.Rig != rig ) { parts = new( rig ); sampled = false; }
		if ( parts.Loose.Length == 0 ) return;
		var hips = root.PointToWorld( rig.Hips );
		var yaw = root.Rotation.Yaw() + chest;
		var distance = (hips - previousHip).WithZ( 0 ).Length;
		if ( !sampled || delta > 0.15f || distance > 80 )
		{
			(previousHip, lastYaw, lastSpeed, sampled) = (hips, yaw, 0, true);
			sway = new( 11, 0.62f );
			lean = new( 14, 0.51f );
		}
		else if ( delta > 0 )
		{
			var speed = Math.Clamp( distance / (delta * 240), 0, 1 );
			var pace = lastSpeed + (speed - lastSpeed) * Math.Min( 1, delta * 14 );
			sway.Throw( pace - lastSpeed );
			lean.Throw( Math.Clamp( Degrees.Wrap( yaw - lastYaw ) / 75, -0.6f, 0.6f ) );
			stride += distance * 0.046f;
			(previousHip, lastYaw, lastSpeed) = (hips, yaw, pace);
			sway.Step( delta );
			lean.Step( delta );
		}
		var facing = Rotation.FromYaw( chest );
		var swing = Math.Clamp( sway.At + 0.18f * arm.At + lastSpeed * (0.3f + 0.4f * MathF.Sin( stride * 2 )), -1, 1 );
		var tilt = Math.Clamp( lean.At + lastSpeed * 0.4f * MathF.Sin( stride ), -1, 1 );
		foreach ( var (bone, amount) in parts.Loose )
		{
			rig.Turn( bone, facing.Left, swing * amount );
			rig.Turn( bone, facing.Forward, tilt * amount );
		}
	}

	Parts parts;
	sealed class Parts( RageRig rig )
	{
		public readonly RageRig Rig = rig;
		// Only secondary roots receive an impulse. Children already inherit that motion.
		static float Weight( string name ) => PedParts8.Loose( name );
		public readonly (int, float)[] Loose = [.. rig.Skeleton.Bones.Select( (b, i) => (Bone: b, Index: i) )
			.Where( x => Weight( x.Bone.Name ) > 0 && x.Bone.Parent >= 0 && Weight( rig.Skeleton.Bones[x.Bone.Parent].Name ) == 0 )
			.Select( x => (x.Index, Weight( x.Bone.Name )) )];
		public readonly int Neck = rig.Skeleton.IndexOfName( "SKEL_Neck0" ), Head = rig.Skeleton.IndexOfName( "SKEL_Head" ), LeftShoulder = rig.Skeleton.IndexOfName( "SKEL_L_Clavicle" ), RightShoulder = rig.Skeleton.IndexOfName( "SKEL_R_Clavicle" ),
			LeftArm = rig.Skeleton.IndexOfName( "SKEL_L_UpperArm" ), LeftElbow = rig.Skeleton.IndexOfName( "SKEL_L_Forearm" ), RightArm = rig.Skeleton.IndexOfName( "SKEL_R_UpperArm" ), RightElbow = rig.Skeleton.IndexOfName( "SKEL_R_Forearm" );
	}
}
