using System.Text;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaIv;

/// <summary>All of Liberty City at once: what's where, which file each part is in, and what's solid.</summary>
public sealed partial class Gta4Mount
{
	readonly object worldLock = new();
	WorldMap world;

	internal override string WorldName => "Liberty City";
	private protected override (string, ResourceLoader)? WorldScene => Storage.DirectoryExists( "pc/data/maps" ) ? ("liberty_city", new WorldSceneLoader<Gta4Mount>()) : null;
	internal override float Sight => 1000;
	internal override Skies ReadSkies() => ReadText( "pc/data/timecyc.dat" ) is { } text ? CitySkies.Read( text ) : null;
	internal override (RageTexture, RageTexture) ReadSkyPictures()
	{
		var pictures = Base.Files.Get( "skydome.wtd" ) is { } file ? Decode( file ) : null;
		// All of a month is on one sheet, with the full moon half way
		return (pictures?.GetValueOrDefault( "moon" ) is { } moon ? EffectPictures.Cut( moon, 4, 6, 0, 3, 170 ) : null, pictures?.GetValueOrDefault( "starfield" ));
	}
	/// <summary>Twelve rows of twelve squares, 500 metres each. The ones with nothing but sea aren't there.</summary>
	internal override MapSheet MapSheet => mapSheet ??= Files.Get( "radar66.wtd" ) is null ? null : new( -3000, 3000, 500, 12, 12, ( x, y ) => Files.Get( $"radar{y * 12 + x:00}.wtd" ) is { } file ? Decode( file )?.Values.FirstOrDefault() : null )
	{
		Picture = name => Base.Files.Get( name.StartsWith( "radarring" ) ? "hud.wtd" : "blips.wtd" ) is { } file ? Decode( file )?.GetValueOrDefault( name ) : null,
		Back = "radarringback", Front = "radarringfront", Arrow = "radar_centre", Compass = "radar_north",
		Inner = 0.425f, Ring = 0.455f, ArrowSize = 0.26f, CompassSize = 0.32f, Near = 95, Far = 190, Empty = new Color( 0.365f, 0.482f, 0.561f )
	};
	MapSheet mapSheet;
	/// <summary>The drawing of Star Junction behind Niko on one of the loading screens.</summary>
	internal override Texture WorldPicture() => Base.Files.Get( "loadingscreens_ingame.wtd" ) is { } file && Decode( file )?.GetValueOrDefault( "1_1" ) is { } picture ? Upload( new PreparedTexture( picture ) ) : null;
	/// <summary>The middle of Star Junction.</summary>
	internal override RVec3 WorldStart => new( -205, 372, 14.6f );

	RageFile MapFile( string stem, string extension ) => stem is null ? null : Base.MapFiles.Get( stem, extension ) ?? Base.Files.Get( stem, extension );

	string BaseText( string path ) => Base.Layers.Reverse().Select( x => ReadText( x + path ) ).FirstOrDefault( x => x is not null );

