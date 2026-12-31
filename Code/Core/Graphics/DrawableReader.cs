using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Graphics;

/// <summary>
/// Reads drawables, drawable dictionaries and fragments. Both games share the drawable, model, geometry and skeleton
/// blocks. Vertex buffers and shaders differ, and are chosen by <see cref="RageGame"/>.
/// </summary>
internal sealed class DrawableReader
{
	const uint DiffuseHash = 0x2B5170FD, NormalHash = 0x46B7C64F, SpecularHash = 0x608799C6;
	const int MaxBones = 1024, MaxVertices = 65536, MaxIndices = 1_000_000;
	static readonly int[] ElementSizes = [2, 4, 6, 8, 4, 8, 12, 16, 4, 4, 4, 2, 4, 2, 4, 8];

	readonly RageResource r;
	readonly RageGame game;

	DrawableReader( RageResource resource, RageGame game ) { r = resource; this.game = game; }

	/// <summary>A single drawable (.wdr).</summary>
	public static RageModel ReadDrawable( RageResource resource, RageGame game, string name )
	{
		if ( game is RageGame.GtaV or RageGame.Rdr2 ) return Drawable7Reader.ReadDrawable( resource, name );
		var reader = new DrawableReader( resource, game );
		var model = reader.Drawable( resource.Root, name );
		if ( game == RageGame.GtaIv ) reader.Lights( resource.Root + 0x80, model );
		return model;
	}

	/// <summary>The lights of one of GTA IV's models. It's as good without, so whatever's wrong with them doesn't matter.</summary>
	/// <param name="list">Where it says where they are and how many.</param>
	void Lights( uint list, RageModel model )
	{
		const int most = 64;
		if ( r.Available( list ) < 8 ) return;
		var (first, count) = (r.U32( list, "lights" ), (int)r.U16( list + 4, "light count" ));
		if ( first == 0 || count is 0 or > most || !RageResource.IsPointer( first ) || r.Available( first ) < count * RageLight.Size ) return;
		(RVec3 Position, RQuat Rotation)[] pose = null;
		for ( var i = 0; i < count; i++ )
		{
			if ( RageLight.Read( r, first + (uint)(i * RageLight.Size) ) is not { } light ) continue;
			// The heads of street lamps can fall off, and take the light with them
			var bone = light.Bone == 0 || model.Skeleton is null ? -1 : Array.FindIndex( model.Skeleton.Bones, x => x.Id == light.Bone );
			if ( bone >= 0 ) { var (position, rotation) = (pose ??= model.Skeleton.BindPose())[bone]; light = light with { Position = position + rotation.Rotate( light.Position ), Direction = rotation.Rotate( light.Direction ) }; }
			model.Lights.Add( light );
		}
	}

	/// <summary>One detail level of an RDR1 character (.wfd): a drawable and the textures that go with it.</summary>
	public static RageModel ReadFragmentDrawable( RageResource resource, string name )
	{
		var drawable = resource.U32( resource.Root + 8, "character drawable" );
		if ( drawable == 0 ) throw new RageFormatException( $"{name}: character has no drawable" );
		var model = new DrawableReader( resource, RageGame.Rdr1 ).Drawable( drawable, name );
		if ( resource.U32( resource.Root + 12, "character textures" ) is var textures and not 0 )
			foreach ( var (key, texture) in TextureReader.ReadDictionary( resource, textures, RageGame.Rdr1 ) ) model.Textures.TryAdd( key, texture );
		return model;
	}

	/// <summary>
	/// A dictionary of drawables keyed by name hash (.wdd, .wvd). One bad drawable doesn't lose the rest, it's reported.
	/// </summary>
	/// <param name="only">Hashes to read, or null for all of them.</param>
	public static List<(uint Hash, RageModel Model)> ReadDictionary( RageResource resource, RageGame game, string name, Action<string> report = null, IReadOnlySet<uint> only = null, RageSkeleton external = null ) =>
		game == RageGame.GtaIv && external is not null ? [.. Each( resource, game, name, report, only, external )] : [.. ReadEach( resource, game, name, report, only )];

	/// <summary>The same, but each is only read once whoever's asking gets to it.</summary>
	public static IEnumerable<(uint Hash, RageModel Model)> ReadEach( RageResource resource, RageGame game, string name, Action<string> report = null, IReadOnlySet<uint> only = null ) =>
		game is RageGame.GtaV or RageGame.Rdr2 ? Drawable7Reader.ReadEach( resource, name, report, only ) : Each( resource, game, name, report, only );

