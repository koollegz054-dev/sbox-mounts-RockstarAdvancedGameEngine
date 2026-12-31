using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Cutscenes;

/// <summary>
/// Reads Red Dead Redemption 2's cutscenes (.yas). Each has everyone and everything that's in it, and is cut into parts that play in
/// the order a list says. A part has its own time, and says who does what from when to when, where the camera is and how far
/// into the recording it starts. Most of what it calls things isn't known, only the hash of that.
/// </summary>
internal static class YasReader
{
	/// <summary>What the things in a scene are, and what can happen in it.</summary>
	const uint Person = 0x64d97283, Object = 0x44dee094, Vehicle = 0x9db2addd, Lamp = 0x980f6d2a,
		Moves = 0x0cb4f193, Films = 0x4591b45b, Sounds = 0x98b6594b, Says = 0x2e338a28, Lights = 0x6ce15ac9, Relights = 0x9d6eb5b9, Fades = 0xfca61c6d, Songs = 0xb4e72c13, Weathers = 0x2c58be21, Hours = 0xcb18c954;
	/// <summary>The names of some of what they say.</summary>
	const string Lists = "0xa60b9780", SongEvent = "0xfa288610", SoundFrom = "0x9055e356", ClipFrom = "0x6b2e466b", LightAt = "0x2c935844", Light = "0xeadd2534", FadesIn = "0x098ce013", FadesOut = "0x938693b5", WeatherTo = "0xed863daf", FromMinute = "0x8620e2e0", ToMinute = "0x2307dde9", TextFile = "0xd744802f", Text = "0x14ff380c";

	/// <summary>One of its people or things.</summary>
	/// <param name="Outfit">The hash of what somebody wears, or 0 for whatever they usually do.</param>
	public readonly record struct Cast( int Index, uint Model, uint Outfit, uint Kind );
	internal static bool IsPerson( Cast actor ) => actor.Kind == Person;

	/// <summary>What the scene is besides what every game's has.</summary>
	/// <param name="Cast">By <see cref="CutsceneActor.Index"/>.</param>
	/// <param name="Clips">For each part, the clips needed from each animation dictionary.</param>
	public sealed record Extra( Dictionary<int, Cast> Cast, List<Dictionary<uint, HashSet<uint>>> Clips );

