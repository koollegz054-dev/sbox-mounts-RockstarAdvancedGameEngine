using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RageMounts.Core.World;

/// <summary>
/// Makes one map of Liberty City out of its forty or so areas. Every building has a crude version for a distance, whole blocks
/// of those have a cruder one, and the placement files say which belongs to which.
/// </summary>
internal static class CityMap
{
	const int WplHeader = 68, WplItem = 48, BlockItem = 132, BlindItem = 388, MostHidden = 10;
	/// <summary>Metres outside a room from which what's in it is shown, and the furthest across a room anything needs to be seen.</summary>
	const float RoomReach = 55, RoomSight = 90;

	/// <param name="definitions">What every model is.</param>
	/// <param name="files">Every placement file: its name without the extension, and what's in it.</param>
	/// <param name="zones">The list of neighbourhoods, or null.</param>
	/// <param name="water">The list of water surfaces, or null.</param>
	/// <param name="walls">The list of boxes inside buildings that hide what's behind them, or null.</param>
	public static WorldMap Build( MapDefinitions definitions, IEnumerable<(string Name, byte[] Data)> files, string zones, string water, string walls )
	{
		var areas = new Dictionary<string, (List<Placement> Main, List<Placement> Streamed)>( StringComparer.OrdinalIgnoreCase );
		var blinds = new List<WorldBlind>();
		foreach ( var (name, data) in files )
		{
			ReadBlinds( data, blinds );
			var split = name.IndexOf( "_str", StringComparison.OrdinalIgnoreCase );
			var area = split > 0 ? name[..split] : name;
			if ( !areas.TryGetValue( area, out var known ) ) areas[area] = known = ([], []);
			(split > 0 ? known.Streamed : known.Main).AddRange( MapDefinitions.ReadWpl( data, RVec3.Zero, float.MaxValue ) );
		}

		var maker = new Maker( definitions );
		foreach ( var (main, streamed) in areas.Values ) maker.Add( main, streamed );
		var nodes = maker.Finish( out var roots );
		var spots = maker.Spots;
		return new WorldMap
		{
			Name = "Liberty City",
			ZUp = true,
			Kinds = [.. maker.Kinds],
			Nodes = nodes,
			Roots = roots,
			Rooms = [.. maker.Rooms],
			Blinds = [.. blinds],
			Places = Places( zones, spots ),
			Water = [.. ReadWater( water )],
			Walls = [.. ReadWalls( walls )]
		}.Sorted();
	}

	sealed class Maker( MapDefinitions definitions )
	{
		public readonly List<WorldKind> Kinds = [];
		/// <summary>Things that only ever stand on a pavement.</summary>
		public readonly List<RVec3> Spots = [];
		public readonly List<WorldRoom> Rooms = [];
		readonly Dictionary<uint, int> kindOf = [];
		readonly HashSet<int> far = [];
		readonly List<WorldNode> nodes = [];
		readonly List<int> roots = [];

		static readonly string[] OnPavements = ["hydrant", "parkmeter", "parkingmeter", "mailbox", "postbox", "newsvend", "cj_bin_", "bm_phonebox", "phonebox"];

		int KindOf( uint model )
		{
			if ( kindOf.TryGetValue( model, out var known ) ) return known;
			if ( definitions.FindArchetype( model ) is not { } type ) return kindOf[model] = -1;
			Kinds.Add( new WorldKind { Name = type.Name, Hash = model, Middle = type.Center, Radius = type.Radius, Source = type, Hours = type.Hours, Door = (type.Flags & Archetype.Swings) != 0, IsFar = type.Name.StartsWith( "lod" ) || type.Name.StartsWith( "slod" ) || type.Name.StartsWith( "superlod" ) } );
			return kindOf[model] = Kinds.Count - 1;
		}

		WorldNode? Node( Placement p, bool inside )
		{
			if ( !p.Position.IsFinite || KindOf( p.Model ) is var kind && kind < 0 ) return null;
			var type = (Archetype)Kinds[kind].Source;
			return new WorldNode
			{
				Kind = kind, Position = p.Position, Rotation = p.Rotation, Scale = 1, Middle = p.Position + p.Rotation.Rotate( type.Center ), Radius = type.Radius,
				Reach = p.Reach > 0 ? p.Reach : type.DrawDistance > 0 ? type.DrawDistance : Math.Clamp( type.Radius * 50, 40, 240 ), Apart = !inside
			};
		}

