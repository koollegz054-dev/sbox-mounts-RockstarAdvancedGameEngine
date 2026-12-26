using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RageMounts.Core.World;

/// <summary>Who and what is about somewhere, by the names of their models, and how likely each is.</summary>
internal sealed class Crowd
{
	/// <summary>The most people on foot and vehicles there are at once, by the game's own reckoning.</summary>
	public int People { get; init; }
	public int Vehicles { get; init; }
	public List<(string Name, float Share)> Walkers { get; init; } = [];
	/// <summary>Who drives and rides. The same people as walk, if the game doesn't say.</summary>
	public List<(string Name, float Share)> Drivers { get; init; } = [];
	public List<(string Name, float Share)> Driven { get; init; } = [];
	/// <summary>Horses with a rider, which Red Dead Redemption has besides its wagons, and animals that belong to nobody.</summary>
	public List<(string Name, float Share)> Ridden { get; init; } = [];
	public List<(string Name, float Share)> Wild { get; init; } = [];

	/// <param name="random">From 0 to 1.</param>
	public static string Pick( IReadOnlyList<(string Name, float Share)> from, float random )
	{
		var left = random * from.Sum( x => x.Share );
		foreach ( var (name, share) in from ) if ( (left -= share) <= 0 ) return name;
		return from.Count > 0 ? from[^1].Name : null;
	}
}

/// <summary>Which people and vehicles belong where. GTA IV has tables of it for each of its neighbourhoods.</summary>
internal sealed class GtaPopulace
{
	readonly List<(RVec3 Min, RVec3 Max, string Zone)> boxes = [];
	readonly Dictionary<string, Crowd> crowds = new( StringComparer.Ordinal );

