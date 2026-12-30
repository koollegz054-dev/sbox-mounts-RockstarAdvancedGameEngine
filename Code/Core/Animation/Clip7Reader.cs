using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>
/// Reads GTA V's animations (.ycd). A file of them has the animations, and clips that play one from here to there. Each
/// animation is cut into stretches, and a stretch has all of its tracks' numbers mixed into one stream of bits per frame.
/// </summary>
internal static class Clip7Reader
{
	const int MaxFrames = 65536, MaxTracks = 4096;

	/// <param name="wanted">Which to read, by name. The rest are skipped.</param>
	public static List<RageClip> ReadDictionary( RageResource r, Action<string> report = null, Func<string, bool> wanted = null )
	{
		var result = new List<RageClip>();
		var read = new Dictionary<uint, RageClip>();
		RageClip Animation( uint p )
		{
			if ( p == 0 ) return null;
			if ( read.TryGetValue( p, out var known ) ) return known;
			try { return read[p] = Read( r, p ); }
			catch ( RageFormatException e ) { report?.Invoke( $"animation 0x{r.U32( p + 0x1C ):x8}: {e.Message}" ); return read[p] = null; }
		}

		var taken = new HashSet<uint>();
		foreach ( var (hash, clip) in Entries( r, r.Root + 0x28, r.Root + 0x30, "clip" ) )
		{
			var name = r.U32( clip + 0x18, "clip name" ) is var text and not 0 ? CleanName( r.String( text ) ) : $"0x{hash:x8}";
			if ( wanted is not null && !wanted( name ) ) continue;
			switch ( r.U32( clip + 0x10, "clip type" ) )
			{
				case 1:
					var own = r.U32( clip + 0x50, "clip animation" );
					if ( Animation( own ) is { } animation ) { result.Add( Said( animation.Named( name, hash, r.F32( clip + 0x58, "clip start" ), r.F32( clip + 0x5C, "clip end" ) ), clip ) ); taken.Add( own ); }
					break;
				// Several at once, each for some of the bones
				case 2:
					var list = r.U32( clip + 0x50, "clip animations" );
					int count = r.U16( clip + 0x58, "clip animations" );
					var parts = new List<RageClip>();
					for ( uint i = 0; list != 0 && i < count; i++ )
					{
						var entry = list + i * 24;
						var one = r.U32( entry + 0x10, "clip animation" );
						if ( Animation( one ) is { } part ) { parts.Add( part.Named( name, hash, r.F32( entry, "clip start" ), r.F32( entry + 4, "clip end" ) ) ); taken.Add( one ); }
					}
					if ( parts.Count > 0 ) result.Add( Said( RageClip.Together( parts, r.F32( clip + 0x60, "clip length" ) ), clip ) );
					break;
			}
		}
		// Whatever no clip plays still has a hash to go by
		if ( r.U32( r.Root + 0x18, "animations" ) is var map and not 0 && wanted is null )
			foreach ( var (hash, p) in Entries( r, map + 0x18, map + 0x20, "animation" ) )
				if ( !taken.Contains( p ) && Animation( p ) is { } left ) result.Add( left.Named( $"0x{hash:x8}", hash, 0, left.Duration ) );
		return result;

		RageClip Said( RageClip made, uint clip )
		{
			made.Loose = true;
			try { return made.Saying( Cues( r, clip, made.Duration ) ); }
			catch ( RageFormatException e ) { report?.Invoke( $"marks in '{made.Name}': {e.Message}" ); return made; }
		}
	}

	static readonly uint Audio = RageHash.Of( "Audio" ), Id = RageHash.Of( "Id" ), Happens = RageHash.Of( "MoveEvent" ), Fires = RageHash.Of( "Fire" ), Hits = RageHash.Of( "MeleeCollision" ),
		Appears = RageHash.Of( "Create" ), Goes = RageHash.Of( "Destroy" ), Loads = RageHash.Of( "CreateAmmoClip" ), Things = RageHash.Of( "Object" );

	/// <summary>
	/// What a clip says happens in it: each thing has when it starts, as a share of the whole, what it is, and a few values,
	/// such as the name of a sound.
	/// </summary>
	static List<Cue> Cues( RageResource r, uint clip, float length ) => r.U32( clip + 0x38, "clip marks" ) is var list and not 0 ? Cues( r, r.Array64( list, "clip marks" ), length, false ) : [];

