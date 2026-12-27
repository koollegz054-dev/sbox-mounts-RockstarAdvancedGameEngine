using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Mounting;

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal struct RageGpuVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	/// <summary>Only RDR1's ground uses these, for the rock and roads over it.</summary>
	[VertexLayout.TexCoord( 1 )] public Vector2 TexCoord2;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.BlendIndices] public Color32 BlendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights;
}

/// <summary>What a model is like to bump into: nothing, one lump, or the body of a vehicle without its wheels.</summary>
internal enum Outline { None, Whole, Vehicle }

/// <summary>Turns neutral RAGE models into s&amp;box models.</summary>
internal static class ModelFactory
{
	static readonly Dictionary<(bool Alpha, bool Blend, bool Ground, bool TwoSided), Material> Templates = [];
	static readonly object TemplateLock = new();

	/// <summary>
	/// Each model's materials, for as long as the model is around. s&amp;box only holds on to materials made in code for a few
	/// seconds. A model first drawn after that gets red checks instead, which also ignore its bones, so people stand in the
	/// pose they were modelled in.
	/// </summary>
	static readonly ConditionalWeakTable<Model, Material[]> Held = new();
	public static void Hold( Model model, Material[] materials ) { if ( model is not null ) Held.AddOrUpdate( model, materials ); }

	public static Vector3 ToVector( RVec3 v ) => new( v.X, v.Y, v.Z );
	public static Rotation ToRotation( RQuat q ) => new( q.X, q.Y, q.Z, q.W );
	public static Transform ToTransform( RageAxes axes, RVec3 position, RQuat rotation ) => new( ToVector( axes.Position( position ) ), ToRotation( axes.Rotation( rotation ) ) );

	/// <summary>Bind pose of every bone in model space, which is what runtime meshes are skinned against.</summary>
	public static Transform[] BindPose( RageAxes axes, RageSkeleton skeleton ) => [.. skeleton.BindPose().Select( x => ToTransform( axes, x.Position, x.Rotation ) )];

	/// <summary>Bone names have to be unique, a few vehicles repeat them.</summary>
	public static string[] BoneNames( RageSkeleton skeleton )
	{
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		return [.. skeleton.Bones.Select( ( x, i ) => used.Add( x.Name ) ? x.Name.ToLowerInvariant() : $"{x.Name.ToLowerInvariant()}_{i}" )];
	}

	/// <summary>
	/// Everything about a model that doesn't need the engine: geometry, skeleton and decoded textures. Safe on any
	/// thread. <see cref="PreparedModel.Build"/> does the rest. Null if there's nothing to draw.
	/// </summary>
	/// <param name="dictionaries">Where to look for textures the parts don't have themselves, in order.</param>
	/// <param name="collision">Whether to work out its outline, for things that are thrown about or driven.</param>
	/// <param name="forScene">Only looked at, and up close: leaves out collision and the simpler versions for a distance.</param>
	/// <param name="colours">For a car, the combinations of colours it comes in.</param>
	/// <param name="find">Finds a texture by name, if that isn't to be left to the mount.</param>
	/// <param name="take">Gets each mesh as it is in the game, with the number of its material and its level of detail, if the result shouldn't have them.</param>
	public static PreparedModel Prepare( RageGameMount mount, string path, IReadOnlyList<RageModel> parts, RageSkeleton skeleton, IReadOnlyList<RageFile> dictionaries, Outline collision, bool forScene = false, IReadOnlyList<int[]> colours = null, Func<string, RageModel, RVec3?, PreparedTexture> find = null, Action<RageMesh, RageMaterial, int, int, PreparedModel> take = null )
	{
		find ??= ( name, part, mask ) => mount.FindTexture( name, part, dictionaries, mask );
		var axes = mount.Axes;
		var result = new PreparedModel( mount, path )
		{
			Skeleton = skeleton,
			Bind = skeleton is null ? null : BindPose( axes, skeleton ),
			Names = skeleton is null ? null : BoneNames( skeleton ),
			Colours = colours ?? []
		};
		foreach ( var part in parts )
		{
			var first = result.Materials.Count;
			// Hair is drawn again for its soft edges, over what's left of it once it's cut out
			var soft = new Dictionary<int, PreparedMaterial>();
			foreach ( var x in part.Materials )
			{
				var color = find( x.Diffuse, part, x.Mask );
				// Straps are cut out of their texture, and would be boards without it
				if ( color is null && x.AlphaTest && part.Tack is not null ) x.Unseen = true;
				// Glowing text and signs, like the cards in GTA IV's opening, are see-through without their shader saying so
				var seeThrough = x.Transparent || (x.Glows && !x.AlphaTest && color is not null && color.Source.MostlyClear());
				result.Materials.Add( new( x.AlphaTest, seeThrough, x.Glows, color,
					// The others are for all of what a cropped one was cut from
					x.Mask is null && x.Crop is null ? find( x.Normal, part, null ) : null, x.Mask is null && x.Crop is null ? find( x.Specular, part, null ) : null )
				{
					Water = x.Water,
					Leather = color is null && part.Tack is not null,
					Paint = x.Paint,
					TwoSided = x.TwoSided,
					CutAt = x.CutAt,
					Ground = x.Ground is not { } ground ? null : new( ground, [.. ground.Layers.Select( name => find( name, part, null ) )], [.. ground.Masks.Select( name => find( name, part, null ) )] )
				} );
				if ( x.Soft > 0 && color is not null ) soft[result.Materials.Count - 1] = result.Materials[^1] with { AlphaTest = false, Transparent = true, Solid = x.Soft };
			}
			foreach ( var material in soft.Values ) result.Materials.Add( material );
			var edges = soft.Keys.ToArray();

			for ( var lod = 0; lod < (forScene ? Math.Min( 1, part.Lods.Count ) : part.Lods.Count); lod++ )
				foreach ( var mesh in part.Lods[lod] )
				{
					if ( mesh.Material < part.Materials.Length && part.Materials[mesh.Material].Unseen ) continue;
					if ( take is not null )
					{
						take( mesh, mesh.Material < part.Materials.Length ? part.Materials[mesh.Material] : null, mesh.Material < part.Materials.Length ? first + mesh.Material : -1, lod, result );
						if ( Array.IndexOf( edges, first + mesh.Material ) is var again and >= 0 ) take( mesh, part.Materials[mesh.Material], first + part.Materials.Length + again, lod, result );
						continue;
					}
					var gpu = Convert( axes, mesh, mesh.Material < part.Materials.Length ? part.Materials[mesh.Material] : null, result.Bind, out var bounds );
					result.Meshes.Add( new( gpu, [.. mesh.Indices], bounds, mesh.Material < part.Materials.Length ? first + mesh.Material : -1, lod ) );
					if ( result.Meshes[^1] is var solid && Array.IndexOf( edges, solid.Material ) is var edge and >= 0 ) result.Meshes.Add( solid with { Material = first + part.Materials.Length + edge } );
					if ( lod != 0 || forScene || collision != Outline.Whole ) continue;
					var start = result.TraceVertices.Count;
					result.TraceVertices.AddRange( gpu.Select( x => x.Position ) );
					result.TraceIndices.AddRange( mesh.Indices.Select( x => x + start ) );
				}
		}
		if ( take is not null ) return result;
		if ( result.Meshes.Count == 0 ) return null;

		result.IsVehicle = collision == Outline.Vehicle;
		if ( collision == Outline.Whole && result.TraceVertices.Count >= 4 ) result.Hulls.Add( Outermost( result.TraceVertices ) );
		else if ( collision == Outline.Vehicle ) result.Hulls.AddRange( VehicleOutline( result ) );
		return result;
	}

