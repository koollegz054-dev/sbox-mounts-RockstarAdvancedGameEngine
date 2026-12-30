using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Gta4SBoxCompatibility.Mounting;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.GtaV;

/// <summary>
/// What GTA V's archives are locked with. One key is in the user's own game. The rest of it no longer is in today's versions of
/// the game, so that comes from a file CodeWalker keeps it in, which only opens with the key from the game. Neither is part of
/// this mount: the installer gets the file, and without the game it's noise.
/// </summary>
internal sealed class Rpf7Keys
{
	const int KeyCount = 101, KeyWords = 68, TableWords = 17 * 16 * 256;
	const int KeyBytes = KeyCount * KeyWords * 4, TableBytes = TableWords * 4, NameBytes = 256, SoundBytes = 16;

	readonly byte[] main;
	/// <summary>One after the other, and the tables by round, then by which byte it's for.</summary>
	readonly uint[] keys, tables;
	/// <summary>What sounds are locked with.</summary>
	public uint[] Sound { get; }

	Rpf7Keys( byte[] main, uint[] keys, uint[] tables, uint[] sound ) => (this.main, this.keys, this.tables, Sound) = (main, keys, tables, sound);

	/// <summary>For tests, with made up ones.</summary>
	internal static Rpf7Keys Made( byte[] main, uint[] keys, uint[] tables ) => new( main, keys, tables, [1, 2, 3, 4] );

	/// <param name="main">The key from the game.</param>
	/// <param name="locked">CodeWalker's file, or null if there isn't one. Then only what the first key opens can be read.</param>
	public static Rpf7Keys Open( byte[] main, byte[] locked )
	{
		if ( locked is null ) return new( main, null, null, null );
		// Four streams of random numbers that start from the key are added to it
		var random = new Scramble( unchecked( (int)Hash( main ) ) );
		var data = locked.AsSpan().ToArray();
		for ( var pass = 0; pass < 4; pass++ )
			for ( var i = 0; i < data.Length; i++ ) data[i] -= (byte)random.Next();
		var whole = data.Length & ~15;
		var plain = Rpf2Aes256.DecryptRepeatedEcb( data[..whole], main, 1 );
		var result = new byte[KeyBytes + TableBytes + NameBytes + SoundBytes];
		var packed = new byte[data.Length];
		plain.CopyTo( packed, 0 );
		data.AsSpan( whole ).CopyTo( packed.AsSpan( whole ) );
		var read = 0;
		try
		{
			using var inflate = new DeflateStream( new MemoryStream( packed, writable: false ), CompressionMode.Decompress );
			for ( int got; read < result.Length && (got = inflate.Read( result, read, result.Length - read )) > 0; ) read += got;
		}
		catch ( InvalidDataException ) { }
		if ( read < result.Length ) throw new RageFormatException( "the file with GTA V's other keys doesn't belong to this game" );
		return new( main, Words( result, 0, KeyBytes ), Words( result, KeyBytes, TableBytes ), Words( result, KeyBytes + TableBytes + NameBytes, SoundBytes ) );
	}

	/// <summary>Whether everything can be read, and not only what the first key opens.</summary>
	public bool IsWhole => keys is not null;

	static uint[] Words( byte[] from, int at, int size )
	{
		var result = new uint[size / 4];
		for ( var i = 0; i < result.Length; i++ ) result[i] = BinaryPrimitives.ReadUInt32LittleEndian( from.AsSpan( at + i * 4 ) );
		return result;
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

	public byte[] OpenMain( byte[] data )
	{
		var whole = data.Length & ~15;
		if ( whole == 0 ) return data;
		var result = Rpf2Aes256.DecryptRepeatedEcb( whole == data.Length ? data : data[..whole], main, 1 );
		return whole == data.Length ? result : [.. result, .. data[whole..]];
	}

	/// <summary>Unlocks something in place. Which key it takes depends on what it's called and how long it is once it's open.</summary>
	public void OpenNamed( Span<byte> data, string name, uint length )
	{
		if ( keys is null ) throw new RageFormatException( "this needs the other keys, which the installer gets" );
		var key = keys.AsSpan( (int)((RageHash.Of( name ) + length + (101 - 40)) % KeyCount) * KeyWords, KeyWords );
		for ( var at = 0; at + 16 <= data.Length; at += 16 ) OpenBlock( data.Slice( at, 16 ), key );
	}

	void OpenBlock( Span<byte> block, ReadOnlySpan<uint> key )
	{
		uint a = BinaryPrimitives.ReadUInt32LittleEndian( block ), b = BinaryPrimitives.ReadUInt32LittleEndian( block[4..] );
		uint c = BinaryPrimitives.ReadUInt32LittleEndian( block[8..] ), d = BinaryPrimitives.ReadUInt32LittleEndian( block[12..] );
		for ( var round = 0; round < 17; round++ )
		{
			var t = tables.AsSpan( round * 4096, 4096 );
			var k = key.Slice( round * 4, 4 );
			// Each byte is looked up in a table of its own: by where it is, in the first two rounds and the last one, and
			// otherwise mixed across the four words
			(a, b, c, d) = round is < 2 or 16
				? (t[(byte)a] ^ t[256 + (byte)(a >> 8)] ^ t[512 + (byte)(a >> 16)] ^ t[768 + (int)(a >> 24)] ^ k[0],
					t[1024 + (byte)b] ^ t[1280 + (byte)(b >> 8)] ^ t[1536 + (byte)(b >> 16)] ^ t[1792 + (int)(b >> 24)] ^ k[1],
					t[2048 + (byte)c] ^ t[2304 + (byte)(c >> 8)] ^ t[2560 + (byte)(c >> 16)] ^ t[2816 + (int)(c >> 24)] ^ k[2],
					t[3072 + (byte)d] ^ t[3328 + (byte)(d >> 8)] ^ t[3584 + (byte)(d >> 16)] ^ t[3840 + (int)(d >> 24)] ^ k[3])
				: (t[(byte)a] ^ t[1792 + (int)(b >> 24)] ^ t[2560 + (byte)(c >> 16)] ^ t[3328 + (byte)(d >> 8)] ^ k[0],
					t[256 + (byte)(a >> 8)] ^ t[1024 + (byte)b] ^ t[2816 + (int)(c >> 24)] ^ t[3584 + (byte)(d >> 16)] ^ k[1],
					t[512 + (byte)(a >> 16)] ^ t[1280 + (byte)(b >> 8)] ^ t[2048 + (byte)c] ^ t[3840 + (int)(d >> 24)] ^ k[2],
					t[768 + (int)(a >> 24)] ^ t[1536 + (byte)(b >> 16)] ^ t[2304 + (byte)(c >> 8)] ^ t[3072 + (byte)d] ^ k[3]);
		}
		BinaryPrimitives.WriteUInt32LittleEndian( block, a );
		BinaryPrimitives.WriteUInt32LittleEndian( block[4..], b );
		BinaryPrimitives.WriteUInt32LittleEndian( block[8..], c );
		BinaryPrimitives.WriteUInt32LittleEndian( block[12..], d );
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
