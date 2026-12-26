using RageMounts.Core.Animation;

namespace RageMounts.Mounting;

/// <summary>
/// Keeps a barrel on what somebody's aiming at, by twisting their back. An animation only knows how to aim straight ahead,
/// and walking about throws even that off.
/// </summary>
internal sealed class Sights
{
	/// <summary>How far anybody can twist, in degrees, and how long they take to get back on target after a shot.</summary>
	const float Most = 78, Recover = 0.22f;

	/// <summary>How far they've twisted, and where what they aim at was then, from the top of their back.</summary>
	(float Yaw, float Pitch) turned, then;
	float exact = 1;

	/// <summary>Lets go of it again, so they straighten up while they go on to something else instead of all at once.</summary>
	/// <param name="share">How much of it is left.</param>
	public void Relax( RageRig rig, float share )
	{
		if ( rig.Spine.Length > 0 ) rig.Twist( turned.Yaw * share, turned.Pitch * share, then.Yaw );
	}

	/// <param name="barrel">Gives the end of the barrel and which way it points now, in model space.</param>
	/// <param name="target">What to point it at, in model space too.</param>
	/// <param name="share">How much of the way to go, for a gun that's still being raised.</param>
	/// <param name="firing">Whether it's kicking. That's meant to show, so nothing is done about it until it's over.</param>
	public void Point( RageRig rig, Func<(Vector3 End, Vector3 Way)> barrel, Vector3 target, float share, bool firing, float delta )
	{
		if ( rig.Spine.Length == 0 ) return;
		var now = RageRig.Way( target - rig.Bone( rig.Spine[^1] ).Position );
		exact = firing ? 0 : Math.Min( 1, exact + delta / Recover );
		if ( exact < 1 && share > 0.99f )
		{
			// As it was before the shot, except for what they've turned since
			Apply( Degrees.Wrap( turned.Yaw + Degrees.Wrap( now.Yaw - then.Yaw ) ), turned.Pitch + now.Pitch - then.Pitch, now.Yaw );
			if ( exact > 0 ) Correct( exact * exact );
			return;
		}
		var (yaw, pitch) = (0f, 0f);
		// The end of the barrel moves as they turn, so it takes another go or two to get it right
		for ( var i = 0; i < (share > 0.99f ? 3 : 1); i++ )
		{
			var (y, p) = Correct( share );
			(yaw, pitch) = (yaw + y, pitch + p);
		}
		(turned, then) = ((yaw, pitch), now);

		(float, float) Correct( float much )
		{
			var (end, way) = barrel();
			var wanted = target - end;
			if ( wanted.Length < 1 || way.Length < 0.01f ) return (0, 0);
			var (a, b) = (RageRig.Way( way ), RageRig.Way( wanted ));
			// A gun on its way up from beside their leg points nowhere in particular yet
			var apart = MathF.Acos( Math.Clamp( Vector3.Dot( way, wanted ) / (way.Length * wanted.Length), -1, 1 ) ) * (180 / MathF.PI);
			if ( much < 0.99f ) much *= Math.Clamp( (85 - apart) / 45, 0, 1 );
			var (yaw, pitch) = (Math.Clamp( Degrees.Wrap( b.Yaw - a.Yaw ), -Most, Most ) * much, Math.Clamp( b.Pitch - a.Pitch, -Most, Most ) * much);
			rig.Twist( yaw, pitch, a.Yaw + yaw );
			return (yaw, pitch);
		}
		void Apply( float yaw, float pitch, float facing ) => rig.Twist( Math.Clamp( yaw, -Most, Most ), Math.Clamp( pitch, -Most, Most ), facing );
	}
}
