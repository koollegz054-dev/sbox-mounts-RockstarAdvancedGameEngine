using System;
using System.Buffers.Binary;
using System.Text;

namespace RageMounts.Core.Graphics;

/// <summary>The pictures RDR1 makes smoke, dust and blood out of. Those are plain DDS files, many with several on one sheet.</summary>
internal static class EffectPictures
{
	const int HeaderSize = 128;

	/// <summary>Takes one picture off a sheet, with the smaller copies that go with it.</summary>
	/// <param name="across">How many pictures there are in a row, and as many rows.</param>
	/// <param name="cell">Which one, counting along the rows.</param>
	public static RageTexture Read( byte[] file, string name, int across, int cell )
	{
		if ( file.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian( file ) != 0x20534444 ) throw new RageFormatException( "not a DDS file" );
		int height = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 12 ) ), width = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 16 ) ), mips = Math.Max( 1, BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 28 ) ) );
		// The moon isn't packed at all
		if ( across == 1 && cell == 0 && BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( 84 ) ) == 0 && BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 88 ) ) == 32
			&& BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( 92 ) ) == 0x00FF0000 && width is > 0 and <= 4096 && height is > 0 and <= 4096 && HeaderSize + width * height * 4 <= file.Length )
			return new RageTexture { Name = name, Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = file[HeaderSize..(HeaderSize + width * height * 4)] };
		var code = Encoding.ASCII.GetString( file, 84, 4 );
		var format = code switch { "DXT1" => RageTextureFormat.Dxt1, "DXT3" => RageTextureFormat.Dxt3, "DXT5" => RageTextureFormat.Dxt5, _ => throw new RageFormatException( $"picture format '{code}' isn't supported" ) };
		if ( width is <= 0 or > 4096 || height is <= 0 or > 4096 || mips > 13 || across <= 0 || cell < 0 || cell >= across * across || width < across || height < across )
			throw new RageFormatException( $"picture {width}x{height} isn't {across} across" );
		if ( width % (across * 4) != 0 || height % (across * 4) != 0 ) return Resized( file, name, format, width, height, across, cell );

		var block = format == RageTextureFormat.Dxt1 ? 8 : 16;
		var data = new System.IO.MemoryStream();
		var (at, kept) = (HeaderSize, 0);
		for ( var mip = 0; mip < mips; mip++ )
		{
			int w = width >> mip, h = height >> mip, size = RageTexture.MipBytes( format, Math.Max( 1, w ), Math.Max( 1, h ) );
			// These are kept in squares of four pixels, so that's as far down as one can be cut out
			if ( w % (across * 4) != 0 || h % (across * 4) != 0 || w == 0 || h == 0 || at + size > file.Length ) break;
			int columns = w / across / 4, rows = h / across / 4;
			for ( var row = 0; row < rows; row++ ) data.Write( file, at + (((cell / across * rows) + row) * columns * across + cell % across * columns) * block, columns * block );
			at += size;
			kept++;
		}
		if ( kept == 0 ) throw new RageFormatException( "picture is truncated" );
		return new RageTexture { Name = name, Width = width / across, Height = height / across, Mips = kept, Format = format, Data = data.ToArray() };
	}

	/// <summary>Takes one off a sheet that doesn't divide into whole squares, like three across 64 pixels. Has to be unpacked for that.</summary>
	static RageTexture Resized( byte[] file, string name, RageTextureFormat format, int width, int height, int across, int cell )
	{
		if ( HeaderSize + RageTexture.MipBytes( format, width, height ) > file.Length ) throw new RageFormatException( "picture is truncated" );
		var whole = TextureMask.Unpack( format, width, height, file.AsSpan( HeaderSize ) );
		var size = 4;
		while ( size < width / across ) size *= 2;
		var data = new byte[size * size * 4];
		float wide = width / (float)across, tall = height / (float)across;
		for ( var y = 0; y < size; y++ )
			for ( var x = 0; x < size; x++ )
			{
				// Kept off the edges, where the next one would show
				float u = (cell % across + (x + 0.5f) / size) * wide - 0.5f, v = (cell / across + (y + 0.5f) / size) * tall - 0.5f;
				u = Math.Clamp( u, cell % across * wide, (cell % across + 1) * wide - 1 );
				v = Math.Clamp( v, cell / across * tall, (cell / across + 1) * tall - 1 );
				int left = (int)u, top = (int)v, right = Math.Min( left + 1, width - 1 ), bottom = Math.Min( top + 1, height - 1 );
				float s = u - left, t = v - top;
				for ( var c = 0; c < 4; c++ )
				{
					float At( int px, int py ) => whole[(py * width + px) * 4 + c];
					data[(y * size + x) * 4 + c] = (byte)MathF.Round( (At( left, top ) * (1 - s) + At( right, top ) * s) * (1 - t) + (At( left, bottom ) * (1 - s) + At( right, bottom ) * s) * t );
				}
			}
		return new RageTexture { Name = name, Width = size, Height = size, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>Takes one off a sheet that has it in rows and columns, as a square. The picture has to be still in memory.</summary>
	public static RageTexture Cut( RageTexture sheet, int columns, int rows, int column, int row, int size )
	{
		var whole = TextureMask.Unpack( sheet.Format, sheet.Width, sheet.Height, sheet.Pixels );
		var data = new byte[size * size * 4];
		float wide = sheet.Width / (float)columns, tall = sheet.Height / (float)rows;
		for ( var y = 0; y < size; y++ )
			for ( var x = 0; x < size; x++ )
			{
				// Everything that goes into this dot, as the sheet can have more of them
				int left = (int)((column + x / (float)size) * wide), top = (int)((row + y / (float)size) * tall);
				int right = Math.Clamp( (int)((column + (x + 1) / (float)size) * wide), left + 1, sheet.Width ), bottom = Math.Clamp( (int)((row + (y + 1) / (float)size) * tall), top + 1, sheet.Height );
				for ( var c = 0; c < 4; c++ )
				{
					var sum = 0;
					for ( var v = top; v < bottom; v++ ) for ( var u = left; u < right; u++ ) sum += whole[(v * sheet.Width + u) * 4 + c];
					data[(y * size + x) * 4 + c] = (byte)(sum / ((right - left) * (bottom - top)));
				}
			}
		return new RageTexture { Name = sheet.Name, Width = size, Height = size, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>
	/// A picture for a game whose own aren't in its files as pictures. In shades of grey, as the effect colours it.
	/// </summary>
	/// <param name="name">What the same thing is called in Red Dead Redemption.</param>
	/// <param name="cell">Which of a few that differ.</param>
	public static RageTexture Made( string name, int cell, int size = 64 )
	{
		var random = new Random( 7 + cell * 101 + name.Length );
		var cloudy = name.Contains( "dust" ) || name.Contains( "smoke" ) || name.Contains( "mist" );
		var flame = name.Contains( "fire" ) || name.Contains( "face" );
		var splat = name.Contains( "gore" );
		// A handful of soft blobs make a puff, and one in the middle a glow
		var blobs = new (float X, float Y, float Wide, float Much)[cloudy ? 14 : flame ? 9 : splat ? 16 : 1];
		for ( var i = 0; i < blobs.Length; i++ )
		{
			var (angle, away) = (random.NextSingle() * MathF.Tau, MathF.Sqrt( random.NextSingle() ) * (splat ? 0.7f : 0.45f));
			blobs[i] = blobs.Length == 1 ? (0, 0, 0.5f, 1) : (MathF.Cos( angle ) * away, MathF.Sin( angle ) * away, splat ? 0.05f + random.NextSingle() * 0.13f : 0.2f + random.NextSingle() * 0.22f, 0.35f + random.NextSingle() * 0.5f);
		}
		var data = new byte[size * size * 4];
		for ( var y = 0; y < size; y++ )
			for ( var x = 0; x < size; x++ )
			{
				float across = (x + 0.5f) / size * 2 - 1, down = (y + 0.5f) / size * 2 - 1;
				float much = 0, light = 0;
				foreach ( var (bx, by, wide, share) in blobs )
				{
					var off = ((across - bx) * (across - bx) + (down - by) * (down - by)) / (wide * wide);
					var here = splat ? Math.Clamp( 1.6f - off, 0, 1 ) : MathF.Exp( -off * 1.4f );
					much += here * share;
					light += here * share * (0.75f + 0.25f * (by < 0 ? 1 : 0));
				}
				// Nothing reaches the edge, or there'd be a square around it
				var edge = Math.Clamp( (1 - MathF.Sqrt( across * across + down * down )) * 4, 0, 1 );
				var alpha = Math.Clamp( much * (cloudy ? 0.55f : 1), 0, 1 ) * edge;
				var shade = cloudy ? 0.72f + 0.28f * Math.Clamp( light / Math.Max( much, 0.01f ), 0, 1 ) : 1;
				var at = (y * size + x) * 4;
				data[at] = data[at + 1] = data[at + 2] = (byte)(255 * shade);
				data[at + 3] = (byte)(255 * alpha);
			}
		return new RageTexture { Name = name, Width = size, Height = size, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>A puddle, darker and thicker towards the middle and with an edge that wanders. The game's own aren't in its files as pictures.</summary>
	public static RageTexture Puddle( int size = 128 )
	{
		var data = new byte[size * size * 4];
		for ( var y = 0; y < size; y++ )
			for ( var x = 0; x < size; x++ )
			{
				float across = (x + 0.5f) / size * 2 - 1, down = (y + 0.5f) / size * 2 - 1;
				var angle = MathF.Atan2( down, across );
				var edge = 0.74f + 0.09f * MathF.Sin( angle * 2 + 0.6f ) + 0.06f * MathF.Sin( angle * 3 + 2.1f ) + 0.035f * MathF.Sin( angle * 7 + 4 ) + 0.02f * MathF.Sin( angle * 13 );
				var inside = edge - MathF.Sqrt( across * across + down * down );
				var alpha = Math.Clamp( inside / 0.07f, 0, 1 );
				var depth = Math.Clamp( inside / 0.5f, 0, 1 );
				var at = (y * size + x) * 4;
				data[at] = data[at + 1] = (byte)(6 - 4 * depth);
				data[at + 2] = (byte)(68 - 35 * depth);
				data[at + 3] = (byte)(255 * alpha * (0.86f + 0.14f * depth));
			}
		return new RageTexture { Name = "puddle", Width = size, Height = size, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}
}
