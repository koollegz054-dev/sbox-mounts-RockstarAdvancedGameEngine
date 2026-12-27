using System.Runtime.InteropServices;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;

namespace RageMounts.Mounting;

/// <summary>A corner of something that never moves by itself. Leaves out what only bones need.</summary>
[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal struct WorldVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.Color] public Color32 Color;
}

/// <summary>A corner of RDR1's ground, which has a second set of texture coordinates.</summary>
[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal struct WorldGroundVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 TexCoord2;
	[VertexLayout.Color] public Color32 Color;
}

/// <summary>What to read for a map: one of its models, or one of its plants.</summary>
/// <param name="Reach">The furthest it's ever seen from, in metres.</param>
internal sealed record WorldOrder( int Number, string Name, WorldFile File, float Reach, bool Plant );

/// <summary>A texture on the map, for as long as something uses it.</summary>
internal sealed class WorldTexture( string key, RageTexture texture )
{
	public string Key => key;
	public PreparedTexture Prepared { get; } = new( texture );
	public long Bytes { get; } = texture.Borrowed ? texture.Size : texture.Data?.Length ?? 0;
	public int Users;
}

/// <summary>One of a map's models: first read and converted, and then on the graphics card.</summary>
internal sealed class WorldModel( WorldOrder order )
{
	/// <summary>Everything in it that's drawn with one material, in one level of detail.</summary>
	internal sealed class Part
	{
		public bool Clear, Ground;
		public int Material, Lod;
		public List<WorldVertex> Corners { get; } = [];
		public List<WorldGroundVertex> GroundCorners { get; } = [];
		public List<int> Indices { get; } = [];
		public BBox Bounds;
		public int Count => Corners.Count + GroundCorners.Count;

		/// <summary>Ones that have been used, whose lists already have room.</summary>
		static readonly System.Collections.Concurrent.ConcurrentBag<Part> spare = [];
		const int MostSpare = 48, BiggestKept = 12_000;

		public static Part Take() => spare.TryTake( out var part ) ? part : new();
		public void Return()
		{
			if ( spare.Count >= MostSpare || Corners.Capacity > BiggestKept || GroundCorners.Capacity > BiggestKept || Indices.Capacity > BiggestKept * 3 ) return;
			Corners.Clear();
			GroundCorners.Clear();
			Indices.Clear();
			spare.Add( this );
		}
		public static void DropSpare() => spare.Clear();
	}

	/// <summary>Gives back the lists of what it's shaped like, once s&amp;box has them.</summary>
	public void ReturnParts()
	{
		foreach ( var part in Parts ) part.Return();
		Parts = [];
	}

	public WorldOrder Order => order;
	public List<WorldTexture> Textures { get; } = [];
	public List<PreparedMaterial> Materials { get; } = [];
	public List<Part> Parts { get; set; } = [];
	/// <summary>Metres at which each of its simpler versions takes over.</summary>
	public List<float> Switches { get; } = [];
	/// <summary>How big it is, in metres from its own origin's side of things.</summary>
	public float Radius;
	/// <summary>Memory it takes on the graphics card, without the textures.</summary>
	public long Bytes;

	/// <summary>
	/// What's solid or has holes, and what's see-through, if there's any of either. They're apart because s&amp;box can leave
	/// what's hidden behind something to the graphics card, but only for models with nothing see-through in them.
	/// </summary>
	public Model Solid, Clear;
	public List<PreparedMaterial> Holds { get; } = [];
}

/// <summary>
/// Everything of a map that's in memory at the moment. Models share textures and materials, and each goes from the graphics
/// card with the last model that uses it.
/// </summary>
internal sealed class WorldStore( RageGameMount mount )
{
	/// <summary>Decoded textures to keep for the next model that needs the same file.</summary>
	const long MostDecoded = 48 << 20;
	const long CornerBytes = 52, GroundCornerBytes = 60;
	/// <summary>Frames to wait before freeing something that may still be being drawn.</summary>
	const int Lag = 4;

	/// <summary>A texture file that's open, for as long as the models being read may need more from it.</summary>
	sealed class Opened
	{
		public RageResource Resource;
		public Dictionary<string, RageTexture> Textures;
		public LinkedListNode<string> Used;
		public bool Closed;
		public long Bytes;
	}

