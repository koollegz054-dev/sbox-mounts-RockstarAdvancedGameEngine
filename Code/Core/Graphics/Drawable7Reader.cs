using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Graphics;

/// <summary>
/// Reads GTA V's models, dictionaries of them and breakable things. Its first edition and the Enhanced one keep the same
/// models, but say in different ways what a corner has and how a surface is drawn.
/// </summary>
internal sealed class Drawable7Reader
{
	const int MaxBones = 1024, MaxIndices = 3_000_000, MaxVertices = 1_000_000;

	readonly RageResource r;
	/// <summary>Whether it's from the Enhanced edition, or from Red Dead Redemption 2, which came a year before that and has most of it the same way.</summary>
	readonly bool enhanced, red;
	/// <summary>For Red Dead's clothes, which don't have the bones they're on, the numbers of all that the model does say it's on. Null for anything else.</summary>
	List<ushort> tags;

	Drawable7Reader( RageResource resource ) { r = resource; (enhanced, red) = (Texture7Reader.IsEnhanced( resource ), resource.IsRed); }

	/// <summary>A single model (.ydr).</summary>
	public static RageModel ReadDrawable( RageResource resource, string name )
	{
		var reader = new Drawable7Reader( resource );
		var model = reader.Drawable( resource.Root, name, null );
		if ( !resource.IsRed ) reader.Lights( resource.Root + 0xB0, model );
		return model;
	}

	/// <summary>A dictionary of models by the hashes of their names (.ydd). One bad model doesn't lose the rest, it's reported.</summary>
	/// <param name="only">Hashes to read, or null for all of them.</param>
	public static IEnumerable<(uint Hash, RageModel Model)> ReadEach( RageResource resource, string name, Action<string> report = null, IReadOnlySet<uint> only = null )
	{
		var reader = new Drawable7Reader( resource );
		var hashes = resource.U32( resource.Root + 0x20, "drawable hashes" ) is var at and not 0 ? resource.Items32( at, resource.U16( resource.Root + (resource.IsRed ? 0x38u : 0x28) ), "drawable hashes" ) : [];
		var drawables = resource.Array64( resource.Root + 0x30, "drawables" );
		if ( hashes.Length != drawables.Length ) throw new RageFormatException( $"{name}: {hashes.Length} names for {drawables.Length} drawables" );
		for ( var i = 0; i < drawables.Length; i++ )
		{
			if ( drawables[i] == 0 || only?.Contains( hashes[i] ) == false ) continue;
			RageModel model;
			try
			{
				reader.tags = resource.IsRed ? [] : null;
				model = reader.Drawable( drawables[i], $"{name}_{hashes[i]:x8}", null );
				if ( resource.IsRed ) { model.Tags = [.. reader.tags]; reader.Bring( drawables[i], model ); }
				else reader.Lights( drawables[i] + 0xB0, model );
			}
			catch ( RageFormatException e ) { report?.Invoke( $"{name} drawable {i}: {e.Message}" ); continue; }
			yield return (hashes[i], model);
		}
	}

	/// <summary>The bones that a piece of somebody has itself: a hat's brim, each of somebody's braids, or everything a face can move. Each lot says which bone it hangs from.</summary>
	void Bring( uint p, RageModel model )
	{
		void Add( uint skeleton )
		{
			if ( skeleton != 0 && Skeleton( skeleton ) is { } bones ) model.Brings.Add( (bones, r.U16( skeleton + 0x62, "what it hangs from" )) );
		}
		Add( r.U32( p + 0x18, "skeleton" ) );
		if ( r.U32( p + 0xA0, "more bones" ) is var more and not 0 ) for ( var i = 0u; i < Math.Min( r.U32( p + 0x9C, "how many more bones" ), 64 ); i++ ) Add( r.U32( more + i * 8, "more bones" ) );
	}

	/// <summary>Which bones the clothes in a dictionary of Red Dead Redemption 2 hang on, by their numbers.</summary>
	/// <param name="which">The hash of the one to look at, or 0 for all of them.</param>
	public static HashSet<ushort> BonesUsed( RageResource resource, uint which )
	{
		var reader = new Drawable7Reader( resource );
		var result = new HashSet<ushort>();
		var hashes = resource.U32( resource.Root + 0x20, "drawable hashes" ) is var at and not 0 ? resource.Items32( at, resource.U16( resource.Root + 0x38 ), "drawable hashes" ) : [];
		var drawables = resource.Array64( resource.Root + 0x30, "drawables" );
		for ( var i = 0; i < drawables.Length; i++ )
		{
			if ( drawables[i] == 0 || which != 0 && (i >= hashes.Length || hashes[i] != which) ) continue;
			for ( uint lod = 0; lod < 4; lod++ )
				if ( resource.U32( drawables[i] + 0x50 + lod * 8, "lod" ) is var models and not 0 )
					foreach ( var p in resource.Array64( models, "lod models", 1024 ) )
						if ( p != 0 && resource.U32( p + 0x28, "bones used" ) is var list and not 0 ) result.UnionWith( reader.Numbers16( list, (int)(resource.U32( p + 0x30, "bone" ) & 0xFF) ) );
		}
		return result;
	}

