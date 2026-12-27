using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// What's solid on a game's map, and where there's water to swim in. It's there in squares around everyone in the game, and
/// anything loose further away stays put until somebody comes near it again.
/// </summary>
internal sealed class WorldGround
{
	/// <summary>Metres around everyone that has to be solid, and how much further away it's let go of.</summary>
	const float Reach = 90, Slack = 45;
	/// <summary>Metres from which water can be swum in, and how deep it is if nothing says.</summary>
	const float WaterReach = 140, Deep = 60, Shallow = 3;
	const float SettleEvery = 0.2f, FallSpeed = -120;

	/// <summary>A part of a square, ready for s&amp;box.</summary>
	sealed record Part( List<Vector3> Corners, List<int> Triangles, List<byte> Kinds, List<string> Names );

	sealed class Square
	{
		public readonly List<GameObject> Made = [];
		public Queue<Part> Left;
		public bool Ready;
	}

	readonly RageWorld world;
	readonly RageAxes axes;
	readonly SolidMap solids;
	readonly string[] names;
	readonly Dictionary<(int X, int Y), Square> squares = [];
	readonly Dictionary<string, Surface> surfaces = [];
	readonly Dictionary<int, GameObject> pools = [];
	/// <summary>What was moving where there's nothing to stand on yet.</summary>
	readonly HashSet<Rigidbody> held = [];
	readonly List<RVec3> around = [];
	RVec3? expected;
	float expectedUntil, nextSettle;
	bool reading, closed;

	WorldGround( RageWorld owner, SolidMap map, string[] kinds ) => (world, axes, solids, names) = (owner, owner.Host.Axes, map, kinds);

	public static async Task<WorldGround> Open( RageWorld world )
	{
		var (host, map) = (world.Host, world.Map);
		var (solids, names) = await GameTask.RunInThreadAsync( () => (host.OpenSolids( map ), host.ReadSolidNames()) );
		return new WorldGround( world, solids, names );
	}

	/// <summary>Whether everything around is there.</summary>
	public bool IsSettled => around.Count > 0 && !reading && squares.Count > 0 && squares.Values.All( x => x.Ready );
	public bool Has( RVec3 point ) => squares.TryGetValue( solids.SquareOf( point ), out var square ) && square.Ready;
	public void Expect( RVec3 point ) => (expected, expectedUntil) = (point, RealTime.Now + 20);

	/// <param name="also">Other places that have to be solid.</param>
	public void Advance( RVec3 eye, double time, RVec3[] also = null )
	{
		around.Clear();
		// Where people are matters more than where they're looking from
		foreach ( var player in world.Scene.GetAllComponents<PlayerController>() )
			if ( Networking.IsHost || !player.IsProxy ) around.Add( At( player.WorldPosition ) );
		foreach ( var pawn in world.Scene.GetAllComponents<RagePawn>() ) around.Add( At( pawn.WorldPosition ) );
		if ( RealTime.Now > expectedUntil ) expected = null;
		if ( expected is { } soon ) around.Add( soon );
		if ( also is not null ) around.AddRange( also ); else around.Add( eye );

		if ( !reading && RealTime.Now > nextRead ) ReadNext();
		Make( time );
		Settle();
	}

	RVec3 At( Vector3 p ) => axes.FromPosition( new( p.x, p.y, p.z ) );

	/// <summary>How far the nearest person is from a square.</summary>
	float Away( (int X, int Y) square )
	{
		var least = float.MaxValue;
		foreach ( var p in around )
		{
			var (a, b) = world.Map.Flat( p );
			float x = square.X * SolidMap.Size, y = square.Y * SolidMap.Size;
			var (dx, dy) = (Math.Max( 0, Math.Max( x - a, a - x - SolidMap.Size ) ), Math.Max( 0, Math.Max( y - b, b - y - SolidMap.Size ) ));
			least = Math.Min( least, MathF.Sqrt( dx * dx + dy * dy ) );
		}
		return least;
	}

