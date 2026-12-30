using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace RageMounts.Core.Audio;

/// <summary>
/// Unpacks Vorbis, which nearly all of Red Dead Redemption 2's sounds are packed with. This is the part of it that says how a sound
/// is packed: its books of codes, the curves its loudness follows and how what's left over is spread. Many sounds share one. s&amp;box
/// can do it too, but only while everything else waits.
/// </summary>
/// <remarks>Goes by Xiph's description of the format, which anyone may use.</remarks>
internal sealed class Vorbis
{
	/// <summary>A book of codes, each of which stands for a number or a few.</summary>
	sealed class Book
	{
		const int Quick = 10;
		public int Dimensions, Entries;
		/// <summary>What each code stands for, one after the other, or null if it's only a number.</summary>
		public float[] Values;
		/// <summary>By the next ten bits: which code and how long it is, or 0 if it's longer.</summary>
		readonly int[] quick = new int[1 << Quick];
		/// <summary>Longer codes, sorted, from the first bit down.</summary>
		uint[] codes = [];
		int[] which = [], lengths = [];

		public void Build( byte[] sizes )
		{
			// Codes are given out from the lowest, each as far left as there's room
			var free = new uint[33];
			var longer = new List<(uint Code, int Entry, int Length)>();
			var first = true;
			for ( var i = 0; i < sizes.Length; i++ )
			{
				int length = sizes[i];
				if ( length == 0 ) continue;
				uint code;
				if ( first )
				{
					first = false;
					code = 0;
					for ( var k = 1; k <= length; k++ ) free[k] = 1u << 32 - k;
				}
				else
				{
					var z = length;
					while ( z > 0 && free[z] == 0 ) z--;
					if ( z == 0 ) throw new RageFormatException( "Vorbis has a book with too many codes" );
					code = free[z];
					free[z] = 0;
					for ( var k = length; k > z; k-- ) free[k] = code + (1u << 32 - k);
				}
				if ( length <= Quick )
				{
					var back = Reverse( code );
					for ( var at = back; at < 1u << Quick; at += 1u << length ) quick[at] = i << 6 | length;
				}
				else longer.Add( (code, i, length) );
			}
			longer.Sort( ( a, b ) => a.Code.CompareTo( b.Code ) );
			(codes, which, lengths) = (new uint[longer.Count], new int[longer.Count], new int[longer.Count]);
			for ( var i = 0; i < codes.Length; i++ ) (codes[i], which[i], lengths[i]) = longer[i];
		}

		/// <returns>Minus one at the end of a packet.</returns>
		public int Next( ref Bits bits )
		{
			var some = bits.Peek();
			var found = quick[some & (1 << Quick) - 1];
			if ( found != 0 )
			{
				if ( !bits.Skip( found & 63 ) ) return -1;
				return found >> 6;
			}
			if ( codes.Length == 0 ) { bits.Skip( 32 ); return -1; }
			var code = Reverse( some );
			int low = 0, high = codes.Length;
			while ( high - low > 1 ) { var middle = low + high >> 1; if ( codes[middle] <= code ) low = middle; else high = middle; }
			return bits.Skip( lengths[low] ) ? which[low] : -1;
		}
	}

	static uint Reverse( uint v )
	{
		v = v >> 1 & 0x55555555 | (v & 0x55555555) << 1;
		v = v >> 2 & 0x33333333 | (v & 0x33333333) << 2;
		v = v >> 4 & 0x0F0F0F0F | (v & 0x0F0F0F0F) << 4;
		return BinaryPrimitives.ReverseEndianness( v );
	}

	/// <summary>Bits from the lowest up.</summary>
	ref struct Bits( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> data = data;
		ulong held;
		int count, at;
		public bool Ended;

		void Fill()
		{
			if ( at + 8 <= data.Length )
			{
				held |= BinaryPrimitives.ReadUInt64LittleEndian( data[at..] ) << count;
				var more = 63 - count >> 3;
				at += more;
				count += more * 8;
				return;
			}
			while ( count <= 56 && at < data.Length ) { held |= (ulong)data[at++] << count; count += 8; }
		}
		/// <summary>The next 32, with noughts after the end.</summary>
		public uint Peek() { if ( count < 32 ) Fill(); return (uint)held; }
		public bool Skip( int bits )
		{
			if ( bits > count ) { (Ended, count, held) = (true, 0, 0); return false; }
			held >>= bits;
			count -= bits;
			return true;
		}
		public uint Read( int bits )
		{
			if ( bits == 0 ) return 0;
			var some = Peek();
			if ( !Skip( bits ) ) return 0;
			return bits == 32 ? some : some & (1u << bits) - 1;
		}
		public bool Flag() => Read( 1 ) != 0;
	}

