using System.Text;
using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.GtaV;
using RageMounts.Mounting;

namespace RageMounts.Rdr2;

/// <summary>
/// The five states and Guarma: what's where, which file each part is in, and what's solid. Both are in the same files, some
/// kilometres apart, and are opened as two maps.
/// </summary>
public sealed partial class Rdr2Mount
{
	/// <summary>One of its maps.</summary>
	/// <param name="File">What it's called in the list of maps.</param>
	/// <param name="Start">Where on it to start, in the game's metres.</param>
	/// <param name="Kind">What the weathers it has versions of its own of end with.</param>
	sealed record MapPart( string File, string Name, RVec3 Start, float Hour, string Weather, string Kind, (string Name, float X, float Y, float Z)[] Places );

	static readonly MapPart[] MapParts =
	[
		new( "five_states", "The Five States", new( -283, 783, 119.5f ), 9.2f, "sunny", null,
		[
			("Valentine", -283, 783, 119.5f), ("Horseshoe Overlook", -121, -28, 96), ("Saint Denis", 2590, -1185, 53), ("Saint Denis docks", 2660, -1500, 46), ("Rhodes", 1300, -1300, 77), ("Clemens Point", 700, -1230, 46), ("Shady Belle", 1892, -1862, 43),
			("Lagras", 2040, -620, 42), ("Annesburg", 2930, 1300, 44), ("Van Horn", 2985, 570, 45), ("Butcher Creek", 2590, 830, 84), ("Beaver Hollow", 2348, 1406, 83), ("The cliff at the end", 2071, 1650, 170), ("Emerald Ranch", 1420, 310, 89),
			("Strawberry", -1790, -400, 156), ("Blackwater", -800, -1300, 44), ("Beecher's Hope", -1640, -1390, 84), ("Manzanita Post", -1950, -1610, 116), ("Colter", -1341, 2433, 308.5f), ("Wapiti", 480, 2210, 247), ("Mount Hagen", -1651, 1173, 346),
			("Armadillo", -3665, -2612, -13), ("Tumbleweed", -5510, -2950, -1), ("MacFarlane's Ranch", -2380, -2370, 62), ("Thieves' Landing", -1430, -2300, 43), ("Fort Mercer", -4210, -3440, 37), ("Fort Wallace", 350, 1490, 180), ("Wallace Station", -1300, 400, 95)
		] ),
		new( "guarma", "Guarma", new( 1377, -6985, 57 ), 10, "highpressure", "guama",
		[
			("Fort", 1377, -6985, 57), ("The beach", 1964, -4708, 49), ("Aguasdulces", 1300, -6870, 45), ("Cinco Torres", 1740, -5830, 46), ("La Capilla", 1799, -5975, 73)
		] )
	];
	/// <summary>Everything east and south of here is Guarma.</summary>
	const float GuarmaWest = -500, GuarmaNorth = -3900;
	static bool IsGuarma( RVec3 place ) => place.X > GuarmaWest && place.Y < GuarmaNorth;

	int part;
	MapPart Open => MapParts[part];
	bool InGuarma => part > 0;

	/// <summary>Which of its maps is open. Everything about one goes when it changes.</summary>
	internal override int Part
	{
		get => part;
		set
		{
			value = Math.Clamp( value, 0, MapParts.Length - 1 );
			lock ( worldLock )
			{
				if ( value == part ) return;
				(part, world, plants) = (value, null, null);
			}
		}
	}

	internal override string WorldName => Open.Name;
	internal override RVec3 WorldStart => Open.Start;
	internal override string NameOf( int which ) => MapParts[Math.Clamp( which, 0, MapParts.Length - 1 )].Name;
	internal override RVec3 StartOf( int which ) => MapParts[Math.Clamp( which, 0, MapParts.Length - 1 )].Start;
	private protected override (string File, ResourceLoader Loader)? WorldScene => Storage.FileExists( "levels_1.rpf" ) ? (MapParts[0].File, new WorldSceneLoader<Rdr2Mount>()) : null;
	private protected override IEnumerable<(string File, ResourceLoader Loader)> MoreScenes => Storage.FileExists( "levels_1.rpf" ) ? MapParts.Skip( 1 ).Select( ( x, i ) => (x.File, (ResourceLoader)new WorldSceneLoader<Rdr2Mount> { Part = i + 1 }) ) : [];
	/// <summary>A scene that happens on the other map has a stage of its own.</summary>
	internal override bool Covers( RVec3 place, string scene ) => IsGuarma( place ) == InGuarma;

