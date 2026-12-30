using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RageMounts.Core.Cutscenes;

/// <summary>What a line in the credits is: somebody's name, what they did, a studio, or a voice and who that was.</summary>
internal enum CreditKind { Name, Role, Studio, Pair, Note, Gap }

/// <param name="Right">The other half of a line with two things on it.</param>
/// <param name="Height">How much room it takes, on a screen that's 720 high.</param>
internal sealed record CreditLine( CreditKind Kind, string Left, string Right, float Height );

/// <summary>
/// Reads RDR1's end credits out of its own screen for them. That's a Flash movie whose script fills a list with one line
/// after another, so this follows along with what the script puts in it.
/// </summary>
internal static class RdrCredits
{
	const byte ConstantPool = 0x88, Push = 0x96;

	/// <param name="movie">The whole file, unpacked.</param>
	/// <param name="text">What the game calls something in the language it's played in, or null if that isn't a name for a text.</param>
	public static List<CreditLine> Read( ReadOnlySpan<byte> movie, Func<string, string> text )
	{
		var items = new SortedDictionary<(int List, int Place), (string Name, string Type)>();
		for ( var at = movie.IndexOf( ConstantPool ); at >= 0 && items.Count == 0; )
		{
			if ( Words( movie, at, out var after ) is { } words && Array.IndexOf( words, "displayOrderObjects1" ) >= 0 ) Follow( movie, after, words, items );
			var next = movie[(at + 1)..].IndexOf( ConstantPool );
			at = next < 0 ? -1 : at + 1 + next;
		}
		return Lay( [.. items.Values], text );
	}

	/// <summary>The words a script uses, which it has all of at its start. Null if this isn't one.</summary>
	static string[] Words( ReadOnlySpan<byte> movie, int at, out int after )
	{
		after = 0;
		if ( at + 5 > movie.Length ) return null;
		int size = BinaryPrimitives.ReadUInt16LittleEndian( movie[(at + 1)..] ), count = BinaryPrimitives.ReadUInt16LittleEndian( movie[(at + 3)..] );
		if ( size < 6 || count is 0 or > 5000 || at + 3 + size > movie.Length ) return null;
		var words = new string[count];
		var (from, end) = (at + 5, at + 3 + size);
		for ( var i = 0; i < count; i++ )
		{
			var length = from < end ? movie[from..end].IndexOf( (byte)0 ) : -1;
			if ( length < 0 ) return null;
			words[i] = Encoding.UTF8.GetString( movie.Slice( from, length ) );
			from += length + 1;
		}
		after = end;
		return from == end ? words : null;
	}

	/// <summary>Follows what's put where. All that matters is what it names just before.</summary>
	static void Follow( ReadOnlySpan<byte> movie, int at, string[] words, SortedDictionary<(int, int), (string Name, string Type)> items )
	{
		const string list = "displayOrderObjects";
		var (which, place) = (0, 0);
		while ( at < movie.Length && movie[at] != 0 )
		{
			var action = movie[at];
			if ( action < 0x80 ) { at++; continue; }
			if ( at + 3 > movie.Length ) return;
			var size = BinaryPrimitives.ReadUInt16LittleEndian( movie[(at + 1)..] );
			if ( at + 3 + size > movie.Length ) return;
			var body = movie.Slice( at + 3, size );
			at += 3 + size;
			if ( action != Push ) continue;
			var values = Values( body, words );
			if ( values.Count == 0 ) continue;
			if ( values[0] is string word )
			{
				if ( word.StartsWith( list ) && int.TryParse( word.AsSpan( list.Length ), out var number ) ) (which, place) = (number, 0);
				else if ( word is "displayName" or "displayType" && values.Count == 2 && which > 0 )
				{
					var said = values[1] as string ?? Convert.ToString( values[1], CultureInfo.InvariantCulture );
					var known = items.GetValueOrDefault( (which, place) );
					items[(which, place)] = word == "displayName" ? known with { Name = said } : known with { Type = said };
				}
			}
			else if ( values is [int or double] ) place = Convert.ToInt32( values[0], CultureInfo.InvariantCulture );
		}
	}

