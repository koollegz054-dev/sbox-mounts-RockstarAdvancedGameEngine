using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Hud;

/// <summary>Where each letter is on the sheet a game has its letters on, in dots of that sheet.</summary>
internal sealed class GameFont
{
	/// <param name="Up">How far its top is above the line it stands on.</param>
	/// <param name="Step">How much further along the next one goes.</param>
	internal readonly record struct Glyph( int X, int Y, int Width, int Height, int Up, int Step );

	Dictionary<char, Glyph> glyphs = [];
	/// <summary>How tall the figures are, and how wide a space is.</summary>
	public int Tall { get; private init; }
	public int Space { get; private init; }
	/// <summary>Whether the sheet says how far each dot is from the edge of a letter, instead of having a picture of it.</summary>
	public bool Distances { get; private init; }
	public int Count => glyphs.Count;
	/// <summary>Which part of the sheet they're all in, from the top.</summary>
	public int Highest => glyphs.Values.Min( x => x.Y );
	public int Lowest => glyphs.Values.Max( x => x.Y + x.Height );
	public Glyph? this[char letter] => glyphs.TryGetValue( letter, out var glyph ) ? glyph : null;
	public bool Has( string text ) => text.All( x => x == ' ' || glyphs.ContainsKey( x ) );

	/// <summary>How wide something is when written in it.</summary>
	public int Measure( string text )
	{
		var (width, last) = (0, 0);
		foreach ( var letter in text )
		{
			var glyph = this[letter];
			(width, last) = (width + (glyph?.Step ?? Space), glyph is { } one ? one.Width - one.Step : 0);
		}
		return Math.Max( 0, width + last );
	}

