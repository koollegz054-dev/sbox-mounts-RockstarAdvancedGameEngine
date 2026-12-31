using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Cutscenes;

/// <summary>An animation someone plays for part of a scene.</summary>
/// <param name="Stop">When it's taken off again. Between that and the next they aren't in the scene.</param>
internal readonly record struct SceneCue( float Time, string Clip, float Stop = float.PositiveInfinity );

/// <summary>A recording that starts during a section.</summary>
/// <param name="Delay">Seconds into the section.</param>
/// <param name="Skip">Seconds into the recording to start from. They're longer than what's shown at both ends.</param>
/// <param name="Unsure">Set when the scene doesn't say where to start from, see <see cref="Audio.SpeechFinder"/>.</param>
internal readonly record struct SceneRecording( float Delay, string Name, float Skip = 0, bool Unsure = false );

/// <summary>Something like a muzzle flash, dust or a spray of blood.</summary>
/// <param name="Name">What the game calls it, as "blood_entry".</param>
/// <param name="Clip">The animation that carries it around. Its Z axis is the way the effect goes.</param>
/// <param name="Position">Where it starts, from the origin of its part of the scene.</param>
internal readonly record struct SceneEffect( float Start, float Stop, string Name, string Clip, RVec3 Position );

/// <summary>Blood that soaks into what somebody's wearing.</summary>
/// <param name="Actor">Who, by <see cref="CutsceneActor.Index"/>.</param>
/// <param name="Position">Where on them, as they stand before any animation.</param>
internal readonly record struct SceneWound( float Start, int Actor, RVec3 Position );

/// <summary>A gun going off. Its flash is mostly an effect of its own.</summary>
/// <param name="Actor">The gun, by <see cref="CutsceneActor.Index"/>.</param>
/// <param name="Gun">What kind it is, as "revolver_cattleman01x".</param>
internal readonly record struct SceneShot( float Start, int Actor, string Gun );

/// <summary>Blood on the ground.</summary>
/// <param name="Across">Metres.</param>
internal readonly record struct ScenePool( float Start, RVec3 Position, float Across );

/// <summary>The screen going dark, or coming back.</summary>
internal readonly record struct SceneFade( float Start, float Seconds, bool Out );

/// <summary>What the game makes the sky at some time in a scene, in seconds from its start: the hour it is, and what that becomes until it stops, or else the hash of a weather. With no hour and no weather, it's what it is without any of them.</summary>
internal readonly record struct SceneSky( float Start, float Stop, float From, float To, uint Weather );

/// <summary>Something that's said.</summary>
/// <param name="Name">What the game calls it, until the text is known.</param>
internal readonly record struct SceneLine( float Start, float Stop, string Name, string Text = null );

/// <summary>A stretch of a scene that was made in a place of its own, which everything in it is relative to.</summary>
internal readonly record struct ScenePlace( float Start, RVec3 Offset, float Heading );

/// <summary>One of the lights GTA V lists for a scene.</summary>
/// <param name="Light">What it's like, from the scene's origin.</param>
/// <param name="Clip">What moves it, or null.</param>
/// <param name="On">When it's lit and when it's put out, in seconds from the start of the scene.</param>
internal sealed record ListedLight( StageLight Light, string Clip, List<float> On, List<float> Off )
{
	public bool IsOn( float time )
	{
		var on = On.Where( x => x <= time + 0.001f ).DefaultIfEmpty( float.NegativeInfinity ).Max();
		return on > float.NegativeInfinity && on >= Off.Where( x => x <= time + 0.001f ).DefaultIfEmpty( float.NegativeInfinity ).Max();
	}

	/// <summary>Whether it's lit at any time between two.</summary>
	public bool IsOnBetween( float from, float to ) => IsOn( from ) || On.Any( x => x > from && x < to );
}

