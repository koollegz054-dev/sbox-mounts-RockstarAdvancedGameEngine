using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.World;

/// <summary>A model that stands somewhere on a game's map, however many times.</summary>
internal sealed class WorldKind
{
	public string Name { get => name ??= Called?.Invoke( Hash ) ?? $"{Hash:x8}"; init => name = value; }
	string name;
	/// <summary>For those that are only known by their hash until somebody asks: gives what that stands for, or null.</summary>
	public Func<uint, string> Called { get; init; }
	/// <summary>Its hash, which is also which model to take from a file that holds several.</summary>
	public uint Hash { get; init; }
	/// <summary>A ball that contains all of it, from its own origin.</summary>
	public RVec3 Middle { get; init; }
	public float Radius { get; init; }
	/// <summary>Where the game that made the map keeps it. Only that game's code looks at this.</summary>
	public object Source { get; init; }
	/// <summary>The same for GTA V, which has so many that these have to be small: the hashes of its texture dictionary and of the file it's in together with others, and what kind of file.</summary>
	public uint Textures { get; init; }
	public uint Dictionary { get; init; }
	public byte Form { get; init; }
	/// <summary>And which of the ways it can be coloured this one is.</summary>
	public byte Tint { get; init; }
	/// <summary>And whether it has something to bump into along with it.</summary>
	public bool Solid { get; init; }
	/// <summary>One of the simpler ones for a distance, which don't throw shadows of their own.</summary>
	public bool IsFar { get; init; }
	/// <summary>A bit for each hour of the day it's there, or zero if it always is. Lit windows and signs are models of their own.</summary>
	public uint Hours { get; init; }
	/// <summary>It opens, so it isn't part of the walls.</summary>
	public bool Door { get; init; }
	/// <summary>
	/// Metres past which it's too small to make out, known once it's been read. RDR1's map doesn't say how big its props are,
	/// and a bottle shouldn't be drawn from as far as a wagon.
	/// </summary>
	public float Limit { get; set; } = float.MaxValue;
}

/// <summary>
/// Somewhere a model stands, or a group of others. Both games build their world as a tree: a whole block in one crude model,
/// which its buildings take over from as you get closer, which in turn give way to everything they're really made of.
/// </summary>
internal struct WorldNode
{
	/// <summary>Which of the map's models, or negative if it only holds others together.</summary>
	public int Kind;
	public RVec3 Position;
	public RQuat Rotation;
	/// <summary>How much larger than its model it is, across and up.</summary>
	public float Scale, Up;
	/// <summary>What distances are measured to: a point, or a box if half its size is given.</summary>
	public RVec3 Middle, Half;
	/// <summary>How big it is, from its middle.</summary>
	public float Radius;
	/// <summary>Metres it can be seen from.</summary>
	public float Reach;
	/// <summary>Metres from which the ones inside it take over.</summary>
	public float Split;
	/// <summary>The ones inside it, which are next to each other.</summary>
	public int First, Count;
	/// <summary>Whether its own distance says if it's seen. Otherwise it goes by that of the one it's in, so a building changes all at once.</summary>
	public bool Apart;
	/// <summary>Too small a part of what it's in to wait for.</summary>
	public bool Minor;

	public readonly float DistanceTo( RVec3 eye )
	{
		var d = eye - Middle;
		if ( Half == RVec3.Zero ) return MathF.Sqrt( d.LengthSquared );
		return MathF.Sqrt( new RVec3( MathF.Max( 0, MathF.Abs( d.X ) - Half.X ), MathF.Max( 0, MathF.Abs( d.Y ) - Half.Y ), MathF.Max( 0, MathF.Abs( d.Z ) - Half.Z ) ).LengthSquared );
	}
}

/// <summary>A named place to go to.</summary>
internal readonly record struct WorldPlace( string Name, RVec3 Position, float Facing );

/// <summary>From inside this box, these can't be seen, as something stands in the way. The people who built the city worked them out.</summary>
internal readonly record struct WorldBlind( RVec3 Min, RVec3 Max, uint[] Hidden )
{
	public bool Contains( RVec3 p ) => p.X >= Min.X && p.Y >= Min.Y && p.Z >= Min.Z && p.X <= Max.X && p.Y <= Max.Y && p.Z <= Max.Z;
}

