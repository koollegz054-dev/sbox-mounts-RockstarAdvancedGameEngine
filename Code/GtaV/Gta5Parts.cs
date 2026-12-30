using System.Text;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaV;

/// <summary>
/// GTA V's other map. North Yankton lies out in the sea off San Andreas, and is only there in two missions. Which pieces of it each of
/// them asks for, the hour and the weather are from the missions' own scripts, prologue1 and michael1.
/// </summary>
public sealed partial class Gta5Mount
{
	/// <param name="File">What it's called in the list of maps.</param>
	/// <param name="Start">Where on it to start, in the game's metres.</param>
	/// <param name="Hour">What time it is there, and what weather, for whoever hasn't picked one.</param>
	/// <param name="Pieces">What it's made of, or null for everything that's always there.</param>
	/// <param name="Scenes">What the cutscenes that happen on it are called to begin with.</param>
	sealed record MapPart( string File, string Name, RVec3 Start, float Hour, string Weather, string[] Pieces, string Scenes, (string Name, float X, float Y, float Z)[] Places );

	/// <summary>What both missions have.</summary>
	const string Yankton = """
		prologue01 prologue01c prologue01d prologue01e prologue01f prologue01g prologue01h prologue01i prologue01j prologue01k prologue01z prologue02 prologue03 prologue03b prologue04 prologue04b
		prologue05 prologue05b prologue06 prologue06b prologuerd prologuerdb prologue_occl plg_occl_00
		""";
	/// <summary>Metres to the east and north between which it lies.</summary>
	static readonly (float West, float East, float South, float North) YanktonSpan = (1300, 8800, -7100, -3100);

	static string[] Named( string names ) => names.Split( [' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries );

	static readonly MapPart[] MapParts =
	[
		new( "los_santos", "Los Santos", new( -14, -1455, 31 ), 10.4f, "extrasunny", null, null, null ),
		// The money's in the depot, there's a tree by the railway that's still standing, and nobody's been buried yet but the one whose funeral it is
		new( "north_yankton_prologue", "North Yankton, Prologue", new( 5330, -5188.5f, 82 ), 6, "snow", [.. Named( Yankton ), .. Named( "prologue06_int prologue04_cover prologue03_grv_fun des_protree_start" )], "pro_",
		[
			("Bobcat Security depot", 5330, -5188.5f, 82), ("Inside the depot", 5304, -5190, 83), ("The road out of town", 5150, -5120, 80), ("Railway crossing", 3531, -4723, 112), ("Ludendorff", 3360, -4850, 112),
			("Ludendorff cemetery", 3245, -4698, 113), ("The funeral", 3262, -4584, 118)
		] ),
		// Nine years on: the depot is boarded up, and the grave is open
		new( "north_yankton_bury_the_hatchet", "North Yankton, Bury the Hatchet", new( 3245, -4698, 113 ), 22, "snowlight", [.. Named( Yankton ), .. Named( "prologue_m2_door prologue06_pannel prologue03_grv_dug prologue_grv_torch" )], "mic_1_",
		[
			("Ludendorff cemetery", 3245, -4698, 113), ("The open grave", 3262, -4579, 118), ("Ludendorff", 3360, -4850, 112), ("Railway crossing", 3531, -4723, 112), ("The road into town", 4300, -5060, 108),
			("Bobcat Security depot", 5330, -5188.5f, 82)
		] )
	];

	int part;
	MapPart Open => MapParts[part];
	bool InYankton => part > 0;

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
				(part, world, grass, mapSheet, sheetPart) = (value, null, null, null, (-1, -1, null));
			}
		}
	}

	internal override string WorldName => Open.Name;
	internal override RVec3 WorldStart => Open.Start;
	internal override string NameOf( int which ) => MapParts[Math.Clamp( which, 0, MapParts.Length - 1 )].Name;
	internal override RVec3 StartOf( int which ) => MapParts[Math.Clamp( which, 0, MapParts.Length - 1 )].Start;
	private protected override (string File, ResourceLoader Loader)? WorldScene => (MapParts[0].File, new WorldSceneLoader<Gta5Mount>());
	private protected override IEnumerable<(string File, ResourceLoader Loader)> MoreScenes => MapParts.Skip( 1 ).Select( ( x, i ) => (x.File, (ResourceLoader)new WorldSceneLoader<Gta5Mount> { Part = i + 1 }) );

	static bool IsYankton( RVec3 place ) => place.X > YanktonSpan.West && place.X < YanktonSpan.East && place.Y > YanktonSpan.South && place.Y < YanktonSpan.North && place.Z > 40;
	/// <summary>A scene that happens on the other map has a stage of its own.</summary>
	internal override bool Covers( RVec3 place, string scene ) => IsYankton( place ) == InYankton && (!InYankton || scene is null || VersionFor( scene ) == Open);
	/// <summary>Which of the two a cutscene belongs to. Some don't say, and are at home in either.</summary>
	MapPart VersionFor( string scene ) => MapParts.FirstOrDefault( x => x.Scenes is not null && scene.StartsWith( x.Scenes, StringComparison.OrdinalIgnoreCase ) ) ?? (InYankton ? Open : MapParts[1]);

	/// <summary>The names of all pieces of one of them, with what stands in for each from further away.</summary>
	static HashSet<uint> PiecesOf( MapPart which ) => [.. which.Pieces.SelectMany( x => new[] { x, x + "_lod" } ).Select( RageHash.Of )];

	/// <summary>
	/// What's solid in a piece of the map goes by its name and a number, and is only there when it is. So this finds what belongs to
	/// pieces that aren't.
	/// </summary>
	static HashSet<uint> SolidsOf( IEnumerable<string> pieces )
	{
		const int most = 80;
		return [.. pieces.SelectMany( x => Enumerable.Range( 0, most ).Select( n => RageHash.Of( $"{x}_{n}" ) ) )];
	}

	// ---- The small map

	/// <summary>Metres each piece of it is across, and where the first one starts.</summary>
	const float YanktonPiece = 400, YanktonWest = 1200, YanktonNorth = -3000;

	RoadMap yanktonRoads;
	/// <summary>The game has no picture of it, so its roads are drawn from where the traffic goes.</summary>
	MapSheet YanktonSheet() => new( YanktonWest, YanktonNorth, YanktonPiece, 19, 11, ( x, y ) =>
	{
		RoadMap roads;
		lock ( worldLock ) roads = yanktonRoads ??= Try( "its roads", ReadRoads );
		return roads is null ? null : StateSheet.Roads( roads, YanktonWest + x * YanktonPiece, YanktonNorth - y * YanktonPiece, YanktonPiece );
	} );
}
