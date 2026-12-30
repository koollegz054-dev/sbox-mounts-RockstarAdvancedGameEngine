using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Audio;

/// <summary>
/// Reads Red Dead Redemption 2's sound files (.awc). They're made like GTA V's and never locked, but say more about each sound, and
/// speech and recordings are packed as Vorbis.
/// </summary>
internal static class Awc8
{
	const uint Magic = 0x54414441, IdBits = 0x1FFFFFFF;
	const byte Data = 0x55, Format = 0x76, OldFormat = 0xFA, Channels = 0x48, Heads = 0x7F;
	const int Page = 2048, Most = 65536;

	/// <summary>What the list at the start says about one sound.</summary>
	/// <param name="Id">The lowest 29 bits of the hash of its name.</param>
	readonly record struct Place( uint Id, (int At, int Size) Data, (int At, int Size) Format, (int At, int Size) Heads, (int At, int Size) Channels, bool Old );

	static List<Place> Places( RageFile.Bite read, long length )
	{
		var start = new byte[16];
		read( 0, start );
		if ( U32( start, 0 ) != Magic ) throw new RageFormatException( "not a sound file" );
		int flags = U16( start, 6 ), count = (int)Math.Min( U32( start, 8 ), int.MaxValue );
		if ( count > Most ) throw new RageFormatException( $"sound file has {count} sounds" );
		var lists = 16 + ((flags & 1) != 0 ? count * 2 : 0);
		var heads = new byte[count * 4];
		read( lists, heads );
		var pieces = 0;
		for ( var i = 0; i < count; i++ ) pieces += (int)(U32( heads, i * 4 ) >> 29);
		var about = new byte[pieces * 8];
		read( lists + heads.Length, about );
		var result = new List<Place>( count );
		var at = 0;
		for ( var i = 0; i < count; i++ )
		{
			var head = U32( heads, i * 4 );
			var place = new Place { Id = head & IdBits };
			for ( var k = 0; k < head >> 29; k++, at += 8 )
			{
				var piece = BinaryPrimitives.ReadUInt64LittleEndian( about.AsSpan( at ) );
				var where = (At: (int)(piece & 0xFFFFFFF), Size: (int)(piece >> 28 & 0xFFFFFFF));
				if ( where.At + (long)where.Size > length ) throw new RageFormatException( "sound is outside its file" );
				place = (byte)(piece >> 56) switch
				{
					Data => place with { Data = where },
					Format => place with { Format = where, Old = false },
					OldFormat when place.Format.Size == 0 => place with { Format = where, Old = true },
					Heads => place with { Heads = where },
					Channels => place with { Channels = where },
					_ => place
				};
			}
			result.Add( place );
		}
		return result;
	}

	/// <summary>Some of the sounds of a file, without reading the rest of it.</summary>
	/// <param name="wanted">Which, by <see cref="Awc7.IdOf"/>, or null for all of them. It's asked about each once.</param>
	public static List<Awc7Sound> Read( RageFile.Bite read, long length, Func<uint, bool> wanted = null )
	{
		var result = new List<Awc7Sound>();
		foreach ( var place in Places( read, length ) )
		{
			// Those with several channels only come in files of their own
			if ( place.Channels.Size > 0 || place.Data.Size == 0 || place.Format.Size < (place.Old ? 20 : 32) || wanted?.Invoke( place.Id ) == false ) continue;
			var told = new byte[place.Format.Size];
			read( place.Format.At, told );
			var (samples, loop) = ((int)Math.Min( U32( told, 0 ), int.MaxValue ), (int)U32( told, 4 ));
			var codec = told[place.Old ? 19 : 28];
			Vorbis packing = null;
			if ( codec == 8 )
			{
				var own = place.Old ? 0 : Math.Min( U16( told, 30 ), told.Length - 32 );
				var heads = own > 0 ? told.AsSpan( 32, own ).ToArray() : new byte[place.Heads.Size];
				if ( own == 0 ) read( place.Heads.At, heads );
				packing = Vorbis.Open( heads );
			}
			var block = RagePool.Rent( place.Data.Size );
			try
			{
				var bytes = block.AsSpan( 0, place.Data.Size );
				read( place.Data.At, bytes );
				if ( Unpack( codec, bytes, samples, packing ) is { } made ) result.Add( new( place.Id, U16( told, 8 ), (short)U16( told, 10 ), loop, made, null ) );
			}
			finally { RagePool.Return( block ); }
		}
		return result;
	}