/// <summary>A solid box inside a building that whatever is behind it can't be seen past. It only turns about upright.</summary>
/// <param name="Half">Half its size along its own sides, with the height last.</param>
internal readonly record struct WorldWall( RVec3 Middle, RVec3 Half, float Sin, float Cos );

/// <summary>A flat piece of water, by its corners going round.</summary>
internal readonly record struct WorldWater( RVec3 A, RVec3 B, RVec3 C, RVec3 D );

/// <summary>The rooms inside a building, that come as one: what the game calls them, where they are and how far they reach.</summary>
internal readonly record struct WorldRoom( uint Model, string Name, RVec3 Position, RQuat Rotation, RVec3 Middle, RVec3 Half );

/// <summary>
/// A whole game's map: every model there is on it and where, but nothing of what they look like. It takes a few megabytes, so
/// it stays in memory, and what's near is found with <see cref="Look"/>.
/// </summary>
internal sealed class WorldMap
{
	/// <summary>The rooms inside buildings.</summary>
	public WorldRoom[] Rooms { get; init; } = [];
	public string Name { get; init; }
	public WorldKind[] Kinds { get; init; } = [];
	public NodeList Nodes { get; init; } = Array.Empty<WorldNode>();
	/// <summary>The nodes that aren't inside another.</summary>
	public int[] Roots { get; init; } = [];
	public WorldPlace[] Places { get; set; } = [];
	public WorldBlind[] Blinds { get; init; } = [];
	/// <summary>Where there's water to swim in, by its surface.</summary>
	public WorldWater[] Water { get; set; } = [];
	/// <summary>What the water looks like, if that's more than those flat pieces.</summary>
	public RageSolid Shores { get; init; }
	public WorldWall[] Walls { get; init; } = [];
	/// <summary>Whether Z points up, and not Y.</summary>
	public bool ZUp { get; init; }

	/// <summary>Roots by how far they can be seen, each sorted into squares as big as that.</summary>
	readonly List<(float Size, Dictionary<(int, int), List<int>> Squares)> grids = [];

	static readonly float[] Sizes = [64, 128, 256, 512, 1024, 4096, 100_000];

	/// <summary>Sorts the roots. Has to be done once before anything is looked up.</summary>
	public WorldMap Sorted()
	{
		grids.Clear();
		foreach ( var size in Sizes ) grids.Add( (size, []) );
		foreach ( var root in Roots )
		{
			var node = Nodes[root];
			var far = node.Reach + MathF.Max( node.Half.X, MathF.Max( node.Half.Y, node.Half.Z ) );
			var at = 0;
			while ( at < Sizes.Length - 1 && far > Sizes[at] ) at++;
			var (size, squares) = grids[at];
			var square = Square( node.Middle, size );
			if ( !squares.TryGetValue( square, out var list ) ) squares[square] = list = [];
			list.Add( root );
		}
		return this;
	}

	(int, int) Square( RVec3 p, float size )
	{
		var (a, b) = Flat( p );
		return ((int)MathF.Floor( Math.Clamp( a, -200_000f, 200_000f ) / size ), (int)MathF.Floor( Math.Clamp( b, -200_000f, 200_000f ) / size ));
	}

	/// <summary>A point without its height.</summary>
	public (float A, float B) Flat( RVec3 p ) => ZUp ? (p.X, p.Y) : (p.X, p.Z);
	public float Height( RVec3 p ) => ZUp ? p.Z : p.Y;

	/// <summary>The roots that could be seen from somewhere, and a few that can't quite.</summary>
	/// <param name="stretch">How much further than usual everything can be seen.</param>
	public IEnumerable<int> Near( RVec3 eye, float stretch )
	{
		foreach ( var (size, squares) in grids )
		{
			if ( squares.Count == 0 ) continue;
			var around = Math.Clamp( (int)MathF.Ceiling( MathF.Max( 1, stretch ) ), 1, 8 );
			var (x, y) = Square( eye, size );
			for ( var i = x - around; i <= x + around; i++ )
				for ( var j = y - around; j <= y + around; j++ )
					if ( squares.TryGetValue( (i, j), out var list ) )
						foreach ( var root in list ) yield return root;
		}
	}
}