	/// <param name="recording">What its recording is called.</param>
	/// <param name="keepUnnamed">Keep unlabelled peds for an insert with a known cast.</param>
	/// <param name="modelOf">What a model is called, by the hash of that.</param>
	/// <param name="namesOf">What the animations of a file are called, by the hashes of those.</param>
	public static (CutsceneDescription Scene, Extra More) Read( byte[] file, string name, string recording, Func<uint, string> modelOf, Func<uint, IReadOnlyDictionary<uint, string>> namesOf, bool keepUnnamed = false )
	{
		var pso = new PsoFile( file );
		var root = pso.Root;
		if ( root.Kind != 0x1ebddb5b ) throw new RageFormatException( $"{name}: this isn't a cutscene" );
		var result = new CutsceneDescription { Name = name };
		var origin = root.Inside( "sceneOrigin" ).Matrix( "matrix" ) is { } at ? at[3].Xyz : default;
		var heading = root.Inside( "sceneOrigin" ).Matrix( "matrix" ) is { } turned && MathF.Abs( turned[0].X ) + MathF.Abs( turned[0].Y ) > 0.1f ? MathF.Atan2( turned[0].Y, turned[0].X ) * 180 / MathF.PI : 0;

		var cast = new Dictionary<uint, Cast>();
		var lamps = new Dictionary<uint, StageLight>();
		foreach ( var (id, thing) in root.Map( "entities" ) )
		{
			if ( !thing.Exists ) continue;
			if ( thing.Kind is Person or Object or Vehicle )
			{
				var model = thing.Hashed( "debugModelName" );
				if ( model == 0 ) model = thing.Hashed( "modelName" );
				if ( model != 0 || keepUnnamed && thing.Kind == Person ) cast[id] = new( cast.Count + 1, model, thing.Kind == Person ? thing.Hashed( "outfit" ) : 0, thing.Kind );
			}
			else if ( thing.Kind == Lamp && thing.Inside( LightAt ).Matrix( "matrix" ) is { } place ) lamps[id] = LampOf( thing.Inside( Light ), place );
		}

		// The longest list has all of it. The others are for playing only some.
		var parts = root.Map( "sections" ).ToDictionary( x => x.Key, x => x.What );
		var order = root.Map( Lists ).Select( x => x.What.Ints( "sections" ) ).Where( x => x.Length > 0 ).MaxBy( x => x.Length ) ?? [.. parts.Keys.Select( x => (int)x )];
		var clips = new List<Dictionary<uint, HashSet<uint>>>();
		var time = 0f;
		var heard = float.NaN;
		foreach ( uint id in order )
		{
			if ( !parts.TryGetValue( id, out var part ) ) continue;
			var section = new CutsceneSection { Start = time, Offset = origin, Heading = heading, OnlyAnimated = true, ContinuousCues = true };
			var used = new Dictionary<uint, HashSet<uint>>();
			var actorFiles = new Dictionary<uint, uint>();
			var acts = new Dictionary<uint, CutsceneActor>();
			var lit = new List<(uint Lamp, StageLight Light, float From, float To)>();
			var tunes = new List<(float When, uint What)>();
			float length = 0, from = float.NaN;
			string camera = null;

			// Which animation it is, and since when if it's only going on with one after a change of shot
			(string Name, float Begun)? Playing( PsoFile.Item happens )
			{
				var which = happens.Inside( "clip" );
				uint inside = which.Hashed( "clipDictionaryName" ), hash = which.Hashed( "clipName" );
				if ( inside == 0 || hash == 0 ) return null;
				if ( !namesOf( inside ).TryGetValue( hash, out var called ) ) return null;
				if ( !used.TryGetValue( inside, out var needed ) ) used[inside] = needed = [];
				needed.Add( hash );
				return (called, happens.Float( "startTime" ) - Math.Max( 0, happens.Float( ClipFrom ) ));
			}

			// What's inside another thing that happens counts from when that starts
			void Go( PsoFile.Item list, float since = 0 )
			{
				foreach ( var happens in list.Items( "events" ) )
				{
					if ( !happens.Exists ) continue;
					float start = since + happens.Float( "startTime" ), stop = since + happens.Float( "endTime" );
					var who = happens.Inside( "entity" ).Hashed( "entityId" );
					switch ( happens.Kind )
					{
						case Moves when cast.TryGetValue( who, out var one ) && Playing( happens ) is var (clip, begun):
							length = Math.Max( length, stop );
							actorFiles.TryAdd( who, happens.Inside( "clip" ).Hashed( "clipDictionaryName" ) );
							if ( !acts.TryGetValue( who, out var actor ) )
								acts[who] = actor = new() { Index = one.Index, Model = modelOf( one.Model ) ?? $"0x{one.Model:x8}", Clip = clip, Wears = one.Outfit };
							if ( actor.Cues.Count > 0 && actor.Cues[^1].Clip == clip ) actor.Cues[^1] = actor.Cues[^1] with { Stop = Math.Max( actor.Cues[^1].Stop, time + stop ) };
							else actor.Cues.Add( new( time + Math.Min( start, since + begun ), clip, time + stop ) );
							break;
						case Films when Playing( happens ) is var (clip, begun):
							length = Math.Max( length, stop );
							camera ??= clip;
							if ( section.CameraCues.Count == 0 || section.CameraCues[^1].Clip != clip ) section.CameraCues.Add( new( time + since + begun, clip ) );
							break;
						case Sounds when happens.Float( SoundFrom ) is var into && start < 0.05f: from = into; length = Math.Max( length, stop ); break;
						case Says when happens.Text( Text ) is { Length: > 0 } line:
							result.Lines.Add( new( time + start, time + stop, line ) );
							if ( happens.Text( TextFile ) is { Length: > 0 } texts && !result.TextFiles.Contains( texts, StringComparer.OrdinalIgnoreCase ) ) result.TextFiles.Add( texts );
							break;
						case Lights when lamps.TryGetValue( who, out var lamp ): lit.Add( (who, lamp, start, stop) ); break;
						case Relights when lamps.TryGetValue( who, out var lamp ): lit.Add( (who, Relit( lamp, happens ), start, stop) ); break;
						case Songs when happens.Hashed( SongEvent ) is var tune and not 0: tunes.Add( (start, tune) ); break;
						case Weathers when (uint)happens.Int( WeatherTo ) is var sky and not 0: result.Skies.Add( new( time + start, time + stop, 0, 0, sky ) ); break;
						case Hours: result.Skies.Add( new( time + start, time + stop, happens.Int( "startHour" ) + happens.Int( FromMinute ) / 60f, happens.Int( "endHour" ) + happens.Int( ToMinute ) / 60f, 0 ) ); break;
						case Fades:
							result.Fades.Add( new( time + start, happens.Float( FadesIn ), true ) );
							result.Fades.Add( new( time + stop - happens.Float( FadesOut ), happens.Float( FadesOut ), false ) );
							break;
					}
					var under = happens.Inside( "pChildren" );
					if ( under.Exists ) Go( under, start );
				}
			}
			Go( part.Inside( "events" ) );
			if ( length <= 0 || used.Count == 0 ) continue;

			// The camera's first shot can start a moment after everyone else
			foreach ( var (idOfActor, actor) in acts )
			{
				var own = actorFiles[idOfActor];
				var names = namesOf( own );
				if ( actor.Clip.Replace( "_dual_", "_face_" ) is var face && face != actor.Clip && names.ContainsKey( RageHash.Of( face ) ) ) { actor.FaceClip = face; used[own].Add( RageHash.Of( face ) ); }
				// One that lasts as long as the part needs no list
				if ( actor.Cues.Count == 1 && MathF.Abs( actor.Cues[0].Time - time ) <= 0.001f && actor.Cues[0].Stop >= time + length - 0.05f ) actor.Cues.Clear();
				section.Actors.Add( actor );
			}
			section.Actors.Sort( ( a, b ) => a.Index.CompareTo( b.Index ) );
			section.CameraClip = camera ?? "exportcamera";
			if ( section.CameraCues.Count == 1 && MathF.Abs( section.CameraCues[0].Time - time ) <= 0.001f ) section.CameraCues.Clear();
			section.Duration = length;
			section.ClipDictionary = $"{name}#{clips.Count}";
			foreach ( var group in lit.GroupBy( x => (x.Lamp, x.Light) ) )
				section.SceneLights.Add( new( group.Key.Light, null, [.. group.Select( x => time + x.From )], [.. group.Select( x => time + x.To )] ) );
			// It says how far into the recording every part starts, but that only matters where it doesn't simply go on
			if ( float.IsFinite( from ) && !(MathF.Abs( from - heard ) < 0.12f) ) section.Recordings.Add( new( 0, recording, Math.Max( 0, from ) ) );
			var begins = float.IsFinite( from ) ? from : result.Sections.Count == 0 ? 0 : heard;
			foreach ( var (when, tune) in tunes ) result.Music.Add( (begins + when, tune) );
			if ( float.IsFinite( from ) ) heard = from; else if ( result.Sections.Count == 0 ) { section.Recordings.Add( new( 0, recording ) ); heard = 0; }
			heard += length;
			clips.Add( used );
			result.Sections.Add( section );
			time += length;
		}
		if ( result.Sections.Count == 0 ) throw new RageFormatException( $"{name}: nothing happens in it" );
		result.Skies.Sort( ( a, b ) => a.Start.CompareTo( b.Start ) );
		// A fade in at the very end is only it being taken off
		result.Fades.RemoveAll( x => !x.Out && x.Start >= time - 0.05f );
		return (result, new( cast.Values.ToDictionary( x => x.Index ), clips ));
	}

