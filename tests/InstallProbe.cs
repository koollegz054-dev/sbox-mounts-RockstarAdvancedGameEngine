using System.Diagnostics;
using Gta4SBoxCompatibility.Mounting;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Rdr1;

/// <summary>
/// Runs every reader over an installed game and counts what worked, grouping failures by reason. Nothing is written
/// and no game content is printed, only counts, file names and error messages, so the output is safe to share.
/// </summary>
static class InstallProbe
{
	sealed class Tally
	{
		public int Good, Bad;
		public readonly Dictionary<string, (int Count, string File, string Message)> Reasons = [];
	}

	static readonly SortedDictionary<string, Tally> Results = [];

	/// <summary>Skips opening every model, texture and sound, and only checks whether things can be found.</summary>
	public static bool Quick;

	/// <summary>Says what's being read on one line that updates in place. Goes to the error stream, so it stays out of saved output.</summary>
	static void Progress( string text )
	{
		if ( text.Length > 76 ) text = text[..76];
		Console.Error.Write( $"\r{text,-76}{(text.Length == 0 ? "\r" : "")}" );
	}

	static void Try( string kind, string file, Action action )
	{
		if ( !Results.TryGetValue( kind, out var tally ) ) Results[kind] = tally = new();
		try { action(); tally.Good++; }
		catch ( Exception e )
		{
			tally.Bad++;
			// Numbers vary per file, the shape of the message is what groups them
			var reason = $"{e.GetType().Name}: {new string( [.. e.Message[(e.Message.LastIndexOf( "|" ) + 1)..].Select( c => char.IsAsciiDigit( c ) ? '#' : c )] )}";
			reason = reason[..Math.Min( 140, reason.Length )];
			var known = tally.Reasons.GetValueOrDefault( reason );
			tally.Reasons[reason] = (known.Count + 1, known.File ?? Path.GetFileName( file ), known.Message ?? e.Message);
		}
	}

	static void Report( string title, Stopwatch timer )
	{
		Progress( "" );
		Console.WriteLine( $"\n== {title} ({timer.Elapsed.TotalSeconds:0}s)" );
		foreach ( var (kind, t) in Results )
		{
			Console.WriteLine( $"{kind,-26} ok {t.Good,6}   failed {t.Bad,6}" );
			var reasons = t.Reasons.OrderByDescending( x => x.Value.Count ).ToArray();
			foreach ( var (_, (count, file, message)) in reasons.Take( 8 ) ) Console.WriteLine( $"      {count,5}x {message[..Math.Min( 170, message.Length )]}  ({file})" );
			if ( reasons.Length > 8 ) Console.WriteLine( $"      and {reasons.Skip( 8 ).Sum( x => x.Value.Count )} more for {reasons.Length - 8} other reasons" );
		}
		foreach ( var (what, link) in Links )
			Console.WriteLine( $"{what,-34} found {link.Found,6} of {link.Total,6}{(link.Missing.Count == 0 ? "" : $"   missing e.g. {string.Join( ", ", link.Missing.Take( link.Show ) )}")}" );
		foreach ( var note in Notes ) Console.WriteLine( note );
		Results.Clear();
		Links.Clear();
		Notes.Clear();
	}

	sealed class Link
	{
		public int Found, Total, Show;
		public readonly HashSet<string> Missing = [];
	}

	static readonly SortedDictionary<string, Link> Links = [];
	static readonly List<string> Notes = [];

	/// <summary>Files opening isn't enough, this counts whether what they refer to can be found.</summary>
	static void Linked( string what, string name, bool found, int show = 6 )
	{
		if ( !Links.TryGetValue( what, out var link ) ) Links[what] = link = new() { Show = show };
		link.Total++;
		if ( found ) link.Found++; else link.Missing.Add( name ?? "(no name)" );
	}

	static RageModel Inspect( RageModel model )
	{
		foreach ( var material in model.Materials ) Linked( "materials naming a colour texture", model.Name, material.Diffuse is not null );
		return model;
	}

