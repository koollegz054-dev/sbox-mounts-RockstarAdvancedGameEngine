using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Animation;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Cutscenes;

/// <summary>An animation and when it starts and stops, in seconds into its section. It can have started before the section did.</summary>
internal readonly record struct TimedClip( float Start, RageClip Clip, float Stop = float.PositiveInfinity );

/// <summary>Works out what an actor or camera plays through one section.</summary>
internal static class CutsceneTimeline
{
	/// <param name="clips">The section's animations.</param>
	/// <param name="name">What the scene calls the actor or camera.</param>
	/// <param name="cues">When it changes animation, over the whole scene. Empty if it only has one.</param>
	public static List<TimedClip> Resolve( List<RageClip> clips, string name, IReadOnlyList<SceneCue> cues, CutsceneSection section )
	{
		var result = new List<TimedClip>();
		// An animation that was already playing when this file of them starts begins again there
		var file = section.Start - section.ClipStart;
		var known = false;
		foreach ( var cue in cues.OrderBy( x => x.Time ) )
		{
			if ( cue.Time >= section.Start + section.Duration - 0.001f ) break;
			// Not in this section's file means it had already finished
			if ( RageClip.Find( clips, cue.Clip ) is not { } clip ) continue;
			known = true;
			if ( cue.Stop > section.Start + Frame ) result.Add( new( (section.ContinuousCues ? cue.Time : Math.Max( file, cue.Time )) - section.Start, clip, cue.Stop - section.Start ) );
		}
		if ( !known && RageClip.Find( clips, name ) is { } only ) result.Add( new( -section.ClipStart, only ) );
		return result;
	}

	const float Frame = 1 / 30f;

	/// <summary>
	/// What's playing at a time, or null if nothing is: before the first one starts, and once one's been taken off. One
	/// that runs out before then holds its final frame.
	/// </summary>
	public static TimedClip? At( List<TimedClip> timeline, float time )
	{
		for ( var i = timeline.Count - 1; i >= 0; i-- )
			if ( timeline[i].Start <= time + 0.0001f ) return time <= timeline[i].Stop + Frame ? timeline[i] : null;
		return null;
	}
}

/// <summary>Where a cutscene's camera is and which way it faces, in the game's own axes.</summary>
/// <param name="FieldOfView">Degrees from the bottom of the picture to the top.</param>
internal readonly record struct CameraShot( RVec3 Position, RVec3 Forward, RVec3 Up, float FieldOfView )
{
	/// <summary>
	/// GTA IV has tracks just for cameras, and its cameras look along Y with Z up. RDR1 moves cameras like any other
	/// object, looking along -Z with Y up. Both were checked against where the people are, over thousands of moments of
	/// real scenes, and RDR1's against the camera cuts its scenes list.
	/// </summary>
	public static CameraShot? Read( RageClip clip, RageGame game, float time )
	{
		if ( clip is null ) return null;
		var (place, turn, bone) = Tracks( clip );
		if ( clip.Position( place, bone, time ) is not { } position || clip.Rotation( turn, bone, time ) is not { } rotation ) return null;
		var (forward, up) = game != RageGame.Rdr1 ? (new RVec3( 0, 1, 0 ), new RVec3( 0, 0, 1 )) : (new RVec3( 0, 0, -1 ), new RVec3( 0, 1, 0 ));
		float? Fov( byte track ) => clip.Tracks.Where( x => x.Track == track ).Select( x => clip.Value( track, x.Bone, time ) ).FirstOrDefault( x => x is > 1 and < 170 );
		return new CameraShot( position, rotation.Rotate( forward ), rotation.Rotate( up ), Fov( TrackId.CutsceneCameraFov ) ?? Fov( TrackId.CameraFov ) ?? 45 );
	}

	static (byte Place, byte Turn, ushort Bone) Tracks( RageClip clip )
	{
		var special = clip.HasTrack( TrackId.CameraPosition );
		byte place = special ? TrackId.CameraPosition : TrackId.BonePosition, turn = special ? TrackId.CameraRotation : TrackId.BoneRotation;
		return (place, turn, clip.Tracks.Where( x => x.Track == place ).Select( x => x.Bone ).DefaultIfEmpty().Min());
	}

	/// <summary>
	/// One camera animation holds many shots, and changes shot from one frame to the next. Blending those two frames would
	/// show a moment of neither, so this gives the time of the last frame before the change to use until it's over.
	/// </summary>
	public static float HoldBeforeCut( RageClip clip, float time )
	{
		if ( clip is null || clip.Frames < 3 ) return time;
		var step = 1 / clip.FrameRate;
		// Times are sums of others, so one that's meant to be a frame can come out a hair before it
		var frame = MathF.Floor( time * clip.FrameRate + 0.01f );
		if ( frame < 0 || frame >= clip.Frames - 1 ) return time;
		var (place, turn, bone) = Tracks( clip );
		// Sampled mid-frame so rounding can't pick the neighbour
		RVec3 Where( float f ) => clip.PositionAtFrame( place, bone, (int)Math.Clamp( f, 0, clip.Frames - 1 ) ) ?? default;
		RVec3 Facing( float f ) => (clip.RotationAtFrame( turn, bone, (int)Math.Clamp( f, 0, clip.Frames - 1 ) ) ?? RQuat.Identity).Rotate( new( 0.6f, 0.64f, 0.48f ) );
		bool Jumps( Func<float, RVec3> what, float least )
		{
			var jump = Length( what( frame + 1 ) - what( frame ) );
			return jump > least && jump > 3 * Math.Max( Length( what( frame ) - what( frame - 1 ) ), Length( what( frame + 2 ) - what( frame + 1 ) ) );
		}
		return Jumps( Where, 0.2f ) || Jumps( Facing, 0.08f ) ? frame * step : time;
	}

	static float Length( RVec3 v ) => MathF.Sqrt( v.LengthSquared );
}

