using System.Globalization;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Rdr1;

/// <summary>All of RDR1's map at once: what's where, which file each part is in, what grows there, and what's solid.</summary>
public sealed partial class Rdr1Mount
{
	readonly object worldLock = new();
	WorldMap world;
	FrontierMap frontier;

	internal override string WorldName => "New Austin, West Elizabeth and Nuevo Paraíso";
	private protected override (string, ResourceLoader)? WorldScene => Find( "swall.wsi" ) is null ? null : ("new_austin", new WorldSceneLoader<Rdr1Mount>());
	internal override float Sight => 1500;
	internal override Skies ReadSkies() => FrontierSkies.Read( name => Find( $"kfskyhat_{name}.xml" ) is { } file ? Try( file.Name, () => Encoding.UTF8.GetString( file.Read() ) ) : null );
	internal override IReadOnlyList<WeatherZone> WeatherZones => weatherZones ??= Find( "weatherspheres.xml" ) is { } file ? Try( file.Name, () => WeatherZone.Read( Encoding.UTF8.GetString( file.Read() ) ), [] ) : [];
	IReadOnlyList<WeatherZone> weatherZones;

	/// <summary>What everything on the map can use: rails, signs, and where there's snow.</summary>
	RageFile Common => Find( "swall.wtd" );

	internal override (PreparedTexture, PreparedTexture)? Snow
	{
		get
		{
			lock ( snowLock )
			{
				if ( snowRead ) return snow;
				snowRead = true;
				if ( Common is not { } file || Decode( file ) is not { } all || all.GetValueOrDefault( "snow_layout" ) is not { } map || all.GetValueOrDefault( "snow_bump" ) is not { } bump ) { Warn( "where there's snow wasn't found" ); return null; }
				return snow = (new PreparedTexture( map ), new PreparedTexture( bump ));
			}
		}
	}
	readonly object snowLock = new();
	bool snowRead;
	(PreparedTexture, PreparedTexture)? snow;

	internal override (RageTexture, RageTexture) ReadSkyPictures() => (FindEffectPicture( "moon" ) is { } file ? Try( file.Name, () => EffectPictures.Read( file.Read(), "moon", 1, 0 ) ) : null, null);
	/// <summary>Rows of twelve squares, which go seven kilometres from west to east between them. The last few rows are empty.</summary>
	internal override MapSheet MapSheet => mapSheet ??= Find( "streaming_worldmap_1.wtd" ) is null ? null : new( -5120, 0, 7168f / 12, 12, 9, ( x, y ) => ReadPicture( $"streaming_worldmap_{y * 12 + x + 1}.wtd", null ) )
	{
		Picture = name => ReadPicture( "mapblips.wtd", name ),
		Back = "radarringback", Front = "radarringfront", Arrow = "blip_player", Compass = "northarrow",
		Inner = 0.405f, Ring = 0.43f, ArrowSize = 0.28f, CompassSize = 0.34f, Near = 75, Far = 140, Empty = new Color( 0.83f, 0.8f, 0.76f )
	};
	MapSheet mapSheet;

	/// <summary>One of the pictures in a file, or the first of them.</summary>
	RageTexture ReadPicture( string file, string name )
	{
		if ( Find( file ) is not { } found ) return null;
		using var resource = found.OpenResource();
		var all = ListTextures( found, resource, copy: true );
		return name is null ? all.Values.FirstOrDefault() : all.GetValueOrDefault( name );
	}
	/// <summary>The street outside the saloon in Armadillo.</summary>
	internal override RVec3 WorldStart => new( -2147, 17.2f, 2597 );

	internal override WorldMap ReadWorld()
	{
		lock ( worldLock )
		{
			if ( world is not null ) return world;
			var times = new LoadTimes();
			// While there's time to
			_ = Snow;
			var ground = times.Measure( "the ground", GroundSquares );
			var maker = new FrontierMap
			{
				Has = x => byHash.ContainsKey( RageHash.Of( x ) ),
				Read = Place,
				Shared = x => sharedTextures.GetValueOrDefault( x ),
				ReadWater = x => times.Measure( "water", () => ReadWater( x ) ),
				IsOther = IsOther
			};
			world = times.Measure( "places", () => maker.Build( ground ) );
			frontier = maker;
			Say( $"{WorldName} are {world.Nodes.Length} placements of {world.Kinds.Length} models, and {maker.Fields.Count} squares of plants. Read in {times}" );
			// The simpler versions of the ground are what the distance is made of, so it's worth knowing if they aren't there
			Say( $"files for the ground, simplest last: {string.Join( ", ", ground.GroupBy( x => x.Level ).OrderBy( x => x.Key ).Select( x => $"{x.Count( s => Find( s.File, s.Folder ) is not null )} of {x.Count()}" ) )}" );
			return world;
		}
	}