	static IEnumerable<(uint Hash, RageModel Model)> Each( RageResource resource, RageGame game, string name, Action<string> report, IReadOnlySet<uint> only, RageSkeleton external = null )
	{
		var reader = new DrawableReader( resource, game );
		// RDR1's visual dictionary header has two more fields before the arrays
		var at = resource.Root + (game == RageGame.GtaIv ? 16u : 24u);
		var hashes = resource.Array32( at, "drawable hashes" );
		var drawables = resource.Array32( at + 8, "drawables" );
		if ( hashes.Length != drawables.Length ) throw new RageFormatException( $"{name}: {hashes.Length} names for {drawables.Length} drawables" );

		Dictionary<string, RageTexture> shared = null;
		if ( game == RageGame.Rdr1 && resource.U32( at + 16 ) is var textures and not 0 )
			shared = TextureReader.ReadDictionary( resource, textures, game );

		for ( var i = 0; i < drawables.Length; i++ )
		{
			if ( drawables[i] == 0 || only?.Contains( hashes[i] ) == false ) continue;
			RageModel model;
			try
			{
				model = reader.Drawable( drawables[i], $"{name}_{hashes[i]:x8}", external );
				if ( game == RageGame.GtaIv ) reader.Lights( drawables[i] + 0x80, model );
			}
			catch ( RageFormatException e ) { report?.Invoke( $"{name} drawable {i}: {e.Message}" ); continue; }
			if ( shared is not null ) foreach ( var (key, texture) in shared ) model.Textures.TryAdd( key, texture );
			yield return (hashes[i], model);
		}
	}

	/// <summary>The textures an RDR1 visual dictionary (.wvd) shares. A place's own one often holds these and no models.</summary>
	public static Dictionary<string, RageTexture> ReadSharedTextures( RageResource resource, Action<string> report = null, bool copy = true ) =>
		resource.U32( resource.Root + 40, "shared textures" ) is var textures and not 0 ? TextureReader.ReadDictionary( resource, textures, RageGame.Rdr1, report, copy ) : new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The places RDR1 has names for on a model. They're in a tree by name, each with where it is, how it's turned in radians,
	/// its name, the one above it and the two below.
	/// </summary>
	void Marks( uint root, Dictionary<string, (RVec3, RQuat)> into )
	{
		var left = new Stack<uint>();
		if ( root != 0 ) left.Push( root );
		var seen = new HashSet<uint>();
		while ( left.TryPop( out var at ) && seen.Count < 256 )
		{
			if ( !seen.Add( at ) ) continue;
			var name = r.U32( at + 0x30, "place name" ) is var text and not 0 ? r.String( text ) : null;
			if ( !string.IsNullOrEmpty( name ) )
			{
				var turn = r.Vec3( at + 0x10, "place's turn" );
				static RQuat About( float x, float y, float z, float angle ) { var (sin, cos) = MathF.SinCos( angle / 2 ); return new( x * sin, y * sin, z * sin, cos ); }
				into[name] = (r.Vec3( at, "place" ), (About( 0, 0, 1, turn.Z ) * About( 0, 1, 0, turn.Y ) * About( 1, 0, 0, turn.X )).Normalized());
			}
			foreach ( var next in new[] { r.U32( at + 0x38 ), r.U32( at + 0x3C ) } ) if ( next != 0 ) left.Push( next );
		}
	}

	/// <summary>
	/// A fragment (.wft): one main drawable plus breakable parts. Parts carrying their own geometry, such as wheels,
	/// are merged as rigid meshes on the bone they hang from.
	/// </summary>
	public static RageModel ReadFragment( RageResource resource, RageGame game, string name )
	{
		if ( game is RageGame.GtaV or RageGame.Rdr2 ) return Drawable7Reader.ReadFragment( resource, name );
		var reader = new DrawableReader( resource, game );
		var root = resource.Root;
		var drawable = resource.U32( root + 0xB4, "fragment drawable" );
		if ( drawable == 0 ) throw new RageFormatException( $"{name}: fragment has no drawable" );
		var model = reader.Drawable( drawable, name );
		// RDR1 keeps a fragment's textures beside its drawable, not inside the shader group
		if ( game == RageGame.Rdr1 && resource.U32( root + 0x1F0, "fragment textures" ) is var textures and not 0 )
			foreach ( var (key, texture) in TextureReader.ReadDictionary( resource, textures, game ) ) model.Textures.TryAdd( key, texture );
		if ( game == RageGame.Rdr1 && model.Skeleton is not null )
		{
			var table = resource.Slice( root + 0x190, RdrWardrobe.Size, "wardrobe" );
			var parts = model.Lods.SelectMany( x => x ).Select( x => x.Part + 1 ).DefaultIfEmpty().Max();
			model.Wardrobe = RdrWardrobe.Read( table, parts );
			if ( Animation.AnimalMoves.IsHorse( name ) ) model.Tack = RdrTack.Read( table, parts );
			model.Extras = reader.Extras( resource.U32( root + 0x160, "extras" ) );
		}
		if ( game == RageGame.Rdr1 ) reader.Marks( resource.U32( drawable + 0xD4, "places" ), model.Marks );
		else reader.Lights( root + 0x210, model );

		var children = resource.U32( root + 0xD4, "fragment children" );
		int count = resource.U8( root + (game == RageGame.GtaIv ? 0x1F3u : 0x133u), "fragment child count" );
		if ( children == 0 || count == 0 || model.Skeleton is null ) return model;

		// Parts are kept apart so they can break off, and most are in the whole model too
		var used = model.Lods.SelectMany( x => x ).SelectMany( x => x.Skinned ? x.Vertices.Select( v => (int)v.Bone0 ).Distinct() : [x.Bone] ).ToHashSet();
		foreach ( var child in resource.Items32( children, count, "fragment children" ) )
		{
			if ( child == 0 ) continue;
			var part = resource.U32( child + 0x90, "fragment part" );
			int bone = resource.U16( child + 0x0E, "fragment part bone" );
			if ( part == 0 || bone >= model.Skeleton.Bones.Length || used.Contains( bone ) ) continue;
			reader.MergePart( model, part, bone );
		}
		if ( game == RageGame.GtaIv ) AddWheels( model );
		return model;
	}

