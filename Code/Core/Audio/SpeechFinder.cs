using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Animation;
using RageMounts.Core.Cutscenes;

namespace RageMounts.Core.Audio;

/// <summary>
/// Works out where in a recording part of an RDR1 scene starts. A scene made of several only says so for the first, the
/// rest have anything from a few seconds to a minute before them. Faces move when people speak, so this slides one along
/// the other until they agree. On real scenes that comes within a tenth of a second.
/// </summary>
internal static class SpeechFinder
{
	const int PerSecond = 30;
	/// <summary>How much sooner a face moves than it's heard. Measured on a scene that does say where it starts.</summary>
	const float Lead = 0.25f;

	/// <summary>How much every face in a set of animations is moving, for each frame of a section.</summary>
	/// <param name="into">What to add it to.</param>
	/// <param name="at">Which entry the section's first frame goes in.</param>
	public static void AddMovement( CutsceneSection section, List<RageClip> clips, float[] into, int at )
	{
		foreach ( var actor in section.Actors )
		{
			var timeline = CutsceneTimeline.Resolve( clips, actor.Clip, actor.Cues, section );
			for ( var i = 0; i < timeline.Count; i++ )
			{
				var (start, clip, stop) = timeline[i];
				ushort[] parts = [.. clip.Tracks.Where( x => x.Track == TrackId.FaceShape ).Select( x => x.Bone )];
				if ( parts.Length == 0 ) continue;
				var last = new float[parts.Length];
				var end = Math.Min( Math.Min( stop, section.Duration ), i + 1 < timeline.Count ? timeline[i + 1].Start : float.MaxValue );
				var first = (int)MathF.Ceiling( Math.Max( 0, start ) * PerSecond );
				for ( var frame = first; frame < end * PerSecond && at + frame < into.Length; frame++ )
				{
					var time = frame / (float)PerSecond - start;
					if ( time > clip.Duration ) break;
					var moved = 0f;
					for ( var p = 0; p < parts.Length; p++ )
					{
						var value = clip.Value( TrackId.FaceShape, parts[p], time ) ?? 0;
						if ( frame > first ) moved += Math.Min( 1, MathF.Abs( value - last[p] ) );
						last[p] = value;
					}
					into[at + frame] += moved;
				}
			}
		}
	}

	/// <summary>How loud speech is, for each frame.</summary>
	public static float[] Loudness( short[] samples, int rate )
	{
		var step = rate / PerSecond;
		var result = new float[samples.Length / step];
		// Leaves out rumble below voices and hiss above them
		float low = 1 - MathF.Exp( -2 * MathF.PI * 200 / rate ), high = 1 - MathF.Exp( -2 * MathF.PI * 3000 / rate );
		float rumble = 0, rumble2 = 0, smooth = 0;
		for ( var i = 0; i < result.Length; i++ )
		{
			double sum = 0;
			for ( var k = i * step; k < (i + 1) * step; k++ )
			{
				var x = samples[k] - (rumble += (samples[k] - rumble) * low);
				x -= rumble2 += (x - rumble2) * low;
				smooth += (x - smooth) * high;
				sum += smooth * smooth;
			}
			result[i] = (float)Math.Sqrt( sum / step );
		}
		return result;
	}

	/// <summary>Seconds into the recording that the movement starts, or null if they never clearly agree.</summary>
	public static float? Find( float[] loudness, float[] movement )
	{
		float[] heard = Stand( loudness, 10 ), seen = Stand( movement, 0.05f );
		// What's shown has to be nearly all there
		var most = heard.Length - seen.Length * 4 / 5;
		if ( seen.Length < PerSecond * 3 || most <= 0 || movement.Count( x => x > 0.05f ) < PerSecond ) return null;
		var scores = new float[most];
		for ( var from = 0; from < most; from++ )
		{
			var count = Math.Min( seen.Length, heard.Length - from );
			double both = 0, a = 1e-6, b = 1e-6;
			for ( var i = 0; i < count; i++ )
			{
				both += heard[from + i] * seen[i];
				a += heard[from + i] * heard[from + i];
				b += seen[i] * seen[i];
			}
			scores[from] = (float)(both / Math.Sqrt( a * b ));
		}
		var best = Array.IndexOf( scores, scores.Max() );
		var next = scores.Where( ( _, i ) => Math.Abs( i - best ) > PerSecond / 2 ).DefaultIfEmpty( 0 ).Max();
		return scores[best] < 0.12f || scores[best] < next * 1.25f ? null : Math.Max( 0, best / (float)PerSecond - Lead );
	}

	/// <summary>On a scale that suits ears, less how it is on average over a few seconds either side.</summary>
	static float[] Stand( float[] values, float floor )
	{
		const int around = PerSecond * 3 / 2;
		var logs = values.Select( x => MathF.Log( x + floor ) ).ToArray();
		var sums = new double[logs.Length + 1];
		for ( var i = 0; i < logs.Length; i++ ) sums[i + 1] = sums[i] + logs[i];
		return [.. logs.Select( ( x, i ) =>
		{
			int from = Math.Max( 0, i - around ), to = Math.Min( logs.Length, i + around );
			return x - (float)((sums[to] - sums[from]) / (to - from));
		} )];
	}
}
