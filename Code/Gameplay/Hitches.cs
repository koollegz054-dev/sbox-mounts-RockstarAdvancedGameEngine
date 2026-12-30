using Sandbox.Diagnostics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Says in the log what held the game up when it stood still, as nobody can tell from looking at it. The usual reason is memory
/// being tidied, but it can as well be a model that's large, or something that has nothing to do with the games.
/// </summary>
internal static class Hitches
{
	/// <summary>Milliseconds that are too long for one frame, seconds between saying so, and how often to say it at most.</summary>
	const double TooLong = 120;
	const float Between = 15;
	const int Most = 60;

	static readonly List<string> built = [];
	static double building, worst;
	static string reason;
	static int times, said;
	static float from = -1, rested;
	static int used;

	/// <summary>Something was put together on the main thread, which has to wait for it.</summary>
	public static void Built( string name, double milliseconds ) { building += milliseconds; if ( built.Count < 8 && milliseconds > 1 ) built.Add( $"{name} {milliseconds:0}" ); }

	/// <summary>Once a frame, when s&amp;box has added up the last one.</summary>
	public static void Tick()
	{
		var took = PerformanceStats.FrameTime * 1000;
		if ( from < 0 ) from = RealTime.Now;
		// Loading screens take as long as they like
		if ( took > TooLong && took < 60_000 && RealTime.Now - from > 5 )
		{
			times++;
			if ( took > worst )
			{
				worst = took;
				var parts = PerformanceStats.Timings.GetMain().Where( x => x.History.Size > 0 && x.Name is not ("GcPause" or "Idle") ).Select( x => (x.Name, Took: x.History[0].TotalMs) )
					.Where( x => x.Took > 5 ).OrderByDescending( x => x.Took ).Take( 4 ).Select( x => $"{x.Name.ToLowerInvariant()} {x.Took:0}" ).ToArray();
				reason = $"{PerformanceStats.GcPause / 10_000f:0} ms of it was memory being tidied ({PerformanceStats.Gen0Collections}/{PerformanceStats.Gen1Collections}/{PerformanceStats.Gen2Collections}), with "
					+ $"{PerformanceStats.BytesAllocated / 1048576f:0.0} MB of it new since the frame before; {(parts.Length > 0 ? string.Join( ", ", parts ) : "nothing s&box counts took long")}"
					+ $"{(built.Count > 0 ? $"; {building:0} ms went into building {string.Join( ", ", built )}" : "")}. The graphics card took {PerformanceStats.GpuFrametime:0} ms";
			}
		}
		built.Clear();
		building = 0;
		// Nobody has read anything for a while, so what's set aside for that can go
		if ( RealTime.Now - rested > 40 )
		{
			if ( used == Core.Io.RagePool.Times && Core.Io.RagePool.Held > 0 ) Core.Io.RagePool.Clear();
			(used, rested) = (Core.Io.RagePool.Times, RealTime.Now);
		}
		if ( times == 0 || RealTime.Now - from < Between ) return;
		if ( said++ < Most )
			Log.Info( $"RAGE: the game stood still {times}x in {RealTime.Now - from:0} s, for {worst:0} ms at most: {reason}. "
				+ $"In use: {PerformanceStats.ApproximateProcessMemoryUsage / 1048576} MB by all of s&box, {Core.Io.RagePool.Held >> 20} MB set aside by the mounts" );
		(times, worst, from) = (0, 0, RealTime.Now);
	}
}