	/// <summary>
	/// Cars only come with their left front wheel, and sometimes a different one for the back. The game puts copies of it on
	/// the rest, turned round on the right so the outside still faces out.
	/// </summary>
	internal static void AddWheels( RageModel model )
	{
		var bones = model.Skeleton.Bones;
		int Bone( string name ) => model.Skeleton.IndexOfName( name );
		foreach ( var lod in model.Lods )
		{
			List<RageMesh> On( int bone ) => bone < 0 ? [] : [.. lod.Where( x => !x.Skinned && x.Bone == bone )];
			var front = On( Bone( "wheel_lf" ) );
			if ( front.Count == 0 ) continue;
			for ( var i = 0; i < bones.Length; i++ )
			{
				// wheel_ then l or r for the side, then f, m1, m2 or r for how far back
				if ( bones[i].Name is not { Length: > 7 } name || !name.StartsWith( "wheel_", StringComparison.OrdinalIgnoreCase ) || On( i ).Count > 0 ) continue;
				var right = char.ToLowerInvariant( name[6] ) == 'r';
				var same = On( Bone( $"wheel_l{name[7..]}" ) );
				foreach ( var wheel in same.Count > 0 ? same : front )
					lod.Add( new RageMesh { Material = wheel.Material, Indices = wheel.Indices, Bone = i, Part = wheel.Part, Vertices = right ? wheel.Vertices.Select( Turned ).ToArray() : wheel.Vertices } );
			}
		}

		static RageVertex Turned( RageVertex v )
		{
			static RVec3 Round( RVec3 x ) => new( -x.X, -x.Y, x.Z );
			var tangent = Round( v.Tangent.Xyz );
			(v.Position, v.Normal, v.Tangent) = (Round( v.Position ), Round( v.Normal ), new( tangent.X, tangent.Y, tangent.Z, v.Tangent.W ));
			return v;
		}
	}

	/// <summary>The hats and other things a character puts on, which are models of their own.</summary>
	List<(string File, string Kind)> Extras( uint p )
	{
		const int most = 16;
		var result = new List<(string, string)>();
		if ( p == 0 ) return result;
		var items = r.U32( p, "extras" );
		int count = r.U16( p + 4, "extra count" );
		if ( items == 0 || count > most ) return result;
		for ( uint i = 0; i < count && r.Available( items ) >= count * 20; i++ )
			if ( r.String( r.U32( items + i * 20, "extra" ) ) is { Length: > 0 } file && r.String( r.U32( items + i * 20 + 8, "extra" ) ) is { } kind )
				result.Add( (file.ToLowerInvariant(), kind.ToLowerInvariant()) );
		return result;
	}

	/// <summary>Whether the model that's being read has nothing to show of its own, only what its parts have.</summary>
	bool partsOnly;

	void MergePart( RageModel model, uint pointer, int bone )
	{
		// Parts reuse the main drawable's shader group, so only their geometry is read
		var group = r.U32( pointer + 8 );
		var lods = Lods( pointer, null );
		var offset = 0;
		if ( group != 0 )
		{
			offset = model.Materials.Length;
			model.Materials = [.. model.Materials, .. Materials( group, model.Textures )];
		}
		// Lamp posts, machines and much else that can be broken have nothing but parts
		if ( model.Lods.Count == 0 || partsOnly )
		{
			partsOnly = true;
			for ( var i = model.Lods.Count; i < lods.Count; i++ ) { model.Lods.Add( [] ); model.LodDistances.Add( lods[i].Distance ); }
		}
		for ( var i = 0; i < lods.Count && i < model.Lods.Count; i++ )
			foreach ( var mesh in lods[i].Meshes )
			{
				mesh.Bone = bone;
				mesh.Skinned = false;
				mesh.Material += offset;
				Crop( mesh, model.Materials );
				model.Lods[i].Add( mesh );
			}
	}