	/// <param name="red">Whether it's one of Red Dead Redemption 2's, where the same things are in other places.</param>
	internal static List<Cue> Cues( RageResource r, IEnumerable<uint> marks, float length, bool red )
	{
		var result = new List<Cue>();
		foreach ( var mark in marks )
		{
			if ( mark == 0 ) continue;
			var at = Math.Clamp( r.F32( mark + 0x40, "clip mark" ), 0, 1 ) * length;
			var what = r.U32( mark + (red ? 0x38u : 0x18), "clip mark" );
			uint Value( uint name )
			{
				foreach ( var value in r.Array64( mark + (red ? 0x10u : 0x20), "clip mark" ) ) if ( value != 0 && r.U32( value + (red ? 0x20u : 0x18), "clip mark" ) == name ) return r.U32( value + (red ? 0x28u : 0x20), "clip mark" );
				return 0;
			}
			if ( what == Audio ) { if ( Value( Id ) is var sound and not 0 ) result.Add( new( at, sound, null, 0 ) ); continue; }
			var told = what == Happens ? Value( Happens ) : what;
			var flags = told == Fires ? CueFlags.Shot | CueFlags.Thrown : told == Hits ? CueFlags.Hit : told == Appears ? CueFlags.Shown : told == Goes ? CueFlags.Hidden : told == Loads ? CueFlags.LoopStart : 0;
			if ( flags != 0 ) result.Add( new( at, 0, null, flags ) );
		}
		result.Sort( ( a, b ) => a.Time.CompareTo( b.Time ) );
		return result;
	}

	/// <summary>How long the longest runs, without decoding any.</summary>
	public static float ReadLength( RageResource r )
	{
		var longest = 0f;
		if ( r.U32( r.Root + 0x18, "animations" ) is var map and not 0 )
			foreach ( var (_, p) in Entries( r, map + 0x18, map + 0x20, "animation" ) )
				if ( r.F32( p + 0x18, "duration" ) is var length && float.IsFinite( length ) ) longest = Math.Max( longest, length );
		return longest;
	}

	/// <summary>Buckets of things by hash, each of which can lead to another.</summary>
	internal static IEnumerable<(uint Hash, uint Pointer)> Entries( RageResource r, uint buckets, uint counted, string what )
	{
		foreach ( var bucket in r.Array64( buckets, what, counted: counted - buckets ) )
		{
			var guard = 0;
			for ( var entry = bucket; entry != 0; entry = r.U32( entry + 0x10, what ) )
			{
				if ( ++guard > 4096 ) throw new RageFormatException( $"{what} list has a cycle" );
				if ( r.U32( entry + 8, what ) is var p and not 0 ) yield return (r.U32( entry, what ), p);
			}
		}
	}

	internal static string CleanName( string name )
	{
		name = name[(name.LastIndexOfAny( ['/', '\\'] ) + 1)..].ToLowerInvariant();
		return name.EndsWith( ".clip" ) || name.EndsWith( ".anim" ) ? name[..^5] : name;
	}

	static RageClip Read( RageResource r, uint p )
	{
		var made = Made( r, r.U16( p + 0x14, "frame count" ), r.U16( p + 0x16, "frames per part" ), r.F32( p + 0x18, "duration" ), p + 0x40, p + 0x50, false );
		made.Hash = r.U32( p + 0x1C );
		return made;
	}

	/// <summary>An animation from the list of its stretches and the list of its tracks.</summary>
	internal static RageClip Made( RageResource r, int frames, int limit, float duration, uint parts, uint listed, bool red )
	{
		var bones = r.U32( listed, "animation tracks" );
		int count = r.U16( listed + 8, "animation tracks" );
		if ( count > MaxTracks ) throw new RageFormatException( $"{count} tracks is unreasonable" );
		var tracks = new (byte Track, ushort Bone)[bones == 0 ? 0 : count];
		for ( uint i = 0; i < tracks.Length; i++ ) tracks[i] = (r.U8( bones + i * 4 + 3, "animation track" ), r.U16( bones + i * 4, "animation track" ));
		var blocks = new List<Dictionary<(byte, ushort), RageChannel[]>>();
		foreach ( var sequence in r.Array64( parts, "animation parts" ) )
		{
			var block = new Dictionary<(byte, ushort), RageChannel[]>();
			if ( sequence != 0 )
			{
				var channels = Sequence( r, sequence, red );
				for ( var i = 0; i < Math.Min( channels.Length, tracks.Length ); i++ )
					if ( channels[i] is { Length: > 0 } own ) block.TryAdd( tracks[i], own );
			}
			blocks.Add( block );
		}
		return new RageClip( [.. blocks], Math.Max( 1, limit ) ) { Frames = frames, Duration = duration };
	}

