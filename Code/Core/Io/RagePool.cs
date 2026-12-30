using System;
using System.Collections;
using System.Collections.Generic;

namespace RageMounts.Core.Io;

/// <summary>
/// Blocks of memory that get used again. A map opens hundreds of files a minute, and asking for new memory for each means
/// the game's memory keeps growing until something stops to tidy it up. On a PC with little to spare that ends in a crash.
/// It never keeps more than <see cref="Most"/>, as blocks nobody's using are a waste too.
/// </summary>
internal static class RagePool
{
	/// <summary>Bytes to keep at most, and the smallest block worth keeping.</summary>
	const int Most = 64 << 20, Least = 4096;

	/// <summary>Ones that aren't being used, the last to come back at the end.</summary>
	static readonly List<byte[]> spare = [];
	static long held;

	/// <summary>How often anything was asked for.</summary>
	public static int Times { get; private set; }

	/// <summary>How many bytes of new memory it had to ask for.</summary>
	public static long Made { get; private set; }

	/// <summary>How many bytes it's keeping for later.</summary>
	public static long Held { get { lock ( spare ) return held; } }

	/// <summary>At least this many bytes, holding whatever they last did.</summary>
	public static byte[] Rent( int size )
	{
		if ( size < Least ) return new byte[size];
		lock ( spare )
		{
			Times++;
			// The one that fits best, unless that would waste more than half of it
			var best = -1;
			for ( var i = spare.Count - 1; i >= 0; i-- )
				if ( spare[i].Length >= size && spare[i].Length / 2 <= size && (best < 0 || spare[i].Length < spare[best].Length) ) best = i;
			if ( best >= 0 )
			{
				var found = spare[best];
				spare.RemoveAt( best );
				held -= found.Length;
				return found;
			}
		}
		// In a few sizes, so it's more likely to fit something else later
		var step = Math.Max( Least, (int)(System.Numerics.BitOperations.RoundUpToPowerOf2( (uint)size ) / 8) );
		var length = Math.Max( size, (int)Math.Min( ((long)size + step - 1) / step * step, Array.MaxLength ) );
		lock ( spare ) Made += length;
		return new byte[length];
	}

	/// <summary>Gives a block back. Nothing may use it after this.</summary>
	public static void Return( byte[] block )
	{
		if ( block is null || block.Length < Least || block.Length > Most / 2 ) return;
		lock ( spare )
		{
			spare.Add( block );
			held += block.Length;
			while ( held > Most ) { held -= spare[0].Length; spare.RemoveAt( 0 ); }
		}
	}

	/// <summary>Lets go of all of them.</summary>
	public static void Clear() { lock ( spare ) { spare.Clear(); held = 0; } }
}

/// <summary>
/// A list of a fixed length, which can be in a block that gets used again. A map reads tens of thousands of corners a second,
/// and most of them are only needed until they're in the shape s&amp;box wants.
/// </summary>
internal sealed class Run<T> : IEnumerable<T> where T : struct
{
	/// <summary>Things to keep blocks for at most, and the shortest worth keeping.</summary>
	const int Most = 400_000, Least = 64;
	static readonly List<T[]> spare = [];
	static int held;
	public static readonly Run<T> Empty = new( [], 0 );

	T[] block;
	public int Length { get; private set; }

	Run( T[] block, int length ) => (this.block, Length) = (block, length);
	public static implicit operator Run<T>( T[] all ) => new( all, all.Length );

	/// <summary>Room for so many, all of them empty.</summary>
	public static Run<T> Rent( int length )
	{
		if ( length < Least ) return new( new T[length], length );
		lock ( spare )
		{
			var best = -1;
			for ( var i = 0; i < spare.Count; i++ )
				if ( spare[i].Length >= length && spare[i].Length / 3 <= length && (best < 0 || spare[i].Length < spare[best].Length) ) best = i;
			if ( best >= 0 )
			{
				var found = spare[best];
				spare.RemoveAt( best );
				held -= found.Length;
				Array.Clear( found, 0, length );
				return new( found, length );
			}
		}
		return new( new T[length + length / 4], length );
	}

	/// <summary>Gives the block back. Nothing may look at it after this, and doing it twice does nothing.</summary>
	public void Return()
	{
		T[] mine;
		lock ( this ) (mine, block, Length) = (block, [], 0);
		if ( mine.Length < Least || mine.Length > Most / 3 ) return;
		lock ( spare )
		{
			spare.Add( mine );
			held += mine.Length;
			while ( held > Most ) { held -= spare[0].Length; spare.RemoveAt( 0 ); }
		}
	}

	/// <summary>Leaves out all but the first so many.</summary>
	public Run<T> Cut( int length ) { Length = Math.Min( length, Length ); return this; }

	public ref T this[int i] { get { if ( (uint)i >= (uint)Length ) throw new IndexOutOfRangeException(); return ref block[i]; } }
	public Span<T> AsSpan() => block.AsSpan( 0, Length );
	public T[] ToArray() => AsSpan().ToArray();
	public IEnumerator<T> GetEnumerator() { for ( var i = 0; i < Length; i++ ) yield return block[i]; }
	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
