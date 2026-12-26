using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace RageMounts.Core.Cutscenes;

/// <summary>
/// Reads RDR1's text files (.strtbl): one list of names, then for each of its languages what they say. English comes
/// first. Each part of a scene has a file of its own.
/// </summary>
internal static class RdrText
{
	const int MostLanguages = 64, MostLines = 65536;

	/// <summary>What's said, by the hash of its name.</summary>
	public static Dictionary<uint, string> Read( byte[] file, int language = 0 )
	{
		uint U32( int at ) => at >= 0 && at + 4 <= file.Length ? BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( at ) ) : throw new RageFormatException( "text file is truncated" );
		var languages = U32( 0 );
		if ( languages is 0 or > MostLanguages || language < 0 || language >= languages ) throw new RageFormatException( $"text file has {languages} languages" );
		var at = (int)Math.Min( U32( 4 + language * 4 ), int.MaxValue / 2 );
		var count = U32( at );
		if ( count > MostLines ) throw new RageFormatException( $"text file has {count} lines" );
		at += 4;
		var result = new Dictionary<uint, string>();
		for ( var i = 0; i < count; i++ )
		{
			// Name, two numbers for how it's shown, length with the zero at its end, text, size across and down, another number
			var (name, length) = (U32( at ), (long)U32( at + 10 ));
			at += 14;
			if ( length * 2 + 10 > file.Length - at ) throw new RageFormatException( "text file is truncated" );
			result[name] = Encoding.Unicode.GetString( file, at, (int)length * 2 ).TrimEnd( '\0' );
			at += (int)length * 2 + 10;
		}
		return result;
	}

	/// <summary>Leaves out marks for colour and such, as "&lt;grey&gt;".</summary>
	public static string Plain( string text )
	{
		var result = new StringBuilder( text.Length );
		for ( var i = 0; i < text.Length; i++ )
		{
			if ( text[i] == '<' && text.IndexOf( '>', i ) is var end && end > i && end - i < 40 ) { i = end; continue; }
			result.Append( text[i] );
		}
		return result.ToString().Trim();
	}
}