/// <summary>How far along a model is.</summary>
internal enum WorldState : byte { Missing, Ready, Hopeless }

/// <summary>
/// Works out what to show from somewhere, and what to load first. It only does sums on the map, so it can run on another
/// thread while the game goes on.
/// </summary>
internal sealed class WorldLook( WorldMap map, bool frontier = false )
{
	/// <summary>How much further away than it's shown from something is loaded, so it's there in time.</summary>
	const float Ahead = 1.2f, AheadMetres = 12;
	/// <summary>
	/// How soon something's needed compared to what's to be seen now: what keeps something close by from being shown as it
	/// should, and what's only for later.
	/// </summary>
	const float Pressing = 0.25f, Later = 2.2f;
	/// <summary>Smaller than this for how far away it is, nothing has to wait for it.</summary>
	const float Slight = 0.012f;
	/// <summary>Metres the camera could be from here before this is worked out again, without anybody having moved.</summary>
	const float Swing = 5;
	/// <summary>How much further away than that something stays as it is, or it would keep changing for someone right at the edge.</summary>
	const float Linger = 1.06f;
	/// <summary>Metres high something has to be to be seen past the haze, how many more add as much again, and the most that comes to.</summary>
	const float TallFrom = 45, TallMetres = 150;
	internal const float Furthest = 1.7f;

	/// <summary>The nodes to show.</summary>
	public List<int> Shown { get; } = [];
	/// <summary>The ones that would be, if something bigger weren't in front of them.</summary>
	public List<int> Hidden { get; } = [];
	readonly List<int> before = [];
	/// <summary>The models that are needed or soon will be, and how badly: less is more.</summary>
	public Dictionary<int, float> Wanted { get; } = [];
	/// <summary>How many of the simpler models the city says can't be seen from here.</summary>
	public int Blind { get; private set; }
	/// <summary>How many places are close enough to be shown in detail, but what that takes isn't there yet.</summary>
	public int Late { get; private set; }
	/// <summary>How many should be seen that have nothing at all to show yet.</summary>
	public int Gaps { get; private set; }
	/// <summary>One for every place it's seen from.</summary>
	readonly List<WorldShade> shades = [new()];

	readonly HashSet<uint> hidden = [], here = [];
	readonly HashSet<int> roots = [];
	/// <summary>Which nodes had given way to the ones inside them last time, and which were seen.</summary>
	readonly bool[] opened = new bool[map.Nodes.Length], visible = new bool[map.Nodes.Length];
	WorldState[] states;
	RVec3 eye, forward;
	RVec3[] others = [];
	RVec3 heading;
	float stretch, ahead, sight, rush, hurry;
	/// <summary>The bit of the hour that it is.</summary>
	uint now;