	/// <summary>Something that can break (.yft): a whole model, and the pieces it comes apart in. What only a piece has is put where it hangs.</summary>
	public static RageModel ReadFragment( RageResource resource, string name )
	{
		var reader = new Drawable7Reader( resource );
		var root = resource.Root;
		var drawable = resource.U32( root + (resource.IsRed ? 0x20u : 0x30), "fragment drawable" );
		if ( drawable == 0 ) drawable = resource.U32( root + 0xF8, "fragment drawable" );
		if ( drawable == 0 ) throw new RageFormatException( $"{name}: fragment has no drawable" );
		var model = reader.Drawable( drawable, name, null );
		// Red Dead's is laid out in another way from here on, and nothing here breaks
		if ( resource.IsRed ) return model;
		reader.Lights( root + 0x110, model );
		var physics = resource.U32( root + 0xF0, "fragment physics" );
		var whole = physics == 0 ? 0 : resource.U32( physics + 0x10, "fragment physics" );
		if ( whole == 0 || model.Skeleton is null ) return model;
		int count = resource.U8( whole + 0x11D, "fragment parts" );
		var parts = resource.U32( whole + 0xD0, "fragment parts" );
		if ( parts == 0 || count == 0 ) return model;

		var used = model.Lods.SelectMany( x => x ).SelectMany( x => x.Skinned ? x.Vertices.Select( v => (int)v.Bone0 ).Distinct() : [x.Bone] ).ToHashSet();
		for ( var i = 0; i < count; i++ )
		{
			var part = resource.U32( parts + (uint)i * 8, "fragment part" );
			if ( part == 0 ) continue;
			var own = resource.U32( part + 0xA0, "fragment part" );
			var bone = model.Skeleton.IndexOfId( resource.U16( part + 0x12, "fragment part bone" ) );
			if ( own == 0 || bone < 0 || used.Contains( bone ) ) continue;
			reader.MergePart( model, own, bone );
		}
		DrawableReader.AddWheels( model );
		return model;
	}

	void MergePart( RageModel model, uint pointer, int bone )
	{
		var piece = Drawable( pointer, model.Name, model );
		var empty = model.Lods.Count == 0;
		for ( var i = 0; i < piece.Lods.Count; i++ )
		{
			if ( i == model.Lods.Count )
			{
				if ( !empty ) break;
				model.Lods.Add( [] );
				model.LodDistances.Add( piece.LodDistances[i] );
			}
			foreach ( var mesh in piece.Lods[i] ) { (mesh.Bone, mesh.Skinned) = (bone, false); model.Lods[i].Add( mesh ); }
		}
	}

	/// <param name="whole">What it's a piece of, whose surfaces it uses, or null.</param>
	RageModel Drawable( uint p, string name, RageModel whole )
	{
		var model = new RageModel { Name = name };
		var shaders = r.U32( p + 0x10, "shader group" );
		var offset = 0;
		if ( shaders != 0 )
		{
			var into = whole ?? model;
			offset = into.Materials.Length;
			into.Materials = [.. into.Materials, .. Materials( shaders, into.Textures )];
		}
		var skeleton = r.U32( p + 0x18, "skeleton" );
		if ( skeleton != 0 ) model.Skeleton = Skeleton( skeleton );
		for ( uint i = 0; i < 4; i++ )
		{
			var lod = r.U32( p + 0x50 + i * 8, "lod" );
			if ( lod == 0 ) continue;
			var meshes = new List<RageMesh>();
			var models = r.Array64( lod, "lod models", 1024 );
			for ( var part = 0; part < models.Length; part++ )
			{
				var first = meshes.Count;
				if ( models[part] != 0 ) Model( models[part], model.Skeleton, meshes );
				for ( var mesh = first; mesh < meshes.Count; mesh++ ) { meshes[mesh].Part = part; meshes[mesh].Material += offset; }
			}
			if ( meshes.Count == 0 ) continue;
			var made = (whole ?? model).Materials;
			foreach ( var mesh in meshes ) if ( mesh.Material < made.Length && made[mesh.Material].Stands is { } size ) Stand( mesh, size );
			model.Lods.Add( meshes );
			model.LodDistances.Add( r.F32( p + 0x70 + i * 4, "lod distance" ) );
		}
		return model;
	}

	/// <summary>
	/// The furthest trees are flat, and the game turns them to face whoever's looking. Here each becomes two that cross, which
	/// from that far away looks the same from everywhere and never has to be turned.
	/// </summary>
	static void Stand( RageMesh mesh, RVec3 size )
	{
		var (count, corners) = (mesh.Vertices.Length, mesh.Indices.Length);
		var vertices = Run<RageVertex>.Rent( count * 2 );
		var indices = Run<int>.Rent( corners * 2 );
		for ( var i = 0; i < count; i++ )
		{
			var v = mesh.Vertices[i];
			var (across, up) = ((v.U2 - 0.5f) * size.X * v.Tangent.X, (0.5f - v.V2) * size.Y * v.Tangent.Y);
			// Each its own way, or a forest would look like a net
			var (sin, cos) = MathF.SinCos( v.Position.X * 12.9f + v.Position.Y * 78.2f );
			v.Normal = new( 0, 0, 1 );
			v.Tangent = new( 1, 0, 0, 1 );
			var middle = v.Position;
			vertices[i] = v with { Position = middle + new RVec3( cos * across, sin * across, up ) };
			vertices[count + i] = v with { Position = middle + new RVec3( -sin * across, cos * across, up ) };
		}
		for ( var i = 0; i < corners; i++ ) (indices[i], indices[corners + i]) = (mesh.Indices[i], mesh.Indices[i] + count);
		mesh.Vertices.Return();
		mesh.Indices.Return();
		(mesh.Vertices, mesh.Indices) = (vertices, indices);
	}

