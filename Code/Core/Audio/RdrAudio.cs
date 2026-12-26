using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Audio;

/// <summary>A recording still packed as Opus. Every channel is a mono stream of its own.</summary>
/// <param name="Volumes">What to multiply each channel by once it's unpacked.</param>
internal sealed record OpusRecording( int Channels, IReadOnlyList<ReadOnlyMemory<byte>>[] Packets, float Seconds, IReadOnlyList<float> Volumes );

/// <summary>One of many in a file. Has one or the other.</summary>
/// <param name="Id">A shortened hash of its name, which isn't in the file.</param>
/// <param name="Volume">What to multiply it by for it to be as loud as it should.</param>
internal sealed record RdrSound( int Id, int Rate, float Volume, short[] Samples, OpusRecording Opus );

/// <summary>
/// Reads RDR1's sound files (.awc). The PC version packs speech and cutscenes as Opus, in blocks that hold a run of
/// equally sized packets for each channel. Only finds the packets, s&amp;box has a decoder of its own.
/// </summary>
internal static class RdrAudio
{
	const uint Magic = 0x54414441, BlockMagic = 0x41313144;
	const byte DataChunk = 0x55, FormatChunk = 0xFA, StreamFormatChunk = 0x48;
	const byte Pcm = 0, Opus = 13, Blocked = 17;
	const int SeekSize = 0x10, BlockHeaderSize = 0x70, PacketSamples = 960, Rate = 48000;

	/// <summary>How much each packet holds.</summary>
	public const float PacketSeconds = PacketSamples / (float)Rate;

	readonly record struct Chunk( int Stream, byte Tag, int Offset, int Size );

	public static bool HasMagic( ReadOnlySpan<byte> file ) => file.Length >= 16 && BinaryPrimitives.ReadUInt32LittleEndian( file ) == Magic;

	/// <summary>The first recording in the file, which for a cutscene is the only one.</summary>
	public static OpusRecording Read( byte[] file )
	{
		var chunks = Chunks( file );
		foreach ( var stream in chunks.Select( x => x.Stream ).Distinct() )
		{
			Chunk? Find( byte tag ) => chunks.Where( x => x.Stream == stream && x.Tag == tag ).Cast<Chunk?>().FirstOrDefault();
			if ( Find( DataChunk ) is not { } data ) continue;
			if ( Find( StreamFormatChunk ) is { } layout ) return Blocks( file, layout, data );
			if ( Find( FormatChunk ) is { } format ) return Single( file, format, data );
		}
		// The layout can also sit with a stream that has no data of its own
		if ( chunks.FirstOrDefault( x => x.Tag == StreamFormatChunk ) is { Size: > 0 } shared && chunks.FirstOrDefault( x => x.Tag == DataChunk ) is { Size: > 0 } only ) return Blocks( file, shared, only );
		throw new RageFormatException( "sound file has no recording in it" );
	}

	/// <summary>Some of the sounds in a large file, without reading the rest of it.</summary>
	/// <param name="read">Gives a part of the file, by where it starts and how long it is.</param>
	/// <param name="wanted">Which to read, by their id.</param>
	public static List<RdrSound> ReadSome( Func<long, int, byte[]> read, Action<string> report, Func<int, bool> wanted )
	{
		var start = read( 0, 16 );
		if ( !HasMagic( start ) ) throw new RageFormatException( "not an RDR1 sound file" );
		int flags = U16( start, 6 ), streams = checked( (int)Math.Min( U32( start, 8 ), 65536 ) );
		var counts = 16 + ((flags & 1) != 0 ? streams * 2 : 0);
		var lists = read( 0, counts + streams * 4 );
		var chunks = 0;
		for ( var i = 0; i < streams; i++ ) chunks += (int)(U32( lists, counts + i * 4 ) >> 29);
		var result = new List<RdrSound>();
		foreach ( var stream in Chunks( read( 0, counts + streams * 4 + chunks * 8 ) ).Where( x => wanted( x.Stream ) ).GroupBy( x => x.Stream ) )
		{
			if ( stream.FirstOrDefault( x => x.Tag == FormatChunk ) is not { Size: > 0 } format || stream.FirstOrDefault( x => x.Tag == DataChunk ) is not { Size: > 0 } data ) continue;
			try
			{
				// Laid out as a file with only this one in it
				var (about, held) = (read( format.Offset, format.Size ), read( data.Offset, data.Size ));
				if ( Decode( [.. about, .. held], stream.Key, format with { Offset = 0 }, data with { Offset = about.Length } ) is { } sound ) result.Add( sound );
			}
			catch ( RageFormatException e ) { report?.Invoke( e.Message ); }
		}
		return result;
	}