	/// <summary>
	/// A vehicle's body in two pieces, one on top of the other, so it's shaped something like a car. The wheels aren't
	/// part of it, as they go up and down by themselves, and neither is anything that hangs lower than they'd let it.
	/// </summary>
	static IEnumerable<List<Vector3>> VehicleOutline( PreparedModel model )
	{
		var names = model.Names ?? [];
		bool Part( int bone, params string[] words ) => bone < names.Length && words.Any( names[bone].Contains );
		var wheels = Enumerable.Range( 0, names.Length ).Where( x => names[x].StartsWith( "wheel_" ) ).ToHashSet();
		var body = model.Meshes.Where( x => x.Lod == 0 ).SelectMany( x => x.Vertices ).Where( x => !Part( x.BlendIndices.r, "wheel", "hub", "axle", "yoke", "hitch", "shock", "suspension" ) ).Select( x => x.Position ).ToList();
		if ( body.Count < 8 ) return [];
		var wheel = model.Meshes.Where( x => x.Lod == 0 ).SelectMany( x => x.Vertices ).Where( x => wheels.Contains( x.BlendIndices.r ) ).Select( x => x.Position.z ).ToList();
		// Clear of the ground by about a third of a wheel
		float bottom = body.Min( x => x.z ), top = body.Max( x => x.z );
		if ( wheel.Count > 0 ) bottom = Math.Max( bottom, wheel.Min() + (wheel.Max() - wheel.Min()) * 0.32f );
		if ( top - bottom < 4 ) return [Outermost( body )];
		var waist = bottom + (top - bottom) * 0.55f;
		var lower = body.Where( x => x.z <= waist ).Select( x => x.WithZ( Math.Max( x.z, bottom ) ) ).ToList();
		var upper = body.Where( x => x.z >= waist - 2 ).ToList();
		return new[] { lower, upper }.Where( x => x.Count >= 8 ).Select( Outermost );
	}

	/// <summary>The points furthest out in every direction, which is all a hull needs.</summary>
	static List<Vector3> Outermost( List<Vector3> points )
	{
		const int around = 12, rings = 5;
		var result = new HashSet<int>();
		for ( var ring = 0; ring < rings; ring++ )
			for ( var i = 0; i < around; i++ )
			{
				var (sin, cos) = MathF.SinCos( (i + ring % 2 * 0.5f) * MathF.Tau / around );
				var (up, flat) = MathF.SinCos( (ring - (rings - 1) / 2f) * MathF.PI / rings );
				var towards = new Vector3( cos * flat, sin * flat, up );
				var (best, most) = (0, float.MinValue);
				for ( var p = 0; p < points.Count; p++ ) if ( Vector3.Dot( points[p], towards ) is var far && far > most ) (best, most) = (p, far);
				result.Add( best );
			}
		return [.. result.Select( x => points[x] )];
	}

	/// <summary>
	/// When s&amp;box goes over to each simpler version, which it works out from the size of an inch on a screen 1920 across. The
	/// second is from 40 metres, the third from 110.
	/// </summary>
	public static float LodDistance( int lod ) => lod switch { <= 0 => 0, 1 => 85, 2 => 230, _ => 230 * MathF.Pow( 2, lod - 2 ) };

	static List<RageGpuVertex> Convert( RageAxes axes, RageMesh mesh, RageMaterial material, Transform[] bind, out BBox bounds )
	{
		var result = new List<RageGpuVertex>( mesh.Vertices.Length );
		var reader = new CornerReader( axes, mesh, material, bind );
		for ( var i = 0; i < mesh.Vertices.Length; i++ )
		{
			var made = reader.Read( i );
			ref readonly var v = ref mesh.Vertices[i];
			made.BlendIndices = mesh.Skinned ? new Color32( v.Bone0, v.Bone1, v.Bone2, v.Bone3 ) : new Color32( (byte)Math.Min( mesh.Bone, 255 ), 0, 0, 0 );
			made.BlendWeights = mesh.Skinned ? new Color32( v.Weight0, v.Weight1, v.Weight2, v.Weight3 ) : new Color32( 255, 0, 0, 0 );
			result.Add( made );
		}
		bounds = reader.Bounds;
		return result;
	}

