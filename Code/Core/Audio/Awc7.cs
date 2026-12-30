using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Audio;

/// <summary>A recording that's packed as MP3, which s&amp;box unpacks. Every channel is one of its own.</summary>
/// <param name="Volumes">What to multiply each by.</param>
internal sealed record Mp3Recording( int Rate, IReadOnlyList<byte[]> Channels, IReadOnlyList<float> Volumes );

/// <summary>One sound of GTA V's.</summary>
/// <param name="Id">The lowest 29 bits of the hash of its name.</param>
/// <param name="Louder">How much louder it's stored than it should be, in hundredths of a decibel.</param>
/// <param name="Loop">The sample it goes back to at its end, or minus one if it only plays once.</param>
/// <param name="Samples">What's in it, or null if it's packed in a way that's left to s&amp;box.</param>
internal sealed record Awc7Sound( uint Id, int Rate, int Louder, int Loop, short[] Samples, byte[] Mp3 );

/// <summary>
/// Reads GTA V's sound files (.awc): a list of sounds, each with a few pieces that say what's in it. Recordings with several
/// channels are cut into blocks, with some of every channel in each.
/// </summary>
internal static class Awc7
{
	const uint Magic = 0x54414441, IdBits = 0x1FFFFFFF;
	const byte Data = 0x55, Format = 0xFA, Channels = 0x48;
	const int LockedSounds = 2, LockedBlocks = 8, Page = 2048, Most = 65536;

	/// <summary>The part of a name's hash that these files keep.</summary>
	public static uint IdOf( uint hash ) => hash & IdBits;

	/// <param name="key">What locked ones are locked with.</param>
	/// <param name="wanted">Which to unpack, by <see cref="IdOf"/>, or null for all of them.</param>
	/// <param name="file">All of it. If it's locked it's unlocked right there.</param>
	public static List<Awc7Sound> Read( Span<byte> file, uint[] key, Func<uint, bool> wanted = null )
	{
		if ( file.Length < 16 ) throw new RageFormatException( "sound file is too short" );
		if ( U32( file, 0 ) != Magic )
		{
			Unlock( file, key );
			if ( U32( file, 0 ) != Magic ) throw new RageFormatException( "not a sound file, or it's locked in another way" );
		}
		int flags = U16( file, 6 ), count = (int)Math.Min( U32( file, 8 ), int.MaxValue );
		if ( count > Most ) throw new RageFormatException( $"sound file has {count} sounds" );
		var at = 16 + ((flags & 1) != 0 ? count * 2 : 0);
		var heads = new uint[count];
		for ( var i = 0; i < count; i++, at += 4 ) heads[i] = U32( file, at );
		var result = new List<Awc7Sound>();
		var opened = new HashSet<int>();
		foreach ( var head in heads )
		{
			(int At, int Size) data = default, format = default, channels = default;
			for ( var i = 0; i < head >> 29; i++, at += 8 )
			{
				var piece = BinaryPrimitives.ReadUInt64LittleEndian( Slice( file, at, 8 ) );
				var (where, size) = ((int)(piece & 0xFFFFFFF), (int)(piece >> 28 & 0xFFFFFFF));
				if ( where + (long)size > file.Length ) throw new RageFormatException( "sound is outside its file" );
				switch ( (byte)(piece >> 56) ) { case Data: data = (where, size); break; case Format: format = (where, size); break; case Channels: channels = (where, size); break; }
			}
			if ( data.Size == 0 ) continue;
			if ( channels.Size >= 12 ) { Blocks( file, data, channels, (flags & LockedBlocks) != 0 ? key : null, result ); continue; }
			var id = head & IdBits;
			if ( format.Size < 20 || wanted?.Invoke( id ) == false ) continue;
			// Nobody needs it locked, so it's unlocked where it is
			var bytes = file.Slice( data.At, data.Size );
			if ( (flags & LockedSounds) != 0 && opened.Add( data.At ) ) Unlock( bytes, key );
			result.Add( Sound( id, U16( file, format.At + 8 ), (short)U16( file, format.At + 10 ), (int)U32( file, format.At + 4 ), (int)Math.Min( U32( file, format.At ), int.MaxValue ), file[format.At + 19], bytes ) );
		}
		return result;
	}

