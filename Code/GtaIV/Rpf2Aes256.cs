namespace Gta4SBoxCompatibility.Mounting;

/// <summary>
/// Small managed AES-256 ECB implementation for the RPF2 block transform.
/// This avoids referencing the framework cryptography provider from mount code.
/// Rounds use combined lookup tables, one per byte of a column.
/// </summary>
internal static class Rpf2Aes256
{
	private const int BlockSize = 16;
	private const int Rounds = 14;
	private static readonly byte[] SBox = new byte[256];
	private static readonly byte[] InvSBox = new byte[256];
	private static readonly uint[] Table0 = new uint[256];
	private static readonly uint[] Table1 = new uint[256];
	private static readonly uint[] Table2 = new uint[256];
	private static readonly uint[] Table3 = new uint[256];

	static Rpf2Aes256()
	{
		for ( var i = 0; i < 256; i++ )
		{
			var inverse = i == 0 ? (byte)0 : GfPower( (byte)i, 254 );
			var substituted = (byte)( inverse ^ RotateByte( inverse, 1 ) ^ RotateByte( inverse, 2 ) ^ RotateByte( inverse, 3 ) ^ RotateByte( inverse, 4 ) ^ 0x63 );
			SBox[i] = substituted;
			InvSBox[substituted] = (byte)i;
		}
		for ( var i = 0; i < 256; i++ )
		{
			var x = InvSBox[i];
			var mixed = ((uint)GfMultiply( x, 14 ) << 24) | ((uint)GfMultiply( x, 9 ) << 16) | ((uint)GfMultiply( x, 13 ) << 8) | GfMultiply( x, 11 );
			Table0[i] = mixed;
			Table1[i] = (mixed >> 8) | (mixed << 24);
			Table2[i] = (mixed >> 16) | (mixed << 16);
			Table3[i] = (mixed >> 24) | (mixed << 8);
		}
	}

	public static byte[] DecryptRepeatedEcb( byte[] encrypted, byte[] key, int passes )
	{
		if ( encrypted is null || encrypted.Length == 0 || encrypted.Length % BlockSize != 0 )
			throw new Gta4ArchiveFormatException( "Encrypted RPF2 data is not a whole AES block count" );
		if ( key is null || key.Length != 32 )
			throw new Gta4ArchiveFormatException( "GTA IV archive key has an unexpected length" );
		if ( passes <= 0 )
			throw new Gta4ArchiveFormatException( "RPF2 AES pass count must be positive" );

		var roundKeys = DecryptionKey( key );
		var result = new byte[encrypted.Length];
		try
		{
			// Blocks don't depend on each other, so each gets all its passes at once
			for ( var offset = 0; offset < encrypted.Length; offset += BlockSize )
				DecryptBlock( encrypted, result, offset, roundKeys, passes );
			return result;
		}
		finally
		{
			for ( var i = 0; i < roundKeys.Length; i++ )
				roundKeys[i] = 0;
		}
	}

	public static bool FixedTimeEquals( byte[] left, byte[] right )
	{
		if ( left is null || right is null || left.Length != right.Length )
			return false;

		var difference = 0;
		for ( var i = 0; i < left.Length; i++ )
			difference |= left[i] ^ right[i];
		return difference == 0;
	}

	public static void Clear( byte[] bytes )
	{
		if ( bytes is null )
			return;

		for ( var i = 0; i < bytes.Length; i++ )
			bytes[i] = 0;
	}

	private static uint[] ExpandKey( byte[] key )
	{
		var words = new uint[60];
		for ( var i = 0; i < 8; i++ )
			words[i] = ((uint)key[i * 4] << 24) | ((uint)key[i * 4 + 1] << 16) | ((uint)key[i * 4 + 2] << 8) | key[i * 4 + 3];

		byte roundConstant = 1;
		for ( var i = 8; i < words.Length; i++ )
		{
			var temp = words[i - 1];
			if ( i % 8 == 0 )
			{
				temp = SubWord( RotateWord( temp ) ) ^ ((uint)roundConstant << 24);
				roundConstant = XTime( roundConstant );
			}
			else if ( i % 8 == 4 )
			{
				temp = SubWord( temp );
			}
			words[i] = words[i - 8] ^ temp;
		}
		return words;
	}

