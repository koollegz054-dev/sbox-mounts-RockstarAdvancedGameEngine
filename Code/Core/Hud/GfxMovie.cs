using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Hud;

/// <summary>Where something in a movie goes inside of what holds it.</summary>
internal readonly record struct Placing( float A, float B, float C, float D, float X, float Y )
{
	public static readonly Placing None = new( 1, 0, 0, 1, 0, 0 );
	public (float X, float Y) At( float x, float y ) => (x * A + y * C + X, x * B + y * D + Y);
	/// <summary>What was at a place before it went there.</summary>
	public (float X, float Y) From( float x, float y )
	{
		var size = A * D - B * C;
		(x, y) = (x - X, y - Y);
		return size == 0 ? default : ((x * D - y * C) / size, (y * A - x * B) / size);
	}
	/// <summary>This inside of another.</summary>
	public Placing In( Placing outer ) => new( A * outer.A + B * outer.C, A * outer.B + B * outer.D, C * outer.A + D * outer.C, C * outer.B + D * outer.D, X * outer.A + Y * outer.C + outer.X, X * outer.B + Y * outer.D + outer.Y );
}

/// <summary>
/// What GTA V has on the screen while playing. Those files are Scaleform movies: pictures cut from a few big sheets, put
/// together under names, on a screen that's 1280 by 720. This reads only as much of one as it takes to find a picture in it.
/// </summary>
internal sealed class GfxMovie
{
	/// <summary>A piece of a sheet: which one, where its dots go, and what part of that can be seen.</summary>
	internal readonly record struct Piece( string Sheet, Placing Dots, List<(float, float, float, float)> Around, float Left, float Top, float Right, float Bottom, Placing At );
	sealed record Shape( int Sheet, Placing Dots, List<(float, float, float, float)> Around, float Left, float Top, float Right, float Bottom );
	/// <summary>What's shown at one moment of something that has several, and what that moment is called.</summary>
	sealed record Moment( string Name, (int Id, Placing At)[] Shown );

	readonly Dictionary<string, int> names = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<int, string> sheets = [];
	readonly Dictionary<int, Shape> shapes = [];
	readonly Dictionary<int, List<Moment>> things = [];

	/// <summary>The parts of a file, or nothing if it's no such movie.</summary>
	internal static IEnumerable<(int Kind, int At, int Length)> Tags( byte[] data )
	{
		if ( data is null || data.Length < 16 || data[0] != 'G' || data[1] != 'F' || data[2] != 'X' ) yield break;
		// How big its screen is, in as few bits as that takes, and how fast it goes
		foreach ( var tag in Tags( data, 8 + (5 + 4 * (data[8] >> 3) + 7) / 8 + 4, data.Length ) ) yield return tag;
	}