	sealed class Curve
	{
		public int[] Partitions, Sizes, Masters, Subs;
		public int[][] Books;
		public int Multiplier;
		public int[] Places, Order, Lower, Higher;
	}
	sealed class Residue { public int Type, From, To, Size, Classes, ClassBook; public int[][] Books; }
	sealed class Mapping { public int[] Magnitudes = [], Angles = [], Mux, Curves, Residues; }

	readonly Book[] books;
	readonly Curve[] curves;
	readonly Residue[] residues;
	readonly Mapping[] mappings;
	readonly (bool Long, int Mapping)[] modes;
	readonly Turn[] turns;
	readonly int channels;
	public int Rate { get; }

	static readonly Dictionary<ulong, Vorbis> known = [];

	/// <summary>Reads what comes before a sound: three pieces, each behind its length.</summary>
	public static Vorbis Open( ReadOnlySpan<byte> heads )
	{
		var mark = 14695981039346656037ul;
		foreach ( var b in heads ) mark = (mark ^ b) * 1099511628211;
		lock ( known ) if ( known.TryGetValue( mark, out var made ) ) return made;
		var at = 0;
		ReadOnlySpan<byte> Next( ReadOnlySpan<byte> from )
		{
			if ( at + 4 > from.Length ) throw new RageFormatException( "Vorbis has no beginning" );
			var size = BinaryPrimitives.ReadInt32LittleEndian( from[at..] );
			if ( size < 7 || size > from.Length - at - 4 ) throw new RageFormatException( "Vorbis has no beginning" );
			var piece = from.Slice( at + 4, size );
			at += 4 + size;
			return piece;
		}
		var first = Next( heads );
		Next( heads );
		var result = new Vorbis( first, Next( heads ) );
		lock ( known )
		{
			if ( known.Count > 64 ) known.Clear();
			known[mark] = result;
		}
		return result;
	}

	/// <summary>How many bits it takes to write a number.</summary>
	static int SizeOf( int v ) => v <= 0 ? 0 : 32 - BitOperations.LeadingZeroCount( (uint)v );

	static void Check( bool fine ) { if ( !fine ) throw new RageFormatException( "Vorbis is made in a way that isn't known" ); }

	Vorbis( ReadOnlySpan<byte> about, ReadOnlySpan<byte> setup )
	{
		Check( about.Length >= 30 && about[0] == 1 && setup[0] == 5 );
		channels = about[11];
		Rate = BinaryPrimitives.ReadInt32LittleEndian( about[12..] );
		int small = about[28] & 15, large = about[28] >> 4;
		Check( channels is > 0 and <= 8 && small >= 6 && large <= 13 && small <= large );
		turns = [new( 1 << small ), new( 1 << large )];

		var r = new Bits( setup[7..] );
		books = new Book[r.Read( 8 ) + 1];
		for ( var i = 0; i < books.Length; i++ ) books[i] = ReadBook( ref r );
		for ( var i = (int)r.Read( 6 ) + 1; i > 0; i-- ) r.Read( 16 );
		curves = new Curve[r.Read( 6 ) + 1];
		for ( var i = 0; i < curves.Length; i++ ) curves[i] = ReadCurve( ref r );
		residues = new Residue[r.Read( 6 ) + 1];
		for ( var i = 0; i < residues.Length; i++ ) residues[i] = ReadResidue( ref r );
		mappings = new Mapping[r.Read( 6 ) + 1];
		for ( var i = 0; i < mappings.Length; i++ ) mappings[i] = ReadMapping( ref r );
		modes = new (bool, int)[r.Read( 6 ) + 1];
		for ( var i = 0; i < modes.Length; i++ )
		{
			var isLong = r.Flag();
			r.Read( 32 );
			modes[i] = (isLong, (int)r.Read( 8 ));
			Check( modes[i].Mapping < mappings.Length );
		}
		Check( !r.Ended );
	}