	/// <summary>They point along their second axis, and are as bright as they'd be on their own in the dark.</summary>
	static StageLight LampOf( PsoFile.Item light, RVec4[] place )
	{
		var colour = light.Ints( "colour" );
		return new( place[3].Xyz, light.Int( "lightType" ) == 2 ? place[1].Xyz : default, colour.Length < 3 ? new( 1, 1, 1 ) : new( colour[0] / 255f, colour[1] / 255f, colour[2] / 255f ), Bright( light.Float( "intensity" ) ), light.Float( "falloff" ),
			light.Int( "lightType" ) == 2 ? Math.Clamp( light.Float( "coneOuterAngle" ) * 2, 1, 170 ) : 0 );
	}

	static StageLight Relit( StageLight lamp, PsoFile.Item with )
	{
		var colour = (uint)with.Int( "colour" );
		return lamp with
		{
			Colour = colour == 0 ? lamp.Colour : new( (colour >> 16 & 0xFF) / 255f, (colour >> 8 & 0xFF) / 255f, (colour & 0xFF) / 255f ),
			Strength = Bright( with.Float( "intensity" ) ),
			Range = with.Float( "falloff" ) is > 0 and var range ? range : lamp.Range,
			Cone = lamp.Cone > 0 && with.Float( "coneOuterAngle" ) is > 0 and var cone ? Math.Clamp( cone * 2, 1, 170 ) : lamp.Cone
		};
	}

	/// <summary>Some are given in the thousands and others as one or less, as the camera adjusts to them. Here it doesn't.</summary>
	static float Bright( float intensity ) => !(intensity > 0) ? 0 : intensity <= 4 ? intensity : MathF.Min( 8, 4 + MathF.Log10( intensity / 4 ) );
}