	readonly object gate = new();
	readonly Dictionary<string, WorldTexture> textures = [];
	/// <summary>The names in each texture file that's been opened, so it needn't be again just to see what's in it.</summary>
	readonly Dictionary<string, HashSet<string>> contents = [];
	readonly Dictionary<string, Opened> opened = [];
	readonly LinkedList<string> order = new();
	long decoded;

	// Only touched by the main thread
	readonly Dictionary<PreparedMaterial, (Material Material, int Users)> materials = [];
	readonly Queue<(int Frame, IDisposable Texture, Material Material)> leaving = new();
	int frame;

	long textureBytes;

	/// <summary>Bytes on the graphics card.</summary>
	public long TextureBytes { get { lock ( gate ) return textureBytes; } }
	public long ModelBytes { get; private set; }
	public int TextureCount { get { lock ( gate ) return textures.Count; } }

	/// <summary>
	/// Reads models that are in the same file, and hands their textures to the graphics card. Safe on any thread, but not on
	/// the main one: there s&amp;box waits for each texture to arrive, and from anywhere else it sends them along with the
	/// next frame.
	/// </summary>
	/// <param name="done">Gets each as soon as it's ready. What didn't read is left out.</param>
	public void Read( RageFile file, List<WorldOrder> wanted, Action<WorldModel> done )
	{
		mount.Try( file.Name, () =>
		{
			using var resource = file.OpenResource();
			if ( file.Extension is ".wdd" or ".wvd" )
			{
				var hashes = wanted.Where( x => x.File.Hash != 0 ).Select( x => x.File.Hash ).ToHashSet();
				var found = DrawableReader.ReadEach( resource, mount.Game, file.Stem, mount.Warn, hashes.Count == wanted.Count ? hashes : null );
				if ( hashes.Count == wanted.Count )
				{
					// Whoever's waiting for one of them needn't wait for the rest
					foreach ( var (hash, model) in found )
						foreach ( var one in wanted ) if ( one.File.Hash == hash && hashes.Remove( hash ) ) Add( one, [model] );
					return true;
				}
				var all = found.ToList();
				foreach ( var one in wanted )
					// The simplest version of a place is alone in its file, under a name of its own. If it's in parts, it's all of them.
					Add( one, one.File.Hash == 0 ? [.. all.Select( x => x.Model )] : [.. all.Where( x => x.Hash == one.File.Hash ).Take( 1 ).Select( x => x.Model )] );
			}
			else
				foreach ( var one in wanted )
					Add( one, [file.Extension == ".wft" ? DrawableReader.ReadFragment( resource, mount.Game, one.Name ) : DrawableReader.ReadDrawable( resource, mount.Game, one.Name )] );
			return true;
		} );

		void Add( WorldOrder one, List<RageModel> parts )
		{
			if ( parts.Count == 0 || mount.Try( one.Name, () => Convert( one, parts ) ) is not { } made ) return;
			mount.Try( one.Name, () => { foreach ( var texture in made.Textures ) Upload( texture ); return true; } );
			done( made );
		}
	}

	/// <summary>Puts a texture on the graphics card if it isn't there yet.</summary>
	bool Upload( WorldTexture texture )
	{
		// Two models that are being read can share it
		lock ( texture )
		{
			if ( texture.Prepared.Source.Uploaded is not null || mount.Upload( texture.Prepared ) is null ) return false;
			lock ( gate ) textureBytes += texture.Bytes;
			return true;
		}
	}

