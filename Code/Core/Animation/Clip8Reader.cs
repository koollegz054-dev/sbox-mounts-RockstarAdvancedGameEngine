using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>
/// Reads Red Dead Redemption 2's animations (.ycd). They're GTA V's with everything further apart: the animations are in lists of
/// their own inside the file, and a clip plays a few of them one after another. Those of cutscenes are in files beside it (.yad),
/// one for each part of the scene, so only the part that's playing has to be there.
/// </summary>
internal static class Clip8Reader
{
	/// <summary>The files beside it that some of its animations are in, by the hash of their names.</summary>
	public static List<uint> Beside( RageResource r )
	{
		var result = new List<uint>();
		var list = r.U32( r.Root + 0x70, "animations" );
		int count = r.U16( r.Root + 0x78, "animations" );
		for ( uint i = 0; list != 0 && i < count; i++ )
			if ( r.U32( list + i * 16, "animations" ) == 0 && r.U32( list + i * 16 + 8, "animations" ) is var name and not 0 ) result.Add( name );
		return result;
	}

	/// <summary>What each clip is called, by hash, and which animations it plays one after another, by the hashes of those. Reads none of them.</summary>
	public static Dictionary<uint, (string Name, (uint Animation, float Start)[] Plays)> Names( RageResource r )
	{
		var result = new Dictionary<uint, (string, (uint, float)[])>();
		foreach ( var (hash, clip) in Clip7Reader.Entries( r, r.Root + 0x48, r.Root + 0x50, "clip" ) )
		{
			var name = r.U32( clip + 0x28, "clip name" ) is var text and not 0 ? Clip7Reader.CleanName( r.String( text ) ) : $"0x{hash:x8}";
			result[hash] = (name, r.U32( clip + 0x20, "clip type" ) == 1 ? [(r.U32( clip + 0x70, "clip animation" ), 0)] : [.. Parts( r, clip ).Select( x => (r.U32( x.At + 8, "clip animation" ), x.Start) )]);
		}
		return result;
	}

	/// <summary>What a clip plays one after another: where each is described, when it starts and how long it takes. Long ones are kept in stretches of 16 seconds.</summary>
	static List<(uint At, float Start, float Length)> Parts( RageResource r, uint clip )
	{
		var result = new List<(uint, float, float)>();
		var list = r.U32( clip + 0x68, "clip animations" );
		int count = r.U16( clip + 0x70, "clip animations" );
		var start = 0f;
		for ( uint i = 0; list != 0 && i < count; i++ )
		{
			if ( r.U32( list + i * 24, "clip animation" ) is not (var layers and not 0) || r.U16( list + i * 24 + 8, "clip animation" ) == 0 ) continue;
			var length = r.F32( list + i * 24 + 16, "clip length" );
			result.Add( (layers, start, length) );
			if ( float.IsFinite( length ) ) start += Math.Max( 0, length );
		}
		return result;
	}

	/// <summary>Whether a bundle has anything of a dictionary. Everything in one is called what it would be otherwise, with the name of its dictionary for a folder.</summary>
	public static bool Holds( RageResource r, string dictionary )
	{
		foreach ( var (_, clip) in Clip7Reader.Entries( r, r.Root + 0x48, r.Root + 0x50, "clip" ) )
			if ( r.U32( clip + 0x28, "clip name" ) is var text and not 0 && IsIn( r.String( text ), dictionary ) ) return true;
		return false;
	}
	static bool IsIn( string clip, string dictionary ) => clip is not null && clip.LastIndexOf( '/' ) is var end && end >= dictionary.Length && clip.AsSpan( end - dictionary.Length, dictionary.Length ).Equals( dictionary, StringComparison.OrdinalIgnoreCase )
		&& (end == dictionary.Length || clip[end - dictionary.Length - 1] == '/');

	/// <summary>Which animations a file beside a clip dictionary (.yad) has, by hash.</summary>
	public static uint[] Has( RageResource r ) => [.. Clip7Reader.Entries( r, r.Root + 0x48, r.Root + 0x50, "animation" ).Select( x => x.Hash )];