	/// <param name="from">Where the camera is.</param>
	/// <param name="towards">Which way it looks. What's behind it can wait.</param>
	/// <param name="detail">How far to show things, compared to the game itself.</param>
	/// <param name="known">How far along each model is.</param>
	/// <param name="within">Metres past which the haze hides everything, so there's nothing to show there.</param>
	/// <param name="going">Metres and which way from here someone will be in a moment, which should be loaded by then.</param>
	/// <param name="spare">Metres more to load all round, if there's room for it.</param>
	/// <param name="also">
	/// Where else it's about to be seen from, as a film cuts from one side of a room to the other. Everything is as it should be
	/// from all of them at once, so nothing has to change when that happens.
	/// </param>
	/// <param name="hour">Which hour of the day it is, from 0 to 23.</param>
	public void Look( RVec3 from, RVec3 towards, float detail, WorldState[] known, float within = float.MaxValue, RVec3 going = default, float spare = 0, RVec3[] also = null, int hour = 12 )
	{
		now = 1u << hour;
		(sight, rush, hurry, Late, Gaps) = (within, AheadMetres + spare, MathF.Sqrt( going.LengthSquared ), 0, 0);
		others = also ?? [];
		heading = hurry > 0.1f ? going * (1 / hurry) : default;
		before.Clear();
		before.AddRange( Shown );
		before.AddRange( Hidden );
		foreach ( var node in before ) visible[node] = true;
		Shown.Clear(); Hidden.Clear(); Wanted.Clear(); hidden.Clear();
		(eye, forward, stretch, states, Blind) = (from, towards, detail, known, 0);
		ahead = Ahead * detail;
		foreach ( var blind in map.Blinds ) if ( blind.Contains( from ) ) foreach ( var model in blind.Hidden ) hidden.Add( model );
		foreach ( var other in others )
		{
			if ( hidden.Count == 0 ) break;
			here.Clear();
			foreach ( var blind in map.Blinds ) if ( blind.Contains( other ) ) foreach ( var model in blind.Hidden ) here.Add( model );
			hidden.IntersectWith( here );
		}
		if ( others.Length == 0 ) foreach ( var root in map.Near( from, MathF.Max( ahead, Ahead ) ) ) Visit( root, map.Nodes[root].DistanceTo( from ) );
		else
		{
			roots.Clear();
			foreach ( var point in others.Prepend( from ) )
				foreach ( var root in map.Near( point, MathF.Max( ahead, Ahead ) ) )
					if ( roots.Add( root ) ) Visit( root, Away( map.Nodes[root] ) );
		}
		foreach ( var node in before ) visible[node] = false;
		while ( shades.Count <= others.Length ) shades.Add( new() );
		for ( var i = 0; i <= others.Length; i++ ) shades[i].Cast( map.Walls, i == 0 ? from : others[i - 1], Swing + hurry * 0.2f );
		var left = 0;
		for ( var i = 0; i < Shown.Count; i++ )
			if ( IsCovered( map.Nodes[Shown[i]] ) ) Hidden.Add( Shown[i] ); else Shown[left++] = Shown[i];
		Shown.RemoveRange( left, Shown.Count - left );
	}

	/// <summary>Whether there's something in front of it from wherever it's seen.</summary>
	bool IsCovered( in WorldNode node )
	{
		for ( var i = 0; i <= others.Length; i++ ) if ( !shades[i].Covers( node.Middle, node.Radius ) ) return false;
		return true;
	}

	/// <summary>How far it is from the nearest of the places it's seen from.</summary>
	float Away( in WorldNode node )
	{
		var least = node.DistanceTo( eye );
		foreach ( var other in others ) least = MathF.Min( least, node.DistanceTo( other ) );
		return least;
	}

	/// <summary>Whether it's another time of the day than the one it's there at.</summary>
	bool IsAway( in WorldNode node ) => node.Kind >= 0 && map.Kinds[node.Kind].Hours is not 0 and var hours && (hours & now) == 0;

	/// <param name="seen">The distance that says whether it's seen at all.</param>
	void Visit( int index, float seen, float measured = -1 )
	{
		var node = map.Nodes[index];
		if ( IsAway( node ) ) return;
		var reach = ReachOf( node );
		var rush = Rush( node );
		if ( seen > ScaledReach( node, reach, ahead ) + rush ) return;

		var own = measured >= 0 ? measured : node.Half == RVec3.Zero && node.Apart ? seen : Away( node );
		var end = SightOf( node );
		if ( own > end + rush ) return;
		// If the game hasn't got the simpler one, what it's made of has to do from further away
		var spare = node.Kind >= 0 && states[node.Kind] == WorldState.Hopeless ? 2 : 1;
		var split = SplitAt( node );
		var open = opened[index] = node.Count > 0 && own < split * spare * (opened[index] ? Linger : 1);
		var blind = IsBlind( node );
		if ( blind ) Blind++;
		if ( open )
		{
			// Takes over only once everything that matters is there, or there'd be holes in the street
			if ( node.Kind < 0 || blind || Complete( node, own ) ) { Inside( node, own ); return; }
			Late++;
		}
		else if ( node.Count > 0 && own < split * Ahead + rush ) Prepare( node, own, Later );

		if ( node.Kind < 0 || blind ) return;

		var state = states[node.Kind];
		var visibleReach = ScaledReach( node, reach, stretch );
		// Right next to it there's no point in loading what's only for a distance
		if ( !open || own > split * 0.6f ) Want( node, own, own > end || seen > visibleReach ? Later : 1 );
		if ( state == WorldState.Ready && own < end * (visible[index] ? Linger : 1) && seen < visibleReach * (visible[index] ? Linger : 1) )
		{
			Shown.Add( index );
			if ( open ) Prepare( node, own, Pressing );
		}
		else if ( open ) Inside( node, own );
		else if ( state == WorldState.Missing && own < end && seen < visibleReach ) Gaps++;
	}