/// <summary>One performer or prop and the clip that moves it.</summary>
internal sealed class CutsceneActor
{
	public int Index;
	public string Model;
	public string Clip;
	/// <summary>The animation for the face, kept apart from the body's. Null if there isn't one.</summary>
	public string FaceClip;
	/// <summary>What this actor puts on and when, in seconds from the start of the scene. Slots never listed wear their first piece.</summary>
	public List<(float Time, int Slot, PedPiece Piece)> Clothes = [];
	/// <summary>Hats, glasses and earrings, as GTA IV numbers them: which one, and where it goes.</summary>
	public List<(int Which, int Where)> Props = [];
	/// <summary>What colours a car of GTA IV's is painted, or null if the scene doesn't say.</summary>
	public int[] Paint;
	/// <summary>For Red Dead Redemption 2, the hash of the name of what they have on, or 0 if the scene doesn't say.</summary>
	public uint Wears;
	/// <summary>The same for what their face looks like.</summary>
	public uint Face;
	/// <summary>Whether their bandana is up over their face, which only RDR1's player has.</summary>
	public bool Bandana;
	/// <summary>Set when the scene takes their hat off, or has it as a prop of its own so it can fall.</summary>
	public bool Bareheaded;
	/// <summary>When set, this actor follows a bone of another instead of its own root.</summary>
	public int AttachedTo = -1;
	public ushort AttachedBone;
	/// <summary>When each of its animations starts and stops, in seconds from the start of the scene. Empty if it only has the one.</summary>
	public List<SceneCue> Cues = [];

	/// <summary>What's worn at a time.</summary>
	public Dictionary<int, PedPiece> Outfit( float time )
	{
		var result = new Dictionary<int, PedPiece>();
		foreach ( var (at, slot, piece) in Clothes.OrderBy( x => x.Time ) ) if ( at <= time + 0.001f ) result[slot] = piece;
		return result;
	}

	/// <summary>The outfits worn through a section and when each starts, in seconds into it. Always has at least one.</summary>
	public List<(float Start, Dictionary<int, PedPiece> Outfit)> Looks( CutsceneSection section )
	{
		var result = new List<(float, Dictionary<int, PedPiece>)> { (0, Outfit( section.Start )) };
		foreach ( var time in Clothes.Select( x => x.Time ).Where( x => x > section.Start + 0.001f && x < section.Start + section.Duration ).Distinct().Order() )
			result.Add( (time - section.Start, Outfit( time )) );
		return result;
	}
}

/// <summary>A continuous part of a cutscene, with its own set position and animation dictionary.</summary>
internal sealed class CutsceneSection
{
	public float Start, Duration;
	/// <summary>World position and heading the clips are relative to, in the game's own axes.</summary>
	public RVec3 Offset;
	public float Heading;
	public string ClipDictionary, CameraClip;
	/// <summary>How far into its animations this section starts, for a file of them that carries on from one place to another.</summary>
	public float ClipStart;
	/// <summary>Some clips continue across section boundaries and keep their own original start time.</summary>
	public bool ContinuousCues;
	public List<SceneRecording> Recordings = [];
	/// <summary>The recording, for scenes that have one per section.</summary>
	public string Audio
	{
		get => Recordings.Count == 0 ? null : Recordings[0].Name;
		set { Recordings.Clear(); if ( value is not null ) Recordings.Add( new( 0, value ) ); }
	}
	/// <summary>Animations that place this section's own lights.</summary>
	public List<string> Lights = [];
	/// <summary>Lights that are listed with the scene rather than animated, which only GTA V has.</summary>
	public List<ListedLight> SceneLights = [];
	public List<SceneCue> CameraCues = [];
	public List<CutsceneActor> Actors = [];
	/// <summary>Set when the actors are listed for the whole scene, so some may not appear in this part.</summary>
	public bool OnlyAnimated;
	/// <summary>World models hidden while this plays, because the scene brings its own version.</summary>
	public List<(RVec3 Position, string Model, float Radius)> Hidden = [];
	/// <summary>Boxes that nobody else can be in while this plays, as their lowest and highest corners from <see cref="Offset"/>. Only GTA IV lists them.</summary>
	public List<(RVec3 Min, RVec3 Max)> Closed = [];
}

internal sealed class CutsceneDescription
{
	public string Name;
	/// <summary>The episode this belongs to, or empty for the base game. Each brings its own player and map changes.</summary>
	public string Episode = "";
	public List<CutsceneSection> Sections = [];
	/// <summary>Where each stretch was made, for scenes in several places. Only kept until it's split into sections.</summary>
	public List<ScenePlace> Places = [];
	/// <summary>What else happens and when, in seconds from the start of the scene.</summary>
	public List<SceneEffect> Effects = [];
	public List<SceneWound> Wounds = [];
	public List<SceneShot> Shots = [];
	public List<ScenePool> Pools = [];
	public List<SceneFade> Fades = [];
	public List<SceneLine> Lines = [];
	/// <summary>What the game does with its music, by the hashes of what it calls that, and how far into the recording. Only Red Dead Redemption 2 says so here.</summary>
	public List<(float At, uint What)> Music = [];
	/// <summary>The files RDR1 has those in.</summary>
	public List<string> TextFiles = [];
	/// <summary>Seconds a recording of the scene has before its first frame.</summary>
	public float RunUp;
	/// <summary>What hour and weather it says it is, and when.</summary>
	public List<SceneSky> Skies = [];
	public List<string> Notes = [];
	public float Duration => Sections.Count == 0 ? 0 : Sections[^1].Start + Sections[^1].Duration;
	public CutsceneSection At( float time ) => Sections.LastOrDefault( x => time >= x.Start ) ?? Sections.FirstOrDefault();

