using System.IO.Compression;
using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Rdr1;
using Gta4SBoxCompatibility.Mounting;

/// <summary>
/// Copies a few files out of each game's largest archives into a zip, for checking what couldn't be otherwise: GTA IV's
/// opening scene with its actors, and RDR1's sounds, ground and characters. Only runs when asked to, and only writes the zips.
/// </summary>
static class Samples
{
	const long MaxTotal = 150L * 1024 * 1024, MaxFile = 24L * 1024 * 1024;

	static readonly string[] Wanted =
	[
		"player_default_cs_fexp.wedt", "com_mexicanrebelleader_cs_fexp.wedt", "base_pistol_revolver_cattleman.awc", "base_repeater_repeater_winchester.awc", "base_rifle_rifle_springfield.awc", "sounds.dat20", "game.dat46", "categories.dat19", "marston_death_seq.awc", "rebel_leader_06_a.awc", "rebel_leader_06_b.awc", "intro_01_a.awc", "intro_01_b.awc", "intro_b_seq.awc", "marshal03_cs02.awc", "lod.wtl",
		"player_default_cs.wft", "player_default_cs_hilod.wfd", "player_default_cs_player_default_hat_cs.wft", "player_default_intro_cs.wft", "player_default_intro_cs_hilod.wfd", "player_default.wft", "player_default_hilod.wfd",
		"com_mexicanrebelleader_cs.wft", "com_mexicanrebelleader_cs_hilod.wfd", "p_gen_chair03x.wft", "p_gen_doorstandard14x.wft", "p_gen_barrel01x.wft", "p_gen_lantern05x.wft",
		"revolver_cattleman01x.wft", "per_01_dst_x_hilod.wtd", "die_01_dst_x_hilod.wtd", "gre_01_dst_x_hilod.wtd", "road_02_hilod.wtd", "die_cliff_01_hilod.wtd", "player_default_cs.wfd", "player_default.wfd", "com_mexicanrebelleader_cs.wfd", "repeater_henry01x.wft", "wagon01x.wft", "stagecoach001x.wft", "horse_standard01.wft"
	];

	static readonly EnumerationOptions Anywhere = new() { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive };

	/// <summary>Every file of one GTA IV scene: its script, animations, and the models and textures of everyone and everything in it.</summary>
	public static void GtaIv( string root, string output, string scene = "intro" )
	{
		if ( Directory.Exists( Path.Combine( root, "GTAIV", "pc" ) ) ) root = Path.Combine( root, "GTAIV" );
		byte[] key;
		using ( var exe = File.OpenRead( Path.Combine( root, "GTAIV.exe" ) ) ) key = ExecutableKey.GtaIv.Find( exe );
		var files = new Dictionary<string, (string Path, long Offset, int Length)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in new[] { "cuts.img", "cutsprops.img", "componentpeds.img", "vehicles.img" }.SelectMany( x => Directory.EnumerateFiles( Path.Combine( root, "pc" ), x, Anywhere ) ) )
		{
			using var stream = File.OpenRead( path );
			foreach ( var entry in Img3Archive.ReadIndex( stream, () => key ).Entries )
				if ( entry.RawLength > 0 ) files.TryAdd( entry.Name, (path, entry.Offset, entry.RawLength) );
		}

		using var zip = Create( output );
		var written = 0L;
		byte[] Add( string name )
		{
			if ( !files.TryGetValue( name, out var file ) ) return null;
			if ( file.Length > MaxFile || written + file.Length > MaxTotal ) { Console.WriteLine( $"  left out {name}, {file.Length / 1e6:0.0} MB" ); return null; }
			using var stream = File.OpenRead( file.Path );
			stream.Position = file.Offset;
			var data = new byte[file.Length];
			stream.ReadExactly( data );
			using var target = zip.CreateEntry( $"{Path.GetFileNameWithoutExtension( file.Path ).ToLowerInvariant()}/{name}", CompressionLevel.Fastest ).Open();
			target.Write( data );
			written += data.Length;
			return data;
		}

		if ( Add( $"{scene}.cut" ) is not { } script ) { Console.WriteLine( $"  {scene}.cut isn't there" ); return; }
		foreach ( var name in files.Keys.Where( x => x.StartsWith( scene, StringComparison.OrdinalIgnoreCase ) && !x.EndsWith( ".cut", StringComparison.OrdinalIgnoreCase ) ).ToArray() ) Add( name );
		var sections = GtaCutReader.Read( script, scene ).Sections;
		// Long scenes finish with animations named after the mission that follows
		foreach ( var clips in sections.Select( x => x.ClipDictionary ).Distinct( StringComparer.OrdinalIgnoreCase ) ) if ( !clips.StartsWith( scene, StringComparison.OrdinalIgnoreCase ) ) Add( $"{clips}.wad" );
		var actors = sections.SelectMany( x => x.Actors ).Select( x => x.Model ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
		var missing = actors.Where( x => new[] { ".wdd", ".wdr", ".wft", ".wtd" }.Count( e => Add( x + e ) is not null ) == 0 ).ToArray();
		Console.WriteLine( $"{actors.Length - missing.Length} of {actors.Length} actors of '{scene}' are there{(missing.Length == 0 ? "" : $", not {string.Join( ", ", missing )}")}. Wrote {written / 1e6:0} MB to {output}" );
	}

	static ZipArchive Create( string output )
	{
		Directory.CreateDirectory( Path.GetDirectoryName( Path.GetFullPath( output ) ) );
		return new( File.Create( output ), ZipArchiveMode.Create );
	}