	static Book ReadBook( ref Bits r )
	{
		Check( r.Read( 24 ) == 0x564342 );
		var book = new Book { Dimensions = (int)r.Read( 16 ), Entries = (int)r.Read( 24 ) };
		Check( book.Entries <= 1 << 16 && book.Dimensions is > 0 and <= 64 );
		var sizes = new byte[book.Entries];
		if ( r.Flag() )
		{
			var size = (int)r.Read( 5 ) + 1;
			for ( var i = 0; i < sizes.Length; size++ )
			{
				var many = (int)r.Read( SizeOf( sizes.Length - i ) );
				Check( size <= 32 && many <= sizes.Length - i && !r.Ended );
				sizes.AsSpan( i, many ).Fill( (byte)size );
				i += many;
			}
		}
		else
		{
			var some = r.Flag();
			for ( var i = 0; i < sizes.Length; i++ ) if ( !some || r.Flag() ) sizes[i] = (byte)(r.Read( 5 ) + 1);
		}
		Check( !r.Ended );
		book.Build( sizes );
		var type = r.Read( 4 );
		Check( type <= 2 );
		if ( type == 0 ) return book;

		static float Float( uint v ) => (float)Math.ScaleB( (v >> 31) != 0 ? -(double)(v & 0x1FFFFF) : v & 0x1FFFFF, (int)(v >> 21 & 0x3FF) - 788 );
		float lowest = Float( r.Read( 32 ) ), step = Float( r.Read( 32 ) );
		var bits = (int)r.Read( 4 ) + 1;
		var adds = r.Flag();
		int sides = 0;
		if ( type == 1 )
		{
			// As many as fit, if every place in a code has all of them
			long Power( int of ) { long all = 1; for ( var i = 0; i < book.Dimensions && all <= book.Entries; i++ ) all *= of; return all; }
			while ( Power( sides + 1 ) <= book.Entries ) sides++;
		}
		var steps = new uint[type == 1 ? sides : book.Entries * book.Dimensions];
		for ( var i = 0; i < steps.Length; i++ ) steps[i] = r.Read( bits );
		var values = new float[book.Entries * book.Dimensions];
		for ( var e = 0; e < book.Entries; e++ )
		{
			if ( sizes[e] == 0 ) continue;
			var last = 0f;
			var left = e;
			for ( var d = 0; d < book.Dimensions; d++ )
			{
				uint which;
				if ( type == 1 ) { which = steps[left % sides]; left /= sides; } else which = steps[e * book.Dimensions + d];
				var value = which * step + lowest + last;
				if ( adds ) last = value;
				values[e * book.Dimensions + d] = value;
			}
		}
		book.Values = values;
		return book;
	}

	Curve ReadCurve( ref Bits r )
	{
		// The other kind was only ever used by the first test versions
		Check( r.Read( 16 ) == 1 );
		var curve = new Curve { Partitions = new int[r.Read( 5 )] };
		var classes = 0;
		for ( var i = 0; i < curve.Partitions.Length; i++ ) classes = Math.Max( classes, (curve.Partitions[i] = (int)r.Read( 4 )) + 1 );
		(curve.Sizes, curve.Subs, curve.Masters, curve.Books) = (new int[classes], new int[classes], new int[classes], new int[classes][]);
		for ( var i = 0; i < classes; i++ )
		{
			curve.Sizes[i] = (int)r.Read( 3 ) + 1;
			curve.Subs[i] = (int)r.Read( 2 );
			if ( curve.Subs[i] > 0 ) Check( (curve.Masters[i] = (int)r.Read( 8 )) < books.Length );
			curve.Books[i] = new int[1 << curve.Subs[i]];
			for ( var k = 0; k < curve.Books[i].Length; k++ ) Check( (curve.Books[i][k] = (int)r.Read( 8 ) - 1) < books.Length );
		}
		curve.Multiplier = (int)r.Read( 2 ) + 1;
		var bits = (int)r.Read( 4 );
		var places = new List<int> { 0, 1 << bits };
		foreach ( var c in curve.Partitions ) for ( var k = 0; k < curve.Sizes[c]; k++ ) places.Add( (int)r.Read( bits ) );
		Check( places.Count <= 65 );
		curve.Places = [.. places];
		curve.Order = new int[places.Count];
		for ( var i = 0; i < places.Count; i++ ) curve.Order[i] = i;
		Array.Sort( curve.Order, ( a, b ) => places[a].CompareTo( places[b] ) );
		// Whichever of those before it are next to it on either side
		(curve.Lower, curve.Higher) = (new int[places.Count], new int[places.Count]);
		for ( var i = 2; i < places.Count; i++ )
		{
			int low = 0, high = 1;
			for ( var k = 0; k < i; k++ )
			{
				if ( places[k] < places[i] && places[k] > places[low] ) low = k;
				if ( places[k] > places[i] && places[k] < places[high] ) high = k;
			}
			(curve.Lower[i], curve.Higher[i]) = (low, high);
		}
		return curve;
	}

