using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RageMounts.Rdr1;

/// <summary>
/// RDR1 archives only store name hashes. This recovers names from the installed game's own files: every word-like
/// token found in its text, XML, scripts and resources is hashed, and tokens that match an archive entry name it.
/// Unmatched entries keep a stable 0xHASH name and still load.
/// </summary>
internal sealed class Rdr1Names
{
	const int Folder = -1, PlainFile = 0;

	/// <summary>What the names of people start with, by the part they play: gangs, the law, armies, strangers and so on.</summary>
	static readonly string[] People = ["player_", "companion_", "com_", "anc_", "misc_", "rcm_", "gan_", "gang_", "law_", "crm_", "arm_", "amb_", "zombie_", "dea_"];

	/// <summary>Whether a model is somebody, or an animal, going by its name.</summary>
	public static bool IsCharacter( string name )
	{
		if ( Core.Animation.AnimalMoves.Is( name ) ) return !name.Contains( "_set_" ) && !name.Contains( "_hat" ) && !name.Contains( "meat" ) && char.IsAsciiDigit( name[^1] );
		if ( !People.Any( name.StartsWith ) ) return false;
		// Their hats and other things have their wearer's name in front, and Armadillo's doors and flags start like the army does
		if ( name.Contains( "_set_" ) || name.Contains( "_hat" ) || name.Contains( "_prop" ) || name.IndexOf( "_cs_" ) > 0 ) return false;
		for ( var i = 2; i < name.Length; i++ )
			if ( name[i] == 'x' && char.IsAsciiDigit( name[i - 1] ) && char.IsAsciiDigit( name[i - 2] ) && (i + 1 == name.Length || name[i + 1] == '_') ) return false;
		return true;
	}

	/// <summary>Extensions worth trying on a bare word, and the resource type each one belongs to.</summary>
	static readonly (string Text, int[] Types)[] Extensions =
	[
		(".wft", [138]), (".wfd", [1]), (".wvd", [133]), (".wtd", [10]), (".wtx", [10]), (".was", [6]), (".wsi", [134]), (".wbd", [31]),
		(".wcdt", [31]), (".wedt", [11]), (".wst", [1]), (".wsc", [2]), (".wat", [30]), (".wsg", [18]),
		(".cutbin", [PlainFile]), (".cut", [PlainFile]), (".xml", [PlainFile]), (".txt", [PlainFile]), (".awc", [PlainFile]), (".rbf", [PlainFile]),
		(".tr", [PlainFile]), (".csv", [PlainFile]), (".fxlist", [PlainFile])
	];

	readonly Dictionary<uint, string> names = [];
	readonly Dictionary<uint, int> wanted;

	public Rdr1Names() => wanted = [];
	Rdr1Names( Dictionary<uint, int> shared ) => wanted = shared;

	public int Known => names.Count;
	public int Wanted => wanted.Count;
	public int Missing => wanted.Count - names.Count;

	public void Want( Rpf6Entry entry )
	{
		if ( entry.NameHash == 0 ) return;
		if ( !entry.IsDirectory ) wanted[entry.NameHash] = entry.ResourceType;
		else wanted.TryAdd( entry.NameHash, Folder );
	}
	public string Resolve( uint hash ) => names.TryGetValue( hash, out var name ) ? name : $"0x{hash:x8}";
	public bool IsKnown( uint hash ) => names.ContainsKey( hash );

	/// <summary>A second collector for the same entries, so several threads can search at once. Finish with <see cref="Merge"/>.</summary>
	public Rdr1Names Fork() => new( wanted );
	public void Merge( Rdr1Names other ) { foreach ( var (hash, name) in other.names ) Keep( hash, name ); }

	/// <summary>Identifies the set of entries, so a saved list is only used for the archives it was made from.</summary>
	public byte[] Fingerprint()
	{
		var data = new byte[wanted.Count * 8];
		var at = 0;
		foreach ( var (hash, type) in wanted.OrderBy( x => x.Key ) )
		{
			BitConverter.GetBytes( hash ).CopyTo( data, at );
			BitConverter.GetBytes( type ).CopyTo( data, at + 4 );
			at += 8;
		}
		return System.Security.Cryptography.SHA256.HashData( data );
	}

	/// <summary>The recovered names as text, for saving. No file contents are included.</summary>
	public byte[] Export() => Encoding.ASCII.GetBytes( string.Join( '\n', names.Values.Order( StringComparer.Ordinal ) ) );

	/// <summary>Reads a saved list back. Each name still has to hash to an entry, so a damaged list can't mislabel anything.</summary>
	public void Import( ReadOnlySpan<byte> saved )
	{
		while ( saved.Length > 0 )
		{
			var end = saved.IndexOf( (byte)'\n' );
			var line = end < 0 ? saved : saved[..end];
			saved = end < 0 ? [] : saved[(end + 1)..];
			if ( line.Length is > 0 and <= 200 ) Match( line, [], Finish( Continue( 0, line ) ) );
		}
	}

