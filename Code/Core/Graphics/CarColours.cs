using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>
/// GTA IV's car paint (carcols.dat): a numbered list of colours, and for each car the combinations it comes in. A
/// combination is the body, the second colour, the shine, and for a few cars a fourth.
/// </summary>
internal sealed class CarColours
{
	/// <summary>Red, green and blue from 0 to 1, as they'd be on a screen.</summary>
	public List<RVec3> Colours { get; } = [];
	public Dictionary<string, List<int[]>> Cars { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Adds a file's colours after the ones already there, which is how an episode numbers its own.</summary>
	public void Add( string text )
	{
		string part = null;
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = (raw.IndexOf( '#' ) is var note and >= 0 ? raw[..note] : raw).Trim();
			if ( line.Length == 0 ) continue;
			if ( line is "col" or "car" or "car3" or "car4" or "end" ) { part = line; continue; }
			// Some are missing a comma here and there
			var v = line.Split( [',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries );
			if ( part == "col" )
			{
				if ( v.Length >= 3 ) Colours.Add( new( Number( v[0] ) / 255f, Number( v[1] ) / 255f, Number( v[2] ) / 255f ) );
				continue;
			}
			var each = part switch { "car" => 2, "car3" => 3, "car4" => 4, _ => 0 };
			if ( each > 0 && v.Length > each ) Cars[v[0]] = [.. v.Skip( 1 ).Select( Number ).Chunk( each ).Where( x => x.Length == each )];
		}
	}

	public void Clear() { Colours.Clear(); Cars.Clear(); }

	/// <summary>
	/// A few combinations a car comes in, spread over all it has. Empty if it isn't listed. Where it starts differs by car,
	/// as most list black first and a menu of black cars isn't much to look at.
	/// </summary>
	public List<int[]> Some( string car, int most )
	{
		if ( !Cars.TryGetValue( car, out var all ) ) return [];
		var different = all.DistinctBy( x => string.Join( ',', x ) ).ToList();
		var (count, start) = (Math.Min( most, different.Count ), different.Count == 0 ? 0 : (int)(RageHash.Of( car ) % (uint)different.Count));
		return [.. Enumerable.Range( 0, count ).Select( x => different[(start + x * different.Count / count) % different.Count] )];
	}

	/// <summary>The colour for one of a material's paint numbers, which start at 1. White if there isn't one.</summary>
	public RVec3 Pick( IReadOnlyList<int> combination, int number )
	{
		var index = combination is null || combination.Count == 0 ? -1 : combination[number <= combination.Count ? number - 1 : 0];
		return index >= 0 && index < Colours.Count ? Colours[index] : new( 1, 1, 1 );
	}

	static int Number( string text ) => int.TryParse( text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n ) ? n : 0;
}