	/// <summary>The key schedule for decrypting, with the middle rounds already mixed so the tables can be used.</summary>
	private static uint[] DecryptionKey( byte[] key )
	{
		var words = ExpandKey( key );
		for ( var i = 4; i < Rounds * 4; i++ )
		{
			var word = words[i];
			words[i] = Table0[SBox[word >> 24]] ^ Table1[SBox[(byte)(word >> 16)]] ^ Table2[SBox[(byte)(word >> 8)]] ^ Table3[SBox[(byte)word]];
		}
		return words;
	}

	private static void DecryptBlock( byte[] source, byte[] destination, int offset, uint[] roundKeys, int passes )
	{
		var a = ReadWord( source, offset );
		var b = ReadWord( source, offset + 4 );
		var c = ReadWord( source, offset + 8 );
		var d = ReadWord( source, offset + 12 );
		for ( var pass = 0; pass < passes; pass++ )
		{
			var k = Rounds * 4;
			a ^= roundKeys[k];
			b ^= roundKeys[k + 1];
			c ^= roundKeys[k + 2];
			d ^= roundKeys[k + 3];
			uint e, f, g, h;
			for ( k -= 4; k > 0; k -= 4 )
			{
				e = Table0[a >> 24] ^ Table1[(byte)(d >> 16)] ^ Table2[(byte)(c >> 8)] ^ Table3[(byte)b] ^ roundKeys[k];
				f = Table0[b >> 24] ^ Table1[(byte)(a >> 16)] ^ Table2[(byte)(d >> 8)] ^ Table3[(byte)c] ^ roundKeys[k + 1];
				g = Table0[c >> 24] ^ Table1[(byte)(b >> 16)] ^ Table2[(byte)(a >> 8)] ^ Table3[(byte)d] ^ roundKeys[k + 2];
				h = Table0[d >> 24] ^ Table1[(byte)(c >> 16)] ^ Table2[(byte)(b >> 8)] ^ Table3[(byte)a] ^ roundKeys[k + 3];
				(a, b, c, d) = (e, f, g, h);
			}
			e = LastRound( a, d, c, b ) ^ roundKeys[0];
			f = LastRound( b, a, d, c ) ^ roundKeys[1];
			g = LastRound( c, b, a, d ) ^ roundKeys[2];
			h = LastRound( d, c, b, a ) ^ roundKeys[3];
			(a, b, c, d) = (e, f, g, h);
		}
		WriteWord( destination, offset, a );
		WriteWord( destination, offset + 4, b );
		WriteWord( destination, offset + 8, c );
		WriteWord( destination, offset + 12, d );
	}

	private static uint LastRound( uint first, uint second, uint third, uint fourth ) =>
		((uint)InvSBox[first >> 24] << 24) |
		((uint)InvSBox[(byte)(second >> 16)] << 16) |
		((uint)InvSBox[(byte)(third >> 8)] << 8) |
		InvSBox[(byte)fourth];

	private static uint ReadWord( byte[] bytes, int offset ) =>
		((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) | ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];

	private static void WriteWord( byte[] bytes, int offset, uint value )
	{
		bytes[offset] = (byte)(value >> 24);
		bytes[offset + 1] = (byte)(value >> 16);
		bytes[offset + 2] = (byte)(value >> 8);
		bytes[offset + 3] = (byte)value;
	}

	private static uint RotateWord( uint value ) => (value << 8) | (value >> 24);

	private static uint SubWord( uint value ) =>
		((uint)SBox[(byte)(value >> 24)] << 24) |
		((uint)SBox[(byte)(value >> 16)] << 16) |
		((uint)SBox[(byte)(value >> 8)] << 8) |
		SBox[(byte)value];

	private static byte RotateByte( byte value, int count ) =>
		(byte)((value << count) | (value >> (8 - count)));

	private static byte GfPower( byte value, int exponent )
	{
		var result = (byte)1;
		var power = value;
		while ( exponent > 0 )
		{
			if ( (exponent & 1) != 0 )
				result = GfMultiply( result, power );
			power = GfMultiply( power, power );
			exponent >>= 1;
		}
		return result;
	}

	private static byte GfMultiply( byte left, int right )
	{
		var product = (byte)0;
		var value = left;
		var factor = right;
		while ( factor > 0 )
		{
			if ( (factor & 1) != 0 )
				product ^= value;
			value = XTime( value );
			factor >>= 1;
		}
		return product;
	}

	private static byte XTime( byte value ) =>
		(byte)((value << 1) ^ ((value & 0x80) != 0 ? 0x11b : 0));
}