	WorldModel Convert( WorldOrder one, List<RageModel> parts )
	{
		var result = new WorldModel( one );
		foreach ( var part in parts )
		{
			// A version for further away than it's ever seen from is only in the way
			var last = part.LodDistances.FindIndex( x => x >= one.Reach );
			if ( last >= 0 && last + 1 < part.Lods.Count ) part.Lods.RemoveRange( last + 1, part.Lods.Count - last - 1 );
			while ( part.Lods.Count > 1 && part.Lods[^1].Count == 0 ) part.Lods.RemoveAt( part.Lods.Count - 1 );
			if ( one.Plant && PlantThinner.Thin( part, 0.35f ) is { } some )
			{
				part.Lods = [part.Lods[0], some];
				if ( PlantThinner.Thin( part, 0.14f ) is { } few ) part.Lods.Add( few );
			}
		}

		var bounds = default( BBox );
		try
		{
			ModelFactory.Prepare( mount, one.Name, parts, parts.Count == 1 ? parts[0].Skeleton : null, one.File.Textures, Outline.None, find: ( name, model, mask ) => Find( name, model, one.File, mask, result.Textures ), take: Take );
		}
		catch { result.ReturnParts(); Abandon( result ); throw; }
		if ( result.Parts.Count == 0 ) { Abandon( result ); return null; }

		void Take( RageMesh mesh, RageMaterial from, int number, int lod, PreparedModel ready )
		{
			// Its materials are all there by the time its meshes come
			for ( var i = result.Materials.Count; i < ready.Materials.Count; i++ ) result.Materials.Add( ready.Materials[i] );
			var material = number < 0 ? null : result.Materials[number];
			// As few separate things to draw as possible
			var part = result.Parts.Find( x => x.Material == number && x.Lod == lod );
			var isNew = part is null;
			if ( isNew )
			{
				part = WorldModel.Part.Take();
				(part.Clear, part.Material, part.Lod, part.Ground) = (material is { Transparent: true } or { Water: true }, number, lod, material?.Ground is not null);
				result.Parts.Add( part );
			}
			var start = part.Count;
			var reader = new CornerReader( mount.Axes, mesh, from, ready.Bind );
			if ( part.Ground ) part.GroundCorners.EnsureCapacity( start + mesh.Vertices.Length ); else part.Corners.EnsureCapacity( start + mesh.Vertices.Length );
			for ( var i = 0; i < mesh.Vertices.Length; i++ )
			{
				var v = reader.Read( i );
				if ( part.Ground ) part.GroundCorners.Add( new WorldGroundVertex { Position = v.Position, Normal = v.Normal, Tangent = v.Tangent, TexCoord = v.TexCoord, TexCoord2 = v.TexCoord2, Color = v.Color } );
				else part.Corners.Add( new WorldVertex { Position = v.Position, Normal = v.Normal, Tangent = v.Tangent, TexCoord = v.TexCoord, Color = v.Color } );
			}
			part.Indices.EnsureCapacity( part.Indices.Count + mesh.Indices.Length );
			foreach ( var index in mesh.Indices ) part.Indices.Add( start + index );
			part.Bounds = isNew ? reader.Bounds : part.Bounds.AddBBox( reader.Bounds );
			bounds = result.Parts.Count == 1 && isNew ? reader.Bounds : bounds.AddBBox( reader.Bounds );
		}

		result.Radius = bounds.Size.Length / 2 / RageAxes.InchesPerMetre;
		var levels = result.Parts.Max( x => x.Lod );
		for ( var i = 0; i < levels; i++ )
			result.Switches.Add( one.Plant ? Math.Clamp( result.Radius * 11, 18, 70 ) * (i == 0 ? 1 : 3) : parts[0].LodDistances.ElementAtOrDefault( i ) is > 0 and var distance ? distance : 9999 );
		result.Bytes = result.Parts.Sum( x => x.Corners.Count * CornerBytes + x.GroundCorners.Count * GroundCornerBytes + x.Indices.Count * 4L );
		return result;
	}

	/// <summary>Finds a texture, without opening its file if it's on the graphics card already.</summary>
	PreparedTexture Find( string name, RageModel model, WorldFile file, RVec3? mask, List<WorldTexture> uses )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var own = model.Textures.GetValueOrDefault( name );
		var from = own is not null ? file.File : file.Textures.FirstOrDefault( x => Names( x ).Contains( name ) );
		if ( from is null ) { mount.Missing( name, model.Name ); return null; }
		var key = mask is { } m ? $"{from.Source}|{name.ToLowerInvariant()}|{m.X:0.0},{m.Y:0.0},{m.Z:0.0}" : $"{from.Source}|{name.ToLowerInvariant()}";
		lock ( gate ) if ( textures.TryGetValue( key, out var known ) ) return Use( known );

