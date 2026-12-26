using System;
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
	const int Most = 48 << 20, Least = 4096;

	/// <summary>Ones that aren't being used, the last to come back at the end.</summary>
	static readonly List<byte[]> spare = [];
	static long held;

	/// <summary>How many bytes it's keeping for later.</summary>
	public static long Held { get { lock ( spare ) return held; } }

	/// <summary>At least this many bytes, holding whatever they last did.</summary>
	public static byte[] Rent( int size )
	{
		if ( size < Least ) return new byte[size];
		lock ( spare )
		{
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
		return new byte[Math.Max( size, (int)Math.Min( ((long)size + step - 1) / step * step, Array.MaxLength ) )];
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