	static List<object> Values( ReadOnlySpan<byte> body, string[] words )
	{
		var result = new List<object>( 2 );
		for ( var i = 0; i < body.Length; )
		{
			var rest = body[(i + 1)..];
			switch ( body[i] )
			{
				case 0: { var end = rest.IndexOf( (byte)0 ); if ( end < 0 ) return result; result.Add( Encoding.UTF8.GetString( rest[..end] ) ); i += 2 + end; break; }
				case 1: if ( rest.Length < 4 ) return result; result.Add( (double)BinaryPrimitives.ReadSingleLittleEndian( rest ) ); i += 5; break;
				case 2 or 3: result.Add( null ); i++; break;
				case 4 or 5: result.Add( null ); i += 2; break;
				// Its two halves are the wrong way round
				case 6: if ( rest.Length < 8 ) return result; result.Add( BitConverter.Int64BitsToDouble( (long)BinaryPrimitives.ReadUInt32LittleEndian( rest ) << 32 | BinaryPrimitives.ReadUInt32LittleEndian( rest[4..] ) ) ); i += 9; break;
				case 7: if ( rest.Length < 4 ) return result; result.Add( BinaryPrimitives.ReadInt32LittleEndian( rest ) ); i += 5; break;
				case 8: if ( rest.Length < 1 ) return result; result.Add( words.ElementAtOrDefault( rest[0] ) ); i += 2; break;
				case 9: if ( rest.Length < 2 ) return result; result.Add( words.ElementAtOrDefault( BinaryPrimitives.ReadUInt16LittleEndian( rest ) ) ); i += 3; break;
				default: return result;
			}
		}
		return result;
	}

	/// <summary>Puts them under each other, with as much room for each as the game gives it.</summary>
	static List<CreditLine> Lay( List<(string Name, string Type)> items, Func<string, string> text )
	{
		var result = new List<CreditLine>();
		string Said( string name ) => string.IsNullOrWhiteSpace( name ) ? "" : text( name ) is { Length: > 0 } known ? known : name.StartsWith( "Credit" ) && name.IndexOf( '_' ) is > 0 and var end ? name[(end + 1)..].Replace( '_', ' ' ) : name.Trim();
		for ( var i = 0; i < items.Count; i++ )
		{
			var (name, type) = items[i];
			if ( type is null || name is null ) continue;
			var next = i + 1 < items.Count ? items[i + 1] : default;
			switch ( type )
			{
				case "EMPLOYEE" or "EMPLOYEE_LOCALIZED": result.Add( new( CreditKind.Name, Said( name ), null, 30 ) ); break;
				case "ROLE": result.Add( new( CreditKind.Role, Said( name ), null, 64 ) ); break;
				case "TITLE": result.Add( new( CreditKind.Studio, Said( name ), null, 164 ) ); break;
				case "CHARACTER" when next.Type == "CAST": result.Add( new( CreditKind.Pair, Said( name ), Said( next.Name ), 30 ) ); i++; break;
				case "EMPLOYEE_DUAL": { var two = next.Type == type; result.Add( new( CreditKind.Pair, Said( name ), two ? Said( next.Name ) : "", 30 ) ); if ( two ) i++; break; }
				case "DESCRIPTION": result.Add( new( CreditKind.Note, Said( name ), null, 30 * Math.Max( 1, MathF.Ceiling( Said( name ).Length / 70f ) ) ) ); break;
				case "SPACE": result.Add( new( CreditKind.Gap, "", null, float.TryParse( name, NumberStyles.Float, CultureInfo.InvariantCulture, out var room ) ? Math.Clamp( room, 0, 400 ) : 20 ) ); break;
				case "LOGO" or "FACEFX_LOGO": result.Add( new( CreditKind.Gap, "", null, 60 ) ); break;
				default: if ( type.StartsWith( "STUDIO" ) ) result.Add( new( CreditKind.Studio, Said( name ), null, 180 ) ); break;
			}
		}
		return result;
	}
}
