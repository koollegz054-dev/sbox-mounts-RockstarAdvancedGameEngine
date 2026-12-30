using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Missions;

/// <summary>
/// What GTA IV has written down in one language: its .gxt files. They're split into parts, one for each mission's objectives
/// and another for what's said in it, and every text has a label that its scripts ask for it by. Only the parts that are
/// wanted are kept.
/// </summary>
internal sealed class GameTexts
{
	readonly Dictionary<uint, string> texts = [];

	/// <param name="file">The whole file.</param>
	/// <param name="parts">Which parts of it to read. "MAIN" is what every script has.</param>
	public GameTexts( byte[] file, params string[] parts )
	{
		const int entry = 12, label = 8;
		uint At( long place ) => place >= 0 && place + 4 <= file.Length ? BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( (int)place ) ) : throw new RageFormatException( "the file of texts is cut short" );
		bool Says( long place, string mark ) => place >= 0 && place + mark.Length <= file.Length && Encoding.Latin1.GetString( file, (int)place, mark.Length ) == mark;

		if ( !Says( 4, "TABL" ) ) throw new RageFormatException( "not one of GTA IV's files of texts" );
		if ( BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( 2 ) ) != 16 ) throw new RageFormatException( "its texts are kept in a way that isn't known" );
		var count = At( 8 ) / entry;
		for ( var i = 0; i < count; i++ )
		{
			var at = 12 + i * entry;
			var start = (long)At( at + 8 );
			var name = Encoding.Latin1.GetString( file, at, 8 ).TrimEnd( '\0' );
			if ( Array.FindIndex( parts, x => x.Equals( name, StringComparison.OrdinalIgnoreCase ) ) < 0 ) continue;
			// All but the first start with their own name
			if ( !Says( start, "TKEY" ) ) start += 8;
			if ( !Says( start, "TKEY" ) ) throw new RageFormatException( $"the texts of '{name}' aren't where they should be" );
			var size = At( start + 4 );
			var from = start + 8 + size;
			if ( !Says( from, "TDAT" ) ) throw new RageFormatException( $"the texts of '{name}' aren't where they should be" );
			from += 8;
			for ( var k = 0; k < size / label; k++ )
			{
				var key = start + 8 + k * label;
				var begin = from + At( key );
				var end = begin;
				while ( end + 1 < file.Length && (file[end] | file[end + 1]) != 0 ) end += 2;
				if ( begin < file.Length ) texts[At( key + 4 )] = Encoding.Unicode.GetString( file, (int)begin, (int)(end - begin) );
			}
		}
	}

	/// <summary>Texts read some other way, by the hashes of their labels. Red Dead Redemption marks colours and buttons in its own way, which is turned into GTA IV's.</summary>
	public GameTexts( IEnumerable<KeyValuePair<uint, string>> read )
	{
		foreach ( var (label, text) in read ) texts[label] = Tagged( text );
	}

	/// <summary>"&lt;blue&gt;Jake&lt;/blue&gt;" and "{@HORSE.SPUR}" as "~b~Jake~s~" and "~HORSE.SPUR~".</summary>
	internal static string Tagged( string text )
	{
		if ( text is null || text.IndexOfAny( ['<', '{'] ) < 0 ) return text;
		var result = new StringBuilder();
		for ( var at = 0; at < text.Length; at++ )
		{
			var close = text[at] switch { '<' => '>', '{' => '}', _ => '\0' };
			var end = close == '\0' ? -1 : text.IndexOf( close, at + 1 );
			if ( end < 0 ) { result.Append( text[at] ); continue; }
			var mark = text[(at + 1)..end];
			at = end;
			if ( close == '}' ) result.Append( '~' ).Append( mark.TrimStart( '@' ) ).Append( '~' );
			else if ( mark.StartsWith( '/' ) ) result.Append( "~s~" );
			else result.Append( mark.ToLowerInvariant() switch { "blue" => "~b~", "yellow" => "~y~", "red" => "~r~", "green" => "~g~", "objective" => "mark", _ => "" } );
		}
		return result.ToString();
	}

	public int Count => texts.Count;

	/// <summary>What it says for a label, or null if there's nothing by that name.</summary>
	public string this[string label] => texts.GetValueOrDefault( RageHash.Of( label ) );
}