	/// <summary>Moves texture coordinates that are for a bigger texture onto the part of it that the surface has.</summary>
	static void Crop( RageMesh mesh, RageMaterial[] materials )
	{
		if ( mesh.Material < 0 || mesh.Material >= materials.Length || materials[mesh.Material].Crop is not { } crop ) return;
		for ( var i = 0; i < mesh.Vertices.Length; i++ )
		{
			ref var v = ref mesh.Vertices[i];
			(v.U, v.V) = (v.U * crop.X + crop.Z, v.V * crop.Y + crop.W);
		}
	}

	RageModel Drawable( uint p, string name, RageSkeleton external = null )
	{
		var model = new RageModel { Name = name };
		var shaders = r.U32( p + 8, "shader group" );
		if ( shaders != 0 ) model.Materials = Materials( shaders, model.Textures );
		var skeleton = r.U32( p + 12, "skeleton" );
		if ( skeleton != 0 ) model.Skeleton = Skeleton( skeleton );
		// NPC clothing often stores skin weights in the dictionary and the rig in its fragment.
		foreach ( var (meshes, distance) in Lods( p, model.Skeleton ?? external, game == RageGame.GtaIv && external is not null ) )
		{
			foreach ( var mesh in meshes ) Crop( mesh, model.Materials );
			model.Lods.Add( meshes );
			model.LodDistances.Add( distance );
		}
		return model;
	}

	RageSkeleton Skeleton( uint p )
	{
		var bones = r.U32( p, "bones" );
		// RDR1 has a sixth matrix array ahead of the counts, so everything from here sits four bytes later
		var counts = p + (game == RageGame.GtaIv ? 20u : 24u);
		int count = r.U16( counts, "bone count" );
		if ( count == 0 || bones == 0 ) return null;
		if ( count > MaxBones ) throw new RageFormatException( $"skeleton has {count} bones" );

		// An empty id map means bones are addressed by index
		var ids = new ushort[count];
		for ( var i = 0; i < count; i++ ) ids[i] = (ushort)i;
		var idMap = r.U32( counts + 12 );
		int idCount = r.U16( counts + 16 );
		for ( var i = 0; idMap != 0 && i < idCount; i++ )
		{
			int index = r.U16( idMap + (uint)i * 4 + 2, "bone id" );
			if ( index < count ) ids[index] = r.U16( idMap + (uint)i * 4, "bone id" );
		}

		var result = new RageBone[count];
		for ( var i = 0; i < count; i++ )
		{
			var b = bones + (uint)i * 224;
			var parent = r.U32( b + 16, "bone parent" );
			var parentIndex = parent == 0 ? -1 : (int)((parent - bones) / 224);
			if ( parentIndex >= i ) throw new RageFormatException( $"bone {i} comes before its parent" );
			var q = r.Vec4( b + 0x40, "bone rotation" );
			result[i] = new RageBone
			{
				Name = r.String( r.U32( b, "bone name" ) ) ?? $"bone_{i}",
				Id = ids[i],
				Parent = parentIndex,
				Position = r.Vec3( b + 0x20, "bone position" ),
				Rotation = new RQuat( q.X, q.Y, q.Z, q.W ).Normalized()
			};
			if ( !result[i].Position.IsFinite ) throw new RageFormatException( $"bone {i} has an invalid position" );
		}
		return new RageSkeleton { Bones = result };
	}

	List<(List<RageMesh> Meshes, float Distance)> Lods( uint p, RageSkeleton skeleton, bool clothing = false )
	{
		var result = new List<(List<RageMesh>, float)>();
		for ( uint i = 0; i < 4; i++ )
		{
			var lod = r.U32( p + 64 + i * 4, "lod" );
			if ( lod == 0 ) continue;
			var meshes = new List<RageMesh>();
			var models = r.Array32( lod, "lod models", 1024 );
			for ( var part = 0; part < models.Length; part++ )
			{
				var first = meshes.Count;
				if ( models[part] != 0 ) Model( models[part], skeleton, meshes, clothing );
				for ( var mesh = first; mesh < meshes.Count; mesh++ ) meshes[mesh].Part = part;
			}
			if ( meshes.Count > 0 ) result.Add( (meshes, r.F32( p + 80 + i * 4, "lod distance" )) );
		}
		return result;
	}

	void Model( uint p, RageSkeleton skeleton, List<RageMesh> output, bool clothing )
	{
		var geometries = r.Array32( p + 4, "geometries", 1024 );
		var mapping = r.U32( p + 16, "shader mapping" );
		int bone = r.U8( p + 23 );
		var skinned = r.U8( p + 25 ) != 0;
		if ( skeleton is not null && bone >= skeleton.Bones.Length ) bone = 0;
		for ( var i = 0; i < geometries.Length; i++ )
		{
			if ( geometries[i] == 0 ) continue;
			var mesh = Geometry( geometries[i], (skinned || clothing) && skeleton is not null );
			mesh.Material = mapping == 0 ? 0 : r.U16( mapping + (uint)i * 2, "shader mapping" );
			mesh.Bone = bone;
			if ( mesh.Indices.Length > 0 ) output.Add( mesh );
		}
	}