	/// <summary>
	/// Every river and lake. It takes a few seconds to find them among everything that's solid, and always comes out the
	/// same, so it's saved in s&amp;box's cache until the game changes.
	/// </summary>
	RdrWater ReadWater( List<(int X, int Z)> squares )
	{
		var files = squares.Select( x => (Square: x, File: Find( GroundFile( x.X, x.Z ) )) ).Where( x => x.File is not null ).ToArray();
		var kind = Array.IndexOf( ReadSolidNames(), "terrain_water_general" );
		if ( files.Length == 0 || kind < 0 ) return null;
		using var archive = Storage.Open( files[0].File.Source.Split( '|' )[0] );
		var key = $"rage:{Ident}:water:v1:{archive.Length}:{files.Length}:{kind}";
		if ( RdrWater.Load( Try( "saved water", () => FileSystem.Cache.TryGet( key, out var data ) ? data : null ) ) is { } saved ) return saved;

		var ground = new RageSolid[files.Length];
		var result = new RdrWater();
		SideBySide( files.Length, i =>
		{
			var read = Try( files[i].File.Name, () => { using var resource = files[i].File.OpenResource(); return RageBounds.ReadGround( resource ); } );
			// Only what has some is kept until it's its turn, as all of them would be a lot of memory
			if ( read?.Materials.Contains( (byte)kind ) == true ) ground[i] = read;
		} );
		for ( var i = 0; i < files.Length; i++ ) if ( ground[i] is { } read ) result.Add( read, kind, files[i].Square.X, files[i].Square.Z );
		Try( "saving the water", () => { FileSystem.Cache.Set( key, result.Save() ); return true; } );
		return result;
	}

	/// <summary>What's solid on a square of ground, by its corner in metres.</summary>
	static string GroundFile( int x, int z ) => (x + 6144).ToString( "x4", CultureInfo.InvariantCulture ) + (z + 6144).ToString( "x4", CultureInfo.InvariantCulture ) + "_bnd.wtb";

	/// <summary>Places that are another state of one that's there already: after something was blown up, or only in a mission.</summary>
	bool IsOther( string place ) => place.StartsWith( "dlc" ) ||
		place.EndsWith( "before", StringComparison.OrdinalIgnoreCase ) && Find( $"{place[..^6]}after.wsi" ) is not null ||
		place.StartsWith( "butterbridge" ) && place.Length == 13 && place != "butterbridgeb";

	internal override WorldFile FindWorldFile( WorldKind kind )
	{
		var part = (RdrPart)kind.Source;
		return Find( part.File, part.Folder ) is { } file ? new( file, part.Hash, [.. part.Textures.Distinct().Select( x => Find( x ) ).Append( Common ).OfType<RageFile>()] ) : null;
	}

	internal override WorldFile FindPlant( string model ) => Find( $"{model}.wft" ) is { } file ? new( file, 0, SharedBy( model ) ) : null;

	internal override IReadOnlyList<RdrField> Fields => frontier?.Fields ?? [];

	internal override List<PlantPatch> ReadField( RdrField field )
	{
		if ( Find( field.File ) is not { } file ) return [];
		var middle = new RVec3( field.X + field.Size / 2, 0, field.Z + field.Size / 2 );
		return Try( file.Name, () =>
		{
			using var resource = file.OpenResource();
			return PlantPatch.Cut( field.Grass ? RdrPlants.ReadGrass( resource, middle, field.Size * 2 ) : RdrPlants.ReadTrees( resource, middle, field.Size * 2 ), field.Grass );
		}, [] );
	}

	internal override string[] ReadSolidNames() => SolidKinds.ReadLists( "materials.list", x => Find( x ) is { } file ? Try( file.Name, file.Read ) : null, x => byHash.ContainsKey( RageHash.Of( x ) ) );

	internal override SolidMap OpenSolids( WorldMap map )
	{
		var buildings = frontier.Sectors.DistinctBy( x => x.Sector.Name ).Where( x => byHash.ContainsKey( RageHash.Of( $"{x.Sector.Name}.wbd" ) ) ).Select( x => x.Sector ).ToArray();
		var standing = StandingOn( map, x => !map.Kinds[x].Door && ((RdrPart)map.Kinds[x].Source).File.EndsWith( ".wft" ) );
		return new SolidMap( map, square =>
		{
			float x = square.X * SolidMap.Size, z = square.Y * SolidMap.Size;
			var found = new List<SolidSource>();
			// Its ground is already in squares just like these, rocks and tree trunks included
			var name = GroundFile( (int)x, (int)z );
			if ( Find( name ) is { } ground ) found.Add( new( name, () => Try( name, () => { using var resource = ground.OpenResource(); return RageBounds.ReadGround( resource ); } ), RVec3.Zero, RQuat.Identity, true ) );
			foreach ( var building in buildings )
				if ( building.Min.X < x + SolidMap.Size && building.Max.X > x && building.Min.Z < z + SolidMap.Size && building.Max.Z > z && Find( $"{building.Name}.wbd" ) is { } file )
					found.Add( new( file.Name, () => Try( file.Name, () => { using var resource = file.OpenResource(); return RageSolid.Join( RageBounds.ReadBuilding( resource ) ); } ), RVec3.Zero, RQuat.Identity, false ) );
			foreach ( var n in standing.GetValueOrDefault( square, [] ) )
			{
				var node = map.Nodes[n];
				var kind = map.Kinds[node.Kind];
				if ( Find( $"{kind.Name}.wft" ) is { } prop ) found.Add( new( kind.Name, () => Try( kind.Name, () => { using var resource = prop.OpenResource(); return RageBounds.ReadFragment( resource, Game ); } ), node.Position, node.Rotation, true ) );
			}
			return found;
		} );
	}
}
