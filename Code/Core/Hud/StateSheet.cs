using System;
using System.Buffers.Binary;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Hud;

/// <summary>
/// GTA V's drawing of its whole map. The one it has as a picture is four metres to a dot, which is meant for looking at all of
/// it. So each piece is made four times as large, with the edges of the roads as sharp as they were drawn.
/// </summary>
internal static class StateSheet
{
	/// <summary>Where the picture starts, metres each of its six parts is across, and how many pieces those are cut into along a side.</summary>
	public const float West = -4140, North = 8400, Part = 4500;
	public const int Cuts = 8, Columns = 2 * Cuts, Rows = 3 * Cuts, Larger = 4;
	/// <summary>What the sea is like away from the shore, where the picture has nothing.</summary>
	static readonly (int R, int G, int B) Sea = (59, 73, 81);

	/// <summary>One piece out of a part.</summary>
	/// <param name="part">With its pixels.</param>
	public static RageTexture Piece( RageTexture part, int column, int row )
	{
		if ( part?.Data is null || part.Format is not RageTextureFormat.Dxt5 || part.Width < Cuts * 8 || part.Height < Cuts * 8 ) return null;
		int wide = part.Width / Cuts, high = part.Height / Cuts;
		// Two more dots all around, for what's between the last and the next
		const int more = 4;
		int left = column % Cuts * wide - more, top = row % Cuts * high - more, across = wide + more * 2, down = high + more * 2;
		var dots = new float[across * down * 3];
		var pixels = part.Pixels;
		Span<byte> block = stackalloc byte[64];
		for ( var by = Math.Max( 0, top ) / 4; by * 4 < Math.Min( part.Height, top + down ); by++ )
			for ( var bx = Math.Max( 0, left ) / 4; bx * 4 < Math.Min( part.Width, left + across ); bx++ )
			{
				Unpack( pixels.Slice( (by * ((part.Width + 3) / 4) + bx) * 16, 16 ), block );
				for ( var i = 0; i < 16; i++ )
				{
					int x = bx * 4 + (i & 3) - left, y = by * 4 + (i >> 2) - top;
					if ( x < 0 || y < 0 || x >= across || y >= down ) continue;
					var solid = block[i * 4 + 3] / 255f;
					var at = (y * across + x) * 3;
					dots[at] = Sea.R + (block[i * 4] - Sea.R) * solid;
					dots[at + 1] = Sea.G + (block[i * 4 + 1] - Sea.G) * solid;
					dots[at + 2] = Sea.B + (block[i * 4 + 2] - Sea.B) * solid;
				}
			}
		// Past the edge of the part it goes on as it was
		for ( var y = 0; y < down; y++ )
			for ( var x = 0; x < across; x++ )
			{
				int inX = Math.Clamp( x, -Math.Min( 0, left ), Math.Min( across, part.Width - left ) - 1 ), inY = Math.Clamp( y, -Math.Min( 0, top ), Math.Min( down, part.Height - top ) - 1 );
				if ( inX != x || inY != y ) for ( var c = 0; c < 3; c++ ) dots[(y * across + x) * 3 + c] = dots[(inY * across + inX) * 3 + c];
			}

		int width = wide * Larger, height = high * Larger;
		var result = new byte[width * height * 4];
		Span<float> alongX = stackalloc float[4], alongY = stackalloc float[4];
		for ( var y = 0; y < height; y++ )
		{
			var fromY = (y + 0.5f) / Larger - 0.5f + more;
			var rowAt = (int)MathF.Floor( fromY );
			Curve( fromY - rowAt, alongY );
			for ( var x = 0; x < width; x++ )
			{
				var fromX = (x + 0.5f) / Larger - 0.5f + more;
				var columnAt = (int)MathF.Floor( fromX );
				Curve( fromX - columnAt, alongX );
				float r = 0, g = 0, b = 0;
				for ( var j = 0; j < 4; j++ )
					for ( var i = 0; i < 4; i++ )
					{
						var much = alongX[i] * alongY[j];
						var at = ((rowAt + j - 1) * across + columnAt + i - 1) * 3;
						r += dots[at] * much; g += dots[at + 1] * much; b += dots[at + 2] * much;
					}
				// Roads and land are grey, and the sea isn't. Only those have edges worth sharpening.
				var bright = (r + g + b) / 3;
				if ( MathF.Abs( b - r ) < 14 && bright is > 28 and < 215 )
				{
					var share = Math.Clamp( (bright - 45) / 110, 0, 1 );
					var sharper = 30 + share * share * (3 - 2 * share) * 180;
					(r, g, b) = (r + sharper - bright, g + sharper - bright, b + sharper - bright);
				}
				var into = (y * width + x) * 4;
				result[into] = (byte)Math.Clamp( b, 0, 255 );
				result[into + 1] = (byte)Math.Clamp( g, 0, 255 );
				result[into + 2] = (byte)Math.Clamp( r, 0, 255 );
				result[into + 3] = 255;
			}
		}
		return new RageTexture { Name = $"map_{column}_{row}", Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = result, Size = result.Length };

		// How much each of the four dots around counts for one between the middle two
		static void Curve( float t, Span<float> into )
		{
			into[0] = -0.5f * t + t * t - 0.5f * t * t * t;
			into[1] = 1 - 2.5f * t * t + 1.5f * t * t * t;
			into[2] = 0.5f * t + 2 * t * t - 1.5f * t * t * t;
			into[3] = -0.5f * t * t + 0.5f * t * t * t;
		}
	}