		RageTexture made = null;
		if ( own is not null )
		{
			// The one in the model stays as it is, as this one lets go of its pixels once they're on the graphics card
			if ( own.Data is not null ) made = mask is { } channels ? TextureMask.Extract( own, channels, own.Data ) : own.Borrow( own.Data );
		}
		else Open( from, ( resource, list ) =>
		{
			if ( list.GetValueOrDefault( name ) is not { } found ) return;
			var pixels = resource.Slice( found.Pointer, found.Size, "texture data" );
			made = mask is { } channels ? TextureMask.Extract( found, channels, pixels.ToArray() ) : found.Borrow( pixels );
		} );
		if ( made is null ) return null;
		lock ( gate )
		{
			if ( !textures.TryGetValue( key, out var other ) ) textures[key] = other = new WorldTexture( key, made );
			// Somebody else was quicker
			else if ( made.Borrowed ) RagePool.Return( made.Data );
			return Use( other );
		}

		PreparedTexture Use( WorldTexture texture )
		{
			if ( !uses.Contains( texture ) ) { uses.Add( texture ); texture.Users++; }
			return texture.Prepared;
		}
	}

	HashSet<string> Names( RageFile file )
	{
		lock ( gate ) if ( contents.TryGetValue( file.Source, out var known ) ) return known;
		HashSet<string> names = [];
		Open( file, ( _, list ) => names = list.Keys.ToHashSet( StringComparer.OrdinalIgnoreCase ) );
		lock ( gate ) return contents[file.Source] = names;
	}

	/// <summary>Looks at a texture file, which stays open for a while in case the next model needs it too.</summary>
	void Open( RageFile file, Action<RageResource, Dictionary<string, RageTexture>> look )
	{
		Opened entry;
		lock ( gate )
		{
			if ( opened.TryGetValue( file.Source, out entry ) ) { order.Remove( entry.Used ); order.AddFirst( entry.Used ); }
			else opened[file.Source] = entry = new Opened { Used = order.AddFirst( file.Source ) };
		}
		// Models being read side by side often need the same file. The first opens it and the others wait for that.
		lock ( entry )
		{
			if ( entry.Resource is null && entry.Textures is null )
			{
				entry.Resource = mount.Try( file.Name, file.OpenResource );
				entry.Textures = entry.Resource is null ? [] : mount.Try( file.Name, () => mount.ListTextures( file, entry.Resource, copy: false ), [] );
				entry.Bytes = entry.Resource?.Size ?? 0;
				lock ( gate ) if ( !entry.Closed ) decoded += entry.Bytes;
			}
			if ( entry.Resource is not null ) mount.Try( file.Name, () => { look( entry.Resource, entry.Textures ); return true; } );
			// It was let go of while this was waiting
			if ( entry.Closed ) Shut( entry );
		}
		List<Opened> old = null;
		lock ( gate )
			while ( decoded > MostDecoded && order.Count > 1 && opened[order.Last.Value] is var oldest && oldest != entry )
			{
				opened.Remove( order.Last.Value );
				order.RemoveLast();
				decoded -= oldest.Bytes;
				oldest.Closed = true;
				(old ??= []).Add( oldest );
			}
		foreach ( var one in old ?? [] ) lock ( one ) Shut( one );
	}

	/// <summary>Gives back an open file's memory. The next to need it opens it again.</summary>
	static void Shut( Opened entry )
	{
		entry.Resource?.Dispose();
		(entry.Resource, entry.Textures) = (null, null);
	}

	/// <summary>
	/// Hands a model to the graphics card a bit at a time, so it can be spread over several frames. Main thread only. Gives
	/// how many bytes each step moved.
	/// </summary>
	/// <param name="toSwitch">Turns metres into what s&amp;box goes by when it picks one of the simpler versions.</param>
	public IEnumerable<long> Build( WorldModel model, Func<float, float> toSwitch )
	{
		foreach ( var texture in model.Textures )
		{
			// Only what didn't work out while it was being read
			if ( Upload( texture ) ) yield return texture.Bytes;
		}
		var made = new Dictionary<int, Material>();
		foreach ( var part in model.Parts )
		{
			if ( part.Material < 0 || made.ContainsKey( part.Material ) ) continue;
			made[part.Material] = Hold( model, model.Materials[part.Material] );
			yield return 0;
		}
		var levels = model.Switches.Count + 1;
		foreach ( var clear in new[] { false, true } )
		{
			var builder = Model.Builder.WithName( $"{mount.Ident}/world/{model.Order.Name}{(clear ? "_clear" : "")}.vmdl" );
			var any = false;
			foreach ( var part in model.Parts.Where( x => x.Clear == clear ) )
			{
				var mesh = new Mesh( part.Material < 0 ? ModelFactory.Template( false, false ) : made[part.Material] ) { Bounds = part.Bounds };
				if ( part.Ground ) mesh.CreateVertexBuffer( part.GroundCorners.Count, part.GroundCorners );
				else mesh.CreateVertexBuffer( part.Corners.Count, part.Corners );
				mesh.CreateIndexBuffer( part.Indices.Count, part.Indices );
				builder.AddMesh( mesh, part.Lod );
				any = true;
				yield return 0;
			}
			if ( !any ) continue;
			// Zero turns a level off
			for ( var i = 1; i < 8; i++ ) builder.WithLodDistance( i, i < levels ? toSwitch( model.Switches[i - 1] ) : 0 );
			var built = builder.Create();
			ModelFactory.Hold( built, [.. made.Values] );
			if ( clear ) model.Clear = built; else model.Solid = built;
			yield return model.Bytes;
		}
		// s&box has its own copy of its shape now
		model.ReturnParts();
		ModelBytes += model.Bytes;
	}

	Material Hold( WorldModel model, PreparedMaterial source )
	{
		var (material, users) = materials.GetValueOrDefault( source );
		material ??= PreparedModel.Create( mount, source, null, settles: true );
		materials[source] = (material, users + 1);
		model.Holds.Add( source );
		return material;
	}

	/// <summary>Changes a number in all of a model's materials. Main thread only.</summary>
	public void Set( WorldModel model, string name, float value )
	{
		foreach ( var held in model.Holds ) materials.GetValueOrDefault( held ).Material?.Set( name, value );
	}

	/// <summary>Lets go of a model that's no longer drawn anywhere. Main thread only.</summary>
	public void Release( WorldModel model )
	{
		if ( model.Solid is not null || model.Clear is not null ) ModelBytes -= model.Bytes;
		(model.Solid, model.Clear) = (null, null);
		model.ReturnParts();
		foreach ( var held in model.Holds )
		{
			var (material, users) = materials.GetValueOrDefault( held );
			if ( users > 1 ) { materials[held] = (material, users - 1); continue; }
			materials.Remove( held );
			if ( material is not null ) leaving.Enqueue( (frame, null, material) );
		}
		model.Holds.Clear();
		Abandon( model );
	}

	/// <summary>Lets go of the textures of a model that was read but never built. They're only freed by the main thread.</summary>
	public void Abandon( WorldModel model )
	{
		lock ( gate )
			foreach ( var texture in model.Textures )
			{
				if ( --texture.Users > 0 ) continue;
				textures.Remove( texture.Key );
				unused.Add( texture );
			}
		model.Textures.Clear();
	}
	readonly List<WorldTexture> unused = [];

	/// <summary>Frees what nothing has drawn for a few frames. Main thread only, once a frame.</summary>
	public void Clean( bool now = false )
	{
		frame++;
		lock ( gate )
		{
			foreach ( var texture in unused )
				if ( texture.Prepared.Source is { Uploaded: Texture made } ) { leaving.Enqueue( (frame, made, null) ); textureBytes -= texture.Bytes; }
				else if ( texture.Prepared.Source is { Borrowed: true, Data: { } block } never ) { RagePool.Return( block ); never.Data = null; }
			unused.Clear();
		}
		while ( leaving.TryPeek( out var next ) && (now || frame - next.Frame > Lag) )
		{
			leaving.Dequeue();
			next.Texture?.Dispose();
			next.Material?.ReleaseCopy();
		}
	}

	/// <summary>Lets go of everything that's only kept in case it's needed again.</summary>
	public void Forget()
	{
		List<Opened> all;
		lock ( gate )
		{
			all = [.. opened.Values];
			foreach ( var one in all ) one.Closed = true;
			opened.Clear();
			order.Clear();
			decoded = 0;
		}
		foreach ( var one in all ) lock ( one ) Shut( one );
		WorldModel.Part.DropSpare();
		RagePool.Clear();
	}
}