	static IEnumerable<string> Files( string root, string pattern ) =>
		Directory.EnumerateFiles( root, pattern, new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive } );

	public static void GtaIv( string root )
	{
		var timer = Stopwatch.StartNew();
		if ( !Directory.Exists( Path.Combine( root, "pc" ) ) && Directory.Exists( Path.Combine( root, "GTAIV", "pc" ) ) ) root = Path.Combine( root, "GTAIV" );
		var exe = Path.Combine( root, "GTAIV.exe" );
		byte[] key = null;
		Try( "archive key", exe, () => { using var s = File.OpenRead( exe ); key = ExecutableKey.GtaIv.Find( s ) ?? throw new InvalidDataException( "not found" ); } );

		var game = new GtaFiles { Executable = exe };
		var paths = Files( root, "*.img" ).Concat( Files( root, "*.rpf" ) ).ToArray();
		for ( var number = 0; number < paths.Length; number++ )
		{
			var path = paths[number];
			Progress( $"GTA IV {number + 1}/{paths.Length}, {timer.Elapsed.TotalMinutes:0.0} min: {Path.GetFileName( path )}" );
			var image = path.EndsWith( ".img", StringComparison.OrdinalIgnoreCase );
			var isAudio = path.Contains( "audio", StringComparison.OrdinalIgnoreCase );
			Try( image ? "img archives" : "rpf archives", path, () =>
			{
				using var stream = File.OpenRead( path );
				if ( image )
				{
					foreach ( var e in Img3Archive.ReadIndex( stream, () => key ).Entries )
					{
						if ( e.RawLength == 0 ) continue;
						game.Names.Add( e.Name );
						if ( e.Name.EndsWith( ".wad", StringComparison.OrdinalIgnoreCase ) ) game.Animations[Path.GetFileNameWithoutExtension( e.Name )] = (path, e.Offset, e.RawLength);
						if ( Quick && Path.GetExtension( e.Name ).ToLowerInvariant() is not (".cut" or ".wpl") ) continue;
						stream.Position = e.Offset;
						var data = new byte[e.RawLength];
						stream.ReadExactly( data );
						GtaFile( game, e.Name, data );
					}
					return;
				}
				using var s = File.OpenRead( exe );
				var index = Rpf2ArchiveIndexReader.Read( stream, s );
				foreach ( var e in index.Files ) (isAudio ? game.Audio : game.Names).Add( e.Name );
				if ( isAudio ) foreach ( var e in index.Files.Where( x => x.StoredSize > 0 ) ) if ( !game.Sounds.ContainsKey( e.Name ) || Path.GetFileName( path ).StartsWith( "cut", StringComparison.OrdinalIgnoreCase ) ) game.Sounds[e.Name] = (path, index, e);
				if ( Quick ) return;
				// Audio is most of the game, a sample shows whether it reads
				foreach ( var e in index.Files.Where( x => x.StoredSize > 0 ).Take( isAudio ? 12 : int.MaxValue ) )
				{
					var data = Rpf2ArchiveIndexReader.ReadPayload( stream, index, e, s );
					if ( isAudio ) Try( GtaAudio.IsStream( data ) ? "audio streams" : "audio banks", e.Path, () => { if ( GtaAudio.IsStream( data ) ) GtaAudio.ReadStream( data, maxSeconds: 5 ); else GtaAudio.ReadBank( data, x => throw new InvalidDataException( x ) ); } );
					else GtaFile( game, e.Name, data );
				}
			} );
		}
		var map = new MapDefinitions();
		foreach ( var path in Files( root, "*.ide" ) ) Try( "map definitions (.ide)", path, () => map.AddIde( File.ReadAllBytes( path ) ) );
		Progress( "" );
		Console.WriteLine( $"\n{map.Archetypes.Count} map models and {map.Interiors.Count} interiors defined" );
		LinkGtaCutscenes( game, map );
		Report( "Grand Theft Auto IV", timer );
	}

	sealed class GtaFiles
	{
		public readonly HashSet<string> Names = new( StringComparer.OrdinalIgnoreCase );
		public readonly HashSet<string> Audio = [];
		/// <summary>Where each sound file is, by name.</summary>
		public readonly Dictionary<string, (string Path, Rpf2ArchiveIndex Index, Rpf2Entry Entry)> Sounds = [];
		public string Executable;
		public readonly Dictionary<string, (string Path, long Offset, int Length)> Animations = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, HashSet<uint>> Clips = new( StringComparer.OrdinalIgnoreCase );
		public readonly List<CutsceneDescription> Scenes = [];
		public readonly List<(string Name, byte[] Data)> Placements = [];
	}

	static void LinkGtaCutscenes( GtaFiles game, MapDefinitions map )
	{
		var claimed = new HashSet<string>();
		var parts = new List<(string File, string Name, float Seconds)>();
		static string Hashed( string name ) => $"{RageHash.Of( name ):x8}";
		foreach ( var section in game.Scenes.SelectMany( x => x.Sections ) )
		{
			if ( section.ClipDictionary is null ) continue;
			var clips = game.Clips.GetValueOrDefault( section.ClipDictionary );
			Linked( "cutscene animation files", section.ClipDictionary, clips is not null || game.Names.Contains( section.ClipDictionary + ".wad" ) );
			if ( section.Audio is not null )
			{
				var file = GtaAudio.RecordingNames( section.Audio ).Select( Hashed ).FirstOrDefault( game.Audio.Contains );
				Linked( "cutscene recordings", section.Audio, file is not null, show: 150 );
				if ( file is null ) continue;
				claimed.Add( file );
				if ( GtaAudio.PartOf( section.Audio ) is not null && file != Hashed( section.Audio ) ) parts.Add( (file, section.Audio, section.Duration) );
			}
			foreach ( var actor in section.Actors )
			{
				Linked( "cutscene actor models", actor.Model, new[] { ".wdd", ".wdr", ".wft" }.Any( x => game.Names.Contains( actor.Model + x ) ) );
				if ( clips is not null ) Linked( "cutscene actor clips", actor.Clip, clips.Contains( RageHash.Of( actor.Clip ) ) );
			}
			if ( clips is not null && section.CameraClip is not null ) Linked( "cutscene camera clips", section.CameraClip, clips.Contains( RageHash.Of( section.CameraClip ) ) );
		}

		Notes.Add( Walking( RageGame.GtaIv, name =>
		{
			if ( !game.Animations.TryGetValue( name, out var at ) ) return null;
			using var stream = File.OpenRead( at.Path );
			stream.Position = at.Offset;
			var data = new byte[at.Length];
			stream.ReadExactly( data );
			return data;
		} ) );
		var aim = new CameraAim();
		foreach ( var section in game.Scenes.SelectMany( x => x.Sections ).Where( ( x, i ) => i % 12 == 0 && x.ClipDictionary is not null && game.Animations.ContainsKey( x.ClipDictionary ) ) )
			Try( "cutscene animations, sampled", section.ClipDictionary, () =>
			{
				var (path, offset, length) = game.Animations[section.ClipDictionary];
				using var stream = File.OpenRead( path );
				stream.Position = offset;
				var data = new byte[length];
				stream.ReadExactly( data );
				var clips = RageClip.ReadDictionary( RageResource.Load( data ), RageGame.GtaIv );
				aim.Add( RageGame.GtaIv, section, clips, x => true );
			} );
		Notes.Add( aim.ToString() );

		// Parts share a recording. If it's as long as all of them together, it should carry on from one to the next
		foreach ( var shared in parts.GroupBy( x => x.File ).Take( 24 ) )
			Notes.Add( $"shared recording {shared.Key}: {Describe( shared.Key )}, for {string.Join( ", ", shared.Select( x => $"{x.Name} {x.Seconds:0.0}s" ) )} = {shared.Sum( x => x.Seconds ):0.0}s" );
		foreach ( var archive in game.Sounds.GroupBy( x => x.Value.Path ) )
		{
			var spare = archive.Where( x => !claimed.Contains( x.Key ) ).Select( x => x.Key ).ToArray();
			if ( archive.Count() - spare.Length >= 10 ) Notes.Add( $"{Path.GetFileName( archive.Key )}: {archive.Count()} files, not claimed by a scene: {string.Join( " ", spare.Take( 150 ).Select( x => $"{x}({Describe( x )})" ) )}" );
		}

		string Describe( string name )
		{
			var (path, index, entry) = game.Sounds[name];
			using var stream = File.OpenRead( path );
			byte[] data;
			if ( index.Header.AreFilesEncrypted || entry.IsCompressed )
			{
				using var exe = File.OpenRead( game.Executable );
				data = Rpf2ArchiveIndexReader.ReadPayload( stream, index, entry, exe );
			}
			else
			{
				// The start says how long it is, there's no need to read minutes of sound
				data = new byte[Math.Min( entry.StoredSize, 1 << 20 )];
				stream.Position = entry.DataOffset;
				stream.ReadExactly( data );
			}
			if ( data.Length < 0x30 ) return "too short";
			if ( !GtaAudio.IsStream( data ) ) return $"bank of {BitConverter.ToUInt32( data, 0x10 )}";
			var table = (int)BitConverter.ToInt64( data, 0x14 );
			var channels = BitConverter.ToInt32( data, 0x24 );
			var info = table + channels * 16 + (int)BitConverter.ToInt64( data, table );
			return $"{channels}ch {BitConverter.ToUInt32( data, info + 0x10 ) / (float)BitConverter.ToUInt16( data, info + 0x18 ):0.0}s";
		}

		var timer = Stopwatch.StartNew();
		var index = new PlacementIndex();
		index.Add( game.Placements );
		var built = timer.Elapsed;
		timer.Restart();
		foreach ( var scene in game.Scenes )
		{
			var section = scene.Sections[0];
			var set = map.Expand( index.Near( section.Offset, 90 ), section.Offset, 45, 350 );
			Linked( "cutscene sets", scene.Name, set.Count > 0 );
			foreach ( var model in set.Select( x => x.Model ).Distinct() )
			{
				var type = map.Archetypes.GetValueOrDefault( model );
				Linked( "models in those sets", type?.Name ?? $"0x{model:x8}", type is not null && (type.Dictionary is not null && game.Names.Contains( type.Dictionary + ".wdd" ) || game.Names.Contains( type.Name + ".wdr" ) || game.Names.Contains( type.Name + ".wft" )) );
			}
		}
		Notes.Add( $"{index.Count} map placements indexed in {built.TotalMilliseconds:0} ms, {game.Scenes.Count} sets found in {timer.ElapsedMilliseconds} ms" );
	}

	/// <summary>Whether the player controller will find something to walk with.</summary>
	static string Walking( RageGame game, Func<string, byte[]> read )
	{
		var lines = new List<string>();
		var set = MoveSet.Build( game, game == RageGame.GtaIv ? RageAxes.ZUp : RageAxes.YUp, new RageSkeleton(), name =>
		{
			if ( read( name ) is not { } data ) { lines.Add( $"{name} is missing" ); return null; }
			var clips = RageClip.ReadDictionary( RageResource.Load( data ), game, null, x => MoveSet.Wanted( game, x ) );
			lines.Add( $"{name} has {clips.Count} that could be used" );
			return clips;
		} );
		return $"walking: {string.Join( ". ", lines )}. Standing is {set.Idle?.Clip.Name ?? "missing"}, moving {string.Join( ", ", set.Gaits.Select( x => $"{x.Clip.Name} at {x.Speed:0}" ) )}. Not found: {(set.Missing.Count == 0 ? "nothing" : string.Join( " ", set.Missing ))}";
	}

	static void GtaFile( GtaFiles game, string name, byte[] data )
	{
		game.Names.Add( name );
		switch ( Path.GetExtension( name ).ToLowerInvariant() )
		{
			case ".wdr": Try( "drawables (.wdr)", name, () => Inspect( DrawableReader.ReadDrawable( RageResource.Load( data ), RageGame.GtaIv, name ) ) ); break;
			case ".wdd": Try( "drawable sets (.wdd)", name, () => DrawableReader.ReadDictionary( RageResource.Load( data ), RageGame.GtaIv, name, x => throw new InvalidDataException( x ) ) ); break;
			case ".wft": Try( "fragments (.wft)", name, () => Inspect( DrawableReader.ReadFragment( RageResource.Load( data ), RageGame.GtaIv, name ) ) ); break;
			case ".wtd": Try( "textures (.wtd)", name, () => TextureReader.ReadDictionary( RageResource.Load( data ), RageGame.GtaIv, x => Notes.Add( $"skipped one texture in {name}: {x}" ) ) ); break;
			case ".wad": Try( "animations (.wad)", name, () =>
			{
				var clips = RageClip.ReadDictionary( RageResource.Load( data ), RageGame.GtaIv, x => throw new InvalidDataException( x ) );
				Clips( clips );
				game.Clips[Path.GetFileNameWithoutExtension( name )] = [.. clips.Select( x => x.Hash )];
			} ); break;
			case ".cut": Try( "cutscenes (.cut)", name, () => game.Scenes.Add( GtaCutReader.Read( data, Path.GetFileNameWithoutExtension( name ) ) ) ); break;
			case ".wpl": Try( "placements (.wpl)", name, () => { MapDefinitions.ReadWpl( data, default, float.MaxValue ); game.Placements.Add( (Path.GetFileNameWithoutExtension( name ), data) ); } ); break;
		}
	}

	static void Clips( List<RageClip> clips )
	{
		foreach ( var clip in clips ) foreach ( var (track, bone) in clip.Tracks.Take( 4 ) ) clip.Value( track, bone, clip.Duration / 2 );
	}

	public static void Rdr1( string root )
	{
		var timer = Stopwatch.StartNew();
		var exe = Path.Combine( root, "rdr.exe" );
		byte[] key = null;
		Try( "archive key", exe, () => { using var s = File.OpenRead( exe ); key = ExecutableKey.Rdr1.Find( s ) ?? throw new InvalidDataException( "not found" ); } );
		if ( key is null ) { Report( "Red Dead Redemption", timer ); return; }

		var detailed = 0;
		var names = new Rdr1Names();
		var scenes = new RdrSceneSearch();
		var archives = new List<(string Path, Rpf6Archive Archive)>();
		foreach ( var path in Files( Path.Combine( root, "game" ), "*.rpf" ).Where( x => !x.Contains( "territory", StringComparison.OrdinalIgnoreCase ) ) )
			Try( "rpf archives", path, () =>
			{
				using var stream = File.OpenRead( path );
				var archive = Rpf6Archive.Read( stream, key );
				foreach ( var e in archive.Entries ) names.Want( e );
				archives.Add( (path, archive) );
			} );

		foreach ( var (path, _) in archives ) names.Offer( path );
		foreach ( var (path, archive) in archives )
		{
			Progress( $"RDR1, recovering names, {timer.Elapsed.TotalMinutes:0.0} min: {Path.GetFileName( path )}" );
			using var stream = File.OpenRead( path );
			foreach ( var e in archive.Entries.Where( x => !x.IsDirectory && !x.IsResource && x.Size is > 0 and < 4 * 1024 * 1024 ) )
				Try( "plain files", path, () => names.Harvest( Rpf6Archive.ReadPayload( stream, e ) ) );
		}
		Progress( "" );
		names.OfferRelated();
		Console.WriteLine( $"\n{names.Known} of {names.Wanted} names recovered in {timer.Elapsed.TotalSeconds:0}s" );
		var present = archives.SelectMany( x => x.Archive.Entries ).Where( x => !x.IsDirectory ).Select( x => x.NameHash ).ToHashSet();
		foreach ( var name in archives.SelectMany( x => x.Archive.Entries ).Where( x => x.ResourceType == 138 ).Select( x => names.Resolve( x.NameHash ) ).Where( x => x.EndsWith( ".wft" ) ) )
			if ( new[] { "_hilod.wfd", ".wfd" }.Any( x => present.Contains( RageHash.Of( name[..^4] + x ) ) ) ) detailed++;
		Notes.Add( $"{detailed} models have a detailed character file" );
		foreach ( var e in archives.SelectMany( x => x.Archive.Entries ).Where( x => x.ResourceType is 6 or 138 ) )
			Linked( e.ResourceType == 6 ? "animation sets with a known name" : "models with a known name", names.Resolve( e.NameHash ), names.IsKnown( e.NameHash ) );
		var fields = new SortedDictionary<string, SortedSet<string>>();

		foreach ( var (path, archive) in archives )
		{
			Progress( $"RDR1, reading files, {timer.Elapsed.TotalMinutes:0.0} min: {Path.GetFileName( path )}" );
			using var stream = File.OpenRead( path );
			foreach ( var group in archive.Entries.Where( x => !x.IsDirectory && x.Size > 0 ).GroupBy( x => (x.IsResource, x.ResourceType) ) )
				foreach ( var e in (group.Key.ResourceType == 1 ? group.Where( x => names.Resolve( x.NameHash ).EndsWith( ".wfd" ) ) : group).Take( group.Key.ResourceType == 0 ? int.MaxValue : Quick ? 25 : 150 ) )
				{
					var name = names.Resolve( e.NameHash );
					switch ( e.ResourceType )
					{
						case 1: Try( "character details (.wfd)", name, () =>
							{
								var model = DrawableReader.ReadFragmentDrawable( RageResource.Load( Rpf6Archive.ReadPayload( stream, e ) ), name );
								Linked( "character details with a skeleton", name, model.Skeleton is not null );
								foreach ( var m in model.Materials.Where( x => x.Diffuse is not null ) ) Linked( "colour textures inside character details", m.Diffuse, model.Textures.ContainsKey( m.Diffuse ) );
							} ); break;
						case 6: Try( "animation sets (.was)", name, () => Clips( RageClip.ReadDictionary( RageResource.Load( Rpf6Archive.ReadPayload( stream, e ) ), RageGame.Rdr1, x => throw new InvalidDataException( x ) ) ) ); break;
						case 10: Try( "textures (.wtd)", name, () => TextureReader.ReadDictionary( RageResource.Load( Rpf6Archive.ReadPayload( stream, e ) ), RageGame.Rdr1, x => Notes.Add( $"skipped one texture in {name}: {x}" ) ) ); break;
						case 133: Try( "drawable sets (.wvd)", name, () => DrawableReader.ReadDictionary( RageResource.Load( Rpf6Archive.ReadPayload( stream, e ) ), RageGame.Rdr1, name, x => throw new InvalidDataException( x ) ) ); break;
						case 138: Try( "fragments (.wft)", name, () =>
							{
								var model = Inspect( DrawableReader.ReadFragment( RageResource.Load( Rpf6Archive.ReadPayload( stream, e ) ), RageGame.Rdr1, name ) );
								foreach ( var m in model.Materials.Where( x => x.Diffuse is not null ) ) Linked( "colour textures inside the model", m.Diffuse, model.Textures.ContainsKey( m.Diffuse ) );
							} ); break;
						case 0 when path.EndsWith( "cutscene.rpf", StringComparison.OrdinalIgnoreCase ):
							var data = Rpf6Archive.ReadPayload( stream, e );
							if ( !RbfNode.HasMagic( data ) ) break;
							Try( "cutscenes (RBF)", name, () =>
							{
								var scene = RdrCutReader.Read( data, name );
								LinkRdrCutscene( scene, name, names.IsKnown( e.NameHash ), present );
								CollectFields( RbfNode.Read( data ), fields );
								scenes.Add( path, archive, e, RbfNode.Read( data ) );
								if ( scene.Notes.Count > 0 ) throw new InvalidDataException( $"{string.Join( ", ", scene.Notes )}. Root fields: {string.Join( ",", RbfNode.Read( data ).Children.Select( x => x.Name ).Distinct().Take( 12 ) )}" );
							} );
							break;
					}
				}
		}
		Notes.Add( Walking( RageGame.Rdr1, name =>
		{
			var hash = RageHash.Of( name + ".was" );
			foreach ( var (path, archive) in archives )
			{
				if ( archive.Entries.FirstOrDefault( x => x.NameHash == hash && x.Size > 0 ) is not { } entry ) continue;
				using var stream = File.OpenRead( path );
				return Rpf6Archive.ReadPayload( stream, entry );
			}
			return null;
		} ) );
		scenes.Describe( names, Notes, x => Progress( $"RDR1, {x}, {timer.Elapsed.TotalMinutes:0.0} min" ) );
		var models = archives.SelectMany( x => x.Archive.Entries ).Where( x => x.ResourceType == 138 ).Select( x => names.Resolve( x.NameHash ) ).Where( x => x.EndsWith( ".wft" ) ).Select( x => x[..^4] ).ToHashSet();
		new RdrActorSearch( models, scenes.Actors.Where( x => !RdrActorNames.Candidates( x ).Any( models.Contains ) ) ).Run( archives, exe, names, Notes, x => Progress( $"RDR1, {x}, {timer.Elapsed.TotalMinutes:0.0} min" ) );
		if ( !Quick ) foreach ( var (type, set) in fields ) Notes.Add( $"fields of {type}: {string.Join( ", ", set )}" );
		Report( "Red Dead Redemption", timer );
	}

	static void LinkRdrCutscene( CutsceneDescription scene, string name, bool known, HashSet<uint> present )
	{
		Linked( "cutscenes with a known name", name, known );
		var section = scene.Sections[0];
		foreach ( var actor in section.Actors ) Linked( "cutscene actor models", actor.Model, RdrActorNames.Candidates( actor.Model ).Any( x => present.Contains( RageHash.Of( x + ".wft" ) ) || present.Contains( RageHash.Of( x + "_hilod.wfd" ) ) ), show: 40 );
	}

	/// <summary>Which fields each kind of cutscene object has. Only the field names, never their contents.</summary>
	static void CollectFields( RbfNode node, SortedDictionary<string, SortedSet<string>> fields )
	{
		var type = node["type"]?.Text ?? node.Name;
		if ( type.StartsWith( "rage", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( !fields.TryGetValue( type, out var set ) ) fields[type] = set = [];
			foreach ( var child in node.Children.Where( x => x.Name.Length > 0 ) ) set.Add( child.Name );
		}
		foreach ( var child in node.Children ) CollectFields( child, fields );
	}
}

