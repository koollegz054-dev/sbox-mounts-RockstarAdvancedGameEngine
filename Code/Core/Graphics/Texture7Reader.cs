using System;
using System.Collections.Generic;
using RageMounts.Core.Io;

namespace RageMounts.Core.Graphics;

/// <summary>Reads GTA V's textures. Its two editions on the PC each have a layout of their own, and the file says which it is. Red Dead Redemption 2 has them the way the later one does.</summary>
internal static class Texture7Reader
{
	const int MaxTextures = 4096, MaxDimension = 16384;
	/// <summary>What the Enhanced edition's files say they are: texture dictionaries, models and dictionaries of them, breakable things, effects.</summary>
	public static bool IsEnhanced( RageResource r ) => r.IsRed || r.Type is 5 or 159 or 171 or 71;

	public static Dictionary<string, RageTexture> ReadDictionary( RageResource r, Action<string> report = null, bool copy = true ) => ReadDictionary( r, r.Root, report, copy );

	/// <param name="copy">Whether to take the pixels too, rather than only say where they are.</param>
	public static Dictionary<string, RageTexture> ReadDictionary( RageResource r, uint pointer, Action<string> report = null, bool copy = true )
	{
		var result = new Dictionary<string, RageTexture>( StringComparer.OrdinalIgnoreCase );
		foreach ( var item in r.Array64( pointer + 0x30, "texture list", MaxTextures ) )
		{
			if ( item == 0 ) continue;
			try
			{
				if ( ReadTexture( r, item, copy ) is { } texture ) result[texture.Name] = texture;
			}
			catch ( RageFormatException e ) { report?.Invoke( e.Message ); }
		}
		return result;
	}

	/// <summary>The name of a texture, or of one that's in another file, which begin alike.</summary>
	public static string ReadName( RageResource r, uint pointer ) => pointer == 0 ? null : TextureReader.CleanName( r.String( r.U32( pointer + 0x28, "texture name" ) ) );

	static RageTexture ReadTexture( RageResource r, uint p, bool copy )
	{
		var name = ReadName( r, p );
		if ( name is null ) return null;
		var enhanced = IsEnhanced( r );
		int width = r.U16( p + (enhanced ? 0x18u : 0x50u) ), height = r.U16( p + (enhanced ? 0x1Au : 0x52u) );
		int mips = r.U8( p + (enhanced ? 0x22u : 0x5Du) );
		var format = enhanced ? Coded( r.U8( p + 0x1F ) ) : Named( r.U32( p + 0x58 ) );
		if ( format is not { } kind ) return null;
		if ( width is 0 or > MaxDimension || height is 0 or > MaxDimension ) throw new RageFormatException( $"texture '{name}' is {width}x{height}" );

		var data = r.U32( p + (enhanced ? 0x38u : 0x70u), "texture data" );
		if ( data == 0 ) return null;
		var available = r.Available( data );
		int total = 0, kept = 0;
		for ( int w = width, h = height; kept < Math.Clamp( mips, 1, 15 ); kept++, w = Math.Max( 1, w / 2 ), h = Math.Max( 1, h / 2 ) )
		{
			var size = RageTexture.MipBytes( kind, w, h );
			// Some of the smallest copies of long thin ones are left out
			if ( total + size > available ) break;
			total += size;
			if ( w == 1 && h == 1 ) { kept++; break; }
		}
		if ( kept == 0 ) throw new RageFormatException( $"texture '{name}' has no complete mip" );
		return new RageTexture { Name = name, Width = width, Height = height, Mips = kept, Format = kind, Pointer = data, Size = total }.Limited() is var made && copy ? made.Lend( r.Slice( made.Pointer, made.Size, "texture data" ) ) : made;
	}

	/// <summary>How the first edition says what its pixels are like, which is Direct3D 9's way.</summary>
	static RageTextureFormat? Named( uint format ) => format switch
	{
		0x31545844 => RageTextureFormat.Dxt1,
		0x33545844 => RageTextureFormat.Dxt3,
		0x35545844 => RageTextureFormat.Dxt5,
		0x31495441 => RageTextureFormat.Bc4,
		0x32495441 => RageTextureFormat.Bc5,
		0x20374342 => RageTextureFormat.Bc7,
		21 or 22 => RageTextureFormat.Bgra8,
		32 => RageTextureFormat.Rgba8,
		28 => RageTextureFormat.A8,
		50 => RageTextureFormat.L8,
		_ => null
	};

	/// <summary>How the Enhanced edition does.</summary>
	static RageTextureFormat? Coded( byte format ) => format switch
	{
		0x46 or 0x47 or 0x48 => RageTextureFormat.Dxt1,
		0x49 or 0x4A or 0x4B => RageTextureFormat.Dxt3,
		0x4C or 0x4D or 0x4E => RageTextureFormat.Dxt5,
		0x4F or 0x50 => RageTextureFormat.Bc4,
		0x52 or 0x53 => RageTextureFormat.Bc5,
		0x61 or 0x62 or 0x63 => RageTextureFormat.Bc7,
		0x57 or 0x5A or 0x5B => RageTextureFormat.Bgra8,
		0x1B or 0x1C or 0x1D => RageTextureFormat.Rgba8,
		0x41 => RageTextureFormat.A8,
		0x3C or 0x3D => RageTextureFormat.L8,
		_ => null
	};
}
