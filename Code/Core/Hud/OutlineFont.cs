using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace RageMounts.Core.Hud;

/// <summary>
/// Letters that are kept as the lines and bends around them, as GTA V has all of its. They're drawn at whatever size they're
/// wanted in, and measured in parts of which 256 are as tall as a line.
/// </summary>
internal sealed class OutlineFont
{
	/// <summary>The one it writes nearly everything on the screen in, narrow and without any frills.</summary>
	public const string Narrow = "ChaletComprime CologneSixtyScale";

	/// <summary>A letter's four sides, with down being more, and how much further along the next one goes.</summary>
	internal readonly record struct Letter( int Left, int Top, int Right, int Bottom, int Step );

	readonly byte[] data;
	/// <summary>Where the font begins, as everything in it is counted from there.</summary>
	readonly int start;
	readonly Dictionary<char, (int At, Letter Size)> letters = [];

	OutlineFont( byte[] data, int start ) => (this.data, this.start) = (data, start);
	public IEnumerable<char> Letters => letters.Keys;
	public Letter this[char letter] => letters[letter].Size;

	/// <param name="movie">The file all of its fonts are in.</param>
	/// <returns>Null if it hasn't got that one, or isn't made how it should be.</returns>
	public static OutlineFont Open( byte[] movie, string name )
	{
		foreach ( var (kind, at, length) in GfxMovie.Tags( movie ) )
		{
			if ( kind != 1005 ) continue;
			var (from, end) = (at + 2, Array.IndexOf( movie, (byte)0, at + 2 ));
			if ( end < 0 || Encoding.Latin1.GetString( movie, from, end - from ) != name ) continue;
			int count = BinaryPrimitives.ReadInt32LittleEndian( movie.AsSpan( end + 11 ) ), lines = BinaryPrimitives.ReadInt32LittleEndian( movie.AsSpan( end + 15 ) );
			var list = end + 19 + lines;
			if ( count is < 1 or > 5000 || lines < 0 || list + count * 8L > at + length ) return null;
			var font = new OutlineFont( movie, from );
			for ( var i = 0; i < count; i++ )
			{
				var one = movie.AsSpan( list + i * 8 );
				var where = from + BinaryPrimitives.ReadInt32LittleEndian( one[4..] );
				if ( where < end || where >= list ) continue;
				var step = BinaryPrimitives.ReadInt16LittleEndian( one[2..] );
				font.letters.TryAdd( (char)BinaryPrimitives.ReadUInt16LittleEndian( one ), (where, new( font.Number( ref where ), font.Number( ref where ), font.Number( ref where ), font.Number( ref where ), step )) );
			}
			return font;
		}
		return null;
	}

	/// <summary>A number of seven or fifteen bits, where the lowest says which.</summary>
	int Number( ref int at )
	{
		int first = data[at++];
		return (first & 1) == 0 ? (sbyte)first >> 1 : (short)(first | data[at++] << 8) >> 1;
	}
	int Count( ref int at )
	{
		int first = data[at++];
		return (first & 1) == 0 ? first >> 1 : (first | data[at++] << 8) >> 1;
	}