	/// <summary>Whether it's one of the simpler models that the city says can't be seen from here.</summary>
	bool IsBlind( in WorldNode node ) => hidden.Count > 0 && node.Kind >= 0 && map.Kinds[node.Kind].IsFar && hidden.Contains( map.Kinds[node.Kind].Hash );

	/// <summary>
	/// Seeing less far only makes things simpler sooner. The simple ones are seen from as far as ever. Seeing further goes for what's
	/// big enough to be made out from there: both games stop drawing something once it's only a few dots, and so does this.
	/// </summary>
	float Stretch( in WorldNode node, float usual )
	{
		if ( node.Kind < 0 ) return usual;
		var kind = map.Kinds[node.Kind];
		if ( kind.IsFar ) return MathF.Max( usual, usual / stretch );
		// One metre is what they have if it isn't known
		if ( usual <= 1 || kind.Radius == 1 ) return usual;
		var reach = MathF.Max( 1, MathF.Min( node.Reach, kind.Limit ) );
		return Math.Clamp( node.Radius * Smallest / reach, 1, usual );
	}
	/// <summary>How many times its own radius away something's too small to matter, which is about seven dots across on a usual screen.</summary>
	const float Smallest = 180;

	/// <summary>Where the haze has swallowed it. What stands tall can still be made out against the sky for a while.</summary>
	float SightOf( in WorldNode node )
	{
		var tall = (map.ZUp ? node.Half.Z : node.Half.Y) * 2;
		return tall < TallFrom ? sight : sight * (1 + MathF.Min( Furthest - 1, (tall - TallFrom) / TallMetres ));
	}

	/// <summary>How many metres sooner to load something than it's needed. What somebody's on their way to comes first.</summary>
	float Rush( in WorldNode node )
	{
		if ( hurry <= 0.1f ) return rush;
		var towards = node.Middle - eye;
		var away = MathF.Sqrt( towards.LengthSquared );
		var along = away <= node.Radius ? 1 : (towards.X * heading.X + towards.Y * heading.Y + towards.Z * heading.Z + node.Radius) / away;
		return rush + hurry * Math.Clamp( along, 0.15f, 1 );
	}

	float ReachOf( in WorldNode node ) => node.Kind < 0 ? node.Reach : MathF.Min( node.Reach, map.Kinds[node.Kind].Limit );

	// Protect near components only. Distant and standalone props retain their authored range.
	float ScaledReach( in WorldNode node, float reach, float detail )
	{
		var range = reach * Stretch( node, detail );
		if ( !frontier || node.Apart || node.Kind < 0 || node.Minor ) return range;
		var near = node.Half == RVec3.Zero ? node.Radius + 10 : 10;
		return Math.Max( range, Math.Min( near, map.Kinds[node.Kind].Limit ) );
	}

	// An RDR2 building can be dozens of metres across. Adaptive detail must not
	// shrink the switch inside the building, leaving a proxy in front of the camera.
	float SplitAt( in WorldNode node ) => frontier && node.Count > 0 && node.Kind >= 0
		? MathF.Max( node.Split * stretch, node.Half == RVec3.Zero ? node.Radius + 14 : 14 ) : node.Split * stretch;

	float ChildDistance( in WorldNode child, float own, float away ) => child.Apart ? away : frontier ? MathF.Min( own, away ) : own;

	void Inside( in WorldNode node, float own )
	{
		for ( var i = node.First; i < node.First + node.Count; i++ )
		{
			var child = map.Nodes[i];
			if ( !frontier && !child.Apart ) { Visit( i, own ); continue; }
			var away = Away( child );
			Visit( i, ChildDistance( child, own, away ), away );
		}
	}

