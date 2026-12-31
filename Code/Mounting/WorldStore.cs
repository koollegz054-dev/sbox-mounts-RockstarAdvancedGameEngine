using System.Runtime.InteropServices;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;

namespace RageMounts.Mounting;

/// <summary>
/// Which way a corner faces and which way its texture runs there, in four bytes instead of 28. s&amp;box's own models have it like
/// this, and it goes by how many bytes there are which of the two it is. Half of what a map takes up on the graphics card
/// used to be these.
/// </summary>
internal static class CornerFrame
{
	/// <summary>Has to be the same as in the engine's shaders (encoding.slangh and math.slangh).</summary>
	static (Vector3, Vector3) Around( Vector3 n )
	{
		var s = n.z >= 0 ? 1f : -1f;
		var a = -1 / (s + n.z);
		var b = n.x * n.y * a;
		return (new( 1 + s * n.x * n.x * a, s * b, -s * n.x ), new( b, s + n.y * n.y * a, -n.y ));
	}

	static Vector3 Unfold( int x, int y )
	{
		float a = x / 255f * 2 - 1, b = y / 255f * 2 - 1;
		var up = 1 - MathF.Abs( a ) - MathF.Abs( b );
		var fold = Math.Clamp( -up, 0, 1 );
		return new Vector3( a + (a >= 0 ? -fold : fold), b + (b >= 0 ? -fold : fold), up ).Normal;
	}

	public static Color32 Pack( Vector3 normal, Vector4 tangent )
	{
		normal = normal.Normal;
		var sum = MathF.Abs( normal.x ) + MathF.Abs( normal.y ) + MathF.Abs( normal.z );
		if ( !(sum > 0.0001f) ) (normal, sum) = (new( 0, 0, 1 ), 1);
		float x = normal.x / sum, y = normal.y / sum;
		if ( normal.z < 0 ) (x, y) = ((1 - MathF.Abs( y )) * (x >= 0 ? 1 : -1), (1 - MathF.Abs( x )) * (y >= 0 ? 1 : -1));
		(x, y) = ((x * 0.5f + 0.5f) * 255, (y * 0.5f + 0.5f) * 255);
		// Whichever of the four around it comes out closest
		int left = Math.Clamp( (int)x, 0, 254 ), top = Math.Clamp( (int)y, 0, 254 ), across = left, down = top;
		var most = float.MinValue;
		for ( var i = 0; i < 4; i++ )
			if ( Vector3.Dot( Unfold( left + (i & 1), top + (i >> 1) ), normal ) is var close && close > most ) (most, across, down) = (close, left + (i & 1), top + (i >> 1));
		var (first, second) = Around( Unfold( across, down ) );
		var along = new Vector3( tangent.x, tangent.y, tangent.z );
		float p = Vector3.Dot( along, first ), q = Vector3.Dot( along, second );
		var share = p / MathF.Max( 0.000001f, MathF.Abs( p ) + MathF.Abs( q ) );
		var side = q >= 0 ? 1 : -1;
		return new Color32( (byte)across, (byte)down, (byte)Math.Clamp( MathF.Round( (-side * 0.25f * share + 0.5f + side * 0.25f) * 255 ), 0, 255 ), tangent.w < 0 ? (byte)0 : (byte)255 );
	}

	/// <summary>What the shaders make of it.</summary>
	public static (Vector3 Normal, Vector4 Tangent) Unpack( Color32 frame )
	{
		var normal = Unfold( frame.r, frame.g );
		var (first, second) = Around( normal );
		var place = frame.b / 255f;
		float side = MathF.Sign( place - 0.5f ), x = -side * 4 * place + 1 + side * 2, y = side * (1 - MathF.Abs( x ));
		var along = (first * x + second * y).Normal;
		return (normal, new( along.x, along.y, along.z, frame.a > 85 ? 1 : -1 ));
	}
}

/// <summary>A corner of something that never moves by itself. Leaves out what only bones need.</summary>
[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal struct WorldVertex
{
	public const int Bytes = 28;
	[VertexLayout.Position] public Vector3 Position;
	/// <summary>See <see cref="CornerFrame"/>.</summary>
	[VertexLayout.Normal] public Color32 Frame;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.Color] public Color32 Color;
}