	/// <summary>What's being said, or null. The latest if people talk over each other.</summary>
	public string Subtitle( float time ) => Lines.LastOrDefault( x => x.Text is not null && time >= x.Start && time < x.Stop ).Text;

	/// <summary>What was last said about the hour, which can go on while it's watched, and the hash of the weather or 0.</summary>
	public (float? Hour, uint Weather) SkyAt( float time )
	{
		float? hour = null;
		var weather = 0u;
		foreach ( var sky in Skies )
		{
			if ( sky.Start > time + 0.001f ) break;
			if ( sky.Weather != 0 ) weather = sky.Weather;
			else if ( float.IsNaN( sky.From ) ) (hour, weather) = (null, 0);
			else hour = sky.From + (sky.To - sky.From) * Math.Clamp( (time - sky.Start) / Math.Max( 0.01f, sky.Stop - sky.Start ), 0, 1 );
		}
		return (hour, weather);
	}

	/// <summary>Puts another scene in between two of this one's parts, or after the last.</summary>
	/// <param name="before">The number of the part it comes before.</param>
	public void Insert( CutsceneDescription other, int before )
	{
		var at = before < Sections.Count ? Sections[before].Start : Duration;
		var length = other.Duration;
		// Whoever's in it is somebody else, whatever number they have
		const int apart = 1000;
		foreach ( var section in Sections.Skip( before ) ) Shift( section, length );
		foreach ( var section in other.Sections )
		{
			Shift( section, at );
			foreach ( var actor in section.Actors ) actor.Index += apart * (before + 1);
		}
		Lines = [.. Lines.Select( x => x.Start < at ? x : x with { Start = x.Start + length, Stop = x.Stop + length } ), .. other.Lines.Select( x => x with { Start = x.Start + at, Stop = x.Stop + at } )];
		Lines.Sort( ( a, b ) => a.Start.CompareTo( b.Start ) );
		// The inserted scene owns the screen until the interrupted section resumes.
		var black = Darkness( at - 0.001f ) >= 0.5f;
		Fades = [.. Fades.Where( x => x.Start < at ), new SceneFade( at, black ? 0.25f : 0, false ),
			.. other.Fades.Where( x => x.Start < length ).Select( x => x with { Start = x.Start + at } ),
			new SceneFade( at + length, 0, black ),
			.. Fades.Where( x => x.Start >= at ).Select( x => x with { Start = x.Start + length } )];
		Skies = [.. Skies.Where( x => x.Start < at ), .. other.Skies.Select( x => x with { Start = x.Start + at, Stop = x.Stop + at } ), .. Skies.Where( x => x.Start >= at ).Select( x => x with { Start = x.Start + length, Stop = x.Stop + length } )];
		Sections.InsertRange( before, other.Sections );
	}

	static void Shift( CutsceneSection section, float by )
	{
		section.Start += by;
		static List<SceneCue> Later( List<SceneCue> cues, float by ) => [.. cues.Select( x => x with { Time = x.Time + by, Stop = x.Stop + by } )];
		section.CameraCues = Later( section.CameraCues, by );
		foreach ( var actor in section.Actors ) actor.Cues = Later( actor.Cues, by );
		section.SceneLights = [.. section.SceneLights.Select( x => x with { On = [.. x.On.Select( y => y + by )], Off = [.. x.Off.Select( y => y + by )] } )];
	}

	/// <summary>How dark the screen is, from 0 to 1.</summary>
	public float Darkness( float time )
	{
		var result = 0f;
		foreach ( var fade in Fades.OrderBy( x => x.Start ) )
		{
			if ( fade.Start > time ) break;
			var done = fade.Seconds > 0 ? Math.Clamp( (time - fade.Start) / fade.Seconds, 0, 1 ) : 1;
			result = fade.Out ? done : 1 - done;
		}
		return result;
	}
}