	Residue ReadResidue( ref Bits r )
	{
		var made = new Residue { Type = (int)r.Read( 16 ), From = (int)r.Read( 24 ), To = (int)r.Read( 24 ), Size = (int)r.Read( 24 ) + 1, Classes = (int)r.Read( 6 ) + 1, ClassBook = (int)r.Read( 8 ) };
		Check( made.Type <= 2 && made.ClassBook < books.Length );
		var passes = new int[made.Classes];
		for ( var i = 0; i < passes.Length; i++ ) { passes[i] = (int)r.Read( 3 ); if ( r.Flag() ) passes[i] |= (int)r.Read( 5 ) << 3; }
		made.Books = new int[8][];
		for ( var p = 0; p < 8; p++ ) { made.Books[p] = new int[made.Classes]; made.Books[p].AsSpan().Fill( -1 ); }
		for ( var i = 0; i < passes.Length; i++ )
			for ( var p = 0; p < 8; p++ )
				if ( (passes[i] >> p & 1) != 0 ) Check( (made.Books[p][i] = (int)r.Read( 8 )) < books.Length && books[made.Books[p][i]].Values is not null );
		return made;
	}

	Mapping ReadMapping( ref Bits r )
	{
		Check( r.Read( 16 ) == 0 );
		var submaps = r.Flag() ? (int)r.Read( 4 ) + 1 : 1;
		var made = new Mapping { Mux = new int[channels], Curves = new int[submaps], Residues = new int[submaps] };
		if ( r.Flag() )
		{
			var steps = (int)r.Read( 8 ) + 1;
			(made.Magnitudes, made.Angles) = (new int[steps], new int[steps]);
			var bits = SizeOf( channels - 1 );
			for ( var i = 0; i < steps; i++ ) Check( (made.Magnitudes[i] = (int)r.Read( bits )) < channels && (made.Angles[i] = (int)r.Read( bits )) < channels );
		}
		r.Read( 2 );
		if ( submaps > 1 ) for ( var i = 0; i < channels; i++ ) Check( (made.Mux[i] = (int)r.Read( 4 )) < submaps );
		for ( var i = 0; i < submaps; i++ ) { r.Read( 8 ); Check( (made.Curves[i] = (int)r.Read( 8 )) < curves.Length && (made.Residues[i] = (int)r.Read( 8 )) < residues.Length ); }
		return made;
	}

	/// <summary>Where one sound is up to. Each packet adds the end of the one before it.</summary>
	public sealed class Run
	{
		readonly Vorbis from;
		readonly float[][] now, last;
		readonly bool[] silent;
		readonly int[] heights = new int[65];
		readonly bool[] used = new bool[65];
		readonly byte[] classes;
		readonly float[] room;
		int before;

		public Run( Vorbis from )
		{
			this.from = from;
			var most = from.turns[1].Size;
			(now, last, silent) = (new float[from.channels][], new float[from.channels][], new bool[from.channels]);
			for ( var i = 0; i < now.Length; i++ ) (now[i], last[i]) = (new float[most], new float[most / 2]);
			classes = new byte[most * from.channels];
			room = new float[most / 2];
		}

