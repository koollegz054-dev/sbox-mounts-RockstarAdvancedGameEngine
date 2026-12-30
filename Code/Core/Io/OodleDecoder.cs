using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace RageMounts.Core.Io;

/// <summary>
/// Unpacks what Red Dead Redemption 2's archives are packed with. Large files are in "Kraken" streams and small ones in "LZB16"
/// ones. The game ships a library for that, but a mount can't load one, and it isn't this mount's to pass on.
/// </summary>
/// <remarks>
/// A stream is in blocks of 256 KB, each of those in two halves. Each half has four lists: what to copy as it is, commands,
/// how far back to copy from, and lengths. Every list is packed on its own, mostly with Huffman codes.
/// </remarks>
internal sealed class OodleDecoder
{
	const int Block = 0x40000, Half = 0x20000, Margin = 16, CodeBits = 11;
	/// <summary>What can be unpacked alone, as long as it's from the front.</summary>
	public const int Step = Half;

	/// <summary>What's being unpacked, with some zeros on either side so reading eight bytes at once never needs a second look.</summary>
	readonly byte[] input = new byte[Block + 4096 + Margin * 2];
	/// <summary>Lists that had to be unpacked. Each part takes what's free from where the last one stopped.</summary>
	readonly byte[] scratch = new byte[Block * 3];
	readonly int[] distances = new int[Half], lengths = new int[Half / 4 + 8];
	readonly ushort[] codes = new ushort[1 << CodeBits];
	readonly int[] weights = new int[256];
	readonly byte[] sizes = new byte[768];
	readonly State[] states = new State[1 << 11];
	readonly uint[] longs = new uint[512];

	record struct State( ushort Base, byte Bits, byte Symbol );
	/// <summary>A list, and where it is: in the input if it wasn't packed, and otherwise in the scratch.</summary>
	readonly record struct List( byte[] From, int At, int Count );

	static readonly Stack<OodleDecoder> spare = new();

	/// <summary>Unpacks a stream, or only the front of it.</summary>
	/// <param name="count">How much is wanted: all there is, or a multiple of <see cref="Step"/>. What's right behind that can get overwritten.</param>
	/// <param name="whole">How much there is.</param>
	public static void Decode( ReadOnlySpan<byte> source, byte[] target, int at, int count, long whole )
	{
		OodleDecoder own = null;
		lock ( spare ) if ( spare.Count > 0 ) own = spare.Pop();
		own ??= new();
		try { own.Run( source, target, at, count, whole ); }
		// Whatever is wrong with a file, it shows as something that isn't there
		catch ( Exception e ) when ( e is IndexOutOfRangeException or ArgumentException ) { throw new RageFormatException( "packed data is corrupt" ); }
		finally { lock ( spare ) if ( spare.Count < 4 ) spare.Push( own ); }
	}

	static RageFormatException Corrupt( string what = "is corrupt" ) => new( $"packed data {what}" );

	void Run( ReadOnlySpan<byte> source, byte[] target, int at, int count, long whole )
	{
		int from = 0, start = at, end = at + count, kind = 0;
		if ( end > target.Length ) throw new ArgumentException( "too small", nameof( target ) );
		while ( at < end )
		{
			if ( from + 2 > source.Length ) throw Corrupt( "ends early" );
			int a = source[from], b = source[from + 1];
			if ( (a & 0x3F) != 0x0C ) throw Corrupt( "doesn't start right" );
			// Most blocks have nothing to do with the one before, and begin the way the first does
			if ( (a & 0x80) != 0 ) start = at;
			from += 2;
			kind = b & 0x7F;
			// How much is in this one, and how much of that is wanted
			var left = (int)Math.Min( whole, Block );
			var some = Math.Min( end - at, left );
			whole -= left;
			if ( (a & 0x40) != 0 )
			{
				source.Slice( from, some ).CopyTo( target.AsSpan( at ) );
				from += left;
			}
			else if ( kind == 2 ) from += Small( source[from..], target, start, at, some );
			else if ( kind == 6 )
			{
				var head = source[from] << 16 | source[from + 1] << 8 | source[from + 2];
				from += 3;
				var size = (head & 0x3FFFF) + 1;
				if ( size == 0x40000 )
				{
					if ( head >> 18 != 1 ) throw Corrupt();
					target.AsSpan( at, some ).Fill( source[from++] );
				}
				else
				{
					if ( b >= 0x80 ) from += 3;
					if ( size == left ) source.Slice( from, some ).CopyTo( target.AsSpan( at ) );
					else Large( source.Slice( from, some < left ? Math.Min( size, source.Length - from ) : size ), target, start, at, some, whole: some == left );
					from += size;
				}
			}
			else throw Corrupt( $"is of a kind nothing here reads ({kind})" );
			at += some;
		}
	}

	#region Small files