	/// <summary>
	/// GTA IV's figures with the black edges, the ones it has its money and ammunition in. Its fonts.dat has which letter is
	/// where on the sheet, and how much of its place each one leaves empty.
	/// </summary>
	/// <returns>Null if that isn't how the file is.</returns>
	public static GameFont Heading( string fonts )
	{
		if ( fonts is null ) return null;
		var parts = new Dictionary<string, List<int>>( StringComparer.OrdinalIgnoreCase );
		List<int> now = null;
		foreach ( var raw in fonts.Split( '\n' ) )
		{
			// The letters themselves are only in the remarks, and one of them is what those start with
			var line = raw.Split( '#', 2 )[0].Trim();
			if ( line.StartsWith( '[' ) )
			{
				var name = line.Trim( '[', ']', '/' );
				if ( line.StartsWith( "[/" ) ) { now = null; continue; }
				// Only the first font has them
				if ( name == "FONT_ID" && parts.ContainsKey( name ) ) break;
				parts[name] = now = [];
				continue;
			}
			if ( now is null ) continue;
			foreach ( var word in line.Split( [' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries ) )
				if ( int.TryParse( word, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number ) ) now.Add( number );
		}
		List<int> Part( string name, int least ) => parts.GetValueOrDefault( name ) is { } found && found.Count >= least ? found : null;
		if ( Part( "MAP", 16 ) is not { } map || Part( "PROP", 16 ) is not { } empty || Part( "SUBFONT_1", 2 ) is not { } range ) return null;
		var font = new GameFont { Tall = High, Space = Part( "WHITESPACE", 1 )?[0] * Dots ?? 16 };
		var closer = Part( "SPACE_BETWEEN_CHARS", 2 )?[1] ?? 0;
		for ( var i = Math.Max( 0, range[0] ); i < range[1] && i < map.Count && i < empty.Count; i++ )
		{
			var width = (32 - Math.Clamp( empty[i], 0, 31 )) * Dots;
			font.glyphs.TryAdd( (char)map[i], new( i % 16 * Wide, i / 16 * High, width, High, High, width + closer * Dots ) );
		}
		return font.Has( "0123456789" ) ? font : null;
	}
	/// <summary>Each has a place of this size on the sheet, sixteen in a row, which the file calls 32 across.</summary>
	const int Wide = 64, High = 80, Dots = 2;
	/// <summary>How big that sheet has to be for this to be right.</summary>
	public const int Sheet = 1024;

	/// <summary>One that's drawn from what's around its letters. There's no sheet, so each only has how big it is.</summary>
	public static GameFont Of( OutlineFont outlines )
	{
		if ( outlines is null ) return null;
		var glyphs = new Dictionary<char, Glyph>();
		foreach ( var letter in outlines.Letters )
		{
			var size = outlines[letter];
			if ( size.Right <= size.Left || size.Bottom <= size.Top ) continue;
			// What's empty to the left of it belongs to it
			var left = Math.Min( 0, size.Left );
			glyphs[letter] = new( left, size.Top, size.Right - left, size.Bottom - size.Top, -size.Top, size.Step );
		}
		return "0123456789".All( glyphs.ContainsKey ) ? new GameFont { glyphs = glyphs, Tall = -outlines['0'].Top, Space = outlines.Letters.Contains( ' ' ) ? outlines[' '].Step : 47 } : null;
	}

	/// <summary>
	/// The narrow letters Red Dead has on the screen. What its files say about where they are isn't known yet, so this is
	/// where they are on the sheet: the letter, its left, top, width and height, and how far it reaches above the line.
	/// </summary>
	public static readonly GameFont Narrow = Listed( "!1007,8,6,58,58 $71,8,19,69,64 %645,85,24,58,58 &604,87,25,58,58 '1006,225,6,14,58 (593,8,8,63,60 )8,8,9,74,66 +922,225,29,30,44 -615,288,13,5,32 /275,8,20,64,61 0113,92,18,58,58 1242,163,13,58,58 2147,90,18,59,59 3348,87,17,58,58 4971,8,21,58,58 5282,88,18,59,59 679,93,18,58,58 7980,82,20,58,58 8145,166,17,58,58 9215,89,18,58,58 ?680,8,18,59,59 "
		+ "A724,82,23,58,58 B249,89,17,58,58 C43,172,19,58,58 D909,82,20,58,58 E178,164,17,58,58 F381,87,15,58,58 G945,82,19,58,58 H181,90,18,58,58 I424,161,7,58,58 J112,167,17,58,58 K837,82,20,58,58 L315,89,17,57,57 M560,87,29,58,58 N934,8,21,58,58 O873,82,20,58,58 P8,98,21,58,58 Q685,83,23,58,58 R714,8,18,58,58 S8,172,19,58,58 T857,8,23,58,58 U77,169,19,58,58 V820,8,21,58,58 W314,163,33,57,57 X800,82,22,58,58 Y896,8,22,58,58 Z45,95,18,58,58 "
		+ "a417,234,16,41,41 b211,165,16,57,57 c448,234,15,40,40 d412,87,14,58,58 e385,234,16,41,41 f397,161,12,58,58 g103,243,17,52,40 h748,8,14,58,58 i442,87,5,58,58 j106,8,9,68,58 k446,161,17,57,57 l270,163,7,58,58 m556,232,26,40,40 n631,232,16,40,40 o725,232,15,40,40 p168,240,17,50,40 q136,241,16,51,40 r787,227,12,40,40 s756,227,15,40,40 t200,238,16,51,51 u663,232,15,40,40 v598,232,18,40,40 w513,232,27,40,40 x479,233,18,40,40 y232,238,20,50,40 z694,232,15,40,40" );

	static GameFont Listed( string list )
	{
		var font = new GameFont { Tall = 58, Space = 18, Distances = true };
		foreach ( var item in list.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var n = item[1..].Split( ',' ).Select( x => int.Parse( x, CultureInfo.InvariantCulture ) ).ToArray();
			font.glyphs[item[0]] = new( n[0], n[1], n[2], n[3], n[4], n[2] + 6 );
		}
		return font;
	}
}

/// <summary>What letters look like that are only known by their edges.</summary>
internal enum Ink { White, Black }

/// <summary>A game's letters, one at a time and at the size they're wanted in.</summary>
internal sealed class LetterSheet
{
	public GameFont Font { get; }
	/// <summary>The part of the sheet that has them, and how far down on it that starts. Just one byte for each dot if it's distances.</summary>
	readonly byte[] dots;
	readonly int top;

	/// <summary>How a sheet of distances has the edge of a letter, how far around it the other colour goes, and how much each dot further away is.</summary>
	const float Edge = 128, Around = 74, PerDot = 9;
	/// <summary>How far around a letter there can be something of it, in dots of the sheet.</summary>
	public int Margin => outlines is not null ? 26 : Font.Distances ? 8 : 0;

	/// <summary>What's around them, for the ones that aren't on a sheet.</summary>
	readonly OutlineFont outlines;
	LetterSheet( GameFont font, OutlineFont outlines ) => (Font, this.outlines) = (font, outlines);
	public static LetterSheet Open( OutlineFont outlines ) => GameFont.Of( outlines ) is { } font ? new( font, outlines ) : null;

	LetterSheet( GameFont font, RageTexture sheet )
	{
		Font = font;
		var end = Math.Min( GameFont.Sheet, font.Lowest + Margin );
		top = Math.Max( 0, font.Highest - Margin );
		var each = font.Distances ? 1 : 4;
		var all = font.Distances ? sheet.Pixels.ToArray() : HudPicture.Open( sheet );
		dots = all.AsSpan( top * GameFont.Sheet * each, (end - top) * GameFont.Sheet * each ).ToArray();
	}

	/// <returns>Null if the sheet isn't the one this was made for.</returns>
	public static LetterSheet Open( GameFont font, RageTexture sheet )
	{
		if ( font is null || sheet is not { Width: GameFont.Sheet, Height: GameFont.Sheet } || font.Distances != (sheet.Format == RageTextureFormat.L8) ) return null;
		var made = new LetterSheet( font, sheet );
		return !font.Distances || made.Fits() ? made : null;
	}

	/// <summary>How far inside a letter a dot is.</summary>
	int Inside( int x, int y )
	{
		var at = (y - top) * GameFont.Sheet + x;
		return x < 0 || x >= GameFont.Sheet || at < 0 || at >= dots.Length ? 0 : dots[at];
	}

	/// <summary>Whether the letters are where they should be: each figure has something of it at all four of its sides, and nothing right outside.</summary>
	bool Fits()
	{
		return "0123456789/".All( x => Font[x] is { } g && Touches( g.X, g.Y, g.Width, 1 ) && Touches( g.X, g.Y + g.Height - 1, g.Width, 1 ) && Touches( g.X, g.Y, 1, g.Height ) && Touches( g.X + g.Width - 1, g.Y, 1, g.Height )
			&& !Touches( g.X - 3, g.Y - 3, g.Width + 6, 1 ) && !Touches( g.X - 3, g.Y - 3, 1, g.Height + 6 ) );
		bool Touches( int x, int y, int width, int height )
		{
			for ( var v = y; v < y + height; v++ ) for ( var u = x; u < x + width; u++ ) if ( Inside( u, v ) >= Edge - 10 ) return true;
			return false;
		}
	}

	/// <summary>One that's only known by what's around it, with a dark edge that fades, as GTA V has under everything it writes.</summary>
	RageTexture Draw( char letter, GameFont.Glyph glyph, float scale, Ink ink, string name )
	{
		int width = (int)MathF.Ceiling( (glyph.Width + 2 * Margin) * scale ), height = (int)MathF.Ceiling( (glyph.Height + 2 * Margin) * scale );
		var filled = outlines.Fill( letter, glyph.X - Margin, glyph.Y - Margin, scale, width, height );
		var data = new byte[width * height * 4];
		var reach = Math.Max( 1, Margin * scale * 0.9f );
		var around = (int)MathF.Ceiling( reach );
		for ( var y = 0; y < height; y++ )
			for ( var x = 0; x < width; x++ )
			{
				float fill = Math.Min( 1, filled[y * width + x] ), edge = 0;
				for ( var v = Math.Max( 0, y - around ); v <= Math.Min( height - 1, y + around ) && fill < 1; v++ )
					for ( var u = Math.Max( 0, x - around ); u <= Math.Min( width - 1, x + around ); u++ )
						if ( filled[v * width + u] is > 0 and var there ) edge = Math.Max( edge, Math.Min( 1, there ) * Math.Clamp( 1.25f - MathF.Sqrt( (u - x) * (u - x) + (v - y) * (v - y) ) / reach, 0, 0.85f ) );
				var all = fill + (1 - fill) * edge;
				if ( all <= 0 ) continue;
				var light = (byte)(255 * (ink == Ink.White ? fill / all : 1 - fill / all));
				var at = (y * width + x) * 4;
				(data[at], data[at + 1], data[at + 2], data[at + 3]) = (light, light, light, (byte)(255 * all));
			}
		return new RageTexture { Name = name, Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>A letter, with whatever goes around it, or null if there's no such letter.</summary>
	/// <param name="scale">How many dots of the screen one of the sheet's is.</param>
	/// <param name="ink">Only for those with distances. The other colour goes around it.</param>
	public RageTexture Cut( char letter, float scale, Ink ink )
	{
		if ( Font[letter] is not { } glyph ) return null;
		var name = $"letter_{(int)letter}";
		if ( outlines is not null ) return Draw( letter, glyph, scale, ink, name );
		if ( !Font.Distances ) return HudPicture.Fit( dots, GameFont.Sheet, (glyph.X, glyph.Y - top, glyph.Width, glyph.Height), (int)MathF.Ceiling( glyph.Width * scale ), (int)MathF.Ceiling( glyph.Height * scale ), name );
		int width = (int)MathF.Ceiling( (glyph.Width + 2 * Margin) * scale ), height = (int)MathF.Ceiling( (glyph.Height + 2 * Margin) * scale );
		var data = new byte[width * height * 4];
		// One dot of the screen is all it takes from one colour to the other
		var step = PerDot / scale;
		for ( var y = 0; y < height; y++ )
			for ( var x = 0; x < width; x++ )
			{
				float u = glyph.X - Margin + (x + 0.5f) / scale - 0.5f, v = glyph.Y - Margin + (y + 0.5f) / scale - 0.5f;
				var (left, top) = ((int)MathF.Floor( u ), (int)MathF.Floor( v ));
				var (across, down) = (u - left, v - top);
				var value = (Inside( left, top ) * (1 - across) + Inside( left + 1, top ) * across) * (1 - down) + (Inside( left, top + 1 ) * (1 - across) + Inside( left + 1, top + 1 ) * across) * down;
				var (fill, all) = (Math.Clamp( 0.5f + (value - Edge) / step, 0, 1 ), Math.Clamp( 0.5f + (value - Around) / step, 0, 1 ));
				var light = (byte)(255 * (ink == Ink.White ? fill : 1 - fill));
				var at = (y * width + x) * 4;
				(data[at], data[at + 1], data[at + 2], data[at + 3]) = (light, light, light, (byte)(255 * all));
			}
		return new RageTexture { Name = name, Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}
}
