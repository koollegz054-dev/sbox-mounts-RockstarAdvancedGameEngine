using System;
using System.Collections.Generic;
using System.Text;

namespace RageMounts.Core.Missions;

/// <summary>A few words in one colour. The games mark that with a letter: y is yellow, b is blue, r is red, and s is the usual.</summary>
internal readonly record struct Words( string Text, char Colour );

/// <summary>Takes the marks out of GTA IV's texts, which stand between tildes: colours, new lines and which button to press.</summary>
internal static class Wording
{
	const string Colours = "bdghlmoprswy";

	/// <param name="button">Says what a button is called here, by the name the game has for it. Null leaves the whole text out.</param>
	/// <returns>Null if it's about a button that there isn't one for.</returns>
	public static List<Words> Read( string text, Func<string, string> button = null )
	{
		var result = new List<Words>();
		var words = new StringBuilder();
		var colour = 's';
		void Close() { if ( words.Length > 0 ) result.Add( new( words.ToString(), colour ) ); words.Clear(); }
		for ( var at = 0; at < (text?.Length ?? 0); at++ )
		{
			var end = text[at] == '~' ? text.IndexOf( '~', at + 1 ) : -1;
			if ( end < 0 ) { words.Append( text[at] ); continue; }
			var mark = text[(at + 1)..end];
			at = end;
			if ( mark.Length > 1 )
			{
				if ( button?.Invoke( mark ) is not { Length: > 0 } name ) return null;
				Close();
				result.Add( new( name, 'h' ) );
			}
			else if ( mark is "n" ) words.Append( '\n' );
			// Those of what's said, z and c, are only for the game to know what it is
			else if ( mark.Length == 1 && Colours.Contains( mark[0] ) ) { Close(); colour = mark[0]; }
		}
		Close();
		return result;
	}

	/// <summary>Divides words into rows that are no wider than some place.</summary>
	/// <param name="wide">How wide a word is.</param>
	/// <param name="gap">How wide the space between two is.</param>
	/// <returns>For each row its words, those of one colour together, with how far from the row's start they go, and how wide it is altogether.</returns>
	public static List<(List<(string Text, char Colour, float At)> Words, float Wide)> Rows( List<Words> text, Func<string, float> wide, float gap, float width )
	{
		var rows = new List<(List<(string, char, float)>, float)>();
		var row = new List<(string, char, float)>();
		var end = 0f;
		// A comma right after a coloured word has no space before it
		var spaced = false;
		void Close() { if ( row.Count > 0 ) rows.Add( (row, end) ); (row, end, spaced) = ([], 0, false); }
		foreach ( var (words, colour) in text )
			for ( var at = 0; at < words.Length; )
			{
				if ( words[at] is ' ' or '\n' ) { if ( words[at] == '\n' ) Close(); else spaced = true; at++; continue; }
				var stop = words.IndexOfAny( [' ', '\n'], at );
				var word = stop < 0 ? words[at..] : words[at..stop];
				at += word.Length;
				var (takes, before) = (wide( word ), row.Count > 0 && spaced ? gap : 0);
				if ( row.Count > 0 && end + before + takes > width ) { Close(); before = 0; }
				if ( row.Count > 0 && row[^1].Item2 == colour ) row[^1] = (row[^1].Item1 + (before > 0 ? " " : "") + word, colour, row[^1].Item3);
				else row.Add( (word, colour, end + before) );
				(end, spaced) = (end + before + takes, false);
			}
		Close();
		return rows;
	}

	/// <summary>The text by itself, with nothing between tildes and no spaces to spare.</summary>
	public static string Plain( string text )
	{
		var all = new StringBuilder();
		foreach ( var (words, _) in Read( text, x => x ) ?? [] ) all.Append( words );
		return string.Join( ' ', all.ToString().Split( ' ', StringSplitOptions.RemoveEmptyEntries ) ).Replace( "\n ", "\n" ).Replace( " \n", "\n" ).Trim();
	}
}