	RageMesh Geometry( uint p, bool skinned )
	{
		var vb = r.U32( p + 12, "vertex buffer" );
		var ib = r.U32( p + 28, "index buffer" );
		if ( vb == 0 || ib == 0 ) throw new RageFormatException( "geometry has no buffers" );
		var indexCount = (int)Math.Min( r.U32( p + 44 ), int.MaxValue );
		var faceCount = (int)Math.Min( r.U32( p + 48 ), int.MaxValue );

		var paletteCount = r.U16( p + 62, "bone palette" );
		var palette = new ushort[paletteCount];
		var palettePointer = r.U32( p + 56 );
		for ( var i = 0; palettePointer != 0 && i < paletteCount; i++ ) palette[i] = r.U16( palettePointer + (uint)i * 2, "bone palette" );

		var vertices = Vertices( vb, ref skinned, palette );
		return new RageMesh { Vertices = vertices, Skinned = skinned, Indices = Indices( ib, indexCount, faceCount, vertices.Length ) };
	}

	Run<int> Indices( uint p, int count, int faces, int vertices )
	{
		count = (int)Math.Min( (uint)count, r.U32( p + 4, "index count" ) );
		if ( count > MaxIndices ) throw new RageFormatException( $"geometry has {count} indices" );
		var data = r.Slice( r.U32( p + 8, "index data" ), count * 2, "index data" );
		var strip = faces > 0 && count != faces * 3 && count == faces + 2;
		var result = Run<int>.Rent( strip ? Math.Max( 0, count - 2 ) * 3 : count );
		var used = 0;
		int Get( ReadOnlySpan<byte> d, int i )
		{
			int v = BinaryPrimitives.ReadUInt16LittleEndian( d[(i * 2)..] );
			return v < vertices ? v : throw new RageFormatException( $"index {v} is past {vertices} vertices" );
		}
		for ( var i = 0; i + 2 < count; i += strip ? 1 : 3 )
		{
			int a = Get( data, i ), b = Get( data, i + 1 ), c = Get( data, i + 2 );
			if ( a == b || b == c || a == c ) continue;
			if ( strip && (i & 1) != 0 ) (b, c) = (c, b);
			(result[used], result[used + 1], result[used + 2]) = (a, b, c);
			used += 3;
		}
		return result.Cut( used );
	}

	Run<RageVertex> Vertices( uint p, ref bool skinned, ushort[] palette )
	{
		int count = r.U16( p + 4, "vertex count" );
		var stride = (int)r.U32( p + 12, "vertex stride" );
		var layout = r.U32( p + (game == RageGame.GtaIv ? 16u : 24u), "vertex layout" );
		var data = r.U32( p + (game == RageGame.GtaIv ? 24u : 16u), "vertex data" );
		if ( data == 0 ) data = r.U32( p + 8, "vertex data" );
		if ( count > MaxVertices || stride is < 12 or > 256 ) throw new RageFormatException( $"vertex buffer is {count}x{stride}" );

		var mask = r.U32( layout, "vertex layout" );
		var types = r.U32( layout + 8 ) | (ulong)r.U32( layout + 12 ) << 32;
		Span<int> offsets = stackalloc int[16];
		Span<int> kinds = stackalloc int[16];
		var size = 0;
		for ( var i = 0; i < 16; i++ )
		{
			offsets[i] = -1;
			if ( (mask >> i & 1) == 0 ) continue;
			kinds[i] = (int)(types >> (i * 4) & 15);
			offsets[i] = size;
			size += ElementSizes[kinds[i]];
		}
		if ( offsets[0] < 0 || size > stride ) throw new RageFormatException( $"vertex layout needs {size} of {stride} bytes" );

		// Some component dictionaries omit the model-level skin flag. The vertex
		// declaration still tells rigid accessories apart from weighted clothing.
		skinned &= offsets[1] >= 0 && offsets[2] >= 0;
		var bytes = r.Slice( data, checked( count * stride ), "vertex data" );
		var result = Run<RageVertex>.Rent( count );
		for ( var i = 0; i < count; i++ )
		{
			var v = bytes.Slice( i * stride, stride );
			ref var o = ref result[i];
			o = default;
			o.Position = Element( v, offsets[0], kinds[0] ).Xyz;
			if ( !o.Position.IsFinite ) throw new RageFormatException( $"vertex {i} has an invalid position" );
			if ( offsets[3] >= 0 ) o.Normal = Element( v, offsets[3], kinds[3] ).Xyz;
			if ( offsets[14] >= 0 ) o.Tangent = Element( v, offsets[14], kinds[14] );
			if ( offsets[6] >= 0 ) { var uv = Element( v, offsets[6], kinds[6] ); o.U = uv.X; o.V = uv.Y; }
			o.R = o.G = o.B = o.A = o.Over = 255;
			// The game's shaders multiply these by 32
			if ( offsets[7] >= 0 ) { var uv = Element( v, offsets[7], kinds[7] ); o.U2 = uv.X * 32; o.V2 = uv.Y * 32; }
			if ( offsets[5] >= 0 && kinds[5] is 8 or 9 ) o.Over = Bytes( v, offsets[5], kinds[5] ).Item4;
			if ( offsets[4] >= 0 && kinds[4] is 8 or 9 ) (o.R, o.G, o.B, o.A) = Bytes( v, offsets[4], kinds[4] );
			if ( !skinned ) continue;

			(o.Weight0, o.Weight1, o.Weight2, o.Weight3) = Bytes( v, offsets[1], kinds[1] );
			var (a, b, c, d) = Bytes( v, offsets[2], kinds[2] );
			o.Bone0 = Bone( palette, a, o.Weight0 ); o.Bone1 = Bone( palette, b, o.Weight1 );
			o.Bone2 = Bone( palette, c, o.Weight2 ); o.Bone3 = Bone( palette, d, o.Weight3 );
			if ( o.Weight0 + o.Weight1 + o.Weight2 + o.Weight3 == 0 ) o.Weight0 = 255;
		}
		return result;
	}

