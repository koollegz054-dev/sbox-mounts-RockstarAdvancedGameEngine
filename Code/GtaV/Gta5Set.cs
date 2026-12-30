using System.Text;
using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaV;

/// <summary>What stands around GTA V's cutscenes, which is whatever its map and interiors have there.</summary>
public sealed partial class Gta5Mount
{
	/// <summary>Metres around a camera that everything's there for, whichever way it looks, and how many things at most there are for one shot.</summary>
	const float AllAround = 14;
	static int SetBudget => Gameplay.Room.IsSmall ? 520 : 750;
	/// <summary>How large something has to look to count, as its size over how far away it is. That's about fifteen dots of a screen.</summary>
	const float Least = 0.008f;

	/// <summary>Where a shot's camera is at some moment, and what's to be seen from there.</summary>
	/// <param name="Wide">Half the angle from one corner of the picture to the other, in radians.</param>
	readonly record struct View( RVec3 At, RVec3 Ahead, float Wide );

	readonly object mapLock = new();
	Dictionary<uint, Type7> types;
	bool mapOpen;
	List<(uint Name, RVec3 Min, RVec3 Max)> boxes;
	List<(Placed7 Place, RVec3 Min, RVec3 Max)> interiors;
	/// <summary>Texture dictionaries that carry on in another one.</summary>
	Dictionary<uint, uint> parents;
	/// <summary>Pieces of the map that have been read, as one shot after the other uses the same.</summary>
	readonly Dictionary<uint, Map7> read = [];

	/// <summary>Opens everything that's on the map, the first time any of it is needed.</summary>
	void OpenMap()
	{
		lock ( mapLock )
		{
			if ( mapOpen ) return;
			var times = new LoadTimes();
			var opened = times.Measure( "archives", () => store.OpenMore( x => IsMap( x ) ) );
			(boxes, interiors) = ([], []);
			if ( Data( "gta5_cache_y", ".dat" ) is { } cache )
				times.Measure( "places", () => Try( cache.Name, () => { var data = cache.Read(); (boxes, interiors) = (Map7Reader.ReadExtents( data ), Map7Reader.ReadInteriors( data )); return true; } ) );
			parents = [];
			if ( store.Find( "gtxd", ".ymt" ) is { } shared )
				times.Measure( "textures", () => Try( shared.Name, () =>
				{
					foreach ( var pair in MetaText.Read( shared.Read() ).Items( "txdRelationships" ) )
						if ( pair["child"].Text is { Length: > 0 } child && pair["parent"].Text is { Length: > 0 } parent ) parents[RageHash.Of( child )] = RageHash.Of( parent );
					return true;
				} ) );
			mapOpen = true;
			Say( $"opened {opened} archives of the map, with {boxes.Count} pieces of map, {interiors.Count} interiors and {parents.Count} shared textures in {times}" );
		}
	}

	static bool IsMap( string path )
	{
		bool Has( string part ) => path.Contains( part, StringComparison.OrdinalIgnoreCase );
		if ( Has( "/dlcpacks/mp" ) || Has( "/dlc_patch/" ) ) return false;
		return Has( "/levels/" ) || Has( "/models/cdimages/" );
	}

	/// <summary>A few hundred models don't say which texture dictionary is theirs. It's the one most of those listed along with them have.</summary>
	static List<Type7> Placeable( List<Type7> types )
	{
		if ( types.TrueForAll( x => x.Textures != 0 || x.IsInterior ) ) return types;
		var usual = types.Where( x => x.Textures != 0 ).GroupBy( x => x.Textures ).OrderByDescending( x => x.Count() ).Select( x => x.Key ).FirstOrDefault();
		return [.. types.Select( x => x.Textures != 0 || x.IsInterior ? x : x with { Textures = usual } )];
	}

	/// <summary>What all of the map's models are. There are 130,000 of them, so that's a few seconds the first time.</summary>
	Dictionary<uint, Type7> Types()
	{
		OpenMap();
		lock ( mapLock )
		{
			if ( types is not null ) return types;
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var files = store.All( ".ytyp" ).Select( x => x.Path[..^5] ).Distinct().ToArray();
			var read = new List<Type7>[files.Length];
			SideBySide( files.Length, i => read[i] = store.Find( files[i], ".ytyp" ) is { } file ? Try( file.Name, () => file.Take( r => Placeable( Map7Reader.ReadTypes( r ) ) ), [] ) : [] );
			types = new( read.Sum( x => x?.Count ?? 0 ) );
			foreach ( var type in read.Where( x => x is not null ).SelectMany( x => x ) ) types[type.Name] = type;
			Say( $"it has {types.Count} models. Read in {timer.Elapsed.TotalSeconds:0.0} s" );
			return types;
		}
	}

	Type7 FindType( uint name ) => Types().GetValueOrDefault( name );

