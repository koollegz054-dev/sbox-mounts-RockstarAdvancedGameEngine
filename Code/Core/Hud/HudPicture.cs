using System;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Hud;

/// <summary>Gets a game's pictures to the size they have on the screen, as most are far bigger and would come out jagged.</summary>
internal static class HudPicture
{
	/// <summary>A picture in blue, green, red and how solid it is, whatever its game has it as.</summary>
	public static byte[] Open( RageTexture picture ) =>
		picture.Format == RageTextureFormat.Bgra8 ? picture.Pixels[..(picture.Width * picture.Height * 4)].ToArray() : TextureMask.Unpack( picture.Format, picture.Width, picture.Height, picture.Pixels );

	/// <summary>All of a picture at another size.</summary>
	public static RageTexture Fit( RageTexture picture, int width, int height ) =>
		Fit( Open( picture ), picture.Width, new( 0, 0, picture.Width, picture.Height ), width, height, picture.Name );

	/// <summary>Part of a picture at another size, where each dot is the average of everything that ends up in it.</summary>
	/// <param name="stride">How wide the whole of it is.</param>
	public static RageTexture Fit( byte[] from, int stride, (int X, int Y, int Width, int Height) part, int width, int height, string name )
	{
		(width, height) = (Math.Max( 1, width ), Math.Max( 1, height ));
		var tall = from.Length / 4 / stride;
		var data = new byte[width * height * 4];
		float wide = part.Width / (float)width, high = part.Height / (float)height;
		for ( var y = 0; y < height; y++ )
			for ( var x = 0; x < width; x++ )
			{
				// When it's made bigger, a dot still covers as much as one of the picture's own
				float left = part.X + (x + 0.5f) * wide, top = part.Y + (y + 0.5f) * high;
				float across = Math.Max( 1, wide ) / 2, down = Math.Max( 1, high ) / 2;
				float blue = 0, green = 0, red = 0, solid = 0, all = 0;
				for ( var v = (int)MathF.Floor( top - down ); v < top + down; v++ )
				{
					var share = Math.Min( v + 1, top + down ) - Math.Max( v, top - down );
					if ( share <= 0 ) continue;
					for ( var u = (int)MathF.Floor( left - across ); u < left + across; u++ )
					{
						var weight = share * (Math.Min( u + 1, left + across ) - Math.Max( u, left - across ));
						if ( weight <= 0 ) continue;
						all += weight;
						// Whatever's next to it on the sheet stays out of it
						if ( u < part.X || v < part.Y || u >= part.X + part.Width || v >= part.Y + part.Height || u >= stride || v >= tall ) continue;
						var at = (v * stride + u) * 4;
						var there = weight * from[at + 3];
						(blue, green, red, solid) = (blue + from[at] * there, green + from[at + 1] * there, red + from[at + 2] * there, solid + there);
					}
				}
				if ( solid <= 0 ) continue;
				var to = (y * width + x) * 4;
				(data[to], data[to + 1], data[to + 2], data[to + 3]) = ((byte)(blue / solid + 0.5f), (byte)(green / solid + 0.5f), (byte)(red / solid + 0.5f), (byte)(solid / all + 0.5f));
			}
		return new RageTexture { Name = name, Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>How far down the lowest part of it is that can be seen, from 0 to 1.</summary>
	public static float Bottom( RageTexture picture )
	{
		var data = Open( picture );
		for ( var y = picture.Height - 1; y >= 0; y-- )
			for ( var x = 0; x < picture.Width; x++ )
				if ( data[(y * picture.Width + x) * 4 + 3] > 40 ) return (y + 1) / (float)picture.Height;
		return 1;
	}
}