	static byte Bone( ushort[] palette, byte index, byte weight )
	{
		if ( weight == 0 ) return 0;
		var bone = palette.Length == 0 ? index : index < palette.Length ? palette[index] : throw new RageFormatException( $"vertex uses bone slot {index} of {palette.Length}" );
		return bone < 256 ? (byte)bone : throw new RageFormatException( $"vertex uses bone {bone}, only 256 can be skinned" );
	}

	/// <summary>Four raw bytes. D3D colours are stored BGRA, so their channels are put back in order.</summary>
	static (byte, byte, byte, byte) Bytes( ReadOnlySpan<byte> v, int offset, int kind ) =>
		kind == 9 ? (v[offset + 2], v[offset + 1], v[offset], v[offset + 3]) : (v[offset], v[offset + 1], v[offset + 2], v[offset + 3]);

	static RVec4 Element( ReadOnlySpan<byte> v, int offset, int kind )
	{
		var s = v[offset..];
		static float F( ReadOnlySpan<byte> s, int i ) => BinaryPrimitives.ReadSingleLittleEndian( s[(i * 4)..] );
		static float H( ReadOnlySpan<byte> s, int i ) => (float)BinaryPrimitives.ReadHalfLittleEndian( s[(i * 2)..] );
		static float S( ReadOnlySpan<byte> s, int i ) => BinaryPrimitives.ReadInt16LittleEndian( s[(i * 2)..] ) / 32767f;
		switch ( kind )
		{
			case 0: return new( H( s, 0 ), 0, 0, 0 );
			case 1: return new( H( s, 0 ), H( s, 1 ), 0, 0 );
			case 2: return new( H( s, 0 ), H( s, 1 ), H( s, 2 ), 0 );
			case 3: return new( H( s, 0 ), H( s, 1 ), H( s, 2 ), H( s, 3 ) );
			case 4: return new( F( s, 0 ), 0, 0, 0 );
			case 5: return new( F( s, 0 ), F( s, 1 ), 0, 0 );
			case 6: return new( F( s, 0 ), F( s, 1 ), F( s, 2 ), 0 );
			case 7: return new( F( s, 0 ), F( s, 1 ), F( s, 2 ), F( s, 3 ) );
			case 8: return new( s[0] / 255f, s[1] / 255f, s[2] / 255f, s[3] / 255f );
			case 9: return new( s[2] / 255f, s[1] / 255f, s[0] / 255f, s[3] / 255f );
			case 10:
				var packed = BinaryPrimitives.ReadUInt32LittleEndian( s );
				static float D( uint value, int shift ) => Math.Max( -1f, ((int)(value >> shift << 22) >> 22) / 511f );
				return new( D( packed, 0 ), D( packed, 10 ), D( packed, 20 ), packed >> 30 == 3 ? -1f : 1f );
			case 14: return new( S( s, 0 ), S( s, 1 ), 0, 0 );
			case 15: return new( S( s, 0 ), S( s, 1 ), S( s, 2 ), S( s, 3 ) );
			default: throw new RageFormatException( $"vertex element type {kind} isn't supported" );
		}
	}

	RageMaterial[] Materials( uint group, Dictionary<string, RageTexture> textures )
	{
		var dictionary = r.U32( group + 4, "embedded textures" );
		if ( dictionary != 0 )
			foreach ( var (name, texture) in TextureReader.ReadDictionary( r, dictionary, game ) ) textures[name] = texture;
		return r.Array32( group + 8, "shaders", 4096 ).Select( x => x == 0 ? new RageMaterial() : game == RageGame.GtaIv ? GtaShader( x ) : RdrShader( x ) ).ToArray();
	}