	static IEnumerable<(int Kind, int At, int Length)> Tags( byte[] data, int at, int end )
	{
		while ( at + 2 <= end )
		{
			var head = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at ) );
			var (kind, length) = (head >> 6, head & 63);
			at += 2;
			if ( length == 63 ) { if ( at + 4 > end ) yield break; length = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) ); at += 4; }
			if ( length < 0 || length > end - at || kind == 0 ) yield break;
			yield return (kind, at, length);
			at += length;
		}
	}

	/// <returns>Null if it's no such movie.</returns>
	public static GfxMovie Open( byte[] data )
	{
		var movie = new GfxMovie();
		foreach ( var (kind, at, length) in Tags( data ) )
			switch ( kind )
			{
				case 56:
				{
					var from = new Bits( data, at );
					for ( var left = from.Short(); left > 0; left-- ) { var id = from.Short(); movie.names[from.Text()] = id; }
					break;
				}
				// A whole sheet
				case 1009: movie.sheets[BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at ) )] = Encoding.ASCII.GetString( data, at + 11, Math.Min( data[at + 10], length - 11 ) ); break;
				case 2 or 22 or 32 or 83: movie.AddShape( new( data, at ), kind ); break;
				case 39: movie.AddThing( data, at, length ); break;
			}
		return movie.names.Count > 0 ? movie : null;
	}

	/// <summary>Only what's cut from a sheet matters, and that's always the first thing a shape is filled with.</summary>
	void AddShape( Bits from, int kind )
	{
		var id = from.Short();
		var (left, right, top, bottom) = from.Box();
		if ( kind == 83 ) { from.Box(); from.Byte(); }
		var fills = from.Byte();
		if ( fills is 0 or 255 ) return;
		var (sheet, dots) = (0, Placing.None);
		for ( var i = 0; i < fills; i++ )
		{
			if ( from.Byte() is not (0x40 or 0x41 or 0x42 or 0x43) ) return;
			var number = from.Short();
			// How many twentieths each dot of the sheet is, while where it starts is in whole ones already
			var at = from.Placing();
			if ( i == 0 ) (sheet, dots) = (number, new( at.A / 20, at.B / 20, at.C / 20, at.D / 20, at.X, at.Y ));
		}
		// None of them has lines of its own
		if ( from.Byte() != 0 ) return;
		shapes[id] = new( sheet, dots, from.Outline(), left, top, right, bottom );
	}

	void AddThing( byte[] data, int at, int length )
	{
		var (moments, shown, name) = (new List<Moment>(), new SortedDictionary<int, (int Id, Placing At)>(), (string)null);
		foreach ( var (kind, start, _) in Tags( data, at + 4, at + length ) )
		{
			var from = new Bits( data, start );
			switch ( kind )
			{
				case 1: moments.Add( new( name, [.. shown.Values] ) ); name = null; break;
				case 43: name = from.Text(); break;
				case 28: shown.Remove( from.Short() ); break;
				case 26 or 70:
				{
					var flags = from.Byte();
					var more = kind == 70 ? from.Byte() : 0;
					var depth = from.Short();
					if ( (more & 8) != 0 || (more & 16) != 0 && (flags & 2) != 0 ) from.Text();
					var was = shown.GetValueOrDefault( depth, (0, Placing.None) );
					var id = (flags & 2) != 0 ? from.Short() : was.Item1;
					shown[depth] = (id, (flags & 4) != 0 ? from.Placing() : (flags & 2) != 0 ? Placing.None : was.Item2);
					break;
				}
			}
		}
		things[BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at ) )] = moments;
	}

	/// <summary>What something is made of, at the moment that has a name. Null for the first, and nothing if there's no such moment.</summary>
	public List<Piece> Pieces( string thing, string moment )
	{
		var found = new List<Piece>();
		if ( names.TryGetValue( thing, out var id ) && things.GetValueOrDefault( id ) is { } moments )
			foreach ( var (inner, at) in (moment is null ? moments.FirstOrDefault() : moments.Find( x => x.Name == moment ))?.Shown ?? [] ) Add( inner, at, 0 );
		return found;

		void Add( int id, Placing at, int deep )
		{
			if ( shapes.TryGetValue( id, out var shape ) ) { if ( sheets.TryGetValue( shape.Sheet, out var sheet ) ) found.Add( new( sheet, shape.Dots, shape.Around, shape.Left, shape.Top, shape.Right, shape.Bottom, at ) ); return; }
			if ( deep > 6 || things.GetValueOrDefault( id )?.FirstOrDefault() is not { } first ) return;
			foreach ( var (inner, where) in first.Shown ) Add( inner, where.In( at ), deep + 1 );
		}
	}

	/// <summary>Puts pieces together into one picture.</summary>
	/// <param name="sheet">Gets part of a sheet by its name: rows from one to another, as blue, green, red and how solid it is, in shared memory.</param>
	/// <param name="dots">How many dots of it there are for one of the movie's screen.</param>
	/// <returns>Null if there's nothing to be seen.</returns>
	public static RageTexture Draw( List<Piece> pieces, Func<string, int, int, (byte[] Dots, int Width, int First, int Count)> sheet, float dots, string name )
	{
		if ( pieces is not { Count: > 0 } ) return null;
		float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
		foreach ( var piece in pieces )
			foreach ( var (x, y) in new[] { piece.At.At( piece.Left, piece.Top ), piece.At.At( piece.Right, piece.Top ), piece.At.At( piece.Left, piece.Bottom ), piece.At.At( piece.Right, piece.Bottom ) } )
				(left, top, right, bottom) = (Math.Min( left, x ), Math.Min( top, y ), Math.Max( right, x ), Math.Max( bottom, y ));
		int width = (int)MathF.Ceiling( (right - left) * dots ), height = (int)MathF.Ceiling( (bottom - top) * dots );
		if ( width is < 1 or > 2048 || height is < 1 or > 2048 ) return null;
		var data = new byte[width * height * 4];
		foreach ( var piece in pieces )
		{
			// Which rows of the sheet it's from
			float first = float.MaxValue, last = float.MinValue;
			foreach ( var (x, y) in new[] { (piece.Left, piece.Top), (piece.Right, piece.Top), (piece.Left, piece.Bottom), (piece.Right, piece.Bottom) } )
			{
				var row = piece.Dots.From( x, y ).Y;
				(first, last) = (Math.Min( first, row ), Math.Max( last, row ));
			}
			var (from, wide, start, rows) = sheet( piece.Sheet, (int)first - 1, (int)last + 2 );
			if ( from is null ) continue;
			// Right beside it on the sheet are parts of others
			var inside = Outline.Fill( piece.Around, ( x, y ) => piece.At.At( x, y ) is var (px, py) ? ((px - left) * dots, (py - top) * dots) : default, width, height );
			for ( var y = 0; y < height; y++ )
				for ( var x = 0; x < width; x++ )
				{
					var share = Math.Min( 1, inside[y * width + x] );
					if ( share <= 0 ) continue;
					var (px, py) = piece.At.From( left + (x + 0.5f) / dots, top + (y + 0.5f) / dots );
					var (u, v) = piece.Dots.From( px, py );
					(u, v) = (u - 0.5f, v - 0.5f - start);
					var (column, row) = ((int)MathF.Floor( u ), (int)MathF.Floor( v ));
					float blue = 0, green = 0, red = 0, solid = 0;
					for ( var i = 0; i < 4; i++ )
					{
						var (cx, cy) = (column + (i & 1), row + (i >> 1));
						if ( cx < 0 || cy < 0 || cx >= wide || cy >= rows ) continue;
						var weight = share * ((i & 1) == 0 ? column + 1 - u : u - column) * (i < 2 ? row + 1 - v : v - row);
						var at = (cy * wide + cx) * 4;
						var there = weight * from[at + 3];
						(blue, green, red, solid) = (blue + from[at] * there, green + from[at + 1] * there, red + from[at + 2] * there, solid + there);
					}
					if ( solid < 1 ) continue;
					// Over whatever the pieces before it left there
					var to = (y * width + x) * 4;
					var under = data[to + 3] * (1 - solid / 255);
					var all = solid + under;
					data[to] = (byte)((blue + data[to] * under) / all + 0.5f);
					data[to + 1] = (byte)((green + data[to + 1] * under) / all + 0.5f);
					data[to + 2] = (byte)((red + data[to + 2] * under) / all + 0.5f);
					data[to + 3] = (byte)Math.Min( 255, all + 0.5f );
				}
			Io.RagePool.Return( from );
		}
		return new RageTexture { Name = name, Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>Reads what a movie has in as few bits as it takes.</summary>
	internal sealed class Bits( byte[] data, int start )
	{
		long at = start * 8L;

		public int Byte() { Whole(); var value = at / 8 < data.Length ? data[at / 8] : 0; at += 8; return value; }
		public int Short() => Byte() | Byte() << 8;
		void Whole() => at = at + 7 & ~7L;

		public string Text()
		{
			Whole();
			var begin = (int)(at / 8);
			var end = begin >= data.Length ? -1 : Array.IndexOf( data, (byte)0, begin );
			if ( end < 0 ) { at = data.Length * 8L; return ""; }
			at = (end + 1) * 8L;
			return Encoding.Latin1.GetString( data, begin, end - begin );
		}

		int Some( int count )
		{
			var value = 0;
			for ( ; count > 0; count--, at++ ) value = value << 1 | (at / 8 < data.Length ? data[at / 8] >> (int)(7 - at % 8) & 1 : 0);
			return value;
		}
		/// <summary>The same, where the first bit says whether it's below zero.</summary>
		int Either( int count ) => count == 0 ? 0 : Some( count ) << 32 - count >> 32 - count;

		/// <summary>Everything's in twentieths of a dot.</summary>
		public (float Left, float Right, float Top, float Bottom) Box()
		{
			Whole();
			var size = Some( 5 );
			var box = (Either( size ) / 20f, Either( size ) / 20f, Either( size ) / 20f, Either( size ) / 20f);
			Whole();
			return box;
		}

		/// <summary>What's around a shape. Where two of its parts touch there's nothing to see.</summary>
		public List<(float, float, float, float)> Outline()
		{
			Whole();
			var lines = new List<(float, float, float, float)>();
			int fills = Some( 4 ), strokes = Some( 4 ), x = 0, y = 0, left = 0, right = 0;
			while ( at / 8 < data.Length )
			{
				if ( Some( 1 ) == 0 )
				{
					var changes = Some( 5 );
					if ( changes == 0 ) break;
					if ( (changes & 1) != 0 ) { var size = Some( 5 ); (x, y) = (Either( size ), Either( size )); }
					if ( (changes & 2) != 0 ) left = Some( fills );
					if ( (changes & 4) != 0 ) right = Some( fills );
					if ( (changes & 8) != 0 ) Some( strokes );
					if ( (changes & 16) != 0 ) break;
					continue;
				}
				var straight = Some( 1 ) == 1;
				var most = Some( 4 ) + 2;
				var (wasX, wasY) = (x, y);
				int overX = x, overY = y;
				if ( !straight ) { overX += Either( most ); overY += Either( most ); x = overX + Either( most ); y = overY + Either( most ); }
				else if ( Some( 1 ) == 1 ) { x += Either( most ); y += Either( most ); }
				else if ( Some( 1 ) == 1 ) y += Either( most );
				else x += Either( most );
				if ( left != 0 == (right != 0) ) continue;
				if ( straight ) lines.Add( (wasX / 20f, wasY / 20f, x / 20f, y / 20f) );
				else Hud.Outline.Bend( lines, wasX / 20f, wasY / 20f, overX / 20f, overY / 20f, x / 20f, y / 20f );
			}
			return lines;
		}

		public Placing Placing()
		{
			Whole();
			float a = 1, b = 0, c = 0, d = 1;
			if ( Some( 1 ) == 1 ) { var size = Some( 5 ); (a, d) = (Either( size ) / 65536f, Either( size ) / 65536f); }
			if ( Some( 1 ) == 1 ) { var size = Some( 5 ); (b, c) = (Either( size ) / 65536f, Either( size ) / 65536f); }
			var far = Some( 5 );
			var found = new Placing( a, b, c, d, Either( far ) / 20f, Either( far ) / 20f );
			Whole();
			return found;
		}
	}
}