	internal override float Sight => 8000;
	/// <summary>It was made for much better PCs than most.</summary>
	internal override float Generous => 1;
	internal override (byte, byte, byte) Sea => InGuarma ? ((byte)36, (byte)92, (byte)98) : ((byte)44, (byte)62, (byte)60);

	readonly object worldLock = new(), mapLock = new();
	WorldMap world;
	Dictionary<uint, Type7> types;
	/// <summary>Which of them give light. There are few, so they can stay.</summary>
	Dictionary<uint, List<RageLight>> lamps;
	/// <summary>Which texture dictionary to look in after each.</summary>
	Dictionary<uint, uint> parents;
	/// <summary>Pieces of ground that belong to a piece of the map that isn't there.</summary>
	HashSet<uint> noGround, activePieces;
	/// <summary>Pieces of the map that plants are in, and every piece of what's solid.</summary>
	(uint Name, RVec3 Min, RVec3 Max, int Groves, int Grass)[] plants;
	bool mapOpen;

	static readonly HashSet<byte> placing = [.. new[] { "ymap", "ytyp", "ybn" }.Select( x => Rpf8Archive.KindOf( x ) )];

	/// <summary>The map is in archives of its own, sixty gigabytes of them. They're only opened once somebody wants it.</summary>
	void OpenMap()
	{
		// What a scene's people hold is in one of them, which doesn't have to be gone through twice
		OpenProps();
		lock ( mapLock )
		{
			if ( mapOpen ) return;
			var times = new LoadTimes();
			var before = store.Archives;
			times.Measure( "archives", () =>
			{
				for ( var i = 0; i <= 12; i++ )
					if ( $"levels_{i}.rpf" is var path && Storage.FileExists( path ) ) Try( path, () => { store.Add( path, 5, ( archive, kind ) => placing.Contains( kind ) || path != PropsAt && Matters( archive, kind ) ); return true; } );
				foreach ( var (path, rank) in Archives() ) Try( path, () => { store.Add( path, rank, ( _, kind ) => placing.Contains( kind ) ); return true; } );
				return true;
			} );
			times.Measure( "lists", () => { ReadPlaces( 0 ); return true; } );
			activePieces = Start8.Epilogue( store.All( "ymap" ).ToHashSet() );
			parents = times.Measure( "textures", ReadParents );
			mapOpen = true;
			Say( $"opened {store.Archives - before} archives of the map, with {parents.Count} shared textures in {times}" );
		}
	}

	void CloseMap() { lock ( worldPictures ) worldPictures.Clear(); lock ( mapLock ) (types, lamps, parents, noGround, mapOpen) = (null, null, null, null, false); lock ( worldLock ) (world, plants) = (null, null); }

	Dictionary<uint, uint> ReadParents()
	{
		var lists = store.Every( RageHash.Of( "_manifest" ), "ymf" );
		var read = new List<(uint, uint)>[lists.Count];
		var stood = new List<(bool There, uint Ground)>[lists.Count];
		SideBySide( lists.Count, i => read[i] = Try( lists[i].Name, () =>
		{
			var root = new PsoFile( lists[i].Read() ).Root;
			// What missions bring in has its ground listed with it, which would otherwise be there without the rest
			stood[i] = [.. root.Items( "MapDataGroups" ).SelectMany( x => x.Ints( "Bounds" ).Select( y => (activePieces.Contains( x.Hashed( "Name" ) ), (uint)y) ) )];
			return root.Items( "txdRelationships" ).Where( x => x.Text( "child" ) is { Length: > 0 } && x.Text( "parent" ) is { Length: > 0 } )
				.Select( x => (RageHash.Of( x.Text( "child" ) ), RageHash.Of( x.Text( "parent" ) )) ).ToList();
		}, [] ) );
		var there = stood.Where( x => x is not null ).SelectMany( x => x ).Where( x => x.There ).Select( x => x.Ground ).ToHashSet();
		noGround = [.. stood.Where( x => x is not null ).SelectMany( x => x ).Select( x => x.Ground ).Where( x => !there.Contains( x ) )];
		var result = new Dictionary<uint, uint>();
		// One list is for everything, and most of what's in it has no textures of its own at all
		foreach ( var list in store.Every( RageHash.Of( "gtxd" ), "ymt" ) )
			Try( "gtxd.ymt", () =>
			{
				foreach ( var pair in MetaText.Read( list.Read() ).Items( "txdRelationships" ) )
					if ( pair["child"].Text is { Length: > 0 } child && pair["parent"].Text is { Length: > 0 } parent && RageHash.Of( child ) is var a && RageHash.Of( parent ) is var b && a != b ) result[a] = b;
				return true;
			} );
		foreach ( var (child, parent) in read.Where( x => x is not null ).SelectMany( x => x ) ) if ( child != parent ) result[child] = parent;
		return result;
	}

