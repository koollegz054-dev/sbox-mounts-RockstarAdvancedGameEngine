using System.Collections.Concurrent;
using System.Threading;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// What stands around one of GTA V's cutscenes. A few seconds of one can have hundreds of things in them and the next few
/// hundreds of others, so they're read by how large they look, the scene doesn't wait for the small ones, and whatever it has
/// had is kept for as long as there's room, as the camera often goes back. They share their textures the way a map's do.
/// </summary>
internal sealed class SceneSet : IDisposable
{
	/// <summary>Threads reading at once, how many models can wait to be built, and how many to read in one go.</summary>
	const int Readers = 2, MostWaiting = 10, Together = 4;

	/// <summary>One model, with textures of at most so many pixels across.</summary>
	sealed class Piece
	{
		public SetModel From;
		public int Number, Most;
		public WorldModel Model;
		public bool Asked, Built, Hopeless;
		/// <summary>How large it looks, and the last part of the scene that has it.</summary>
		public float Size;
		public int Last;
		public bool IsDone => Built || Hopeless;
	}

	/// <summary>What there is to see in a part of the scene.</summary>
	sealed class Part
	{
		public Dictionary<Piece, SetModel> Pieces = [];
		public HashSet<(Piece, Transform)> Places = [];
	}

	readonly RageGameMount mount;
	readonly WorldStore store;
	readonly GameObject root;
	readonly List<Piece> pieces = [];
	readonly Dictionary<(string Name, int Most), Piece> known = [];
	readonly Dictionary<int, Part> parts = [];
	/// <summary>Everything that's in the world, of which only what the part that's on has is to be seen.</summary>
	readonly Dictionary<(Piece Piece, Transform Place), GameObject> standing = [];
	readonly Queue<(Piece Piece, Transform Place)> toPlace = new();
	readonly Queue<GameObject> toClear = new();
	readonly List<Piece> asked = [];
	readonly ConcurrentQueue<WorldModel> finished = new();
	readonly ConcurrentQueue<Piece> failed = new();
	IEnumerator<long> steps;
	Piece building;
	int added, shown;
	volatile bool closed;
	int reading;

	/// <summary>How many models have been read, and how many of those were there already.</summary>
	public int Fresh { get; private set; }
	public int Kept { get; private set; }

	public SceneSet( RageGameMount mount, GameObject parent, Vector3 origin )
	{
		(this.mount, store) = (mount, new( mount ));
		root = new GameObject( parent, true, "Set" ) { WorldPosition = origin };
	}

	/// <summary>Bytes all of it may take up on the graphics card.</summary>
	static long Room => Gameplay.Room.IsSmall ? 420L << 20 : 1100L << 20;
	long Used => store.TextureBytes + store.ModelBytes;

	/// <summary>How large its textures should be, going by how large it looks. That's as if one covered it from end to end, while most go over it many times.</summary>
	static int MostFor( float size ) => Gameplay.Room.IsSmall ? size > 0.35f ? 1024 : size > 0.1f ? 512 : 256 : size > 0.12f ? 1024 : 512;

	/// <summary>Says what the next part of the scene has around it, and has all of that read. Gives a number to call it by.</summary>
	public int Add( List<SetModel> set )
	{
		var part = new Part();
		var number = ++added;
		foreach ( var one in set )
		{
			var most = MostFor( one.Size );
			// One that's a little less sharp will do, and one that's sharper even more so
			Piece piece = null;
			foreach ( var other in new[] { 1024, 512, 256 } ) if ( piece is null && other * 2 >= most && known.TryGetValue( (one.Name, other), out var there ) ) piece = there;
			if ( piece is null )
			{
				piece = new() { From = one, Most = most, Number = pieces.Count };
				pieces.Add( piece );
				known[(one.Name, most)] = piece;
			}
			if ( piece.Built ) Kept++;
			(piece.Size, piece.Last) = (one.Size, number);
			part.Pieces[piece] = one;
			foreach ( var place in one.Places ) if ( part.Places.Add( (piece, place) ) && piece.Built && !standing.ContainsKey( (piece, place) ) ) toPlace.Enqueue( (piece, place) );
			if ( !piece.Asked && !piece.IsDone ) Ask( piece );
		}
		parts[number] = part;
		lock ( asked ) asked.Sort( ( a, b ) => a.Size.CompareTo( b.Size ) );
		while ( reading < Readers ) { reading++; _ = GameTask.RunInThreadAsync( Read ); }
		return number;
	}

	void Ask( Piece piece ) { piece.Asked = true; lock ( asked ) asked.Add( piece ); }

	/// <summary>Whether everything that looks at least so large in a part of the scene is there.</summary>
	public bool IsReady( int number, float least )
	{
		if ( !parts.TryGetValue( number, out var part ) ) return true;
		foreach ( var (piece, one) in part.Pieces ) if ( one.Size >= least && !piece.IsDone ) return false;
		foreach ( var (piece, place) in toPlace ) if ( piece.Size >= least && part.Places.Contains( (piece, place) ) ) return false;
		return true;
	}

	public (int Done, int All) Progress( int number ) => parts.TryGetValue( number, out var part ) ? (part.Pieces.Keys.Count( x => x.IsDone ), part.Pieces.Count) : (0, 0);

	/// <summary>The scene has got to a part, so what's there is what that has.</summary>
	public void Show( int number )
	{
		shown = number;
		foreach ( var old in parts.Keys.Where( x => x < number ).ToArray() ) parts.Remove( old );
		foreach ( var (what, made) in standing.ToArray() )
		{
			var seen = IsSeen( what );
			if ( made.Enabled != seen ) made.Enabled = seen;
			if ( seen || parts.Values.Any( x => x.Places.Contains( what ) ) ) continue;
			standing.Remove( what );
			toClear.Enqueue( made );
		}
		lock ( asked ) asked.RemoveAll( x => { if ( x.Last >= number ) return false; x.Asked = false; return true; } );
	}

