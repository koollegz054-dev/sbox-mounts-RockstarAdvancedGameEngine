using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RageMounts.Core.World;

/// <summary>Where one of the models of RDR1's map is, and where the textures it doesn't have itself are.</summary>
/// <param name="Folder">The folder it's in, for names that several have. Null for most.</param>
/// <param name="Hash">Which model to take from the file, or zero for whichever is first.</param>
/// <param name="Textures">Texture files, by name, in the order to look in.</param>
internal sealed record RdrPart( string File, string Folder, uint Hash, string[] Textures );

/// <summary>A square of the map and the file that says what grows in it.</summary>
/// <param name="Size">How many metres it is along each side.</param>
/// <param name="Deep">The same along its other side, if that's something else.</param>
internal sealed record RdrField( string File, bool Grass, float X, float Z, float Size, float Deep = 0 );

/// <summary>
/// Makes one map of all of New Austin, West Elizabeth and Nuevo Paraíso. The ground is squares within bigger squares. On it are
/// places, each made of sectors, usually one for every building and another for what's in it.
/// </summary>
internal sealed class FrontierMap
{
	/// <summary>Metres from which a town's buildings, and then what they're made of, take over from what stands in for them.</summary>
	const float TownSight = 600, BuildingSight = 95, LandSight = 170;
	/// <summary>How many times its own size away a square of ground gives way to four smaller ones.</summary>
	const float GroundSight = 2.6f;
	const float PropSight = 110, WholeMap = 20_000;

	/// <summary>Whether the game has a file by this name.</summary>
	public Func<string, bool> Has { get; init; }
	/// <summary>Reads a place's index, or null.</summary>
	public Func<string, RdrSector> Read { get; init; }
	/// <summary>The texture files a model or sector shares with others.</summary>
	public Func<string, string[]> Shared { get; init; }
	/// <summary>Reads all the water on some squares of ground, given by their corner in metres. Null if that's not wanted.</summary>
	public Func<List<(int X, int Z)>, RdrWater> ReadWater { get; init; }
	/// <summary>Whether a place is another version of one that's there already.</summary>
	public Func<string, bool> IsOther { get; init; }

	readonly List<WorldKind> kinds = [];
	readonly Dictionary<(string, string, uint), int> kindOf = [];
	readonly List<WorldNode> nodes = [];
	readonly List<int> roots = [];
	readonly List<WorldPlace> places = [];
	readonly List<(RVec3 Min, RVec3 Max)> shores = [];

	/// <summary>Every sector there's something in, found while making the map.</summary>
	public List<(string Place, RdrSector Sector)> Sectors { get; } = [];
	/// <summary>Everything that says what grows where, found while making the map.</summary>
	public List<RdrField> Fields { get; } = [];

