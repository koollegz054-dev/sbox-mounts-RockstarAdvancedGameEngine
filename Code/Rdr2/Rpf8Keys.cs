using System;
using System.Buffers.Binary;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.Rdr2;

/// <summary>
/// What Red Dead Redemption 2's archives are locked with. One key is in the user's own game, and it opens the file the installer
/// gets with the rest, the same as for GTA V. Neither is part of this mount.
/// </summary>
/// <remarks>
/// The game works each block out from sixteen sums of bits, seventeen times over. A sum of bits can be taken apart by byte, so
/// what every value of every byte adds is written down once and then only looked up, which is about thirty times as fast.
/// </remarks>
internal sealed class Rpf8Keys
{
	public const int Block = 16;
	const int KeyCount = 164, KeyWords = 36, Rounds = 17, Look = 4096;
	/// <summary>How the file has it: the keys and where to start, then the first tables, the rounds, and the last tables.</summary>
	const int RoundBytes = Look * 8 + 16 * (16 * 8 + 4);
	const int Bytes = KeyCount * KeyWords * 8 + 16 + 16 * 256 * 8 + Rounds * RoundBytes + 16 * 8 * 8 + 16 * 256 + 16;
	/// <summary>Which half of the block each of the sixteen sums is over, in the rounds that mix the two.</summary>
	const ushort Mixed = 0x39C6, Straight = 0xFF00;

	readonly ulong[] keys = new ulong[KeyCount * KeyWords];
	readonly ulong startA, startB;
	/// <summary>By which byte of the block, then its value.</summary>
	readonly ulong[] first = new ulong[16 * 256], last = new ulong[16 * 256];
	/// <summary>By round, byte and value: what it adds to the eight sums over its half, sixteen bits each.</summary>
	readonly ulong[] sums = new ulong[Rounds * 16 * 256 * 2];
	/// <summary>What the eight sums over each half begin with, by round.</summary>
	readonly ulong[] begin = new ulong[Rounds * 4];
	readonly ulong[] look = new ulong[Rounds * Look];
	readonly byte[] ends = new byte[16 * 256];
	readonly ulong[] lastBegin = new ulong[2];

	/// <param name="main">The key from the game.</param>
	/// <param name="locked">The file with the others.</param>
	public Rpf8Keys( byte[] main, byte[] locked ) : this( Unlock( main, locked ) ) { }

	static byte[] Unlock( byte[] main, byte[] locked )
	{
		var data = new byte[Bytes];
		return LockedTables.Open( main, locked, data ) == Bytes ? data : throw new RageFormatException( "the file with Red Dead Redemption 2's other keys doesn't belong to this game" );
	}