	/// <param name="zones">info.zon.</param>
	/// <param name="cycle">popcycle.dat.</param>
	/// <param name="cars">cargrp.dat.</param>
	/// <param name="people">pedgrp.dat.</param>
	/// <param name="has">Whether there's a model by a name.</param>
	/// <param name="often">How often a vehicle is seen, in hundredths of an ordinary one.</param>
	public GtaPopulace( string zones, string cycle, string cars, string people, Func<string, bool> has, Func<string, float> often )
	{
		foreach ( var line in Lines( zones ) )
		{
			var v = line.Split( ',', StringSplitOptions.TrimEntries );
			if ( v.Length < 10 || !float.TryParse( v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ax ) || CityMap.NameOf( v[9] ) is not { } name ) continue;
			float N( int i ) => float.TryParse( v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var x ) ? x : 0;
			boxes.Add( (new( Math.Min( ax, N( 5 ) ), Math.Min( N( 3 ), N( 6 ) ), 0 ), new( Math.Max( ax, N( 5 ) ), Math.Max( N( 3 ), N( 6 ) ), 0 ), Plain( name )) );
		}

		// A line each in the same order as the columns of the first table, named in the comment at its end
		var groups = new List<(string Name, string[] Cars)>();
		foreach ( var line in Lines( cars ) )
			if ( line[0] != '#' && line.IndexOf( '#' ) is var hash and > 0 )
				groups.Add( (Group( line[(hash + 1)..] ), [.. line[..hash].Split( ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries ).Select( x => x.ToLowerInvariant() ).Where( has )]) );
		var walkers = new Dictionary<string, List<string>>();
		List<string> into = null;
		foreach ( var line in Lines( people ) )
		{
			if ( line.StartsWith( '#' ) ) { if ( line.Contains( "POPCYCLE_GROUP_" ) ) walkers[Group( line )] = into = []; continue; }
			// One of the models is called that, and is
			if ( into is not null && line.ToLowerInvariant() is var who and not "empty" && has( who ) ) into.Add( who );
		}

		string zone = null;
		var row = 0;
		foreach ( var line in Lines( cycle ) )
		{
			if ( line.StartsWith( "//" ) )
			{
				if ( line.IndexOf( "POPCYCLE_ZONE_" ) is var at and > 0 ) (zone, row) = (Plain( line[(at + 14)..] ), 0);
				continue;
			}
			// Two hours each. It's always about noon here.
			if ( zone is null || row++ != 6 || crowds.ContainsKey( zone ) ) continue;
			var v = line.Split( [' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries ).Select( x => int.TryParse( x, out var n ) ? n : 0 ).ToArray();
			if ( v.Length < 8 ) continue;
			var crowd = new Crowd { People = v[0], Vehicles = v[2] };
			for ( var i = 0; i + 6 < v.Length && i < groups.Count; i++ )
			{
				if ( v[i + 6] <= 0 ) continue;
				var (name, driven) = groups[i];
				foreach ( var car in driven ) crowd.Driven.Add( (car, v[i + 6] * Math.Clamp( often( car ), 10, 200 ) / 100f / driven.Length) );
				if ( walkers.TryGetValue( name, out var known ) ) foreach ( var who in known ) crowd.Walkers.Add( (who, v[i + 6] / (float)known.Count) );
			}
			crowd.Drivers.AddRange( crowd.Walkers );
			if ( crowd.Walkers.Count > 0 ) crowds[zone] = crowd;
		}
	}

	public int Count => crowds.Count;

	/// <summary>Who's about at a place, in the game's metres.</summary>
	public Crowd At( RVec3 place )
	{
		var best = float.MaxValue;
		string zone = null;
		foreach ( var (min, max, name) in boxes )
		{
			// Bridges and tunnels are in nobody's neighbourhood, so take the nearest
			float dx = Math.Max( Math.Max( min.X - place.X, place.X - max.X ), 0 ), dy = Math.Max( Math.Max( min.Y - place.Y, place.Y - max.Y ), 0 ), away = dx * dx + dy * dy;
			// Of several that overlap the smallest says most
			if ( away == 0 ) away = -1e6f / Math.Max( 1, (max.X - min.X) * (max.Y - min.Y) );
			if ( away < best && Find( name ) is not null ) (best, zone) = (away, name);
		}
		return zone is null ? crowds.Values.FirstOrDefault() : Find( zone );
	}

	/// <summary>The two tables don't always spell a name alike.</summary>
	Crowd Find( string zone ) => crowds.TryGetValue( zone, out var found ) ? found : crowds.FirstOrDefault( x => x.Key.Length > 4 && (zone.StartsWith( x.Key ) || x.Key.StartsWith( zone ) || zone.EndsWith( x.Key )) ).Value;

	static IEnumerable<string> Lines( string text ) => (text ?? "").Split( '\n' ).Select( x => x.Trim() ).Where( x => x.Length > 0 );
	static string Plain( string name ) => new( [.. name.Where( char.IsLetterOrDigit ).Select( char.ToUpperInvariant )] );
	static string Group( string comment )
	{
		var at = comment.IndexOf( "POPCYCLE_GROUP_", StringComparison.Ordinal );
		if ( at < 0 ) return "";
		var name = comment[(at + 15)..];
		var end = 0;
		while ( end < name.Length && (char.IsLetterOrDigit( name[end] ) || name[end] == '_') ) end++;
		return name[..end];
	}
}

/// <summary>
/// Who's about in Red Dead Redemption. What its own scripts say is locked away in them, so this goes by what its people are
/// called: where they're from, and what they do.
/// </summary>
internal sealed class RdrPopulace
{
	readonly WorldPlace[] towns;
	readonly Crowd[] crowds;

	/// <summary>How far from the middle of a town there are still people in the street.</summary>
	const float Town = 130;

	/// <param name="models">Every person and animal there is.</param>
	/// <param name="vehicles">Every wagon and car, and how often it's seen.</param>
	public RdrPopulace( IEnumerable<string> models, IEnumerable<(string Name, float Often)> vehicles, IEnumerable<WorldPlace> places )
	{
		towns = [.. places];
		var all = models.ToArray();
		var wagons = vehicles.Where( x => x.Often > 0 ).ToArray();
		List<(string, float)> People( string who, string does )
		{
			var races = who.Split( ' ' );
			var jobs = does.Split( ' ' );
			var result = new List<(string, float)>();
			foreach ( var name in all )
			{
				if ( name.Split( '_' ) is not ["amb", var kind, var job] ) continue;
				var plain = job.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' );
				if ( !races.Contains( kind ) || !jobs.Contains( plain ) ) continue;
				// Some jobs have dozens of people and others only one
				result.Add( (name, 1f / MathF.Sqrt( all.Count( x => x.StartsWith( $"amb_{kind}_{plain}", StringComparison.Ordinal ) ) )) );
			}
			return result;
		}
		List<(string, float)> Animals( string names ) => [.. all.Where( x => names.Split( ' ' ).Any( n => x.StartsWith( n, StringComparison.Ordinal ) ) ).Select( x => (x, 1f) )];
		var horses = Animals( "horsestandard horsemale horsemangy" );
		const string working = "farmer rancher laborer traveler hunter oldfarmer oldrancher cowboy";
		Crowd Make( int people, string who, string does, string drivers, bool cars, string wild, bool mules = false ) => new()
		{
			People = people, Vehicles = 6, Walkers = People( who, does ), Drivers = People( drivers, working ), Ridden = mules ? [.. horses, .. Animals( "mulemexico" )] : horses,
			Driven = [.. wagons.Where( x => cars || !(x.Name.StartsWith( "car0", StringComparison.Ordinal ) || x.Name.StartsWith( "truck", StringComparison.Ordinal )) ).Select( x => (x.Name, x.Often) )], Wild = Animals( wild )
		};
		crowds =
		[
			Make( 14, "mc fc mb fb mh fa ma", "townfolk farmer rancher ranchwife oldranchwife traveler laborer blacksmith shopkeeper oldtownfolk oldrancher oldfarmer businessman gunslinger", "mc mb", false, "coyote deer rabbit armadillo vulture" ),
			Make( 14, "mh fh", "farmer laborer blacksmith businessman oldwife pueblofolk traveler gunslinger oldfarmer townfolk", "mh", false, "coyote goat rabbit armadillo", true ),
			Make( 18, "mc fc mb fb ma fa", "townfolk businessman oldbusinessman socialite factoryworker docksworker traveler laborer genericclerk railroadstaff oldtownfolk shopkeeper", "mc mb", true, "deer elk fox rabbit wolf" )
		];
	}

	/// <summary>Whether a place, in the game's metres, is in a town, a village or a ranch.</summary>
	public bool InTown( RVec3 place ) => towns.Any( x => Away( x.Position, place ) < Town * Town );

	static float Away( RVec3 a, RVec3 b ) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z);

	/// <summary>Mexico is south of the river, and West Elizabeth east of the next one.</summary>
	public Crowd At( RVec3 place ) => place.X > -600 && place.Z < 3000 ? crowds[2] : place.Z > 3050 ? crowds[1] : crowds[0];
}
