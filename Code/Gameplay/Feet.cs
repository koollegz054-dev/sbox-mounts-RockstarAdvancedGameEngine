using RageMounts.Core.Animation;

namespace RageMounts.Gameplay;

/// <summary>Gets somebody on foot to wherever they want to be: along the ground the game's own people walk on, and around whatever isn't on anybody's map.</summary>
internal sealed class Feet( RagePerson person )
{
	List<Vector3> way;
	Vector3 end, was;
	bool asking, told;
	float ask, waited, stuck, around, bypass;

	/// <summary>One step of the way to somewhere, around whatever's in between.</summary>
	/// <param name="face">Which way to face on the way, or null for where they're going.</param>
	public Wish Go( Vector3 to, int pace, float delta, float yaw, float? face = null )
	{
		var here = person.WorldPosition;
		ask -= delta;
		if ( (to - here).WithZ( 0 ).Length < 26 ) { way = null; return new( yaw, 0, false, false, face ); }
		// A way is asked for again once whoever it leads to has gone somewhere else
		if ( !asking && ask <= 0 && (way is null || (end - to).Length > Math.Max( 90, (to - here).Length * 0.25f )) && RageWorld.Current is { Streets: { Free: true } streets } ) _ = Ask( streets, to );
		while ( way is { Count: > 0 } && ((way[0] - here).WithZ( 0 ).Length < 24 || way.Count > 1 && Vector3.Dot( (way[0] - here).WithZ( 0 ), (way[1] - way[0]).WithZ( 0 ) ) < 0 && (way[0] - here).WithZ( 0 ).Length < 60) ) way.RemoveAt( 0 );
		var next = way is { Count: > 0 } ? way[0] : to;
		var off = (next - here).WithZ( 0 );
		var towards = MathF.Atan2( off.y, off.x ).RadianToDegree();
		// Until they know the way they only set off if it's clear
		if ( !told && (waited += delta) < 4 && !Clear( towards, Math.Clamp( off.Length, 30, 90 ) ) ) return new( yaw, 0, false, false, face );
		// Whatever isn't on anybody's map has to be got round
		stuck = here.WithZ( 0 ).Distance( was.WithZ( 0 ) ) > 12 ? 0 : stuck + delta;
		if ( stuck == 0 ) was = here;
		around -= delta;
		if ( stuck > 0.7f )
		{
			(stuck, around, was) = (0, 0.9f, here);
			bypass = new[] { 55f, -55, 90, -90, 130, -130 }.OrderBy( _ => Game.Random.Float() ).OrderBy( x => MathF.Abs( x ) ).FirstOrDefault( x => Clear( towards + x, 60 ), 180 );
			ask = Math.Min( ask, 0.5f );
		}
		return new( around > 0 ? towards + bypass : towards, pace, false, false, face );
	}

	async Task Ask( Streets streets, Vector3 to )
	{
		(asking, ask) = (true, 2.5f);
		try
		{
			var found = await streets.Walk( person.WorldPosition, to );
			(way, end) = (found, to);
		}
		finally { (asking, told) = (false, true); }
	}

	/// <summary>Whether they could walk that way for so far without running into something or falling off it.</summary>
	public bool Clear( float yaw, float reach )
	{
		var from = person.WorldPosition + Vector3.Up * 34;
		var to = from + Rotation.FromYaw( yaw ).Forward * reach;
		// Whatever they're in the middle of already won't keep them there
		if ( person.Scene.Trace.Ray( from, to ).Radius( 9 ).IgnoreGameObjectHierarchy( person.GameObject ).WithoutTags( "trigger", WorldDoors.Tag ).Run() is { Hit: true, StartedSolid: false } ) return false;
		return person.Scene.Trace.Ray( to, to - Vector3.Up * 90 ).IgnoreGameObjectHierarchy( person.GameObject ).WithoutTags( "trigger", "player" ).Run().Hit;
	}
}