	/// <summary>The animations in a file beside a clip dictionary (.yad), by hash.</summary>
	/// <param name="wanted">Which to read. The rest are skipped.</param>
	public static Dictionary<uint, RageClip> ReadAnimations( RageResource r, Action<string> report = null, Func<uint, bool> wanted = null )
	{
		var result = new Dictionary<uint, RageClip>();
		foreach ( var (hash, p) in Clip7Reader.Entries( r, r.Root + 0x48, r.Root + 0x50, "animation" ) )
			if ( wanted is null || wanted( hash ) ) try { result[hash] = Read( r, p ); }
			catch ( RageFormatException e ) { report?.Invoke( $"animation 0x{hash:x8}: {e.Message}" ); }
		return result;
	}

	/// <param name="wanted">Which to read, by name. The rest are skipped.</param>
	/// <param name="beside">Finds an animation that's in a file beside it, by hash.</param>
	/// <param name="inside">Which of the dictionaries in it to read, by name, if it's a bundle of them.</param>
	/// <param name="later">Told of every stretch that isn't there yet, with the hash of its animation and what makes it from that.</param>
	public static List<RageClip> ReadDictionary( RageResource r, Action<string> report = null, Func<string, bool> wanted = null, Func<uint, RageClip> beside = null, Action<uint, Action<RageClip>> later = null, string inside = null )
	{
		var result = new List<RageClip>();
		var read = new Dictionary<uint, RageClip>();
		RageClip Animation( uint p )
		{
			if ( p == 0 ) return null;
			if ( read.TryGetValue( p, out var known ) ) return known;
			try { return read[p] = Read( r, p ); }
			catch ( RageFormatException e ) { report?.Invoke( $"animation at 0x{p:x8}: {e.Message}" ); return read[p] = null; }
		}

		foreach ( var (hash, clip) in Clip7Reader.Entries( r, r.Root + 0x48, r.Root + 0x50, "clip" ) )
		{
			var called = r.U32( clip + 0x28, "clip name" ) is var text and not 0 ? r.String( text ) : null;
			if ( inside is not null && !IsIn( called, inside ) ) continue;
			var name = called is null ? $"0x{hash:x8}" : Clip7Reader.CleanName( called );
			if ( wanted is not null && !wanted( name ) ) continue;
			RageClip Part( uint at ) => (r.U32( at, "clip animation" ) is var own and not 0 ? Animation( own ) : beside?.Invoke( r.U32( at + 8, "clip animation" ) ))?.Named( name, hash, r.F32( at + 0x28, "clip start" ), r.F32( at + 0x2C, "clip end" ) );
			RageClip made = null;
			if ( r.U32( clip + 0x20, "clip type" ) == 1 ) made = Part( clip + 0x68 );
			else if ( Parts( r, clip ) is { Count: > 0 } parts && Part( parts[0].At ) is { } first )
			{
				made = first;
				if ( parts.Count > 1 )
				{
					var stretches = parts.Select( x => new RageClip.Stretch( x.Start, x.Length ) ).ToArray();
					stretches[0].Clip = first;
					for ( var i = 1; i < parts.Count; i++ )
					{
						var (stretch, at) = (stretches[i], parts[i].At);
						if ( Part( at ) is { } there ) { stretch.Clip = there; continue; }
						float start = r.F32( at + 0x28, "clip start" ), end = r.F32( at + 0x2C, "clip end" );
						later?.Invoke( r.U32( at + 8, "clip animation" ), x => stretch.Clip = x.Named( name, hash, start, end ) );
					}
					made = RageClip.Lasting( name, hash, stretches );
				}
			}
			if ( made is null ) continue;
			made.Loose = true;
			// What happens in it is said in shares of the whole
			try { if ( r.U32( clip + 0x40, "clip marks" ) is var marks and not 0 ) made.Saying( Clip7Reader.Cues( r, r.Array64( marks + 0x18, "clip marks" ), made.Duration, true ) ); }
			catch ( RageFormatException e ) { report?.Invoke( $"marks in '{name}': {e.Message}" ); }
			result.Add( made );
		}
		return result;
	}

	static RageClip Read( RageResource r, uint p )
	{
		int frames = r.U16( p + 0x24, "frame count" ), limit = r.U16( p + 0x26, "frames per part" );
		return Clip7Reader.Made( r, frames, limit, r.F32( p + 0x28, "duration" ), p + 0x50, p + 0x60, true );
	}