	/// <summary>Whether everything in it that should be seen from here can be.</summary>
	bool Complete( in WorldNode node, float own )
	{
		for ( var i = node.First; i < node.First + node.Count; i++ )
		{
			var child = map.Nodes[i];
			if ( child.Minor || child.Kind < 0 || states[child.Kind] != WorldState.Missing || IsAway( child ) ) continue;
			var away = Away( child );
			// Nothing past any of this is ever loaded, so waiting for it would be forever
			if ( ChildDistance( child, own, away ) >= ScaledReach( child, ReachOf( child ), stretch ) || away >= SightOf( child ) || child.Radius < away * Slight ) continue;
			// The ones inside it will do if they're all there already
			var opens = child.Count > 0 && away < SplitAt( child ) * (opened[i] ? Linger : 1);
			if ( opens ? Complete( child, away ) : IsBlind( child ) ) continue;
			return false;
		}
		return true;
	}

	/// <summary>Wants what's inside without showing it.</summary>
	void Prepare( in WorldNode node, float own, float soon )
	{
		for ( var i = node.First; i < node.First + node.Count; i++ )
		{
			var child = map.Nodes[i];
			if ( IsAway( child ) ) continue;
			var away = Away( child );
			var distance = ChildDistance( child, own, away );
			var rush = Rush( child );
			if ( distance > ScaledReach( child, ReachOf( child ), ahead ) + rush || away > SightOf( child ) + rush ) continue;
			if ( child.Kind >= 0 && !IsBlind( child ) ) Want( child, distance, distance > ScaledReach( child, ReachOf( child ), stretch ) ? Later : soon );
			if ( child.Count > 0 && away < SplitAt( child ) * (opened[i] ? Linger : 1) ) Prepare( child, away, soon );
		}
	}

	void Want( in WorldNode node, float distance, float soon )
	{
		// Big and near first, and what's in front of the camera before what's behind it
		var towards = node.Middle - eye;
		var behind = others.Length == 0 && towards.X * forward.X + towards.Y * forward.Y + towards.Z * forward.Z < -node.Radius;
		var urgency = (2 + MathF.Max( 0, distance - node.Radius )) * (behind ? 2.5f : 1) * soon / MathF.Sqrt( MathF.Max( 1, node.Radius ) );
		if ( !Wanted.TryGetValue( node.Kind, out var known ) || urgency < known ) Wanted[node.Kind] = urgency;
	}
}

/// <summary>
/// What can't be seen because a building is in the way. The city's makers put plain boxes inside its buildings for this, and
/// from any one place only the few that take up most of the view are worth checking against.
/// </summary>
internal sealed class WorldShade
{
	const int Most = 40, MaxSides = 9;
	/// <summary>Metres something has to be hidden by.</summary>
	const float Slack = 0.5f;
	const float Furthest = 350, Smallest = 0.02f;

	struct Shadow
	{
		public WorldWall Wall;
		/// <summary>The sides of the space behind it, from the wall's own middle and turned with it. Inside is above zero.</summary>
		public RVec4[] Sides;
		public int Count;
		/// <summary>How far away the nearest of it is.</summary>
		public float Away;
		/// <summary>Which of the sides stay where they are when the eye moves about.</summary>
		public int Still;
	}

	readonly Shadow[] shadows = [.. Enumerable.Range( 0, Most ).Select( _ => new Shadow { Sides = new RVec4[MaxSides] } )];
	readonly List<(float Size, int Wall)> best = [];
	int count;
	float swing;
	RVec3 from;

	/// <param name="moves">Metres from there it still has to be true.</param>
	public void Cast( WorldWall[] walls, RVec3 eye, float moves = 0 )
	{
		(count, swing, from) = (0, moves, eye);
		best.Clear();
		for ( var i = 0; i < walls.Length; i++ )
		{
			ref readonly var wall = ref walls[i];
			var away = (wall.Middle - eye).LengthSquared;
			if ( away > Furthest * Furthest ) continue;
			var size = MathF.Max( wall.Half.X, wall.Half.Y ) * wall.Half.Z * 4 / MathF.Max( 25, away );
			if ( size > Smallest ) best.Add( (size, i) );
		}
		best.Sort( ( a, b ) => b.Size.CompareTo( a.Size ) );
		foreach ( var (_, wall) in best )
		{
			if ( count == Most ) break;
			if ( Cast( ref shadows[count], walls[wall], eye ) ) count++;
		}
	}