/// <summary>A light that's part of a scene, in the game's own axes and metres.</summary>
/// <param name="Position">From the scene's origin.</param>
/// <param name="Cone">Degrees across the beam, or 0 if it shines all round.</param>
internal readonly record struct StageLight( RVec3 Position, RVec3 Direction, RVec3 Colour, float Strength, float Range, float Cone )
{
	/// <summary>GTA IV animates the lights of each scene along with everything else.</summary>
	public static StageLight? Read( RageClip clip, float time )
	{
		if ( clip?.Position( TrackId.LightColour, 0, time ) is not { } colour || clip.Position( TrackId.BonePosition, 0, time ) is not { } position ) return null;
		var direction = clip.Position( TrackId.LightDirection, 0, time ) ?? default;
		return new StageLight( position, direction, colour, clip.Value( TrackId.LightStrength, 0, time ) ?? 0, clip.Value( TrackId.LightRange, 0, time ) ?? 0,
			direction.LengthSquared > 0.01f ? Math.Clamp( clip.Value( TrackId.LightCone, 0, time ) ?? 0, 0, 175 ) : 0 );
	}
}

/// <summary>Where a scene's camera goes, to have those places ready before it gets there.</summary>
internal static class CameraPath
{
	/// <summary>
	/// The places it's in from some moment on, leaving out those next to another. When it covers a lot of ground they're
	/// further apart, so there are never more than asked for.
	/// </summary>
	/// <param name="path">Where it is at each time, in order.</param>
	/// <param name="span">Seconds to look ahead.</param>
	/// <param name="apart">Metres between two of them at least.</param>
	public static List<RVec3> Ahead( IReadOnlyList<(float Time, RVec3 Place)> path, float from, float span, int most, float apart )
	{
		var result = new List<RVec3>();
		if ( most <= 0 ) return result;
		for ( ; ; apart *= 1.6f )
		{
			result.Clear();
			var fits = true;
			foreach ( var (time, place) in path )
			{
				if ( time < from ) continue;
				if ( time > from + span ) break;
				if ( result.Exists( x => (x - place).LengthSquared < apart * apart ) ) continue;
				if ( result.Count == most ) { fits = false; break; }
				result.Add( place );
			}
			if ( fits ) return result;
		}
	}
}