		/// <summary>Unpacks a packet.</summary>
		/// <param name="into">Its first channel, which has to have room for half of the longest packet.</param>
		/// <returns>How many samples there are now.</returns>
		public int Next( ReadOnlySpan<byte> packet, Span<float> into )
		{
			var r = new Bits( packet );
			if ( r.Flag() ) return 0;
			var which = (int)r.Read( SizeOf( from.modes.Length - 1 ) );
			if ( r.Ended || which >= from.modes.Length ) return 0;
			var mode = from.modes[which];
			if ( mode.Long ) r.Read( 2 );
			var turn = from.turns[mode.Long ? 1 : 0];
			var map = from.mappings[mode.Mapping];
			var half = turn.Size / 2;

			for ( var c = 0; c < now.Length; c++ )
			{
				now[c].AsSpan( 0, turn.Size ).Clear();
				silent[c] = !from.ReadHeights( from.curves[map.Curves[map.Mux[c]]], ref r, heights, used );
				// What's left over goes on top, so this waits in the second half until that's there
				if ( !silent[c] ) from.Draw( from.curves[map.Curves[map.Mux[c]]], heights, used, now[c].AsSpan( half, half ) );
			}
			for ( var s = 0; s < map.Curves.Length; s++ ) from.Spread( from.residues[map.Residues[s]], ref r, map, s, now, silent, half, classes );
			for ( var i = map.Magnitudes.Length - 1; i >= 0; i-- )
			{
				var (m, a) = (now[map.Magnitudes[i]], now[map.Angles[i]]);
				for ( var k = 0; k < half; k++ )
				{
					var (x, y) = (m[k], a[k]);
					(m[k], a[k]) = x > 0 ? y > 0 ? (x, x - y) : (x + y, x) : y > 0 ? (x, x + y) : (x - y, x);
				}
			}

			var made = before == 0 ? 0 : before / 4 + turn.Size / 4;
			for ( var c = 0; c < now.Length; c++ )
			{
				var data = now[c];
				for ( var k = 0; k < half; k++ ) data[k] *= data[half + k];
				turn.Back( data, room );
				// Only the first is asked for, but the others cost next to nothing to keep right
				if ( before > 0 && c == 0 ) Join( last[c], data, turn.Size, into );
				Array.Copy( data, half, last[c], 0, half );
			}
			before = turn.Size;
			return made;
		}

		/// <summary>The end of the last packet fades out while the start of this one fades in, over as long as the shorter of them has.</summary>
		void Join( float[] old, float[] data, int size, Span<float> into )
		{
			int a = before / 2, b = size / 2, shared = Math.Min( a, b );
			var window = from.turns[shared == from.turns[0].Size / 2 ? 0 : 1].Window;
			// Both are centred on the same moment: the middle of the old one's second half is that of the new one's first
			int skipOld = a / 2 - shared / 2, skipNew = b / 2 - shared / 2;
			var total = a / 2 + b / 2;
			var start = a / 2 - shared / 2;
			for ( var i = 0; i < start; i++ ) into[i] = old[i];
			for ( var i = 0; i < shared; i++ ) into[start + i] = old[skipOld + i] * window[shared - 1 - i] + data[skipNew + i] * window[i];
			for ( var i = start + shared; i < total; i++ ) into[i] = data[skipNew + i - start];
		}
	}

	static readonly int[] Ranges = [256, 128, 86, 64];

	/// <summary>How high the curve is at each of its places.</summary>
	/// <returns>False if there's nothing in this packet.</returns>
	bool ReadHeights( Curve curve, ref Bits r, int[] heights, bool[] used )
	{
		if ( !r.Flag() ) return false;
		var range = Ranges[curve.Multiplier - 1];
		var bits = SizeOf( range - 1 );
		(heights[0], heights[1]) = ((int)r.Read( bits ), (int)r.Read( bits ));
		var at = 2;
		foreach ( var c in curve.Partitions )
		{
			int subs = curve.Subs[c], which = subs > 0 ? books[curve.Masters[c]].Next( ref r ) : 0;
			if ( which < 0 ) return false;
			for ( var k = 0; k < curve.Sizes[c]; k++, which >>= subs )
			{
				var book = curve.Books[c][which & (1 << subs) - 1];
				heights[at++] = book < 0 ? 0 : books[book].Next( ref r );
			}
		}
		if ( r.Ended ) return false;
		used[0] = used[1] = true;
		for ( var i = 2; i < curve.Places.Length; i++ )
		{
			var (low, high) = (curve.Lower[i], curve.Higher[i]);
			var guess = Between( curve.Places[low], heights[low], curve.Places[high], heights[high], curve.Places[i] );
			int above = range - guess, below = guess, room = Math.Min( above, below ) * 2, given = heights[i];
			if ( given == 0 ) { used[i] = false; heights[i] = guess; continue; }
			used[low] = used[high] = used[i] = true;
			var made = given >= room ? above > below ? given - below + guess : guess - given + above - 1 : (given & 1) != 0 ? guess - (given + 1) / 2 : guess + given / 2;
			heights[i] = Math.Clamp( made, 0, range - 1 );
		}
		return true;
	}

