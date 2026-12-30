using RageMounts.Core.Animation;

namespace RageMounts.Gameplay;

/// <summary>
/// Somewhere to take cover, measured from what's really there: how tall it is, and how far it goes on to either side.
/// Everything solid will do, so that's walls and window sills as well as cars and crates.
/// </summary>
/// <param name="At">On its surface, level with the ground in front of it.</param>
/// <param name="Out">Straight away from it.</param>
/// <param name="Top">Inches up to which it covers somebody without a gap.</param>
/// <param name="Left">Inches from there to where it ends on the left, as seen by someone facing it, or infinity if it goes on.</param>
/// <param name="Right">The same on the right.</param>
/// <param name="LeftRoom">Inches they can go that way before something else is in the way.</param>
internal readonly record struct CoverSpot( Vector3 At, Vector3 Out, float Top, float Left, float Right, float LeftRoom, float RightRoom )
{
	/// <summary>Less than this is nothing to hide behind, and more than that is enough to stand up.</summary>
	public const float LeastTop = 32, Standing = 60;
	/// <summary>Inches somebody's middle is from it, and how far from its end they can still look round it.</summary>
	public const float Gap = 14, AtEdge = 24;
	const float Step = 8, Furthest = 96, Width = 3;

	public bool High => Top >= Standing;
	/// <summary>Which way someone on one side of it faces, along it.</summary>
	public Vector3 Along( bool left ) => Rotation.FromYaw( (-Out).EulerAngles.yaw + (left ? 90 : -90) ).Forward;
	public float End( bool left ) => left ? Left : Right;
	public float Room( bool left ) => left ? LeftRoom : RightRoom;
	/// <summary>Where somebody stands behind it.</summary>
	public Vector3 Stand => At + Out * Gap;
	public CoverKind Kind( bool left ) => new( High, left, End( left ) < AtEdge + 6 );

	static SceneTraceResult Trace( GameObject who, Vector3 from, Vector3 to, float radius ) =>
		who.Scene.Trace.Ray( from, to ).Radius( radius ).IgnoreGameObjectHierarchy( who ).WithoutTags( "trigger", "player", "playerclip", "ragefolk", WorldDoors.Tag ).Run();

	/// <summary>Looks for the best there is near somebody, in the directions they'd expect it.</summary>
	/// <param name="ways">Which ways they look, go and face, best ones first.</param>
	public static CoverSpot? Find( GameObject who, float reach, params Vector3[] ways )
	{
		var feet = who.WorldPosition;
		var tries = new List<(Vector3 Way, float Cost)>();
		void Try( Vector3 way, float handicap )
		{
			way = way.WithZ( 0 ).Normal;
			if ( way.Length < 0.5f ) return;
			var from = feet + Vector3.Up * 24;
			var tr = Trace( who, from, from + way * reach, 4 );
			if ( tr.Hit && !tr.StartedSolid && MathF.Abs( tr.Normal.z ) < 0.45f ) tries.Add( (-tr.Normal.WithZ( 0 ).Normal, tr.Distance + handicap) );
		}
		for ( var i = 0; i < ways.Length; i++ )
			foreach ( var off in new[] { 0f, 25, -25 } ) Try( Rotation.FromYaw( off ) * ways[i], i * 14 + MathF.Abs( off ) * 0.4f );
		// Failing that whatever is right beside them
		for ( var yaw = 0; yaw < 360; yaw += 45 ) Try( Rotation.FromYaw( yaw ).Forward, 60 );
		foreach ( var (way, _) in tries.OrderBy( x => x.Cost ).Take( 6 ) )
			if ( Measure( who, feet, way, reach + 10 ) is { } spot && (spot.Stand - feet).WithZ( 0 ).Length < reach + 20 ) return spot;
		return null;
	}

	/// <summary>Whether there's still something there, even if it wouldn't do to go to.</summary>
	public bool Still( GameObject who )
	{
		foreach ( var height in new[] { 24f, 36 } )
			if ( Trace( who, who.WorldPosition + Vector3.Up * height, who.WorldPosition + Vector3.Up * height - Out * (Gap + 16), 4 ).Hit ) return true;
		return false;
	}

	/// <summary>Measures what's in front of a place.</summary>
	/// <param name="into">Which way to look for it.</param>
	/// <param name="least">How tall it has to be. Something they're behind already may be a little less.</param>
	public static CoverSpot? Measure( GameObject who, Vector3 feet, Vector3 into, float reach, float least = LeastTop )
	{
		var from = feet + Vector3.Up * 24;
		var hit = Trace( who, from, from + into * reach, 2 );
		if ( !hit.Hit || hit.StartedSolid || MathF.Abs( hit.Normal.z ) > 0.45f ) return null;
		var way = hit.Normal.WithZ( 0 ).Normal;
		// Square to it, as it may have been seen from an angle
		var at = (hit.HitPosition).WithZ( feet.z );
		var before = at + way * (Gap + Width);

		// How high it goes without a gap that a bullet fits through
		var top = 0f;
		for ( var height = 24f; height <= 72; height += 4 )
		{
			var here = before + Vector3.Up * height;
			if ( !Trace( who, here, here - way * (Gap + 12), 1.5f ).Hit ) break;
			top = height;
		}
		if ( top < least ) return null;
		// Under a ledge or a low branch nobody can stand up, however tall it is
		if ( top >= Standing && Trace( who, before + Vector3.Up * 34, before + Vector3.Up * 60, 9 ).Hit ) top = Standing - 8;

		var spot = new CoverSpot( at, way, top, 0, 0, 0, 0 );
		var (left, leftRoom) = Side( who, before, way, spot.Along( true ), top );
		var (right, rightRoom) = Side( who, before, way, spot.Along( false ), top );
		// A post hides nobody
		if ( left + right < 14 ) return null;
		return spot with { Left = left, Right = right, LeftRoom = leftRoom, RightRoom = rightRoom };
	}

	/// <summary>How far it goes on to one side, and how far they can go that way.</summary>
	static (float End, float Room) Side( GameObject who, Vector3 before, Vector3 way, Vector3 along, float top )
	{
		// Whether it still hides all it hid
		bool Covers( float off )
		{
			var here = before + along * off;
			foreach ( var height in top >= Standing ? new[] { 30f, 58 } : [Math.Min( 30, top - 1 )] )
				if ( !Trace( who, here + Vector3.Up * height, here + Vector3.Up * height - way * (Gap + 14), 1.5f ).Hit ) return false;
			return true;
		}
		var ahead = Trace( who, before + Vector3.Up * 30, before + Vector3.Up * 30 + along * (Furthest + 30), 8 );
		var room = ahead.Hit ? Math.Max( 0, ahead.Distance - 4 ) : Furthest + 30;
		for ( var off = Step; off <= Furthest; off += Step )
		{
			if ( off > room + 10 ) return (float.PositiveInfinity, room);
			if ( Covers( off ) ) continue;
			// A wall that only steps back a little goes on as far as anyone behind it is concerned
			var beyond = before + along * (off + 10) + Vector3.Up * (top >= Standing ? 52 : Math.Min( 30, top - 1 ));
			if ( Trace( who, beyond, beyond - way * (Gap + 70), 2 ).Hit ) continue;
			// Somewhere in the last step
			var (low, high) = (off - Step, off);
			for ( var i = 0; i < 3; i++ ) { var middle = (low + high) / 2; if ( Covers( middle ) ) low = middle; else high = middle; }
			return (low, room);
		}
		return (float.PositiveInfinity, room);
	}
}
