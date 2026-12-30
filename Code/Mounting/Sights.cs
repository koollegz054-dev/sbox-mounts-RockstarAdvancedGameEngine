using RageMounts.Core.Animation;

namespace RageMounts.Mounting;

/// <summary>
/// Keeps a barrel on what somebody's aiming at, by twisting their back. An animation only knows how to aim straight ahead,
/// and walking about throws even that off.
/// </summary>
internal sealed class Sights
{
	/// <summary>
	/// How far anybody can twist, in degrees: on their feet, where the rest of them turns too, and sitting. Then how fast
	/// they get there.
	/// </summary>
	const float Standing = 55, Sitting = 78, Quick = 420;
	/// <summary>How long they take to be back on target after a shot, and while they go on firing. A gun never kicks further than so many degrees.</summary>
	const float Recover = 0.22f, Steadying = 0.35f, Kick = 9;

	/// <summary>How far they've twisted, and where what they aim at was then, from the top of their back.</summary>
	(float Yaw, float Pitch) turned, then;
	float exact = 1;
	bool resting = true;
	/// <summary>Which way the barrel was once they had.</summary>
	float facing;

	/// <summary>
	/// GTA V only has animations of loading a gun for somebody who's aiming, and turned to the side for that. Anybody who
	/// isn't would wring their back over legs that go straight ahead.
	/// </summary>
	/// <param name="share">How little they're aiming.</param>
	public void Straighten( RageRig rig, float share, float delta )
	{
		if ( rig.Spine.Length == 0 || rig.Chest is not { } chest ) return;
		var apart = Degrees.Wrap( chest - rig.Facing );
		// Hips swing with every step, and their chest isn't to go along with all of that
		straight += ((Math.Clamp( apart, -Loose, Loose ) - apart) * share - straight) * Math.Min( 1, delta * 7 );
		if ( MathF.Abs( straight ) > 0.1f ) rig.Twist( straight, 0, chest + straight );
	}
	float straight;
	/// <summary>How far their chest is turned from their hips at most, without aiming.</summary>
	const float Loose = 28;

	/// <summary>There's nothing to aim any more, so the next time starts from straight ahead.</summary>
	public void Rest() => resting = true;

	/// <summary>Lets go of it again, so they straighten up while they go on to something else instead of all at once.</summary>
	/// <param name="share">How much of it is left.</param>
	public void Relax( RageRig rig, float share )
	{
		if ( !resting && rig.Spine.Length > 0 ) rig.Twist( turned.Yaw * share, turned.Pitch * share, facing );
	}

	/// <param name="barrel">Gives the end of the barrel and which way it points now, in model space.</param>
	/// <param name="target">What to point it at, in model space too.</param>
	/// <param name="share">How much of the way to go, for a gun that's still being raised.</param>
	/// <param name="firing">Whether it's kicking. That's meant to show, so what little that is gets put right slowly.</param>
	/// <param name="sitting">Whether only their back can turn.</param>
	public void Point( RageRig rig, Func<(Vector3 End, Vector3 Way)> barrel, Vector3 target, float share, bool firing, float delta, bool sitting )
	{
		if ( rig.Spine.Length == 0 ) return;
		var most = sitting ? Sitting : Standing;
		var now = RageRig.Way( target - rig.Bone( rig.Spine[^1] ).Position );
		if ( resting ) (turned, then, exact, resting) = (default, now, 1, false);
		exact = firing ? 0 : Math.Min( 1, exact + delta / Recover );

		var straight = RageRig.Way( barrel().Way ).Yaw;
		rig.Keep();
		// As it was, except for what they or their target have turned since. That's nearly it, unless they had only just begun
		var (yaw, pitch) = share > 0.99f ? (Degrees.Wrap( turned.Yaw + Degrees.Wrap( now.Yaw - then.Yaw ) ), turned.Pitch + now.Pitch - then.Pitch) : (0, 0);
		(yaw, pitch) = (Math.Clamp( yaw, -most, most ), Math.Clamp( pitch, -most, most ));
		if ( yaw != 0 || pitch != 0 ) rig.Twist( yaw, pitch, straight + yaw );
		var (more, up) = (0f, 0f);
		// The end of the barrel moves as they turn, so it takes another go or two to get it right
		for ( var i = 0; i < (share > 0.99f ? 3 : 1); i++ )
		{
			var (y, p) = Correct();
			(more, up) = (more + y, up + p);
		}
		var kept = 1 - (firing ? Math.Min( 1, delta / Steadying ) : exact * exact);
		var (toYaw, toPitch) = (Math.Clamp( yaw + more - Math.Clamp( more, -Kick, Kick ) * kept, -most, most ), Math.Clamp( pitch + up - Math.Clamp( up, -Kick, Kick ) * kept, -most, most ));
		// Straightening up is never held back, as that's what the rest of them turning asks for. Twisting further takes a moment.
		(toYaw, toPitch) = (Towards( turned.Yaw, toYaw ), Towards( turned.Pitch, toPitch ));
		// All of that was only to find out how far. If it's not quite what it was, they do it again
		if ( MathF.Abs( toYaw - yaw - more ) + MathF.Abs( toPitch - pitch - up ) > 0.01f ) { rig.Back(); rig.Twist( toYaw, toPitch, straight + toYaw ); }
		(turned, then, facing) = ((toYaw, toPitch), now, straight + toYaw);

		float Towards( float from, float to )
		{
			if ( from * to < 0 ) from = 0;
			return MathF.Abs( to ) <= MathF.Abs( from ) ? to : from + Math.Clamp( to - from, -Quick * delta, Quick * delta );
		}

		(float, float) Correct()
		{
			var (end, way) = barrel();
			var wanted = target - end;
			if ( wanted.Length < 1 || way.Length < 0.01f ) return (0, 0);
			var (a, b) = (RageRig.Way( way ), RageRig.Way( wanted ));
			var much = share;
			// A gun on its way up from beside their leg points nowhere in particular yet
			var apart = MathF.Acos( Math.Clamp( Vector3.Dot( way, wanted ) / (way.Length * wanted.Length), -1, 1 ) ) * (180 / MathF.PI);
			if ( much < 0.99f ) much *= Math.Clamp( (85 - apart) / 45, 0, 1 );
			var (yaw, pitch) = (Math.Clamp( Degrees.Wrap( b.Yaw - a.Yaw ), -Sitting, Sitting ) * much, Math.Clamp( b.Pitch - a.Pitch, -Sitting, Sitting ) * much);
			rig.Twist( yaw, pitch, a.Yaw + yaw );
			return (yaw, pitch);
		}
	}
}