/// <summary>A corner of RDR1's or GTA V's ground, which has a second set of texture coordinates.</summary>
[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal struct WorldGroundVertex
{
	public const int Bytes = 36;
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Color32 Frame;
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

		/// <summary>Ones that have been used, whose lists already have room, and how many corners' worth they hold.</summary>
		static readonly List<Part> spare = [];
		static int held;
		const int MostHeld = 500_000;
		int Room => Corners.Capacity + GroundCorners.Capacity;

		/// <param name="corners">How many it'll get at least. Lists that have to grow leave their old memory lying around.</param>
		public static Part Take( int corners )
		{
			lock ( spare )
			{
				Part best = null;
				foreach ( var one in spare )
					if ( best is null || (one.Room >= corners ? best.Room < corners || one.Room < best.Room : one.Room > best.Room) ) best = one;
				if ( best is null ) return new();
				spare.Remove( best );
				held -= best.Room;
				return best;
			}
		}
		public void Return()
		{
			Corners.Clear();
			GroundCorners.Clear();
			Indices.Clear();
			lock ( spare )
			{
				if ( held + Room > MostHeld ) return;
				spare.Add( this );
				held += Room;
			}
		}
		public static void DropSpare() { lock ( spare ) { spare.Clear(); held = 0; } }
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
	/// <summary>What contains it, in s&amp;box's space and from its own origin.</summary>
	public BBox Box;
	/// <summary>The lights that are part of it.</summary>
	public List<RageLight> Lights { get; } = [];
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
	readonly Dictionary<string, PictureIndex> contents = [];

	sealed class PictureIndex
	{
		internal readonly Dictionary<string, long> Areas = new( StringComparer.OrdinalIgnoreCase );
		Dictionary<uint, string> aliases;
		internal bool Numbered;

		// Only index hashes for dictionaries that actually receive a hashed lookup.
		internal string Resolve( string name, bool frontier )
		{
			if ( !frontier || Areas.ContainsKey( name ) ) return name;
			if ( name.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) && uint.TryParse( name.AsSpan( 2 ), System.Globalization.NumberStyles.HexNumber, null, out var hash ) )
			{
				lock ( this )
				{
					if ( aliases is null )
					{
						aliases = [];
						foreach ( var key in Areas.Keys ) aliases.TryAdd( RageHash.Of( key ), key );
					}
					return aliases.GetValueOrDefault( hash, name );
				}
			}
			return Numbered ? $"0x{RageHash.Of( name ):x8}" : name;
		}
	}
	readonly Dictionary<string, (RageFile Fine, RageFile[] Other)> pictures = new( StringComparer.OrdinalIgnoreCase );

	(RageFile Fine, RageFile[] Other) Pictures( string name )
	{
		lock ( gate ) if ( pictures.TryGetValue( name, out var cached ) ) return cached;
		var found = mount.PicturesOf( name );
		lock ( gate ) return pictures[name] = found;
	}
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
			if ( file.Extension is ".wdd" or ".wvd" or ".ydd" )
			{
				var hashes = wanted.Where( x => x.File.Hash != 0 ).Select( x => x.File.Hash ).ToHashSet();
				// The same one in other colours. Colouring it changes it, so it has to be read again for each.
				if ( hashes.Count < wanted.Count && wanted.All( x => x.File.Hash != 0 ) )
				{
					var again = wanted.GroupBy( x => x.File.Hash ).SelectMany( x => x.Skip( 1 ) ).ToList();
					Read( file, again, done );
					wanted = [.. wanted.Except( again )];
				}
				var found = DrawableReader.ReadEach( resource, mount.Game, file.Stem, mount.Warn, hashes.Count == wanted.Count ? hashes : null );
				if ( hashes.Count == wanted.Count )
				{
					// Whoever's waiting for one of them needn't wait for the rest
					foreach ( var (hash, model) in found )
					{
						foreach ( var one in wanted ) if ( one.File.Hash == hash && hashes.Remove( hash ) ) Add( one, [model] );
						GiveBack( model );
					}
					return true;
				}
				var all = found.ToList();
				foreach ( var one in wanted )
					// The simplest version of a place is alone in its file, under a name of its own. If it's in parts, it's all of them.
					Add( one, one.File.Hash == 0 ? [.. all.Select( x => x.Model )] : [.. all.Where( x => x.Hash == one.File.Hash ).Take( 1 ).Select( x => x.Model )] );
				foreach ( var (_, model) in all ) GiveBack( model );
			}
			else
				foreach ( var one in wanted )
				{
					var model = file.Extension is ".wft" or ".yft" ? DrawableReader.ReadFragment( resource, mount.Game, one.Name ) : DrawableReader.ReadDrawable( resource, mount.Game, one.Name );
					Add( one, [model] );
					GiveBack( model );
				}
			return true;
		} );

		void Add( WorldOrder one, List<RageModel> parts )
		{
			if ( parts.Count == 0 || mount.Try( one.Name, () => Convert( one, parts ) ) is not { } made ) return;
			mount.Try( one.Name, () =>
			{
				foreach ( var texture in made.Textures ) Upload( texture );
				// GTA V gives some a colour of their own first, and those aren't among them
				if ( mount.Game == RageGame.GtaV ) foreach ( var material in made.Materials ) mount.Upload( material.Color );
				return true;
			} );
			done( made );
		}

		// By now it's all in the shape s&box wants, and the next one can have the memory
		static void GiveBack( RageModel model )
		{
			foreach ( var mesh in model.Lods.SelectMany( x => x ) ) { mesh.Vertices.Return(); mesh.Indices.Return(); }
			foreach ( var texture in model.Textures.Values ) if ( texture.Lent ) texture.Drop();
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
		result.Lights.AddRange( one.File.Lights );
		foreach ( var part in parts )
		{
			result.Lights.AddRange( part.Lights );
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
			ModelFactory.Prepare( mount, one.Name, parts, parts.Count == 1 ? parts[0].Skeleton : null, one.File.Textures, Outline.None, find: ( name, model, mask ) => Find( name, model, one.File, mask, result.Textures ), take: Take, tint: one.File.Tint );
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
				part = WorldModel.Part.Take( mesh.Vertices.Length );
				(part.Clear, part.Material, part.Lod, part.Ground) = (material is { Transparent: true } or { Water: true }, number, lod, material is { Ground: not null } or { Layers: not null });
				result.Parts.Add( part );
			}
			var start = part.Count;
			var reader = new CornerReader( mount.Axes, mesh, from, ready.Bind );
			if ( part.Ground ) part.GroundCorners.EnsureCapacity( start + mesh.Vertices.Length ); else part.Corners.EnsureCapacity( start + mesh.Vertices.Length );
			for ( var i = 0; i < mesh.Vertices.Length; i++ )
			{
				var v = reader.Read( i );
				if ( part.Ground ) part.GroundCorners.Add( new WorldGroundVertex { Position = v.Position, Frame = CornerFrame.Pack( v.Normal, v.Tangent ), TexCoord = v.TexCoord, TexCoord2 = v.TexCoord2, Color = v.Color } );
				else part.Corners.Add( new WorldVertex { Position = v.Position, Frame = CornerFrame.Pack( v.Normal, v.Tangent ), TexCoord = v.TexCoord, Color = v.Color } );
			}
			part.Indices.EnsureCapacity( part.Indices.Count + mesh.Indices.Length );
			foreach ( var index in mesh.Indices ) part.Indices.Add( start + index );
			part.Bounds = isNew ? reader.Bounds : part.Bounds.AddBBox( reader.Bounds );
			bounds = result.Parts.Count == 1 && isNew ? reader.Bounds : bounds.AddBBox( reader.Bounds );
		}

		result.Box = bounds;
		result.Radius = bounds.Size.Length / 2 / RageAxes.InchesPerMetre;
		var levels = result.Parts.Max( x => x.Lod );
		for ( var i = 0; i < levels; i++ )
		{
			var at = one.Plant ? Math.Clamp( result.Radius * 11, 18, 70 ) * (i == 0 ? 1 : 3)
				: parts[0].LodDistances.ElementAtOrDefault( i ) is > 0 and var distance ? distance : 9999;
			if ( mount.Game == RageGame.Rdr2 && !one.Plant )
			{
				// This is the drawable's own switch, separate from its map parent.
				var near = Math.Clamp( result.Radius * 1.25f + 10, 14, 80 );
				at = Math.Max( at, i == 0 ? near : result.Switches[i - 1] + 1 );
			}
			result.Switches.Add( at );
		}
		result.Bytes = result.Parts.Sum( x => x.Corners.Count * (long)WorldVertex.Bytes + x.GroundCorners.Count * (long)WorldGroundVertex.Bytes + x.Indices.Count * 4L );
		return result;
	}

	/// <summary>Finds a texture, without opening its file if it's on the graphics card already.</summary>
	PreparedTexture Find( string name, RageModel model, WorldFile file, RVec3? mask, List<WorldTexture> uses )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var own = model.Textures.GetValueOrDefault( name );
		RageFile from = own?.Data is not null ? file.File : null;
		long area = from is null ? 0 : own.Area;
		var compare = mount.Game is RageGame.Rdr1 or RageGame.Rdr2;
		var size = RageTexture.Most > 0 ? $"|{RageTexture.Most}" : "";
		var suffix = mask is { } m ? $"|{name.ToLowerInvariant()}{size}|{m.X:0.0},{m.Y:0.0},{m.Z:0.0}" : $"|{name.ToLowerInvariant()}{size}";
		// A dedicated +hi dictionary can answer the request on its own. Read it while
		// it's hot instead of evicting it by opening the whole chain of parent dictionaries.
		RageFile[] extra = [];
		if ( mount.Game == RageGame.Rdr2 )
		{
			var direct = Pictures( name );
			if ( direct.Fine is { } fine && AreaOf( fine ) > area && ReadFrom( fine ) is { } high ) return high;
			extra = direct.Other;
		}
		if ( compare || from is null )
			foreach ( var dictionary in file.Textures )
			{
				Consider( dictionary );
				if ( !compare && from is not null ) break;
			}
		foreach ( var dictionary in extra ) Consider( dictionary );

		long AreaOf( RageFile dictionary )
		{
			var index = Sizes( dictionary );
			return index.Areas.GetValueOrDefault( index.Resolve( name, mount.Game == RageGame.Rdr2 ) );
		}

		void Consider( RageFile dictionary )
		{
			if ( dictionary.Source == from?.Source ) return;
			var pixels = AreaOf( dictionary );
			if ( pixels > area ) (from, area) = (dictionary, pixels);
		}

		if ( from is null ) { mount.Missing( name, model.Name ); return null; }
		if ( ReadFrom( from ) is { } first ) return first;
		// A split dictionary may have a valid header but an unavailable pixel stream.
		if ( own?.Data is not null && from != file.File && ReadFrom( file.File ) is { } fallback ) return fallback;
		foreach ( var dictionary in file.Textures )
			if ( dictionary != from && AreaOf( dictionary ) > 0 && ReadFrom( dictionary ) is { } next ) return next;
		foreach ( var alternative in extra )
			if ( alternative != from && AreaOf( alternative ) > 0 && ReadFrom( alternative ) is { } last ) return last;
		mount.Missing( name, model.Name );
		return null;

		PreparedTexture ReadFrom( RageFile candidate )
		{
			var key = candidate.Source + suffix;
			lock ( gate ) if ( textures.TryGetValue( key, out var known ) ) return Use( known );

			RageTexture made = null;
			if ( candidate == file.File && own is not null )
			{
				// The one in the model stays as it is, as this one lets go of its pixels once they're on the graphics card
				if ( own.Data is not null ) made = mask is { } channels ? TextureMask.Extract( own, channels, own.Data ) : own.Borrow( own.Pixels );
			}
			else
			{
				var actual = Sizes( candidate ).Resolve( name, mount.Game == RageGame.Rdr2 );
				Open( candidate, ( resource, list ) =>
				{
					if ( list.GetValueOrDefault( actual )?.Sized() is not { } found ) return;
					var pixels = resource.Slice( found.Pointer, found.Size, "texture data" );
					made = mask is { } channels ? TextureMask.Extract( found, channels, pixels.ToArray() ) : found.Borrow( pixels );
				} );
			}
			if ( made is null ) return null;
			lock ( gate )
			{
				if ( !textures.TryGetValue( key, out var other ) ) textures[key] = other = new WorldTexture( key, made );
				// Somebody else was quicker
				else if ( made.Borrowed ) RagePool.Return( made.Data );
				return Use( other );
			}
		}

		PreparedTexture Use( WorldTexture texture )
		{
			if ( !uses.Contains( texture ) ) { uses.Add( texture ); texture.Users++; }
			return texture.Prepared;
		}
	}

	PictureIndex Sizes( RageFile file )
	{
		lock ( gate ) if ( contents.TryGetValue( file.Source, out var known ) ) return known;
		var names = new PictureIndex();
		Open( file, ( _, list ) =>
		{
			foreach ( var (key, picture) in list )
			{
				names.Areas[key] = picture.Area;
				if ( key.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) ) names.Numbered = true;
			}
		} );
		if ( names.Areas.Count == 0 ) return names;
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
				// All of each, whoever is asking first
				using var whole = new RageTexture.Limit( 0 );
				entry.Textures = entry.Resource is null ? null : mount.Try( file.Name, () => mount.ListTextures( file, entry.Resource, copy: false ), [] );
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
			contents.Clear();
			pictures.Clear();
			order.Clear();
			decoded = 0;
		}
		foreach ( var one in all ) lock ( one ) Shut( one );
		WorldModel.Part.DropSpare();
		RagePool.Clear();
	}
}
