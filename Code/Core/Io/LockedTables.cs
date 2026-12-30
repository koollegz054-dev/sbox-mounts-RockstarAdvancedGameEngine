using System;
using System.IO;
using System.IO.Compression;
using Gta4SBoxCompatibility.Mounting;

namespace RageMounts.Core.Io;

/// <summary>
/// Opens the files modding tools keep the rest of a game's keys in, as today's versions of GTA V and Red Dead Redemption 2 don't
/// have all of theirs lying in their program any more. They only open with the key that is still in there, so without the game
/// they're noise.
/// </summary>
internal static class LockedTables
{
	/// <param name="main">The key from the game.</param>
	/// <param name="into">Gets what's in the file.</param>
	/// <returns>How many bytes there were.</returns>
	public static int Open( byte[] main, byte[] locked, byte[] into )
	{
		// Four streams of random numbers that start from the key are added to it
		var random = new Scramble( unchecked( (int)Hash( main ) ) );
		var data = locked.AsSpan().ToArray();
		for ( var pass = 0; pass < 4; pass++ )
			for ( var i = 0; i < data.Length; i++ ) data[i] -= (byte)random.Next();
		var whole = data.Length & ~15;
		var plain = Rpf2Aes256.DecryptRepeatedEcb( data[..whole], main, 1 );
		var packed = new byte[data.Length];
		plain.CopyTo( packed, 0 );
		data.AsSpan( whole ).CopyTo( packed.AsSpan( whole ) );
		var read = 0;
		try
		{
			using var inflate = new DeflateStream( new MemoryStream( packed, writable: false ), CompressionMode.Decompress );
			for ( int got; read < into.Length && (got = inflate.Read( into, read, into.Length - read )) > 0; ) read += got;
		}
		catch ( InvalidDataException ) { }
		return read;
	}

	/// <summary>The same as the games' hash of a name, but of bytes as they are.</summary>
	static uint Hash( ReadOnlySpan<byte> bytes )
	{
		uint h = 0;
		foreach ( var b in bytes ) { h += b; h += h << 10; h ^= h >> 6; }
		h += h << 3;
		h ^= h >> 11;
		return h + (h << 15);
	}

	/// <summary>The random numbers .NET has always given for a seed, written out so they're the same whatever runs this.</summary>
	sealed class Scramble
	{
		readonly int[] state = new int[56];
		int a, b = 21;

		public Scramble( int seed )
		{
			int last = 161803398 - (seed == int.MinValue ? int.MaxValue : Math.Abs( seed )), next = 1;
			state[55] = last;
			for ( var i = 1; i < 55; i++ )
			{
				var at = 21 * i % 55;
				state[at] = next;
				next = last - next;
				if ( next < 0 ) next += int.MaxValue;
				last = state[at];
			}
			for ( var pass = 0; pass < 4; pass++ )
				for ( var i = 1; i < 56; i++ )
				{
					state[i] -= state[1 + (i + 30) % 55];
					if ( state[i] < 0 ) state[i] += int.MaxValue;
				}
		}

		public int Next()
		{
			if ( ++a >= 56 ) a = 1;
			if ( ++b >= 56 ) b = 1;
			var result = state[a] - state[b];
			if ( result == int.MaxValue ) result--;
			if ( result < 0 ) result += int.MaxValue;
			return state[a] = result;
		}
	}
}