	static List<Chunk> Chunks( byte[] file )
	{
		if ( !HasMagic( file ) ) throw new RageFormatException( "not an RDR1 sound file" );
		int flags = U16( file, 6 ), streams = checked( (int)Math.Min( U32( file, 8 ), 65536 ) );
		var at = 16 + ((flags & 1) != 0 ? streams * 2 : 0);
		var counts = new (int Id, int Chunks)[streams];
		for ( var i = 0; i < streams; i++, at += 4 ) counts[i] = ((int)(U32( file, at ) & 0x1FFFFFFF), (int)(U32( file, at ) >> 29));
		var result = new List<Chunk>();
		foreach ( var (id, count) in counts )
			for ( var i = 0; i < count; i++, at += 8 )
			{
				var packed = U32( file, at ) | (ulong)U32( file, at + 4 ) << 32;
				result.Add( new( id, (byte)(packed >> 56), (int)(packed & 0x0FFFFFFF), (int)(packed >> 28 & 0x0FFFFFFF) ) );
			}
		return result;
	}

	static OpusRecording Blocks( byte[] file, Chunk layout, Chunk data )
	{
		int blocks = (int)Math.Min( U32( file, layout.Offset ), 1_000_000 ), blockSize = (int)Math.Min( U32( file, layout.Offset + 4 ), int.MaxValue ), channels = (int)Math.Min( U32( file, layout.Offset + 8 ), 1000 );
		if ( channels is 0 or > 32 || blockSize < channels * (SeekSize + BlockHeaderSize) ) throw new RageFormatException( $"sound file has {channels} channels in blocks of {blockSize}" );
		var codec = U8( file, layout.Offset + 12 + 12 );
		if ( codec != Opus ) throw new RageFormatException( $"sound codec {codec} isn't supported" );
		long samples = U32( file, layout.Offset + 12 + 4 );

		var packets = Enumerable.Range( 0, channels ).Select( _ => new List<ReadOnlyMemory<byte>>() ).ToArray();
		var end = Math.Min( file.Length, (long)data.Offset + data.Size );
		for ( var b = 0; b < blocks; b++ )
		{
			var start = data.Offset + (long)b * blockSize;
			var body = start + channels * (SeekSize + BlockHeaderSize);
			if ( body >= end ) break;
			for ( var c = 0; c < channels; c++ )
			{
				var seek = (int)start + c * SeekSize;
				var header = (int)start + channels * SeekSize + c * BlockHeaderSize;
				if ( U32( file, header ) != BlockMagic ) throw new RageFormatException( $"sound block {b} is invalid" );
				int size = U16( file, header + 4 ), count = (int)Math.Min( U32( file, seek + 4 ), 65536 );
				if ( size == 0 ) throw new RageFormatException( $"sound block {b} has empty packets" );
				// A block can start by repeating the end of the last one, so the decoder has a run-up
				var repeated = b == 0 ? 0 : (int)Math.Min( U32( file, seek + 8 ) / PacketSamples, (uint)count );
				for ( var i = repeated; i < count && body + (i + 1L) * size <= end; i++ ) packets[c].Add( file.AsMemory( (int)body + i * size, size ) );
				body += (long)count * size;
			}
		}
		if ( packets.Any( x => x.Count == 0 ) ) throw new RageFormatException( "sound file has a silent channel" );
		var volumes = ChannelMix.Volumes( [.. Enumerable.Range( 0, channels ).Select( x => (int)(short)U16( file, layout.Offset + 12 + x * 16 + 8 ) )] );
		return new OpusRecording( channels, packets, samples > 0 ? samples / (float)Rate : packets[0].Count * PacketSamples / (float)Rate, volumes );
	}

	/// <summary>Every sound in a file that holds many, such as a gun's.</summary>
	/// <param name="report">Told about ones that can't be read.</param>
	/// <param name="wanted">Which to read, by their id. There are thousands in the largest.</param>
	public static List<RdrSound> ReadAll( byte[] file, Action<string> report, Func<int, bool> wanted = null )
	{
		var result = new List<RdrSound>();
		foreach ( var stream in Chunks( file ).GroupBy( x => x.Stream ) )
		{
			if ( wanted is not null && !wanted( stream.Key ) ) continue;
			if ( stream.FirstOrDefault( x => x.Tag == FormatChunk ) is not { Size: > 0 } format || stream.FirstOrDefault( x => x.Tag == DataChunk ) is not { Size: > 0 } data ) continue;
			try { result.Add( Decode( file, stream.Key, format, data ) ); }
			catch ( RageFormatException e ) { report?.Invoke( e.Message ); }
		}
		return result;
	}