	/// <summary>Tries a name bare and with each extension, since sources mention both.</summary>
	public void Offer( string token ) => Offer( Encoding.ASCII.GetBytes( token ) );

	/// <summary>
	/// Names that follow from others. Character detail levels are named after the character, and a cutscene's animations
	/// are only numbered.
	/// </summary>
	public void OfferRelated()
	{
		for ( var i = 0; i < 256; i++ ) Offer( $"dict-{i}.wcdt" );
		foreach ( var name in names.Values.Where( x => x.EndsWith( ".wft", StringComparison.Ordinal ) ).ToArray() )
			foreach ( var level in new[] { "_hilod.wfd", "_medlod.wfd", ".wfd" } ) Offer( name[..^4] + level );
	}

	/// <summary>Finds identifier-like runs in any file, text or binary.</summary>
	public void Harvest( ReadOnlySpan<byte> data )
	{
		if ( Missing == 0 ) return;
		var start = -1;
		for ( var i = 0; i <= data.Length; i++ )
		{
			if ( i < data.Length && IsWord[data[i]] )
			{
				if ( start < 0 ) start = i;
				continue;
			}
			if ( start >= 0 && i - start is >= 3 and <= 200 ) Offer( data[start..i] );
			start = -1;
		}
	}

	static readonly bool[] IsWord = [.. Enumerable.Range( 0, 256 ).Select( x => x < 128 && (char.IsAsciiLetterOrDigit( (char)x ) || x is '_' or '.' or '/' or '\\' or '-') )];

	/// <summary>
	/// Hashes as it goes instead of building strings, as nearly every token is a miss. The hash of a name with an
	/// extension carries on from the hash of the name.
	/// </summary>
	void Offer( ReadOnlySpan<byte> token )
	{
		for ( int slash; (slash = token.IndexOfAny( (byte)'/', (byte)'\\' )) >= 0; token = token[(slash + 1)..] )
			if ( slash > 0 ) Match( token[..slash], [], Finish( Continue( 0, token[..slash] ) ) );
		if ( token.Length is < 2 or > 96 ) return;

		var dot = token.LastIndexOf( (byte)'.' );
		var stem = dot > 0 ? token[..dot] : token;
		var state = Continue( 0, stem );
		Match( stem, [], Finish( state ) );
		if ( dot > 0 ) Match( token, [], Finish( Continue( state, token[dot..] ) ) );
		foreach ( var extension in ExtensionBytes ) Match( stem, extension, Finish( Continue( state, extension ) ) );
	}

	static readonly byte[][] ExtensionBytes = [.. Extensions.Select( x => Encoding.ASCII.GetBytes( x.Text ) )];

	void Match( ReadOnlySpan<byte> stem, ReadOnlySpan<byte> extension, uint hash )
	{
		if ( !wanted.TryGetValue( hash, out var type ) ) return;
		var name = (Encoding.ASCII.GetString( stem ) + Encoding.ASCII.GetString( extension )).ToLowerInvariant();
		if ( Fits( name, type ) ) Keep( hash, name );
	}

	/// <summary>
	/// With millions of tokens some hash to an entry by chance. An entry's type says what its extension has to be,
	/// which rules most of those out.
	/// </summary>
	static bool Fits( string name, int type )
	{
		var expected = false;
		foreach ( var (text, types) in Extensions )
		{
			var fits = types.Contains( type );
			if ( name.EndsWith( text, StringComparison.Ordinal ) ) return fits;
			expected |= fits && type != PlainFile;
		}
		// An extension that isn't in the list can't be checked, so it's taken at its word
		return !expected || name.Contains( '.' );
	}

	/// <summary>If two names share a hash the shorter wins, so the result doesn't depend on which was found first.</summary>
	void Keep( uint hash, string name )
	{
		if ( names.TryGetValue( hash, out var known ) && (known.Length, known).CompareTo( (name.Length, name) ) <= 0 ) return;
		names[hash] = name;
	}

	// The same hash as RageHash.Of, split so it can be continued
	static uint Continue( uint hash, ReadOnlySpan<byte> text )
	{
		foreach ( var c in text )
		{
			hash += c is >= (byte)'A' and <= (byte)'Z' ? c + 32u : c == '\\' ? '/' : c;
			hash += hash << 10;
			hash ^= hash >> 6;
		}
		return hash;
	}

	static uint Finish( uint hash )
	{
		hash += hash << 3;
		hash ^= hash >> 11;
		return hash + (hash << 15);
	}
}