/// <summary>
/// Checks that RDR1's cutscene animations line up with the scenes: their lengths, and whether actors can find theirs.
/// Prints names, counts and times only.
/// </summary>
sealed class RdrSceneSearch
{
	readonly List<(string Path, Rpf6Archive Archive, Rpf6Entry Entry, RbfNode Root)> scenes = [];

	public HashSet<string> Actors { get; } = [];

	public void Add( string path, Rpf6Archive archive, Rpf6Entry entry, RbfNode root ) => scenes.Add( (path, archive, entry, root) );

	public void Describe( Rdr1Names names, List<string> notes, Action<string> progress )
	{
		if ( scenes.Count == 0 ) return;
		int without = 0, gaps = 0, files = 0, clipsFound = 0, clipsMissing = 0, cameras = 0, partsRead = 0, takes = 0, fitted = 0, lined = 0, checkedScenes = 0, idle = 0, failed = 0;
		string failure = null;
		var aim = new CameraAim();
		var misfits = new List<string>();
		var events = new SortedDictionary<string, (int Count, HashSet<string> Names)>();
		var off = new List<string>();
		var unmatched = new HashSet<string>();
		var number = 0;
		foreach ( var (path, archive, entry, root) in scenes )
		{
			var scene = RdrCutReader.Read( root, Path.GetFileNameWithoutExtension( names.Resolve( entry.NameHash ) ) );
			foreach ( var actor in scene.Sections[0].Actors ) Actors.Add( actor.Model );
			var byName = archive.Entries.Where( x => x.Parent == entry.Parent && x.ResourceType == 31 ).ToDictionary( x => names.Resolve( x.NameHash ) );
			var parts = Enumerable.Range( 0, 256 ).TakeWhile( x => byName.ContainsKey( $"dict-{x}.wcdt" ) ).Select( x => byName[$"dict-{x}.wcdt"] ).ToArray();
			files += parts.Length;
			if ( parts.Length == 0 ) without++;
			if ( parts.Length != byName.Count ) gaps++;
			// All of them would be half a gigabyte, every sixth is plenty
			if ( number++ % 6 != 0 || parts.Length == 0 ) continue;

			progress( $"cutscene {number} of {scenes.Count}" );
			var arguments = root["pCutsceneEventArgsList"]?.Children ?? [];
			foreach ( var item in root["pCutsceneEventList"]?.Children ?? [] )
			{
				var argument = RdrCutReader.Argument( item, arguments );
				var key = $"{item["iEventId"]?.Number} {argument?["type"]?.Text ?? "nothing"}";
				if ( !events.TryGetValue( key, out var known ) ) known = (0, []);
				if ( argument?["cName"]?.Text is { Length: > 0 } text && known.Names.Count < 4 ) known.Names.Add( $"{text}@{item["fTime"]?.Number:0.0}" );
				events[key] = (known.Count + 1, known.Names);
			}
			using var stream = File.OpenRead( path );
			var lengths = new List<float>();
			var present = new HashSet<string>();
			foreach ( var part in parts )
			{
				try
				{
					var resource = RageResource.Load( Rpf6Archive.ReadPayload( stream, part ) );
					lengths.Add( RageClip.ReadLength( resource, RageGame.Rdr1 ) );
					partsRead++;
					var clips = RageClip.ReadDictionary( resource, RageGame.Rdr1, x => { failed++; failure ??= x; } );
					var length = lengths[^1];
					var section = new CutsceneSection { Start = lengths.SkipLast( 1 ).Sum(), Duration = length, CameraClip = scene.Sections[0].CameraClip, CameraCues = scene.Sections[0].CameraCues, Actors = scene.Sections[0].Actors };
					var anyone = false;
					foreach ( var (name, cues) in section.Actors.Select( x => (x.Clip, x.Cues) ).Append( (section.CameraClip, section.CameraCues) ) )
					{
						var plays = CutsceneTimeline.Resolve( clips, name, cues, section );
						if ( plays.Count == 0 ) continue;
						present.Add( name );
						if ( name == section.CameraClip ) cameras++; else anyone = true;
						// Each animation should last until the next one starts, or the part ends
						for ( var i = 0; i < plays.Count; i++ )
						{
							var room = (i + 1 < plays.Count ? plays[i + 1].Start : length) - plays[i].Start;
							takes++;
							if ( MathF.Abs( room - plays[i].Clip.Duration ) <= 0.1f ) fitted++;
							else if ( misfits.Count < 8 ) misfits.Add( $"{scene.Name} part {lengths.Count - 1} {plays[i].Clip.Name} at {plays[i].Start:0.00}s lasts {plays[i].Clip.Duration:0.00}s in {room:0.00}s" );
						}
					}
					if ( !anyone ) idle++;
					aim.Add( RageGame.Rdr1, section, clips, x => x.Clip.EndsWith( "character_root" ) );
				}
				catch ( RageFormatException e ) { failed++; failure ??= e.Message; }
			}
			foreach ( var actor in scene.Sections[0].Actors ) if ( present.Contains( actor.Clip ) ) clipsFound++; else { clipsMissing++; unmatched.Add( actor.Clip ); }
			checkedScenes++;
			var total = scene.Sections[0].Duration;
			if ( MathF.Abs( lengths.Sum() - total ) <= 0.5f ) lined++;
			else if ( off.Count < 6 ) off.Add( $"{scene.Name} {total:0.00}s, parts {string.Join( "+", lengths.Take( 12 ).Select( x => $"{x:0.00}" ) )} = {lengths.Sum():0.00}s, slice {root["fSectionByTimeSliceDuration"]?.Number}, flags {root["iCutsceneFlags"]?.Number}, splits {List( root["sectionSplitList"] )}, cuts {List( root["cameraCutList"] )}, joined scenes {root["concatDataList"]?.Children.Count ?? 0}" );
		}
		notes.Add( $"{scenes.Count} scenes with {files} animation files. {without} have none, {gaps} have files that aren't numbered as expected" );
		notes.Add( $"{checkedScenes} scenes checked closely: {lined} are as long as their animations, {clipsFound} of {clipsFound + clipsMissing} actors have an animation, {cameras} of {partsRead} parts have a camera, {idle} parts have nobody in them, {fitted} of {takes} animations last exactly as long as they should, {failed} animations didn't read{(failure is null ? "" : $" ({failure})")}" );
		notes.Add( aim.ToString() );
		foreach ( var line in misfits ) notes.Add( $"doesn't fit: {line}" );
		notes.Add( $"events: {string.Join( "; ", events.Select( x => $"{x.Key} x{x.Value.Count}{(x.Value.Names.Count == 0 ? "" : $" ({string.Join( ", ", x.Value.Names )})")}" ) )}" );
		if ( unmatched.Count > 0 ) notes.Add( $"actors without an animation: {string.Join( ", ", unmatched.Take( 20 ) )}" );
		foreach ( var line in off ) notes.Add( $"length differs: {line}" );

		static string List( RbfNode node ) => node is null ? "none" : $"{node.Children.Count} ({string.Join( " ", node.Descendants().Prepend( node ).Where( x => x.Number is not null ).Take( 10 ).Select( x => $"{x.Number:0.00}" ) )})";
	}
}