	/// <param name="data">What's in the file with the keys, once it's open.</param>
	internal Rpf8Keys( byte[] data )
	{
		var at = 0;
		ulong Next() { at += 8; return BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( at - 8 ) ); }
		for ( var i = 0; i < keys.Length; i++ ) keys[i] = Next();
		(startA, startB) = (Next(), Next());
		for ( var i = 0; i < first.Length; i++ ) first[i] = Next();
		var masks = new ulong[16];
		Span<ulong> one = stackalloc ulong[8];
		for ( var round = 0; round < Rounds; round++ )
		{
			for ( var i = 0; i < Look; i++ ) look[round * Look + i] = Next();
			Span<int> seen = [0, 0];
			for ( var sum = 0; sum < 16; sum++ )
			{
				for ( var i = 0; i < 16; i++ ) masks[i] = Next();
				var add = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at ) );
				at += 4;
				if ( add >= Look ) throw new RageFormatException( "Red Dead Redemption 2's keys make no sense" );
				var half = HalfOf( round, sum );
				var place = seen[half]++;
				if ( place > 7 ) throw new RageFormatException( "Red Dead Redemption 2's keys make no sense" );
				begin[round * 4 + half * 2 + (place >> 2)] |= (ulong)add << (place & 3) * 16;
				for ( var b = 0; b < 8; b++ )
				{
					// The bytes are taken from the back
					ulong low = masks[8 + 7 - b], high = masks[7 - b];
					var table = sums.AsSpan( ((round * 16 + half * 8 + b) * 256) * 2, 512 );
					for ( var bit = 0; bit < 8; bit++ ) one[bit] = (ulong)SumOf( low, high, 1 << bit ) << (place & 3) * 16;
					for ( var v = 1; v < 256; v++ )
					{
						ulong total = 0;
						for ( var bit = 0; bit < 8; bit++ ) if ( (v >> bit & 1) != 0 ) total ^= one[bit];
						table[v * 2 + (place >> 2)] |= total;
					}
				}
			}
		}
		for ( var k = 0; k < 16; k++ )
			for ( var m = 0; m < 8; m++ )
			{
				var mask = Next();
				for ( var v = 0; v < 256; v++ )
				{
					var spread = 0x0101010101010101UL * (ulong)v & mask;
					last[((k & 8) + 7 - m) * 256 + v] |= (ulong)Parities( spread ) << (k & 7) * 8;
				}
			}
		data.AsSpan( at, ends.Length ).CopyTo( ends );
		at += ends.Length;
		for ( var k = 0; k < 16; k++ ) lastBegin[k >> 3] |= (ulong)data[at + k] << (k & 7) * 8;
	}

	static int HalfOf( int round, int sum ) => (round is < 2 or Rounds - 1 ? Straight : Mixed) >> sum & 1;

	/// <summary>Whether an odd number of bits is set in each byte, as one bit each.</summary>
	static byte Parities( ulong x )
	{
		x ^= x >> 1; x ^= x >> 2; x ^= x >> 4;
		x &= 0x0101010101010101;
		return (byte)(x | x >> 7 | x >> 14 | x >> 21 | x >> 28 | x >> 35 | x >> 42 | x >> 49);
	}

	/// <summary>The twelve bits one byte adds to a sum. The upper four are worked out on the second bit of each byte.</summary>
	static int SumOf( ulong low, ulong high, int value )
	{
		var spread = 0x0101010101010101UL * (ulong)value;
		var upper = spread & high;
		upper ^= upper << 1; upper ^= upper >> 2; upper ^= upper >> 4;
		upper &= 0x0202020202020202;
		upper |= upper << 7;
		upper |= upper >> 14;
		return Parities( spread & low ) ^ (int)(upper & 0xF00);
	}

	/// <summary>Whether there is a key by that number.</summary>
	public static bool Has( int key ) => key is >= 0 and < KeyCount - 1 or 0xC0;

	/// <summary>One go at unlocking, which carries on from one part of a file to the next.</summary>
	public struct Run( ulong a, ulong b, int key )
	{
		public ulong A = a, B = b;
		public readonly int Key = key;
	}

	public Run Start( int key ) => Has( key ) ? new( startA, startB, (key == 0xC0 ? KeyCount - 1 : key) * KeyWords ) : throw new RageFormatException( $"there's no key {key}" );

	/// <summary>Unlocks whole blocks in place. Anything left over stays as it is.</summary>
	public void Open( Span<byte> data, ref Run run )
	{
		var key = keys.AsSpan( run.Key + 2, Rounds * 2 );
		ReadOnlySpan<ulong> first = this.first, last = this.last;
		for ( var at = 0; at + Block <= data.Length; at += Block )
		{
			var block = data.Slice( at, Block );
			ulong a = BinaryPrimitives.ReadUInt64LittleEndian( block ), b = BinaryPrimitives.ReadUInt64LittleEndian( block[8..] );
			var (nextA, nextB) = (a, b);
			a = first[(byte)a] ^ first[256 + (byte)(a >> 8)] ^ first[512 + (byte)(a >> 16)] ^ first[768 + (byte)(a >> 24)]
				^ first[1024 + (byte)(a >> 32)] ^ first[1280 + (byte)(a >> 40)] ^ first[1536 + (byte)(a >> 48)] ^ first[1792 + (byte)(a >> 56)];
			b = first[2048 + (byte)b] ^ first[2304 + (byte)(b >> 8)] ^ first[2560 + (byte)(b >> 16)] ^ first[2816 + (byte)(b >> 24)]
				^ first[3072 + (byte)(b >> 32)] ^ first[3328 + (byte)(b >> 40)] ^ first[3584 + (byte)(b >> 48)] ^ first[3840 + (byte)(b >> 56)];
			for ( var round = 0; round < Rounds; round++ )
			{
				var table = sums.AsSpan( round * 8192, 8192 );
				var words = look.AsSpan( round * Look, Look );
				ulong s0 = begin[round * 4], s1 = begin[round * 4 + 1], s2 = begin[round * 4 + 2], s3 = begin[round * 4 + 3];
				for ( var i = 0; i < 8; i++ )
				{
					int x = i * 512 + (int)(a & 0xFF) * 2, y = 4096 + i * 512 + (int)(b & 0xFF) * 2;
					s0 ^= table[x]; s1 ^= table[x + 1]; s2 ^= table[y]; s3 ^= table[y + 1];
					a >>= 8; b >>= 8;
				}
				ulong c = key[round * 2], d = key[round * 2 + 1];
				if ( round is < 2 or Rounds - 1 )
				{
					c ^= words[(int)(s0 & 0xFFF)] ^ words[(int)(s0 >> 16 & 0xFFF)] ^ words[(int)(s0 >> 32 & 0xFFF)] ^ words[(int)(s0 >> 48 & 0xFFF)]
						^ words[(int)(s1 & 0xFFF)] ^ words[(int)(s1 >> 16 & 0xFFF)] ^ words[(int)(s1 >> 32 & 0xFFF)] ^ words[(int)(s1 >> 48 & 0xFFF)];
					d ^= words[(int)(s2 & 0xFFF)] ^ words[(int)(s2 >> 16 & 0xFFF)] ^ words[(int)(s2 >> 32 & 0xFFF)] ^ words[(int)(s2 >> 48 & 0xFFF)]
						^ words[(int)(s3 & 0xFFF)] ^ words[(int)(s3 >> 16 & 0xFFF)] ^ words[(int)(s3 >> 32 & 0xFFF)] ^ words[(int)(s3 >> 48 & 0xFFF)];
				}
				else
				{
					// The first half's sums are 0, 3, 4, 5, 9, 10, 14 and 15, and the second's 1, 2, 6, 7, 8, 11, 12 and 13
					c ^= words[(int)(s0 & 0xFFF)] ^ words[(int)(s0 >> 16 & 0xFFF)] ^ words[(int)(s0 >> 32 & 0xFFF)] ^ words[(int)(s0 >> 48 & 0xFFF)]
						^ words[(int)(s2 & 0xFFF)] ^ words[(int)(s2 >> 16 & 0xFFF)] ^ words[(int)(s2 >> 32 & 0xFFF)] ^ words[(int)(s2 >> 48 & 0xFFF)];
					d ^= words[(int)(s1 & 0xFFF)] ^ words[(int)(s1 >> 16 & 0xFFF)] ^ words[(int)(s1 >> 32 & 0xFFF)] ^ words[(int)(s1 >> 48 & 0xFFF)]
						^ words[(int)(s3 & 0xFFF)] ^ words[(int)(s3 >> 16 & 0xFFF)] ^ words[(int)(s3 >> 32 & 0xFFF)] ^ words[(int)(s3 >> 48 & 0xFFF)];
				}
				(a, b) = (c, d);
			}
			ulong e = lastBegin[0], f = lastBegin[1];
			for ( var i = 0; i < 8; i++ ) { e ^= last[i * 256 + (int)(a & 0xFF)]; f ^= last[2048 + i * 256 + (int)(b & 0xFF)]; a >>= 8; b >>= 8; }
			for ( var i = 0; i < 8; i++ )
			{
				a |= (ulong)ends[i * 256 + (int)(e >> i * 8 & 0xFF)] << i * 8;
				b |= (ulong)ends[2048 + i * 256 + (int)(f >> i * 8 & 0xFF)] << i * 8;
			}
			BinaryPrimitives.WriteUInt64LittleEndian( block, a ^ run.A );
			BinaryPrimitives.WriteUInt64LittleEndian( block[8..], b ^ run.B );
			(run.A, run.B) = (nextA, nextB);
		}
	}

	/// <summary>Unlocks a file in place. Only some of it is locked: the beginning, the end, and pieces in between.</summary>
	/// <param name="data">The file, or only the front of it, up to a whole block.</param>
	/// <param name="size">Bytes in all of it.</param>
	/// <param name="how">Which pieces, from the archive's list.</param>
	/// <param name="step">How much the game reads at once.</param>
	public void OpenFile( Span<byte> data, long size, int key, byte how, long step )
	{
		var run = Start( key );
		long tail = size - 0x400, done = 0;
		var head = (how & 3) != 0 ? 0x400L << (how & 3) * 2 : 0;
		void Part( Span<byte> all, long from, long to )
		{
			(from, to) = (Math.Max( from, done ), Math.Min( to, size ));
			if ( from >= to ) return;
			if ( from < all.Length ) Open( all[(int)from..(int)Math.Min( to, all.Length )], ref run );
			done = to;
		}
		Part( data, 0, head );
		if ( head >= tail ) return;
		if ( (how >> 2 & 7) is > 0 and var pieces )
		{
			long length = 0x400L << pieces, apart = (long)((how >> 5) + 1) << 16;
			// The game has a mistake here, and what's in its archives was made to suit it
			if ( apart == step && tail < apart && apart < size ) done = apart;
			else for ( var at = done > 0 ? apart : 0; at + length <= tail; at += apart ) Part( data, at, at + length );
		}
		Part( data, tail, size );
	}
}