	/// <summary>One piece of a map there's no picture of, with nothing but its roads, in the same greys.</summary>
	/// <param name="west">Where it starts, in metres, and the same for the north.</param>
	public static RageTexture Roads( World.RoadMap roads, float west, float north, float metres, int size = 512 )
	{
		const float land = 34, road = 210, track = 120;
		var much = new float[size * size];
		var dot = metres / size;
		var middle = new RVec3( west + metres / 2, north - metres / 2, 0 );
		foreach ( var node in roads.Around( middle, 0, metres ) )
			foreach ( var link in roads.From( node ) )
			{
				// Each is listed from both of its ends
				if ( link.To < node && roads.From( link.To ).ToArray().Any( x => x.To == node ) ) continue;
				RVec3 a = roads.Nodes[node], b = roads.Nodes[link.To];
				float ax = (a.X - west) / dot, ay = (north - a.Y) / dot, bx = (b.X - west) / dot, by = (north - b.Y) / dot;
				var half = Math.Max( 1.4f, (link.Out + link.Back) * roads.LaneWidth * 0.5f / dot );
				var (dx, dy) = (bx - ax, by - ay);
				var length = Math.Max( 0.0001f, dx * dx + dy * dy );
				var bright = roads.Paved( node ) ? road : track;
				for ( var y = Math.Max( 0, (int)(Math.Min( ay, by ) - half - 1) ); y <= Math.Min( size - 1, (int)(Math.Max( ay, by ) + half + 1) ); y++ )
					for ( var x = Math.Max( 0, (int)(Math.Min( ax, bx ) - half - 1) ); x <= Math.Min( size - 1, (int)(Math.Max( ax, bx ) + half + 1) ); x++ )
					{
						float px = x + 0.5f - ax, py = y + 0.5f - ay, along = Math.Clamp( (px * dx + py * dy) / length, 0, 1 );
						var away = MathF.Sqrt( (px - dx * along) * (px - dx * along) + (py - dy * along) * (py - dy * along) );
						much[y * size + x] = Math.Max( much[y * size + x], Math.Clamp( half - away + 0.5f, 0, 1 ) * (bright - land) );
					}
			}
		var data = new byte[size * size * 4];
		for ( var i = 0; i < much.Length; i++ ) (data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = ((byte)(land + much[i]), (byte)(land + much[i]), (byte)(land + much[i]), 255);
		return new RageTexture { Name = $"roads_{west:0}_{north:0}", Width = size, Height = size, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data, Size = data.Length };
	}

	/// <summary>Sixteen dots of a picture in DXT5, as red, green, blue and how solid they are.</summary>
	static void Unpack( ReadOnlySpan<byte> from, Span<byte> into )
	{
		int a = from[0], b = from[1];
		var picks = BinaryPrimitives.ReadUInt64LittleEndian( from ) >> 16;
		int first = BinaryPrimitives.ReadUInt16LittleEndian( from[8..] ), second = BinaryPrimitives.ReadUInt16LittleEndian( from[10..] );
		var which = BinaryPrimitives.ReadUInt32LittleEndian( from[12..] );
		for ( var i = 0; i < 16; i++ )
		{
			var pick = (int)(picks >> i * 3 & 7);
			into[i * 4 + 3] = (byte)(pick == 0 ? a : pick == 1 ? b : a > b ? ((8 - pick) * a + (pick - 1) * b) / 7 : pick == 6 ? 0 : pick == 7 ? 255 : ((6 - pick) * a + (pick - 1) * b) / 5);
			var share = (int)(which >> i * 2 & 3) switch { 0 => 3, 1 => 0, 2 => 2, _ => 1 };
			into[i * 4] = Part5( first >> 11, second >> 11, 31, share );
			into[i * 4 + 1] = Part5( first >> 5 & 63, second >> 5 & 63, 63, share );
			into[i * 4 + 2] = Part5( first & 31, second & 31, 31, share );
		}
		static byte Part5( int a, int b, int most, int share ) => (byte)((a * share + b * (3 - share)) * 255 / (most * 3));
	}

	/// <summary>What the game draws in code: an arrow for whoever it's about, and a thin edge all around.</summary>
	public static RageTexture Mark( string what, int size = 96 )
	{
		var data = new byte[size * size * 4];
		for ( var y = 0; y < size; y++ )
			for ( var x = 0; x < size; x++ )
			{
				// From the middle, from -1 to 1 with up on top, and how many dots inside its outline
				float px = (x + 0.5f) / size * 2 - 1, py = 1 - (y + 0.5f) / size * 2, half = size / 2f;
				float inside;
				if ( what == "arrow" )
				{
					var side = MathF.Abs( px );
					// Two slopes down from the tip, and a notch at the back
					inside = MathF.Min( (0.85f - py) * 0.42f - side * 0.91f, py + 0.72f - (0.62f - side) * 0.62f ) * half;
				}
				else inside = (0.035f - MathF.Abs( MathF.Sqrt( px * px + py * py ) - 0.955f )) * half;
				var solid = Math.Clamp( inside + 0.5f, 0, 1 );
				// With a dark line around the arrow
				var bright = what == "arrow" ? Math.Clamp( inside - 2.5f, 0, 1 ) : 0;
				var into = (y * size + x) * 4;
				data[into] = data[into + 1] = data[into + 2] = (byte)(bright * 255);
				data[into + 3] = (byte)(solid * 255);
			}
		return new RageTexture { Name = what, Width = size, Height = size, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data, Size = data.Length };
	}
}