	void ReadNext()
	{
		(int X, int Y)? best = null;
		var nearest = float.MaxValue;
		var wide = (int)MathF.Ceiling( Reach / SolidMap.Size );
		foreach ( var p in around )
		{
			var (x, y) = solids.SquareOf( p );
			for ( var i = x - wide; i <= x + wide; i++ )
				for ( var j = y - wide; j <= y + wide; j++ )
					if ( !squares.ContainsKey( (i, j) ) && Away( (i, j) ) is var away && away < Reach && away < nearest ) (best, nearest) = ((i, j), away);
		}
		if ( best is { } square ) _ = Read( square );
	}

	/// <summary>When to go on reading, after the PC ran out of memory.</summary>
	float nextRead;

	async Task Read( (int X, int Y) number )
	{
		reading = true;
		var square = squares[number] = new Square();
		List<Part> parts = null;
		var before = world.Host.Shortages;
		try { parts = await GameTask.RunInThreadAsync( () => world.Host.Try( "what's solid", () => solids.Read( number ).Select( Convert ).Where( x => x.Triangles.Count > 0 ).ToList() ) ); }
		catch ( Exception e ) when ( e is not OperationCanceledException ) { world.Host.Warn( $"what's solid at {number.X},{number.Y} couldn't be read: {e.Message}" ); }
		reading = false;
		if ( closed ) return;
		// Without it people would fall through, so it has to be read again
		if ( parts is null && world.Host.Shortages != before ) { squares.Remove( number ); nextRead = RealTime.Now + 1.5f; return; }
		square.Left = new( parts ?? [] );
	}

	/// <summary>Turns a shape into s&amp;box's space. Each of its materials gets a number of its own there.</summary>
	Part Convert( RageSolid solid )
	{
		var part = new Part( solid.Corners.ConvertAll( x => ModelFactory.ToVector( axes.Position( x ) ) ), new( solid.Triangles.Count ), new( solid.Count ), [] );
		var numbers = new Dictionary<byte, int>();
		for ( var i = 0; i < solid.Count; i++ )
		{
			var kind = solid.Materials[i];
			if ( !numbers.TryGetValue( kind, out var number ) )
			{
				var name = kind < names.Length ? names[kind] : null;
				number = SolidKinds.IsNothing( name ) ? -1 : part.Names.Count;
				if ( number >= 0 ) part.Names.Add( name );
				numbers[kind] = number;
			}
			if ( number < 0 ) continue;
			for ( var k = 0; k < 3; k++ ) part.Triangles.Add( solid.Triangles[i * 3 + k] );
			part.Kinds.Add( (byte)number );
		}
		return part;
	}