	internal static Material Template( bool alpha, bool blend, bool ground = false, bool twoSided = false )
	{
		lock ( TemplateLock )
		{
			if ( Templates.TryGetValue( (alpha, blend, ground, twoSided), out var known ) && known.IsValid() ) return known;
			var material = Sandbox.Material.Create( $"rage_{(ground ? "ground_" : "")}{(alpha ? "cutout" : blend ? "blend" : "opaque")}{(twoSided ? "_twosided" : "")}", ground ? "shaders/rage_ground.shader" : "shaders/rage.shader" );
			material.Set( "g_tColor", Texture.White );
			material.Set( "g_tNormal", FlatNormal );
			if ( !ground )
			{
				material.Set( "g_tSpecular", Texture.Black );
				material.Set( "g_flGlow", 0f );
				material.Set( "g_flSolid", 1f );
				material.Set( "g_flWater", 0f );
				material.Set( "g_vPaint", new Vector4( 1, 1, 1, 0 ) );
			}
			for ( var i = 1; ground && i <= 6; i++ ) material.Set( $"g_tLayer{i}", Texture.White );
			for ( var i = 1; ground && i <= 2; i++ ) material.Set( $"g_tMask{i}", Texture.Black );
			if ( alpha ) material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( blend ) material.SetFeature( "F_TRANSLUCENT", 1 );
			if ( twoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
			return Templates[(alpha, blend, ground, twoSided)] = material;
		}
	}

	// Made on first use rather than with the class, which may first be touched by a thread that's only reading
	static Texture flatNormal, plain, deep, leather;
	/// <summary>For water the game gives no colour of its own, which is most of it in the distance.</summary>
	public static Texture Deep => deep ??= Texture.Create( 1, 1 ).WithStaticUsage().WithData( new byte[] { 52, 62, 60, 255 } ).Finish();
	/// <summary>For saddles and harness whose own texture is missing.</summary>
	public static Texture Leather => leather ??= Texture.Create( 1, 1 ).WithStaticUsage().WithData( new byte[] { 74, 47, 30, 255 } ).Finish();
	/// <summary>For the few surfaces the games name no texture for. White would stand out.</summary>
	public static Texture Plain => plain ??= Texture.Create( 1, 1 ).WithStaticUsage().WithData( new byte[] { 112, 110, 106, 255 } ).Finish();
	static Texture FlatNormal => flatNormal ??= Texture.Create( 1, 1 ).WithStaticUsage().WithData( new byte[] { 128, 128, 255, 255 } ).Finish();
}

/// <summary>Turns the corners of a game's mesh into s&amp;box's, one at a time.</summary>
internal struct CornerReader
{
	readonly RageAxes axes;
	readonly RageMesh mesh;
	readonly RageGround ground;
	readonly bool coloured, fades;
	readonly byte? over;
	readonly Transform place;
	Vector3 min, max;
	bool any;

	public CornerReader( RageAxes axes, RageMesh mesh, RageMaterial material, Transform[] bind )
	{
		(this.axes, this.mesh) = (axes, mesh);
		// Overlays are coloured by their vertices, and anything see-through can fade out with them. On other models these
		// hold lighting for the game's own renderer.
		coloured = material?.Mask is not null;
		fades = material is { Transparent: true, CornersFade: true };
		ground = material?.Ground;
		// Plain ground has nothing over it, a cliff is nothing but, and the rest say how much at each corner
		over = ground is null ? null : material.Diffuse is null ? (byte)0 : !fades && ground.Layers.All( x => x is null ) ? (byte)255 : null;
		// Rigid meshes are authored around their bone, skinned ones in model space
		place = !mesh.Skinned && bind is not null && mesh.Bone < bind.Length ? bind[mesh.Bone] : Transform.Zero;
	}

	/// <summary>A box around all that have been read.</summary>
	public readonly BBox Bounds => any ? new BBox( min, max ) : default;

	/// <summary>Everything but which bones it follows.</summary>
	public RageGpuVertex Read( int i )
	{
		ref readonly var v = ref mesh.Vertices[i];
		var tangent = place.Rotation * ModelFactory.ToVector( axes.Direction( v.Tangent.Xyz ) );
		var normal = place.Rotation * ModelFactory.ToVector( axes.Direction( v.Normal ) );
		// Lighting comes out as nothing at all without one
		if ( tangent.LengthSquared < 0.0001f ) tangent = MathF.Abs( normal.z ) < 0.9f ? new Vector3( -normal.y, normal.x, 0 ) : new Vector3( normal.z, 0, -normal.x );
		var position = place.PointToWorld( ModelFactory.ToVector( axes.Position( v.Position ) ) );
		if ( !any ) (min, max, any) = (position, position, true);
		else
		{
			min = new Vector3( Math.Min( min.x, position.x ), Math.Min( min.y, position.y ), Math.Min( min.z, position.z ) );
			max = new Vector3( Math.Max( max.x, position.x ), Math.Max( max.y, position.y ), Math.Max( max.z, position.z ) );
		}
		return new RageGpuVertex
		{
			Position = position,
			Normal = normal,
			Tangent = new Vector4( tangent.x, tangent.y, tangent.z, v.Tangent.W < 0 ? -1 : 1 ),
			TexCoord = new Vector2( v.U, v.V ),
			TexCoord2 = new Vector2( v.U2, v.V2 ),
			Color = ground is not null ? new Color32( v.R, v.G, v.B, over ?? v.Over ) : coloured ? new Color32( v.R, v.G, v.B, v.A ) : new Color32( 255, 255, 255, fades ? v.A : (byte)255 )
		};
	}
}

/// <summary>A texture that's been found and decoded, on its way to the graphics card.</summary>
internal sealed record PreparedTexture( RageTexture Source );

internal sealed record PreparedMaterial( bool AlphaTest, bool Transparent, bool Glows, PreparedTexture Color, PreparedTexture Normal, PreparedTexture Specular )
{
	public bool Water { get; init; }
	/// <summary>A horse's saddle or harness that has lost its texture.</summary>
	public bool Leather { get; init; }
	public bool TwoSided { get; init; }
	/// <summary>How solid its texture has to be somewhere for it not to be a hole, if it has holes.</summary>
	public float CutAt { get; init; } = 0.5f;
	/// <summary>How many times more solid it is than its texture says, if it's see-through.</summary>
	public float Solid { get; init; } = 1;
	/// <summary>Which of a car's colours it's painted, from 1, or zero.</summary>
	public int Paint { get; init; }
	/// <summary>RDR1's ground, or null.</summary>
	public PreparedGround Ground { get; init; }
}

internal sealed record PreparedGround( RageGround Source, PreparedTexture[] Layers, PreparedTexture[] Masks );

internal sealed record PreparedMesh( List<RageGpuVertex> Vertices, List<int> Indices, BBox Bounds, int Material, int Lod );

/// <summary>A model read and converted, waiting for the main thread to hand it to the engine.</summary>
internal sealed class PreparedModel( RageGameMount mount, string path )
{
	public string Path => path;
	public RageSkeleton Skeleton { get; init; }
	public Transform[] Bind { get; init; }
	public string[] Names { get; init; }
	public List<PreparedMaterial> Materials { get; } = [];
	public List<PreparedMesh> Meshes { get; } = [];
	public List<Vector3> TraceVertices { get; } = [];
	public List<int> TraceIndices { get; } = [];
	public List<List<Vector3>> Hulls { get; } = [];
	/// <summary>What moves their face, for the characters of RDR1's cutscenes.</summary>
	public FaceControls Face { get; set; }
	public bool IsGun { get; set; }
	/// <summary>Places on a gun by what they're for. See <see cref="RageRig.Marks"/>.</summary>
	public Dictionary<string, Transform> Marks { get; } = [];