	/// <summary>Only some of the sounds of a file, without reading the rest of it. The largest have hundreds, of which one is wanted.</summary>
	public static List<Awc7Sound> ReadSome( Io.RageFile.Bite read, uint[] key, Func<uint, bool> wanted )
	{
		var start = new byte[16];
		read( 0, start );
		if ( U32( start, 0 ) != Magic ) return null;
		int flags = U16( start, 6 ), count = (int)Math.Min( U32( start, 8 ), int.MaxValue );
		if ( count > Most ) throw new RageFormatException( $"sound file has {count} sounds" );
		var lists = 16 + ((flags & 1) != 0 ? count * 2 : 0);
		var heads = new byte[count * 4];
		read( lists, heads );
		var pieces = 0;
		for ( var i = 0; i < count; i++ ) pieces += (int)(U32( heads, i * 4 ) >> 29);
		var about = new byte[pieces * 8];
		read( lists + heads.Length, about );
		var result = new List<Awc7Sound>();
		var (at, told) = (0, new byte[24]);
		for ( var i = 0; i < count; i++ )
		{
			var head = U32( heads, i * 4 );
			(int At, int Size) data = default, format = default;
			var many = false;
			for ( var k = 0; k < head >> 29; k++, at += 8 )
			{
				var piece = BinaryPrimitives.ReadUInt64LittleEndian( Slice( about, at, 8 ) );
				var place = ((int)(piece & 0xFFFFFFF), (int)(piece >> 28 & 0xFFFFFFF));
				switch ( (byte)(piece >> 56) ) { case Data: data = place; break; case Format: format = place; break; case Channels: many = true; break; }
			}
			// Those with several channels only come in files of their own
			if ( many || data.Size == 0 || format.Size < 20 || !wanted( head & IdBits ) ) continue;
			read( format.At, told );
			var block = Io.RagePool.Rent( data.Size );
			try
			{
				var bytes = block.AsSpan( 0, data.Size );
				read( data.At, bytes );
				if ( (flags & LockedSounds) != 0 ) Unlock( bytes, key );
				result.Add( Sound( head & IdBits, U16( told, 8 ), (short)U16( told, 10 ), (int)U32( told, 4 ), (int)Math.Min( U32( told, 0 ), int.MaxValue ), told[19], bytes ) );
			}
			finally { Io.RagePool.Return( block ); }
		}
		return result;
	}

	static Awc7Sound Sound( uint id, int rate, int louder, int loop, int samples, byte codec, ReadOnlySpan<byte> bytes ) => new( id, rate, louder, loop, codec switch
	{
		0 => Whole( bytes, Math.Min( bytes.Length / 2, samples ) ),
		4 => Unpack( bytes, samples ),
		_ => null
	}, codec == 7 ? bytes.ToArray() : null );

	static short[] Whole( ReadOnlySpan<byte> bytes, int samples )
	{
		var result = new short[samples];
		for ( var i = 0; i < samples; i++ ) result[i] = (short)U16( bytes, i * 2 );
		return result;
	}

	/// <summary>Every block starts with how much of each channel it has, and lists that has no use here. Then come the channels, one after the other.</summary>
	static void Blocks( Span<byte> file, (int At, int Size) data, (int At, int Size) format, uint[] key, List<Awc7Sound> into )
	{
		int blocks = (int)U32( file, format.At ), size = (int)U32( file, format.At + 4 ), channels = (int)U32( file, format.At + 8 );
		if ( channels is < 1 or > 32 || size is < Page or > 1 << 24 || 12 + channels * 16 > format.Size ) throw new RageFormatException( $"recording has {channels} channels in blocks of {size}" );
		var parts = new byte[channels][];
		var filled = new int[channels];
		for ( var c = 0; c < channels; c++ ) parts[c] = Io.RagePool.Rent( data.Size / channels + Page );
		var codec = file[format.At + 24];
		for ( var b = 0; b < blocks && (long)b * size < data.Size; b++ )
		{
			var block = file.Slice( data.At + b * size, Math.Min( size, data.Size - b * size ) );
			if ( key is not null ) Unlock( block, key );
			var at = channels * 24;
			var much = new int[channels];
			for ( var c = 0; c < channels; c++ )
			{
				var pieces = (int)U32( block, c * 24 + 4 );
				// MP3 says how many bytes there are, and the rest how many pages
				much[c] = codec == 7 ? (int)U32( block, c * 24 + 20 ) : pieces * Page;
				at += pieces * 4;
			}
			at = at + Page - 1 & ~(Page - 1);
			for ( var c = 0; c < channels; c++ )
			{
				if ( much[c] < 0 || at + (long)much[c] > block.Length ) throw new RageFormatException( "recording has a channel that's outside its block" );
				// Some start with what the last one ended with, so that there's something to carry on from
				var again = (int)U32( block, c * 24 + 8 );
				var own = block.Slice( at, much[c] );
				if ( codec == 7 && again > 0 && Frames( own ) is var frames && again / FrameSamples < frames.Count ) own = own[frames[again / FrameSamples]..];
				if ( filled[c] + own.Length > parts[c].Length )
				{
					var more = Io.RagePool.Rent( Math.Max( parts[c].Length * 2, filled[c] + own.Length ) );
					parts[c].AsSpan( 0, filled[c] ).CopyTo( more );
					Io.RagePool.Return( parts[c] );
					parts[c] = more;
				}
				own.CopyTo( parts[c].AsSpan( filled[c] ) );
				filled[c] += own.Length;
				at += much[c];
				if ( codec == 7 ) at = at + 15 & ~15;
			}
		}
		for ( var c = 0; c < channels; c++ )
		{
			var about = format.At + 12 + c * 16;
			into.Add( Sound( U32( file, about ) & IdBits, U16( file, about + 10 ), (short)U16( file, about + 8 ), -1, (int)Math.Min( U32( file, about + 4 ), int.MaxValue ), file[about + 12], parts[c].AsSpan( 0, filled[c] ) ) );
			Io.RagePool.Return( parts[c] );
		}
	}

