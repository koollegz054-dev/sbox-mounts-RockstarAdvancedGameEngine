using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Cutscenes;

/// <summary>
/// Reads RDR1 cutscenes, which are RAGE's cutfCutsceneFile2 saved as RBF. Its field names were first taken from later
/// RAGE games and then confirmed on the real files. Everything is still optional, and whatever isn't found is noted.
/// </summary>
internal static class RdrCutReader
{
	public static CutsceneDescription Read( byte[] file, string name ) => Read( RbfNode.Read( file ), name );

	/// <summary>Identify the Fort Mercer confrontation by cast before relying on file names.</summary>
	internal static string Confrontation( IEnumerable<string> scenes, Func<string, CutsceneDescription> read, RVec3 gateway )
	{
		static bool Bill( string label ) => label is not null &&
			(label.Contains( "firstoldfriend", StringComparison.OrdinalIgnoreCase ) ||
			label.Contains( "williamson", StringComparison.OrdinalIgnoreCase ) ||
			label.Split( ':' )[0].ToLowerInvariant() is "bill" or "cs_bill" or "ig_bill");
		string chosen = null;
		var best = 0;
		foreach ( var name in scenes.Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !name.StartsWith( "intro", StringComparison.OrdinalIgnoreCase ) ||
				name.ToLowerInvariant() is "intro_sequence_1" or "intro_sequence_2" or "intro_sequence_3" ||
				name.Equals( "intro_01", StringComparison.OrdinalIgnoreCase ) ) continue;
			var scene = read( name );
			if ( scene is null || scene.Sections.Count == 0 ) continue;
			var cast = scene.Sections.SelectMany( x => x.Actors ).Any( x => Bill( x.Model ) || Bill( x.Clip ) );
			var near = scene.Sections.Any( x => (x.Offset - gateway).LengthSquared < 50 * 50 )
				|| scene.Places.Any( x => (x.Offset - gateway).LengthSquared < 50 * 50 );
			// The farewell also takes place near the fort. Only move it to the gate if Bill is in it.
			if ( !cast && name.Equals( "intro01_cs02", StringComparison.OrdinalIgnoreCase ) ) continue;
			var priority = name.ToLowerInvariant() switch { "intro01_cs03" or "intro_01_cs03" => 2, "intro_b_seq" => 1, _ => 0 };
			priority += (cast ? 8 : 0) + (near ? 4 : 0);
			if ( priority > best ) (best, chosen) = (priority, name);
		}
		return chosen;
	}

	/// <summary>What the numbers of a scene's events mean.</summary>
	const int FadeOut = 20, FadeIn = 21, StopAnimating = 23, StartEffect = 24, StopEffect = 25, StartSound = 28, Say = 30, StopSaying = 31, Decal = 259, Bleed = 260, Shoot = 263;
	/// <summary>The one that says which file its subtitles are in, among the events for loading.</summary>
	const int HaveText = 12;
	const float FramesPerSecond = 30;

	public static CutsceneDescription Read( RbfNode root, string name )
	{
		var result = new CutsceneDescription { Name = name };
		if ( (root["fTimeOfDay"]?.Number ?? root["iHour"]?.Number ?? root["iHours"]?.Number) is float hour && hour is >= 0 and < 24 )
		{
			var clock = hour + Math.Clamp( root["iMinute"]?.Number ?? root["iMinutes"]?.Number ?? 0, 0, 59 ) / 60f;
			result.Skies.Add( new( 0, 0, clock, clock, 0 ) );
		}
		if ( root["cWeather"]?.Text is { Length: > 0 } weather ) result.Skies.Add( new( 0, 0, 0, 0, RageHash.Of( weather.ToLowerInvariant() ) ) );
		var section = new CutsceneSection { ClipDictionary = name };
		result.Sections.Add( section );

		if ( root["fTotalDuration"]?.Number is { } duration ) section.Duration = duration; else result.Notes.Add( "no fTotalDuration" );
		if ( root["vOffset"]?.Vector is { } offset ) section.Offset = offset; else result.Notes.Add( "no vOffset" );
		if ( root["fRotation"]?.Number is { } heading ) section.Heading = heading; else result.Notes.Add( "no fRotation" );

		var objects = root["pCutsceneObjects"];
		if ( objects is null ) { result.Notes.Add( "no pCutsceneObjects" ); return result; }
		var labels = new Dictionary<int, string>();
		var separate = new HashSet<string>();
		foreach ( var item in objects.Children )
		{
			var type = item["type"]?.Text ?? item.Name;
			var label = (item["cName"] ?? item["Name"])?.Text?.ToLowerInvariant();
			var index = (int)(item["iObjectId"]?.Number ?? section.Actors.Count);
			var also = item["attributeList"];
			if ( label is not null ) labels[index] = label;
			if ( type.Contains( "Camera", StringComparison.OrdinalIgnoreCase ) ) section.CameraClip ??= label;
			else if ( type.Contains( "Hidden", StringComparison.OrdinalIgnoreCase ) )
			{
				// Part of the world the scene takes out of the way
				if ( label is not null && item["vPosition"]?.Vector is { } at ) section.Hidden.Add( (at, label, item["fRadius"]?.Number ?? 1.5f) );
			}
			else if ( type.Contains( "Audio", StringComparison.OrdinalIgnoreCase ) ) section.Audio ??= label;
			else if ( type.Contains( "Model", StringComparison.OrdinalIgnoreCase ) && label is not null )
			{
				section.Actors.Add( new CutsceneActor { Index = index, Model = ModelName( ((item["StreamingName"] ?? item["cStreamingName"])?.Text ?? label).ToLowerInvariant() ), Clip = ClipName( label ),
					Bandana = also?["Bandana"]?.Number > 0, Bareheaded = also?["Hat"]?.Number == 0 } );
				if ( also?["HatOwner"]?.Text is { } owner ) separate.Add( owner.ToLowerInvariant() );
			}
		}
		foreach ( var actor in section.Actors ) actor.Bareheaded |= separate.Contains( actor.Clip.Split( ':' )[0] );

		// Everything is timed from the first frame that's shown, apart from what says where the parts and their sound begin
		var runUp = (root["iRangeStart"]?.Number ?? 0) / FramesPerSecond;
		var arguments = root["pCutsceneEventArgsList"]?.Children ?? [];
		List<(float Time, int Kind, int Object, RbfNode Details)> events = [.. (root["pCutsceneEventList"]?.Children ?? [])
			.Select( x => (Time: x["fTime"]?.Number ?? 0, Kind: (int)(x["iEventId"]?.Number ?? -1), Object: (int)(x["iObjectId"]?.Number ?? -1), Details: Argument( x, arguments )) ).OrderBy( x => x.Time )];
		var parts = Parts( root, runUp );
		result.Places = [.. parts.Select( x => x.Place )];
		result.RunUp = runUp;
		var sounds = Recordings( events, parts, runUp );
		if ( sounds.Count > 0 ) section.Recordings = sounds;
		else if ( section.Recordings.Count > 0 ) section.Recordings = [section.Recordings[0] with { Skip = runUp }];

		var cues = Cues( events );
		foreach ( var actor in section.Actors ) actor.Cues = cues.GetValueOrDefault( actor.Clip.Split( ':' )[0], [] );
		// The camera is always somewhere
		if ( section.CameraClip is not null ) section.CameraCues = [.. cues.GetValueOrDefault( section.CameraClip.Split( ':' )[0], [] ).Select( x => x with { Stop = float.PositiveInfinity } )];
		Happenings( result, events, labels );
		result.TextFiles = [.. (root["pCutsceneLoadEventList"]?.Children ?? []).Where( x => x["iEventId"]?.Number == HaveText ).Select( x => Argument( x, arguments )?["cName"]?.Text )
			// Lines are numbered within the file they're in
			.Concat( result.Lines.Select( x => x.Name.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' ) ) ).Where( x => !string.IsNullOrEmpty( x ) ).Select( x => x.ToLowerInvariant() ).Distinct()];
		if ( section.Actors.Count == 0 ) result.Notes.Add( "no model objects recognised" );
		if ( section.CameraClip is null ) result.Notes.Add( "no camera object recognised" );
		return result;
	}

	/// <summary>
	/// A scene can be several joined together, each made in a place of its own. The file lists where they are, and when
	/// each starts counting from before its first frame.
	/// </summary>
	static List<(string Name, ScenePlace Place)> Parts( RbfNode root, float runUp )
	{
		var result = new List<(string Name, ScenePlace Place)>();
		foreach ( var item in root["concatDataList"]?.Children ?? [] )
			if ( item["vOffset"]?.Vector is { } offset )
				result.Add( (item["cSceneName"]?.Text?.ToLowerInvariant() ?? "", new( Math.Max( 0, (item["fStartTime"]?.Number ?? 0) - runUp ), offset, item["fRotation"]?.Number ?? 0 )) );
		result = [.. result.OrderBy( x => x.Place.Start )];
		// Ones that are over before anything is shown
		while ( result.Count > 1 && result[1].Place.Start <= 0 ) result.RemoveAt( 0 );
		if ( result.Count > 0 ) result[0] = (result[0].Name, result[0].Place with { Start = 0 });
		return result;
	}

	/// <summary>
	/// When each actor changes animation. The scene's events name them by actor and take, as "player-2". The same name
	/// comes up again when it's taken off.
	/// </summary>
	static Dictionary<string, List<SceneCue>> Cues( List<(float Time, int Kind, int Object, RbfNode Details)> events )
	{
		var result = new Dictionary<string, List<SceneCue>>();
		var seen = new HashSet<string>();
		foreach ( var (time, kind, _, details) in events )
		{
			if ( details?["cName"]?.Text?.ToLowerInvariant() is not { Length: > 0 } name ) continue;
			var dash = name.LastIndexOf( '-' );
			if ( dash <= 0 || dash == name.Length - 1 || !name.Skip( dash + 1 ).All( char.IsAsciiDigit ) || kind == StopAnimating || !seen.Add( name ) ) continue;
			if ( !result.TryGetValue( name[..dash], out var list ) ) result[name[..dash]] = list = [];
			var stop = events.FirstOrDefault( x => x.Kind == StopAnimating && x.Time >= time && name.Equals( x.Details?["cName"]?.Text, StringComparison.OrdinalIgnoreCase ) );
			list.Add( new( time, name, stop.Kind == StopAnimating ? stop.Time : float.PositiveInfinity ) );
		}
		return result;
	}

	/// <summary>
	/// When each recording starts, and how far into it. The scene only says to start the first. Each later part's is named
	/// after it, if it has one, which <see cref="Choose"/> finds out.
	/// </summary>
	static List<SceneRecording> Recordings( List<(float Time, int Kind, int Object, RbfNode Details)> events, List<(string Name, ScenePlace Place)> parts, float runUp )
	{
		var started = events.Where( x => x.Kind == StartSound ).Select( x => (x.Time, Name: x.Details?["cName"]?.Text?.ToLowerInvariant()) ).Where( x => !string.IsNullOrEmpty( x.Name ) ).DistinctBy( x => x.Name ).ToList();
		if ( parts.Count < 2 ) return [.. started.Select( ( x, i ) => new SceneRecording( x.Time, x.Name, i == 0 ? runUp : 0 ) )];
		// The first part's can be called anything, but not what another part is
		var first = started.Select( x => x.Name ).FirstOrDefault( x => parts.Skip( 1 ).All( p => p.Name != x ) ) ?? parts[0].Name;
		return [new( 0, first, runUp ), .. parts.Skip( 1 ).Where( x => x.Name != "" ).Select( x => new SceneRecording( x.Place.Start, x.Name, 0, true ) )];
	}

	/// <summary>Settles which recordings a scene plays, once it's known which there are.</summary>
	/// <param name="length">Seconds in a recording, or null if there's none by that name.</param>
	public static void Choose( CutsceneDescription scene, Func<string, float?> length )
	{
		var whole = scene.Sections[0];
		if ( whole.Recordings.Count < 2 ) return;
		// Some scenes in several parts have it all in one as well, which needs no joining
		if ( length( scene.Name ) is { } all && all > scene.RunUp + whole.Duration - 1 ) whole.Recordings = [new( 0, scene.Name, scene.RunUp )];
		// A part without its own is on the recording before it
		else whole.Recordings.RemoveAll( x => x.Unsure && length( x.Name ) is null );
	}

	/// <summary>Blood, dust, gunshots and the screen going dark.</summary>
	static void Happenings( CutsceneDescription scene, List<(float Time, int Kind, int Object, RbfNode Details)> events, Dictionary<int, string> labels )
	{
		foreach ( var (time, kind, target, details) in events )
		{
			var line = details?["cName"]?.Text ?? "";
			var about = details?["attributeList"];
			string Text( string name ) => about?[name]?.Text ?? "";
			float Number( string name ) => about?[name]?.Number ?? 0;
			RVec3 Position() => new( Number( "PositionX" ), Number( "PositionY" ), Number( "PositionZ" ) );
			switch ( kind )
			{
				case FadeOut or FadeIn: scene.Fades.Add( new( time, details?["fValue"]?.Number ?? 0, kind == FadeOut ) ); break;
				case Say when line != "":
					var said = events.FirstOrDefault( x => x.Kind == StopSaying && x.Time >= time && line.Equals( x.Details?["cName"]?.Text, StringComparison.OrdinalIgnoreCase ) );
					scene.Lines.Add( new( time, said.Kind == StopSaying ? said.Time : time + 4, line ) );
					break;
				case StartEffect when labels.TryGetValue( target, out var label ):
					var stop = events.FirstOrDefault( x => x.Kind == StopEffect && x.Object == target && x.Time > time );
					scene.Effects.Add( new( time, stop.Kind == StopEffect ? stop.Time : scene.Sections[0].Duration, EffectName( label ), ClipName( label ), details?["vPosition"]?.Vector ?? default ) );
					break;
				case Decal when Text( "DecalType" ).Contains( "blood", StringComparison.OrdinalIgnoreCase ):
					// These alone are in centimetres. Their size is how much bigger than a metre they are, or smaller.
					scene.Pools.Add( new( time, Position() * 0.01f, Math.Clamp( 1 + Number( "Size" ), 0.2f, 3 ) ) );
					break;
				case Shoot when labels.TryGetValue( target, out var gun ): scene.Shots.Add( new( time, target, ModelName( gun ) ) ); break;
				case Bleed when Text( "BloodType" ) != "" && !scene.Wounds.Any( x => x.Actor == target && x.Position.Equals( Position() ) ): scene.Wounds.Add( new( time, target, Position() ) ); break;
			}
		}
	}

	/// <summary>The second of something is "wagon02x 1", and its animations "wagon02x_1".</summary>
	static string ClipName( string label ) => label.Replace( ' ', '_' );

	/// <summary>"muzzle_shotgun 1:effect1" is the first of this scene's "muzzle_shotgun".</summary>
	static string EffectName( string label )
	{
		var name = label.Split( ':' )[0].TrimEnd();
		var space = name.LastIndexOf( ' ' );
		return space > 0 && name[(space + 1)..].All( char.IsAsciiDigit ) ? name[..space] : name;
	}

	/// <summary>Events keep their details in a list of their own, and point to them by position.</summary>
	public static RbfNode Argument( RbfNode item, List<RbfNode> arguments )
	{
		var link = item["pEventArgs"];
		var index = link?["ref"]?.Number ?? link?.Number;
		return index is { } i && i >= 0 && i < arguments.Count ? arguments[(int)i] : link;
	}

	/// <summary>
	/// A scene's animations are cut into numbered files that play one after another. Their lengths give where each part
	/// starts. A file can carry on from one place to the next, so sections also end where the place changes.
	/// </summary>
	/// <param name="lengths">Seconds in each file, in order.</param>
	public static void Split( CutsceneDescription scene, IReadOnlyList<float> lengths )
	{
		var whole = scene.Sections[0];
		// Some scenes have it all in the first file and then again in pieces
		for ( var i = 0; whole.Duration > 0 && i < lengths.Count; i++ )
			if ( lengths.Take( i + 1 ).Sum() > whole.Duration - 0.05f ) { lengths = [.. lengths.Take( i + 1 )]; break; }
		var sum = lengths.Sum();
		if ( sum <= 0 ) return;
		if ( whole.Duration > 0 && MathF.Abs( sum - whole.Duration ) > 0.5f ) scene.Notes.Add( $"animations run {sum:0.0}s but the scene is {whole.Duration:0.0}s" );
		var places = scene.Places.Count > 0 ? scene.Places : [new( 0, whole.Offset, whole.Heading )];
		scene.Sections.Clear();
		var file = 0f;
		for ( var i = 0; i < lengths.Count; i++ )
		{
			if ( lengths[i] <= 0 ) continue;
			var end = file + lengths[i];
			// A place that changes within a frame of a file's end changes with the file
			float[] starts = [file, .. places.Select( x => x.Start ).Where( x => x > file + OneFrame && x < end - OneFrame )];
			for ( var k = 0; k < starts.Length; k++ )
			{
				var (start, stop) = (starts[k], k + 1 < starts.Length ? starts[k + 1] : end);
				var place = places.Last( x => x.Start <= start + OneFrame || x == places[0] );
				scene.Sections.Add( new CutsceneSection
				{
					Start = start, Duration = stop - start, Offset = place.Offset, Heading = place.Heading, ClipDictionary = DictionaryName( scene.Name, i ), ClipStart = start - file, CameraClip = whole.CameraClip, CameraCues = whole.CameraCues,
					Actors = whole.Actors, OnlyAnimated = true,
					// Listed from the scene's own origin, wherever the part they're in is
					Hidden = [.. whole.Hidden.Select( x => (x.Position + whole.Offset - place.Offset, x.Model, x.Radius) )]
				} );
			}
			file = end;
		}
		foreach ( var recording in whole.Recordings )
			if ( scene.At( recording.Delay + OneFrame ) is { } section ) section.Recordings.Add( recording with { Delay = Math.Max( 0, recording.Delay - section.Start ) } );
	}

	const float OneFrame = 1 / 30f;

	/// <summary>Every scene's files have the same names, so they're told apart by the scene's folder.</summary>
	public static string DictionaryName( string scene, int part ) => $"{scene}_dict-{part}";

	/// <summary>People are named with the node they hang from, as "player:character_root".</summary>
	static string ModelName( string label ) => label.IndexOf( ':' ) is var colon and > 0 ? label[..colon] : label;
}
