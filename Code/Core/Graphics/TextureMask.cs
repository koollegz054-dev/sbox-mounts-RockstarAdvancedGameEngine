using System;
using System.Buffers.Binary;

namespace RageMounts.Core.Graphics;

/// <summary>
/// GTA IV packs several dirt and shadow masks into one texture's colour channels, and each material says which to use.
/// This pulls one out as plain transparency, so it can be drawn like anything else.
/// </summary>
internal static class TextureMask
{
	/// <summary>White, with the chosen channels as its transparency.</summary>
	/// <param name="data">The texture's pixels, if they've been taken from it already.</param>
	public static RageTexture Extract( RageTexture source, RVec3 channels, byte[] data = null )
	{
		data ??= source.Data;
		var result = new byte[source.Width * source.Height * 4];
		var block = new byte[64];
		if ( source.Format is RageTextureFormat.Bgra8 or RageTextureFormat.L8 )
		{
			var grey = source.Format == RageTextureFormat.L8;
			for ( var i = 0; i < source.Width * source.Height; i++ )
				Write( result, i, grey ? Mix( channels, data[i], data[i], data[i] ) : Mix( channels, data[i * 4 + 2], data[i * 4 + 1], data[i * 4] ) );
		}
		else
		{
			var size = source.Format == RageTextureFormat.Dxt1 ? 8 : 16;
			var at = 0;
			for ( var y = 0; y < source.Height; y += 4 )
				for ( var x = 0; x < source.Width; x += 4, at += size )
				{
					if ( at + size > data.Length ) break;
					Colours( data.AsSpan( at + size - 8, 8 ), size == 8, block );
					for ( var i = 0; i < 16; i++ )
						if ( x + i % 4 < source.Width && y + i / 4 < source.Height )
							Write( result, (y + i / 4) * source.Width + x + i % 4, Mix( channels, block[i * 4], block[i * 4 + 1], block[i * 4 + 2] ) );
				}
		}
		return new RageTexture { Name = source.Name, Width = source.Width, Height = source.Height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = result };
	}

	/// <summary>Whether <see cref="Unpack"/> knows a format. The newer ones are only for a graphics card to read.</summary>
	public static bool Opens( RageTextureFormat format ) => format is RageTextureFormat.Dxt1 or RageTextureFormat.Dxt3 or RageTextureFormat.Dxt5;

	/// <summary>Unpacks a DXT picture into blue, green, red and how solid it is. There's nothing to see of one that's anything else.</summary>
	/// <param name="into">What to put it in if there's something that's big enough, or null for something new.</param>
	public static byte[] Unpack( RageTextureFormat format, int width, int height, ReadOnlySpan<byte> data, byte[] into = null )
	{
		var result = into ?? new byte[width * height * 4];
		if ( !Opens( format ) ) { Array.Clear( result, 0, width * height * 4 ); return result; }
		var block = new byte[64];
		var size = format == RageTextureFormat.Dxt1 ? 8 : 16;
		var at = 0;
		Span<byte> steps = stackalloc byte[8];
		for ( var y = 0; y < height; y += 4 )
			for ( var x = 0; x < width; x += 4, at += size )
			{
				Colours( data.Slice( at + size - 8, 8 ), size == 8, block );
				var solid = size == 16 ? BinaryPrimitives.ReadUInt64LittleEndian( data[at..] ) : ulong.MaxValue;
				int first = (int)(solid & 255), second = (int)(solid >> 8 & 255);
				steps[0] = (byte)first;
				steps[1] = (byte)second;
				for ( var i = 2; i < 8; i++ ) steps[i] = (byte)(first > second ? ((8 - i) * first + (i - 1) * second) / 7 : i == 6 ? 0 : i == 7 ? 255 : ((6 - i) * first + (i - 1) * second) / 5);
				for ( var i = 0; i < 16; i++ )
				{
					if ( x + i % 4 >= width || y + i / 4 >= height ) continue;
					var to = ((y + i / 4) * width + x + i % 4) * 4;
					(result[to], result[to + 1], result[to + 2]) = (block[i * 4 + 2], block[i * 4 + 1], block[i * 4]);
					result[to + 3] = format switch { RageTextureFormat.Dxt5 => steps[(int)(solid >> 16 + i * 3 & 7)], RageTextureFormat.Dxt3 => (byte)((int)(solid >> i * 4 & 15) * 17), _ => 255 };
				}
			}
		return result;
	}

	static byte Mix( RVec3 channels, byte r, byte g, byte b ) => (byte)Math.Clamp( channels.X * r + channels.Y * g + channels.Z * b, 0, 255 );

	static void Write( byte[] pixels, int index, byte alpha )
	{
		pixels[index * 4] = pixels[index * 4 + 1] = pixels[index * 4 + 2] = 255;
		pixels[index * 4 + 3] = alpha;
	}

	/// <summary>Unpacks the colour half of a DXT block into 16 RGBA pixels.</summary>
	static void Colours( ReadOnlySpan<byte> data, bool canBeClear, Span<byte> output )
	{
		int first = BinaryPrimitives.ReadUInt16LittleEndian( data ), second = BinaryPrimitives.ReadUInt16LittleEndian( data[2..] );
		var picks = BinaryPrimitives.ReadUInt32LittleEndian( data[4..] );
		Span<int> a = [(first >> 11) * 255 / 31, (first >> 5 & 63) * 255 / 63, (first & 31) * 255 / 31];
		Span<int> b = [(second >> 11) * 255 / 31, (second >> 5 & 63) * 255 / 63, (second & 31) * 255 / 31];
		var four = first > second || !canBeClear;
		for ( var i = 0; i < 16; i++ )
		{
			var pick = picks >> i * 2 & 3;
			for ( var c = 0; c < 3; c++ )
				output[i * 4 + c] = (byte)(pick switch
				{
					0 => a[c],
					1 => b[c],
					2 => four ? (a[c] * 2 + b[c]) / 3 : (a[c] + b[c]) / 2,
					_ => four ? (a[c] + b[c] * 2) / 3 : 0
				});
			output[i * 4 + 3] = 255;
		}
	}
}