	public static void Rdr1( string root, string output )
	{
		byte[] key;
		using ( var exe = File.OpenRead( Directory.EnumerateFiles( root ).First( x => Path.GetFileName( x ).Equals( "rdr.exe", StringComparison.OrdinalIgnoreCase ) ) ) ) key = ExecutableKey.Rdr1.Find( exe );
		var files = new Dictionary<uint, List<(uint Folder, string Path, Rpf6Entry Entry)>>();
		var scenes = new List<(string Path, Rpf6Archive Archive)>();
		foreach ( var path in Directory.EnumerateFiles( Path.Combine( root, "game" ), "*.rpf", SearchOption.AllDirectories ) )
		{
			using var stream = File.OpenRead( path );
			var archive = Rpf6Archive.Read( stream, key );
			if ( Path.GetFileName( path ).Equals( "cutscene.rpf", StringComparison.OrdinalIgnoreCase ) ) scenes.Add( (path, archive) );
			foreach ( var entry in archive.Entries.Where( x => !x.IsDirectory && x.Size > 0 ) )
			{
				if ( !files.TryGetValue( entry.NameHash, out var same ) ) files[entry.NameHash] = same = [];
				same.Add( (entry.Parent >= 0 ? archive.Entries[entry.Parent].NameHash : 0, path, entry) );
			}
		}

		using var zip = Create( output );
		var written = 0L;
		void Add( string name, string path, Rpf6Entry entry )
		{
			if ( entry.Size > MaxFile || written + entry.Size > MaxTotal ) { Console.WriteLine( $"  left out {name}, {entry.Size / 1e6:0.0} MB" ); return; }
			using var stream = File.OpenRead( path );
			var data = Rpf6Archive.ReadPayload( stream, entry );
			using var target = zip.CreateEntry( name, CompressionLevel.NoCompression ).Open();
			target.Write( data );
			written += data.Length;
			Console.WriteLine( $"  {name}, {data.Length / 1e6:0.0} MB" );
		}
		byte[] Find( string name, string folder = null, bool keep = true )
		{
			var hash = folder is null ? 0 : RageHash.Of( folder );
			var hit = files.GetValueOrDefault( RageHash.Of( name ) )?.LastOrDefault( x => folder is null || x.Folder == hash ) ?? default;
			if ( hit.Entry is null ) { Console.WriteLine( $"  {name} isn't there" ); return null; }
			if ( keep ) Add( folder is null ? name : $"{folder}/{name}", hit.Path, hit.Entry );
			using var stream = File.OpenRead( hit.Path );
			return Rpf6Archive.ReadPayload( stream, hit.Entry );
		}

		foreach ( var name in Wanted ) Find( name );

		// The ground around two known scenes, and what it's painted with
		if ( Find( "lod.wtl", keep: false ) is { } index )
		{
			var squares = RdrTerrain.Read( RageResource.Load( index ) );
			foreach ( var point in new RVec3[] { new( -1510, 17, 3907 ), new( 650, 80, 1350 ), new( -2147, 17, 2597 ) } )
				// And the simpler ones for further away that it's inside of
				foreach ( var square in RdrTerrain.Near( squares, point, 5 ).Take( 2 ).Concat( squares.Where( x => x.Level > 0 && point.X >= x.X && point.X < x.X + x.Size && point.Z >= x.Z && point.Z < x.Z + x.Size ) ) )
				{
					Console.WriteLine( $"  ground {square.File} level {square.Level} model {square.Model:x8} textures {string.Join( " ", square.Textures )}" );
					Find( square.File, square.Folder );
				}
		}
		// What grows and stands about the most
		foreach ( var name in new[] { "st_joshuatree01x", "st_creosotebush01x", "p_gap_grass01x", "p_gen_barrel01x", "p_gen_bench01x", "p_gen_lamppost01x", "treefallbacktexturedictionary" } ) Find( name.StartsWith( "treefall" ) ? $"{name}.wtd" : $"{name}.wft" );

		// Whole scenes with everything they play
		foreach ( var scene in new[] { "intro_01", "intro_b_seq", "marston_death_seq" } )
			foreach ( var (path, archive) in scenes )
				for ( var i = 0; i < archive.Entries.Count; i++ )
				{
					if ( !archive.Entries[i].IsDirectory || archive.Entries[i].NameHash != RageHash.Of( scene ) ) continue;
					for ( var c = archive.Entries[i].FirstChild; c < archive.Entries[i].FirstChild + archive.Entries[i].ChildCount; c++ )
						if ( archive.Entries[c] is { IsDirectory: false, Size: > 0 } child ) Add( $"{scene}/{child.NameHash:x8}.{child.ResourceType}", path, child );
				}
		// What scenes call their recordings, against what's there
		var recordings = new List<string>();
		foreach ( var (path, archive) in scenes )
			foreach ( var entry in archive.Entries.Where( x => !x.IsDirectory && !x.IsResource && x.Size > 0 ) )
			{
				using var stream = File.OpenRead( path );
				var data = Rpf6Archive.ReadPayload( stream, entry );
				if ( !RbfNode.HasMagic( data ) ) continue;
				try { foreach ( var (time, name, _, _) in RdrCutReader.Read( data, "x" ).Sections[0].Recordings ) recordings.Add( $"{(files.ContainsKey( RageHash.Of( $"{name}.awc" ) ) ? "found" : "missing")} {name} at {time:0.0}" ); }
				catch ( RageFormatException e ) { recordings.Add( $"unreadable {entry.NameHash:x8} {e.Message}" ); }
			}
		using ( var list = new StreamWriter( zip.CreateEntry( "recordings.txt" ).Open() ) ) foreach ( var line in recordings ) list.WriteLine( line );
		Console.WriteLine( $"{recordings.Count( x => x.StartsWith( "found" ) )} of {recordings.Count} cutscene recordings are there. Wrote {written / 1e6:0} MB to {output}" );
	}
}