/// <summary>
/// Looks for the game's own list linking actors to their models, by finding files that mention both. Prints which files
/// those are and a few of the pairs, so the list can be read properly.
/// </summary>
sealed class RdrActorSearch( HashSet<string> models, IEnumerable<string> missing )
{
	readonly HashSet<string> actors = [.. missing.Where( x => x.Length > 5 )];

	public void Run( List<(string Path, Rpf6Archive Archive)> archives, string exe, Rdr1Names names, List<string> notes, Action<string> progress )
	{
		var hits = new List<(string Name, int Size, int Actors, int Models, List<string> Pairs, string Sample)>();
		foreach ( var (path, archive) in archives )
		{
			progress( $"looking for the actor list in {Path.GetFileName( path )}" );
			using var stream = File.OpenRead( path );
			foreach ( var e in archive.Entries.Where( x => !x.IsDirectory && !x.IsResource && x.Size > 0 && !names.Resolve( x.NameHash ).EndsWith( ".cutbin" ) ) )
				try { Look( $"{Path.GetFileName( path )}/{(e.Parent > 0 ? names.Resolve( archive.Entries[e.Parent].NameHash ) + "/" : "")}{names.Resolve( e.NameHash )}", Rpf6Archive.ReadPayload( stream, e ) ); }
				catch ( RageFormatException ) { }
		}
		progress( "looking for the actor list in rdr.exe" );
		if ( new FileInfo( exe ).Length < 512 * 1024 * 1024 ) Look( "rdr.exe", File.ReadAllBytes( exe ) );

		notes.Add( $"{actors.Count} actors still have no model: {string.Join( ", ", actors.Order().Take( 60 ) )}" );
		foreach ( var hit in hits.Where( x => x.Actors >= 3 ).OrderByDescending( x => Math.Min( x.Actors, x.Models ) ).ThenByDescending( x => x.Actors ).Take( 6 ) )
			notes.Add( $"{hit.Name} ({hit.Size} bytes) names {hit.Actors} of them and {hit.Models} models. Pairs: {string.Join( ", ", hit.Pairs.Take( 10 ) )}. Around the first: {hit.Sample}" );

		void Look( string name, byte[] data )
		{
			var words = Words( data );
			var found = words.Where( actors.Contains ).Distinct().Count();
			if ( found < 3 ) return;
			var pairs = new List<string>();
			for ( var i = 0; i < words.Count; i++ )
			{
				if ( !actors.Contains( words[i] ) ) continue;
				for ( var k = 1; k < 12 && i + k < words.Count; k++ )
					if ( models.Contains( words[i + k] ) ) { pairs.Add( $"{words[i]} -> {words[i + k]} (+{k})" ); break; }
			}
			var first = words.FindIndex( actors.Contains );
			hits.Add( (name, data.Length, found, words.Where( models.Contains ).Distinct().Count(), pairs, string.Join( " ", words.Skip( Math.Max( 0, first - 6 ) ).Take( 30 ) )) );
		}
	}

