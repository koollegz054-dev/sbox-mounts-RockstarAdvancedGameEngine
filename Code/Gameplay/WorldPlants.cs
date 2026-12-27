using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// RDR1's trees, bushes and grass around the camera. There are millions of them, so each kind in a patch of land is one thing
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
	const int MostReading = 2;

	sealed class Patch( PlantPatch source, Transform[] places, float[] shares )
	{
		public PlantPatch Source => source;
		/// <summary>Where they are. The ones that can be seen from furthest come first.</summary>
		public Transform[] Places => places;
		public bool Shadows;

		/// <summary>How many of them can be seen from some part of the way to where they're all gone. Only every eighth of them counts, as changing it isn't free.</summary>
		public int CountAt( float part )
		{
			if ( !source.Grass || part < 1 - Thinning || places.Length < 8 ) return places.Length;
			var most = (1 - part) / Thinning + 0.04f;
			int low = 0, high = shares.Length;
			while ( low < high ) if ( shares[(low + high) / 2] <= most ) low = (low + high) / 2 + 1; else high = (low + high) / 2;
			return Math.Min( places.Length, (low * 8 + places.Length - 1) / places.Length * places.Length / 8 + 1 );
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
	public void Advance( RVec3[] eyes, float detail, float sight, double time )
	{
		if ( fields.Length == 0 ) return;
		if ( changes.Count == 0 && RealTime.Now > next ) { next = RealTime.Now + Every; Look( eyes, detail, sight ); }
		if ( changes.Count == 0 ) return;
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

	static float Away( RdrField field, RVec3 eye )
	{
		var x = Math.Max( 0, Math.Max( field.X - eye.X, eye.X - field.X - field.Size ) );
		var z = Math.Max( 0, Math.Max( field.Z - eye.Z, eye.Z - field.Z - field.Size ) );
		return MathF.Sqrt( x * x + z * z );
	}

	static float Away( RdrField field, RVec3[] eyes )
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

	void Look( RVec3[] eyes, float detail, float sight )
	{
		var now = RealTime.Now;
		foreach ( var field in fields )
		{
			var away = Away( field.Source, eyes );
			if ( away > (field.Source.Grass ? GrassReach * detail + 20 : Math.Min( sight, Furthest * detail )) ) continue;
			field.LastNear = now;
			if ( field.Patches is null && !field.Reading && reading < MostReading ) _ = Read( field );
		}
		for ( var i = near.Count - 1; i >= 0; i-- )
		{
			var field = near[i];
			if ( now - field.LastNear > KeepFor )
			{
				foreach ( var patch in field.Patches ) Change( patch, 0 );
				field.Patches = null;
				near.RemoveAt( i );
				continue;
			}
			foreach ( var patch in field.Patches )
			{
				var away = Away( patch.Source, eyes );
				var count = 0;
				if ( away < Math.Min( sight, (patch.Source.Grass ? GrassReach : Furthest) * detail ) )
				{
					if ( patch.Number < 0 ) patch.Number = world.PlantNumber( patch.Source.Model );
					// How big it is is only known once it's been read
					if ( patch.Number >= 0 && world.Want( patch.Number, away + 10 ) is { } model )
					{
						var reach = MathF.Round( Math.Min( sight, (patch.Source.Grass ? GrassReach : Math.Clamp( model.Model.Radius * Sizes, Nearest, Furthest )) * detail ) );
						world.SetReach( model, reach, patch.Source.Grass ? Thinning : 0.2f );
						if ( away < reach ) count = patch.CountAt( away / reach );
						if ( patch.Made is not null && !patch.Source.Grass && model.Model.Radius > 0.8f && away < ShadowReach * (patch.Shadows ? 1.1f : 1) is var shadows && shadows != patch.Shadows )
							patch.Made.Flags.CastShadows = patch.Shadows = shadows;
					}
				}
				if ( count != patch.Count ) changes.Enqueue( (field, patch, count) );
			}
		}
	}

	void Change( Patch patch, int count )
	{
		if ( count == patch.Count ) return;
		var model = patch.Number >= 0 ? world.Want( patch.Number, 10 ) : null;
		if ( count > 0 && patch.Made is null )
		{
			if ( model?.Model.Solid is not { } plant ) return;
			patch.Made = new SceneModelInstances( world.Scene.SceneWorld, plant );
			patch.Made.Flags.IsStatic = true;
			patch.Made.Flags.CastShadows = patch.Shadows = false;
			model.Users++;
			Count++;
		}
		if ( count > 0 ) patch.Made.SetInstances( patch.Places.AsSpan( 0, count ) );
		else if ( patch.Made is not null )
		{
			patch.Made.Delete();
			patch.Made = null;
			if ( model is not null ) model.Users--;
			Count--;
		}
		patch.Count = count;
	}

	async Task Read( Field field )
	{
		reading++;
		field.Reading = true;
		var host = world.Host;
		var patches = await GameTask.RunInThreadAsync( () => host.ReadField( field.Source ).Select( x =>
		{
			Transform[] places = [.. x.Places.Select( p => ModelFactory.ToTransform( host.Axes, p.Position, p.Rotation ).WithScale( p.Scale ) )];
			float[] shares = [.. places.Select( p => Share( p.Position ) )];
			Array.Sort( shares, places );
			return new Patch( x, places, shares );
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
		near.Clear();
		changes.Clear();
	}
}