	static int Between( int x0, int y0, int x1, int y1, int x )
	{
		int up = y1 - y0, across = x1 - x0, off = Math.Abs( up ) * (x - x0) / across;
		return up < 0 ? y0 - off : y0 + off;
	}

	static readonly float[] Loud = MakeLoud();
	static float[] MakeLoud()
	{
		// 256 steps of a bit over half a decibel
		var made = new float[256];
		for ( var i = 0; i < made.Length; i++ ) made[i] = (float)Math.Exp( (i - 255) * (140.0 / 256 / 20 * Math.Log( 10 )) );
		return made;
	}

	/// <summary>Straight lines between those of its places that are used.</summary>
	void Draw( Curve curve, int[] heights, bool[] used, Span<float> into )
	{
		int x0 = 0, y0 = heights[curve.Order[0]] * curve.Multiplier;
		for ( var i = 1; i < curve.Order.Length; i++ )
		{
			var place = curve.Order[i];
			if ( !used[place] ) continue;
			int x1 = curve.Places[place], y1 = heights[place] * curve.Multiplier;
			// Like a plotter does: a whole step each time, and one more whenever enough has added up
			int up = y1 - y0, across = x1 - x0, whole = up / across, rest = Math.Abs( up ) - Math.Abs( whole ) * across, more = up < 0 ? whole - 1 : whole + 1, y = y0, sum = 0;
			for ( var x = x0; x < Math.Min( x1, into.Length ); x++ )
			{
				into[x] = Loud[y & 255];
				sum += rest;
				if ( sum >= across ) { sum -= across; y += more; } else y += whole;
			}
			(x0, y0) = (x1, y1);
		}
		if ( x0 < into.Length ) into[x0..].Fill( Loud[y0 & 255] );
	}

	/// <summary>Everything the curve doesn't say, in groups that each go by a book of their own, in up to eight rounds.</summary>
	void Spread( Residue residue, ref Bits r, Mapping map, int submap, float[][] into, bool[] silent, int half, byte[] classes )
	{
		Span<int> own = stackalloc int[8];
		var count = 0;
		var any = false;
		for ( var c = 0; c < channels; c++ ) if ( map.Mux[c] == submap ) { own[count++] = c; any |= !silent[c] || Coupled( map, c, silent ); }
		if ( count == 0 || !any ) return;
		// In the last kind all channels are one, with their numbers taking turns
		var together = residue.Type == 2;
		var rows = together ? 1 : count;
		int length = together ? half * count : half, from = Math.Min( residue.From, length ), to = Math.Min( residue.To, length );
		var parts = (to - from) / residue.Size;
		if ( parts <= 0 ) return;
		var book = books[residue.ClassBook];
		for ( var pass = 0; pass < 8; pass++ )
			for ( var part = 0; part < parts; )
			{
				if ( pass == 0 )
					for ( var c = 0; c < rows; c++ )
					{
						if ( !together && silent[own[c]] && !Coupled( map, own[c], silent ) ) continue;
						var some = book.Next( ref r );
						if ( some < 0 ) return;
						for ( var k = book.Dimensions - 1; k >= 0; k-- ) { if ( part + k < parts ) classes[c * parts + part + k] = (byte)(some % residue.Classes); some /= residue.Classes; }
					}
				for ( var k = 0; k < book.Dimensions && part < parts; k++, part++ )
					for ( var c = 0; c < rows; c++ )
					{
						if ( !together && silent[own[c]] && !Coupled( map, own[c], silent ) ) continue;
						var which = residue.Books[pass][classes[c * parts + part]];
						if ( which < 0 ) continue;
						var codes = books[which];
						var at = from + part * residue.Size;
						if ( together && count > 1 )
						{
							for ( var n = 0; n < residue.Size; )
							{
								var code = codes.Next( ref r );
								if ( code < 0 ) return;
								for ( var d = 0; d < codes.Dimensions && n < residue.Size; d++, n++ ) into[own[(at + n) % count]][(at + n) / count] += codes.Values[code * codes.Dimensions + d];
							}
							continue;
						}
						var row = into[own[c]].AsSpan( at, residue.Size );
						if ( residue.Type == 0 )
						{
							var step = residue.Size / codes.Dimensions;
							for ( var n = 0; n < step; n++ )
							{
								var code = codes.Next( ref r );
								if ( code < 0 ) return;
								for ( var d = 0; d < codes.Dimensions; d++ ) row[n + d * step] += codes.Values[code * codes.Dimensions + d];
							}
							continue;
						}
						for ( var n = 0; n < row.Length; )
						{
							var code = codes.Next( ref r );
							if ( code < 0 ) return;
							var values = codes.Values.AsSpan( code * codes.Dimensions, codes.Dimensions );
							for ( var d = 0; d < values.Length && n < row.Length; d++ ) row[n++] += values[d];
						}
					}
			}
	}

