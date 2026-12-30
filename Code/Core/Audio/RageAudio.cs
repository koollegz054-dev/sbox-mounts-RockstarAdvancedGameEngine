using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace RageMounts.Core.Audio;

/// <summary>Decoded 16-bit little-endian interleaved audio.</summary>
/// <param name="Loud">What to multiply it by for it to be as loud as it should.</param>
/// <param name="Loop">The sample it goes back to when it gets to the end, or -1 if it only plays once.</param>
internal sealed record RagePcm( uint Hash, int Rate, int Channels, byte[] Samples, float Loud = 1, int Loop = -1 );

/// <summary>
/// Puts a recording's channels together into the one or two a sound can have. Each is stored as loud as it goes, with
/// a note of how much louder that is than it should be. The voices' echo off the walls is on channels of its own, which
/// belong some twenty decibels under the voices, so without that note every scene sounds like it's in a church.
/// </summary>
internal static class ChannelMix
{
	/// <summary>How much of the middle channel goes to each side. The rest is room for what's on that side alone.</summary>
	const float Middle = 0.9f;

	/// <summary>What to multiply each channel by, from how much louder they're stored than they should be in hundredths of a decibel. The loudest is left as it is.</summary>
	public static float[] Volumes( IReadOnlyList<int> louder )
	{
		var volumes = new float[louder.Count];
		var most = 0f;
		for ( var i = 0; i < volumes.Length; i++ ) most = Math.Max( most, volumes[i] = MathF.Pow( 10, -Math.Clamp( louder[i], -9600, 9600 ) / 2000f ) );
		for ( var i = 0; i < volumes.Length; i++ ) volumes[i] /= most;
		return volumes;
	}

	/// <summary>How much of each channel goes to each side, as [channel, side]. Two are left and right, and with three one is the middle.</summary>
	/// <param name="middle">Which that is, or minus one if there isn't one.</param>
	public static float[,] Weights( IReadOnlyList<float> volumes, int middle )
	{
		int channels = volumes.Count, sides = Math.Min( channels, 2 );
		var result = new float[channels, sides];
		var next = 0;
		for ( var c = 0; c < channels; c++ )
		{
			if ( c == middle ) { for ( var side = 0; side < sides; side++ ) result[c, side] = volumes[c] * Middle; continue; }
			result[c, next++ % sides] = volumes[c];
		}
		// Any that share a side otherwise have to leave room for each other
		if ( middle < 0 && channels > 2 )
			for ( var c = 0; c < channels; c++ )
				for ( var side = 0; side < sides; side++ ) result[c, side] /= (channels + sides - 1 - side) / sides;
		return result;
	}

	/// <summary>Puts a recording together from a few seconds of every channel at a time.</summary>
	/// <param name="frames">How long it'll be, in samples.</param>
	internal sealed class Mixer( int rate, IReadOnlyList<float> volumes, int frames )
	{
		readonly float[,] weights = Weights( volumes, volumes.Count == 3 ? 0 : -1 );
		readonly byte[] bytes = new byte[Math.Max( 0, frames ) * Math.Min( 2, volumes.Count ) * 2];

		/// <param name="skip">Samples to leave out from the start of these.</param>
		/// <param name="to">Where they go, which can be a little before the start of the whole.</param>
		public bool Add( IReadOnlyList<short[]> channels, int skip, int to )
		{
			var sides = weights.GetLength( 1 );
			var count = Math.Min( channels.Min( x => x.Length ) - skip, frames - to );
			for ( var i = Math.Max( 0, -to ); i < count; i++ )
				for ( var side = 0; side < sides; side++ )
				{
					var sum = 0f;
					for ( var c = 0; c < channels.Count; c++ ) sum += channels[c][skip + i] * weights[c, side];
					BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( ((to + i) * sides + side) * 2 ), Sample( sum ) );
				}
			return true;
		}

		public RagePcm Done() => new( 0, rate, weights.GetLength( 1 ), bytes );
	}

	public static short Sample( float sum ) => (short)Math.Clamp( MathF.Round( sum ), short.MinValue, short.MaxValue );
}

