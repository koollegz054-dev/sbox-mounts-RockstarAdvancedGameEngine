using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>
/// Who's about in San Andreas. A list of boxes says which part of the state a place is in, another which timetable that goes by, the
/// timetables how many of which group of people are out at each time of the day, and a last one who's in each group.
/// </summary>
internal sealed class StatePopulace
{
	readonly List<(RVec3 Min, RVec3 Max, string Times)> boxes = [];
	readonly Dictionary<string, Crowd[]> crowds = new( StringComparer.OrdinalIgnoreCase );

	/// <param name="zones">popzone.ipl.</param>
	/// <param name="cycle">popcycle.dat.</param>
	/// <param name="binds">zonebind.ymt.</param>
	/// <param name="groups">popgroups.ymt.</param>
	/// <param name="nameOf">The name of a model there is by its hash, or null.</param>
	public StatePopulace( string zones, string cycle, PsoFile binds, PsoFile groups, Func<uint, string> nameOf )
	{
		var people = new Dictionary<uint, List<string>>();
		foreach ( var group in groups.Root.Items( "pedGroups" ) )
			people[group.Hashed( "Name" )] = [.. group.Items( "models" ).Select( x => nameOf( x.Hashed( "Name" ) ) ).Where( x => x is not null )];

		string times = null;
		var byHash = new Dictionary<uint, string>();
		foreach ( var line in Lines( cycle ) )
		{
			if ( line.StartsWith( "POP_SCHEDULE" ) ) { times = ""; continue; }
			if ( line.StartsWith( "END_POP_SCHEDULE" ) || times is null ) { times = null; continue; }
			if ( times.Length == 0 ) { times = line; crowds[times] = new Crowd[12]; byHash[RageHash.Of( times )] = times; continue; }
			// Two hours each. There's another day of them for the weekend.
			var row = Array.FindIndex( crowds[times], x => x is null );
			if ( row < 0 ) continue;
			var v = line.Split( [' ', '\t'], StringSplitOptions.RemoveEmptyEntries );
			int Number( int i ) => i < v.Length && int.TryParse( v[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n ) ? n : 0;
			var crowd = new Crowd { People = Number( 0 ) + Number( 1 ), Vehicles = Number( 2 ) };
			var from = Array.IndexOf( v, "peds" );
			for ( var i = from + 1; from >= 0 && i + 1 < v.Length && v[i] != "cars"; i += 2 )
				if ( Number( i + 1 ) is > 0 and var share && people.TryGetValue( RageHash.Of( v[i] ), out var those ) )
					foreach ( var who in those ) crowd.Walkers.Add( (who, share / (float)those.Count) );
			crowd.Drivers.AddRange( crowd.Walkers );
			crowds[times][row] = crowd;
		}

		var goes = new Dictionary<uint, string>();
		foreach ( var zone in binds.Root.Items( "zones" ) )
			if ( byHash.TryGetValue( zone.Hashed( "spName" ), out var name ) ) goes[zone.Hashed( "zoneName" )] = name;
		foreach ( var line in Lines( zones ) )
		{
			var v = line.Split( ',', StringSplitOptions.TrimEntries );
			float N( int i ) => float.TryParse( v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var x ) ? x : 0;
			if ( v.Length < 8 || !goes.TryGetValue( RageHash.Of( v[0] ), out var name ) ) continue;
			boxes.Add( (new( N( 1 ), N( 2 ), N( 3 ) ), new( N( 4 ), N( 5 ), N( 6 ) ), name) );
		}
	}

	public int Zones => boxes.Count;
	public int Timetables => crowds.Count;

	/// <summary>Who's about at a place, in the game's metres, and an hour of the day.</summary>
	public Crowd At( RVec3 place, float hour )
	{
		var best = float.MaxValue;
		string times = null;
		foreach ( var (min, max, name) in boxes )
		{
			float dx = Math.Max( Math.Max( min.X - place.X, place.X - max.X ), 0 ), dy = Math.Max( Math.Max( min.Y - place.Y, place.Y - max.Y ), 0 ), dz = Math.Max( Math.Max( min.Z - place.Z, place.Z - max.Z ), 0 ), away = dx * dx + dy * dy + dz * dz;
			// Of several that overlap the smallest says most
			if ( away == 0 ) away = -1e6f / Math.Max( 1, (max.X - min.X) * (max.Y - min.Y) );
			if ( away < best ) (best, times) = (away, name);
		}
		return times is null ? null : crowds[times][Math.Clamp( (int)(hour / 2), 0, 11 )];
	}

	static IEnumerable<string> Lines( string text ) => (text ?? "").Split( '\n' ).Select( x => x.Trim() ).Where( x => x.Length > 0 && !x.StartsWith( "//" ) );
}