	/// <summary>The files of one of the map's models, or null if the game hasn't got it.</summary>
	(RageFile File, List<RageFile> Textures)? ThingOf( uint model, string name = null )
	{
		var type = FindType( model );
		var file = type is { Dictionary: not 0 } ? store.Find( type.Dictionary, ".ydd" ) : null;
		file ??= store.Find( model, type?.Kind == 1 ? ".yft" : ".ydr" ) ?? store.Find( model, type?.Kind == 1 ? ".ydr" : ".yft" ) ?? store.Find( model, ".ydd" );
		if ( file is null ) return null;
		return (file, TexturesOf( type?.Textures ?? model ));
	}

	/// <summary>A texture dictionary and those it carries on in.</summary>
	List<RageFile> TexturesOf( uint name )
	{
		var textures = new List<RageFile>();
		for ( var steps = 0; name != 0 && steps < 6; steps++, name = parents.GetValueOrDefault( name ) )
			if ( store.Find( name, ".ytd" ) is { } found ) textures.Add( found );
		return textures;
	}

	internal override List<SetModel> FindSet( CutsceneDescription scene, CutsceneSection section )
	{
		var chosen = Seen( Sights( section ), section.Offset, scene.Name );
		chosen.RemoveAll( p => section.Hidden.Any( h => h.Model is not null && RageHash.Of( h.Model ) == p.Thing.Type && (h.Position - p.Thing.Position).LengthSquared <= h.Radius * h.Radius ) );
		var result = new List<SetModel>();
		var missing = 0;
		foreach ( var group in chosen.GroupBy( x => (x.Thing.Type, x.Thing.Tint) ) )
		{
			if ( ThingOf( group.Key.Type ) is not var (file, textures) ) { missing++; continue; }
			var name = store.NameOf( group.Key.Type ) ?? $"{group.Key.Type:x8}";
			// A few that only cast a shadow don't say so
			if ( name.Contains( "shad_proxy" ) || name.Contains( "shadowbox" ) || name.Contains( "shadowproxy" ) ) continue;
			result.Add( new SetModel( name, group.Key.Type, file, textures, [.. group.Select( x => x.Thing ).Select( p => ModelFactory.ToTransform( Axes, p.Position - section.Offset, p.Rotation ).WithScale( new Vector3( p.Scale.Y, p.Scale.X, p.Scale.Z ) ) )] ) { Size = group.Max( x => x.Size ), Tint = group.Key.Tint } );
		}
		if ( missing > 0 ) Warn( $"'{scene.Name}' has no file for {missing} set models" );
		return result;
	}

	internal override MapChanges FindChanges( WorldMap map, CutsceneDescription scene, CutsceneSection section ) => new( [], [] );

	/// <summary>Where the camera goes in a part of a scene.</summary>
	List<View> Sights( CutsceneSection section )
	{
		var result = new List<View>();
		var camera = CutsceneTimeline.Resolve( Clips( section.ClipDictionary ), section.CameraClip, section.CameraCues, section );
		var step = Math.Max( 0.4f, section.Duration / 60 );
		var half = section.Heading * MathF.PI / 360;
		var turn = new RQuat( 0, 0, MathF.Sin( half ), MathF.Cos( half ) );
		for ( var time = 0.02f; time < section.Duration; time += step )
		{
			if ( CutsceneTimeline.At( camera, time ) is not { } playing || CameraShot.Read( playing.Clip, Game, time - playing.Start ) is not { } shot ) continue;
			// To the corner of a picture that's much wider than it's tall, with some to spare for screens that are wider still
			var up = MathF.Tan( Math.Clamp( shot.FieldOfView, 2, 120 ) * MathF.PI / 360 );
			var sight = new View( section.Offset + turn.Rotate( shot.Position ), turn.Rotate( shot.Forward ), MathF.Atan( up * 2.2f ) + 0.05f );
			// It's mostly still from one moment to the next
			if ( result.Count > 0 && result[^1] is var last && (last.At - sight.At).LengthSquared < 0.25f && Dot( last.Ahead, sight.Ahead ) > 0.996f && MathF.Abs( last.Wide - sight.Wide ) < 0.05f ) continue;
			result.Add( sight );
		}
		// All around the middle of it, if nothing's known about the camera
		if ( result.Count == 0 ) result.Add( new( section.Offset + new RVec3( 0, 0, 1.5f ), new( 0, 1, 0 ), MathF.PI ) );
		return result;
	}