	/// <summary>The kinds of channel, in the order they come.</summary>
	const int Turned = 0, Placed = 1, Still = 2, Raw = 3, Steps = 4, Listed = 5, Slopes = 6, Rest = 7, Rest2 = 8, Packed = 9;

	/// <summary>Something that has its numbers among the bits of every frame.</summary>
	sealed class PerFrame { public int Bits; public bool IsWhole; public float Scale, Offset; public float[] Values, From; }

	/// <summary>One stretch: for each track, what makes up its numbers.</summary>
	/// <param name="red">Whether it's Red Dead Redemption 2's, which has one kind of channel more.</param>
	static RageChannel[][] Sequence( RageResource r, uint p, bool red = false )
	{
		var length = (int)r.U32( p + 4, "animation part" );
		int perFrameAt = (int)r.U32( p + 0x0C ), frames = r.U16( p + 0x16 ), stride = r.U16( p + 0x18 ), chunk = r.U8( p + 0x1E );
		if ( length < 0 || frames is 0 or > MaxFrames ) throw new RageFormatException( $"animation part is {frames} frames in {length} bytes" );
		var data = r.Slice( p + 0x20, length, "animation part" ).ToArray();
		int at = 0, counts = perFrameAt + stride * frames, kinds = red ? 10 : 9, items = counts + kinds * 2;
		int Int() { var v = BinaryPrimitives.ReadInt32LittleEndian( Take( data, at, 4 ) ); at += 4; return v; }
		float Float() => BitConverter.Int32BitsToSingle( Int() );

		// Which parts of which track each channel is
		var parts = new Dictionary<(int Track, int Part), RageChannel>();
		var rests = new List<(int Track, int Missing)>();
		var streams = new List<PerFrame>();
		var most = -1;
		for ( var kind = 0; kind < kinds; kind++ )
		{
			int count = BinaryPrimitives.ReadUInt16LittleEndian( Take( data, counts + kind * 2, 2 ) );
			for ( var c = 0; c < count; c++ )
			{
				int item = BinaryPrimitives.ReadUInt16LittleEndian( Take( data, items + c * 2, 2 ) ), track = item >> 2, part = item & 3;
				most = Math.Max( most, track );
				RageChannel channel = null;
				switch ( kind )
				{
					case Turned:
						float x = Float(), y = Float(), z = Float();
						channel = RageChannel.Of( ChannelKind.StaticQuaternion, [x, y, z, MathF.Sqrt( Math.Max( 0, 1 - x * x - y * y - z * z ) )] );
						break;
					case Placed: channel = RageChannel.Of( ChannelKind.StaticVector, [Float(), Float(), Float()] ); break;
					case Still: channel = RageChannel.Of( ChannelKind.StaticFloat, [Float()] ); break;
					case Raw:
					{
						var stream = new PerFrame { Bits = 32, IsWhole = true, Values = new float[frames] };
						streams.Add( stream );
						channel = RageChannel.Of( ChannelKind.RawFloat, stream.Values );
						break;
					}
					case Steps:
					{
						var stream = new PerFrame { Bits = Int(), Scale = Float(), Offset = Float(), Values = new float[frames] };
						streams.Add( stream );
						channel = RageChannel.Of( ChannelKind.QuantizedFloat, stream.Values );
						break;
					}
					case Listed:
					{
						int bits = Int(), each = Int(), ints = Int();
						float scale = Float(), offset = Float();
						if ( each is < 1 or > 32 || bits is < 0 or > 24 || ints < 0 ) throw new RageFormatException( "animation channel is invalid" );
						var from = new float[Math.Min( (long)ints * 32 / each, (1L << bits) - 1 )];
						var bit = (long)at * 8;
						for ( var i = 0; i < from.Length; i++, bit += each ) from[i] = Bits( data, bit, each ) * scale + offset;
						at += ints * 4;
						var stream = new PerFrame { Bits = bits, From = from, Offset = offset, Values = new float[frames] };
						streams.Add( stream );
						channel = RageChannel.Of( ChannelKind.QuantizedFloat, stream.Values );
						break;
					}
					case Slopes: channel = RageChannel.Of( ChannelKind.QuantizedFloat, Sloped( data, ref at, frames, chunk ) ); break;
					// What's missing of a rotation, which is worked out from the other three. The second kind only repeats that.
					case Rest: rests.Add( (track, part) ); break;
					case Packed: channel = RageChannel.Of( ChannelKind.QuantizedFloat, Clip8Reader.Packed( data, ref at, frames ) ); break;
				}
				if ( channel is not null ) parts[(track, part)] = channel;
			}
			// They come in groups of four
			items += (count + 3 & ~3) * 2;
		}
		if ( most > MaxTracks ) throw new RageFormatException( "animation part has too many tracks" );

		for ( var frame = 0; frame < frames; frame++ )
		{
			var bit = (long)(perFrameAt + stride * frame) * 8;
			foreach ( var stream in streams )
			{
				if ( stream.Bits is < 0 or > 32 ) throw new RageFormatException( "animation channel is invalid" );
				var value = Bits( data, bit, stream.Bits );
				bit += stream.Bits;
				stream.Values[frame] = stream.From is { } from ? value < from.Length ? from[value] : stream.Offset
					: stream.IsWhole ? BitConverter.UInt32BitsToSingle( value ) : value * stream.Scale + stream.Offset;
			}
		}

		var result = new RageChannel[most + 1][];
		var missing = rests.ToDictionary( x => x.Track, x => x.Missing );
		for ( var track = 0; track <= most; track++ )
		{
			var own = new List<RageChannel>();
			for ( var part = 0; part < 4; part++ ) if ( parts.TryGetValue( (track, part), out var channel ) ) own.Add( channel );
			result[track] = missing.TryGetValue( track, out var which ) && own.Count >= 3 ? [RageChannel.Rest( own[0], own[1], own[2], which )] : [.. own];
		}
		return result;
	}