	/// <summary>What each game calls them, best first. GTA IV has bones for them, and RDR1 a list of its own.</summary>
	static readonly (string Mark, string[] Names)[] MarkNames =
	[
		("grip", ["gun_grip", "playergunplay_r_loc"]), ("hold", ["gun_grip2", "playergunplay_r_onfoot_aim_loc"]), ("muzzle", ["gun_muzzle", "muzzle_locator"]),
		("eject", ["gun_ejac", "gun_ejac01"]), ("holster", ["holster"])
	];

	/// <summary>Finds those on what it was made of.</summary>
	public void Mark( RageModel from )
	{
		foreach ( var (mark, names) in MarkNames )
			foreach ( var name in names )
			{
				if ( Marks.ContainsKey( mark ) ) break;
				if ( from.Marks.TryGetValue( name, out var place ) ) Marks[mark] = ModelFactory.ToTransform( mount.Axes, place.Position, place.Rotation );
				else if ( from.Skeleton?.IndexOfName( name ) is >= 0 and var bone ) Marks[mark] = ModelFactory.BindPose( mount.Axes, from.Skeleton )[bone];
			}
	}
	public bool IsVehicle { get; set; }
	/// <summary>Whether it's part of the scenery, which snow can lie on.</summary>
	public bool Settles { get; set; }
	/// <summary>The end of it that's furthest forward, which for a gun is where shots come out, and the bone that's on.</summary>
	public (Vector3 Place, int Bone) Front
	{
		get
		{
			var vertices = Meshes.Where( x => x.Lod == 0 ).SelectMany( x => x.Vertices ).ToArray();
			if ( vertices.Length == 0 ) return default;
			var furthest = vertices.Max( x => x.Position.x );
			var end = vertices.Where( x => x.Position.x > furthest - 0.4f ).ToArray();
			return (new Vector3( furthest, end.Average( x => x.Position.y ), end.Average( x => x.Position.z ) ), end[0].BlendIndices.r);
		}
	}
	/// <summary>The height of its lowest corner.</summary>
	float Sole => Meshes.Where( x => x.Lod == 0 ).SelectMany( x => x.Vertices ).Select( x => x.Position.z ).DefaultIfEmpty().Min();
	/// <summary>The combinations of colours a car comes in. It's made in the first, and each one can be painted in another.</summary>
	public IReadOnlyList<int[]> Colours { get; init; } = [];

	/// <summary>
	/// The simple version of a vehicle for a distance, without its bones, or null if it doesn't have one. It's a model of its
	/// own, so that it can stand in for the whole vehicle.
	/// </summary>
	public PreparedModel Distant()
	{
		if ( Meshes.All( x => x.Lod != 1 ) ) return null;
		var result = new PreparedModel( mount, path.Replace( ".vmdl", "_far.vmdl" ) ) { Colours = Colours };
		result.Materials.AddRange( Materials );
		foreach ( var mesh in Meshes.Where( x => x.Lod == 1 ) )
			result.Meshes.Add( mesh with { Lod = 0, Vertices = [.. mesh.Vertices.Select( x => x with { BlendIndices = default, BlendWeights = new Color32( 255, 0, 0, 0 ) } )] } );
		return result;
	}

	/// <summary>Leaves out all but its best version.</summary>
	public PreparedModel Best()
	{
		Meshes.RemoveAll( x => x.Lod != 0 );
		return this;
	}

	/// <summary>This model standing in many places, joined into one. As many as there's room for, first ones first.</summary>
	public PreparedModel Repeated( IReadOnlyList<Transform> places )
	{
		const int room = 90_000;
		var corners = Meshes.Sum( x => x.Vertices.Count );
		if ( corners == 0 ) return null;
		var count = Math.Clamp( room / corners, 1, places.Count );
		var result = new PreparedModel( mount, path );
		result.Materials.AddRange( Materials );
		foreach ( var mesh in Meshes )
		{
			var vertices = new List<RageGpuVertex>( mesh.Vertices.Count * count );
			var indices = new List<int>( mesh.Indices.Count * count );
			BBox bounds = default;
			for ( var i = 0; i < count; i++ )
			{
				var place = places[i];
				var start = vertices.Count;
				foreach ( var corner in mesh.Vertices )
				{
					var tangent = place.Rotation * new Vector3( corner.Tangent.x, corner.Tangent.y, corner.Tangent.z );
					var position = place.PointToWorld( corner.Position );
					bounds = vertices.Count == 0 ? new BBox( position, position ) : bounds.AddPoint( position );
					vertices.Add( corner with { Position = position, Normal = place.Rotation * corner.Normal, Tangent = new Vector4( tangent.x, tangent.y, tangent.z, corner.Tangent.w ) } );
				}
				foreach ( var index in mesh.Indices ) indices.Add( start + index );
			}
			result.Meshes.Add( new( vertices, indices, bounds, mesh.Material, mesh.Lod ) );
		}
		return result;
	}

	IEnumerable<PreparedTexture> Textures => Materials.SelectMany( x => new[] { x.Color, x.Normal, x.Specular } ).Where( x => x is { Source.Uploaded: null } );

	/// <summary>Sends its textures to the graphics card. On any thread but the main one nothing has to wait for them.</summary>
	public PreparedModel Send()
	{
		foreach ( var texture in Textures.ToArray() ) mount.Upload( texture );
		return this;
	}

	/// <summary>Sends what <see cref="Send"/> hasn't one at a time, then makes it. Main thread only, a step a frame if there's time.</summary>
	public IEnumerable<Model> BuildSlowly()
	{
		foreach ( var texture in Textures.ToArray() ) { mount.Upload( texture ); yield return null; }
		yield return Build();
	}