	RageSkeleton Skeleton( uint p )
	{
		var bones = r.U32( p + (red ? 0x28u : 0x20), "bones" );
		int count = r.U16( p + 0x5E, "bone count" );
		if ( count == 0 || bones == 0 ) return null;
		if ( count > MaxBones ) throw new RageFormatException( $"skeleton has {count} bones" );
		var result = new RageBone[count];
		for ( var i = 0; i < count; i++ )
		{
			var b = bones + (uint)i * 80;
			var q = r.Vec4( b, "bone rotation" );
			int parent = (short)r.U16( b + (red ? 0x46u : 0x32), "bone parent" );
			if ( parent >= i ) throw new RageFormatException( $"bone {i} comes before its parent" );
			result[i] = new RageBone
			{
				Name = r.String( r.U32( b + (red ? 0x30u : 0x38), "bone name" ) ) ?? $"bone_{i}",
				Id = r.U16( b + (red ? 0x4Au : 0x44), "bone id" ),
				Parent = Math.Max( parent, -1 ),
				Position = r.Vec3( b + 0x10, "bone position" ),
				Rotation = new RQuat( q.X, q.Y, q.Z, q.W ).Normalized()
			};
			if ( !result[i].Position.IsFinite ) throw new RageFormatException( $"bone {i} has an invalid position" );
		}
		return new RageSkeleton { Bones = result };
	}

	void Model( uint p, RageSkeleton skeleton, List<RageMesh> output )
	{
		var geometries = r.Array64( p + 8, "geometries", 4096 );
		var mapping = r.U32( p + 0x20, "shader mapping" );
		// Red Dead's clothes list the bones they use in between
		var at = red ? 0x30u : 0x28;
		var binding = r.U32( p + at, "bone" );
		var bone = (int)(binding >> 24);
		// Clothes don't always say which bones there are, as whoever wears them has those
		var skinned = (binding >> 8 & 0xFF) != 0;
		// Its lowest byte says whether it's only for shadows, reflections and the like
		if ( (r.U16( p + at + 4, "what it's drawn for" ) & 0xFF) is var mask and not 0 && (mask & 1) == 0 ) return;
		if ( skeleton is not null && bone >= skeleton.Bones.Length ) bone = 0;
		var own = red && r.U32( p + 0x28, "bones used" ) is var list and not 0 ? Numbers16( list, (int)(binding & 0xFF) ) : [];
		if ( tags is not null )
		{
			// Each of its models has a list of its own, and here there's one for all of it
			for ( var i = 0; i < own.Length; i++ )
			{
				var place = tags.IndexOf( own[i] );
				if ( place < 0 ) { place = tags.Count; tags.Add( own[i] ); }
				own[i] = (ushort)place;
			}
			if ( bone < own.Length ) bone = own[bone];
		}
		for ( var i = 0; i < geometries.Length; i++ )
		{
			if ( geometries[i] == 0 ) continue;
			var mesh = Geometry( geometries[i], skinned, own );
			if ( mesh is null ) continue;
			mesh.Material = mapping == 0 ? 0 : r.U16( mapping + (uint)i * 2, "shader mapping" );
			mesh.Bone = bone;
			if ( mesh.Indices.Length > 0 ) output.Add( mesh );
		}
	}

	ushort[] Numbers16( uint pointer, int count )
	{
		var bytes = r.Slice( pointer, count * 2, "bones used" );
		var result = new ushort[count];
		for ( var i = 0; i < count; i++ ) result[i] = BinaryPrimitives.ReadUInt16LittleEndian( bytes[(i * 2)..] );
		return result;
	}

	/// <param name="own">The numbers of the bones the model lists, or none.</param>
	RageMesh Geometry( uint p, bool skinned, ushort[] own )
	{
		uint vb = r.U32( p + (red ? 8u : 0x18), "vertex buffer" ), ib = r.U32( p + (red ? 0x10u : 0x38), "index buffer" );
		if ( vb == 0 || ib == 0 ) return null;
		var palettePointer = r.U32( p + (red ? 0x18u : 0x68), "bone palette" );
		ushort[] palette;
		// Red Dead doesn't say how long it is. No corner has more than a byte to say which it means.
		if ( red ) palette = palettePointer != 0 ? Numbers16( palettePointer, Math.Min( 256, r.Available( palettePointer ) / 2 ) ) : own;
		else palette = palettePointer == 0 ? [] : Numbers16( palettePointer, r.U16( p + 0x72, "bone palette" ) );
		netted = [];
		var vertices = Vertices( vb, p, skinned, palette );
		var count = (int)Math.Min( r.U32( ib + 8, "index count" ), int.MaxValue );
		if ( count == 0 && !red ) count = (int)Math.Min( r.U32( p + 0x58, "index count" ), int.MaxValue );
		var wide = red && r.U16( ib + 12, "index size" ) == 4;
		return new RageMesh { Vertices = vertices, Skinned = skinned, Loose = netted, Indices = Indices( r.U32( ib + (enhanced ? 0x18u : 0x10u), "index data" ), count, vertices.Length, wide ) };
	}