	bool IsSeen( (Piece, Transform) what ) => parts.TryGetValue( shown, out var part ) && part.Places.Contains( what );

	// ---- On other threads

	async Task Read()
	{
		while ( !closed )
		{
			List<Piece> batch = null;
			if ( finished.Count < MostWaiting )
				lock ( asked )
					if ( asked.Count > 0 )
					{
						// The largest first, and with it any others not much smaller that have the same textures
						var first = asked[^1];
						batch = [first];
						asked.RemoveAt( asked.Count - 1 );
						for ( var i = asked.Count - 1; i >= Math.Max( 0, asked.Count - 60 ) && batch.Count < Together; i-- )
							if ( asked[i].From.File.Source == first.From.File.Source || asked[i].Most == first.Most && asked[i].From.Textures.FirstOrDefault()?.Source is { } same && same == first.From.Textures.FirstOrDefault()?.Source )
							{
								batch.Add( asked[i] );
								asked.RemoveAt( i );
							}
					}
			if ( batch is null ) { await GameTask.Delay( 8 ); continue; }
			foreach ( var group in batch.GroupBy( x => (x.From.File.Source, x.Most) ) ) ReadSome( [.. group] );
		}
	}

	void ReadSome( Piece[] some )
	{
		var left = some.ToDictionary( x => x.Number );
		using ( new RageTexture.Limit( some[0].Most ) )
			mount.Try( some[0].From.Name, () =>
			{
				// Without simpler versions for further away, as it's only ever seen from here
				store.Read( some[0].From.File, [.. some.Select( x => new WorldOrder( x.Number, x.From.Name, new( x.From.File, x.From.Hash, x.From.Textures ) { Tint = x.From.Tint }, 0.001f, false ) )], model =>
				{
					left.Remove( model.Order.Number );
					if ( closed ) store.Abandon( model ); else finished.Enqueue( model );
				} );
				return true;
			} );
		foreach ( var piece in left.Values ) failed.Enqueue( piece );
	}

	// ---- Once a frame

	/// <summary>Puts what's been read into the world, for as long as there's time.</summary>
	/// <param name="time">Milliseconds.</param>
	public void Tick( double time )
	{
		if ( closed ) return;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		while ( failed.TryDequeue( out var piece ) ) (piece.Hopeless, piece.Asked) = (true, false);
		for ( var i = 0; i < 12 && toClear.TryDequeue( out var old ); i++ ) old.Destroy();
		while ( timer.Elapsed.TotalMilliseconds < time )
		{
			if ( toPlace.TryDequeue( out var next ) ) { Place( next.Piece, next.Place ); continue; }
			if ( steps is null )
			{
				if ( !finished.TryDequeue( out var model ) ) break;
				building = pieces[model.Order.Number];
				building.Model = model;
				steps = store.Build( model, _ => 0 ).GetEnumerator();
			}
			if ( Step() ) continue;
			(building.Built, building.Asked) = (building.Model is { Solid: not null } or { Clear: not null }, false);
			building.Hopeless = !building.Built;
			Fresh++;
			foreach ( var part in parts.Values )
				if ( part.Pieces.TryGetValue( building, out var one ) ) foreach ( var place in one.Places ) toPlace.Enqueue( (building, place) );
			(steps, building) = (null, null);
		}
		Tidy();
		store.Clean();
	}

	bool Step()
	{
		try { return steps.MoveNext(); }
		catch ( Exception e )
		{
			// It's better missing than holding up everything behind it
			if ( RageGameMount.IsShortage( e ) ) mount.RanShort( building.From.Name ); else mount.Warn( $"'{building.From.Name}' couldn't be built: {e.Message}" );
			store.Release( building.Model );
			return false;
		}
	}

	void Place( Piece piece, Transform place )
	{
		if ( !piece.Built || standing.ContainsKey( (piece, place) ) || !parts.Values.Any( x => x.Places.Contains( (piece, place) ) ) ) return;
		var made = new GameObject( root, false, "Set" ) { LocalTransform = place };
		foreach ( var model in new[] { piece.Model.Solid, piece.Model.Clear } )
			if ( model is not null ) made.AddComponent<ModelRenderer>().Model = model;
		standing[(piece, place)] = made;
		if ( IsSeen( (piece, place) ) ) made.Enabled = true;
	}

	/// <summary>Lets go of what was needed the longest ago while there's too much of it.</summary>
	void Tidy()
	{
		if ( mount.LowMemory ) { mount.LowMemory = false; strained = RealTime.Now + 20; }
		var most = RealTime.Now < strained ? Room / 2 : Room;
		if ( Used < most ) return;
		var oldest = parts.Count > 0 ? parts.Keys.Min() : added;
		Piece worst = null;
		foreach ( var piece in pieces ) if ( piece.Built && piece.Last < oldest && (worst is null || piece.Last < worst.Last) ) worst = piece;
		if ( worst is null ) return;
		store.Release( worst.Model );
		(worst.Model, worst.Built, worst.Asked) = (null, false, false);
	}
	float strained;

	public void Dispose()
	{
		if ( closed ) return;
		closed = true;
		lock ( asked ) asked.Clear();
		root?.Destroy();
		if ( building?.Model is { } half ) store.Release( half );
		foreach ( var piece in pieces ) if ( piece.Built ) store.Release( piece.Model );
		while ( finished.TryDequeue( out var model ) ) store.Abandon( model );
		store.Clean( now: true );
		store.Forget();
	}
}
