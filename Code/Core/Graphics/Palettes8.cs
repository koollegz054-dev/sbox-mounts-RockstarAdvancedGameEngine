using System;
using System.Buffers.Binary;

namespace RageMounts.Core.Graphics;

/// <summary>
/// Hair, eyes, horses and a good many clothes in Red Dead Redemption 2 have no colours of their own. What they have in place of
/// green is how light each dot is, which is where to look along a row of a small picture of colours. Red says how much of a
/// second row to mix in, such as for the tips of hair, and blue how much of a third, such as for single lighter strands.
/// </summary>
internal static class Palettes8
{
	/// <summary>Gives a texture its colours. Null if it isn't of a kind that can have them.</summary>
	/// <param name="pixels">The texture's.</param>
	/// <param name="colours">The palette's pixels.</param>
	public static RageTexture Dye( RageTexture grey, ReadOnlySpan<byte> pixels, RageTexture palette, ReadOnlySpan<byte> colours, (byte First, byte Second, byte Third) rows )
	{
		var size = grey.Format switch { RageTextureFormat.Dxt1 => 8, RageTextureFormat.Dxt3 or RageTextureFormat.Dxt5 => 16, _ => 0 };
		if ( size == 0 || palette.Format is not (RageTextureFormat.Bgra8 or RageTextureFormat.Rgba8) || colours.Length < palette.Width * palette.Height * 4 ) return null;
		var count = Math.Min( grey.Size, pixels.Length ) / size;
		var result = new byte[count * size];
		pixels[..result.Length].CopyTo( result );
		// Four by four dots share two colours and what's between them, and those two are all that has to change. Many are the same as the last.
		ushort lastFrom = 0, lastTo = Mix( 0, palette, colours, rows );
		for ( var i = size - 8; i < result.Length; i += size )
		{
			var block = result.AsSpan( i, 8 );
			ushort a = BinaryPrimitives.ReadUInt16LittleEndian( block ), b = BinaryPrimitives.ReadUInt16LittleEndian( block[2..] );
			if ( a != lastFrom ) (lastFrom, lastTo) = (a, Mix( a, palette, colours, rows ));
			var first = lastTo;
			if ( b != lastFrom ) (lastFrom, lastTo) = (b, Mix( b, palette, colours, rows ));
			var second = lastTo;
			if ( size == 8 )
			{
				// Which of the two is greater says whether there are two colours in between, or one and a hole
				var which = BinaryPrimitives.ReadUInt32LittleEndian( block[4..] );
				if ( a > b ? first < second : first > second )
				{
					(first, second) = (second, first);
					// In a block with holes only the first two change places
					which ^= a > b ? 0x55555555 : ~(which >> 1) & 0x55555555;
				}
				else if ( a > b && first == second ) which = 0;
				BinaryPrimitives.WriteUInt32LittleEndian( block[4..], which );
			}
			BinaryPrimitives.WriteUInt16LittleEndian( block, first );
			BinaryPrimitives.WriteUInt16LittleEndian( block[2..], second );
		}
		return new RageTexture { Name = grey.Name, Width = grey.Width, Height = grey.Height, Mips = grey.Mips, Format = grey.Format, Size = result.Length, Data = result };
	}

	/// <summary>What a colour of five, six and five bits comes to.</summary>
	static ushort Mix( ushort colour, RageTexture palette, ReadOnlySpan<byte> colours, (byte First, byte Second, byte Third) rows )
	{
		float second = (colour >> 11) / 31f, where = (colour >> 5 & 63) / 63f, third = (colour & 31) / 31f;
		var mixed = At( palette, colours, where, rows.First );
		if ( second > 0 ) mixed += (At( palette, colours, where, rows.Second ) - mixed) * second;
		if ( third > 0 ) mixed += (At( palette, colours, where, rows.Third ) - mixed) * third;
		int red = (int)(mixed.X * 31 + 0.5f), green = (int)(mixed.Y * 63 + 0.5f), blue = (int)(mixed.Z * 31 + 0.5f);
		// Green has steps half as big as the others, and what's rounded differently would make black hair look green
		if ( Math.Max( mixed.X, Math.Max( mixed.Y, mixed.Z ) ) - Math.Min( mixed.X, Math.Min( mixed.Y, mixed.Z ) ) < 0.02f )
			green = (int)((red = blue = (int)(mixed.Y * 31 + 0.5f)) * 63 / 31f + 0.5f);
		return (ushort)(red << 11 | green << 5 | blue);
	}

	static RVec3 At( RageTexture palette, ReadOnlySpan<byte> colours, float across, int row )
	{
		row = Math.Min( row, palette.Height - 1 ) * palette.Width;
		var at = across * (palette.Width - 1);
		var left = (int)at;
		RVec3 a = One( palette, colours, row + left ), b = One( palette, colours, row + Math.Min( left + 1, palette.Width - 1 ) );
		return a + (b - a) * (at - left);
	}

	static RVec3 One( RageTexture palette, ReadOnlySpan<byte> colours, int dot )
	{
		var c = colours.Slice( dot * 4, 4 );
		return palette.Format == RageTextureFormat.Bgra8 ? new( c[2] / 255f, c[1] / 255f, c[0] / 255f ) : new( c[0] / 255f, c[1] / 255f, c[2] / 255f );
	}

	/// <summary>
	/// Whether a texture is one of those, going by what it looks like, for horses, which aren't on the list of them. In real
	/// colours red and blue are never far from green. In these they're mostly nothing or everything.
	/// </summary>
	public static bool IsMask( RageTexture texture, ReadOnlySpan<byte> pixels )
	{
		var size = texture.Format switch { RageTextureFormat.Dxt1 => 8, RageTextureFormat.Dxt3 or RageTextureFormat.Dxt5 => 16, _ => 0 };
		if ( size == 0 ) return false;
		int odd = 0, all = 0;
		for ( var i = 0; i + size <= Math.Min( pixels.Length, RageTexture.MipBytes( texture.Format, texture.Width, texture.Height ) ); i += size )
		{
			// Nobody sees what's a hole
			if ( texture.Format == RageTextureFormat.Dxt5 && pixels[i] < 40 && pixels[i + 1] < 40 ) continue;
			var c = BinaryPrimitives.ReadUInt16LittleEndian( pixels[(i + size - 8)..] );
			int red = (c >> 11) * 2, green = c >> 5 & 63, blue = (c & 31) * 2;
			if ( Math.Max( red, Math.Max( green, blue ) ) < 8 ) continue;
			all++;
			if ( red * 4 < green || blue * 5 < green || red > green * 3 + 8 || blue > green * 2 + 8 ) odd++;
		}
		return all > 0 && odd * 3 > all;
	}
}
