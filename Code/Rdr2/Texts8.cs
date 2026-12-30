using System;
using System.Collections.Generic;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.Rdr2;

/// <summary>Reads Red Dead Redemption 2's texts (.yldb): what's said in one mission, or everything on one kind of screen, by the hash of what the game calls it.</summary>
internal static class Texts8
{
	public static Dictionary<uint, string> Read( RageResource r )
	{
		uint buckets = r.U32( r.Root + 0x10, "texts" ), slots = r.U32( r.Root + 0x18, "texts" ), count = r.U32( r.Root + 0x20, "texts" );
		if ( slots > 1 << 20 || count > 1 << 20 ) throw new RageFormatException( "file has too many texts" );
		var result = new Dictionary<uint, string>( (int)count );
		for ( uint i = 0; buckets != 0 && i < slots; i++ )
			for ( var node = r.U32( buckets + i * 8, "text" ); node != 0 && result.Count < count; node = r.U32( node + 16, "text" ) )
			{
				var value = r.U32( node + 8, "text" );
				if ( value == 0 ) continue;
				uint text = r.U32( value + 0x10, "text" ), length = r.U32( value + 0x18, "text" );
				result[r.U32( node, "text" )] = text == 0 || length <= 1 ? "" : Encoding.UTF8.GetString( r.Slice( text, (int)length - 1, "text" ) );
			}
		return result;
	}

	/// <summary>
	/// Cuts what's said into what's shown at once. Before each piece is how long after the last it comes and how long it stays,
	/// as in "~sl:0.0:1.5~Met some interesting people.~sl:0.6~What about you?", and one without the second stays until the end.
	/// </summary>
	public static List<(float Start, float Stop, string Text)> Parts( string text, float start, float stop )
	{
		var result = new List<(float Start, float Stop, string Text)>();
		var said = new StringBuilder();
		float from = start, to = stop;
		void Say()
		{
			var line = said.ToString().Trim();
			said.Clear();
			if ( line.Length > 0 && from < stop ) result.Add( (from, Math.Min( to, stop ), line) );
		}
		for ( var i = 0; i < text.Length; i++ )
		{
			if ( text[i] != '~' || text.IndexOf( '~', i + 1 ) is not (> 0 and var end) ) { said.Append( text[i] ); continue; }
			var mark = text[(i + 1)..end];
			i = end;
			if ( mark == "n" ) said.Append( '\n' );
			// The rest are colours, and where they end
			if ( !mark.StartsWith( "sl:", StringComparison.Ordinal ) ) continue;
			var any = said.ToString().Trim().Length > 0;
			Say();
			var numbers = mark[3..].Split( ':' );
			float Number( int which ) => which < numbers.Length && float.TryParse( numbers[which], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) && float.IsFinite( v ) && v > 0 ? v : 0;
			// One that didn't say how long it stays has to make room for this
			if ( any && result.Count > 0 && to >= stop && end + 1 < text.Length ) result[^1] = result[^1] with { Stop = to = from + (stop - from) / 2 };
			from = (any ? to : from) + Number( 0 );
			to = Number( 1 ) is > 0 and var stays ? from + stays : stop;
		}
		Say();
		return result;
	}
}