	Run<int> Indices( uint p, int count, int vertices, bool wide )
	{
		if ( count is < 0 or > MaxIndices ) throw new RageFormatException( $"geometry has {count} indices" );
		var data = r.Slice( p, count * (wide ? 4 : 2), "index data" );
		var result = Run<int>.Rent( count / 3 * 3 );
		var used = 0;
		for ( var i = 0; i + 2 < count; i += 3 )
		{
			int a, b, c;
			if ( wide ) (a, b, c) = (BinaryPrimitives.ReadInt32LittleEndian( data[(i * 4)..] ) & int.MaxValue, BinaryPrimitives.ReadInt32LittleEndian( data[(i * 4 + 4)..] ) & int.MaxValue, BinaryPrimitives.ReadInt32LittleEndian( data[(i * 4 + 8)..] ) & int.MaxValue);
			else (a, b, c) = (BinaryPrimitives.ReadUInt16LittleEndian( data[(i * 2)..] ), BinaryPrimitives.ReadUInt16LittleEndian( data[(i * 2 + 2)..] ), BinaryPrimitives.ReadUInt16LittleEndian( data[(i * 2 + 4)..] ));
			if ( Math.Max( a, Math.Max( b, c ) ) >= vertices ) throw new RageFormatException( $"index is past {vertices} vertices" );
			if ( a == b || b == c || a == c ) continue;
			(result[used], result[used + 1], result[used + 2]) = (a, b, c);
			used += 3;
		}
		return result.Cut( used );
	}

	/// <summary>What a corner can have. The rest are more texture coordinates.</summary>
	const int Position = 0, Weights = 1, Bones = 2, Normal = 3, Colour = 4, Colour2 = 5, Place = 6, Place2 = 7, Place3 = 8, Tangent = 14;
	/// <summary>Where each of them is among the 52 things that corners in the Enhanced edition can have.</summary>
	static readonly int[] Slots = [0, 16, 20, 4, 24, 25, 28, 29, 30, 31, 32, 33, 34, 35, 8, 12];
	/// <summary>Where Red Dead's have four more bones a corner is on, and how much of it each has.</summary>
	const int MoreWeights = 17, MoreBones = 21;

