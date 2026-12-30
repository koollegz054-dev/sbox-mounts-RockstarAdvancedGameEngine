using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Shows the player where to go: a mark on the small map with the way there along the streets, as GTA IV has it, and a ring on
/// the ground at the place itself.
/// </summary>
internal sealed class MissionGuide( RageMission mission )
{
	/// <summary>Metres from the route that mean somebody has gone another way, and for how many seconds.</summary>
	const float Astray = 24, For = 1.2f;
	const int Rings = 4;

	RoadMap roads;
	RoadRoute route;
	Task<RoadRoute> finding;
	readonly List<(float X, float Y)> rest = [];
	RVec3? place, aim;
	GameObject thing, ring;
	Color colour;
	float astray, next;

	/// <summary>Whoever else is to be found, besides where it leads.</summary>
	public List<(GameObject What, Color Tint)> Others { get; } = [];
	/// <summary>Whether the way there and the mark blink, to point them out.</summary>
	public bool RouteFlashes { get; set; }
	public bool MarkFlashes { get; set; }
	/// <summary>How many metres it still is, or null if there's no way there.</summary>
	public float? Left => route is null || rest.Count < 2 ? null : Along( rest );

	/// <summary>Reads the streets. Off the main thread.</summary>
	public void Read( RageWorld world ) => roads = world.Host.Try( "its roads", () => world.Streets.Roads );

	/// <summary>Leads to a place.</summary>
	public void To( RVec3 there, Color tint )
	{
		if ( aim is { } same && same.X == there.X && same.Y == there.Y && same.Z == there.Z ) return;
		Clear();
		(place, aim, colour, next) = (there, there, tint, 0);
	}

	/// <summary>Only shows where something is.</summary>
	public void At( GameObject what, Color tint )
	{
		if ( thing == what && what.IsValid() ) return;
		Clear();
		(thing, colour) = (what, tint);
	}

	public void Clear()
	{
		aim = null;
		(place, thing, route, finding, astray) = (null, null, null, null, 0);
		(RouteFlashes, MarkFlashes) = (false, false);
		rest.Clear();
		if ( ring.IsValid() ) ring.Destroy();
		ring = null;
		RageMinimap.Blips.Clear();
		RageMinimap.Way = null;
	}

	/// <summary>Keeps up with somebody. Call it every frame.</summary>
	/// <param name="ahead">Which way they're going.</param>
	public void Update( Vector3 from, Vector3 ahead )
	{
		RageMinimap.Blips.Clear();
		RageMinimap.Way = null;
		var lit = (int)(RealTime.Now * 4) % 2 == 0;
		Others.RemoveAll( x => !Foe.Alive( x.What ) );
		foreach ( var (what, tint) in Others ) { var (x, y) = MapSheet.Flat( what.WorldPosition ); RageMinimap.Blips.Add( new( x, y, tint ) ); }
		if ( thing.IsValid() )
		{
			var (e, n) = MapSheet.Flat( thing.WorldPosition );
			RageMinimap.Blips.Add( new( e, n, colour ) );
			return;
		}
		if ( place is not { } to ) return;
		var there = mission.There( to );
		var (east, north) = MapSheet.Flat( there );
		if ( lit || !MarkFlashes ) RageMinimap.Blips.Add( new( east, north, colour ) );
		Mark( there );
		if ( roads is null ) return;

		if ( finding is { IsCompleted: true } done ) { finding = null; if ( done.IsCompletedSuccessfully && done.Result is { } found ) (route, astray) = (found, 0); }
		if ( (next -= Time.Delta) <= 0 )
		{
			next = 0.1f;
			var (x, y) = roads.Flat( mission.Metres( from ) );
			astray = route is not null && route.Follow( x, y, rest ) > Astray ? astray + 0.1f : 0;
		}
		if ( finding is null && (route is null || astray > For) )
		{
			var (map, start) = (roads, mission.Metres( from ));
			var way = mission.Host.Axes.FromDirection( new( ahead.x, ahead.y, 0 ) );
			finding = GameTask.RunInThreadAsync( () => RoadRoute.Find( map, start, map.Flat( way ), to ) );
			astray = 0;
		}
		if ( route is not null && rest.Count > 1 && (lit || !RouteFlashes) ) RageMinimap.Way = (rest, colour);
	}

	static float Along( List<(float X, float Y)> points )
	{
		var all = 0f;
		for ( var i = 1; i < points.Count; i++ ) all += MathF.Sqrt( (points[i].X - points[i - 1].X) * (points[i].X - points[i - 1].X) + (points[i].Y - points[i - 1].Y) * (points[i].Y - points[i - 1].Y) );
		return all;
	}

	/// <summary>Puts the ring there, once there's ground for it.</summary>
	void Mark( Vector3 there )
	{
		if ( ring.IsValid() || mission.World is not { } world || !world.IsValid() || !world.IsSolidAt( there ) ) return;
		var tr = mission.Scene.Trace.Ray( there + Vector3.Up * 80, there - Vector3.Up * 160 ).WithTag( "world" ).Run();
		if ( !tr.Hit ) return;
		ring = mission.Scene.CreateObject( true );
		ring.Name = "Destination";
		ring.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		ring.WorldPosition = tr.HitPosition;
		const int sides = 40;
		for ( var i = 0; i < Rings; i++ )
		{
			// Brightest on the ground, and fading upwards
			var line = new GameObject( ring, true, "Ring" ).AddComponent<LineRenderer>( false );
			line.UseVectorPoints = true;
			line.VectorPoints = [.. Enumerable.Range( 0, sides + 1 ).Select( x => tr.HitPosition + new Vector3( MathF.Cos( x * MathF.Tau / sides ), MathF.Sin( x * MathF.Tau / sides ), 0 ) * (RageMission.Close * RageAxes.InchesPerMetre) + Vector3.Up * (2 + i * 7) )];
			line.Width = 5f - i * 0.6f;
			line.Color = colour.WithAlpha( 0.85f / (1 + i * 1.6f) );
			(line.Opaque, line.Additive, line.CastShadows, line.Lighting) = (false, true, false, false);
			line.Enabled = true;
		}
	}
}