internal static class Adpcm
{
	static readonly int[] Steps = [7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767];
	static readonly int[] Adjust = [-1, -1, -1, -1, 2, 4, 6, 8];
	static readonly int[] MsScale = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];
	static readonly int[] MsA = [256, 512, 0, 192, 240, 460, 392], MsB = [0, -256, 0, 64, 0, -208, -232];

	/// <summary>Headerless IMA ADPCM, low nibble first. State carries across the blocks of a stream.</summary>
	public static void Ima( ReadOnlySpan<byte> data, Span<short> output, int stride, int count, ref int predictor, ref int index )
	{
		for ( var i = 0; i < count; i++ )
		{
			var nibble = (i & 1) == 0 ? data[i >> 1] & 15 : data[i >> 1] >> 4;
			var step = Steps[index];
			var delta = step >> 3;
			if ( (nibble & 1) != 0 ) delta += step >> 2;
			if ( (nibble & 2) != 0 ) delta += step >> 1;
			if ( (nibble & 4) != 0 ) delta += step;
			predictor = Math.Clamp( (nibble & 8) != 0 ? predictor - delta : predictor + delta, short.MinValue, short.MaxValue );
			index = Math.Clamp( index + Adjust[nibble & 7], 0, 88 );
			output[i * stride] = (short)predictor;
		}
	}

	/// <summary>Mono Microsoft ADPCM in fixed-size blocks.</summary>
	public static short[] Microsoft( ReadOnlySpan<byte> data, int blockSize )
	{
		if ( blockSize < 8 ) throw new RageFormatException( $"MS ADPCM block size is {blockSize}" );
		var output = new List<short>( data.Length * 2 );
		for ( ; data.Length >= 7; data = data[Math.Min( blockSize, data.Length )..] )
		{
			var block = data[..Math.Min( blockSize, data.Length )];
			if ( block[0] > 6 ) throw new RageFormatException( "MS ADPCM predictor is out of range" );
			int a = MsA[block[0]], b = MsB[block[0]], delta = BinaryPrimitives.ReadInt16LittleEndian( block[1..] );
			int one = BinaryPrimitives.ReadInt16LittleEndian( block[3..] ), two = BinaryPrimitives.ReadInt16LittleEndian( block[5..] );
			output.Add( (short)two );
			output.Add( (short)one );
			for ( var i = 14; i < block.Length * 2; i++ )
			{
				var nibble = (i & 1) == 0 ? block[i >> 1] >> 4 : block[i >> 1] & 15;
				var sample = Math.Clamp( (one * a + two * b >> 8) + (nibble > 7 ? nibble - 16 : nibble) * delta, short.MinValue, short.MaxValue );
				output.Add( (short)sample );
				(two, one) = (one, sample);
				delta = Math.Max( 16, MsScale[nibble] * delta >> 8 );
			}
		}
		return [.. output];
	}

	/// <summary>
	/// Decodes a mono recording in blocks whose size isn't written down. Every block starts with a few bytes that are only
	/// valid there, and the size also decides how many samples come out, so only the right one fits both.
	/// </summary>
	public static short[] Blocks( ReadOnlySpan<byte> data, int samples )
	{
		var (best, off, ima) = (0, int.MaxValue, false);
		for ( var size = 16; size <= 8192; size += 2 )
			foreach ( var kind in new[] { false, true } )
			{
				var header = kind ? 4 : 7;
				int Made( int length ) => length < header ? 0 : (length - header) * 2 + (kind ? 1 : 2);
				var made = data.Length / size * Made( size ) + Made( data.Length % size );
				// The last block can be filled up with silence
				var extra = made - samples;
				if ( extra < -2 || extra > Made( size ) || extra >= off ) continue;
				var fits = true;
				for ( var at = 0; fits && at + header <= data.Length; at += size )
					fits = kind ? data[at + 2] <= 88 && data[at + 3] == 0 : data[at] <= 6 && BinaryPrimitives.ReadInt16LittleEndian( data[(at + 1)..] ) >= 0;
				if ( fits ) (best, off, ima) = (size, extra, kind);
			}
		if ( best == 0 ) throw new RageFormatException( $"sound blocks don't fit {data.Length} bytes for {samples} samples, starting {Convert.ToHexString( data[..Math.Min( 24, data.Length )] )}" );
		if ( !ima )
		{
			var all = Microsoft( data, best );
			return all[..Math.Min( samples, all.Length )];
		}

		var output = new short[data.Length / best * ((best - 4) * 2 + 1) + Math.Max( 0, (data.Length % best - 4) * 2 + 1 )];
		var done = 0;
		for ( ; data.Length >= 4; data = data[Math.Min( best, data.Length )..] )
		{
			int predictor = BinaryPrimitives.ReadInt16LittleEndian( data ), index = data[2];
			output[done++] = (short)predictor;
			var count = (Math.Min( best, data.Length ) - 4) * 2;
			Ima( data[4..], output.AsSpan( done ), 1, count, ref predictor, ref index );
			done += count;
		}
		return output[..Math.Min( samples, done )];
	}

	public static byte[] ToBytes( ReadOnlySpan<short> samples )
	{
		var bytes = new byte[samples.Length * 2];
		for ( var i = 0; i < samples.Length; i++ ) BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 2 ), samples[i] );
		return bytes;
	}
}