	const int Chunk = 64;

	/// <summary>
	/// Numbers that are kept as how much their change changes, like GTA V's, but four frames at a time. Every 64 frames start from a
	/// number of their own. After those comes how many bits the next four frames each take: as many noughts, then a one. The frames
	/// themselves are in blocks of 128 bits, which the four have a quarter of each, and go on in the next block. Small numbers stay small
	/// whichever way they go, as every other one is negative.
	/// </summary>
	internal static float[] Packed( byte[] data, ref int at, int frames )
	{
		var head = Clip7Reader.Take( data, at, 16 );
		int words = BinaryPrimitives.ReadInt32LittleEndian( head ), sizes = BinaryPrimitives.ReadInt32LittleEndian( head[4..] );
		float scale = BinaryPrimitives.ReadSingleLittleEndian( head[8..] ), offset = BinaryPrimitives.ReadSingleLittleEndian( head[12..] );
		int placeBits = sizes & 0xFF, startBits = sizes >> 8 & 0xFF, blocks = sizes >> 16 & 0xFF;
		if ( words < 4 || placeBits > 32 || startBits > 32 ) throw new RageFormatException( "animation channel is invalid" );
		var all = Clip7Reader.Take( data, at, checked( words * 4 ) );
		at += words * 4;

		int groups = (frames + 2) / 4, chunks = Math.Max( 1, (frames + Chunk - 1) / Chunk );
		long starts = 16 * 8L + (long)chunks * placeBits, bit = starts + (long)chunks * startBits;
		// How many bits each group takes, by counting noughts
		Span<byte> widths = groups <= 512 ? stackalloc byte[groups] : new byte[groups];
		for ( var g = 0; g < groups; )
		{
			var some = Clip7Reader.Bits( all, bit, 32 );
			if ( some == 0 ) throw new RageFormatException( "animation channel ends early" );
			var used = 0;
			for ( ; some != 0 && g < groups; g++ )
			{
				var noughts = BitOperations.TrailingZeroCount( some );
				widths[g] = (byte)noughts;
				used += noughts + 1;
				some = noughts == 31 ? 0 : some >> noughts + 1;
			}
			bit += used;
		}

		// The blocks are at the end
		var first = all.Length - blocks * 16;
		if ( first < 16 ) throw new RageFormatException( "animation channel ends early" );
		var values = all[first..];
		var result = new float[frames];
		int place = 0, value = 0, slope = 0;
		for ( var g = 0; g < groups || g == 0; g++ )
		{
			if ( g % (Chunk / 4) == 0 ) { value = (int)Clip7Reader.Bits( all, starts + (long)(g / (Chunk / 4)) * startBits, startBits ); slope = 0; }
			var frame = g * 4;
			if ( frame >= frames ) break;
			result[frame] = value * scale + offset;
			var width = g < groups ? widths[g] : 0;
			int from = (place >> 5) * 16, shift = place & 31;
			place += width;
			if ( width > 0 && (place + 31 >> 5) * 16 > values.Length ) throw new RageFormatException( "animation channel ends early" );
			var mask = (1UL << width) - 1;
			for ( var i = 0; i < 4; i++ )
			{
				if ( width > 0 )
				{
					ulong window = BinaryPrimitives.ReadUInt32LittleEndian( values[(from + i * 4)..] );
					if ( shift + width > 32 ) window |= (ulong)BinaryPrimitives.ReadUInt32LittleEndian( values[(from + i * 4 + 16)..] ) << 32;
					var some = (uint)(window >> shift & mask);
					slope += (int)(some >> 1) ^ -(int)(some & 1);
				}
				value += slope;
				if ( ++frame < frames && frame % Chunk != 0 ) result[frame] = value * scale + offset;
			}
		}
		// A last frame of its own, when it's the first of its 64
		if ( frames % Chunk == 1 && frames > 1 ) result[frames - 1] = (int)Clip7Reader.Bits( all, starts + (long)(chunks - 1) * startBits, startBits ) * scale + offset;
		return result;
	}
}