	static int Small( ReadOnlySpan<byte> source, byte[] target, int start, int at, int count )
	{
		int from = 0, end = at + count;
		while ( at < end )
		{
			var stop = Math.Min( end, at + 0x4000 );
			var head = source[from] << 8 | source[from + 1];
			from += 2;
			if ( head == 0x7FFF ) { target.AsSpan( at, stop - at ).Fill( source[from++] ); at = stop; continue; }
			var size = (head & 0x7FFF) + 1;
			if ( (head & 0x8000) != 0 )
			{
				if ( size != stop - at ) throw Corrupt();
				source.Slice( from, size ).CopyTo( target.AsSpan( at ) );
			}
			else Piece( source.Slice( from, size ), target, start, at, stop );
			from += size;
			at = stop;
		}
		return from;
	}

	static void Piece( ReadOnlySpan<byte> source, byte[] target, int start, int at, int end )
	{
		int from = 0, last = 1;
		int More( ReadOnlySpan<byte> s ) { int b = s[from++]; return b < 0xC0 ? b : (b & 0x3F) << 8 | s[from++]; }
		int Far( ReadOnlySpan<byte> s ) { from += 2; return s[from - 2] | s[from - 1] << 8; }
		while ( at < end )
		{
			int token = source[from++], plain = token & 15, code = token >> 4;
			if ( plain == 15 ) plain += More( source );
			plain = Math.Min( plain, end - at );
			source.Slice( from, plain ).CopyTo( target.AsSpan( at ) );
			from += plain;
			at += plain;
			if ( at >= end ) break;
			int length;
			if ( code < 15 ) (length, last) = (code + 4, Far( source ));
			else
			{
				int x = source[from++];
				if ( x < 0x80 )
				{
					last = Far( source );
					length = 19 + x + (x == 0x7F ? More( source ) : 0);
				}
				else
				{
					length = (x >> 3 & 15) == 15 ? 19 + More( source ) : (x >> 3 & 15) + 4;
					if ( (x & 7) != 0 ) last = x & 7;
				}
			}
			if ( last == 0 || at - last < start ) throw Corrupt();
			length = Math.Min( length, end - at );
			Repeat( target, at, last, length );
			at += length;
		}
	}

	#endregion