/// <summary>GTA IV sound banks (many mono sounds) and streams (one multi-channel recording in blocks).</summary>
internal static class GtaAudio
{
	const int Frame = 0x800, MaxSamples = 200_000_000;
	const uint Pcm16 = 1, Ima = 0x400;

	ref struct Reader( ReadOnlySpan<byte> data )
	{
		public readonly ReadOnlySpan<byte> Data = data;
		public readonly ReadOnlySpan<byte> At( long offset, long size ) =>
			offset >= 0 && size >= 0 && offset + size <= Data.Length ? Data.Slice( (int)offset, (int)size ) : throw new RageFormatException( "audio points outside its file" );
		public readonly uint U32( long o ) => BinaryPrimitives.ReadUInt32LittleEndian( At( o, 4 ) );
		public readonly long U64( long o ) => (long)Math.Min( BinaryPrimitives.ReadUInt64LittleEndian( At( o, 8 ) ), int.MaxValue );
		public readonly ushort U16( long o ) => BinaryPrimitives.ReadUInt16LittleEndian( At( o, 2 ) );
	}

	public static bool IsStream( ReadOnlySpan<byte> file ) => file.Length >= 0x30 && BinaryPrimitives.ReadUInt32LittleEndian( file[0x10..] ) == 0;

	/// <param name="wanted">Which to read, by the hash of their names.</param>
	public static List<RagePcm> ReadBank( ReadOnlySpan<byte> file, Action<string> report = null, Func<uint, bool> wanted = null )
	{
		var r = new Reader( file );
		var table = r.U64( 0 );
		var count = r.U32( 0x10 );
		long data = r.U32( 0x18 );
		if ( table != 0x1C || count > 65536 ) throw new RageFormatException( "not a GTA IV sound bank" );
		var info = table + count * 16;
		var result = new List<RagePcm>();
		for ( var i = 0; i < count; i++ )
		{
			var p = info + r.U64( table + i * 16 );
			if ( wanted is not null && !wanted( r.U32( p + 8 ) ) ) continue;
			var samples = (int)Math.Min( r.U32( p + 0x10 ), MaxSamples );
			var codec = r.U32( p + 0x1C );
			var source = r.At( data + r.U64( p ), r.U32( p + 0x0C ) );
			if ( codec is not (Pcm16 or Ima) ) { report?.Invoke( $"sound {i} uses audio codec 0x{codec:x}" ); continue; }
			var output = new short[Math.Min( samples, codec == Ima ? source.Length * 2 : source.Length / 2 )];
			int predictor = 0, index = 0;
			Decode( codec, source, output, 1, output.Length, ref predictor, ref index );
			result.Add( new RagePcm( r.U32( p + 8 ), r.U16( p + 0x18 ), 1, Adpcm.ToBytes( output ), MathF.Pow( 10, -Math.Clamp( (int)(short)r.U16( p + 0x1A ), -9600, 9600 ) / 2000f ), (int)Math.Min( r.U32( p + 0x14 ), int.MaxValue ) is var loop && loop < output.Length ? loop : -1 ) );
		}
		return result;
	}

	/// <summary>
	/// What a cutscene's recording could be called, best first. Long scenes are cut into parts that share one recording,
	/// and names are shortened to fit: "gt2aap3" is part 3 of "gt02_aa".
	/// </summary>
	public static IEnumerable<string> RecordingNames( string name ) => Spellings( name ).Concat( PartOf( name ) is { } whole ? Spellings( whole ) : [] ).Distinct();

	/// <summary>The scene a numbered part belongs to, or null.</summary>
	public static string PartOf( string name ) => name.Length > 4 && name[^2] == 'p' && char.IsAsciiDigit( name[^1] ) ? name[..^2].TrimEnd( '_' ) : null;

	static IEnumerable<string> Spellings( string name )
	{
		yield return name;
		var plain = name.Replace( "_", "" );
		yield return plain;
		int letters = 0, digits;
		while ( letters < plain.Length && char.IsAsciiLetter( plain[letters] ) ) letters++;
		for ( digits = letters; digits < plain.Length && char.IsAsciiDigit( plain[digits] ); ) digits++;
		if ( letters == 0 || digits == letters ) yield break;
		// A mission with one scene can leave out which one it is
		var scene = digits == plain.Length ? "aa" : plain[digits..];
		yield return $"{plain[..digits]}_{scene}";
		yield return $"{plain[..letters]}{plain[letters..digits].PadLeft( 2, '0' )}_{scene}";
	}