	/// <summary>What the first edition's numbers for how something's stored are in the Enhanced one, and how many bytes each takes.</summary>
	static readonly (byte Kind, byte Size)[] Kinds = [(0, 0), (34, 4), (41, 4), (10, 8), (0, 16), (16, 8), (6, 12), (2, 16), (30, 4), (28, 4), (31, 4), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0)];

	Run<RageVertex> Vertices( uint vb, uint geometry, bool skinned, ushort[] palette )
	{
		Span<int> offsets = stackalloc int[16];
		Span<byte> kinds = stackalloc byte[16];
		offsets.Fill( -1 );
		long count;
		int stride;
		uint data;
		int moreWeights = -1, moreBones = -1;
		if ( enhanced )
		{
			count = r.U32( vb + 8, "vertex count" );
			stride = r.U16( vb + 12, "vertex stride" );
			data = r.U32( vb + 0x18, "vertex data" );
			var layout = r.Slice( r.U32( vb + 0x38, "vertex layout" ), 320, "vertex layout" );
			for ( var i = 0; i < 16; i++ )
				if ( (kinds[i] = layout[260 + Slots[i]]) != 0 ) offsets[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian( layout[(Slots[i] * 4)..] );
			if ( red && layout[260 + MoreWeights] != 0 && layout[260 + MoreBones] != 0 )
				(moreWeights, moreBones) = ((int)BinaryPrimitives.ReadUInt32LittleEndian( layout[(MoreWeights * 4)..] ), (int)BinaryPrimitives.ReadUInt32LittleEndian( layout[(MoreBones * 4)..] ));
		}
		else
		{
			stride = r.U16( vb + 8, "vertex stride" );
			data = r.U32( vb + 0x10, "vertex data" );
			count = r.U32( vb + 0x18, "vertex count" );
			if ( data == 0 ) data = r.U32( vb + 0x20, "vertex data" );
			if ( stride == 0 ) stride = r.U16( geometry + 0x70, "vertex stride" );
			if ( count == 0 ) count = r.U16( geometry + 0x60, "vertex count" );
			var layout = r.U32( vb + 0x30, "vertex layout" );
			var mask = r.U32( layout, "vertex layout" );
			var types = r.U32( layout + 8, "vertex layout" ) | (ulong)r.U32( layout + 12, "vertex layout" ) << 32;
			var at = 0;
			for ( var i = 0; i < 16; i++ )
			{
				if ( (mask >> i & 1) == 0 ) continue;
				var (kind, size) = Kinds[(int)(types >> i * 4 & 15)];
				(offsets[i], kinds[i]) = (at, kind);
				at += size;
			}
		}
		if ( count > MaxVertices || stride is < 12 or > 512 ) throw new RageFormatException( $"vertex buffer is {count}x{stride}" );
		if ( offsets[Position] < 0 ) throw new RageFormatException( "vertices have no position" );
		// Red Dead has all of the positions first, then all of the next, and so on. Where each starts is already how many bytes in.
		Span<int> steps = stackalloc int[16];
		for ( var i = 0; i < 16; i++ )
		{
			if ( offsets[i] < 0 ) continue;
			steps[i] = red ? SizeOf( kinds[i] ) : stride;
			if ( red ? offsets[i] + count * steps[i] > count * stride : offsets[i] + SizeOf( kinds[i] ) > stride ) throw new RageFormatException( $"vertex layout doesn't fit {stride} bytes" );
		}

		if ( moreWeights >= 0 && Math.Max( moreWeights, moreBones ) + count * 4 > count * stride ) throw new RageFormatException( $"vertex layout doesn't fit {stride} bytes" );

		var bytes = r.Slice( data, checked( (int)count * stride ), "vertex data" );
		var result = Run<RageVertex>.Rent( (int)count );
		var loose = new List<int>();
		for ( var i = 0; i < count; i++ )
		{
			ref var o = ref result[i];
			o.Position = Element( bytes, offsets[Position] + i * steps[Position], kinds[Position] ).Xyz;
			if ( !o.Position.IsFinite ) throw new RageFormatException( $"vertex {i} has an invalid position" );
			if ( offsets[Normal] >= 0 ) o.Normal = Element( bytes, offsets[Normal] + i * steps[Normal], kinds[Normal] ).Xyz;
			if ( offsets[Tangent] >= 0 ) o.Tangent = Element( bytes, offsets[Tangent] + i * steps[Tangent], kinds[Tangent] );
			if ( offsets[Place] >= 0 ) { var uv = Element( bytes, offsets[Place] + i * steps[Place], kinds[Place] ); o.U = uv.X; o.V = uv.Y; }
			o.R = o.G = o.B = o.A = o.Over = 255;
			if ( offsets[Place2] >= 0 ) { var uv = Element( bytes, offsets[Place2] + i * steps[Place2], kinds[Place2] ); o.U2 = uv.X; o.V2 = uv.Y; }
			// How much of the sky's light gets there, and how much of what lamps give off
			if ( offsets[Colour] >= 0 ) { (o.R, o.G, o.B, o.A) = Four( bytes, offsets[Colour] + i * steps[Colour] ); o.Over = Math.Max( o.R, o.G ); }
			if ( offsets[Colour2] >= 0 ) (o.Red2, o.Green2, o.Blue2, _) = Four( bytes, offsets[Colour2] + i * steps[Colour2] );
			// The furthest trees have how big they are there instead
			if ( offsets[Place3] >= 0 && offsets[Tangent] < 0 ) { var uv = Element( bytes, offsets[Place3] + i * steps[Place3], kinds[Place3] ); o.Tangent = new( uv.X, uv.Y, 0, 1 ); }
			if ( !skinned || offsets[Weights] < 0 || offsets[Bones] < 0 ) continue;

			(o.Weight0, o.Weight1, o.Weight2, o.Weight3) = Four( bytes, offsets[Weights] + i * steps[Weights] );
			var (a, b, c, d) = Four( bytes, offsets[Bones] + i * steps[Bones] );
			// Cloth that hangs loose says here which of its own corners it's between, and not which bones
			if ( Math.Max( Math.Max( a, b ), Math.Max( c, d ) ) == 255 )
			{
				loose.Add( i );
				if ( c == 255 ) netted.Add( new( i, d, a, b, o.Weight2, o.Weight1, o.Weight0 ) );
				continue;
			}
			o.Bone0 = Bone( palette, a, o.Weight0 ); o.Bone1 = Bone( palette, b, o.Weight1 );
			o.Bone2 = Bone( palette, c, o.Weight2 ); o.Bone3 = Bone( palette, d, o.Weight3 );
			if ( moreWeights >= 0 )
			{
				var weights = bytes.Slice( moreWeights + i * 4, 4 );
				var on = bytes.Slice( moreBones + i * 4, 4 );
				for ( var k = 0; k < 4; k++ ) if ( weights[k] > 0 ) Squeeze( ref o, Bone( palette, on[k], weights[k] ), weights[k] );
			}
			if ( o.Weight0 + o.Weight1 + o.Weight2 + o.Weight3 == 0 ) o.Weight0 = 255;
			else if ( red ) MakeWhole( ref o );
		}
		if ( loose.Count > 0 ) Hang( result, loose );
		return result;
	}

	/// <summary>Puts a corner on another bone, in place of the one that has the least of it. There's only room for four.</summary>
	static void Squeeze( ref RageVertex o, byte bone, byte weight )
	{
		var least = Math.Min( Math.Min( o.Weight0, o.Weight1 ), Math.Min( o.Weight2, o.Weight3 ) );
		if ( weight <= least ) return;
		if ( o.Weight3 == least ) (o.Bone3, o.Weight3) = (bone, weight);
		else if ( o.Weight2 == least ) (o.Bone2, o.Weight2) = (bone, weight);
		else if ( o.Weight1 == least ) (o.Bone1, o.Weight1) = (bone, weight);
		else (o.Bone0, o.Weight0) = (bone, weight);
	}

	/// <summary>What was left out has to go to the others, or a corner would be drawn towards the ground by however much it's lacking.</summary>
	static void MakeWhole( ref RageVertex o )
	{
		int all = o.Weight0 + o.Weight1 + o.Weight2 + o.Weight3;
		if ( all == 255 ) return;
		int a = o.Weight0 * 255 / all, b = o.Weight1 * 255 / all, c = o.Weight2 * 255 / all, d = o.Weight3 * 255 / all, left = 255 - a - b - c - d;
		if ( a >= b && a >= c && a >= d ) a += left;
		else if ( b >= c && b >= d ) b += left;
		else if ( c >= d ) c += left;
		else d += left;
		(o.Weight0, o.Weight1, o.Weight2, o.Weight3) = ((byte)a, (byte)b, (byte)c, (byte)d);
	}

	/// <summary>Those of the last mesh that hang on a net.</summary>
	List<NetCorner> netted = [];

	/// <summary>Has loose cloth follow whatever it's closest to that does have bones, for when there's no better way to tell.</summary>
	static void Hang( Run<RageVertex> corners, List<int> loose )
	{
		var apart = loose.ToHashSet();
		var held = Enumerable.Range( 0, corners.Length ).Where( x => !apart.Contains( x ) ).ToArray();
		foreach ( var i in loose )
		{
			ref var own = ref corners[i];
			var (best, nearest) = (-1, float.MaxValue);
			foreach ( var other in held ) if ( (corners[other].Position - own.Position).LengthSquared is var away && away < nearest ) (best, nearest) = (other, away);
			if ( best < 0 ) { own.Weight0 = 255; continue; }
			ref var from = ref corners[best];
			(own.Bone0, own.Bone1, own.Bone2, own.Bone3) = (from.Bone0, from.Bone1, from.Bone2, from.Bone3);
			(own.Weight0, own.Weight1, own.Weight2, own.Weight3) = (from.Weight0, from.Weight1, from.Weight2, from.Weight3);
		}
	}

	static byte Bone( ushort[] palette, byte index, byte weight )
	{
		if ( weight == 0 ) return 0;
		var bone = palette.Length == 0 ? index : index < palette.Length ? palette[index] : throw new RageFormatException( $"vertex uses bone slot {index} of {palette.Length}" );
		return bone < 256 ? (byte)bone : throw new RageFormatException( $"vertex uses bone {bone}, only 256 can be skinned" );
	}

	static (byte, byte, byte, byte) Four( ReadOnlySpan<byte> v, int offset ) => (v[offset], v[offset + 1], v[offset + 2], v[offset + 3]);

	static int SizeOf( byte kind ) => kind switch { 2 => 16, 6 => 12, 10 or 16 => 8, _ => 4 };

	static RVec4 Element( ReadOnlySpan<byte> v, int offset, byte kind )
	{
		var s = v[offset..];
		static float F( ReadOnlySpan<byte> s, int i ) => BinaryPrimitives.ReadSingleLittleEndian( s[(i * 4)..] );
		static float H( ReadOnlySpan<byte> s, int i ) => (float)BinaryPrimitives.ReadHalfLittleEndian( s[(i * 2)..] );
		static float S( ReadOnlySpan<byte> s, int i ) => Math.Max( -1f, (sbyte)s[i] / 127f );
		return kind switch
		{
			2 => new( F( s, 0 ), F( s, 1 ), F( s, 2 ), F( s, 3 ) ),
			6 => new( F( s, 0 ), F( s, 1 ), F( s, 2 ), 0 ),
			10 => new( H( s, 0 ), H( s, 1 ), H( s, 2 ), H( s, 3 ) ),
			24 => Tenths( BinaryPrimitives.ReadUInt32LittleEndian( s ) ),
			16 => new( F( s, 0 ), F( s, 1 ), 0, 0 ),
			28 or 30 => new( s[0] / 255f, s[1] / 255f, s[2] / 255f, s[3] / 255f ),
			31 => new( S( s, 0 ), S( s, 1 ), S( s, 2 ), S( s, 3 ) ),
			34 => new( H( s, 0 ), H( s, 1 ), 0, 0 ),
			41 => new( F( s, 0 ), 0, 0, 0 ),
			_ => throw new RageFormatException( $"vertex element type {kind} isn't supported" )
		};
	}

	/// <summary>Three numbers from -1 to 1 in ten bits each, and which way round it goes in the last two.</summary>
	static RVec4 Tenths( uint x ) => new( (x & 1023) / 511.5f - 1, (x >> 10 & 1023) / 511.5f - 1, (x >> 20 & 1023) / 511.5f - 1, x >> 30 == 0 ? -1 : 1 );

	RageMaterial[] Materials( uint group, Dictionary<string, RageTexture> textures )
	{
		var dictionary = r.U32( group + 8, "embedded textures" );
		if ( dictionary != 0 )
			foreach ( var (name, texture) in Texture7Reader.ReadDictionary( r, dictionary ) ) textures[name] = texture;
		return [.. r.Array64( group + 0x10, "shaders", 4096 ).Select( x => x == 0 ? new RageMaterial() : enhanced ? EnhancedShader( x ) : Shader( x ) )];
	}

	/// <summary>
	/// The first edition lists what a surface has as so many values, each a texture or some vectors, then the vectors
	/// themselves, and then what each was called.
	/// </summary>
	RageMaterial Shader( uint p )
	{
		var material = new RageMaterial { Shader = Shaders7.NameOf( r.U32( p + 8, "shader name" ) ) };
		var order = 0f;
		var list = r.U32( p, "shader values" );
		uint count = r.U8( p + 0x10, "shader values" ), vectors = 0;
		if ( list != 0 )
		{
			for ( uint i = 0; i < count; i++ ) vectors += r.U8( list + i * 16, "shader value" );
			for ( uint i = 0; i < count; i++ )
			{
				var value = r.U32( list + i * 16 + 8, "shader value" );
				if ( value == 0 ) continue;
				var what = r.U32( list + count * 16 + vectors * 16 + i * 4, "shader parameter" );
				if ( r.U8( list + i * 16 ) == 0 ) Assign( material, what, Texture7Reader.ReadName( r, value ) );
				else if ( PaintNames.Contains( what ) ) Paint( material, r.F32( value ), r.F32( value + 4 ) );
				else if ( what == OrderName ) order = r.F32( value );
				else if ( Numbers.Contains( what ) ) Number( material, what, value );
			}
		}
		Shaders7.Classify( material, r.U8( p + 0x11, "draw bucket" ), order );
		return material;
	}

	/// <summary>
	/// The Enhanced edition has a list of what there is and where: which slot a texture is in, or which block of numbers a
	/// value is in and how far into it.
	/// </summary>
	RageMaterial EnhancedShader( uint p )
	{
		var material = new RageMaterial { Shader = red ? Shaders8.NameOf( r.U32( p, "shader name" ) ) : Shaders7.NameOf( r.U32( p, "shader name" ) ) };
		var order = 0f;
		uint blocks = r.U32( p + 8, "shader values" ), slots = r.U32( p + 0x10, "shader textures" ), list = r.U32( p + 0x20, "shader parameters" );
		if ( list != 0 )
		{
			uint blockCount = r.U8( list, "shader parameters" ), slotCount = r.U8( list + 1 ), count = r.U8( list + 4 );
			for ( uint i = 0; i < count; i++ )
			{
				uint what = r.U32( list + 8 + i * 8, "shader parameter" ), where = r.U32( list + 12 + i * 8, "shader parameter" );
				if ( (where & 3) == 0 )
				{
					var slot = where >> 2 & 0xFF;
					if ( slot < slotCount && slots != 0 && r.U32( slots + slot * 8, "shader texture" ) is var texture and not 0 )
					{
						if ( red ) AssignRed( material, what, Texture7Reader.ReadName( r, texture ) );
						else Assign( material, what, Texture7Reader.ReadName( r, texture ) );
					}
				}
				else if ( (where & 3) == 3 && (PaintNames.Contains( what ) || Numbers.Contains( what ) || what == OrderName) && (where >> 2 & 0x3F) is var block && block < blockCount && blocks != 0 && r.U32( blocks + block * 8, "shader values" ) is var values and not 0 )
				{
					values += where >> 8 & 0xFFF;
					if ( what == OrderName ) order = r.F32( values, "order" );
					else if ( Numbers.Contains( what ) ) Number( material, what, values );
					else Paint( material, r.F32( values, "paint" ), r.F32( values + 4, "paint" ) );
				}
			}
		}
		if ( red ) Shaders8.Classify( material, r.U8( p + 0x39, "draw bucket" ) );
		else Shaders7.Classify( material, r.U8( p + 0x39, "draw bucket" ), order );
		return material;
	}

	/// <summary>A colour of two stands for one of the car's own, and what follows says which.</summary>
	static void Paint( RageMaterial material, float first, float second ) { if ( first == 2 && second is 1 or 2 or 3 or 4 ) material.Paint = (int)second; }

	/// <summary>How bright something glows, and how big the furthest trees are, which the other edition calls something unknown.</summary>
	static readonly uint GlowName = RageHash.Of( "emissiveMultiplier" ), SizeName = RageHash.Of( "treeLod2Params" );
	const uint OtherSizeName = 0x744E7500;
	static readonly uint[] Numbers = [GlowName, SizeName, OtherSizeName, RedRepeats];
	void Number( RageMaterial material, uint what, uint at )
	{
		var value = r.F32( at, "shader value" );
		if ( !float.IsFinite( value ) || value < 0 ) return;
		if ( what == RedRepeats )
		{
			var all = r.Vec4( at );
			static float Sane( float x ) => float.IsFinite( x ) && x is > 0.01f and < 200 ? x : 1;
			if ( material.Layers is { Red: true } layers ) layers.Repeats = new( Sane( all.X ), Sane( all.Y ), Sane( all.Z ), Sane( all.W ) );
		}
		else if ( what == GlowName ) material.Glow = Math.Min( value, 64 );
		else if ( material.Shader == "trees_lod2" && r.F32( at + 4, "shader value" ) is > 0 and < 500 and var tall && value < 500 ) material.Stands = new( value, tall, 0 );
	}

	static readonly uint OrderName = RageHash.Of( "orderNumber" );
	// What the Enhanced edition calls this isn't known either
	static readonly uint[] PaintNames = [RageHash.Of( "matDiffuseColor" ), 0xC194EF36];
	static uint[] Hashes( params string[] names ) => [.. names.Select( RageHash.Of )];
	// By the first edition's names, then the other's
	static readonly uint[] DiffuseNames = Hashes( "DiffuseSampler", "DiffuseTex", "TextureSampler_layer0", "DiffuseTexture_layer0" );
	static readonly uint[] NormalNames = Hashes( "BumpSampler", "BumpTex", "BumpSampler_layer0", "BumpTexture_layer0" );
	static readonly uint[] SpecularNames = Hashes( "SpecSampler", "SpecularTex" );
	static readonly uint[] PictureNames = Hashes( "lookupSampler", "LookupTexture", "LookupSampler" );
	/// <summary>The ground's textures and bumps, by which of its four they are.</summary>
	static readonly Dictionary<uint, (int Layer, bool Bump)> LayerNames = Enumerable.Range( 0, 4 ).SelectMany( i => new[] { ($"TextureSampler_layer{i}", i, false), ($"DiffuseTexture_layer{i}", i, false), ($"BumpSampler_layer{i}", i, true), ($"BumpTexture_layer{i}", i, true) } ).ToDictionary( x => RageHash.Of( x.Item1 ), x => (x.Item2, x.Item3) );
	static readonly uint[] TintNames = Hashes( "TintPaletteSampler", "TintPaletteTex" );
	// What the other edition calls this isn't known, only what that comes to
	static readonly uint[] PaletteNames = [RageHash.Of( "TextureSamplerDiffPal" ), 0x340F6E97];

	static readonly uint[] RedColours = Hashes( "diffusetex", "diffusetexture_layer0", "lyr0diffusetex" ), RedBumps = Hashes( "bumptex", "bumptexture_layer0", "lyr0normaltex" ), RedSurfaces = Hashes( "speculartex", "materialmapatexture_layer0", "lyr0materialatex" );
	static readonly uint RedPalette = RageHash.Of( "albedopalettetex" ), RedTints = RageHash.Of( "tintpalettetex" ), RedOver = RageHash.Of( "lyr1diffusetex" ), RedMix = RageHash.Of( "controltexturetex" ), RedOverSurface = RageHash.Of( "lyr1materialatex" ), RedOverBump = RageHash.Of( "lyr1normaltex" );

	/// <summary>What its ground's textures and bumps are called isn't known, only what that comes to.</summary>
	static readonly Dictionary<uint, (int Layer, bool Bump)> RedLayers = new()
	{
		[0xCE7B968E] = (0, false), [0xD883AA9E] = (1, false), [0x32B9DF09] = (2, false), [0x3D10F3B7] = (3, false), [0x27DBD2BE] = (0, true), [0x7E1F7F44] = (1, true), [0x4C759BF1] = (2, true), [0xDE84C011] = (3, true)
	};
	const uint RedGroundColour = 0x3FB7964F, RedGroundMask = 0xC075F9B6, RedRepeats = 0xF6712B81;
	/// <summary>A river's pictures: how murky it is and what colour that is, and which way it flows.</summary>
	const uint RedMurk = 0x85261019, RedFlow = 0x8FC59620;

	/// <summary>The same for Red Dead Redemption 2.</summary>
	static void AssignRed( RageMaterial m, uint what, string texture )
	{
		if ( texture is null || texture.StartsWith( "givemechecker", StringComparison.OrdinalIgnoreCase ) ) return;
		if ( RedLayers.TryGetValue( what, out var layer ) )
		{
			m.Layers ??= new RageLayers { Red = true };
			(layer.Bump ? m.Layers.Bumps : m.Layers.Colours)[layer.Layer] = texture;
			if ( layer == (0, false) ) m.Diffuse = texture;
		}
		else if ( what == RedGroundColour ) (m.Layers ??= new RageLayers { Red = true }).Picture = texture;
		else if ( what == RedMurk ) m.Diffuse = texture;
		else if ( what is RedGroundMask or RedFlow ) return;
		else if ( what == RedPalette ) m.Palette = texture;
		else if ( what == RedTints ) m.Tints = texture;
		else if ( what == RedOver ) (m.Over ??= new()).Colour = texture;
		else if ( what == RedOverBump ) (m.Over ??= new()).Bump = texture;
		else if ( what == RedOverSurface ) (m.Over ??= new()).Surface = texture;
		else if ( what == RedMix ) (m.Over ??= new()).Mix = texture;
		else
		{
			var role = RedColours.Contains( what ) ? 'c' : RedBumps.Contains( what ) ? 'n' : RedSurfaces.Contains( what ) ? 's' : ' ';
			var called = Shaders8.RoleOf( texture );
			// What it's called wins, unless it's another layer's
			if ( called != ' ' && (role != ' ' || m.Shader.StartsWith( "ped_", StringComparison.Ordinal )) ) role = called;
			if ( role == 'c' ) m.Diffuse ??= texture;
			else if ( role == 'n' ) m.Normal ??= texture;
			else if ( role == 's' ) m.Specular ??= texture;
		}
	}

	static void Assign( RageMaterial m, uint what, string texture )
	{
		if ( texture is null || texture is "givemechecker" ) return;
		if ( m.Shader.StartsWith( "terrain_cb", StringComparison.Ordinal ) )
		{
			m.Layers ??= new RageLayers { ByPicture = m.Shader.Contains( "4lyr_cm", StringComparison.Ordinal ) };
			if ( LayerNames.TryGetValue( what, out var layer ) ) (layer.Bump ? m.Layers.Bumps : m.Layers.Colours)[layer.Layer] = texture;
			else if ( PictureNames.Contains( what ) ) m.Layers.Picture = texture;
		}
		if ( DiffuseNames.Contains( what ) ) m.Diffuse = texture;
		else if ( NormalNames.Contains( what ) ) m.Normal = texture;
		else if ( SpecularNames.Contains( what ) ) m.Specular = texture;
		else if ( PaletteNames.Contains( what ) ) m.Palette = texture;
		else if ( TintNames.Contains( what ) ) m.Tints = texture;
	}

	/// <summary>The lights that are part of a model. It's as good without, so whatever's wrong with them doesn't matter.</summary>
	/// <param name="list">Where it says where they are and how many.</param>
	void Lights( uint list, RageModel model )
	{
		const int most = 256, size = 168;
		if ( r.Available( list ) < 16 ) return;
		var (first, count) = (r.U32( list, "lights" ), (int)r.U16( list + 8, "light count" ));
		if ( first == 0 || count is 0 or > most || !RageResource.IsPointer( first ) || r.Available( first ) < count * size ) return;
		(RVec3 Position, RQuat Rotation)[] pose = null;
		for ( var i = 0; i < count; i++ )
		{
			if ( RageLight.Read7( r, first + (uint)(i * size) ) is not { } light ) continue;
			var bone = light.Bone == 0 || model.Skeleton is null ? -1 : model.Skeleton.IndexOfId( light.Bone );
			if ( bone >= 0 ) { var (position, rotation) = (pose ??= model.Skeleton.BindPose())[bone]; light = light with { Position = position + rotation.Rotate( light.Position ), Direction = rotation.Rotate( light.Direction ) }; }
			model.Lights.Add( light );
		}
	}
}