		public void Add( List<Placement> main, List<Placement> streamed )
		{
			// What each of the main file's stands in for. Those in the streamed files count from the main one too.
			var inside = new Dictionary<int, List<(Placement Place, int Main)>>();
			var top = new List<(Placement Place, int Main)>();
			void Sort( Placement p, int at )
			{
				if ( p.StandIn >= 0 && p.StandIn < main.Count && p.StandIn != at && definitions.FindInterior( p.Model ) is null )
				{
					if ( !inside.TryGetValue( p.StandIn, out var list ) ) inside[p.StandIn] = list = [];
					list.Add( (p, at) );
				}
				else top.Add( (p, at) );
			}
			for ( var i = 0; i < main.Count; i++ ) Sort( main[i], i );
			foreach ( var p in streamed ) Sort( p, -1 );

			// Interiors first come as one thing, which holds everything in them
			var next = new Queue<(int Node, int Main)>();
			foreach ( var (place, at) in top )
			{
				if ( definitions.FindInterior( place.Model ) is { } interior ) { AddRoom( place, interior ); continue; }
				if ( Node( place, inside: false ) is not { } node ) { foreach ( var orphan in At( at ) ) if ( Node( orphan.Place, false ) is { } alone ) Root( alone, orphan.Main ); continue; }
				Root( node, at );
			}
			while ( next.Count > 0 )
			{
				var (parent, at) = next.Dequeue();
				var first = nodes.Count;
				var split = 0f;
				foreach ( var (place, main1) in At( at ) )
				{
					if ( Node( place, inside: true ) is not { } child ) continue;
					split = MathF.Max( split, child.Reach );
					nodes.Add( child );
					if ( main1 >= 0 && inside.ContainsKey( main1 ) ) next.Enqueue( (nodes.Count - 1, main1) );
				}
				if ( nodes.Count == first ) continue;
				for ( var i = first; i < nodes.Count; i++ ) if ( nodes[i].Reach < split * 0.85f ) nodes[i] = nodes[i] with { Minor = true };
				nodes[parent] = nodes[parent] with { First = first, Count = nodes.Count - first, Split = split };
				far.Add( nodes[parent].Kind );
			}

			List<(Placement Place, int Main)> At( int at ) => at >= 0 && inside.TryGetValue( at, out var list ) ? list : [];
			void Root( WorldNode node, int at )
			{
				roots.Add( nodes.Count );
				nodes.Add( node );
				if ( at >= 0 && inside.ContainsKey( at ) ) next.Enqueue( (nodes.Count - 1, at) );
				if ( OnPavements.Any( Kinds[node.Kind].Name.Contains ) ) Spots.Add( node.Position );
			}
		}

		/// <summary>An interior. Nothing in it is even loaded until you're next to it.</summary>
		void AddRoom( Placement place, Interior interior )
		{
			// Stored the right way round, unlike everything else. See MapDefinitions.Expand.
			var turn = place.Rotation.Inverse();
			var contents = new List<WorldNode>();
			RVec3 min = new( float.MaxValue, float.MaxValue, float.MaxValue ), max = min * -1;
			foreach ( var c in interior.Contents )
			{
				if ( Node( new Placement( c.Model, place.Position + turn.Rotate( c.Position ), (turn * c.Rotation).Normalized() ), inside: false ) is not { } node ) continue;
				var type = (Archetype)Kinds[node.Kind].Source;
				if ( type.Name.StartsWith( "lod" ) ) continue;
				node.Reach = MathF.Min( node.Reach, RoomSight );
				node.Minor = true;
				contents.Add( node );
				for ( var i = 0; i < 8; i++ )
				{
					var corner = node.Position + node.Rotation.Rotate( new( (i & 1) == 0 ? type.Min.X : type.Max.X, (i & 2) == 0 ? type.Min.Y : type.Max.Y, (i & 4) == 0 ? type.Min.Z : type.Max.Z ) );
					min = new( MathF.Min( min.X, corner.X ), MathF.Min( min.Y, corner.Y ), MathF.Min( min.Z, corner.Z ) );
					max = new( MathF.Max( max.X, corner.X ), MathF.Max( max.Y, corner.Y ), MathF.Max( max.Z, corner.Z ) );
				}
			}
			if ( contents.Count == 0 ) return;
			roots.Add( nodes.Count );
			var half = (max - min) * 0.5f;
			Rooms.Add( new( place.Model, interior.Name, place.Position, turn, (min + max) * 0.5f, half ) );
			nodes.Add( new WorldNode { Kind = -1, Position = place.Position, Rotation = turn, Scale = 1, Middle = (min + max) * 0.5f, Half = half, Radius = MathF.Sqrt( half.LengthSquared ), Reach = RoomReach, Split = RoomReach, First = nodes.Count + 1, Count = contents.Count, Apart = true } );
			nodes.AddRange( contents );
		}