	/// <summary>The same for a file that's there as a whole.</summary>
	public static List<Awc7Sound> Read( byte[] file, Func<uint, bool> wanted = null ) => Read( Bites( file ), file.Length, wanted );
	internal static RageFile.Bite Bites( byte[] file ) => ( from, into ) =>
	{
		if ( from < 0 || from + into.Length > file.Length ) throw new RageFormatException( "sound file ends early" );
		file.AsSpan( (int)from, into.Length ).CopyTo( into );
	};

	static short[] Unpack( byte codec, ReadOnlySpan<byte> data, int samples, Vorbis packing )
	{
		switch ( codec )
		{
			case 0:
			{
				var plain = new short[Math.Min( data.Length / 2, samples )];
				for ( var i = 0; i < plain.Length; i++ ) plain[i] = BinaryPrimitives.ReadInt16LittleEndian( data[(i * 2)..] );
				return plain;
			}
			case 4: return Awc7.Unpack( data, samples );
			case 8:
			{
				var made = new short[samples];
				var count = 0;
				Each( packing, data, ( some ) => { for ( var i = 0; i < some.Length && count < made.Length; i++ ) made[count++] = Whole( some[i] ); } );
				return made;
			}
			default: return null;
		}
	}

	static short Whole( float v ) => (short)Math.Clamp( MathF.Round( v * 32768 ), short.MinValue, short.MaxValue );
	delegate void Heard( ReadOnlySpan<float> some );

	/// <summary>Goes through the packets of a sound. They're in pages that don't share any, each behind its length.</summary>
	static void Each( Vorbis packing, ReadOnlySpan<byte> data, Heard heard )
	{
		var run = new Vorbis.Run( packing );
		var some = new float[8192];
		for ( var page = 0; page < data.Length; page += Page )
		{
			var own = data.Slice( page, Math.Min( Page, data.Length - page ) );
			for ( var at = 0; at + 2 <= own.Length; )
			{
				var size = BinaryPrimitives.ReadUInt16LittleEndian( own[at..] );
				if ( size is 0 or 0xFFFF || at + 2 + size > own.Length ) break;
				heard( some.AsSpan( 0, run.Next( own.Slice( at + 2, size ), some ) ) );
				at += 2 + size;
			}
		}
	}

