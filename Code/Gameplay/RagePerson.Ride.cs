using RageMounts.Core.Animation;

namespace RageMounts.Gameplay;

public sealed partial class RagePerson
{
	/// <summary>The car or horse they're about to get on, and which of its seats.</summary>
	(RageBody On, BaseChair Chair, RageVehicle.Seat Seat)? boards;
	float boarding;
	bool enters;

	/// <summary>Where they've been sent, and how fast.</summary>
	(Vector3 To, int Pace)? errand;
	Feet feet;

	/// <summary>Whether they're still on the way to where they've been sent.</summary>
	internal bool Sent => errand is not null;

	/// <summary>Sends them somewhere, whatever's in between. Null has them stay where they are.</summary>
	internal void Send( Vector3? to, int pace = 1 ) => errand = to is { } there ? (there, pace) : null;

	/// <summary>One step of that. Null once they're there.</summary>
	Wish? Walk( float delta, float yaw )
	{
		if ( errand is not { } sent ) return null;
		if ( (sent.To - WorldPosition).WithZ( 0 ).Length < 30 && MathF.Abs( sent.To.z - WorldPosition.z ) < 80 ) { errand = null; return null; }
		return (feet ??= new Feet( this )).Go( sent.To, sent.Pace, delta, yaw );
	}

	/// <summary>Whether they're on the way into a car, or onto a horse.</summary>
	internal bool Boards => boards is not null;

	/// <summary>Has them walk up to a car and get in, the way the game's own people do.</summary>
	internal void GetIn( RageVehicle car, RageVehicle.Seat seat )
	{
		if ( dead || Chair is not null || !car.IsValid() || seat is null ) return;
		(boards, boarding, Resolved) = ((car, seat.Chair, seat), 0, true);
	}

	/// <summary>The same with a horse.</summary>
	internal void GetOn( RageAnimal horse )
	{
		if ( dead || Chair is not null || !horse.IsValid() || !horse.Rideable ) return;
		(boards, boarding, Resolved) = ((horse, horse.Saddle, null), 0, true);
	}

	/// <summary>Goes on with that. Null once there's nothing left of it.</summary>
	Wish? Approach( float delta, float yaw )
	{
		if ( boards is not { } to ) return null;
		var (car, horse) = (to.On as RageVehicle, to.On as RageAnimal);
		var taken = to.Seat?.Rider ?? (horse.IsValid() ? horse.Rider : null);
		if ( !to.On.IsValid() || taken.IsValid() && taken != this || horse is not null && (horse.Dead || horse.Ridden) ) { (boards, Resolved) = (null, false); return null; }
		var door = to.Chair.ExitPoints[0].WorldPosition;
		var off = (door - WorldPosition).WithZ( 0 );
		boarding += delta;
		// Nobody jumps onto one that's moving
		if ( MathF.Abs( car.IsValid() ? car.Speed : horse.Speed ) > 40 ) return off.Length > 90 ? Head( off, 3 ) : new( yaw, 0, false, false );
		if ( off.Length > 26 && boarding < 25 ) return Head( Around( to.On, off ), off.Length > 160 ? 2 : 1 );
		var how = ((ISeating)to.On).GetIn( to.Chair );
		acts.Clear();
		foreach ( var act in how ) acts.Enqueue( act );
		(from, acting, enters) = (to.On, 0, true);
		if ( acts.Count == 0 ) Sit();
		return new( yaw, 0, false, false );

		Wish Head( Vector3 way, int pace ) => new( MathF.Atan2( way.y, way.x ).RadianToDegree(), pace, false, false );
	}

	/// <summary>Past the car's own bodywork, or the horse, if that's between them and where they get on.</summary>
	Vector3 Around( RageBody on, Vector3 off )
	{
		var from = WorldPosition + Vector3.Up * 30;
		var tr = Scene.Trace.Ray( from, from + off.Normal * Math.Min( off.Length, 70 ) ).Radius( 10 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "ragefolk", "player", WorldDoors.Tag ).Run();
		if ( !tr.Hit || tr.Component?.GetComponentInParent<RageBody>() != on ) return off;
		// Along whichever of its sides leads to the closer end
		var here = on.WorldTransform.PointToLocal( WorldPosition );
		var to = on.WorldTransform.PointToLocal( WorldPosition + off );
		var ahead = MathF.Abs( here.y ) > (on is RageVehicle car ? car.Width * 0.5f : 18) ? Vector3.Forward * (here.x + to.x > 0 ? 1 : -1) : Vector3.Left * MathF.Sign( to.y == 0 ? 1 : to.y );
		return on.WorldRotation * ahead * 60;
	}

	void Sit()
	{
		if ( boards is not { } to ) return;
		(boards, enters, Resolved) = (null, false, false);
		if ( to.On is RageVehicle car && car.IsValid() && !to.Seat.Rider.IsValid() ) car.Fill( to.Seat, this );
		else if ( to.On is RageAnimal horse && horse.IsValid() && !horse.Ridden ) horse.Mounted( this );
	}
}