	/// <summary>
	/// Numbers that are kept as how much their change changes. Each group of frames has where its bits are and what it starts
	/// from. A change is a few bits, then as many noughts as it's bigger by, a one, and which way it goes unless it's nothing.
	/// </summary>
	static float[] Sloped( byte[] data, ref int at, int frames, int chunk )
	{
		var words = BinaryPrimitives.ReadInt32LittleEndian( Take( data, at, 4 ) );
		var sizes = BinaryPrimitives.ReadInt32LittleEndian( Take( data, at + 4, 4 ) );
		float scale = BinaryPrimitives.ReadSingleLittleEndian( Take( data, at + 8, 4 ) ), offset = BinaryPrimitives.ReadSingleLittleEndian( Take( data, at + 12, 4 ) );
		int placeBits = sizes & 0xFF, startBits = sizes >> 8 & 0xFF, changeBits = sizes >> 16 & 0xFF;
		if ( placeBits > 32 || startBits > 32 || changeBits > 30 || chunk == 0 || words < 4 ) throw new RageFormatException( "animation channel is invalid" );
		var first = (at + 16) * 8L;
		int chunks = (chunk + frames - 1) / chunk;
		long end = data.Length * 8L, changes = first + (long)chunks * (placeBits + startBits);
		var result = new float[frames];
		for ( var i = 0; i < chunks; i++ )
		{
			var bit = changes + Bits( data, first + (long)i * placeBits, placeBits );
			int value = (int)Bits( data, first + (long)chunks * placeBits + (long)i * startBits, startBits ), slope = 0;
			for ( var frame = i * chunk; frame < Math.Min( frames, (i + 1) * chunk ); frame++ )
			{
				result[frame] = value * scale + offset;
				if ( frame + 1 == (i + 1) * chunk ) break;
				var change = (int)Bits( data, bit, changeBits );
				bit += changeBits;
				var more = 0;
				while ( bit < end && Bits( data, bit++, 1 ) == 0 ) more++;
				change |= more << changeBits;
				if ( change != 0 && Bits( data, bit++, 1 ) == 1 ) change = -change;
				slope += change;
				value += slope;
			}
		}
		at += words * 4;
		return result;
	}

	internal static ReadOnlySpan<byte> Take( byte[] data, int at, int size ) => at >= 0 && at + size <= data.Length ? data.AsSpan( at, size ) : throw new RageFormatException( "animation part ends early" );

	/// <summary>Up to 32 bits from anywhere. Past the end there are only noughts.</summary>
	internal static uint Bits( ReadOnlySpan<byte> data, long bit, int count )
	{
		if ( count == 0 ) return 0;
		var at = (int)(bit >> 3);
		ulong window = 0;
		if ( at + 8 <= data.Length ) window = BinaryPrimitives.ReadUInt64LittleEndian( data[at..] );
		else for ( var i = 0; i < 8 && at + i < data.Length; i++ ) window |= (ulong)data[at + i] << i * 8;
		return (uint)(window >> (int)(bit & 7) & (1UL << count) - 1);
	}
}
