using System;
using System.Collections.Generic;
using System.IO;
using RageMounts.Core.Io;

namespace RageMounts.Core.Graphics;

/// <summary>Reads texture dictionaries, either whole files or ones embedded in a model.</summary>
internal static class TextureReader
{
	const int MaxTextures = 4096, MaxDimension = 8192;

	public static Dictionary<string, RageTexture> ReadDictionary( RageResource r, RageGame game, Action<string> report = null, bool copy = true ) => ReadDictionary( r, r.Root, game, report, copy );

	/// <param name="copy">Whether to take the pixels too, rather than only say where they are.</param>
	public static Dictionary<string, RageTexture> ReadDictionary( RageResource r, uint pointer, RageGame game, Action<string> report = null, bool copy = true )
	{
		var result = new Dictionary<string, RageTexture>( StringComparer.OrdinalIgnoreCase );
		foreach ( var item in r.Array32( pointer + 24, "texture list", MaxTextures ) )
		{
			if ( item == 0 ) continue;
			try
			{
				var texture = ReadTexture( r, item, game, copy );
				if ( texture is not null ) result[texture.Name] = texture;
			}
			catch ( RageFormatException e ) { report?.Invoke( e.Message ); }
		}
		return result;
	}

	/// <summary>Names are stored like "pack:/wall_d.dds". Lookups only use the bare name.</summary>
	public static string CleanName( string raw )
	{
		if ( string.IsNullOrEmpty( raw ) ) return null;
		var name = raw.Replace( '\\', '/' );
		name = name[(Math.Max( name.LastIndexOf( '/' ), name.LastIndexOf( ':' ) ) + 1)..];
		return Path.GetExtension( name ).ToLowerInvariant() is ".dds" or ".tga" ? name[..^4].ToLowerInvariant() : name.ToLowerInvariant();
	}

	/// <summary>The name of a texture or a reference to an external one, which share a header.</summary>
	public static string ReadName( RageResource r, uint pointer, RageGame game ) =>
		CleanName( r.String( r.U32( pointer + (game == RageGame.GtaIv ? 20u : 24u), "texture name" ) ) );

	static RageTexture ReadTexture( RageResource r, uint pointer, RageGame game, bool copy )
	{
		var name = ReadName( r, pointer, game );
		if ( name is null ) return null;

		// RDR1's base header is four bytes longer, everything after it matches
		var p = pointer + (game == RageGame.GtaIv ? 28u : 32u);
		int width = r.U16( p ), height = r.U16( p + 2 ), mips = r.U8( p + 11 );
		RageTextureFormat? format = r.U32( p + 4 ) switch
		{
			0x31545844 => RageTextureFormat.Dxt1,
			0x33545844 => RageTextureFormat.Dxt3,
			0x35545844 => RageTextureFormat.Dxt5,
			21 or 22 or 0x20 => RageTextureFormat.Bgra8,
			50 => RageTextureFormat.L8,
			_ => null
		};
		if ( format is null ) return null;
		if ( width is 0 or > MaxDimension || height is 0 or > MaxDimension ) throw new RageFormatException( $"texture '{name}' is {width}x{height}" );

		var data = r.U32( p + 44, "texture data" );
		var available = r.Available( data );
		int total = 0, kept = 0;
		for ( int w = width, h = height; kept < Math.Clamp( mips, 1, 14 ); kept++, w = Math.Max( 1, w / 2 ), h = Math.Max( 1, h / 2 ) )
		{
			var size = RageTexture.MipBytes( format.Value, w, h );
			if ( total + size > available ) break;
			total += size;
			if ( w == 1 && h == 1 ) { kept++; break; }
		}
		if ( kept == 0 ) throw new RageFormatException( $"texture '{name}' has no complete mip" );
		return new RageTexture { Name = name, Width = width, Height = height, Mips = kept, Format = format.Value, Pointer = data, Size = total, Data = copy ? r.Slice( data, total, "texture data" ).ToArray() : null };
	}
}