	const uint OnlyShadow = 0x800;

	/// <summary>What all of the map's models are, of which there are 125,000.</summary>
	Dictionary<uint, Type7> Types()
	{
		OpenMap();
		lock ( mapLock )
		{
			if ( types is not null ) return types;
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var files = store.All( "ytyp" ).Distinct().ToArray();
			var read = new List<Type7>[files.Length];
			SideBySide( files.Length, i => read[i] = store.Find( files[i], "ytyp" ) is { } file ? Try( file.Name, () => file.Take( Map7Reader.ReadTypes ), [] ) : [] );
			types = new( read.Sum( x => x?.Count ?? 0 ) );
			// Shapes that are only there to cast a building's shadow would be bright pink ones around it
			foreach ( var type in read.Where( x => x is not null ).SelectMany( x => x ) ) if ( (type.Flags & OnlyShadow) == 0 ) types[type.Name] = type;
			lamps ??= types.Values.Where( x => x.Lamps is not null ).ToDictionary( x => x.Name, x => x.Lamps );
			Say( $"it has {types.Count} models, {lamps.Count} of them with lamps. Read in {timer.Elapsed.TotalSeconds:0.0} s" );
			return types;
		}
	}

	// ---- What's where

	string SavedAs( string what ) => $"rage:{Ident}:{what}:v3:{Open.File}:{store.Mark:x16}";

