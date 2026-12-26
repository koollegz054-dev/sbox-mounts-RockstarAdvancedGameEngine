using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace RageMounts.Core.Io;

/// <summary>
/// Adds up where loading time goes, so slow parts can be found instead of guessed. Work on several threads at once is
/// summed, so the parts can come to more than the total.
/// </summary>
internal sealed class LoadTimes
{
	readonly object sync = new();
	readonly Stopwatch total = Stopwatch.StartNew();
	readonly Dictionary<string, (TimeSpan Time, int Count, TimeSpan Longest)> parts = [];

	public T Measure<T>( string part, Func<T> action )
	{
		var timer = Stopwatch.StartNew();
		try { return action(); }
		finally { Add( part, timer.Elapsed ); }
	}

	public void Add( string part, TimeSpan time )
	{
		lock ( sync )
		{
			var known = parts.GetValueOrDefault( part );
			parts[part] = (known.Time + time, known.Count + 1, time > known.Longest ? time : known.Longest);
		}
	}

	/// <summary>Every part, slowest first, as "1.24s: models 0.80s (34x, longest 90ms), clips 0.10s".</summary>
	public override string ToString()
	{
		lock ( sync )
			return $"{total.Elapsed.TotalSeconds:0.00}s: {string.Join( ", ", parts.OrderByDescending( x => x.Value.Time ).Select( x =>
				$"{x.Key} {x.Value.Time.TotalSeconds:0.00}s{(x.Value.Count > 1 ? $" ({x.Value.Count}x, longest {x.Value.Longest.TotalMilliseconds:0}ms)" : "")}" ) )}";
	}
}
