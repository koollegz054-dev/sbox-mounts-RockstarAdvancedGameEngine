using System;
using System.IO;
using System.Security.Cryptography;
using Gta4SBoxCompatibility.Mounting;

namespace RageMounts.Core.Io;

/// <summary>
/// Finds an archive key inside the user's own game executable. Source only holds known offsets and a one-way
/// fingerprint; the key itself is never bundled, logged or written anywhere.
/// </summary>
internal sealed class ExecutableKey
{
	const int KeyLength = 32;

	public static readonly ExecutableKey GtaIv = new( "GTAIV.exe", "DEA375EF1E6EF2223A1221C2C575C47BF17EFA5E",
		[0xB7AEF4, 0xBE1370, 0xBE6540, 0xBE7540, 0xC95FD8, 0xC5B33C, 0xC5B73C] );

	public static readonly ExecutableKey Rdr1 = new( "rdr.exe", "87862497EE46855372B51C7A324A2BB5CD66F4AF",
		[0x22A2300, 0x2293500] );

	/// <summary>The Enhanced edition. The first one has the same key in a file of another name.</summary>
	public static readonly ExecutableKey GtaV = new( "GTA5_Enhanced.exe", "A0796128A775720AC204D9819F68C172E3952C6D", [0x289C3E0] );

	/// <summary>It's still the same key.</summary>
	public static readonly ExecutableKey Rdr2 = new( "RDR2.exe", "A0796128A775720AC204D9819F68C172E3952C6D", [0x3C74978] );

	public string FileName { get; }
	readonly byte[] fingerprint;
	readonly long[] offsets;

	ExecutableKey( string fileName, string fingerprint, long[] offsets )
	{
		FileName = fileName;
		this.fingerprint = Convert.FromHexString( fingerprint );
		this.offsets = offsets;
	}

	/// <summary>Tries the known builds first, then scans, so a patched executable still works.</summary>
	public byte[] Find( Stream executable )
	{
		foreach ( var offset in offsets )
		{
			if ( offset + KeyLength > executable.Length ) continue;
			executable.Position = offset;
			var candidate = new byte[KeyLength];
			executable.ReadExactly( candidate );
			if ( Matches( candidate ) ) return candidate;
		}

		if ( executable.Length > 256 * 1024 * 1024 ) return null;
		executable.Position = 0;
		var image = new byte[(int)executable.Length];
		executable.ReadExactly( image );
		for ( var i = 0; i + KeyLength <= image.Length; i += 4 )
		{
			if ( !LooksRandom( image.AsSpan( i, KeyLength ) ) ) continue;
			var candidate = image.AsSpan( i, KeyLength ).ToArray();
			if ( Matches( candidate ) ) return candidate;
		}
		return null;
	}

	/// <summary>Code and tables are full of zeros and repeats, a key isn't. This skips most of the hashing.</summary>
	static bool LooksRandom( ReadOnlySpan<byte> window )
	{
		var zeros = 0;
		for ( var i = 0; i < window.Length; i++ ) if ( window[i] == 0 && ++zeros > 3 ) return false;
		return true;
	}

	bool Matches( byte[] candidate ) => Rpf2Aes256.FixedTimeEquals( SHA1.HashData( candidate ), fingerprint );
}