		public WorldNode[] Finish( out int[] top )
		{
			// A model that others take over from is one for a distance, whatever it's called
			foreach ( var kind in far )
				if ( kind >= 0 && !Kinds[kind].IsFar )
					Kinds[kind] = new WorldKind { Name = Kinds[kind].Name, Hash = Kinds[kind].Hash, Middle = Kinds[kind].Middle, Radius = Kinds[kind].Radius, Source = Kinds[kind].Source, Hours = Kinds[kind].Hours, IsFar = true };
			top = [.. roots];
			return [.. nodes];
		}
	}

	/// <summary>The boxes from inside which some of the simpler models can't be seen. They're in placement files of their own.</summary>
	static void ReadBlinds( byte[] file, List<WorldBlind> result )
	{
		if ( file.Length < WplHeader ) return;
		int U( int at ) => BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( at ) );
		float F( int at ) => BinaryPrimitives.ReadSingleLittleEndian( file.AsSpan( at ) );
		int placed = U( 4 ), count = U( 40 ), blocks = U( 64 );
		// Only the files that hold nothing else have been worked out
		if ( placed != 0 || count <= 0 || blocks < 0 || WplHeader + (long)blocks * BlockItem + (long)count * BlindItem > file.Length ) return;
		for ( var i = 0; i < count; i++ )
		{
			var at = WplHeader + blocks * BlockItem + i * BlindItem;
			var hidden = new uint[Math.Min( file[at + 24], (byte)MostHidden )];
			for ( var n = 0; n < hidden.Length; n++ ) hidden[n] = (uint)U( at + 28 + n * 4 );
			result.Add( new( new( F( at ), F( at + 4 ), F( at + 8 ) ), new( F( at + 12 ), F( at + 16 ), F( at + 20 ) ), hidden ) );
		}
	}

	/// <summary>The water's surfaces. Each line is four corners, a row at a time, with seven numbers for each.</summary>
	public static IEnumerable<WorldWater> ReadWater( string text )
	{
		foreach ( var line in (text ?? "").Split( '\n' ) )
		{
			var v = line.Split( [' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries );
			if ( v.Length < 28 ) continue;
			RVec3 Corner( int i ) => new( Number( v[i * 7] ), Number( v[i * 7 + 1] ), Number( v[i * 7 + 2] ) );
			var made = new WorldWater( Corner( 0 ), Corner( 1 ), Corner( 3 ), Corner( 2 ) );
			// Some lines are left over and have no size
			if ( (made.A - made.C).LengthSquared > 0.01f ) yield return made;
		}
	}

	/// <summary>
	/// The boxes that hide what's behind them. Each line is the middle and bottom, how wide it is both ways, how high, and how
	/// many degrees it's turned. A negative height goes down.
	/// </summary>
	public static IEnumerable<WorldWall> ReadWalls( string text )
	{
		foreach ( var line in (text ?? "").Split( '\n' ) )
		{
			var v = line.Split( ',', StringSplitOptions.TrimEntries );
			if ( v.Length < 7 ) continue;
			float wide = MathF.Abs( Number( v[3] ) ), deep = MathF.Abs( Number( v[4] ) ), high = Number( v[5] );
			// Most of the first ones are leftovers the size of a brick
			if ( MathF.Max( wide, deep ) < 2 || MathF.Abs( high ) < 2 ) continue;
			var (sin, cos) = MathF.SinCos( Number( v[6] ) * MathF.PI / 180 );
			yield return new( new( Number( v[0] ), Number( v[1] ), Number( v[2] ) + high / 2 ), new( wide / 2, deep / 2, MathF.Abs( high ) / 2 ), sin, cos );
		}
	}

	static float Number( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;

	/// <summary>What the game's short names for its neighbourhoods stand for.</summary>
	static readonly Dictionary<string, string> Neighbourhoods = new( StringComparer.OrdinalIgnoreCase )
	{
		["ACTIP"] = "Acter Industrial Park", ["ACTRR"] = "Acter", ["ALDCI"] = "Alderney City", ["ALSCF"] = "Alderney State Correctional Facility", ["BEECW"] = "Beechwood City", ["BEGGA"] = "Beachgate",
		["BERCH"] = "Berchem", ["BOAB"] = "BOABO", ["BOULE"] = "Boulevard", ["CASGC"] = "Castle Garden City", ["CASGR"] = "Castle Gardens", ["CERHE"] = "Cerveza Heights", ["CHAPO"] = "Chase Point",
		["CHISL"] = "Charge Island", ["CHITO"] = "Chinatown", ["CITH"] = "City Hall", ["COISL"] = "Colony Island", ["DOWTW"] = "Downtown", ["EAHOL"] = "East Holland", ["EASON"] = "Easton", ["EISLC"] = "East Island City",
		["ESHOO"] = "East Hook", ["FIISL"] = "Firefly Island", ["FIREP"] = "Firefly Projects", ["FISSN"] = "Fishmarket North", ["FISSO"] = "Fishmarket South", ["FORSI"] = "Fortside", ["FRANI"] = "Francis International Airport",
		["HAPIN"] = "Happiness Island", ["HATGA"] = "Hatton Gardens", ["HOBEH"] = "Hove Beach", ["INSTI"] = "Industrial", ["LANCA"] = "Lancaster", ["LANCE"] = "Lancet", ["LEFWO"] = "Leftwood", ["LITAL"] = "Little Italy",
		["LOWEA"] = "Lower Easton", ["LTBAY"] = "Little Bay", ["MEADH"] = "Meadow Hills", ["MEADP"] = "Meadows Park", ["MIDPA"] = "Middle Park", ["MIDPE"] = "Middle Park East", ["MIDPW"] = "Middle Park West", ["NOHOL"] = "North Holland",
		["NORMY"] = "Normandy", ["NORWO"] = "Northwood", ["NRTGA"] = "Northern Gardens", ["OUTL"] = "Outlook", ["PORTU"] = "Port Tudor", ["PUGAT"] = "Purgatory", ["ROTTH"] = "Rotterdam Hill", ["SCHOL"] = "Schottler",
		["STARJ"] = "Star Junction", ["STEIN"] = "Steinway", ["STHBO"] = "South Bohan", ["SUFFO"] = "Suffolk", ["SUTHS"] = "South Slopes", ["THPRES"] = "Presidents City", ["THTRI"] = "The Triangle", ["THXCH"] = "The Exchange",
		["TMEQU"] = "The Meat Quarter", ["TUDOR"] = "Tudor", ["VASIH"] = "Varsity Heights", ["WESDY"] = "Westdyke", ["WESMI"] = "Westminster", ["WILLI"] = "Willis"
	};

	/// <summary>What a neighbourhood is called, by its short name in the game's files, or null.</summary>
	public static string NameOf( string label ) => Neighbourhoods.GetValueOrDefault( label );

	/// <summary>Somewhere to stand in each neighbourhood: beside whatever is on a pavement nearest its middle.</summary>
	static WorldPlace[] Places( string zones, List<RVec3> spots )
	{
		var result = new Dictionary<string, (WorldPlace Place, float Size)>();
		foreach ( var line in (zones ?? "").Split( '\n' ) )
		{
			var v = line.Split( ',', StringSplitOptions.TrimEntries );
			if ( v.Length < 10 || !Neighbourhoods.TryGetValue( v[9], out var name ) ) continue;
			RVec3 min = new( Number( v[2] ), Number( v[3] ), 0 ), max = new( Number( v[5] ), Number( v[6] ), 0 );
			var middle = (min + max) * 0.5f;
			var size = MathF.Abs( (max.X - min.X) * (max.Y - min.Y) );
			// Some are in several pieces, and the biggest is the one people think of
			if ( result.TryGetValue( name, out var known ) && known.Size >= size || spots.Count == 0 ) continue;
			var best = spots.Where( x => x.X >= min.X && x.X <= max.X && x.Y >= min.Y && x.Y <= max.Y ).DefaultIfEmpty( RVec3.Zero ).MinBy( x => ((x - middle) with { Z = 0 }).LengthSquared );
			if ( best == RVec3.Zero ) continue;
			result[name] = (new WorldPlace( name, best + new RVec3( 1.2f, 1.2f, 0.5f ), 0 ), size);
		}
		return [.. result.Values.Select( x => x.Place ).OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase )];
	}
}
