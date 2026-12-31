using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Cutscenes;

/// <summary>
/// Reads GTA V's cutscenes (.cut). Each has a list of everything that's in it, and a list of what happens when. Its animations
/// are in as many files as there are shots, numbered from nought.
/// </summary>
internal static class Cut7Reader
{
	/// <summary>The numbers of what can happen.</summary>
	const int LoadScene = 0, LoadAudio = 4, LoadModels = 6, UnloadModels = 7, Hide = 14, Unhide = 15, FadeOut = 20, FadeIn = 21, StartsMoving = 22, StopsMoving = 23, PlayAudio = 28, Subtitle = 30, Wears = 34, LightOn = 74, LightOff = 75, VehicleLook = 258;

	/// <summary>What nearly every scene's camera is called.</summary>
	static readonly uint Camera = RageHash.Of( "exportcamera" );

	/// <param name="nameOf">What a model is called, by its hash, as the file mostly only has that.</param>
	/// <param name="hasClips">Whether there's a file of animations with a name.</param>
	public static CutsceneDescription Read( byte[] file, string name, Func<uint, string> nameOf, Func<string, bool> hasClips = null )
	{
		var pso = new PsoFile( file );
		var root = pso.Root;
		if ( !root.Is( "rage__cutfCutsceneFile2" ) ) throw new RageFormatException( $"{name}: this isn't a cutscene" );
		var result = new CutsceneDescription { Name = name };
		var startHour = root.Float( "fTimeOfDay", root.Int( "iHour", root.Int( "iHours", -1 ) ) );
		if ( startHour is >= 0 and < 24 )
		{
			var clock = startHour + Math.Clamp( root.Int( "iMinute", root.Int( "iMinutes" ) ), 0, 59 ) / 60f;
			result.Skies.Add( new( 0, 0, clock, clock, 0 ) );
		}
		if ( root.Hashed( "weather" ) is var weather and not 0 ) result.Skies.Add( new( 0, 0, 0, 0, weather ) );
		var length = root.Float( "fTotalDuration" );
		if ( !(length > 0) || length > 7200 ) throw new RageFormatException( $"{name}: it's {length} seconds long" );
		string Named( uint hash ) => hash == 0 ? null : hash == Camera ? "exportcamera" : nameOf( hash ) ?? pso.NameOf( hash )?.ToLowerInvariant() ?? $"0x{hash:x8}";

		// Everyone and everything in it. Several of the same are told apart by a number after the name.
		var actors = new List<CutsceneActor>();
		var recordings = new Dictionary<int, (string Name, float Skip)>();
		var hidden = new Dictionary<int, (RVec3 Position, string Model, float Radius)>();
		var closed = new List<(RVec3 Min, RVec3 Max)>();
		var lights = new Dictionary<int, ListedLight>();
		var same = new Dictionary<uint, int>();
		string camera = null;
		foreach ( var thing in root.Items( "pCutsceneObjects" ) )
		{
			if ( !thing.Exists ) continue;
			var id = thing.Int( "iObjectId" );
			if ( thing.Is( "rage__cutfPedModelObject" ) || thing.Is( "rage__cutfPropModelObject" ) || thing.Is( "rage__cutfVehicleModelObject" ) || thing.Is( "rage__cutfWeaponModelObject" ) )
			{
				var model = thing.Hashed( "StreamingName" );
				if ( Named( model ) is not { } called ) continue;
				var before = same.GetValueOrDefault( model );
				same[model] = before + 1;
				actors.Add( new CutsceneActor { Index = id, Model = called, Clip = before == 0 ? called : $"{called}^{before}" } );
			}
			else if ( thing.Is( "rage__cutfCameraObject" ) ) camera ??= Named( thing.Hashed( "cName" ) );
			else if ( thing.Is( "rage__cutfAudioObject" ) && Recording( thing.Text( "cName" ) ?? Named( thing.Hashed( "cName" ) ) ) is { } recording ) recordings[id] = (recording, thing.Float( "fOffset" ));
			else if ( thing.Is( "rage__cutfHiddenModelObject" ) || thing.Is( "rage__cutfFixupModelObject" ) )
				hidden[id] = (thing.Vector( "vPosition" ).Xyz, Named( thing.Hashed( "cName" ) ), Math.Max( 0.5f, thing.Float( "fRadius" ) ));
			else if ( thing.Is( "rage__cutfLightObject" ) || thing.Is( "rage__cutfAnimatedLightObject" ) )
				lights[id] = Light( thing, thing.Is( "rage__cutfAnimatedLightObject" ) ? Named( thing.Hashed( "cName" ) ) : null );
		}

		var what = root.Items( "pCutsceneEventArgsList" );
		PsoFile.Item More( PsoFile.Item happens ) => happens.Int( "iEventArgsIndex", -1 ) is var index and >= 0 && index < what.Length ? what[index] : default;
		var places = new List<ScenePlace> { new( 0, root.Vector( "vOffset" ).Xyz, root.Float( "fRotation" ) ) };
		var sounds = new List<(float Time, string Name, float Skip)>();
		foreach ( var happens in root.Items( "pCutsceneLoadEventList" ).Concat( root.Items( "pCutsceneEventList" ) ).Where( x => x.Exists ).OrderBy( x => x.Float( "fTime" ) ) )
		{
			var time = happens.Float( "fTime" );
			var who = happens.Int( "iObjectId", -1 );
			var with = More( happens );
			switch ( happens.Int( "iEventId", -1 ) )
			{
				case LoadScene when with.Has( "vOffset" ): places.Add( new( time, with.Vector( "vOffset" ).Xyz, with.Float( "fRotation" ) ) ); break;
				case PlayAudio:
					if ( recordings.TryGetValue( who, out var recording ) ) sounds.Add( (time, recording.Name, recording.Skip) );
					break;
				case FadeOut or FadeIn when with.Exists:
					result.Fades.Add( new( time, with.Float( "fValue" ), happens.Int( "iEventId" ) == FadeOut ) );
					break;
				case Subtitle when with.Exists:
					result.Lines.Add( new( time, time + with.Float( "fSubtitleDuration" ), Named( with.Hashed( "cName" ) ) ) );
					break;
				case Wears when actors.Find( x => x.Index == who ) is { } person:
					person.Clothes.Add( (time, with.Int( "iComponent" ), new PedPiece( with.Int( "iDrawable" ), with.Int( "iTexture" ) )) );
					break;
				case VehicleLook when actors.Find( x => x.Index == who ) is { } car:
					car.Paint ??= [with.Int( "iMainBodyColour" ), with.Int( "iSecondBodyColour" ), with.Int( "iSpecularColour" ), with.Int( "iWheelTrimColour" )];
					break;
				case LightOn when lights.TryGetValue( who, out var on ): on.On.Add( time ); break;
				case LightOff when lights.TryGetValue( who, out var off ): off.Off.Add( time ); break;
			}
		}
		foreach ( var part in root.Items( "concatDataList" ) )
			if ( part.Exists && part.Hashed( "cSceneName" ) != 0 ) places.Add( new( part.Float( "fStartTime" ), part.Vector( "vOffset" ).Xyz, part.Float( "fRotation" ) ) );
		// If the scene doesn't say when it starts playing, it's from the beginning
		if ( sounds.Count == 0 ) foreach ( var recording in recordings.Values ) sounds.Add( (0, recording.Name, recording.Skip) );

		var cuts = root.Floats( "cameraCutList" ).Where( x => x > 0 && x < length ).Prepend( 0 ).ToArray();
		for ( var i = 0; i < cuts.Length; i++ )
		{
			var end = i + 1 < cuts.Length ? cuts[i + 1] : length;
			var clips = $"{name}-{i}";
			if ( hasClips?.Invoke( clips ) == false ) result.Notes.Add( $"there's no '{clips}'" );
			var place = places.Where( x => x.Start <= cuts[i] + 0.01f ).OrderBy( x => x.Start ).Last();
			var section = new CutsceneSection
			{
				Start = cuts[i],
				Duration = end - cuts[i],
				Offset = place.Offset,
				Heading = place.Heading,
				ClipDictionary = clips,
				CameraClip = camera ?? "exportcamera",
				Actors = actors,
				OnlyAnimated = true,
				Hidden = [.. hidden.Values],
				Closed = closed
			};
			section.SceneLights.AddRange( lights.Values );
			// A recording that starts a hair before a shot belongs to it
			foreach ( var (time, sound, skip) in sounds ) if ( time >= cuts[i] - 0.01f && time < end - 0.01f ) section.Recordings.Add( new( Math.Max( 0, time - cuts[i] ), sound, skip ) );
			result.Sections.Add( section );
		}
		return result;
	}

	/// <summary>The scene has the name its recording was made under, with a folder and an ending.</summary>
	static string Recording( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		name = name[(name.LastIndexOfAny( ['/', '\\'] ) + 1)..].ToLowerInvariant();
		return name.EndsWith( ".wav" ) ? name[..^4] : name;
	}

	static ListedLight Light( PsoFile.Item light, string clip ) => new( new StageLight( light.Vector( "vPosition" ).Xyz, light.Vector( "vDirection" ).Xyz, light.Vector( "vColour" ).Xyz, light.Float( "fIntensity" ), light.Float( "fFallOff" ),
		light.Int( "iLightType" ) == 2 ? Math.Clamp( light.Float( "fConeAngle" ), 0, 175 ) : 0 ), clip, [], [] );
}