	/// <summary>Copies from further back in what's already there, which can run into itself.</summary>
	static void Repeat( byte[] data, int at, int back, int count )
	{
		var from = at - back;
		if ( back >= 8 && at + count + 8 <= data.Length )
		{
			var end = at + count;
			do
			{
				BinaryPrimitives.WriteUInt64LittleEndian( data.AsSpan( at ), BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( from ) ) );
				at += 8;
				from += 8;
			}
			while ( at < end );
			return;
		}
		if ( back >= count ) { data.AsSpan( from, count ).CopyTo( data.AsSpan( at ) ); return; }
		for ( var i = 0; i < count; i++ ) data[at + i] = data[from + i];
	}

	#region Large files

	void Large( ReadOnlySpan<byte> source, byte[] target, int start, int at, int count, bool whole )
	{
		source.CopyTo( input.AsSpan( Margin ) );
		input.AsSpan( Margin + source.Length, Margin ).Clear();
		int from = Margin, last = Margin + source.Length, end = at + count;
		while ( at < end )
		{
			var size = Math.Min( end - at, Half );
			var head = input[from] << 16 | input[from + 1] << 8 | input[from + 2];
			if ( (head & 0x800000) == 0 )
			{
				// One list, and that's all of it
				var list = Read( ref from, last, target, at, size, scratch: 0, always: true );
				if ( list.Count != size ) throw Corrupt();
			}
			else
			{
				from += 3;
				int packed = head & 0x7FFFF, how = head >> 19 & 15;
				if ( packed > last - from ) throw Corrupt( "ends early" );
				if ( packed < size ) Lists( from, from + packed, how, target, start, at, size );
				else if ( packed > size || how != 0 ) throw Corrupt();
				else input.AsSpan( from, size ).CopyTo( target.AsSpan( at ) );
				from += packed;
			}
			at += size;
		}
		if ( whole && from != last ) throw Corrupt();
	}

	void Lists( int from, int last, int how, byte[] target, int start, int at, int size )
	{
		if ( how > 1 || last - from < 13 ) throw Corrupt();
		var end = at + size;
		if ( at == start )
		{
			input.AsSpan( from, 8 ).CopyTo( target.AsSpan( at, 8 ) );
			from += 8;
			at += 8;
		}
		if ( input[from] is >= 0x80 and < 0xC0 ) throw Corrupt( "has more in it than is known" );
		var used = 0;
		var plain = Next( ref from, last, size, ref used );
		var commands = Next( ref from, last, size, ref used );
		var scale = 0;
		if ( input[from] >= 0x80 ) scale = input[from++] - 127;
		var far = Next( ref from, last, commands.Count, ref used );
		var fine = scale > 1 ? Next( ref from, last, far.Count, ref used ) : default;
		if ( scale > 1 && fine.Count != far.Count ) throw Corrupt();
		var longer = Next( ref from, last, size >> 2, ref used );
		Numbers( from, last, far, fine, scale, longer );
		Copy( target, start, at, end, plain, commands, far.Count, longer.Count, sum: how == 0 );
	}

	List Next( ref int from, int last, int most, ref int used )
	{
		var list = Read( ref from, last, scratch, used, most, used, always: false );
		if ( list.From == scratch ) used += list.Count;
		return list;
	}

	/// <summary>How far and how long, as numbers. The bits for them are read from both ends towards the middle, turn by turn.</summary>
	void Numbers( int from, int last, List far, List fine, int scale, List longer )
	{
		long a = 0, b = 0;
		var top = Back( last, b );
		var zeros = BitOperations.LeadingZeroCount( top );
		if ( zeros > 18 ) throw Corrupt();
		b += zeros;
		var many = (int)(Back( last, b ) >> 63 - zeros) - 1;
		b += zeros + 1;
		if ( many > longs.Length ) throw Corrupt();

		for ( var i = 0; i < far.Count; i++ )
		{
			int code = far.From[far.At + i];
			ref var place = ref (i & 1) == 0 ? ref a : ref b;
			var bits = (i & 1) == 0 ? Ahead( from, place ) : Back( last, place );
			if ( scale == 0 )
			{
				if ( code < 0xF0 )
				{
					var n = (code >> 4) + 4;
					distances[i] = -((int)(((bits >> 64 - n) | 1UL << n) << 4) + (code & 15) - 248);
					place += n;
				}
				else
				{
					var n = code - 0xF0 + 4;
					distances[i] = -((int)(((bits >> 64 - n) | 1UL << n) << 12) + (int)(bits << n >> 52) + 8322816);
					place += n + 12;
				}
			}
			else
			{
				var n = code >> 3;
				if ( n > 26 ) throw Corrupt();
				distances[i] = 8 - ((8 + (code & 7)) << n | (int)(bits >> 1 >> 63 - n));
				if ( scale > 1 ) distances[i] = distances[i] * scale - fine.From[fine.At + i];
				place += n;
			}
		}
		for ( var i = 0; i < many; i++ )
		{
			ref var place = ref (i & 1) == 0 ? ref a : ref b;
			var bits = (i & 1) == 0 ? Ahead( from, place ) : Back( last, place );
			var n = BitOperations.LeadingZeroCount( bits );
			if ( n > 12 ) throw Corrupt();
			longs[i] = (uint)(bits << n >> 57 - n) - 64;
			place += n * 2 + 7;
		}
		if ( from + (a + 7 >> 3) != last - (b + 7 >> 3) ) throw Corrupt();
		var next = 0;
		for ( var i = 0; i < longer.Count; i++ )
		{
			int value = longer.From[longer.At + i];
			if ( value == 255 ) value += next < many ? (int)longs[next++] : throw Corrupt();
			lengths[i] = value + 3;
		}
		if ( next != many ) throw Corrupt();
	}

	/// <summary>Follows the commands.</summary>
	/// <param name="sum">Whether what's to be put down as it is has to be added to what's as far back as the last copy came from.</param>
	void Copy( byte[] target, int start, int at, int end, List plain, List commands, int distanceCount, int lengthCount, bool sum )
	{
		int a = 8, b = 8, c = 8, distance = 0, length = 0;
		int from = plain.At, stop = plain.At + plain.Count;
		var source = plain.From;
		var list = commands.From.AsSpan( commands.At, commands.Count );
		foreach ( var command in list )
		{
			int count = command & 3, repeat = command >> 2 & 15;
			if ( count == 3 ) count = length < lengthCount ? lengths[length++] : throw Corrupt();
			if ( count > stop - from || count > end - at ) throw Corrupt();
			if ( count > 0 )
			{
				if ( sum ) Add( target, at, a, source, from, count );
				else if ( count <= 8 && at + 8 <= target.Length ) BinaryPrimitives.WriteUInt64LittleEndian( target.AsSpan( at ), BinaryPrimitives.ReadUInt64LittleEndian( source.AsSpan( from ) ) );
				else source.AsSpan( from, count ).CopyTo( target.AsSpan( at ) );
				at += count;
				from += count;
			}
			switch ( command >> 6 )
			{
				case 1: (a, b) = (b, a); break;
				case 2: (a, b, c) = (c, a, b); break;
				case 3: (a, b, c) = (distance < distanceCount ? -distances[distance++] : throw Corrupt(), a, b); break;
			}
			repeat = repeat < 15 ? repeat + 2 : length < lengthCount ? lengths[length++] + 14 : throw Corrupt();
			if ( a <= 0 || at - a < start || repeat > end - at ) throw Corrupt();
			Repeat( target, at, a, repeat );
			at += repeat;
		}
		if ( distance != distanceCount || length != lengthCount || end - at != stop - from ) throw Corrupt();
		if ( sum ) Add( target, at, a, source, from, end - at );
		else source.AsSpan( from, end - at ).CopyTo( target.AsSpan( at ) );
	}

	/// <summary>Bytes that are the difference to those a bit further back.</summary>
	static void Add( byte[] target, int at, int back, byte[] source, int from, int count )
	{
		if ( back >= 8 )
			for ( ; count >= 8 || count > 0 && at + 8 <= target.Length && from + 8 <= source.Length; count -= 8, at += 8, from += 8 )
			{
				// Eight at once, without what one carries over reaching the next
				ulong x = BinaryPrimitives.ReadUInt64LittleEndian( source.AsSpan( from ) ), y = BinaryPrimitives.ReadUInt64LittleEndian( target.AsSpan( at - back ) );
				const ulong Low = 0x7F7F7F7F7F7F7F7F;
				BinaryPrimitives.WriteUInt64LittleEndian( target.AsSpan( at ), (x & Low) + (y & Low) ^ (x ^ y) & ~Low );
			}
		for ( var i = 0; i < count; i++ ) target[at + i] = (byte)(source[from + i] + target[at + i - back]);
	}

	#endregion

	#region Bits

	/// <summary>At least 57 bits from a place on, the first one at the top.</summary>
	ulong Ahead( int from, long place ) => BinaryPrimitives.ReadUInt64BigEndian( input.AsSpan( from + (int)(place >> 3) ) ) << (int)(place & 7);
	/// <summary>The same, but the bytes come from the end and go backwards.</summary>
	ulong Back( int last, long place ) => BinaryPrimitives.ReadUInt64LittleEndian( input.AsSpan( last - 8 - (int)(place >> 3) ) ) << (int)(place & 7);

	/// <summary>Reads bits one number at a time, for what says how the rest is packed.</summary>
	struct Bits( byte[] data, int from, int last )
	{
		readonly byte[] data = data;
		readonly int from = from, last = last;
		public int Place;
		/// <summary>Where the next whole byte is.</summary>
		public readonly int Next => from + (Place + 7 >> 3);

		public readonly uint Top
		{
			get
			{
				var at = from + (Place >> 3);
				if ( at > last ) throw Corrupt( "ends early" );
				return (uint)(ReadPadded( data, at ) << (Place & 7) >> 32);
			}
		}
		static ulong ReadPadded( byte[] data, int at )
		{
			if ( at + 8 <= data.Length ) return BinaryPrimitives.ReadUInt64BigEndian( data.AsSpan( at ) );
			ulong value = 0;
			for ( var i = 0; i < 8; i++ ) value = value << 8 | (at + i < data.Length ? data[at + i] : 0u);
			return value;
		}
		public int Take( int count )
		{
			if ( count == 0 ) return 0;
			var value = (int)(Top >> 32 - count);
			Place += count;
			return value;
		}
		/// <summary>How many zeros there are before the next one, which is skipped too.</summary>
		public int Zeros()
		{
			for ( var zeros = 0; ; )
			{
				var top = Top;
				var some = BitOperations.LeadingZeroCount( top );
				zeros += some;
				if ( some < 32 ) { Place += some + 1; return zeros; }
				Place += 32;
			}
		}
		/// <summary>A number written with as many zeros in front as it needs bits, less one.</summary>
		public int Gamma()
		{
			var zeros = BitOperations.LeadingZeroCount( Top );
			if ( zeros > 7 ) throw Corrupt();
			return Take( zeros * 2 + 2 ) - 1;
		}
		/// <summary>A number below a limit that depends on how many symbols there are.</summary>
		public int Gaps( int symbols )
		{
			if ( symbols == 256 ) return 0;
			var most = Math.Min( 257 - symbols, symbols ) * 2;
			var bits = BitOperations.Log2( (uint)most - 1 ) + 1;
			int value = (int)(Top >> 32 - bits), short_ = (1 << bits) - most;
			if ( value >> 1 >= short_ ) { Place += bits; return value - short_; }
			Place += bits - 1;
			return value >> 1;
		}
	}

	#endregion

	#region Lists

	/// <summary>One list of bytes, however it's packed.</summary>
	/// <param name="to">Where it goes, unless it can stay where it is.</param>
	/// <param name="scratch">What's free of the scratch, for what's needed on the way.</param>
	/// <param name="always">Whether it has to end up there.</param>
	List Read( ref int from, int last, byte[] to, int at, int most, int scratch, bool always ) => Read( input, ref from, last, to, at, most, scratch, always );

	List Read( byte[] source, ref int from, int last, byte[] to, int at, int most, int scratch, bool always )
	{
		int first = source[from], kind = first >> 4 & 7;
		int packed, size;
		if ( kind == 0 )
		{
			if ( first >= 0x80 ) { size = (first << 8 | source[from + 1]) & 0xFFF; from += 2; }
			else { size = first << 16 | source[from + 1] << 8 | source[from + 2]; from += 3; }
			if ( size > most || size > last - from ) throw Corrupt();
			var own = new List( source, from, size );
			from += size;
			if ( !always ) return own;
			source.AsSpan( own.At, size ).CopyTo( to.AsSpan( at ) );
			return new( to, at, size );
		}
		if ( first >= 0x80 )
		{
			var sizes = first << 16 | source[from + 1] << 8 | source[from + 2];
			packed = sizes & 0x3FF;
			size = packed + (sizes >> 10 & 0x3FF) + 1;
			from += 3;
		}
		else
		{
			var sizes = BinaryPrimitives.ReadUInt32BigEndian( source.AsSpan( from + 1 ) );
			packed = (int)(sizes & 0x3FFFF);
			size = (int)((sizes >> 18 | (uint)first << 14) & 0x3FFFF) + 1;
			if ( packed >= size ) throw Corrupt();
			from += 5;
		}
		if ( packed > last - from || size > most || at + size > to.Length ) throw Corrupt();
		if ( to == this.scratch ) scratch = Math.Max( scratch, at + size );
		var end = from + packed;
		switch ( kind )
		{
			case 1: Tans( source, from, end, to, at, size ); break;
			case 2: Huffman( source, from, end, to, at, size, halves: false ); break;
			case 3: Runs( source, from, end, to, at, size, scratch ); break;
			case 4: Huffman( source, from, end, to, at, size, halves: true ); break;
			case 5: Parts( source, from, end, to, at, size, scratch ); break;
			default: throw Corrupt();
		}
		from = end;
		return new( to, at, size );
	}

	/// <summary>Several lists after each other, or one that's put together out of pieces of others.</summary>
	void Parts( byte[] source, int from, int last, byte[] to, int at, int size, int free )
	{
		int count = source[from] & 0x7F, end = at + size;
		if ( source[from] < 0x80 )
		{
			if ( count < 2 ) throw Corrupt();
			from++;
			for ( ; count > 0; count-- ) at += Read( source, ref from, last, to, at, end - at, free, always: true ).Count;
			if ( at != end || from != last ) throw Corrupt();
			return;
		}
		count &= 0x3F;
		from++;
		if ( count == 0 )
		{
			if ( Read( source, ref from, last, to, at, size, free, always: true ).Count != size || from != last ) throw Corrupt();
			return;
		}
		var lists = new List[count];
		for ( var i = 0; i < count; i++ )
		{
			lists[i] = Read( source, ref from, last, scratch, free, scratch.Length - free, free, always: true );
			free += lists[i].Count;
		}
		var head = source[from] | source[from + 1] << 8;
		from += 2;
		var both = (head & 0x8000) != 0;
		// Which list each piece is from, with a zero at the end, and how many bits its length has
		var which = Read( source, ref from, last, scratch, free, scratch.Length - free, free, always: true );
		free += which.Count;
		if ( which.Count < 1 ) throw Corrupt();
		var bits = which;
		if ( !both )
		{
			bits = Read( source, ref from, last, scratch, free, scratch.Length - free, free, always: true );
			free += bits.Count;
			if ( bits.Count != which.Count - 1 ) throw Corrupt();
		}
		var stop = from + (head & 0x3FFF);
		if ( stop != last ) throw Corrupt();
		long a = 0, b = 0;
		ulong Peek( byte[] s, int place, bool back )
		{
			ulong value = 0;
			for ( var i = 0; i < 8; i++ ) { var x = back ? place - 1 - i : place + i; value = value << 8 | (x >= 0 && x < s.Length ? s[x] : 0u); }
			return value;
		}
		var piece = 0;
		for ( var i = 0; i < which.Count; i++ )
		{
			int own = which.From[which.At + i], list = both ? own & 15 : own;
			// The length of the very last one is there too, if they're written that way
			var n = both ? own >> 4 : list == 0 ? 0 : bits.From[bits.At + piece];
			if ( n > 16 ) throw Corrupt();
			var length = 0;
			if ( both || list != 0 )
			{
				ref var place = ref (piece & 1) == 0 ? ref a : ref b;
				var top = Peek( source, (piece & 1) == 0 ? from + (int)(place >> 3) : stop - (int)(place >> 3), (piece & 1) != 0 ) << (int)(place & 7);
				length = (int)(top >> 1 >> 63 - n);
				place += n;
				piece++;
			}
			if ( list == 0 ) { if ( i != which.Count - 1 ) throw Corrupt(); break; }
			if ( list > count || length > lists[list - 1].Count || length > end - at ) throw Corrupt();
			var some = lists[list - 1];
			some.From.AsSpan( some.At, length ).CopyTo( to.AsSpan( at ) );
			lists[list - 1] = some with { At = some.At + length, Count = some.Count - length };
			at += length;
		}
		if ( at != end || Array.Exists( lists, x => x.Count != 0 ) ) throw Corrupt();
	}

	/// <summary>Runs of the same byte, with others in between. The commands are read from the end and the bytes from the start.</summary>
	void Runs( byte[] source, int from, int last, byte[] to, int at, int size, int free )
	{
		if ( last == from ) throw Corrupt();
		if ( last - from == 1 ) { to.AsSpan( at, size ).Fill( source[from] ); return; }
		if ( source[from] != 0 )
		{
			// The first part is packed itself
			var part = Read( source, ref from, last, scratch, free, scratch.Length - free, free, always: true );
			source.AsSpan( from, last - from ).CopyTo( scratch.AsSpan( free + part.Count ) );
			(source, from, last) = (scratch, free, free + part.Count + (last - from));
		}
		else from++;
		byte value = 0;
		var end = at + size;
		while ( from < last )
		{
			int command = source[last - 1], plain, same;
			if ( command == 1 ) { value = source[from++]; last--; continue; }
			if ( command is 0 or > 0x2F ) { (plain, same) = (~command & 15, command >> 4); last--; }
			else
			{
				last -= 2;
				var two = source[last] | source[last + 1] << 8;
				if ( command >= 0x10 ) (plain, same) = (two - 0x1000 & 0x3F, two - 0x1000 >> 6);
				else if ( command >= 9 ) (plain, same) = (0, (two - 0x8FF) * 128);
				else (plain, same) = ((two - 511) * 64, 0);
			}
			if ( plain > last - from || plain + same > end - at ) throw Corrupt();
			source.AsSpan( from, plain ).CopyTo( to.AsSpan( at ) );
			from += plain;
			at += plain;
			to.AsSpan( at, same ).Fill( value );
			at += same;
		}
		if ( from != last || at != end ) throw Corrupt();
	}

	#endregion

	#region Huffman

	void Huffman( byte[] source, int from, int last, byte[] to, int at, int size, bool halves )
	{
		var bits = new Bits( source, from, last );
		var only = ReadCodes( ref bits );
		if ( only >= 0 ) { to.AsSpan( at, size ).Fill( (byte)only ); return; }
		from = bits.Next;
		if ( !halves )
		{
			var middle = source[from] | source[from + 1] << 8;
			Three( source, from + 2, from + 2 + middle, last, to, at, size );
			return;
		}
		var second = from + 3 + (source[from] | source[from + 1] << 8 | source[from + 2] << 16);
		if ( second > last ) throw Corrupt();
		var half = size + 1 >> 1;
		Three( source, from + 5, from + 5 + (source[from + 3] | source[from + 4] << 8), second, to, at, half );
		Three( source, second + 2, second + 2 + (source[second] | source[second + 1] << 8), last, to, at + half, size - half );
	}

	/// <summary>Reads what each code stands for.</summary>
	/// <returns>The only symbol there is, or -1.</returns>
	int ReadCodes( ref Bits bits )
	{
		// By how many bits each code has, and then in the order they came
		Span<byte> symbols = stackalloc byte[12 * 256];
		Span<int> many = stackalloc int[12];
		many.Clear();
		if ( bits.Take( 1 ) == 0 )
		{
			if ( bits.Take( 1 ) == 0 )
			{
				// Only a few, each with its own number
				var count = bits.Take( 8 );
				if ( count == 0 ) throw Corrupt();
				if ( count == 1 ) return bits.Take( 8 );
				var width = bits.Take( 3 );
				if ( width > 4 ) throw Corrupt();
				for ( ; count > 0; count-- )
				{
					var symbol = (byte)bits.Take( 8 );
					var length = bits.Take( width ) + 1;
					if ( length > CodeBits ) throw Corrupt();
					symbols[length * 256 + many[length]++] = symbol;
				}
			}
			else
			{
				var low = bits.Take( 2 );
				var average = 32;
				var used = bits.Take( 1 ) != 0;
				for ( var symbol = 0; symbol < 256; )
				{
					if ( !used ) { symbol += bits.Gamma(); if ( symbol >= 256 ) break; }
					used = false;
					var run = bits.Gamma();
					if ( symbol + run > 256 || run < 1 ) throw Corrupt();
					for ( ; run > 0; run-- )
					{
						var zeros = BitOperations.LeadingZeroCount( bits.Top );
						if ( zeros > 20 >> low ) throw Corrupt();
						bits.Place += zeros + 1;
						var v = (zeros << low) + bits.Take( low );
						var length = (-(v & 1) ^ v >> 1) + (average + 2 >> 2);
						if ( length is < 1 or > CodeBits ) throw Corrupt();
						average = length + (3 * average + 2 >> 2);
						symbols[length * 256 + many[length]++] = (byte)symbol++;
					}
				}
			}
		}
		else
		{
			if ( bits.Take( 1 ) != 0 ) throw Corrupt();
			var low = bits.Take( 2 );
			var count = bits.Take( 8 ) + 1;
			var gaps = bits.Gaps( count );
			for ( var i = 0; i < count + gaps; i++ ) sizes[i] = (byte)Math.Min( bits.Zeros(), 255 );
			var running = 0x1E;
			for ( var i = 0; i < count; i++ )
			{
				var v = sizes[i] << low | bits.Take( low );
				v = -(v & 1) ^ v >> 1;
				var length = v + (running >> 2) + 1;
				if ( length is < 1 or > CodeBits ) throw Corrupt();
				sizes[i] = (byte)length;
				running += v;
			}
			int next = 0, extra = count, symbol = FirstOf( ref bits, gaps, ref extra );
			for ( var i = 0; i <= gaps >> 1; i++ )
			{
				var (run, space) = i < gaps >> 1 ? RunOf( ref bits, ref extra ) : (count - next, 0);
				if ( run < 1 || next + run > count || symbol + run > 256 ) throw Corrupt();
				for ( ; run > 0; run-- ) { var length = sizes[next++]; symbols[length * 256 + many[length]++] = (byte)symbol++; }
				symbol += space;
			}
		}
		// The codes go up with their lengths, but are read from the lowest bit
		var slot = 0;
		for ( var length = 1; length <= CodeBits; length++ )
			for ( var i = 0; i < many[length]; i++, slot += 1 << CodeBits - length )
			{
				if ( slot + (1 << CodeBits - length) > codes.Length ) throw Corrupt();
				var turned = 0;
				for ( var b = 0; b < CodeBits; b++ ) turned |= (slot >> b & 1) << CodeBits - 1 - b;
				var code = (ushort)(length << 8 | symbols[length * 256 + i]);
				for ( ; turned < codes.Length; turned += 1 << length ) codes[turned] = code;
			}
		return slot == codes.Length ? -1 : throw Corrupt();
	}

	/// <summary>The first symbol that's used at all.</summary>
	int FirstOf( ref Bits bits, int gaps, ref int extra )
	{
		if ( (gaps & 1) == 0 ) return 0;
		int n = sizes[extra++];
		return n < 8 ? bits.Take( n + 1 ) + (1 << n + 1) - 1 : throw Corrupt();
	}

	/// <summary>How many symbols follow each other, and how many aren't used after them.</summary>
	(int Run, int Space) RunOf( ref Bits bits, ref int extra )
	{
		int n = sizes[extra++], m = sizes[extra++];
		if ( n > 8 || m > 7 ) throw Corrupt();
		var run = bits.Take( n ) + (1 << n);
		return (run, bits.Take( m + 1 ) + (1 << m + 1) - 1);
	}

	/// <summary>Three streams of codes that take turns: from the start on, from the end backwards, and from the middle on.</summary>
	void Three( byte[] source, int from, int middle, int last, byte[] to, int at, int size )
	{
		if ( middle > last || from > middle ) throw Corrupt();
		int a = 0, b = 0, c = 0, end = at + size;
		var table = codes.AsSpan( 0, 1 << CodeBits );
		var output = to.AsSpan( 0, end );
		var input = source.AsSpan();
		// Five of each at a time, for as long as there are eight bytes to read for each
		while ( at + 15 <= end && from + (a >> 3) + 8 <= input.Length && middle + (c >> 3) + 8 <= input.Length && last - (b >> 3) - 8 >= 0 )
		{
			var x = BinaryPrimitives.ReadUInt64LittleEndian( input[(from + (a >> 3))..] ) >> (a & 7);
			var y = BinaryPrimitives.ReadUInt64BigEndian( input[(last - (b >> 3) - 8)..] ) >> (b & 7);
			var z = BinaryPrimitives.ReadUInt64LittleEndian( input[(middle + (c >> 3))..] ) >> (c & 7);
			var some = output.Slice( at, 15 );
			for ( var i = 0; i < 15; i += 3 )
			{
				int p = table[(int)(x & 0x7FF)], q = table[(int)(y & 0x7FF)], r = table[(int)(z & 0x7FF)];
				some[i + 2] = (byte)r;
				some[i + 1] = (byte)q;
				some[i] = (byte)p;
				p >>= 8; q >>= 8; r >>= 8;
				x >>= p; y >>= q; z >>= r;
				a += p; b += q; c += r;
			}
			at += 15;
		}
		for ( var turn = 0; at < end; at++, turn = turn == 2 ? 0 : turn + 1 )
		{
			ref var place = ref a;
			if ( turn == 1 ) place = ref b;
			else if ( turn == 2 ) place = ref c;
			var value = 0;
			for ( var i = 2; i >= 0; i-- )
			{
				var x = turn == 1 ? last - 1 - (place >> 3) - i : (turn == 0 ? from : middle) + (place >> 3) + i;
				value = value << 8 | (x >= 0 && x < input.Length ? input[x] : 0);
			}
			var code = table[value >> (place & 7) & 0x7FF];
			output[at] = (byte)code;
			place += code >> 8;
		}
		// Each has to end where the next one starts
		if ( from + (a + 7 >> 3) != middle || middle + (c + 7 >> 3) != last - (b + 7 >> 3) ) throw Corrupt();
	}

	#endregion

	#region States

	/// <summary>The other way of packing, where a symbol can take less than a bit: each state says which symbol it is and where to go next.</summary>
	void Tans( byte[] source, int from, int last, byte[] to, int at, int size )
	{
		if ( last - from < 8 || size < 5 ) throw Corrupt();
		var bits = new Bits( source, from, last );
		if ( bits.Take( 1 ) != 0 ) throw Corrupt();
		var log = bits.Take( 2 ) + 8;
		var total = 1 << log;
		ReadWeights( ref bits, log );
		from = bits.Next;

		// Those with a weight of one come last, and the others are dealt out over four parts
		var single = 0;
		foreach ( var w in weights ) if ( w == 1 ) single++;
		var others = total - single;
		Span<int> next = stackalloc int[4];
		next[0] = 0;
		for ( var i = 1; i < 4; i++ ) next[i] = next[i - 1] + (others >> 2) + ((others & 3) >= i ? 1 : 0);
		int alone = others, sum = 0;
		for ( var symbol = 0; symbol < 256; symbol++ )
		{
			var weight = weights[symbol];
			if ( weight == 0 ) continue;
			if ( weight == 1 ) { states[alone++] = new( 0, (byte)log, (byte)symbol ); continue; }
			var x = weight;
			for ( var part = 0; part < 4; part++ )
				for ( var n = weight + (sum - part - 1 & 3) >> 2; n > 0; n--, x++ )
				{
					var need = log - BitOperations.Log2( (uint)x );
					states[next[part]++] = new( (ushort)(x << need & total - 1), (byte)need, (byte)symbol );
				}
			sum += weight;
		}

		int a = 0, b = 0;
		ulong Forward( byte[] s ) => Load( s, from + (a >> 3), back: false ) >> (a & 7);
		ulong Backward( byte[] s ) => Load( s, last - (b >> 3), back: true ) >> (b & 7);
		static ulong Load( byte[] s, int place, bool back )
		{
			if ( back ? place >= 8 && place <= s.Length : place >= 0 && place + 8 <= s.Length ) return back ? BinaryPrimitives.ReadUInt64BigEndian( s.AsSpan( place - 8 ) ) : BinaryPrimitives.ReadUInt64LittleEndian( s.AsSpan( place ) );
			ulong value = 0;
			for ( var i = 7; i >= 0; i-- ) { var x = back ? place - 1 - i : place + i; value = value << 8 | (x >= 0 && x < s.Length ? s[x] : 0u); }
			return value;
		}
		Span<int> state = stackalloc int[5];
		ulong f = Forward( source ), g = Backward( source );
		state[0] = (int)f & total - 1;
		state[1] = (int)g & total - 1;
		state[2] = (int)(f >> log) & total - 1;
		state[3] = (int)(g >> log) & total - 1;
		state[4] = (int)(f >> log * 2) & total - 1;
		a = log * 3;
		b = log * 2;
		var end = at + size - 5;
		while ( at < end )
		{
			f = Forward( source );
			for ( var i = 0; i < 5 && at < end; i++ )
			{
				var s = states[state[i]];
				to[at++] = s.Symbol;
				state[i] = ((int)f & (1 << s.Bits) - 1) + s.Base;
				f >>= s.Bits;
				a += s.Bits;
			}
			if ( at >= end ) break;
			g = Backward( source );
			for ( var i = 0; i < 5 && at < end; i++ )
			{
				var s = states[state[i]];
				to[at++] = s.Symbol;
				state[i] = ((int)g & (1 << s.Bits) - 1) + s.Base;
				g >>= s.Bits;
				b += s.Bits;
			}
		}
		if ( from + (a + 7 >> 3) != last - (b + 7 >> 3) ) throw Corrupt();
		for ( var i = 0; i < 5; i++ ) to[end + i] = state[i] < 256 ? (byte)state[i] : throw Corrupt();
	}

	/// <summary>How many of the states each symbol gets.</summary>
	void ReadWeights( ref Bits bits, int log )
	{
		Array.Clear( weights );
		var left = 1 << log;
		if ( bits.Take( 1 ) != 0 )
		{
			var low = bits.Take( 3 );
			var count = bits.Take( 8 ) + 1;
			var gaps = bits.Gaps( count );
			for ( var i = 0; i < count + gaps; i++ ) sizes[i] = (byte)Math.Min( bits.Zeros(), 255 );
			var extra = count;
			Span<(int Symbol, int Run)> runs = stackalloc (int, int)[gaps / 2 + 1];
			int symbol = FirstOf( ref bits, gaps, ref extra ), used = 0;
			for ( var i = 0; i < runs.Length - 1; i++ )
			{
				var (run, space) = RunOf( ref bits, ref extra );
				runs[i] = (symbol, run);
				symbol += run + space;
				used += run;
			}
			if ( used >= count || symbol + count - used > 256 ) throw Corrupt();
			runs[^1] = (symbol, count - used);
			int average = 6, next = 0;
			foreach ( var (first, run) in runs )
				for ( var i = 0; i < run; i++ )
				{
					var n = sizes[next++] + low;
					if ( n > 15 ) throw Corrupt();
					var v = bits.Take( n ) + (1 << n) - (1 << low);
					int quarter = average >> 2, limit = 2 * quarter;
					if ( v <= limit ) v = quarter + (v >> 1 ^ -(v & 1));
					average += Math.Min( limit, v ) - quarter;
					weights[first + i] = v + 1;
					left -= v + 1;
				}
			if ( left != 0 ) throw Corrupt();
			return;
		}
		{
			var count = bits.Take( 3 ) + 1;
			var width = bits.Take( BitOperations.Log2( (uint)log ) + 1 );
			if ( width == 0 || width > log ) throw Corrupt();
			var weight = 0;
			for ( ; count > 0; count-- )
			{
				var symbol = bits.Take( 8 );
				weight += bits.Take( width );
				if ( weight == 0 || weights[symbol] != 0 ) throw Corrupt();
				weights[symbol] = weight;
				left -= weight;
			}
			var last = bits.Take( 8 );
			if ( weights[last] != 0 || left < weight || left <= 1 ) throw Corrupt();
			weights[last] = left;
		}
	}

	#endregion
}