	/// <summary>Leaves out all but one level of detail and the big versions of its textures, for a picture of it.</summary>
	public PreparedModel Small()
	{
		var most = Meshes.Max( x => x.Lod );
		var keep = Math.Min( 1, most );
		Meshes.RemoveAll( x => x.Lod != keep );
		for ( var i = 0; i < Meshes.Count; i++ ) Meshes[i] = Meshes[i] with { Lod = 0 };
		static PreparedTexture Less( PreparedTexture x ) => x is null ? null : new( x.Source.Shrunk( 128 ) );
		for ( var i = 0; i < Materials.Count; i++ ) Materials[i] = Materials[i] with { Color = Less( Materials[i].Color ), Normal = null, Specular = null };
		Hulls.Clear();
		TraceIndices.Clear();
		TraceVertices.Clear();
		return this;
	}

	/// <summary>Freezes it in a pose, without its bones.</summary>
	public PreparedModel Frozen( RageRig rig, float raise )
	{
		var turned = Enumerable.Range( 0, Bind.Length ).Select( x => (Bind: Bind[x], Now: rig.Bone( x )) ).ToArray();
		var result = new PreparedModel( mount, path );
		result.Materials.AddRange( Materials );
		foreach ( var mesh in Meshes )
		{
			var vertices = new List<RageGpuVertex>( mesh.Vertices.Count );
			var bounds = default( BBox );
			foreach ( var v in mesh.Vertices )
			{
				Vector3 place = default, normal = default, tangent = default;
				void Add( byte bone, byte weight )
				{
					if ( weight == 0 || bone >= turned.Length ) return;
					var (from, to) = turned[bone];
					var share = weight / 255f;
					place += to.PointToWorld( from.PointToLocal( v.Position ) ) * share;
					var turn = to.Rotation * from.Rotation.Inverse;
					normal += turn * v.Normal * share;
					tangent += turn * new Vector3( v.Tangent.x, v.Tangent.y, v.Tangent.z ) * share;
				}
				Add( v.BlendIndices.r, v.BlendWeights.r );
				Add( v.BlendIndices.g, v.BlendWeights.g );
				Add( v.BlendIndices.b, v.BlendWeights.b );
				Add( v.BlendIndices.a, v.BlendWeights.a );
				place += Vector3.Up * raise;
				bounds = vertices.Count == 0 ? new BBox( place, place ) : bounds.AddPoint( place );
				vertices.Add( v with { Position = place, Normal = normal.Normal, Tangent = new Vector4( tangent.x, tangent.y, tangent.z, v.Tangent.w ), BlendIndices = default, BlendWeights = new Color32( 255, 0, 0, 0 ) } );
			}
			result.Meshes.Add( new( vertices, mesh.Indices, bounds, mesh.Material, mesh.Lod ) );
		}
		return result;
	}

	/// <summary>A rig for posing it, before it's been made.</summary>
	public RageRig Rig() => Skeleton is null ? null : new RageRig( mount.Axes, Skeleton, Names, Face )
	{
		Front = IsGun ? Front : default, Sole = Sole, Marks = Marks, Wheels = IsVehicle ? Wheels() : null,
		Shell = IsVehicle && Hulls.Count > 0 ? BBox.FromPoints( Hulls.SelectMany( x => x ) ) : default
	};

	Dictionary<string, (Vector3 Middle, float Radius)> Wheels()
	{
		var result = new Dictionary<string, (Vector3, float)>();
		foreach ( var bone in Meshes.Where( x => x.Lod == 0 ).SelectMany( x => x.Vertices ).Where( x => x.BlendIndices.r < Names.Length && Names[x.BlendIndices.r].StartsWith( "wheel_" ) ).GroupBy( x => x.BlendIndices.r ) )
		{
			float low = bone.Min( x => x.Position.z ), high = bone.Max( x => x.Position.z );
			if ( high - low > 6 ) result[Names[bone.Key]] = (Bind[bone.Key].Position.WithZ( (low + high) / 2 ), (high - low) / 2);
		}
		return result;
	}

	/// <summary>Main thread only, s&amp;box refuses to make materials anywhere else.</summary>
	public Model Build()
	{
		var used = Meshes.Select( x => x.Material ).ToHashSet();
		var materials = Materials.Select( ( x, i ) => used.Contains( i ) ? Create( x, Colours.FirstOrDefault() ) : null ).ToList();
		var builder = Model.Builder.WithName( path );
		foreach ( var mesh in Meshes )
		{
			var built = new Mesh( mesh.Material >= 0 ? materials[mesh.Material] : ModelFactory.Template( false, false ) ) { Bounds = mesh.Bounds };
			built.CreateVertexBuffer( mesh.Vertices.Count, mesh.Vertices );
			built.CreateIndexBuffer( mesh.Indices.Count, mesh.Indices );
			builder.AddMesh( built, mesh.Lod );
		}

		// Zero turns a level off
		var levels = Meshes.Max( x => x.Lod ) + 1;
		for ( var i = 1; i < 8; i++ ) builder.WithLodDistance( i, i < levels ? ModelFactory.LodDistance( i ) : 0 );
		for ( var i = 0; Skeleton is not null && i < Bind.Length; i++ )
			builder.AddBone( Names[i], Bind[i].Position, Bind[i].Rotation, Skeleton.Bones[i].Parent < 0 ? null : Names[Skeleton.Bones[i].Parent] );
		if ( TraceIndices.Count >= 3 ) builder.AddTraceMesh( TraceVertices, TraceIndices );
		foreach ( var hull in Hulls ) builder.AddCollisionHull( hull );
		if ( Skeleton is not null ) RageRig.Remember( path, Rig() );
		var made = builder.Create();
		ModelFactory.Hold( made, [.. materials.Where( x => x is not null )] );
		return made;
	}

	Material Create( PreparedMaterial source, int[] colours ) => Create( mount, source, colours, settles: Settles );