	/// <summary>How many samples there are in each piece of an MP3.</summary>
	public const int FrameSamples = 1152;
	static readonly int[] Rates = [44100, 48000, 32000, 1], Kilobits = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];

	/// <summary>Where each piece of an MP3 starts.</summary>
	public static List<int> Frames( ReadOnlySpan<byte> mp3 )
	{
		var result = new List<int>();
		for ( var at = 0; at + 4 <= mp3.Length; )
		{
			if ( mp3[at] != 0xFF || (mp3[at + 1] & 0xFE) != 0xFA ) { at++; continue; }
			var size = 144000 * Kilobits[mp3[at + 2] >> 4] / Rates[mp3[at + 2] >> 2 & 3] + (mp3[at + 2] >> 1 & 1);
			if ( size < 24 || size > 4096 ) { at++; continue; }
			result.Add( at );
			at += size;
		}
		return result;
	}

	/// <summary>Four bits a sample, in pages that each start with where to carry on from.</summary>
	internal static short[] Unpack( ReadOnlySpan<byte> data, int samples )
	{
		var result = new short[Math.Min( samples, data.Length * 2 )];
		var made = 0;
		for ( var at = 0; at + 4 < data.Length && made < result.Length; at += Page )
		{
			int index = Math.Clamp( (int)data[at], 0, 88 ), predictor = (short)U16( data, at + 2 );
			var count = Math.Min( (Math.Min( Page, data.Length - at ) - 4) * 2, result.Length - made );
			Adpcm.Ima( data[(at + 4)..], result.AsSpan( made ), 1, count, ref predictor, ref index );
			made += count;
		}
		return result;
	}

	/// <summary>XXTEA, with one number changed.</summary>
	static void Unlock( Span<byte> bytes, uint[] key )
	{
		if ( key is not { Length: 4 } ) throw new RageFormatException( "sound file is locked" );
		if ( bytes.Length < 8 ) return;
		var held = Io.Run<uint>.Rent( bytes.Length / 4 );
		var v = held.AsSpan();
		for ( var i = 0; i < v.Length; i++ ) v[i] = BinaryPrimitives.ReadUInt32LittleEndian( bytes[(i * 4)..] );
		const uint step = 0x9E3779B9;
		var next = v[0];
		for ( var sum = unchecked( step * (uint)(6 + 52 / v.Length) ); sum != 0; sum = unchecked( sum - step ) )
			for ( var i = v.Length - 1; i >= 0; i-- )
			{
				var last = v[(i > 0 ? i : v.Length) - 1];
				next = v[i] = unchecked( v[i] - (((last >> 5 ^ next << 2) + (next >> 3 ^ last << 4)) ^ ((sum ^ next) + (key[(i & 3) ^ (int)(sum >> 2 & 3)] ^ last ^ 0x7B3A207F))) );
			}
		for ( var i = 0; i < v.Length; i++ ) BinaryPrimitives.WriteUInt32LittleEndian( bytes[(i * 4)..], v[i] );
		held.Return();
	}

	static ReadOnlySpan<byte> Slice( ReadOnlySpan<byte> file, int at, int size ) => at >= 0 && size >= 0 && at + (long)size <= file.Length ? file.Slice( at, size ) : throw new RageFormatException( "sound file is truncated" );
	static int U16( ReadOnlySpan<byte> file, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( Slice( file, at, 2 ) );
	static uint U32( ReadOnlySpan<byte> file, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( Slice( file, at, 4 ) );
}