	/// <summary>
	/// A recording with several channels as one sound with one or two. It's cut into blocks, each with a few seconds of every
	/// channel, and those are unpacked and put together one after the other, as the whole would take a hundred megabytes. A block
	/// begins with a little of what the last one ended with.
	/// </summary>
	/// <returns>Null if it isn't one.</returns>
	public static RagePcm ReadRecording( Span<byte> file )
	{
		var copy = file[..Math.Min( file.Length, 1 << 20 )].ToArray();
		var places = Places( Bites( copy ), file.Length );
		var main = places.FirstOrDefault( x => x.Channels.Size >= 12 );
		if ( main.Channels.Size == 0 ) return null;
		int format = main.Channels.At, size = (int)U32( file, format + 4 ), count = (int)U32( file, format + 8 );
		if ( count is < 1 or > 32 || size is < Page or > 1 << 24 || 12 + count * 16 > main.Channels.Size ) throw new RageFormatException( $"recording has {count} channels in blocks of {size}" );
		var channels = new (int Samples, int Louder, int Rate, byte Codec, Vorbis Packing)[count];
		for ( var c = 0; c < count; c++ )
		{
			var at = format + 12 + c * 16;
			var id = U32( file, at ) & IdBits;
			var heads = places.FirstOrDefault( x => x.Id == id && x.Heads.Size > 0 ).Heads;
			channels[c] = ((int)U32( file, at + 4 ), (short)U16( file, at + 8 ), U16( file, at + 10 ), file[at + 12], file[at + 12] == 8 ? Vorbis.Open( file.Slice( heads.At, heads.Size ) ) : null);
		}
		// Those that are packed say how many bytes each has, and the others leave it out
		var each = channels[0].Codec is 8 or 7 ? 24 : 16;
		var frames = channels.Max( x => x.Samples );
		var mix = new ChannelMix.Mixer( channels[0].Rate, ChannelMix.Volumes( [.. channels.Select( x => x.Louder )] ), frames );
		var parts = new short[count][];
		var to = 0;
		for ( var from = 0; from < main.Data.Size; from += size )
		{
			var block = file.Slice( main.Data.At + from, Math.Min( size, main.Data.Size - from ) );
			var at = count * each;
			for ( var c = 0; c < count; c++ ) at += (int)U32( block, c * each + 4 ) * 4;
			at = at + Page - 1 & ~(Page - 1);
			var next = 0;
			for ( var c = 0; c < count; c++ )
			{
				int pages = (int)U32( block, c * each + 4 ), again = (int)U32( block, c * each + 8 ), samples = (int)U32( block, c * each + 12 ), bytes = each == 24 ? (int)U32( block, c * each + 20 ) : 0;
				var much = bytes > 0 ? bytes : pages * Page;
				if ( samples < 0 || samples > 1 << 24 || again < 0 || again > samples || at + (long)much > block.Length + Page ) throw new RageFormatException( "recording has a channel that's outside its block" );
				var own = block.Slice( Math.Min( at, block.Length ), Math.Min( much, Math.Max( 0, block.Length - at ) ) );
				at += bytes > 0 ? bytes + 15 & ~15 : much;
				// Whatever it starts with beyond what it should be is only there for unpacking the rest
				var all = Part( channels[c].Codec, own, samples, channels[c].Packing );
				parts[c] = again > 0 ? all[again..] : all;
				next = Math.Max( next, parts[c].Length );
			}
			for ( var c = 0; c < count; c++ ) if ( parts[c].Length < next ) Array.Resize( ref parts[c], next );
			mix.Add( parts, 0, to );
			to += next;
		}
		return mix.Done();
	}

	/// <summary>A few seconds of one of a recording's channels.</summary>
	/// <param name="which">Which of those that were asked for it is.</param>
	/// <param name="to">Where it goes in the whole, in samples.</param>
	public delegate void Hears( int which, short[] samples, int to, int rate );