	RageMaterial GtaShader( uint p )
	{
		var material = new RageMaterial { Shader = r.String( r.U32( p + 68, "shader name" ) )?.ToLowerInvariant() ?? "" };
		var count = (int)Math.Min( r.U32( p + 28 ), 256 );
		if ( count > 0 )
		{
			var values = r.Items32( r.U32( p + 20 ), count, "shader values" );
			var types = r.Slice( r.U32( p + 36 ), count, "shader types" ).ToArray();
			var hashes = r.Items32( r.U32( p + 52 ), count, "shader parameters" );
			for ( var i = 0; i < count; i++ )
			{
				if ( values[i] == 0 ) continue;
				if ( types[i] == 0 )
				{
					var texture = TextureReader.ReadName( r, values[i], game );
					if ( SignSamplers.Contains( hashes[i] ) && !string.IsNullOrEmpty( texture ) && !texture.Equals( "givemechecker", StringComparison.OrdinalIgnoreCase ) )
						material.SignTexture = texture;
					Assign( material, hashes[i], texture );
				}
				else if ( types[i] == 1 && hashes[i] == DirtMaskHash ) material.Mask = r.Vec3( values[i], "dirt mask" );
				// A colour of two stands for one of the car's own, and what follows says which. The fifth is no paint.
				else if ( types[i] == 1 && hashes[i] == PaintHash && r.Vec3( values[i], "paint" ) is { X: 2, Y: 1 or 2 or 3 or 4 } paint ) material.Paint = (int)paint.Y;
			}
		}
		Classify( material, r.U8( p + 9, "draw bucket" ) );
		return material;
	}

	RageMaterial RdrShader( uint p )
	{
		var shader = r.U32( p + 4, "shader name" );
		var isGround = GroundShaders.Contains( shader );
		var material = new RageMaterial { Shader = $"0x{shader:x8}", Water = WaterShaders.Contains( shader ), Ground = isGround || CliffShaders.Contains( shader ) ? new RageGround() : null };
		var block = r.U32( p, "shader values" );
		int count = r.U8( p + 8 );
		if ( block != 0 && count > 0 )
		{
			// Each value is 8 bytes: type (0 texture, else vec4s), register, register count, pad, pointer. The vectors
			// follow inline, then the parameter name hashes on the next 16-byte boundary.
			uint vectors = 0;
			for ( uint i = 0; i < count; i++ ) vectors += r.U8( block + i * 8, "shader value" );
			var hashes = block + ((uint)count * 8 + vectors * 16 + 15 & ~15u);
			for ( uint i = 0; i < count; i++ )
			{
				var value = r.U32( block + i * 8 + 4 );
				if ( value == 0 ) continue;
				var parameter = r.U32( hashes + i * 4, "shader parameter" );
				if ( r.U8( block + i * 8 ) != 0 )
				{
					if ( parameter == CropHash ) material.Crop = new( r.F32( value, "texture place" ), r.F32( value + 4 ), r.F32( value + 8 ), r.F32( value + 12 ) );
					if ( isGround ) Place( material.Ground, parameter, r.F32( value, "ground scale" ), r.F32( value + 4, "ground scale" ) );
					continue;
				}
				var texture = TextureReader.ReadName( r, value, game );
				// Their others say which way it flows and where it foams, and would come out purple as a colour
				if ( material.Water ) { if ( parameter == WaterColorHash || DiffuseNames.Contains( parameter ) ) Assign( material, DiffuseHash, texture ); }
				else if ( material.Ground is { } ground && Array.IndexOf( LayerNames, parameter ) is var layer and >= 0 ) ground.Layers[layer] = texture;
				else if ( material.Ground is { } painted && Array.IndexOf( MaskNames, parameter ) is var mask and >= 0 ) painted.Masks[mask] = texture;
				// The ground has other textures too, and none of those can stand in for a missing one
				else if ( material.Ground is null || DiffuseNames.Contains( parameter ) || NormalNames.Contains( parameter ) ) Assign( material, parameter, texture );
			}
		}
		RdrSurfaces.Describe( material, shader, r.U8( p + 9, "draw bucket" ) );
		if ( material.Water ) (material.AlphaTest, material.Transparent) = (false, false);
		if ( LeafShaders.Contains( shader ) ) (material.AlphaTest, material.Transparent, material.TwoSided, material.CutAt) = (true, false, true, 0.5f);
		// How much of a road shows fades out at its edges, and it isn't cut out of anything
		if ( material.Ground is not null ) (material.AlphaTest, material.Transparent) = (false, shader == FadingCliff || shader == FadingCliff2);
		return material;
	}