	/// <summary>Whether a channel that has nothing itself goes with one that does.</summary>
	static bool Coupled( Mapping map, int channel, bool[] silent )
	{
		for ( var i = 0; i < map.Magnitudes.Length; i++ )
			if ( (map.Magnitudes[i] == channel || map.Angles[i] == channel) && !(silent[map.Magnitudes[i]] && silent[map.Angles[i]]) ) return true;
		return false;
	}

	/// <summary>Turns how much there is of each pitch into a sound, for one length of packet.</summary>
	sealed class Turn
	{
		public readonly int Size;
		public readonly float[] Window;
		readonly float[] cos, sin, waveCos, waveSin;
		readonly int[] swap;

		public Turn( int size )
		{
			Size = size;
			int half = size / 2, points = size / 4;
			Window = new float[half];
			for ( var i = 0; i < half; i++ ) { var s = Math.Sin( Math.PI * (i + 0.5) / size ); Window[i] = (float)Math.Sin( Math.PI / 2 * s * s ); }
			(cos, sin, waveCos, waveSin, swap) = (new float[points], new float[points], new float[points / 2], new float[points / 2], new int[points]);
			for ( var i = 0; i < points; i++ ) { var a = 2 * Math.PI * (i + 0.125) / size; (cos[i], sin[i]) = ((float)-Math.Cos( a ), (float)-Math.Sin( a )); }
			for ( var i = 0; i < points / 2; i++ ) { var a = 2 * Math.PI * i / points; (waveCos[i], waveSin[i]) = ((float)Math.Cos( a ), (float)Math.Sin( a )); }
			var bits = BitOperations.Log2( (uint)points );
			for ( var i = 0; i < points; i++ ) swap[i] = (int)(Reverse( (uint)i ) >> 32 - bits);
		}

		/// <param name="data">The first half has the pitches. Afterwards all of it is the sound.</param>
		/// <param name="room">Half as many again, to work in.</param>
		public void Back( float[] data, float[] room )
		{
			int half = Size / 2, points = Size / 4, eighth = Size / 8;
			Span<float> x = room.AsSpan( 0, points ), y = room.AsSpan( points, points );
			for ( var k = 0; k < points; k++ )
			{
				float a = data[half - 1 - 2 * k], b = data[2 * k], c = cos[k], s = sin[k];
				var to = swap[k];
				x[to] = a * c - b * s;
				y[to] = a * s + b * c;
			}
			for ( int size = 2, step = points / 2; size <= points; size *= 2, step /= 2 )
			{
				var side = size / 2;
				for ( var from = 0; from < points; from += size )
				{
					Span<float> ax = x.Slice( from, side ), ay = y.Slice( from, side ), bx = x.Slice( from + side, side ), by = y.Slice( from + side, side );
					for ( var k = 0; k < side; k++ )
					{
						float c = waveCos[k * step], s = waveSin[k * step], u = bx[k] * c - by[k] * s, v = bx[k] * s + by[k] * c;
						(bx[k], by[k]) = (ax[k] - u, ay[k] - v);
						(ax[k], ay[k]) = (ax[k] + u, ay[k] + v);
					}
				}
			}
			for ( var k = 0; k < eighth; k++ )
			{
				int a = eighth - k - 1, b = eighth + k;
				float r0 = y[a] * sin[a] - x[a] * cos[a], i1 = y[a] * cos[a] + x[a] * sin[a], r1 = y[b] * sin[b] - x[b] * cos[b], i0 = y[b] * cos[b] + x[b] * sin[b];
				(x[a], y[a], x[b], y[b]) = (r0, i0, r1, i1);
			}
			// That's the middle half, and the rest mirrors it
			for ( var k = 0; k < points; k++ ) (data[points + 2 * k], data[points + 2 * k + 1]) = (-x[k], -y[k]);
			for ( var k = 0; k < points; k++ ) (data[k], data[Size - 1 - k]) = (-data[half - 1 - k], data[half + k]);
		}
	}
}