	static float Part( RVec3 v, int axis ) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
	static RVec3 Along( int axis, float v ) => axis == 0 ? new( v, 0, 0 ) : axis == 1 ? new( 0, v, 0 ) : new( 0, 0, v );
	static RVec3 Local( in WorldWall wall, RVec3 p )
	{
		var d = p - wall.Middle;
		return new( d.X * wall.Cos + d.Y * wall.Sin, d.Y * wall.Cos - d.X * wall.Sin, d.Z );
	}

	static bool Cast( ref Shadow shadow, in WorldWall wall, RVec3 from )
	{
		var eye = Local( wall, from );
		(shadow.Wall, shadow.Count, shadow.Still) = (wall, 0, 0);
		RVec3 past = new( MathF.Max( 0, MathF.Abs( eye.X ) - wall.Half.X ), MathF.Max( 0, MathF.Abs( eye.Y ) - wall.Half.Y ), MathF.Max( 0, MathF.Abs( eye.Z ) - wall.Half.Z ) );
		shadow.Away = MathF.Max( 1, MathF.Sqrt( past.LengthSquared ) );
		// Which of its faces can be seen: one end of each side, or neither
		Span<int> seen = stackalloc int[3];
		var any = false;
		for ( var axis = 0; axis < 3; axis++ )
		{
			seen[axis] = Part( eye, axis ) > Part( wall.Half, axis ) ? 1 : Part( eye, axis ) < -Part( wall.Half, axis ) ? -1 : 0;
			if ( seen[axis] == 0 ) continue;
			any = true;
			var facing = Along( axis, -seen[axis] );
			shadow.Still |= 1 << shadow.Count;
			shadow.Sides[shadow.Count++] = new( facing.X, facing.Y, facing.Z, Part( wall.Half, axis ) );
		}
		if ( !any ) return false;

		// Then the planes from the eye along each edge between a face that's seen and one that isn't
		for ( var a = 0; a < 3; a++ )
			for ( var b = a + 1; b < 3; b++ )
				for ( var ends = 0; ends < 4; ends++ )
				{
					int endA = (ends & 1) == 0 ? -1 : 1, endB = (ends & 2) == 0 ? -1 : 1;
					if ( (seen[a] == endA) == (seen[b] == endB) || shadow.Count == MaxSides ) continue;
					var c = 3 - a - b;
					var corner = Along( a, endA * Part( wall.Half, a ) ) + Along( b, endB * Part( wall.Half, b ) ) - eye;
					var normal = Cross( corner, Along( c, 1 ) );
					var length = MathF.Sqrt( normal.LengthSquared );
					if ( length < 1e-4f ) return false;
					normal *= 1 / length;
					var off = -(normal.X * eye.X + normal.Y * eye.Y + normal.Z * eye.Z);
					if ( off < 0 ) (normal, off) = (normal * -1, -off);
					// Nothing comes into view from under it, however far anybody walks
					if ( b == 2 && endB < 0 && seen[2] >= 0 ) shadow.Still |= 1 << shadow.Count;
					shadow.Sides[shadow.Count++] = new( normal.X, normal.Y, normal.Z, off );
				}
		return true;
	}

	static RVec3 Cross( RVec3 a, RVec3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );

	/// <summary>Whether all of a ball is hidden behind one of them.</summary>
	public bool Covers( RVec3 middle, float radius )
	{
		var away = MathF.Sqrt( (middle - from).LengthSquared );
		for ( var i = 0; i < count; i++ )
		{
			ref readonly var shadow = ref shadows[i];
			var p = Local( shadow.Wall, middle );
			// A step to the side uncovers more of what's far behind a wall than of what's right behind it
			var more = swing * MathF.Max( 0, away / shadow.Away - 1 );
			var hidden = true;
			for ( var side = 0; side < shadow.Count && hidden; side++ )
			{
				ref readonly var s = ref shadow.Sides[side];
				hidden = p.X * s.X + p.Y * s.Y + p.Z * s.Z + s.W >= radius + Slack + ((shadow.Still >> side & 1) == 0 ? more : 0);
			}
			if ( hidden ) return true;
		}
		return false;
	}
}