	static List<string> Words( byte[] data )
	{
		var words = new List<string>();
		var start = -1;
		for ( var i = 0; i <= data.Length; i++ )
		{
			var c = i < data.Length ? (char)data[i] : '\0';
			if ( char.IsAsciiLetterOrDigit( c ) || c == '_' ) { if ( start < 0 ) start = i; continue; }
			if ( start >= 0 && i - start is >= 3 and <= 80 ) words.Add( System.Text.Encoding.ASCII.GetString( data, start, i - start ).ToLowerInvariant() );
			start = -1;
		}
		return words;
	}
}

/// <summary>
/// A cutscene's camera should be looking at somebody. This checks which of its six directions does, so a wrong guess
/// about how a game stores cameras shows up as a number instead of as a black screen.
/// </summary>
sealed class CameraAim
{
	static readonly string[] Ways = ["forward", "back", "right", "left", "up", "down"];

	readonly int[] facing = new int[Ways.Length];
	readonly List<float> fovs = [], distances = [];
	int shots, upright;

	public void Add( RageGame game, CutsceneSection section, List<RageClip> clips, Func<CutsceneActor, bool> isPerson )
	{
		var camera = CutsceneTimeline.Resolve( clips, section.CameraClip, section.CameraCues, section );
		foreach ( var part in new[] { 0.2f, 0.5f, 0.8f } )
		{
			var time = section.Duration * part;
			if ( CutsceneTimeline.At( camera, time ) is not { } filming || CameraShot.Read( filming.Clip, game, time - filming.Start ) is not { } shot ) continue;
			var people = new List<RVec3>();
			foreach ( var actor in section.Actors.Where( isPerson ) )
				if ( CutsceneTimeline.At( CutsceneTimeline.Resolve( clips, actor.Clip, actor.Cues, section ), time ) is { } playing && Root( playing.Clip, time - playing.Start ) is { } at ) people.Add( at );
			if ( people.Count == 0 ) continue;

			shots++;
			fovs.Add( shot.FieldOfView );
			distances.Add( people.Min( x => MathF.Sqrt( (x - shot.Position).LengthSquared ) ) );
			var right = Cross( shot.Forward, shot.Up );
			var directions = new[] { shot.Forward, shot.Forward * -1, right, right * -1, shot.Up, shot.Up * -1 };
			for ( var i = 0; i < directions.Length; i++ )
				if ( people.Any( x => Angle( directions[i], x - shot.Position ) < 35 ) ) facing[i]++;
			if ( (game == RageGame.GtaIv ? shot.Up.Z : shot.Up.Y) > 0.5f ) upright++;
		}
	}