	void Make( double time )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		while ( timer.Elapsed.TotalMilliseconds < time )
		{
			var next = squares.Where( x => x.Value.Left is not null ).OrderBy( x => Away( x.Key ) ).FirstOrDefault();
			if ( next.Value is not { } square ) return;
			if ( !square.Left.TryDequeue( out var part ) ) { (square.Left, square.Ready) = (null, true); continue; }
			var builder = Model.Builder.WithName( $"{world.Host.Ident}/world/solid_{next.Key.X}_{next.Key.Y}_{square.Made.Count}.vmdl" ).AddCollisionMesh( part.Corners, part.Triangles, part.Kinds );
			foreach ( var name in part.Names ) builder.AddSurface( SurfaceOf( name ) );
			var made = Child( $"Solid {next.Key.X},{next.Key.Y}" );
			made.Tags.Add( "world" );
			var collider = made.AddComponent<ModelCollider>();
			collider.Static = true;
			collider.Model = builder.Create();
			made.Enabled = true;
			square.Made.Add( made );
		}
	}

	GameObject Child( string name )
	{
		var made = new GameObject( world.GameObject, false, name );
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		return made;
	}

	Surface SurfaceOf( string material )
	{
		if ( surfaces.TryGetValue( material ?? "", out var known ) ) return known;
		return surfaces[material ?? ""] = SolidKinds.SurfacesFor( material ).Append( "default" ).Select( Surface.FindByName ).FirstOrDefault( x => x is not null );
	}

	/// <summary>Takes away what's far behind, puts water nearby, and holds or lets go of anything loose.</summary>
	void Settle()
	{
		if ( RealTime.Now < nextSettle ) return;
		nextSettle = RealTime.Now + SettleEvery;
		foreach ( var (number, square) in squares.Where( x => (x.Value.Ready || x.Value.Left is not null) && Away( x.Key ) > Reach + Slack ).ToArray() )
		{
			foreach ( var made in square.Made ) made.Destroy();
			squares.Remove( number );
		}

		for ( var i = 0; i < world.Map.Water.Length; i++ )
		{
			var (min, max) = Around( world.Map.Water[i] );
			var near = around.Exists( p => Outside( min, max, axes.Position( p ) ) < WaterReach * RageAxes.InchesPerMetre );
			if ( near == pools.ContainsKey( i ) ) continue;
			if ( near ) pools[i] = Pool( min, max );
			else if ( pools.Remove( i, out var gone ) ) gone.Destroy();
		}

		held.RemoveWhere( x => !x.IsValid() );
		foreach ( var body in world.Scene.GetAllComponents<Rigidbody>() )
			if ( !body.IsProxy && body.MotionEnabled && !IsPerson( body ) && !Has( At( body.WorldPosition ) ) ) Stop( body );
		foreach ( var body in held.Where( x => Has( At( x.WorldPosition ) ) ).ToArray() )
		{
			body.MotionEnabled = true;
			held.Remove( body );
		}
	}

	static bool IsPerson( Rigidbody body ) => body.GetComponent<PlayerController>( true ).IsValid();

	void Stop( Rigidbody body )
	{
		body.Velocity = 0;
		body.MotionEnabled = false;
		held.Add( body );
	}

	/// <summary>Keeps players from falling through ground that isn't there yet. Anyone flying is left alone.</summary>
	public void Hold()
	{
		foreach ( var player in world.Scene.GetAllComponents<PlayerController>() )
			if ( !player.IsProxy && player.Body.IsValid() && player.Body.MotionEnabled && player.Body.Gravity && player.Body.Velocity.z < FallSpeed && !Has( At( player.WorldPosition ) ) ) Stop( player.Body );
	}

	(Vector3 Min, Vector3 Max) Around( WorldWater water )
	{
		var box = BBox.FromPoints( new[] { water.A, water.B, water.C, water.D }.Select( x => ModelFactory.ToVector( axes.Position( x ) ) ) );
		return (box.Mins, box.Maxs);
	}

	static float Outside( Vector3 min, Vector3 max, RVec3 p )
	{
		var x = Math.Max( 0, Math.Max( min.x - p.X, p.X - max.x ) );
		var y = Math.Max( 0, Math.Max( min.y - p.Y, p.Y - max.y ) );
		return MathF.Sqrt( x * x + y * y );
	}

	/// <summary>Somewhere to swim. Fountains and pools aren't as deep as the sea.</summary>
	GameObject Pool( Vector3 min, Vector3 max )
	{
		var size = max - min;
		var deep = (Math.Min( size.x, size.y ) < 25 * RageAxes.InchesPerMetre ? Shallow : Deep) * RageAxes.InchesPerMetre;
		var made = Child( "Water" );
		made.Tags.Add( "water" );
		made.WorldPosition = new Vector3( (min.x + max.x) / 2, (min.y + max.y) / 2, max.z - deep / 2 );
		var box = made.AddComponent<BoxCollider>();
		box.Scale = new Vector3( size.x, size.y, deep );
		box.IsTrigger = true;
		// The sandbox has something of its own that makes things float and splash
		if ( TypeLibrary.GetType( "WaterVolume" ) is { } type ) made.Components.Create( type );
		made.Enabled = true;
		return made;
	}

	public void Close()
	{
		closed = true;
		foreach ( var body in held ) if ( body.IsValid() ) body.MotionEnabled = true;
		held.Clear();
		foreach ( var square in squares.Values ) foreach ( var made in square.Made ) made.Destroy();
		foreach ( var pool in pools.Values ) pool.Destroy();
		squares.Clear();
		pools.Clear();
	}
}