	/// <summary>Main thread only.</summary>
	/// <param name="settles">Whether snow stays on it, as it does on everything that never moves.</param>
	internal static Material Create( RageGameMount mount, PreparedMaterial source, int[] colours, bool settles = false )
	{
		var material = ModelFactory.Template( source.AlphaTest, source.Transparent, source.Ground is not null, source.TwoSided ).CreateCopy();
		if ( settles && !source.Water && mount.Snow is var (map, bump) && mount.Upload( map ) is { } where && mount.Upload( bump ) is { } looks )
		{
			material.Set( "g_tSnowMap", where );
			material.Set( "g_tSnowBump", looks );
			material.Set( "g_flSnow", 1f );
		}
		material.Set( "g_tColor", mount.Upload( source.Color ) ?? (source.Water ? ModelFactory.Deep : source.Leather ? ModelFactory.Leather : ModelFactory.Plain) );
		if ( mount.Upload( source.Normal ) is { } normal ) material.Set( "g_tNormal", normal );
		if ( source.Ground is { } ground )
		{
			static Vector4 Place( RVec4 v ) => new( v.X, v.Y, v.Z, v.W );
			material.Set( "g_vRepeat", Place( ground.Source.Repeat ) );
			for ( var i = 0; i < ground.Layers.Length; i++ ) if ( mount.Upload( ground.Layers[i] ) is { } layer ) material.Set( $"g_tLayer{i + 1}", layer );
			for ( var i = 0; i < ground.Masks.Length; i++ )
			{
				if ( mount.Upload( ground.Masks[i] ) is { } mask ) material.Set( $"g_tMask{i + 1}", mask );
				material.Set( $"g_vMask{i + 1}", Place( ground.Source.MaskPlaces[i] ) );
			}
			return material;
		}
		if ( mount.Upload( source.Specular ) is { } specular ) material.Set( "g_tSpecular", specular );
		if ( source.AlphaTest ) material.Set( "g_flAlphaTestReference", source.CutAt );
		if ( source.Solid != 1 ) material.Set( "g_flSolid", source.Solid );
		if ( source.Glows ) material.Set( "g_flGlow", 1.5f );
		if ( source.Water ) material.Set( "g_flWater", 1f );
		if ( source.Paint > 0 && mount.Paint.Pick( colours, source.Paint ) is var paint ) material.Set( "g_vPaint", new Vector4( paint.X, paint.Y, paint.Z, Math.Min( source.Paint, 4 ) ) );
		return material;
	}
}

/// <summary>Loads one weapon, vehicle or character model.</summary>
internal sealed class RageModelLoader( ModelAsset asset ) : ResourceLoader<RageGameMount>
{
	protected override object Load()
	{
		var made = Host.Try( asset.Name, () => Prepare( Host, asset, Path, null )?.Build() );
		// Menus draw an icon of every vehicle and character there is, which adds up if their textures are kept
		Host.Forget( asset );
		return made;
	}

	/// <summary>Reads an asset and its textures. Safe on any thread.</summary>
	/// <param name="outfit">What's worn in each ped slot, or null for the default outfit.</param>
	/// <param name="actor">For a cutscene, what else it says about how they look.</param>
	internal static PreparedModel Prepare( RageGameMount mount, ModelAsset asset, string path, IReadOnlyDictionary<int, PedPiece> outfit, CutsceneActor actor = null )
	{
		var made = Read( mount, asset, path, outfit, actor );
		if ( made is null ) return null;
		made.IsGun = GunSounds.Files( asset.Name ).Any();
		if ( made.Skeleton?.IndexOfName( "jaw_c" ) >= 0 ) made.Face = mount.ReadFace( asset, scene: outfit is not null );
		return made;
	}

	static PreparedModel Read( RageGameMount mount, ModelAsset asset, string path, IReadOnlyDictionary<int, PedPiece> outfit, CutsceneActor actor )
	{
		List<RageFile> dictionaries = [.. asset.Shared.Prepend( asset.Textures ).OfType<RageFile>()];
		// Only cutscenes say what's worn
		var forScene = outfit is not null;
		var whole = asset.Skeleton is null ? null : mount.Try( asset.Skeleton.Name, () => DrawableReader.ReadFragment( asset.Skeleton.ReadResource(), mount.Game, asset.Name ) );
		var skeleton = whole?.Skeleton;
		if ( asset.Pieces is not null ) return ModelFactory.Prepare( mount, path, Assemble( mount, asset, outfit, dictionaries ), skeleton, dictionaries, Outline.None, forScene );

		var resource = asset.File.ReadResource();
		if ( asset.File.Extension is ".wft" )
		{
			var fragment = DrawableReader.ReadFragment( resource, mount.Game, asset.Name );
			fragment.Wardrobe?.Dress( fragment, actor?.Bandana ?? false );
			fragment.Tack?.Wear( fragment, asset.Tack, asset.Name.StartsWith( "unicorn", StringComparison.OrdinalIgnoreCase ) );
			if ( asset.Kind == AssetKind.Vehicle ) Strip( fragment, mount.SpecOf( asset.Name ).Extras );
			List<int[]> colours = asset.Kind != AssetKind.Vehicle ? [] : actor?.Paint is { } paint ? [paint] : mount.Paint.Some( asset.Name, 1 );
			if ( asset.Kind == AssetKind.Weapon ) fragment.Skeleton = fragment.Skeleton?.AtOrigin();
			var made = ModelFactory.Prepare( mount, path, [fragment, .. Hats( mount, fragment, fragment.Lods.Count, dictionaries, actor )], fragment.Skeleton, dictionaries, forScene ? Outline.None : asset.Kind switch { AssetKind.Vehicle => Outline.Vehicle, AssetKind.Weapon => Outline.Whole, _ => Outline.None }, forScene, colours );
			if ( asset.Kind == AssetKind.Weapon ) made.Mark( fragment );
			return made;
		}
		if ( asset.File.Extension is ".wdr" )
		{
			var drawable = DrawableReader.ReadDrawable( resource, mount.Game, asset.Name );
			if ( asset.Kind == AssetKind.Weapon ) drawable.Skeleton = drawable.Skeleton?.AtOrigin();
			var made = ModelFactory.Prepare( mount, path, [drawable], drawable.Skeleton, dictionaries, forScene ? Outline.None : Outline.Whole, forScene );
			if ( asset.Kind == AssetKind.Weapon ) made.Mark( drawable );
			return made;
		}

		List<RageModel> parts;
		if ( asset.File.Extension is ".wfd" )
		{
			var body = DrawableReader.ReadFragmentDrawable( resource, asset.Name );
			skeleton = body.Skeleton ??= skeleton;
			parts = [body];
			// What they wear is only listed in the simpler version
			if ( whole is not null ) { body.Extras = whole.Extras; parts.AddRange( Hats( mount, body, body.Lods.Count, dictionaries, actor ) ); }
		}
		else parts = Dress( mount, asset, DrawableReader.ReadDictionary( resource, mount.Game, asset.Name, mount.Warn ), outfit );
		skeleton ??= parts.Select( x => x.Skeleton ).FirstOrDefault( x => x is not null );
		if ( asset.Props is not null && skeleton is not null )
		{
			var props = mount.Try( asset.Props.Name, () => DrawableReader.ReadDictionary( asset.Props.ReadResource(), mount.Game, asset.Props.Stem, mount.Warn ), [] ).GroupBy( x => x.Hash ).ToDictionary( x => x.Key, x => x.First().Model );
			parts.AddRange( PedParts.Props( x => props.GetValueOrDefault( RageHash.Of( x ) ), actor?.Props ?? PedParts.FirstHat, skeleton.IndexOfName( "Char_Head" ) ) );
			if ( asset.PropTextures is not null ) dictionaries.Add( asset.PropTextures );
		}
		return ModelFactory.Prepare( mount, path, parts, skeleton, dictionaries, asset.Kind != AssetKind.Character && !forScene ? Outline.Whole : Outline.None, forScene );
	}