	static RVec3? Root( RageClip clip, float time )
	{
		var tracks = clip.Tracks.Where( x => x.Track == TrackId.BonePosition ).ToArray();
		if ( tracks.Length == 0 ) return null;
		var position = clip.Position( TrackId.BonePosition, tracks.Min( x => x.Bone ), time );
		if ( clip.Position( TrackId.MoverPosition, 0, time ) is not { } travel ) return position;
		return travel + (clip.Rotation( TrackId.MoverRotation, 0, time ) ?? RQuat.Identity).Rotate( position ?? RVec3.Zero );
	}

	static RVec3 Cross( RVec3 a, RVec3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );
	static float Angle( RVec3 a, RVec3 b )
	{
		var length = MathF.Sqrt( a.LengthSquared * b.LengthSquared );
		return length < 1e-6f ? 180 : MathF.Acos( Math.Clamp( (a.X * b.X + a.Y * b.Y + a.Z * b.Z) / length, -1, 1 ) ) * 180 / MathF.PI;
	}

	public override string ToString()
	{
		if ( shots == 0 ) return "camera check: no shots with both a camera and people";
		static float Middle( List<float> x ) => x.Order().ElementAt( x.Count / 2 );
		return $"camera check, {shots} shots: someone is in view looking {string.Join( ", ", Ways.Select( ( x, i ) => $"{x} {100 * facing[i] / shots}%" ) )}. Upright {100 * upright / shots}%, field of view {fovs.Min():0}-{fovs.Max():0} (middle {Middle( fovs ):0}), nearest person usually {Middle( distances ):0.0}m away";
	}
}