	/// <summary>What's around a letter: every line of it, from where to where. Bends are a few short ones.</summary>
	public List<(float X, float Y, float ToX, float ToY)> Lines( char letter )
	{
		var lines = new List<(float, float, float, float)>();
		if ( !letters.TryGetValue( letter, out var known ) ) return lines;
		var at = known.At;
		for ( var i = 0; i < 4; i++ ) Number( ref at );
		for ( var left = Count( ref at ); left > 0; left-- )
		{
			int x = Number( ref at ), y = Number( ref at ), firstX = x, firstY = y;
			// Up to four bytes, and the lowest two bits say how many more there are after the first
			int head = data[at++], more = head & 3, number = head >> 2;
			for ( var i = 0; i < more; i++ ) number |= data[at++] << 6 + 8 * i;
			// One that's the same as another only says where that is
			if ( (number & 1) != 0 )
			{
				var other = start + (number >> 1);
				head = data[other++];
				(more, number) = (head & 3, head >> 2);
				for ( var i = 0; i < more; i++ ) number |= data[other++] << 6 + 8 * i;
				Follow( ref other );
			}
			else Follow( ref at );
			if ( (x, y) != (firstX, firstY) ) lines.Add( (x, y, firstX, firstY) );

			void Follow( ref int from )
			{
				for ( var edges = number >> 1; edges > 0; edges-- )
				{
					var kind = data[from] & 15;
					var size = Sizes[kind];
					var begin = from;
					from += size;
					int Part( int index, int wide )
					{
						var value = 0;
						for ( var i = 0; i < wide; i++ ) { var bit = 4 + index * wide + i; value |= (data[begin + bit / 8] >> bit % 8 & 1) << i; }
						return value << 32 - wide >> 32 - wide;
					}
					var (wasX, wasY) = (x, y);
					if ( kind < 8 )
					{
						// Along, down, or both
						var wide = kind switch { 0 or 2 => 12, 1 or 3 => 20, _ => 6 + (kind - 4) * 4 };
						if ( kind != 2 && kind != 3 ) x += Part( 0, wide );
						if ( kind >= 2 ) y += Part( kind >= 4 ? 1 : 0, wide );
						lines.Add( (wasX, wasY, x, y) );
						continue;
					}
					var bend = 5 + (kind - 8) * 2;
					int overX = x + Part( 0, bend ), overY = y + Part( 1, bend );
					(x, y) = (overX + Part( 2, bend ), overY + Part( 3, bend ));
					Outline.Bend( lines, wasX, wasY, overX, overY, x, y );
				}
			}
		}
		return lines;
	}
	/// <summary>How many bytes each kind of line or bend is.</summary>
	static readonly byte[] Sizes = [2, 3, 2, 3, 2, 3, 4, 5, 3, 4, 5, 6, 7, 8, 9, 10];

	/// <summary>How much of every dot is inside of a letter, from 0 to 1.</summary>
	/// <param name="left">What part of the letter the first dot starts at, and <paramref name="top"/> how far below the line it stands on.</param>
	public float[] Fill( char letter, float left, float top, float scale, int width, int height ) => Outline.Fill( Lines( letter ), ( x, y ) => ((x - left) * scale, (y - top) * scale), width, height );
}

/// <summary>Fills in what's only known by what's around it.</summary>
internal static class Outline
{
	/// <summary>How many short lines a bend is drawn as.</summary>
	const int Bends = 6;
	/// <summary>How much finer than its dots a picture is looked at from top to bottom.</summary>
	const int Finer = 4;

	/// <summary>Adds a bend from one place to another, that's pulled towards a third.</summary>
	public static void Bend( List<(float, float, float, float)> lines, float x, float y, float overX, float overY, float toX, float toY )
	{
		float lastX = x, lastY = y;
		for ( var i = 1; i <= Bends; i++ )
		{
			var t = i / (float)Bends;
			float a = (1 - t) * (1 - t), b = 2 * t * (1 - t), c = t * t, nextX = a * x + b * overX + c * toX, nextY = a * y + b * overY + c * toY;
			lines.Add( (lastX, lastY, nextX, nextY) );
			(lastX, lastY) = (nextX, nextY);
		}
	}

	/// <summary>How much of every dot is inside, from 0 to 1.</summary>
	/// <param name="place">Where something is in the picture.</param>
	public static float[] Fill( List<(float X, float Y, float ToX, float ToY)> lines, Func<float, float, (float X, float Y)> place, int width, int height )
	{
		var filled = new float[width * height];
		var placed = new List<(float X, float Y, float ToX, float ToY)>( lines.Count );
		foreach ( var (x, y, toX, toY) in lines )
		{
			var (from, to) = (place( x, y ), place( toX, toY ));
			placed.Add( (from.X, from.Y, to.X, to.Y) );
		}
		var crossed = new List<float>();
		for ( var row = 0; row < height * Finer; row++ )
		{
			var y = (row + 0.5f) / Finer;
			crossed.Clear();
			foreach ( var (x, from, toX, to) in placed ) if ( from <= y != to <= y ) crossed.Add( x + (toX - x) * (y - from) / (to - from) );
			crossed.Sort();
			// Inside from every first one to the second
			for ( var i = 0; i + 1 < crossed.Count; i += 2 )
			{
				float start = Math.Clamp( crossed[i], 0, width ), end = Math.Clamp( crossed[i + 1], 0, width );
				for ( var x = (int)start; x < end; x++ ) filled[row / Finer * width + x] += (Math.Min( end, x + 1 ) - Math.Max( start, x )) / Finer;
			}
		}
		return filled;
	}
}
