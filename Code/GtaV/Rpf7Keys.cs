using System;
using System.Buffers.Binary;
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
		var result = new byte[KeyBytes + TableBytes + NameBytes + SoundBytes];
		var read = LockedTables.Open( main, locked, result );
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
}