	internal override WorldMap ReadWorld()
	{
		lock ( worldLock )
		{
			if ( world is not null ) return world;
			PrepareMap( Base );
			var times = new LoadTimes();
			// The game keeps placement files for tests that aren't part of the city, and says which are
			var listed = (BaseText( "common/data/gta.dat" ) ?? "").Split( '\n' ).Select( x => x.Trim() ).Where( x => x.StartsWith( "IPL", StringComparison.OrdinalIgnoreCase ) )
				.Select( x => System.IO.Path.GetFileNameWithoutExtension( x.Replace( '\\', '/' ) ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
			bool IsListed( string stem ) => listed.Count == 0 || listed.Contains( stem.IndexOf( "_str", StringComparison.OrdinalIgnoreCase ) is var end and > 0 ? stem[..end] : stem );

			var files = new Dictionary<string, RageFile>( StringComparer.OrdinalIgnoreCase );
			foreach ( var path in Base.Layers.SelectMany( x => Storage.Find( x + "pc/data/maps", "*.wpl" ) ) ) files[System.IO.Path.GetFileName( path )] = new RageFile( path, System.IO.Path.GetFileName( path ), () => ReadRange( path, 0, -1 ) );
			foreach ( var file in Base.MapFiles.WithExtension( ".wpl" ) ) files[file.Name] = file;
			var listedFiles = files.Values.Where( x => IsListed( x.Stem ) ).ToArray();
			var names = listedFiles.Select( x => x.Stem ).ToHashSet( StringComparer.OrdinalIgnoreCase );
			bool Superseded( string name )
			{
				var split = name.IndexOf( "_str", StringComparison.OrdinalIgnoreCase );
				var stem = split < 0 ? name : name[..split];
				var suffix = split < 0 ? "" : name[split..];
				return (stem.EndsWith( "_before", StringComparison.OrdinalIgnoreCase ) && names.Contains( stem[..^7] + "_after" + suffix )) ||
					(stem.EndsWith( "_pre", StringComparison.OrdinalIgnoreCase ) && names.Contains( stem[..^4] + "_post" + suffix )) ||
					(stem.EndsWith( "_start", StringComparison.OrdinalIgnoreCase ) && names.Contains( stem[..^6] + "_end" + suffix ));
			}
			var read = listedFiles.Where( x => !Superseded( x.Stem ) ).Select( file => (file.Stem, Data: times.Measure( "placements", () => Try( file.Name, () => { var data = file.Read(); MapDefinitions.CheckWpl( data ); return data; } ) )) )
				.Where( x => x.Data is not null ).ToList();
			world = times.Measure( "sorting", () => CityMap.Build( Base.Map, read, BaseText( "common/data/info.zon" ), BaseText( "common/data/water.dat" ), BaseText( "common/data/maps/occlu.ipl" ) ) );
			Say( $"{WorldName} is {world.Nodes.Length} placements of {world.Kinds.Length} models. Read in {times}" );
			return world;
		}
	}

	// A street prop can have its own fragment even if the neighbourhood dictionary exists.
	RageFile DrawableOf( Archetype type ) => MapFile( type.Name, ".wdr" ) ?? MapFile( type.Name, ".wft" ) ?? MapFile( type.Dictionary, ".wdd" );

	internal override WorldFile FindWorldFile( WorldKind kind )
	{
		var type = (Archetype)kind.Source;
		var file = DrawableOf( type );
		return file is null ? null : new( file, kind.Hash, [.. Base.Map.TextureChain( type.Textures ).Select( x => MapFile( x, ".wtd" ) ).OfType<RageFile>()] );
	}

	internal override string[] ReadSolidNames() => SolidKinds.ReadList( BaseText( "common/data/materials/materials.dat" ) );

	internal override SolidMap OpenSolids( WorldMap map )
	{
		var (blocks, shapes) = SolidIndex();
		// The streets and buildings are blocks of their own, and everything else brings what it has along
		var solidOf = new RageFile[map.Kinds.Length];
		for ( var i = 0; i < solidOf.Length; i++ )
			if ( !map.Kinds[i].IsFar && !map.Kinds[i].Door && DrawableOf( (Archetype)map.Kinds[i].Source ) is not null ) solidOf[i] = shapes.GetValueOrDefault( map.Kinds[i].Hash ) ?? MapFile( map.Kinds[i].Name, ".wft" );
		var standing = StandingOn( map, x => solidOf[x] is not null );
		// The floors and walls of rooms are a shape of their own, which has the same name as all of it together
		var rooms = map.Rooms.Where( x => shapes.ContainsKey( x.Model ) ).ToArray();

		return new SolidMap( map, square =>
		{
			float x = square.X * SolidMap.Size, y = square.Y * SolidMap.Size;
			var found = blocks.Where( b => b.Min.X < x + SolidMap.Size && b.Max.X > x && b.Min.Y < y + SolidMap.Size && b.Max.Y > y )
				.Select( b => new SolidSource( b.File.Source, () => Try( b.File.Name, () => { using var resource = b.File.OpenResource(); return RageBounds.ReadBlock( resource ); } ), RVec3.Zero, RQuat.Identity, false ) );
			var inside = rooms.Where( r => r.Middle.X - r.Half.X < x + SolidMap.Size && r.Middle.X + r.Half.X > x && r.Middle.Y - r.Half.Y < y + SolidMap.Size && r.Middle.Y + r.Half.Y > y )
				.Select( r => new SolidSource( $"{r.Name}@{r.Position.X:0}_{r.Position.Y:0}_{r.Position.Z:0}", () => Try( r.Name, () => { using var resource = shapes[r.Model].OpenResource(); return RageBounds.Names( resource ).TryGetValue( r.Model, out var shape ) ? RageBounds.Read( resource, shape, Game ) : null; } ), r.Position, r.Rotation, false ) );
			return found.Concat( inside ).Concat( standing.GetValueOrDefault( square, [] ).Select( n =>
			{
				var node = map.Nodes[n];
				var kind = map.Kinds[node.Kind];
				var file = solidOf[node.Kind];
				return new SolidSource( kind.Name, () => Try( kind.Name, () =>
				{
					using var resource = file.OpenResource();
					return file.Extension == ".wft" ? RageBounds.ReadFragment( resource, Game ) : RageBounds.Names( resource ).TryGetValue( kind.Hash, out var shape ) ? RageBounds.Read( resource, shape, Game ) : null;
				} ), node.Position, node.Rotation, true );
			} ) );
		} );
	}

	/// <summary>
	/// Where each block of the city's collision is, and which file has the shapes of which models. Only the files themselves
	/// say, so the answer is saved in s&amp;box's cache until the game changes.
	/// </summary>
	(List<(RageFile File, RVec3 Min, RVec3 Max)> Blocks, Dictionary<uint, RageFile> Shapes) SolidIndex()
	{
		var blockFiles = Base.MapFiles.WithExtension( ".wbn" ).OrderBy( x => x.Source ).ToArray();
		var shapeFiles = Base.MapFiles.WithExtension( ".wbd" ).OrderBy( x => x.Source ).ToArray();
		var sizes = Base.Layers.SelectMany( x => Storage.Find( x + "pc/data/maps", "*.img" ) ).Order().Select( x => { using var stream = Storage.Open( x ); return $"{x}:{stream.Length}"; } );
		var key = $"rage:{Ident}:solids:v1:{RageHash.Of( string.Join( '|', sizes ) ):x8}:{blockFiles.Length}:{shapeFiles.Length}";
		var saved = Try( "saved collision index", () => FileSystem.Cache.TryGet( key, out var data ) ? data : null );
		if ( saved is null || !Read( saved, out var result ) )
		{
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var boxes = new (RVec3 Min, RVec3 Max)[blockFiles.Length];
			var names = new uint[shapeFiles.Length][];
			SideBySide( blockFiles.Length, i => boxes[i] = Try( blockFiles[i].Name, () => { using var resource = blockFiles[i].OpenResource(); return RageBounds.BlockSize( resource ); } ) );
			SideBySide( shapeFiles.Length, i => names[i] = Try( shapeFiles[i].Name, () => { using var resource = shapeFiles[i].OpenResource(); return RageBounds.Names( resource ).Keys.ToArray(); }, [] ) );
			using var made = new MemoryStream();
			using ( var writer = new BinaryWriter( made ) )
			{
				foreach ( var (min, max) in boxes ) foreach ( var v in new[] { min.X, min.Y, min.Z, max.X, max.Y, max.Z } ) writer.Write( v );
				foreach ( var list in names ) { writer.Write( list.Length ); foreach ( var name in list ) writer.Write( name ); }
			}
			saved = made.ToArray();
			Read( saved, out result );
			Try( "saving the collision index", () => { FileSystem.Cache.Set( key, saved ); return true; } );
			Say( $"looked through {blockFiles.Length} blocks and {shapeFiles.Length} lists of collision in {timer.Elapsed.TotalSeconds:0.0} s, and saved where everything is for next time" );
		}
		return result;

		bool Read( byte[] data, out (List<(RageFile, RVec3, RVec3)>, Dictionary<uint, RageFile>) found )
		{
			var blocks = new List<(RageFile, RVec3, RVec3)>();
			var shapes = new Dictionary<uint, RageFile>();
			found = (blocks, shapes);
			var at = 0;
			float F() => BitConverter.ToSingle( data, (at += 4) - 4 );
			int I() => BitConverter.ToInt32( data, (at += 4) - 4 );
			if ( data.Length < blockFiles.Length * 24 ) return false;
			foreach ( var file in blockFiles ) blocks.Add( (file, new( F(), F(), F() ), new( F(), F(), F() )) );
			foreach ( var file in shapeFiles )
			{
				if ( at + 4 > data.Length ) return false;
				var count = I();
				if ( count < 0 || at + count * 4L > data.Length ) return false;
				for ( var i = 0; i < count; i++ ) shapes[(uint)I()] = file;
			}
			return true;
		}
	}
}