	static float Dot( RVec3 a, RVec3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

	Map7 Piece( uint name )
	{
		lock ( mapLock ) if ( read.TryGetValue( name, out var known ) ) return known;
		var made = store.Find( name, ".ymap" ) is { } file ? Try( file.Name, () => file.Take( r => Map7Reader.ReadMap( r ) ) ) : null;
		lock ( mapLock )
		{
			if ( read.Count > 600 ) read.Clear();
			return read[name] = made;
		}
	}

	/// <summary>
	/// Everything there is to see in a shot, inside and out. The game has up to four simpler versions of its city for further
	/// away, each made of fewer things than the last, and which it uses depends on how far off it is.
	/// </summary>
	/// <param name="middle">Where the people are.</param>
	/// <param name="scene">What it's called, as two missions have a different idea of what's in North Yankton.</param>
	List<(Placed7 Thing, float Size)> Seen( List<View> sights, RVec3 middle, string scene )
	{
		OpenMap();
		var types = Types();
		var found = new List<(Placed7 Thing, float Size)>();
		float Away( RVec3 place ) { var least = float.MaxValue; foreach ( var x in sights ) least = Math.Min( least, (x.At - place).LengthSquared ); return MathF.Sqrt( least ); }
		// How large it looks at most, or nothing if it's never in the picture
		float Size( RVec3 centre, float radius )
		{
			var most = 0f;
			foreach ( var x in sights )
			{
				var off = centre - x.At;
				var away = MathF.Sqrt( off.LengthSquared );
				if ( away - radius > AllAround && MathF.Acos( Math.Clamp( Dot( off, x.Ahead ) / away, -1, 1 ) ) > x.Wide + MathF.Asin( Math.Min( 1, radius / away ) ) ) continue;
				most = Math.Max( most, radius / Math.Max( away, Math.Max( radius, 0.5f ) ) );
			}
			return most;
		}
		void Add( Placed7 thing, Type7 type, float least = Least )
		{
			// What's only there at night would shine in the middle of the day
			if ( !thing.IsSeen || type.IsInterior || type.Hours != 0 && (type.Hours >> 12 & 1) == 0 ) return;
			var larger = Math.Max( thing.Scale.X, thing.Scale.Z );
			if ( Size( thing.Position + thing.Rotation.Rotate( type.Center * larger ), type.Radius * larger ) is var size && size >= least ) found.Add( (thing, size) );
		}

		// Whether a stand-in has given way to what it stands in for
		var given = new Dictionary<Placed7, bool>( ReferenceEqualityComparer.Instance );
		bool Given( Placed7 x ) => given.TryGetValue( x, out var known ) ? known : given[x] = x.Children > 0 && Away( x.Position ) <= x.ChildReach;

		static bool Holds( RVec3 min, RVec3 max, float by, RVec3 at ) => at.X >= min.X - by && at.X <= max.X + by && at.Y >= min.Y - by && at.Y <= max.Y + by && at.Z >= min.Z - by && at.Z <= max.Z + by;
		var pieces = new List<Map7>();
		foreach ( var (name, min, max) in boxes ) if ( sights.Exists( x => Holds( min, max, 0, x.At ) ) && Piece( name ) is { } piece ) pieces.Add( piece );
		// What only a mission brings in isn't there, unless there's nothing else, as in the prologue
		var usual = pieces.Where( x => !x.Scripted ).ToList();
		if ( !usual.Exists( x => x.Things.Exists( t => t.IsReal && (t.Position - middle).LengthSquared < 45 * 45 ) ) )
		{
			var version = IsYankton( middle ) ? PiecesOf( VersionFor( scene ) ) : null;
			usual = version is null ? pieces : [.. pieces.Where( x => !x.Scripted || version.Contains( x.Name ) )];
		}
		var byName = new Dictionary<uint, Map7>();
		foreach ( var piece in usual ) byName[piece.Name] = piece;
		foreach ( var piece in usual )
			foreach ( var thing in piece.Things )
			{
				if ( thing.Sets is not null || !types.TryGetValue( thing.Type, out var type ) ) continue;
				var home = thing.ParentElsewhere ? byName.GetValueOrDefault( piece.Parent ) : piece;
				var stand = home is not null && thing.Parent >= 0 && thing.Parent < home.Things.Count ? home.Things[thing.Parent] : null;
				if ( stand is not null && !Given( stand ) || Given( thing ) ) continue;
				if ( stand is null && Away( thing.Position ) > (thing.Reach > 0 ? thing.Reach : type.Reach) ) continue;
				Add( thing, type );
			}
		foreach ( var (place, min, max) in interiors )
		{
			if ( !sights.Exists( x => Holds( min, max, 12, x.At ) ) || !types.TryGetValue( place.Type, out var inside ) || !inside.IsInterior ) continue;
			foreach ( var thing in inside.Contents.Concat( inside.Sets.Where( x => IsThere( x.Name ) ).SelectMany( x => x.Things ) ) )
				if ( types.TryGetValue( thing.Type, out var type ) ) Add( thing with { Position = place.Position + place.Rotation.Rotate( thing.Position ), Rotation = (place.Rotation * thing.Rotation).Normalized() }, type );
		}
		return [.. found.OrderByDescending( x => x.Size ).Take( SetBudget )];
	}

	/// <summary>
	/// Which things that come and go are in an interior as the story begins. The missions see to that, so these are the names
	/// they use for how everybody's home is at first.
	/// </summary>
	static readonly HashSet<uint> AtFirst = [.. new[]
	{
		"V_Michael_M_items", "V_Michael_D_items", "V_Michael_S_items", "V_Michael_L_items", "V_Michael_bed_tidy", "V_57_FranklinStuff", "V_57_GangBandana", "V_53_Agency_Blueprint", "V_19_Trevor_Mess"
	}.Select( RageHash.Of )];
	static bool IsThere( uint set ) => AtFirst.Contains( set );
}
