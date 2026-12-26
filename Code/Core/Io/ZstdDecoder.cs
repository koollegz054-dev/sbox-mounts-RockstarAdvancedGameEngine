using System;
using System.Buffers.Binary;

namespace RageMounts.Core.Io;

/// <summary>
/// Managed Zstandard (RFC 8878) frame decoder. The PC version of RDR1 stores resources as zstd, and mount code
/// can't use the framework's decoder. Dictionaries aren't supported and checksums aren't verified.
/// </summary>
internal static class ZstdDecoder
{
	public const uint Magic = 0xFD2FB528;
	const int MaxBlock = 128 * 1024;

	static readonly short[] LiteralLengthDefault = [4, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2, 1, 1, 1, 1, 1, -1, -1, -1, -1];
	static readonly short[] MatchLengthDefault = [1, 4, 3, 2, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1, -1, -1];
	static readonly short[] OffsetDefault = [1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1];
	static readonly int[] LiteralLengthBase = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536];
	static readonly byte[] LiteralLengthBits = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
	static readonly int[] MatchLengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 37, 39, 41, 43, 47, 51, 59, 67, 83, 99, 131, 259, 515, 1027, 2051, 4099, 8195, 16387, 32771, 65539];
	static readonly byte[] MatchLengthBits = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

	public static byte[] Decompress( ReadOnlySpan<byte> source, int sizeHint )
	{
		var state = new State( new byte[Math.Max( sizeHint, 64 )] );
		Decompress( source, sizeHint, state );
		return state.ToArray();
	}

	/// <summary>Decompresses into a block that's big enough for all of it. Gives how much of it was filled.</summary>
	public static int Decompress( ReadOnlySpan<byte> source, byte[] target, int expected )
	{
		var state = new State( target );
		Decompress( source, expected, state );
		if ( !state.Fits ) throw new RageFormatException( "zstd output is bigger than it should be" );
		return Math.Min( state.Length, expected );
	}

	static void Decompress( ReadOnlySpan<byte> source, int sizeHint, State state )
	{
		try
		{
			while ( source.Length >= 4 )
			{
				var magic = BinaryPrimitives.ReadUInt32LittleEndian( source );
				if ( (magic & 0xFFFFFFF0) == 0x184D2A50 )
				{
					var skip = checked( 8 + (int)BinaryPrimitives.ReadUInt32LittleEndian( source[4..] ) );
					source = source[skip..];
					continue;
				}
				if ( magic != Magic )
				{
					if ( state.Length == 0 ) throw new RageFormatException( "not a zstd frame" );
					break; // Archive padding after the last frame
				}
				source = source[state.Frame( source )..];
				if ( state.Length >= sizeHint && sizeHint > 0 ) break;
			}
		}
		catch ( Exception e ) when ( e is IndexOutOfRangeException or ArgumentException or ArithmeticException )
		{
			throw new RageFormatException( "zstd data is corrupt" );
		}
	}

	struct Fse
	{
		public byte[] Symbol;
		public byte[] Bits;
		public ushort[] Base;
		public int Log;
	}

	sealed class State( byte[] target )
	{
		byte[] output = target;
		/// <summary>Whether what it was given was big enough.</summary>
		public bool Fits => output == target;
		public int Length;
		int frameStart;
		readonly byte[] literals = new byte[MaxBlock + 32];
		byte[] huffSymbol, huffBits;
		int huffLog;
		Fse ll, of, ml;
		int rep1, rep2, rep3;

		public byte[] ToArray() => output.AsSpan( 0, Length ).ToArray();

		void Reserve( int extra )
		{
			var need = checked( Length + extra );
			if ( need > 512 * 1024 * 1024 ) throw new RageFormatException( "zstd output is too large" );
			if ( need > output.Length ) Array.Resize( ref output, Math.Max( need, output.Length * 2 ) );
		}

		public int Frame( ReadOnlySpan<byte> s )
		{
			var descriptor = s[4];
			var p = 5;
			var single = (descriptor & 0x20) != 0;
			if ( (descriptor & 0x08) != 0 ) throw new RageFormatException( "reserved zstd frame bit is set" );
			if ( !single ) p++;
			var dictionary = (descriptor & 3) switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
			for ( var i = 0; i < dictionary; i++ )
				if ( s[p + i] != 0 ) throw new RageFormatException( "zstd dictionaries aren't supported" );
			p += dictionary;
			p += (descriptor >> 6) switch { 0 => single ? 1 : 0, 1 => 2, 2 => 4, _ => 8 };

			frameStart = Length;
			rep1 = 1; rep2 = 4; rep3 = 8;
			huffSymbol = null;
			ll = of = ml = default;

			while ( true )
			{
				var header = s[p] | (s[p + 1] << 8) | (s[p + 2] << 16);
				p += 3;
				var last = (header & 1) != 0;
				var size = header >> 3;
				switch ( (header >> 1) & 3 )
				{
					case 0:
						Reserve( size );
						s.Slice( p, size ).CopyTo( output.AsSpan( Length ) );
						Length += size;
						p += size;
						break;
					case 1:
						Reserve( size );
						output.AsSpan( Length, size ).Fill( s[p++] );
						Length += size;
						break;
					case 2:
						Block( s.Slice( p, size ) );
						p += size;
						break;
					default:
						throw new RageFormatException( "reserved zstd block type" );
				}
				if ( last ) break;
			}
			return p + ((descriptor & 4) != 0 ? 4 : 0);
		}

		void Block( ReadOnlySpan<byte> s )
		{
			var p = Literals( s, out var literalCount );
			Sequences( s[p..], literalCount );
		}

		int Literals( ReadOnlySpan<byte> s, out int count )
		{
			var type = s[0] & 3;
			var format = (s[0] >> 2) & 3;
			int p, compressed;
			if ( type < 2 )
			{
				(count, p) = format switch
				{
					1 => ((s[0] >> 4) | (s[1] << 4), 2),
					3 => ((s[0] >> 4) | (s[1] << 4) | (s[2] << 12), 3),
					_ => (s[0] >> 3, 1)
				};
				if ( count > MaxBlock ) throw new RageFormatException( "zstd literals are too long" );
				if ( type == 0 ) { s.Slice( p, count ).CopyTo( literals ); return p + count; }
				literals.AsSpan( 0, count ).Fill( s[p] );
				return p + 1;
			}

			long bits = 0;
			p = format switch { 0 or 1 => 3, 2 => 4, _ => 5 };
			for ( var i = 0; i < p; i++ ) bits |= (long)s[i] << (8 * i);
			var width = format switch { 0 or 1 => 10, 2 => 14, _ => 18 };
			count = (int)((bits >> 4) & ((1 << width) - 1));
			compressed = (int)((bits >> (4 + width)) & ((1 << width) - 1));
			if ( count > MaxBlock ) throw new RageFormatException( "zstd literals are too long" );

			var body = s.Slice( p, compressed );
			var used = type == 2 ? HuffmanTable( body ) : 0;
			if ( huffSymbol is null ) throw new RageFormatException( "zstd literals reuse a missing table" );
			var streams = body[used..];
			if ( format == 0 ) Huffman( streams, 0, count );
			else
			{
				var a = streams[0] | (streams[1] << 8);
				var b = streams[2] | (streams[3] << 8);
				var c = streams[4] | (streams[5] << 8);
				var part = (count + 3) / 4;
				Huffman( streams.Slice( 6, a ), 0, part );
				Huffman( streams.Slice( 6 + a, b ), part, part );
				Huffman( streams.Slice( 6 + a + b, c ), part * 2, part );
				Huffman( streams[(6 + a + b + c)..], part * 3, count - part * 3 );
			}
			return p + compressed;
		}

		void Huffman( ReadOnlySpan<byte> s, int start, int count )
		{
			var bits = new BackwardBits( s );
			for ( var i = 0; i < count; i++ )
			{
				var index = bits.Peek( huffLog );
				bits.Skip( huffBits[index] );
				literals[start + i] = huffSymbol[index];
			}
			if ( bits.Remaining != 0 ) throw new RageFormatException( "zstd Huffman stream didn't end cleanly" );
		}

		int HuffmanTable( ReadOnlySpan<byte> s )
		{
			Span<byte> weights = stackalloc byte[256];
			int header = s[0], symbols, used;
			if ( header >= 128 )
			{
				symbols = header - 127;
				used = 1 + (symbols + 1) / 2;
				for ( var i = 0; i < symbols; i++ )
					weights[i] = (byte)((i & 1) == 0 ? s[1 + i / 2] >> 4 : s[1 + i / 2] & 15);
			}
			else
			{
				var body = s.Slice( 1, header );
				Span<short> norm = stackalloc short[256];
				var n = Normalized( body, norm, 255, 6, out var max, out var log );
				var table = Build( norm[..(max + 1)], log );
				var bits = new BackwardBits( body[n..] );
				var one = bits.Read( log );
				var two = bits.Read( log );
				symbols = 0;
				while ( true )
				{
					weights[symbols++] = table.Symbol[one];
					if ( bits.Remaining < table.Bits[one] ) { weights[symbols++] = table.Symbol[two]; break; }
					one = table.Base[one] + bits.Read( table.Bits[one] );
					weights[symbols++] = table.Symbol[two];
					if ( bits.Remaining < table.Bits[two] ) { weights[symbols++] = table.Symbol[one]; break; }
					two = table.Base[two] + bits.Read( table.Bits[two] );
				}
				used = 1 + header;
			}

			var sum = 0;
			for ( var i = 0; i < symbols; i++ ) if ( weights[i] > 0 ) sum += 1 << (weights[i] - 1);
			if ( sum == 0 ) throw new RageFormatException( "empty zstd Huffman table" );
			huffLog = 32 - System.Numerics.BitOperations.LeadingZeroCount( (uint)sum );
			var left = (1 << huffLog) - sum;
			if ( huffLog > 11 || !System.Numerics.BitOperations.IsPow2( left ) ) throw new RageFormatException( "invalid zstd Huffman weights" );
			weights[symbols++] = (byte)(System.Numerics.BitOperations.Log2( (uint)left ) + 1);

			huffSymbol = new byte[1 << huffLog];
			huffBits = new byte[1 << huffLog];
			var at = 0;
			for ( var weight = 1; weight <= huffLog; weight++ )
				for ( var symbol = 0; symbol < symbols; symbol++ )
				{
					if ( weights[symbol] != weight ) continue;
					var span = 1 << (weight - 1);
					huffSymbol.AsSpan( at, span ).Fill( (byte)symbol );
					huffBits.AsSpan( at, span ).Fill( (byte)(huffLog + 1 - weight) );
					at += span;
				}
			return used;
		}

		static int Normalized( ReadOnlySpan<byte> s, Span<short> norm, int maxSymbol, int maxLog, out int max, out int log )
		{
			var bit = 0;
			int Get( ReadOnlySpan<byte> src, int n )
			{
				var value = 0;
				for ( var i = 0; i < n; i++, bit++ ) if ( bit >> 3 < src.Length && (src[bit >> 3] >> (bit & 7) & 1) != 0 ) value |= 1 << i;
				return value;
			}
			log = Get( s, 4 ) + 5;
			if ( log > maxLog ) throw new RageFormatException( "zstd FSE table is too large" );
			var remaining = (1 << log) + 1;
			var symbol = 0;
			while ( remaining > 1 && symbol <= maxSymbol )
			{
				var bits = 32 - System.Numerics.BitOperations.LeadingZeroCount( (uint)remaining );
				var value = Get( s, bits );
				var lower = (1 << (bits - 1)) - 1;
				var threshold = (1 << bits) - 1 - remaining;
				if ( (value & lower) < threshold ) { bit--; value &= lower; }
				else if ( value > lower ) value -= threshold;
				var probability = value - 1;
				remaining -= probability < 0 ? 1 : probability;
				norm[symbol++] = (short)probability;
				if ( probability != 0 ) continue;
				while ( true )
				{
					var repeat = Get( s, 2 );
					for ( var i = 0; i < repeat; i++ ) norm[symbol++] = 0;
					if ( repeat != 3 ) break;
				}
			}
			if ( remaining != 1 ) throw new RageFormatException( "invalid zstd FSE distribution" );
			max = symbol - 1;
			return (bit + 7) / 8;
		}

		static Fse Build( ReadOnlySpan<short> norm, int log )
		{
			var size = 1 << log;
			var table = new Fse { Symbol = new byte[size], Bits = new byte[size], Base = new ushort[size], Log = log };
			Span<int> next = stackalloc int[norm.Length];
			var high = size - 1;
			for ( var i = 0; i < norm.Length; i++ )
			{
				if ( norm[i] == -1 ) { table.Symbol[high--] = (byte)i; next[i] = 1; }
				else next[i] = norm[i];
			}
			var step = (size >> 1) + (size >> 3) + 3;
			var position = 0;
			for ( var i = 0; i < norm.Length; i++ )
				for ( var k = 0; k < norm[i]; k++ )
				{
					table.Symbol[position] = (byte)i;
					do position = (position + step) & (size - 1); while ( position > high );
				}
			for ( var i = 0; i < size; i++ )
			{
				var state = next[table.Symbol[i]]++;
				var bits = log - System.Numerics.BitOperations.Log2( (uint)state );
				table.Bits[i] = (byte)bits;
				table.Base[i] = (ushort)((state << bits) - size);
			}
			return table;
		}

		static int Table( ReadOnlySpan<byte> s, int mode, ref Fse table, short[] defaults, int defaultLog, int maxSymbol, int maxLog )
		{
			switch ( mode )
			{
				case 0:
					table = Build( defaults, defaultLog );
					return 0;
				case 1:
					table = new Fse { Symbol = [s[0]], Bits = [0], Base = [0], Log = 0 };
					return 1;
				case 2:
					Span<short> norm = stackalloc short[256];
					var used = Normalized( s, norm, maxSymbol, maxLog, out var max, out var log );
					table = Build( norm[..(max + 1)], log );
					return used;
				default:
					if ( table.Symbol is null ) throw new RageFormatException( "zstd repeats a missing table" );
					return 0;
			}
		}

		void Sequences( ReadOnlySpan<byte> s, int literalCount )
		{
			int count = s[0], p = 1;
			if ( count >= 128 )
			{
				if ( count == 255 ) { count = s[1] + (s[2] << 8) + 0x7F00; p = 3; }
				else { count = ((count - 128) << 8) + s[1]; p = 2; }
			}
			var literal = 0;
			if ( count > 0 )
			{
				var modes = s[p++];
				p += Table( s[p..], modes >> 6, ref ll, LiteralLengthDefault, 6, 35, 9 );
				p += Table( s[p..], (modes >> 4) & 3, ref of, OffsetDefault, 5, 31, 8 );
				p += Table( s[p..], (modes >> 2) & 3, ref ml, MatchLengthDefault, 6, 52, 9 );

				var bits = new BackwardBits( s[p..] );
				var llState = bits.Read( ll.Log );
				var ofState = bits.Read( of.Log );
				var mlState = bits.Read( ml.Log );
				for ( var i = 0; i < count; i++ )
				{
					var ofCode = of.Symbol[ofState];
					if ( ofCode > 31 ) throw new RageFormatException( "zstd offset is too large" );
					var offsetValue = (int)((1u << ofCode) + (uint)bits.Read( ofCode ));
					var mlCode = ml.Symbol[mlState];
					var match = MatchLengthBase[mlCode] + bits.Read( MatchLengthBits[mlCode] );
					var llCode = ll.Symbol[llState];
					var run = LiteralLengthBase[llCode] + bits.Read( LiteralLengthBits[llCode] );

					int offset;
					if ( offsetValue > 3 ) { offset = offsetValue - 3; rep3 = rep2; rep2 = rep1; rep1 = offset; }
					else
					{
						var index = offsetValue - 1 + (run == 0 ? 1 : 0);
						offset = index switch { 0 => rep1, 1 => rep2, 2 => rep3, _ => rep1 - 1 };
						if ( index > 1 ) rep3 = rep2;
						if ( index > 0 ) { rep2 = rep1; rep1 = offset; }
					}

					if ( i + 1 < count )
					{
						llState = ll.Base[llState] + bits.Read( ll.Bits[llState] );
						mlState = ml.Base[mlState] + bits.Read( ml.Bits[mlState] );
						ofState = of.Base[ofState] + bits.Read( of.Bits[ofState] );
					}

					if ( literal + run > literalCount ) throw new RageFormatException( "zstd sequence overruns its literals" );
					Reserve( run + match );
					literals.AsSpan( literal, run ).CopyTo( output.AsSpan( Length ) );
					literal += run;
					Length += run;

					var from = Length - offset;
					if ( offset <= 0 || from < frameStart ) throw new RageFormatException( "zstd match starts before the frame" );
					if ( offset >= match ) output.AsSpan( from, match ).CopyTo( output.AsSpan( Length ) );
					else for ( var k = 0; k < match; k++ ) output[Length + k] = output[from + k];
					Length += match;
				}
				if ( bits.Remaining != 0 ) throw new RageFormatException( "zstd sequences didn't end cleanly" );
			}
			var tail = literalCount - literal;
			Reserve( tail );
			literals.AsSpan( literal, tail ).CopyTo( output.AsSpan( Length ) );
			Length += tail;
		}
	}

	/// <summary>zstd bitstreams are read from the last byte towards the first, starting below the highest set bit.</summary>
	ref struct BackwardBits
	{
		readonly ReadOnlySpan<byte> s;
		public int Remaining;

		public BackwardBits( ReadOnlySpan<byte> s )
		{
			this.s = s;
			if ( s.Length == 0 || s[^1] == 0 ) throw new RageFormatException( "zstd bitstream has no end mark" );
			Remaining = (s.Length - 1) * 8 + System.Numerics.BitOperations.Log2( s[^1] );
		}

		/// <summary>The next bits without consuming them. Bits past the start read as zero.</summary>
		public readonly int Peek( int n )
		{
			if ( n == 0 ) return 0;
			var from = Remaining - n;
			var shift = 0;
			if ( from < 0 ) { shift = -from; n += from; from = 0; if ( n <= 0 ) return 0; }
			ulong value = 0;
			var first = from >> 3;
			var end = Math.Min( s.Length, first + 6 );
			for ( var i = first; i < end; i++ ) value |= (ulong)s[i] << (8 * (i - first));
			return (int)((value >> (from & 7)) & ((1ul << n) - 1)) << shift;
		}

		public void Skip( int n )
		{
			Remaining -= n;
			if ( Remaining < 0 ) throw new RageFormatException( "zstd bitstream is truncated" );
		}

		public int Read( int n )
		{
			var value = Peek( n );
			Skip( n );
			return value;
		}
	}
}
