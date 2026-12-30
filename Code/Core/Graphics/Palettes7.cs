using System;
using System.Buffers.Binary;

namespace RageMounts.Core.Graphics;

/// <summary>
/// Many of GTA V's things come in several colours, which are in a small picture of their own. Guns have grey textures whose
/// fourth channel says where in that to look, and trees and furniture say so at their corners.
/// </summary>
internal static class Palettes7
{
	/// <summary>Where in the picture a gun's texture means. Its numbers start at 32.</summary>
	const int First = 32;

	/// <summary>Gives a grey texture its colours. Null if it isn't of a kind that can have them.</summary>
	/// <param name="grey">With its pixels.</param>
	/// <param name="palette">With its pixels too.</param>
	/// <param name="row">Which of the ways it can be coloured.</param>
	public static RageTexture Dye( RageTexture grey, byte[] pixels, RageTexture palette, byte[] colours, int row = 0 )
	{
		if ( grey.Format is not RageTextureFormat.Dxt5 || palette.Format is not (RageTextureFormat.Bgra8 or RageTextureFormat.Rgba8) || row >= palette.Height || pixels is null || colours is null ) return null;
		// Every 4 by 4 pixels of it have two colours of their own, which can be changed without unpacking the rest
		var count = grey.Size / 16;
		var result = new byte[count * 8];
		Span<byte> steps = stackalloc byte[8];
		Span<int> often = stackalloc int[8];
		for ( var i = 0; i < count; i++ )
		{
			var block = pixels.AsSpan( i * 16, 16 );
			int a = block[0], b = block[1];
			(steps[0], steps[1]) = ((byte)a, (byte)b);
			for ( var k = 2; k < 8; k++ ) steps[k] = (byte)(a > b ? ((8 - k) * a + (k - 1) * b) / 7 : k == 6 ? 0 : k == 7 ? 255 : ((6 - k) * a + (k - 1) * b) / 5);
			// The place most of them mean. Two colours meeting within one of these is only seen up close.
			often.Clear();
			var picks = BinaryPrimitives.ReadUInt64LittleEndian( block ) >> 16;
			for ( var k = 0; k < 16; k++ ) often[(int)(picks >> k * 3 & 7)]++;
			var most = 0;
			for ( var k = 1; k < 8; k++ ) if ( often[k] > often[most] ) most = k;
			var (red, green, blue) = At( palette, colours, (steps[most] - First) * palette.Width / 128, row );
			ushort first = Times( BinaryPrimitives.ReadUInt16LittleEndian( block[8..] ), red, green, blue ), second = Times( BinaryPrimitives.ReadUInt16LittleEndian( block[10..] ), red, green, blue );
			var which = BinaryPrimitives.ReadUInt32LittleEndian( block[12..] );
			// The simpler kind this becomes has holes unless the first is the greater
			if ( first < second ) { (first, second) = (second, first); which ^= 0x55555555; }
			else if ( first == second ) which = 0;
			var into = result.AsSpan( i * 8, 8 );
			BinaryPrimitives.WriteUInt16LittleEndian( into, first );
			BinaryPrimitives.WriteUInt16LittleEndian( into[2..], second );
			BinaryPrimitives.WriteUInt32LittleEndian( into[4..], which );
		}
		return new RageTexture { Name = grey.Name, Width = grey.Width, Height = grey.Height, Mips = grey.Mips, Format = RageTextureFormat.Dxt1, Size = result.Length, Data = result };
	}

	/// <summary>A colour from the picture.</summary>
	static (int Red, int Green, int Blue) At( RageTexture palette, byte[] colours, int across, int row )
	{
		var at = (row * palette.Width + Math.Clamp( across, 0, palette.Width - 1 )) * 4;
		if ( at + 4 > colours.Length ) return (255, 255, 255);
		return palette.Format == RageTextureFormat.Bgra8 ? (colours[at + 2], colours[at + 1], colours[at]) : (colours[at], colours[at + 1], colours[at + 2]);
	}

	/// <summary>Multiplies a colour of five, six and five bits. How bright each looks is a power of how much light it is, so there's no need to work that out first.</summary>
	static ushort Times( ushort colour, int red, int green, int blue )
	{
		static int One( int value, int by ) => (int)MathF.Round( value * by / 255f );
		return (ushort)(One( colour >> 11, red ) << 11 | One( colour >> 5 & 63, green ) << 5 | One( colour & 31, blue ));
	}

	/// <summary>Colours the corners of a mesh that says at each which colour it is.</summary>
	/// <param name="second">Whether it's their second colour that says so, as leaves have it, and not the first.</param>
	public static void Tint( RageMesh mesh, RageTexture palette, byte[] colours, int row = 0, bool second = false )
	{
		if ( palette.Format is not (RageTextureFormat.Bgra8 or RageTextureFormat.Rgba8) || palette.Height == 0 ) return;
		row = Math.Clamp( row, 0, palette.Height - 1 );
		for ( var i = 0; i < mesh.Vertices.Length; i++ )
		{
			ref var v = ref mesh.Vertices[i];
			var (r, g, b) = At( palette, colours, (second ? v.Blue2 : v.B) * palette.Width / 256, row );
			(v.R, v.G, v.B) = ((byte)r, (byte)g, (byte)b);
		}
	}
}
