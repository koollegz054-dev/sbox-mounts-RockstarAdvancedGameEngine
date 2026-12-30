using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>
/// GTA V's list of sets of animations. A set is one file, and another set to look in for whatever isn't in that. A gun's own
/// often has nothing but how their fingers go around it, and what it's a kind of has the rest.
/// </summary>
internal sealed class ClipSets7
{
	/// <summary>By the hash of a set's name: those of its file and of the next set, and what they're called if that was said.</summary>
	readonly Dictionary<uint, (uint File, string Called, uint Next, string After)> sets = [];

	public int Count => sets.Count;

	/// <summary>Adds the main list.</summary>
	public void Add( PsoFile list )
	{
		foreach ( var (key, set) in list.Root.Map( "clipSets" ) )
			if ( set.Exists ) sets[key] = (set.Hashed( "clipDictionaryName" ), null, set.Hashed( "fallbackId" ), null);
	}

	/// <summary>Adds one of those the game's additions have, which are written out.</summary>
	public void Add( MetaText list )
	{
		foreach ( var set in list.Items( "clipSets" ) )
		{
			if ( set.Mark( "key" ) is not { Length: > 0 } name ) continue;
			string file = set["clipDictionaryName"].Text, next = set["fallbackId"].Text;
			sets[RageHash.Of( name )] = (Hash( file ), file, Hash( next ), next);
		}
		static uint Hash( string text ) => string.IsNullOrEmpty( text ) ? 0 : RageHash.Of( text );
	}

	/// <summary>The files to look in for a set's animations, best first.</summary>
	/// <param name="called">What a file is called, from the hash of that, or null if there's none.</param>
	public List<string> Files( string set, Func<uint, string> called )
	{
		var found = new List<string>();
		if ( string.IsNullOrEmpty( set ) ) return found;
		var (at, name) = (RageHash.Of( set ), set);
		// None of them is this long, unless it goes round in circles
		for ( var i = 0; i < 16; i++ )
		{
			if ( !sets.TryGetValue( at, out var known ) )
			{
				// Not every one of them is on a list. Those are files by the same name
				foreach ( var other in Guess( name ) ) Take( other );
				break;
			}
			Take( string.IsNullOrEmpty( known.Called ) ? called( known.File ) : known.Called );
			if ( known.Next == 0 ) break;
			(at, name) = (known.Next, known.After ?? called( known.Next ));
		}
		return found;

		void Take( string file ) { if ( !string.IsNullOrEmpty( file ) && !found.Contains( file, StringComparer.OrdinalIgnoreCase ) ) found.Add( file.ToLowerInvariant() ); }
	}

	/// <summary>
	/// What usually comes after a set by its name: "weapons@rifle@lo@carbine" is one of "weapons@rifle@lo@", which is one of
	/// "weapons@rifle@". Additions put "anim@" in front of theirs, but what those are kinds of has none.
	/// </summary>
	internal static IEnumerable<string> Guess( string set )
	{
		if ( string.IsNullOrEmpty( set ) ) yield break;
		yield return set;
		if ( set.StartsWith( "anim@", StringComparison.OrdinalIgnoreCase ) ) set = set[5..];
		for ( var at = set.TrimEnd( '@' ).LastIndexOf( '@' ); at > "weapons".Length; at = set.LastIndexOf( '@', at - 1 ) ) yield return set[..(at + 1)];
	}
}