	static readonly uint FadingCliff = RageHash.Of( "rdr2_cliffwall_alpha" ), FadingCliff2 = RageHash.Of( "rdr2_cliffwall_alpha2" );
	static readonly uint[] GroundShaders = [RageHash.Of( "rdr2_terrain" ), RageHash.Of( "rdr2_terrain4" ), RageHash.Of( "rdr2_terrain_blend" ), RageHash.Of( "rdr2_terrain_shoreline" )];
	static readonly uint[] CliffShaders = [RageHash.Of( "rdr2_cliffwall" ), RageHash.Of( "rdr2_cliffwall_ao" ), FadingCliff, FadingCliff2];
	static readonly uint WaterColorHash = RageHash.Of( "FogColSampler" );
	static readonly uint[] LeafShaders = [RageHash.Of( "rdr2_alpha_foliage" ), RageHash.Of( "rdr2_alpha_foliage_no_fade" ), RageHash.Of( "rdr2_grass" )];
	static readonly uint[] WaterShaders = [RageHash.Of( "rdr2_river_water" ), RageHash.Of( "rdr2_river_water_joint" ), RageHash.Of( "rdr2_pond_water" ), RageHash.Of( "rdr2_lod4_water" )];
	static readonly uint[] LayerNames = [.. Enumerable.Range( 1, 6 ).Select( x => RageHash.Of( $"TerrainDiffuseSampler{x}" ) )];
	static readonly uint[] MaskNames = [RageHash.Of( "TerrainBlendmap1" ), RageHash.Of( "TerrainBlendmap2" )];
	/// <summary>Where on a bigger texture the one it has was cut from. Nothing says what it's called.</summary>
	const uint CropHash = 0xe1322212;
	static readonly uint RepeatHash = RageHash.Of( "MegaTileRepetitions" ), RepeatOffsetHash = RageHash.Of( "MegaTileOffset" );
	static readonly uint[] MaskScaleNames = [RageHash.Of( "BlendMapScale1" ), RageHash.Of( "BlendMapScale2" )], MaskOffsetNames = [RageHash.Of( "BlendMapOffset1" ), RageHash.Of( "BlendMapOffset2" )];

	static void Place( RageGround ground, uint parameter, float x, float y )
	{
		if ( parameter == RepeatHash ) ground.Repeat = new( x, y, ground.Repeat.Z, ground.Repeat.W );
		else if ( parameter == RepeatOffsetHash ) ground.Repeat = new( ground.Repeat.X, ground.Repeat.Y, x, y );
		for ( var i = 0; i < 2; i++ )
			if ( parameter == MaskScaleNames[i] ) ground.MaskPlaces[i] = new( x, y, ground.MaskPlaces[i].Z, ground.MaskPlaces[i].W );
			else if ( parameter == MaskOffsetNames[i] ) ground.MaskPlaces[i] = new( ground.MaskPlaces[i].X, ground.MaskPlaces[i].Y, x, y );
	}

	static readonly uint DirtMaskHash = RageHash.Of( "dirtDecalMask" ), PaintHash = RageHash.Of( "matDiffuseColor" );
	static readonly uint[] SignSamplers = [RageHash.Of( "EmissiveSampler" ), RageHash.Of( "EmissiveTextureSampler" ), RageHash.Of( "AnimatedTextureSampler" )];
	static readonly uint[] DiffuseNames = [DiffuseHash, RageHash.Of( "DiffuseSampler" ), RageHash.Of( "TextureSampler" ), RageHash.Of( "DiffuseTexSampler" ), RageHash.Of( "ColorSampler" )];
	static readonly uint[] NormalNames = [NormalHash, RageHash.Of( "BumpSampler" ), RageHash.Of( "NormalSampler" )];
	static readonly uint[] SpecularNames = [SpecularHash, RageHash.Of( "SpecSampler" ), RageHash.Of( "SpecularSampler" )];

	static void Assign( RageMaterial m, uint parameter, string texture )
	{
		// Marks a slot the game fills in itself
		if ( texture is null || texture.Equals( "givemechecker", StringComparison.OrdinalIgnoreCase ) ) return;
		if ( DiffuseNames.Contains( parameter ) ) m.Diffuse = texture;
		else if ( NormalNames.Contains( parameter ) ) m.Normal = texture;
		else if ( SpecularNames.Contains( parameter ) ) m.Specular = texture;
		// An unknown sampler is still better than a blank surface, unless its name says it isn't colour
		else if ( m.Diffuse is null && !texture.EndsWith( "_n" ) && !texture.EndsWith( "_s" ) && !texture.EndsWith( "_bump" ) ) m.Diffuse = texture;
	}

	static void Classify( RageMaterial m, int bucket )
	{
		m.Glows = m.Shader.Contains( "emissive" ) || m.Shader.Contains( "billboard" ) || m.SignTexture is not null;
		m.AlphaTest = m.Shader.Contains( "cutout" ) || m.Shader.Contains( "hair" ) || bucket == 3;
		m.Transparent = !m.AlphaTest && (m.Shader.Contains( "alpha" ) || m.Shader.Contains( "glass" ) || m.Shader.Contains( "decal" ) || bucket is 1 or 2);
	}
}