	/// <summary>
	/// Goes through only some channels of a recording, and no further than it has to. Songs have up to twenty-four of them in fifty
	/// megabytes, of which hardly ever more than a few can be heard.
	/// </summary>
	/// <param name="wanted">What those are called, by <see cref="Awc7.IdOf"/>.</param>
	/// <param name="from">Seconds to leave out at the start, and then how many to go through.</param>
	/// <returns>How long all of it is in seconds, or 0 if it isn't one.</returns>
	public static float Follow( RageFile.Bite read, long length, IReadOnlyList<uint> wanted, float from, float seconds, Hears hears )
	{
		var places = Places( read, length );
		var main = places.FirstOrDefault( x => x.Channels.Size >= 12 );
		if ( main.Channels.Size == 0 ) return 0;
		var format = new byte[main.Channels.Size];
		read( main.Channels.At, format );
		int size = (int)U32( format, 4 ), count = (int)U32( format, 8 );
		if ( count is < 1 or > 64 || size is < Page or > 1 << 24 || 12 + count * 16 > format.Length ) throw new RageFormatException( $"song has {count} channels in blocks of {size}" );
		var channels = new (int Which, float Loud, int Rate, byte Codec, Vorbis Packing)[count];
		var longest = 0f;
		for ( var c = 0; c < count; c++ )
		{
			var at = 12 + c * 16;
			var id = U32( format, at ) & IdBits;
			var rate = Math.Max( 1, (int)U16( format, at + 10 ) );
			longest = Math.Max( longest, U32( format, at + 4 ) / (float)rate );
			channels[c] = (-1, 1, rate, format[at + 12], null);
			for ( var i = 0; i < wanted.Count; i++ ) if ( wanted[i] == id ) channels[c].Which = i;
			if ( channels[c].Which < 0 ) continue;
			channels[c].Loud = MathF.Pow( 10, -Math.Clamp( (int)(short)U16( format, at + 8 ), 0, 9600 ) / 2000f );
			if ( channels[c].Codec != 8 ) continue;
			var heads = places.FirstOrDefault( x => x.Id == id && x.Heads.Size > 0 ).Heads;
			var packed = new byte[heads.Size];
			read( heads.At, packed );
			channels[c].Packing = Vorbis.Open( packed );
		}
		var each = channels[0].Codec is 8 or 7 ? 24 : 16;
		var top = new byte[count * each];
		var to = 0;
		for ( long block = 0; block < main.Data.Size; block += size )
		{
			read( main.Data.At + block, top );
			long at = count * each;
			var next = 0;
			for ( var c = 0; c < count; c++ )
			{
				at += U32( top, c * each + 4 ) * 4L;
				next = Math.Max( next, (int)U32( top, c * each + 12 ) - (int)U32( top, c * each + 8 ) );
			}
			at = at + Page - 1 & ~(Page - 1);
			if ( next <= 0 ) break;
			var here = to / (float)channels[0].Rate;
			if ( here >= from + seconds ) break;
			var heard = here + next / (float)channels[0].Rate > from;
			for ( var c = 0; c < count; c++ )
			{
				int pages = (int)U32( top, c * each + 4 ), again = (int)U32( top, c * each + 8 ), samples = (int)U32( top, c * each + 12 ), bytes = each == 24 ? (int)U32( top, c * each + 20 ) : 0;
				var much = bytes > 0 ? bytes : pages * Page;
				if ( samples < 0 || samples > 1 << 24 || again < 0 || again > samples || much < 0 || at + much > size + Page ) throw new RageFormatException( "song has a channel that's outside its block" );
				if ( heard && channels[c].Which >= 0 )
				{
					var own = RagePool.Rent( Math.Max( 1, much ) );
					try
					{
						var there = own.AsSpan( 0, (int)Math.Clamp( length - (main.Data.At + block + at), 0, much ) );
						read( main.Data.At + block + at, there );
						var all = Part( channels[c].Codec, there, samples, channels[c].Packing );
						if ( again > 0 ) all = all[again..];
						if ( channels[c].Loud < 0.999f ) for ( var i = 0; i < all.Length; i++ ) all[i] = (short)(all[i] * channels[c].Loud);
						hears( channels[c].Which, all, to, channels[c].Rate );
					}
					finally { RagePool.Return( own ); }
				}
				at += bytes > 0 ? bytes + 15 & ~15 : much;
			}
			to += next;
		}
		return longest;
	}

	/// <summary>One channel's samples in one block: the last so many of what comes out.</summary>
	static short[] Part( byte codec, ReadOnlySpan<byte> data, int samples, Vorbis packing )
	{
		if ( codec != 8 )
		{
			var plain = Unpack( codec, data, samples, null ) ?? throw new RageFormatException( $"recording is packed in a way that isn't known ({codec})" );
			if ( plain.Length < samples ) Array.Resize( ref plain, samples );
			return plain;
		}
		var made = new List<short>( samples + 4096 );
		Each( packing, data, some => { foreach ( var v in some ) made.Add( Whole( v ) ); } );
		if ( made.Count > samples ) made.RemoveRange( 0, made.Count - samples );
		while ( made.Count < samples ) made.Add( 0 );
		return [.. made];
	}

	static int U16( ReadOnlySpan<byte> file, int at ) => at >= 0 && at + 2 <= file.Length ? BinaryPrimitives.ReadUInt16LittleEndian( file[at..] ) : throw new RageFormatException( "sound file is truncated" );
	static uint U32( ReadOnlySpan<byte> file, int at ) => at >= 0 && at + 4 <= file.Length ? BinaryPrimitives.ReadUInt32LittleEndian( file[at..] ) : throw new RageFormatException( "sound file is truncated" );
}