	/// <summary>Vehicles come with every roof rack, sign and spoiler they can have, all at once. Leaves as many as one of them has.</summary>
	static void Strip( RageModel vehicle, int most )
	{
		if ( vehicle.Skeleton is null || most == int.MaxValue ) return;
		var extras = Enumerable.Range( 0, vehicle.Skeleton.Bones.Length ).Where( x => vehicle.Skeleton.Bones[x].Name.StartsWith( "extra_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => vehicle.Skeleton.Bones[x].Name, StringComparer.OrdinalIgnoreCase ).Skip( most ).ToHashSet();
		if ( extras.Count > 0 ) foreach ( var lod in vehicle.Lods ) lod.RemoveAll( x => extras.Contains( x.Skinned ? x.Vertices.Length == 0 ? -1 : x.Vertices[0].Bone0 : x.Bone ) );
	}

	/// <summary>
	/// The hats of RDR1, each a file of its own that hangs from the wearer's head. Adds the textures they need.
	/// </summary>
	/// <param name="lods">How many levels of detail the wearer has, so the hat doesn't come off in the distance.</param>
	/// <param name="actor">For a cutscene, which can have it off or lying around.</param>
	static List<RageModel> Hats( RageGameMount mount, RageModel wearer, int lods, List<RageFile> dictionaries, CutsceneActor actor )
	{
		var result = new List<RageModel>();
		if ( wearer.Skeleton is null || actor is { Bareheaded: true } ) return result;
		var head = wearer.Skeleton.IndexOfName( "head_Attachment" );
		if ( head < 0 ) head = wearer.Skeleton.IndexOfName( "head" );
		if ( head < 0 ) return result;
		foreach ( var (file, kind) in wearer.Extras )
		{
			if ( kind != "hat" || mount.FindExtra( file ) is not { } asset ) continue;
			var hat = mount.Try( file, () => asset.File.Extension == ".wfd" ? DrawableReader.ReadFragmentDrawable( asset.File.ReadResource(), file ) : DrawableReader.ReadFragment( asset.File.ReadResource(), mount.Game, file ) );
			if ( hat is null || hat.Lods.Count == 0 ) continue;
			foreach ( var mesh in hat.Lods.SelectMany( x => x ) ) (mesh.Skinned, mesh.Bone) = (false, head);
			while ( hat.Lods.Count < lods ) hat.Lods.Add( hat.Lods[^1] );
			dictionaries.AddRange( asset.Shared );
			result.Add( hat );
		}
		return result;
	}

	static List<RageModel> Dress( RageGameMount mount, ModelAsset asset, List<(uint Hash, RageModel Model)> drawables, IReadOnlyDictionary<int, PedPiece> outfit )
	{
		var byHash = drawables.GroupBy( x => x.Hash ).ToDictionary( x => x.Key, x => x.First().Model );
		var parts = PedParts.Dress( x => byHash.GetValueOrDefault( RageHash.Of( x ) ), start => mount.TextureNames( asset.Textures ).FirstOrDefault( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ), outfit );
		// Not dressed from slots: a prop, or a one-piece character
		return parts.Count > 0 ? parts : [.. drawables.Select( x => x.Model )];
	}

	/// <summary>Puts together a player whose clothes are each a file, and adds the texture file each one needs.</summary>
	static List<RageModel> Assemble( RageGameMount mount, ModelAsset asset, IReadOnlyDictionary<int, PedPiece> outfit, List<RageFile> dictionaries )
	{
		var parts = PedParts.Dress(
			x => asset.Pieces.Get( x, ".wdr" ) is { } file ? mount.Try( file.Name, () => DrawableReader.ReadDrawable( file.ReadResource(), mount.Game, x ) ) : null,
			start => asset.Pieces.All.FirstOrDefault( x => x.Extension == ".wtd" && x.Stem.StartsWith( start ) )?.Stem, outfit );
		foreach ( var name in parts.SelectMany( x => x.Materials ).Select( x => x.Diffuse ).Distinct() )
			if ( asset.Pieces.Get( name, ".wtd" ) is { } file ) dictionaries.Add( file );
		return parts;
	}
}

/// <summary>
/// A small copy of a vehicle or character for its picture in the menu and for placing it, as the menu shows hundreds. People
/// stand as they do in their game.
/// </summary>
internal sealed class RagePreviewLoader( ModelAsset asset ) : ResourceLoader<RageGameMount>
{
	protected override object Load()
	{
		var made = Host.Try( asset.Name, () => Prepare()?.Build() );
		Host.Forget( asset );
		return made;
	}

	PreparedModel Prepare()
	{
		// Red Dead's people have a simple version in a file of its own
		var simple = asset.Skeleton is not null && asset.File.Extension == ".wfd" ? asset with { File = asset.Skeleton, Skeleton = null } : asset;
		var ready = RageModelLoader.Prepare( Host, simple, Path, null )?.Small();
		if ( ready is null || asset.Kind != AssetKind.Character || ready.Rig() is not { } rig ) return ready;
		var stand = Host.StandOf( asset.Name, rig );
		if ( stand is null ) return ready;
		rig.Evaluate( [new Layer( stand, 0, 1, false, 0 )] );
		return ready.Frozen( rig, rig.Standing( stand ) );
	}
}

/// <summary>A sound bank or streamed recording. Banks resolve their other sounds by index, as "name/3.vsnd".</summary>
internal sealed class RageSoundLoader( RageFile file, int index = 0 ) : ResourceLoader<RageGameMount>
{
	protected override object Load() => Host.Try( file.Name, () => Create( Read( file, index ), Path ) );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Sound;
		return int.TryParse( System.IO.Path.GetFileNameWithoutExtension( name ), out var child ) && child >= 0 ? new RageSoundLoader( file, child ) : null;
	}

	/// <summary>Reads and decodes one sound. Safe on any thread.</summary>
	internal static RagePcm Read( RageFile file, int index )
	{
		var data = file.Read();
		if ( GtaAudio.IsStream( data ) ) return GtaAudio.ReadStream( data );
		var bank = GtaAudio.ReadBank( data );
		return index < bank.Count ? bank[index] : null;
	}

	/// <summary>Main thread only, s&amp;box refuses to make sounds anywhere else.</summary>
	internal static SoundFile Create( RagePcm pcm, string path ) =>
		pcm is null || pcm.Samples.Length == 0 ? null : SoundFile.FromPcm( path, pcm.Samples, pcm.Channels, (uint)pcm.Rate, 16, false );

	/// <summary>The sounds a gun can make when it goes off, any of which will do.</summary>
	/// <param name="model">The gun, as "revolver_cattleman01x".</param>
	internal static async Task<SoundFile[]> Shots( RageGameMount mount, string model )
	{
		const int rate = 48000, most = 80;
		// The game's own list says what each gun sounds like, unless this is one it doesn't have
		var called = model.Split( ':' )[0];
		if ( (mount.Weapons.GetValueOrDefault( called ) ?? mount.Weapons.Values.FirstOrDefault( x => called.StartsWith( x.Type, StringComparison.OrdinalIgnoreCase ) )) is { Gun: true } spec )
		{
			var shot = await GameTask.RunInThreadAsync( () => mount.Sounds.Lists is var (script, things) ? Core.Weapons.WeaponVoice.Of( spec, things, script.Has ).Shot : 0 );
			if ( shot != 0 && await mount.Sounds.Files( shot ) is { Length: > 0 } listed ) return listed;
		}
		var name = $"{mount.Ident}/guns/{model.Split( ':' )[0]}";
		var sounds = await GameTask.RunInThreadAsync( () => mount.ReadGun( model ) ) ?? [];
		var decoded = new List<(short[] Samples, int Rate, float Volume)>();
		foreach ( var sound in sounds.Take( most ) )
		{
			if ( sound.Samples is { } plain ) { decoded.Add( (plain, sound.Rate, sound.Volume) ); continue; }
			try
			{
				var part = SoundFile.FromOpusPackets( $"{name}/{sound.Id:x}", 1, [.. sound.Opus.Packets[0]], rate );
				if ( part is not null && await part.GetSamplesAsync() is { Length: > 0 } samples ) decoded.Add( (samples, rate, sound.Volume) );
			}
			catch ( Exception e ) when ( e is not TaskCanceledException ) { mount.SayOnce( $"one of the sounds of '{model}' couldn't be unpacked: {e.Message}" ); }
		}
		var found = await GameTask.RunInThreadAsync( () => GunSounds.Shots( decoded ) );
		mount.SayOnce( $"'{model}' makes {sounds.Count} sounds, and {(found.Length > 0 ? $"its shots are number {string.Join( ", ", found.Select( x => $"{x} ({decoded[x].Samples.Length / (float)decoded[x].Rate:0.0}s)" ) )}" : "none of them is a shot, so one was made")}" );
		RagePcm[] made = found.Length > 0 ? [.. found.Select( x => new RagePcm( 0, decoded[x].Rate, 1, Adpcm.ToBytes( decoded[x].Samples ) ) )]
			: [.. Enumerable.Range( 0, 3 ).Select( x => new RagePcm( 0, rate, 1, Adpcm.ToBytes( GunSounds.Made( GunSounds.IsBig( model ), rate, x ) ) ) )];
		return [.. made.Select( ( x, i ) => Create( x, $"{name}/shot_{i}.vsnd" ) ).Where( x => x is not null )];
	}

	/// <summary>
	/// Turns a cutscene's recording into a sound. RDR1's are decoded here, a channel at a time and then joined, as
	/// s&amp;box takes one Opus stream and each channel is its own.
	/// </summary>
	/// <param name="skip">Seconds to leave off the start.</param>
	/// <param name="find">Works that out from the voices and how many of them there are a second instead. On another thread.</param>
	internal static async Task<SoundFile> Create( Recording recording, string path, float skip = 0, Func<short[], int, float> find = null )
	{
		if ( recording?.Opus is not { } opus ) return Create( recording?.Pcm, path );
		// Under half of what s&box allows in one sound, and speech loses nothing at this rate
		const int rate = 24000, packetsAtOnce = 8000;
		// The decoder needs a few packets before it sounds right
		var first = find is null ? Math.Clamp( (int)(skip / RdrAudio.PacketSeconds) - 4, 0, opus.Packets.Min( x => x.Count ) - 1 ) : 0;
		var channels = new List<short[]>();
		for ( var c = 0; c < opus.Channels; c++ )
		{
			var samples = new List<short>();
			for ( var at = first; at < opus.Packets[c].Count; at += packetsAtOnce )
			{
				var part = SoundFile.FromOpusPackets( $"{path}/{c}_{at}", 1, [.. opus.Packets[c].Skip( at ).Take( packetsAtOnce )], rate );
				if ( part is null || await part.GetSamplesAsync() is not { } decoded ) return null;
				samples.AddRange( decoded );
			}
			channels.Add( [.. samples] );
		}
		return Create( await GameTask.RunInThreadAsync( () =>
		{
			// The first channel is the voices, or everything if there's only one
			if ( find is not null ) skip = find( channels[0], rate );
			return RdrAudio.Join( 0, rate, channels, opus.Volumes, (int)((skip - first * RdrAudio.PacketSeconds) * rate) );
		} ), path );
	}
}