	internal override WorldMap ReadWorld()
	{
		lock ( worldLock )
		{
			if ( world is not null ) return world;
			OpenMap();
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var key = SavedAs( "world" );
			var saved = Try( "the saved map", () => ReadSaved( key, r => (Map: StateMap.Load( r, _ => null ), Plants: LoadPlants( r )) ) );
			(world, plants) = saved is { Map: { } map, Plants: { } known } ? (map, known) : (null, null);
			var had = world is not null;
			if ( !had )
			{
				(world, plants) = BuildWorld();
				Try( "saving the map", () => { WriteSaved( key, w => { StateMap.Save( world, w ); SavePlants( plants, w ); } ); return true; } );
			}
			world.Water = Seas;
			world.Places = [.. Open.Places.Select( x => new WorldPlace( x.Name, new( x.X, x.Y, x.Z ), 0 ) ).OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase )];
			Say( $"{WorldName} is {world.Nodes.Length} placements of {world.Kinds.Length} models and {world.Rooms.Length} interiors, with plants in {plants.Length} places. {(had ? "It was saved from last time, and took" : "Worked out and saved for next time in")} {timer.Elapsed.TotalSeconds:0.0} s" );
			return world;
		}
	}

	/// <summary>
	/// Rivers and lakes are models, but the game makes up the sea as it goes. Around Guarma there's nothing else, and further
	/// than the last of the great river there's only this too. It's a little under that, so where there are both it's not seen.
	/// </summary>
	WorldWater[] Seas => InGuarma ? [Flat( -9000, -16000, 11000, 1000, 40.3f )] : [Flat( -1500, -9000, 10000, 500, 39.3f ), Flat( 1900, 500, 10000, 3500, 39.3f )];
	static WorldWater Flat( float west, float south, float east, float north, float at ) => new( new( west, south, at ), new( east, south, at ), new( east, north, at ), new( west, north, at ) );

	(WorldMap, (uint, RVec3, RVec3, int, int)[]) BuildWorld()
	{
		var names = store.All( "ymap" ).Distinct().ToArray();
		var pieces = new Piece7[names.Length];
		var growing = new (uint Name, RVec3 Min, RVec3 Max, int Groves, int Grass)[names.Length];
		var here = InGuarma;
		SideBySide( names.Length, i =>
		{
			if ( store.Find( names[i], "ymap" ) is not { } file ) return;
			Try( file.Name, () => file.Take( r =>
			{
				var (min, max, groves, grass) = Map7Reader.Measure( r );
				if ( IsGuarma( (min + max) * 0.5f ) != here ) return false;
				pieces[i] = Map7Reader.ReadPiece( r );
				if ( groves + grass > 0 && pieces[i] is { } piece && Active( piece ) )
					growing[i] = (names[i], min, max, groves, grass);
				return true;
			} ) );
		} );
		var there = pieces.Where( x => x is not null && Active( x ) ).ToList();

		bool Active( Piece7 piece ) => activePieces.Contains( piece.Name ) || (!piece.Scripted && !Start8.Pieces.Contains( piece.Name ));
		var had = types is not null;
		LeaveOuter( there );
		var made = StateMap.Build( Types(), there, _ => false, _ => null, frontier: true );
		// Only what grows needs a few of those, and it's a lot to keep
		if ( !had ) lock ( mapLock ) types = null;
		return (made, [.. growing.Where( x => x.Groves + x.Grass > 0 )]);
	}

	/// <summary>
	/// All of the land, and a lot more around it, is there a second time in simple tiles of a kilometre, for what's beyond the edge.
	/// Nothing says not to show them where the real ground is, and there they'd stick out of it. So they go wherever that covers them.
	/// </summary>
	void LeaveOuter( List<Piece7> pieces )
	{
		const int cell = 512;
		// The real ground is in tiles of 64 metres, and so there are 64 of them in each of these
		var real = new Dictionary<(int, int), int>();
		foreach ( var thing in pieces.SelectMany( x => x.Things ) )
			if ( thing is { Level: 0, ParentElsewhere: true, Node.Reach: 150 } && Types().TryGetValue( thing.Type, out var type ) && type.Radius is > 40 and < 140 && (Cell( thing.Node.X ), Cell( thing.Node.Y )) is var at )
				real[at] = real.GetValueOrDefault( at ) + 1;
		static int Cell( float at ) => (int)MathF.Floor( at / cell );
		var left = 0;
		foreach ( var piece in pieces )
			for ( var i = 0; i < piece.Things.Length; i++ )
			{
				ref var thing = ref piece.Things[i];
				// How many cells across it is
				var wide = thing is { Level: 0, Node.Reach: 2000 } || thing is { ChildReach: 2000, Node.Reach: 4500 } ? 2 : thing.ChildReach == 4500 ? 4 : 0;
				if ( wide == 0 || !Types().TryGetValue( thing.Type, out var type ) || type.Radius < 600 ) continue;
				var covered = true;
				for ( var x = 0; covered && x < wide; x++ )
					for ( var y = 0; covered && y < wide; y++ )
						covered = real.GetValueOrDefault( (Cell( thing.Node.X + (x - (wide - 1) / 2f) * cell ), Cell( thing.Node.Y + (y - (wide - 1) / 2f) * cell )) ) >= 60;
				if ( !covered ) continue;
				thing = thing with { Seen = false };
				left++;
			}
		if ( left > 0 ) Say( $"left out {left} tiles of the land beyond where there's real ground" );
	}

	static void SavePlants( (uint Name, RVec3 Min, RVec3 Max, int Groves, int Grass)[] list, BinaryWriter to )
	{
		to.Write( list.Length );
		foreach ( var (name, min, max, groves, grass) in list ) { to.Write( name ); foreach ( var v in new[] { min.X, min.Y, min.Z, max.X, max.Y, max.Z } ) to.Write( v ); to.Write( groves ); to.Write( grass ); }
	}
	static (uint, RVec3, RVec3, int, int)[] LoadPlants( BinaryReader from )
	{
		var count = from.ReadInt32();
		if ( count is < 0 or > 1_000_000 ) return null;
		var list = new (uint, RVec3, RVec3, int, int)[count];
		RVec3 V() => new( from.ReadSingle(), from.ReadSingle(), from.ReadSingle() );
		for ( var i = 0; i < count; i++ ) list[i] = (from.ReadUInt32(), V(), V(), from.ReadInt32(), from.ReadInt32());
		return list;
	}

	/// <summary>Bytes of something saved in each of the files it's saved in, as s&amp;box reads each of those whole, twice.</summary>
	const int SavedPart = 4 << 20;

	T ReadSaved<T>( string key, Func<BinaryReader, T> read )
	{
		if ( !FileSystem.Cache.TryGet( key, out var head ) || head.Length != 4 ) return default;
		using var stream = new SavedParts( BitConverter.ToInt32( head ), i => FileSystem.Cache.TryGet( $"{key}:{i}", out var part ) ? part : null );
		using var reader = new BinaryReader( stream );
		return read( reader );
	}

	void WriteSaved( string key, Action<BinaryWriter> write )
	{
		var parts = 0;
		using ( var stream = new SavingParts( SavedPart, part => FileSystem.Cache.Set( $"{key}:{parts++}", part ) ) )
		using ( var writer = new BinaryWriter( stream ) ) write( writer );
		// Last, so what's only there in part never counts
		FileSystem.Cache.Set( key, BitConverter.GetBytes( parts ) );
	}

	// ---- What it looks like

	internal override WorldFile FindWorldFile( WorldKind kind )
	{
		var file = kind.Dictionary != 0 ? store.Find( kind.Dictionary, "ydd" ) : null;
		file ??= store.Find( kind.Hash, kind.Form == 1 ? "yft" : "ydr" ) ?? store.Find( kind.Hash, kind.Form == 1 ? "ydr" : "yft" );
		return file is null ? null : new( file, kind.Hash, WorldPictures( kind.Textures != 0 ? kind.Textures : kind.Hash ) ) { Tint = kind.Tint, Lights = LampsOf( kind.Hash ) };
	}

	IReadOnlyList<RageLight> LampsOf( uint model )
	{
		lock ( mapLock )
		{
			if ( lamps is null ) { Types(); types = null; }
			return lamps.GetValueOrDefault( model ) ?? (IReadOnlyList<RageLight>)[];
		}
	}

	readonly Dictionary<uint, RageFile[]> worldPictures = [];
	RageFile[] WorldPictures( uint name )
	{
		lock ( worldPictures ) if ( worldPictures.TryGetValue( name, out var files ) ) return files;
		var made = PicturesFor( name ).DistinctBy( f => f.Source ).ToArray();
		lock ( worldPictures ) return worldPictures[name] = made;
	}

	internal override (RageFile Fine, RageFile[] Other) PicturesOf( string name )
	{
		var hash = HashOf( name );
		return (store.Find( RageHash.Then( hash, "+hi" ), "ytd" ), [.. TexturesOf( hash, includeFine: false ).DistinctBy( x => x.Source )]);
	}

	/// <summary>The texture dictionaries a piece of the map can take from, its own first.</summary>
	IEnumerable<RageFile> PicturesFor( uint name )
	{
		OpenMap();
		for ( var i = 0; i < 8 && name != 0; i++ )
		{
			foreach ( var dictionary in TexturesOf( name ) ) yield return dictionary;
			if ( !parents.TryGetValue( name, out name ) ) yield break;
		}
	}

	// ---- What grows

	/// <summary>How much of a tuft's own colour, which is that of the ground, is left in it.</summary>
	const float Grounded = 0.55f;
	/// <summary>How far to show plants, for how far the game says.</summary>
	const float GrassReach = 0.55f, TreeReach = 0.8f;

	RdrField[] fields;
	int fieldsOf = -1;
	/// <summary>Seven million trees, bushes and stones, and thirty million tufts of grass. They're in pieces of half a kilometre.</summary>
	internal override IReadOnlyList<RdrField> Fields
	{
		get
		{
			if ( fields is not null && fieldsOf == part ) return fields;
			ReadWorld();
			var made = new List<RdrField>();
			foreach ( var (name, min, max, groves, grass) in plants )
			{
				RdrField Of( string kind, bool low ) => new( $"{kind}{name:x8}", low, min.X, min.Y, max.X - min.X, max.Y - min.Y );
				if ( groves > 0 ) made.Add( Of( "t", false ) );
				if ( grass > 0 ) made.Add( Of( "g", true ) );
			}
			fieldsOf = part;
			return fields = [.. made];
		}
	}

	internal override List<PlantPatch> ReadField( RdrField field )
	{
		if ( !uint.TryParse( field.File.AsSpan( 1 ), System.Globalization.NumberStyles.HexNumber, null, out var name ) || store.Find( name, "ymap" ) is not { } file ) return [];
		return Try( file.Name, () => file.Take( r =>
		{
			var made = new List<PlantPatch>();
			if ( field.File[0] == 'g' )
				foreach ( var one in Map7Reader.ReadGrass( r ) )
				{
					// Only a few of these are ever close enough at once, so until then they stay as small as they are in the file
					var tufts = r.Slice( one.At, one.Count * Map7Reader.TuftSize, "grass" ).ToArray();
					made.Add( new( $"{one.Type:x8}", true, (one.Min + one.Max) * 0.5f, MathF.Sqrt( (one.Max - one.Min).LengthSquared ) / 2, [] ) { Reach = Math.Clamp( one.FadeFrom > 0 ? one.FadeFrom : 100, 30, 150 ) * GrassReach, Count = one.Count, Later = () => Tufts( one, tufts ) } );
				}
			else
				foreach ( var one in Map7Reader.ReadGroves( r ) ) made.AddRange( Grove( one, r.Slice( one.At, one.Count * Grove8.Each, "trees" ).ToArray() ) );
			return made;
		} ), [] );
	}

	/// <summary>A tuft is a place in a box, two parts of which way the ground faces there, a colour, how big it is and how dark.</summary>
	static List<RdrPlant> Tufts( Grass7 patch, byte[] from )
	{
		var made = new List<RdrPlant>( patch.Count );
		var size = patch.Max - patch.Min;
		for ( var i = 0; i < patch.Count; i++ )
		{
			var one = from.AsSpan( i * Map7Reader.TuftSize, Map7Reader.TuftSize );
			float Part( ReadOnlySpan<byte> d, int axis ) => BitConverter.ToUInt16( d[(axis * 2)..] ) / 65535f;
			float x = Part( one, 0 ), y = Part( one, 1 ), z = Part( one, 2 );
			// Any number that's the same every time
			var chance = x * 7919.13f + y * 104.729f;
			chance -= MathF.Floor( chance );
			float leanX = (one[6] / 127.5f - 1) * patch.Leans, leanY = (one[7] / 127.5f - 1) * patch.Leans;
			var (sin, cos) = MathF.SinCos( chance * MathF.PI );
			// Turned any which way, and then over as far as the ground is
			var over = new RQuat( -leanY, leanX, 0, 1 + MathF.Sqrt( MathF.Max( 0, 1 - leanX * leanX - leanY * leanY ) ) ).Normalized();
			var large = (patch.Sizes.X + (patch.Sizes.Y - patch.Sizes.X) * one[11] / 255f) * (1 + patch.Sizes.Z * (chance * 2 - 1));
			uint Mixed( int c, float dark ) => (uint)Math.Clamp( 255 * (1 - Grounded + Grounded * c / 120f) * dark, 0, 255 );
			var open = 0.4f + 0.6f * one[12] / 255f;
			made.Add( new( null, patch.Min + new RVec3( x * size.X, y * size.Y, z * size.Z ), over * new RQuat( 0, 0, sin, cos ), MathF.Max( 0.05f, large ), Mixed( one[8], open ) << 16 | Mixed( one[9], open ) << 8 | Mixed( one[10], open ) ) );
		}
		return made;
	}

	/// <summary>Metres along each side of a patch of trees.</summary>
	const float GroveSize = 96;

	/// <summary>Each has three rows of a matrix, with where it is at the end of each. A patch is all of one kind within half a kilometre, which is too much to show or not all at once.</summary>
	static IEnumerable<PlantPatch> Grove( Grove8 grove, byte[] from )
	{
		var squares = new Dictionary<(int, int), List<int>>();
		float Number( int one, int at ) => BitConverter.ToSingle( from, one * Grove8.Each + at * 4 );
		for ( var i = 0; i < grove.Count; i++ )
		{
			var key = ((int)MathF.Floor( Number( i, 3 ) / GroveSize ), (int)MathF.Floor( Number( i, 7 ) / GroveSize ));
			if ( !squares.TryGetValue( key, out var list ) ) squares[key] = list = [];
			list.Add( i );
		}
		foreach ( var list in squares.Values )
		{
			RVec3 min = new( float.MaxValue, float.MaxValue, float.MaxValue ), max = min * -1;
			foreach ( var i in list )
			{
				var at = new RVec3( Number( i, 3 ), Number( i, 7 ), Number( i, 11 ) );
				(min, max) = (new( MathF.Min( min.X, at.X ), MathF.Min( min.Y, at.Y ), MathF.Min( min.Z, at.Z ) ), new( MathF.Max( max.X, at.X ), MathF.Max( max.Y, at.Y ), MathF.Max( max.Z, at.Z ) ));
			}
			yield return new( $"{grove.Type:x8}", false, (min + max) * 0.5f, MathF.Sqrt( (max - min).LengthSquared ) / 2, [] )
			{
				Reach = grove.Reach * TreeReach, Count = list.Count,
				Later = () => [.. list.Select( i =>
				{
					RVec3 Side( int k ) => new( Number( i, k ), Number( i, k + 4 ), Number( i, k + 8 ) );
					var (x, y, z) = (Side( 0 ), Side( 1 ), Side( 2 ));
					float across = MathF.Sqrt( MathF.Max( 0.0001f, x.LengthSquared ) ), along = MathF.Sqrt( MathF.Max( 0.0001f, y.LengthSquared ) ), large = MathF.Sqrt( MathF.Max( 0.0001f, z.LengthSquared ) );
					return new RdrPlant( null, new( Number( i, 3 ), Number( i, 7 ), Number( i, 11 ) ), RQuat.FromAxes( x * (1 / across), y * (1 / along), z * (1 / large) ), large );
				} )]
			};
		}
	}

	internal override WorldFile FindPlant( string model )
	{
		if ( !uint.TryParse( model, System.Globalization.NumberStyles.HexNumber, null, out var name ) ) return null;
		if ( grown is null )
		{
			var had = types is not null;
			grown = Types().Values.Where( x => x.Kind is 1 or 2 && x.Radius < 60 ).ToDictionary( x => x.Name, x => (x.Textures, x.Kind) );
			if ( !had ) lock ( mapLock ) types = null;
		}
		var (textures, kind) = grown.GetValueOrDefault( name );
		return (store.Find( name, kind == 1 ? "yft" : "ydr" ) ?? store.Find( name, kind == 1 ? "ydr" : "yft" )) is { } file ? new( file, name, WorldPictures( textures != 0 ? textures : name ) ) : null;
	}
	Dictionary<uint, (uint Textures, int Kind)> grown;

	// ---- What's solid

	internal override string[] ReadSolidNames() => RageBounds.Made8;

	(uint Name, RVec3 Min, RVec3 Max)[] ground;

	/// <summary>
	/// Every piece of the ground, and the box each is in. Nothing lists those, so it takes reading the beginning of twenty-five
	/// thousand files, once.
	/// </summary>
	(uint Name, RVec3 Min, RVec3 Max)[] Ground()
	{
		if ( ground is not null ) return ground;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var key = $"rage:{Ident}:ground:v1:{store.Mark:x16}";
		RVec3 V( BinaryReader r ) => new( r.ReadSingle(), r.ReadSingle(), r.ReadSingle() );
		var saved = Try( "the saved ground", () => ReadSaved( key, r => { var list = new (uint, RVec3, RVec3)[Math.Clamp( r.ReadInt32(), 0, 1_000_000 )]; for ( var i = 0; i < list.Length; i++ ) list[i] = (r.ReadUInt32(), V( r ), V( r )); return list; } ) );
		if ( saved is { Length: > 0 } ) return ground = saved;
		var found = new Dictionary<uint, (int Rank, RVec3 Min, RVec3 Max)>();
		store.Fronts( "ybn", 16 + 0x40, SideBySide, ( name, rank, front ) =>
		{
			RVec3 At( int from ) => new( BitConverter.ToSingle( front, from ), BitConverter.ToSingle( front, from + 4 ), BitConverter.ToSingle( front, from + 8 ) );
			var (max, min) = (At( 16 + 0x20 ), At( 16 + 0x30 ));
			if ( !min.IsFinite || !max.IsFinite ) return;
			lock ( found ) if ( !found.TryGetValue( name, out var known ) || known.Rank <= rank ) found[name] = (rank, min, max);
		} );
		ground = [.. found.Select( x => (x.Key, x.Value.Min, x.Value.Max) )];
		Try( "saving where the ground is", () => { WriteSaved( key, w => { w.Write( ground.Length ); foreach ( var (name, min, max) in ground ) { w.Write( name ); foreach ( var v in new[] { min.X, min.Y, min.Z, max.X, max.Y, max.Z } ) w.Write( v ); } } ); return true; } );
		Say( $"found {ground.Length} pieces of ground in {timer.Elapsed.TotalSeconds:0.0} s, which is saved for next time" );
		return ground;
	}

	internal override SolidMap OpenSolids( WorldMap map )
	{
		OpenMap();
		// What belongs to a building's inside, or to one of the props, is as if it stood in the middle of the map
		var own = Types().Values.Where( x => x.SolidFile != 0 ).Select( x => x.SolidFile ).ToHashSet();
		var inside = map.Rooms.Select( x => x.Model ).ToHashSet();
		var pieces = Ground().Where( x => !own.Contains( x.Name ) && !noGround.Contains( x.Name ) && !inside.Contains( x.Name ) && IsGuarma( (x.Min + x.Max) * 0.5f ) == InGuarma && MathF.Abs( x.Min.X + x.Max.X ) + MathF.Abs( x.Min.Y + x.Max.Y ) > 40 ).ToArray();
		var solidOf = Types().Values.Where( x => x.SolidFile != 0 && !x.IsInterior ).ToDictionary( x => x.Name, x => x.SolidFile );
		lock ( mapLock ) types = null;
		if ( pieces.Length == 0 ) Warn( "it doesn't say where the ground is" );
		var standing = StandingOn( map, i => map.Kinds[i] is { Solid: true, IsFar: false, Door: false } );
		return new SolidMap( map, square =>
		{
			float x = square.X * SolidMap.Size, y = square.Y * SolidMap.Size;
			bool Here( RVec3 min, RVec3 max ) => min.X < x + SolidMap.Size && max.X > x && min.Y < y + SolidMap.Size && max.Y > y;
			var found = new List<SolidSource>();
			foreach ( var (name, min, max) in pieces ) if ( Here( min, max ) ) found.Add( Piece( name, $"{name:x8}", RVec3.Zero, RQuat.Identity ) );
			foreach ( var r in map.Rooms ) if ( Here( r.Middle - r.Half, r.Middle + r.Half ) ) found.Add( Piece( r.Model, $"{r.Model:x8}@{r.Position.X:0}_{r.Position.Y:0}_{r.Position.Z:0}", r.Position, r.Rotation ) );
			if ( standing.TryGetValue( square, out var nearby ) )
			foreach ( var i in nearby )
			{
				var node = map.Nodes[i];
				found.Add( Prop( map.Kinds[node.Kind], node ) );
			}
			return found;
		} );

		SolidSource Piece( uint name, string key, RVec3 at, RQuat turn ) => new( key, () => store.Find( name, "ybn" ) is { } file ? Try( file.Name, () => { using var resource = file.OpenResource(); return RageBounds.ReadPiece7( resource ); } ) : null, at, turn, false );
		SolidSource Prop( WorldKind kind, WorldNode node ) => new( $"{kind.Hash:x8}", () =>
		{
			if ( store.Find( solidOf.GetValueOrDefault( kind.Hash ), "ybn" ) is { } shape ) return Try( shape.Name, () => { using var resource = shape.OpenResource(); return RageBounds.ReadPiece7( resource ); } );
			return FindWorldFile( kind ) is { File: var file } && file.Extension is ".ydr" or ".yft" ? Try( file.Name, () => { using var resource = file.OpenResource(); return RageBounds.ReadProp7( resource, file.Extension ); } ) : null;
		}, node.Position, node.Rotation, true );
	}

	// ---- Sky and air

	string Cycle( string name ) => store.Find( $"data/timecycle/w_{name}.xml" ) is { } file ? Encoding.UTF8.GetString( file.Read() ) : null;

	internal override Skies ReadSkies() => RedSkies.Read( Cycle, store.Find( "data/levels/rdr3/time.xml" ) is { } hours ? Encoding.UTF8.GetString( hours.Read() ) : null, Open.Kind, (Open.Hour, Open.Weather) );

	internal override (RageTexture, RageTexture) ReadSkyPictures()
	{
		if ( store.Find( "textures/skydome", "ytd" ) is not { } file || Try( file.Name, () => TextureReader.ReadDictionary( file.ReadResource(), Game ) ) is not { } pictures ) return default;
		RageTexture Any( params string[] names ) => names.Select( x => pictures.GetValueOrDefault( x ) ).FirstOrDefault( x => x is not null );
		return (Any( "moon", "moon-new", "moon_new" ), Any( "starfield", "stars" ));
	}

	/// <summary>It's always winter up in the west of the Grizzlies.</summary>
	internal override IReadOnlyList<WeatherZone> WeatherZones => InGuarma ? [] : [new( "snowlight", new( -1500, 2150, 0 ), 750, 1350, 0, 24 )];

	/// <summary>The hour and weather scenes were made for, which its missions set before they begin. The files of weathers made for just one mission say whose they are.</summary>
	static readonly (string Scenes, float Hour, string Weather)[] MadeFor =
	[
		("fin1_ext2", 21.5f, "misty_finale1"), ("fin1_ext", 4, "misty_finale1"), ("fin2_ext", 10, "snowlight_finale2"), ("fin2", 14, "snowlight_finale2"), ("win1", 20.5f, "whiteout_winter1"), ("win2", 11, "blizzard_winter2"), ("win4", 10, "snowclearing_winter4"),
		("mud1_int", 8, "snowclearing_mud1"), ("trn1", 9, "misty_train1"), ("brt3", 21, "misty_braithwaites3")
	];
	internal override (float? Hour, string Weather)? SkyOf( string scene, (float? Hour, uint Weather) said, Skies skies )
	{
		if ( scene is null || skies is not RedSkies red ) return null;
		var (usual, now) = (skies.Usual, (Hour: (float?)null, Weather: (string)null));
		foreach ( var (scenes, hour, weather) in MadeFor ) if ( scene.StartsWith( scenes, StringComparison.OrdinalIgnoreCase ) ) { now = (hour, red.Add( weather, Cycle ) ?? usual.Weather); break; }
		// What the scene itself says counts for more. A few have hours that go on as it's watched.
		if ( said.Hour is { } then ) now.Hour = then;
		if ( said.Weather != 0 && red.Weathers.FirstOrDefault( x => RageHash.Of( x ) == said.Weather ) is { } called ) now.Weather = called;
		return now.Hour is null && now.Weather is null ? null : now;
	}

	// ---- What there isn't yet

	internal override RoadMap ReadRoads() => null;
	internal override WalkMap OpenWalks() => null;
	internal override Func<RVec3, Crowd> ReadPopulace() => null;
	internal override bool IsLived( RVec3 place ) => false;
	internal override List<SetModel> FindSet( CutsceneDescription scene, CutsceneSection section ) => [];
	internal override MapChanges FindChanges( WorldMap map, CutsceneDescription scene, CutsceneSection section ) => new( [], [] );
}