	/// <summary>
	/// Reads a recording. s&amp;box sounds are mono or stereo, so channels are put together as they're decoded, which
	/// keeps a long scene from being in memory several times over.
	/// </summary>
	/// <param name="file">The whole stream file.</param>
	/// <param name="maxSeconds">Stops early, for checking that a long recording reads.</param>
	public static RagePcm ReadStream( byte[] file, int maxSeconds = int.MaxValue )
	{
		var r = new Reader( file );
		int blocks = (int)Math.Min( r.U32( 8 ), 1_000_000 ), blockSize = (int)Math.Min( r.U32( 0x0C ), int.MaxValue ), channels = (int)Math.Min( r.U32( 0x24 ), 1000 );
		long channelTable = r.U64( 0x14 ), data = r.U32( 0x2C );
		if ( blocks == 0 || blockSize < Frame || channels is 0 or > 32 ) throw new RageFormatException( "not a GTA IV audio stream" );
		var info = channelTable + channels * 16 + r.U64( channelTable );
		var codec = r.U32( info + 0x1C );
		var rate = r.U16( info + 0x18 );
		if ( codec is not (Pcm16 or Ima) ) throw new RageFormatException( $"audio codec 0x{codec:x} isn't supported" );
		var total = (int)Math.Min( Math.Min( r.U32( info + 0x10 ), MaxSamples / channels ), (long)rate * maxSeconds );

		var sides = Math.Min( channels, 2 );
		var output = new byte[(long)total * sides * 2];
		short[] one = [];
		float[] mixed = [];
		var louder = new int[channels];
		for ( var c = 0; c < channels; c++ ) louder[c] = (short)r.U16( channelTable + channels * 16 + r.U64( channelTable + c * 16 ) + 0x1A );
		var volumes = ChannelMix.Volumes( louder );
		// The voices, if the other two are clearly under them
		var loudest = Array.IndexOf( volumes, 1f );
		var middle = channels == 3 && Array.FindAll( volumes, x => x < 0.7f ).Length == 2 ? loudest : -1;
		var weights = ChannelMix.Weights( volumes, middle );
		var state = new (int Predictor, int Index)[channels];
		var header = channels > 3 ? 0x1000 : Frame;
		var done = 0;
		for ( long at = data; at + 0x18 <= file.Length && done < total; at += blockSize )
		{
			var seek = r.U64( at );
			var entry = (r.U64( at + 8 ) - seek) / channels;
			if ( entry < 16 ) throw new RageFormatException( "audio block header is invalid" );
			var produced = 0;
			for ( var c = 0; c < channels; c++ ) produced = Math.Max( produced, (int)Math.Min( r.U32( at + seek + c * entry + 0x0C ), total - done ) );
			if ( produced == 0 ) break;
			if ( one.Length < produced ) (one, mixed) = (new short[produced], new float[produced * sides]);
			Array.Clear( mixed );
			for ( var c = 0; c < channels; c++ )
			{
				var p = at + seek + c * entry;
				var count = (int)Math.Min( r.U32( p + 0x0C ), total - done );
				var source = r.At( at + header + (long)r.U32( p ) * Frame, codec == Ima ? (count + 1) / 2 : count * 2 );
				Decode( codec, source, one, 1, count, ref state[c].Predictor, ref state[c].Index );
				for ( var side = 0; side < sides; side++ )
					if ( weights[c, side] is > 0 and var weight )
						for ( var i = 0; i < count; i++ ) mixed[i * sides + side] += one[i] * weight;
			}
			for ( var i = 0; i < produced * sides; i++ )
				BinaryPrimitives.WriteInt16LittleEndian( output.AsSpan( (done * sides + i) * 2 ), ChannelMix.Sample( mixed[i] ) );
			done += produced;
		}
		if ( done < total ) Array.Resize( ref output, done * sides * 2 );
		return new RagePcm( r.U32( info + 8 ), rate, sides, output );
	}

	static void Decode( uint codec, ReadOnlySpan<byte> source, Span<short> output, int stride, int count, ref int predictor, ref int index )
	{
		if ( codec == Ima ) Adpcm.Ima( source, output, stride, count, ref predictor, ref index );
		else for ( var i = 0; i < count; i++ ) output[i * stride] = BinaryPrimitives.ReadInt16LittleEndian( source[(i * 2)..] );
	}
}
