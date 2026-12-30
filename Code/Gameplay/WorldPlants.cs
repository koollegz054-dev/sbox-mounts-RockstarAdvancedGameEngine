using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// RDR1's trees, bushes and grass around the camera, and GTA V's grass. There are millions of them, so each kind in a patch of land is one thing
/// to s&amp;box, and the graphics card draws all of them from a list of places.
/// </summary>
internal sealed class WorldPlants( RageWorld world )
{
	/// <summary>Metres from which grass is seen, and how much of that some of it is seen from less far, so it thins out.</summary>
	const float GrassReach = 66, Thinning = 0.55f;
	/// <summary>Metres past which a plant's shadow isn't worth drawing.</summary>
	const float ShadowReach = 110;
	/// <summary>How many times its own size away a plant is seen from, and the least and most metres that can come to.</summary>
	const float Sizes = 60, Nearest = 45, Furthest = 480;
	const float Every = 0.2f, KeepFor = 8;
	/// <summary>
	/// How many of them can be there for nothing before that's worth changing. The graphics card has already shrunk those away, and
	/// taking them out has s&amp;box go through all of the plants again.
	/// </summary>
	const float Leftover = 0.55f;
	const int MostReading = 2;

	sealed class Patch( PlantPatch source, RageAxes axes )
	{
		public PlantPatch Source => source;
		Transform[] places;
		float[] shares;
		Color[] tints;
		/// <summary>Where they are. The ones that can be seen from furthest come first.</summary>
		public ReadOnlySpan<Transform> Places( int count ) => places.AsSpan( 0, count );
		public ReadOnlySpan<Color> Tints( int count ) => tints is null ? default : tints.AsSpan( 0, count );

		/// <summary>Works out where they are. For most that's on another thread, long before they're needed.</summary>
		public Patch Grow()
		{
			if ( places is not null ) return this;
			var plants = source.Later?.Invoke() ?? source.Places;
			var order = new int[plants.Count];
			shares = new float[plants.Count];
			var all = new Transform[plants.Count];
			for ( var i = 0; i < all.Length; i++ )
			{
				all[i] = ModelFactory.ToTransform( axes, plants[i].Position, plants[i].Rotation ).WithScale( plants[i].Scale );
				(order[i], shares[i]) = (i, Share( all[i].Position ));
			}
			Array.Sort( shares, order );
			places = new Transform[all.Length];
			var coloured = source.Later is not null;
			tints = coloured ? new Color[all.Length] : null;
			for ( var i = 0; i < all.Length; i++ )
			{
				places[i] = all[order[i]];
				if ( coloured && plants[order[i]].Tint is var tint ) tints[i] = new Color( (tint >> 16 & 255) / 255f, (tint >> 8 & 255) / 255f, (tint & 255) / 255f );
			}
			return this;
		}

		/// <summary>Lets go of that again, if it doesn't take long to have back.</summary>
		public void Shed() { if ( source.Later is not null ) (places, shares, tints) = (null, null, null); }
		public bool Shadows, WantsShadows;

		/// <summary>How many of them can be seen from some part of the way to where they're all gone. Only every eighth of them counts, as changing it isn't free.</summary>
		public int CountAt( float part )
		{
			var all = source.Count;
			if ( !source.Grass || part < 1 - Thinning || all < 8 ) return all;
			var most = (1 - part) / Thinning + 0.04f;
			// They're spread evenly, so it's close to that many until they're there to be counted
			if ( shares is null ) return Math.Clamp( (int)(most * 8 + 0.99f) * all / 8 + 1, 1, all );
			int low = 0, high = shares.Length;
			while ( low < high ) if ( shares[(low + high) / 2] <= most ) low = (low + high) / 2 + 1; else high = (low + high) / 2;
			return Math.Min( all, (low * 8 + all - 1) / all * all / 8 + 1 );
		}
		public int Number = -1;
		public SceneModelInstances Made;
		public int Count;
	}

	sealed class Field( RdrField source )
	{
		public RdrField Source => source;
		public List<Patch> Patches;
		public bool Reading;
		public float LastNear;
	}

	readonly Field[] fields = [.. world.Host.Fields.Select( x => new Field( x ) )];
	readonly List<Field> near = [];
	readonly Queue<(Field Field, Patch Patch, int Count)> changes = new();
	float next;
	int reading;
	bool closed;

	public int Count { get; private set; }
	public bool IsSettled => reading == 0 && changes.Count == 0;

	/// <param name="eyes">Where they're seen from.</param>
	/// <param name="turn">Whether this is a frame to change anything in. See <see cref="RageWorld.Turn"/>.</param>
	/// <param name="time">Milliseconds that may take then.</param>
	/// <param name="pace">Metres a second they go, as what's needed before the next time has to be there now.</param>
	public void Advance( RVec3[] eyes, float detail, float sight, bool turn, double time, float pace )
	{
		if ( fields.Length == 0 ) return;
		if ( changes.Count == 0 && (turn || RealTime.Now > next) ) { next = RealTime.Now + Every; Look( eyes, detail, sight, Math.Min( 24, pace * 0.8f ) ); }
		if ( changes.Count == 0 || !turn ) return;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		while ( changes.TryDequeue( out var change ) )
		{
			Change( change.Patch, change.Count );
			if ( timer.Elapsed.TotalMilliseconds > time ) return;
		}
	}

	/// <summary>A number for where something stands that rage.shader comes to as well. Those with a low one are seen from further.</summary>
	static float Share( Vector3 at )
	{
		static float Part( float x ) => x - MathF.Floor( x );
		return Part( 52.9829189f * Part( MathF.Floor( at.x * 0.25f ) * 0.06711056f + MathF.Floor( at.y * 0.25f ) * 0.00583715f ) );
	}