	static RdrSound Decode( byte[] file, int id, Chunk format, Chunk data )
	{
		var volume = MathF.Pow( 10, -Math.Clamp( (int)(short)U16( file, format.Offset + 10 ), -9600, 9600 ) / 2000f );
		if ( U8( file, format.Offset + 19 ) == Pcm )
		{
			var samples = new short[Math.Min( Math.Min( (long)U32( file, format.Offset ), data.Size / 2 ), 48000 * 30 )];
			for ( var i = 0; i < samples.Length; i++ ) samples[i] = (short)U16( file, data.Offset + i * 2 );
			return new( id, Math.Max( 1, U16( file, format.Offset + 8 ) ), volume, samples, null );
		}
		else if ( U8( file, format.Offset + 19 ) == Blocked )
		{
			var count = (int)Math.Min( U32( file, format.Offset ), 48000 * 30 );
			var held = At( file, data.Offset, (int)Math.Min( data.Size, file.Length - data.Offset ) );
			var samples = Wave( held ) ?? Adpcm.Blocks( held, count );
			return new( id, Math.Max( 1, U16( file, format.Offset + 8 ) ), volume, samples.Length > count && count > 0 ? samples[..count] : samples, null );
		}
		return new( id, U16( file, format.Offset + 8 ), volume, null, Single( file, format, data ) );
	}

	/// <summary>The recordings of the PC version are whole .wav files inside this one. Null if it isn't one.</summary>
	static short[] Wave( ReadOnlySpan<byte> file )
	{
		if ( file.Length < 20 || !file[..4].SequenceEqual( "RIFF"u8 ) || !file[8..12].SequenceEqual( "WAVE"u8 ) ) return null;
		int kind = 0, block = 0;
		for ( var at = 12; at + 8 <= file.Length; )
		{
			var size = (int)Math.Min( BinaryPrimitives.ReadUInt32LittleEndian( file[(at + 4)..] ), (uint)(file.Length - at - 8) );
			var part = file.Slice( at + 8, size );
			if ( file.Slice( at, 4 ).SequenceEqual( "fmt "u8 ) && size >= 16 ) (kind, block) = (BinaryPrimitives.ReadUInt16LittleEndian( part ), BinaryPrimitives.ReadUInt16LittleEndian( part[12..] ));
			else if ( file.Slice( at, 4 ).SequenceEqual( "data"u8 ) )
			{
				if ( kind == 2 ) return Adpcm.Microsoft( part, block );
				if ( kind != 1 ) throw new RageFormatException( $"sound of kind {kind} isn't supported" );
				var samples = new short[size / 2];
				for ( var i = 0; i < samples.Length; i++ ) samples[i] = BinaryPrimitives.ReadInt16LittleEndian( part[(i * 2)..] );
				return samples;
			}
			at += 8 + size + (size & 1);
		}
		throw new RageFormatException( "sound has nothing in it" );
	}

	static OpusRecording Single( byte[] file, Chunk format, Chunk data )
	{
		var codec = U8( file, format.Offset + 19 );
		if ( codec != Opus ) throw new RageFormatException( $"sound codec {codec} isn't supported" );
		if ( U32( file, data.Offset ) != BlockMagic ) throw new RageFormatException( "sound data is invalid" );
		int size = U16( file, data.Offset + 4 );
		var packets = new List<ReadOnlyMemory<byte>>();
		if ( size > 0 )
			for ( var at = data.Offset + BlockHeaderSize; at + size <= Math.Min( file.Length, data.Offset + data.Size ); at += size ) packets.Add( file.AsMemory( at, size ) );
		return packets.Count == 0 ? throw new RageFormatException( "sound file is empty" ) : new OpusRecording( 1, [packets], packets.Count * PacketSamples / (float)Rate, [1] );
	}

	/// <summary>
	/// Joins decoded channels into stereo. One stays mono. Three are centre, left and right: voices and footsteps are in
	/// the first, the surroundings in the others.
	/// </summary>
	/// <param name="volumes">What to multiply each by.</param>
	/// <param name="skip">How many samples of each to leave off the start.</param>
	public static RagePcm Join( uint hash, int rate, IReadOnlyList<short[]> channels, IReadOnlyList<float> volumes, int skip = 0 )
	{
		skip = Math.Clamp( skip, 0, channels.Min( x => x.Length ) );
		var frames = channels.Min( x => x.Length ) - skip;
		var weights = ChannelMix.Weights( volumes, channels.Count == 3 ? 0 : -1 );
		var sides = weights.GetLength( 1 );
		var bytes = new byte[frames * sides * 2];
		for ( var side = 0; side < sides; side++ )
			for ( var i = 0; i < frames; i++ )
			{
				var sum = 0f;
				for ( var c = 0; c < channels.Count; c++ ) sum += channels[c][skip + i] * weights[c, side];
				BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( (i * sides + side) * 2 ), ChannelMix.Sample( sum ) );
			}
		return new RagePcm( hash, rate, sides, bytes );
	}

	static ReadOnlySpan<byte> At( byte[] file, long at, int size ) => at >= 0 && at + size <= file.Length ? file.AsSpan( (int)at, size ) : throw new RageFormatException( "sound file is truncated" );
	static byte U8( byte[] file, long at ) => At( file, at, 1 )[0];
	static int U16( byte[] file, long at ) => BinaryPrimitives.ReadUInt16LittleEndian( At( file, at, 2 ) );
	static uint U32( byte[] file, long at ) => BinaryPrimitives.ReadUInt32LittleEndian( At( file, at, 4 ) );
}