	public WorldMap Build( IReadOnlyList<RdrGround> ground )
	{
		AddGround( ground );
		foreach ( var (name, sector) in EveryPlace().ToArray() ) AddPlace( name, sector );
		FindFields();
		var water = ReadWater?.Invoke( Shores() );
		return new WorldMap
		{
			Name = "New Austin, West Elizabeth and Nuevo Paraíso",
			Kinds = [.. kinds],
			Rooms = [.. Sectors.Select( x => x.Sector ).Where( s => s.Name.Contains( "interior" ) || s.Name.EndsWith( "_int" ) || s.Name.Contains( "_int_" ) )
				.Select( s => new WorldRoom( RageHash.Of( s.Name ), s.Name, RVec3.Zero, RQuat.Identity, (s.Min + s.Max) * 0.5f, (s.Max - s.Min) * 0.5f ) )],
			Nodes = nodes.ToArray(),
			Roots = [.. roots],
			Places = [.. places.OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase )],
			Water = water is null ? [] : [.. water.Pools],
			Shores = water?.Surface
		}.Sorted();
	}

	int Kind( RdrPart part, string name, RVec3 middle, float radius, bool far )
	{
		var key = (part.File, part.Folder, part.Hash);
		if ( kindOf.TryGetValue( key, out var known ) ) return known;
		kinds.Add( new WorldKind { Name = name, Hash = part.Hash, Source = part, Middle = middle, Radius = radius, IsFar = far, Door = part.File.EndsWith( ".wft" ) && IsDoor( name ) } );
		return kindOf[key] = kinds.Count - 1;
	}

	static WorldNode Boxed( RVec3 min, RVec3 max )
	{
		var half = (max - min) * 0.5f;
		return new() { Kind = -1, Rotation = RQuat.Identity, Scale = 1, Middle = (min + max) * 0.5f, Half = half, Radius = MathF.Sqrt( half.LengthSquared ), Apart = true };
	}

	void AddGround( IReadOnlyList<RdrGround> squares )
	{
		if ( squares.Count == 0 ) return;
		var levels = squares.GroupBy( x => x.Level ).ToDictionary( x => x.Key, x => x.ToDictionary( s => (s.X, s.Z) ) );
		var top = levels.Keys.Max();
		var next = new Queue<(int Node, RdrGround Square)>();
		WorldNode Node( RdrGround s ) => Boxed( s.Min, s.Max ) with
		{
			Kind = Kind( new RdrPart( s.File, s.Folder, s.Model, [.. s.Textures.Select( x => $"{x}.wtd" )] ), $"ground_{s.Level}_{s.X}_{s.Z}", (s.Min + s.Max) * 0.5f, MathF.Sqrt( (s.Max - s.Min).LengthSquared ) / 2, s.Level > 0 ),
			Reach = WholeMap, Split = s.Size * GroundSight
		};
		foreach ( var square in levels[top].Values )
		{
			roots.Add( nodes.Count );
			next.Enqueue( (nodes.Count, square) );
			nodes.Add( Node( square ) );
		}
		while ( next.Count > 0 )
		{
			var (parent, square) = next.Dequeue();
			var first = nodes.Count;
			if ( square.Level > 0 && levels.TryGetValue( square.Level - 1, out var finer ) )
			{
				var size = finer.Values.First().Size;
				for ( var x = square.X; x < square.X + square.Size; x += size )
					for ( var z = square.Z; z < square.Z + square.Size; z += size )
						if ( finer.TryGetValue( (x, z), out var child ) ) { next.Enqueue( (nodes.Count, child) ); nodes.Add( Node( child ) ); }
			}
			// The squares inside always cover as much as the one they're in, and the furthest corners of the map have none
			nodes[parent] = nodes[parent] with { First = first, Count = nodes.Count - first, Split = nodes.Count > first ? nodes[parent].Split : 0 };
		}
	}

	/// <summary>Its props say what they are in their name only. A bank's vault takes more than a push.</summary>
	internal static bool IsDoor( string prop ) => (prop.Contains( "door" ) || prop.Contains( "gate" )) && !prop.Contains( "vault" ) && !prop.Contains( "doorframe" );

	IEnumerable<(string Name, RdrSector Sector)> EveryPlace()
	{
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var next = new Queue<string>( ["swall"] );
		while ( next.Count > 0 )
		{
			var name = next.Dequeue();
			if ( !seen.Add( name ) || Read( name ) is not { } sector ) continue;
			if ( sector.Places.Count == 0 ) { yield return (name, sector); continue; }
			foreach ( var place in sector.Places ) if ( place.Name != name && !IsOther( place.Name ) ) next.Enqueue( place.Name );
		}
	}

	void AddPlace( string place, RdrSector whole )
	{
		var land = whole.All().Any( x => Has( $"{x.Name}_non-terrain.wvd" ) );
		var sectors = whole.Current().Where( x => x.Pieces.Count > 0 && !x.Name.Contains( "_ffa0" ) && !x.Name.Contains( "_base0" ) ).ToList();
		if ( place == "swwater" ) AddLakes( whole );
		if ( sectors.Count == 0 ) return;
		Sectors.AddRange( sectors.Select( x => (place, x) ) );

		string common = $"{place}.wvd", commonMed = $"{place}_med.wvd", low = $"{place}_vlow.wvd";
		RVec3 min = sectors[0].Min, max = sectors[0].Max;
		foreach ( var x in sectors )
		{
			min = new( MathF.Min( min.X, x.Min.X ), MathF.Min( min.Y, x.Min.Y ), MathF.Min( min.Z, x.Min.Z ) );
			max = new( MathF.Max( max.X, x.Max.X ), MathF.Max( max.Y, x.Max.Y ), MathF.Max( max.Z, x.Max.Z ) );
		}

		// A town has one model of all of it for when it's just a few roofs on the horizon
		var town = -1;
		if ( !land && Has( low ) )
		{
			town = nodes.Count;
			roots.Add( town );
			nodes.Add( Boxed( min, max ) with { Kind = Kind( new RdrPart( low, null, 0, [low, .. SharedBy( $"${place}_vlow" ), .. SharedBy( $"${place}" )] ), $"{place}_vlow", (min + max) * 0.5f, 0, true ), Reach = 4500, Split = TownSight, First = nodes.Count + 1, Count = sectors.Count } );
		}

		var starts = nodes.Count;
		foreach ( var sector in sectors )
		{
			var node = Boxed( sector.Min, sector.Max );
			node.Reach = town >= 0 ? TownSight * 2 : land ? 1400 : 1000;
			node.Split = land ? LandSight : BuildingSight;
			var file = Has( $"{sector.Name}_med.wvd" ) ? $"{sector.Name}_med.wvd" : Has( $"{sector.Name}_non-terrain_med.wvd" ) ? $"{sector.Name}_non-terrain_med.wvd" : null;
			// What's inside a building doesn't show from far enough away to need a simpler version of it
			if ( file is not null ) node.Kind = Kind( new RdrPart( file, null, 0, [commonMed, common, .. SectorTextures( sector.Name )] ), file[..^4], node.Middle, node.Radius, true );
			else node.Split = node.Reach = land ? 500 : 260;
			node.Minor = file is null || sector.Name.Contains( "props" );
			if ( town < 0 ) roots.Add( nodes.Count );
			nodes.Add( node );
		}
		for ( var i = 0; i < sectors.Count; i++ ) AddPieces( starts + i, sectors[i], common );
		AddName( place, sectors, (min + max) * 0.5f );
	}

	IEnumerable<string> SharedBy( string name ) => (Shared( name ) ?? []).Select( x => $"{x}.wtd" );
	IEnumerable<string> SectorTextures( string sector ) => SharedBy( $"${sector}" ).Concat( SharedBy( $"${sector}_non-terrain" ) );

	void AddPieces( int at, RdrSector sector, string common )
	{
		var file = Has( $"{sector.Name}.wvd" ) ? $"{sector.Name}.wvd" : Has( $"{sector.Name}_non-terrain.wvd" ) ? $"{sector.Name}_non-terrain.wvd" : null;
		string[] textures = [common, .. SectorTextures( sector.Name )];
		var first = nodes.Count;
		foreach ( var piece in sector.Pieces )
		{
			if ( piece.IsProp )
			{
				// Marks where something could happen, and has nothing to see
				if ( piece.Name.StartsWith( "p_gen_locator" ) || piece.Name.StartsWith( "p_gen_hanglocator" ) || !Has( $"{piece.Name}.wft" ) ) continue;
				nodes.Add( new WorldNode
				{
					Kind = Kind( new RdrPart( $"{piece.Name}.wft", null, 0, [.. SharedBy( piece.Name ), .. textures] ), piece.Name, RVec3.Zero, 1, false ),
					Position = piece.Position, Rotation = piece.Rotation, Scale = 1, Middle = piece.Position, Radius = 1, Reach = PropSight, Apart = true, Minor = true
				} );
				continue;
			}
			if ( file is null ) continue;
			var size = MathF.Sqrt( (piece.Max - piece.Min).LengthSquared );
			var node = Boxed( piece.Min, piece.Max );
			node.Kind = Kind( new RdrPart( file, null, RageHash.Of( piece.Name ), textures ), piece.Name, node.Middle - piece.Position, node.Radius, false );
			(node.Position, node.Rotation) = (piece.Position, piece.Rotation);
			// The walls have to be there for as long as nothing stands in for them
			node.Reach = size > 5 ? nodes[at].Split + node.Radius * 2 + 60 : Math.Clamp( size * 30, 25, 130 );
			node.Minor = size <= 5;
			nodes.Add( node );
		}
		nodes[at] = nodes[at] with { First = first, Count = nodes.Count - first };
	}

	/// <summary>Remembers where the rivers and lakes are. The index of them only has the rocks in them, and a box round each.</summary>
	void AddLakes( RdrSector whole )
	{
		foreach ( var lake in whole.All() )
			if ( lake.Name != "swwater" && !lake.Name.Contains( "audio" ) && lake.Max.X > lake.Min.X ) shores.Add( (lake.Min, lake.Max) );
	}

	/// <summary>The squares of ground that could have water on them.</summary>
	List<(int X, int Z)> Shores()
	{
		const int size = RdrWater.Square, spare = 32;
		var result = new HashSet<(int, int)>();
		foreach ( var (min, max) in shores )
			for ( var x = (int)MathF.Floor( (min.X - spare) / size ) * size; x < max.X + spare; x += size )
				for ( var z = (int)MathF.Floor( (min.Z - spare) / size ) * size; z < max.Z + spare; z += size ) result.Add( (x, z) );
		return [.. result.Order()];
	}

	void FindFields()
	{
		const int half = 6144;
		foreach ( var (size, grass) in new[] { (256, false), (128, true) } )
			for ( var x = 0; x < half * 2; x += size )
				for ( var z = 0; z < half * 2; z += size )
				{
					var square = x.ToString( "x4", CultureInfo.InvariantCulture ) + z.ToString( "x4", CultureInfo.InvariantCulture );
					var file = grass ? $"grass_instancefile_{square}.wsg" : $"{square}_spd.wsp";
					if ( Has( file ) ) Fields.Add( new RdrField( file, grass, x - half, z - half, size ) );
				}
	}

	/// <summary>What the game calls its places, for those whose file doesn't quite say.</summary>
	static readonly Dictionary<string, string> Names = new( StringComparer.OrdinalIgnoreCase )
	{
		["agaveviejo"] = "Agave Viejo", ["armadillo"] = "Armadillo", ["aurorabasin"] = "Aurora Basin", ["barranca"] = "Barranca", ["battlefieldruins"] = "Battlefield Ruins", ["bearclaw"] = "Bearclaw Camp", ["beechershope"] = "Beecher's Hope",
		["benedictpoint"] = "Benedict Point", ["benedictpass"] = "Benedict Pass", ["blackwater"] = "Blackwater", ["brittlebushtrawl"] = "Brittlebush Trawl", ["brokentree"] = "Broken Tree", ["campomiradabefore"] = "Campo Mirada", ["casamadrugada"] = "Casa Madrugada",
		["chuparosa"] = "Chuparosa", ["cochinay"] = "Cochinay", ["coots"] = "Coot's Chapel", ["critchleyranch"] = "Critchley's Ranch", ["cuevaseco"] = "Cueva Seca", ["elmatadero"] = "El Matadero", ["escalara"] = "Escalera", ["fillmoretunnel"] = "Fillmore Tunnel",
		["fortdiego"] = "Fort Diego", ["fortmercer"] = "Fort Mercer", ["gaptoothbreach"] = "Gaptooth Breach", ["greenhollow"] = "Greenhollow", ["hamlinspassing"] = "Hamlin's Passing", ["hangingrock"] = "Hanging Rock", ["hennigansranch"] = "MacFarlane's Ranch",
		["lagunaborrego"] = "Laguna Borrego", ["lakedonjulio"] = "Lake Don Julio", ["lashermanas"] = "Las Hermanas", ["manzanita"] = "Manzanita Post", ["mercerstation"] = "Mercer Station", ["mescalero"] = "Mescalero", ["nosalida"] = "Nosalida",
		["oddfellowsrest"] = "Odd Fellow's Rest", ["pikesbasin"] = "Pike's Basin", ["plainview"] = "Plainview", ["platagrande"] = "Plata Grande", ["pleasancehouse"] = "Pleasance House", ["primeroquebrada"] = "Primera Quebrada", ["puertocuchillo"] = "Puerto Cuchillo",
		["ranchopolvo"] = "Rancho Polvo", ["rathskellerfork"] = "Rathskeller Fork", ["ridgewoodfarm"] = "Ridgewood Farm", ["riodeltoro"] = "Rio del Toro", ["scratchingpost"] = "Scratching Post", ["sepulcro"] = "Sepulcro", ["sidewindergulch"] = "Sidewinder Gulch",
		["silentstead"] = "Silent Stead", ["solomonsfolly"] = "Solomon's Folly", ["stillwatercreek"] = "Stillwater Creek", ["tannersreach"] = "Tanner's Reach", ["tesoroazul"] = "Tesoro Azul", ["thieveslanding"] = "Thieves' Landing", ["torquemada"] = "Torquemada",
		["tumbleweed"] = "Tumbleweed", ["twinrocks"] = "Twin Rocks", ["twocrows"] = "Two Crows", ["unionpacific"] = "Pacific Union Railroad Camp", ["ventersplace"] = "Venter's Place", ["warthingtons"] = "Warthington Ranch", ["wreckserendipity"] = "Wreck of the Serendipity"
	};

	static readonly string[] Outdoors = ["hitch", "trough", "streetlamp", "lamppost", "campfire", "fence", "barrel", "wagon", "crate", "haypile", "lumber"];

	/// <summary>Somewhere to stand there: beside what's usually out in the open, nearest the middle.</summary>
	void AddName( string place, List<RdrSector> sectors, RVec3 middle )
	{
		if ( !Names.TryGetValue( place, out var name ) ) return;
		var props = sectors.SelectMany( x => x.Pieces ).Where( x => x.IsProp );
		var best = props.OrderBy( x => Array.FindIndex( Outdoors, x.Name.Contains ) is var i && i is >= 0 and < 3 ? 0 : i >= 0 ? 1 : 2 ).ThenBy( x => (x.Position - middle).LengthSquared ).Select( x => (RVec3?)x.Position ).FirstOrDefault();
		places.Add( new WorldPlace( name, (best ?? middle) + new RVec3( 1.5f, 0.5f, 1.5f ), 0 ) );
	}
}
