namespace RageMounts.Gameplay;

/// <summary>The view from behind something that's being driven or ridden, which can be looked around from.</summary>
/// <param name="settles">Whether it goes back to looking ahead by itself, as behind a car.</param>
internal sealed class ChaseCamera( bool settles )
{
	float yaw, pitch, heading, untouched, fov, near = 1, close;
	bool begun;

	/// <summary>Which way it looks, in the world.</summary>
	public float Yaw => settles ? heading + yaw : yaw;
	public float Pitch => pitch;

	public void Begin( float facing ) => (begun, heading, yaw, pitch, untouched, fov, near) = (true, facing, settles ? 0 : facing, 9, 10, 0, 1);
	public void End() => (begun, Close) = (false, false);
	/// <summary>Whether they're aiming at something, which brings it nearer and to one side.</summary>
	public bool Close { get; set; }
	/// <summary>Moves it by a few degrees, as a gun going off does.</summary>
	public void Nudge( float left, float down ) => (yaw, pitch) = (Wrap( yaw + left ), Math.Clamp( pitch + down, -45, 75 ));

	/// <summary>Turns it with the mouse, once a frame.</summary>
	/// <param name="facing">Which way whatever it follows is facing.</param>
	public void Look( PlayerController player, float facing, float speed )
	{
		if ( !begun ) Begin( facing );
		var turn = player.UseInputControls ? Input.AnalogLook * player.LookSensitivity : default;
		untouched = MathF.Abs( turn.yaw ) + MathF.Abs( turn.pitch ) > 0.02f ? 0 : untouched + Time.Delta;
		yaw = Wrap( yaw + turn.yaw );
		pitch = Math.Clamp( pitch + turn.pitch, -45, 75 );
		if ( Close ) untouched = 0;
		heading = Wrap( heading + Wrap( facing - heading ) * (1 - MathF.Exp( -Time.Delta * 5 )) );
		if ( !settles || untouched < 1.4f || MathF.Abs( speed ) < 60 ) return;
		var ease = 1 - MathF.Exp( -Time.Delta * 2.2f );
		yaw -= yaw * ease;
		pitch += (9 - pitch) * ease;
	}

	/// <param name="middle">What to look at.</param>
	/// <param name="back">How far behind it to be.</param>
	public void Show( ref CameraView view, Scene scene, Vector3 middle, float back, float speed, GameObject what, GameObject who )
	{
		if ( !begun ) return;
		var rotation = Rotation.From( pitch, Yaw, 0 );
		var fast = Math.Clamp( MathF.Abs( speed ) / 1800, 0, 1 );
		close = close.LerpTo( Close ? 1 : 0, 1 - MathF.Exp( -RealTime.SmoothDelta * 8 ) );
		middle += (rotation.Right * 24 + Vector3.Up * 4) * close;
		back *= 1 - 0.42f * close;
		var wanted = middle - rotation.Forward * back * (1 + fast * 0.12f);
		var tr = scene.Trace.FromTo( middle, wanted ).Radius( 7 ).IgnoreGameObjectHierarchy( what ).IgnoreGameObjectHierarchy( who ).WithoutTags( "player", "trigger", "ragefolk" ).Run();
		// Straight in when something's in the way, and slowly out again
		var clear = tr.Hit ? tr.Fraction : 1;
		near = clear < near ? clear : near.LerpTo( clear, 1 - MathF.Exp( -Time.Delta * 3 ) );
		fov = fov == 0 ? 54 : fov.LerpTo( 54 + fast * 12 - 12 * close, 1 - MathF.Exp( -Time.Delta * 3 ) );
		view.Position = middle + (wanted - middle) * near;
		view.Rotation = rotation;
		view.FieldOfView = fov;
	}

	static float Wrap( float x ) => Core.Animation.Degrees.Wrap( x );
}