	float Away( RdrField field, RVec3 eye )
	{
		var (a, b) = world.Map.Flat( eye );
		var x = Math.Max( 0, Math.Max( field.X - a, a - field.X - field.Size ) );
		var z = Math.Max( 0, Math.Max( field.Z - b, b - field.Z - (field.Deep > 0 ? field.Deep : field.Size) ) );
		return MathF.Sqrt( x * x + z * z );
	}

	float Away( RdrField field, RVec3[] eyes )
	{
		var least = float.MaxValue;
		foreach ( var eye in eyes ) least = Math.Min( least, Away( field, eye ) );
		return least;
	}

	static float Away( PlantPatch patch, RVec3[] eyes )
	{
		var least = float.MaxValue;
		foreach ( var eye in eyes ) least = Math.Min( least, (patch.Middle - eye).LengthSquared );
		return Math.Max( 0, MathF.Sqrt( least ) - patch.Radius );
	}

	void Look( RVec3[] eyes, float detail, float sight, float early )
	{
		var now = RealTime.Now;
		foreach ( var field in fields )
		{
			var away = Away( field.Source, eyes ) - early;
			if ( away > (field.Source.Grass ? GrassReach * detail + 20 : Math.Min( sight, Furthest * detail )) ) continue;
			field.LastNear = now;
			if ( field.Patches is null && !field.Reading && reading < MostReading ) _ = Read( field );
		}
		for ( var i = near.Count - 1; i >= 0; i-- )
		{
			var field = near[i];
			if ( now - field.LastNear > KeepFor )
			{
				// Along with everything else that changes
				foreach ( var patch in field.Patches ) if ( patch.Made is not null ) changes.Enqueue( (field, patch, 0) );
				field.Patches = null;
				near.RemoveAt( i );
				continue;
			}
			foreach ( var patch in field.Patches )
			{
				var away = Math.Max( 0, Away( patch.Source, eyes ) - early );
				var count = 0;
				var grass = patch.Source.Reach > 0 ? patch.Source.Reach : GrassReach;
				if ( away < Math.Min( sight, (patch.Source.Grass ? grass : Furthest) * detail ) )
				{
					if ( patch.Number < 0 ) patch.Number = world.PlantNumber( patch.Source.Model );
					// How big it is is only known once it's been read
					if ( patch.Number >= 0 && world.Want( patch.Number, away + 10 ) is { } model )
					{
						var reach = MathF.Round( Math.Min( sight, (patch.Source.Grass ? grass : Math.Clamp( model.Model.Radius * Sizes, Nearest, Furthest )) * detail ) );
						world.SetReach( model, reach, patch.Source.Grass ? Thinning : 0.2f );
						if ( away < reach ) count = patch.CountAt( away / reach );
						patch.WantsShadows = !patch.Source.Grass && model.Model.Radius > 0.8f && away < ShadowReach * (patch.Shadows ? 1.1f : 1);
					}
				}
				// Fewer only if it's a lot fewer
				if ( count < patch.Count && count > patch.Count * Leftover ) count = patch.Count;
				if ( count != patch.Count || patch.Made is not null && patch.WantsShadows != patch.Shadows ) changes.Enqueue( (field, patch, count) );
			}
		}
	}

	void Change( Patch patch, int count )
	{
		if ( patch.Made is { } made && count > 0 && patch.WantsShadows != patch.Shadows ) made.Flags.CastShadows = patch.Shadows = patch.WantsShadows;
		if ( count == patch.Count ) return;
		var model = patch.Number >= 0 ? world.Want( patch.Number, 10 ) : null;
		if ( count > 0 && patch.Made is null )
		{
			if ( model?.Model.Solid is not { } plant ) return;
			patch.Made = new SceneModelInstances( world.Scene.SceneWorld, plant );
			patch.Made.Flags.IsStatic = true;
			patch.Made.Flags.CastShadows = patch.Shadows = patch.WantsShadows;
			model.Users++;
			Count++;
		}
		if ( count > 0 )
		{
			patch.Grow();
			patch.Made.SetInstances( patch.Places( count ), patch.Tints( count ) );
		}
		else if ( patch.Made is not null )
		{
			patch.Made.Delete();
			patch.Made = null;
			patch.Shed();
			if ( model is not null ) model.Users--;
			Count--;
		}
		patch.Count = count;
	}

	/// <summary>Has all that's made of a model made of another one that's just like it.</summary>
	public void Renew( int number, Model model )
	{
		foreach ( var patch in near.SelectMany( x => x.Patches ).Concat( changes.Select( x => x.Patch ) ).Where( x => x.Number == number && x.Made is not null ).Distinct().ToList() )
		{
			var made = new SceneModelInstances( world.Scene.SceneWorld, model );
			made.Flags.IsStatic = true;
			made.Flags.CastShadows = patch.Shadows;
			patch.Grow();
			made.SetInstances( patch.Places( patch.Count ), patch.Tints( patch.Count ) );
			patch.Made.Delete();
			patch.Made = made;
		}
	}

	async Task Read( Field field )
	{
		reading++;
		field.Reading = true;
		var host = world.Host;
		var patches = await GameTask.RunInThreadAsync( () => host.ReadField( field.Source ).Select( x =>
		{
			var made = new Patch( x, host.Axes );
			return x.Later is null ? made.Grow() : made;
		} ).ToList() );
		reading--;
		field.Reading = false;
		if ( closed ) return;
		field.Patches = patches;
		near.Add( field );
	}

	public void Close()
	{
		closed = true;
		foreach ( var field in near ) foreach ( var patch in field.Patches ) patch.Made?.Delete();
		foreach ( var (_, patch, _) in changes ) patch.Made?.Delete();
		near.Clear();
		changes.Clear();
	}
}
