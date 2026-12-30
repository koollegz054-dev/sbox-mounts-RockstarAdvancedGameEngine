using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace RageMounts.Core.Io;

/// <summary>
/// A decompressed RSC container: one virtual (CPU) and one physical (GPU) segment addressed by 32-bit pointers whose
/// top nibble picks the segment. Every read is bounds checked, so a bad pointer is a format error, never a bad read.
/// </summary>
internal sealed class RageResource : IDisposable
{
	public const uint VirtualBase = 0x50000000;
	public const uint PhysicalBase = 0x60000000;
	const uint Rsc5 = 0x05435352, Rsc6 = 0x06435352, Rsc85 = 0x85435352, Rsc86 = 0x86435352, Rsc7 = 0x37435352, Rsc8 = 0x38435352;
	const int MaxSegmentBytes = 256 * 1024 * 1024;

	byte[] data;
	readonly int virtualSize, length, start;
	readonly bool pooled;

	/// <summary>Whether it's one of Red Dead Redemption 2's, whose types of files have numbers of their own.</summary>
	public bool IsRed { get; }

	public uint Type { get; }

	/// <summary>Pointer to the root object. RDR1 can place it on a page other than the first.</summary>
	public uint Root { get; }

	/// <summary>One that's unpacked already, in a block that has a header of 16 bytes in front of it.</summary>
	RageResource( byte[] block, int size, bool pooled )
	{
		Type = BinaryPrimitives.ReadUInt32LittleEndian( block.AsSpan( 4 ) );
		long first = BinaryPrimitives.ReadUInt32LittleEndian( block.AsSpan( 8 ) ), second = BinaryPrimitives.ReadUInt32LittleEndian( block.AsSpan( 12 ) );
		if ( first <= 0 || first > size - 16 ) throw new RageFormatException( $"RSC declares an unreasonable size ({first}+{second})" );
		// Only the front of it may have been read
		(data, start, virtualSize, length, this.pooled, IsRed, Root) = (block, 16, (int)first, (int)Math.Min( first + second, size - 16 ), pooled, true, VirtualBase);
	}

	RageResource( uint type, byte[] data, int length, int virtualSize, int rootOffset, bool pooled )
	{
		Type = type;
		this.data = data;
		this.length = length;
		this.virtualSize = virtualSize;
		this.pooled = pooled;
		Root = VirtualBase + (uint)rootOffset;
	}

	public static bool HasMagic( ReadOnlySpan<byte> bytes ) =>
		bytes.Length >= 12 && BinaryPrimitives.ReadUInt32LittleEndian( bytes ) is Rsc5 or Rsc6 or Rsc85 or Rsc86 or Rsc7 or Rsc8;

	/// <summary>
	/// What GTA V's resources begin with. Its archives have that in their list, and something else in the file. The top of
	/// each number is half of which version it is.
	/// </summary>
	public static void WriteHeader( Span<byte> file, uint virtualFlags, uint physicalFlags )
	{
		BinaryPrimitives.WriteUInt32LittleEndian( file, Rsc7 );
		BinaryPrimitives.WriteUInt32LittleEndian( file[4..], (virtualFlags >> 28) << 4 | physicalFlags >> 28 );
		BinaryPrimitives.WriteUInt32LittleEndian( file[8..], virtualFlags );
		BinaryPrimitives.WriteUInt32LittleEndian( file[12..], physicalFlags );
	}

	/// <summary>How many bytes a part of GTA V's resources has: so many pages of nine sizes, each half the last.</summary>
	internal static long PagesOf( uint flags )
	{
		var pages = (flags >> 27 & 1) + ((flags >> 26 & 1) << 1) + ((flags >> 25 & 1) << 2) + ((flags >> 24 & 1) << 3) + ((flags >> 17 & 0x7F) << 4)
			+ ((flags >> 11 & 0x3F) << 5) + ((flags >> 7 & 0xF) << 6) + ((flags >> 5 & 3) << 7) + ((flags >> 4 & 1) << 8);
		return pages * (512L << (int)(flags & 0xF));
	}

	/// <summary>Whether that's the block it reads from.</summary>
	public bool IsIn( byte[] block ) => data == block;

	/// <summary>How much memory it takes.</summary>
	public int Size => length;

	/// <summary>Gives the memory back, if it was only borrowed. Nothing can be read after this.</summary>
	public void Dispose()
	{
		if ( pooled && data is { } block ) RagePool.Return( block );
		if ( pooled ) data = null;
	}

	public static RageResource Load( byte[] file ) => Load( file, file.Length, pooled: false );

	/// <param name="size">How much of the block is the file.</param>
	/// <param name="pooled">Whether to only borrow the memory for it. Then it has to be disposed of.</param>
	public static RageResource Load( byte[] block, int size, bool pooled )
	{
		var file = block.AsSpan( 0, size );
		if ( !HasMagic( file ) )
			throw new RageFormatException( "not an RSC resource" );

		var magic = BinaryPrimitives.ReadUInt32LittleEndian( file );
		if ( magic == Rsc8 ) return new( block, size, pooled );
		var type = BinaryPrimitives.ReadUInt32LittleEndian( file[4..] );
		var flags = BinaryPrimitives.ReadUInt32LittleEndian( file[8..] );
		long virtualBytes, physicalBytes;
		var root = 0;
		int body;

		if ( magic == Rsc7 )
		{
			if ( file.Length < 16 ) throw new RageFormatException( "truncated RSC header" );
			virtualBytes = PagesOf( flags );
			physicalBytes = PagesOf( BinaryPrimitives.ReadUInt32LittleEndian( file[12..] ) );
			body = 16;
		}
		else if ( magic is Rsc85 or Rsc86 )
		{
			if ( file.Length < 16 )
				throw new RageFormatException( "truncated extended RSC header" );
			var flags2 = BinaryPrimitives.ReadUInt32LittleEndian( file[12..] );
			virtualBytes = (long)(flags2 & 0x3FFF) << 12;
			physicalBytes = (long)((flags2 >> 14) & 0x3FFF) << 12;
			root = FindRootOffset( flags, flags2, virtualBytes );
			body = 16;
		}
		else
		{
			virtualBytes = (long)(flags & 0x7FF) << (int)(((flags >> 11) & 0xF) + 8);
			physicalBytes = (long)((flags >> 15) & 0x7FF) << (int)(((flags >> 26) & 0xF) + 8);
			body = 12;
		}

		if ( virtualBytes <= 0 || virtualBytes + physicalBytes > MaxSegmentBytes )
			throw new RageFormatException( $"RSC declares an unreasonable size ({virtualBytes}+{physicalBytes})" );

		var total = checked( (int)(virtualBytes + physicalBytes) );
		var output = pooled ? RagePool.Rent( total ) : new byte[total];
		try
		{
			var filled = Decompress( block, body, size - body, output, total, bare: magic == Rsc7 );
			// A borrowed block still has what it held before
			output.AsSpan( filled, total - filled ).Clear();
		}
		catch
		{
			if ( pooled ) RagePool.Return( output );
			throw;
		}
		return new RageResource( type, output, total, (int)virtualBytes, root, pooled );
	}

	/// <summary>The root object sits at the start of the first page of the size the header names.</summary>
	static int FindRootOffset( uint flags, uint flags2, long virtualBytes )
	{
		var wanted = 4096 << (int)((flags2 >> 28) & 7);
		Span<int> counts = [(int)((flags >> 14) & 3), (int)((flags >> 8) & 63), (int)(flags & 0xFF), int.MaxValue];
		var page = 512 * 1024;
		var remaining = virtualBytes;
		long offset = 0;
		foreach ( var count in counts )
		{
			for ( var i = 0; i < count && remaining > 0; i++ )
			{
				while ( page > remaining ) page >>= 1;
				if ( page == wanted ) return (int)offset;
				offset += page;
				remaining -= page;
			}
			page >>= 1;
		}
		return 0;
	}

	/// <summary>Fills a block with what a file holds, and gives how much that was.</summary>
	/// <param name="bare">Whether what's packed starts right away, without saying what it's packed with.</param>
	static int Decompress( byte[] file, int body, int size, byte[] output, int expected, bool bare )
	{
		if ( !bare && size >= 4 && BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( body ) ) == ZstdDecoder.Magic )
		{
			try { return ZstdDecoder.Decompress( file.AsSpan( body, size ), output, expected ); }
			// A few say they're smaller than they are
			catch ( RageFormatException )
			{
				var whole = ZstdDecoder.Decompress( file.AsSpan( body, size ), expected );
				whole.AsSpan( 0, Math.Min( whole.Length, expected ) ).CopyTo( output );
				return Math.Min( whole.Length, expected );
			}
		}

		// zlib: skip the two header bytes, DeflateStream wants the raw stream
		if ( !bare && (size < 2 || (file[body] & 0x0F) != 8) )
			throw new RageFormatException( "RSC payload uses an unsupported compression" );

		var skip = bare ? 0 : 2;
		using var input = new MemoryStream( file, body + skip, size - skip, writable: false );
		using var inflate = new DeflateStream( input, CompressionMode.Decompress );
		var total = 0;
		try
		{
			while ( total < expected )
			{
				var read = inflate.Read( output, total, expected - total );
				if ( read == 0 ) break;
				total += read;
			}
		}
		catch ( InvalidDataException )
		{
			throw new RageFormatException( "RSC payload is corrupt" );
		}
		if ( total == 0 )
			throw new RageFormatException( "RSC payload is empty" );
		return total;
	}

	public ReadOnlySpan<byte> Slice( uint pointer, int size, string what )
	{
		long offset = pointer & 0x0FFFFFFF;
		var segment = pointer & 0xF0000000;
		long limit;
		if ( segment == VirtualBase ) limit = virtualSize;
		else if ( segment == PhysicalBase ) { offset += virtualSize; limit = length; }
		else throw new RageFormatException( $"{what}: invalid pointer 0x{pointer:x8}" );

		if ( size < 0 || offset + size > limit )
			throw new RageFormatException( $"{what}: 0x{pointer:x8}+{size} is outside the resource" );
		return data.AsSpan( start + (int)offset, size );
	}

	/// <summary>Bytes from a pointer to the end of its segment.</summary>
	public int Available( uint pointer )
	{
		long offset = pointer & 0x0FFFFFFF;
		return (pointer & 0xF0000000) switch
		{
			VirtualBase => (int)Math.Max( 0, virtualSize - offset ),
			PhysicalBase => (int)Math.Max( 0, length - virtualSize - offset ),
			_ => 0
		};
	}

	public static bool IsPointer( uint value ) => (value & 0xF0000000) is VirtualBase or PhysicalBase;

	public byte U8( uint p, string what = "byte" ) => Slice( p, 1, what )[0];
	public ushort U16( uint p, string what = "ushort" ) => BinaryPrimitives.ReadUInt16LittleEndian( Slice( p, 2, what ) );
	public uint U32( uint p, string what = "uint" ) => BinaryPrimitives.ReadUInt32LittleEndian( Slice( p, 4, what ) );
	public int I32( uint p, string what = "int" ) => BinaryPrimitives.ReadInt32LittleEndian( Slice( p, 4, what ) );
	public float F32( uint p, string what = "float" ) => BinaryPrimitives.ReadSingleLittleEndian( Slice( p, 4, what ) );
	public RVec3 Vec3( uint p, string what = "vector" ) => new( F32( p, what ), F32( p + 4, what ), F32( p + 8, what ) );
	public RVec4 Vec4( uint p, string what = "vector" ) => new( F32( p, what ), F32( p + 4, what ), F32( p + 8, what ), F32( p + 12, what ) );

	public string String( uint p )
	{
		if ( p == 0 ) return null;
		var bytes = Slice( p, Math.Min( Available( p ), 512 ), "string" );
		var end = bytes.IndexOf( (byte)0 );
		if ( end < 0 ) throw new RageFormatException( "unterminated string" );
		return Encoding.Latin1.GetString( bytes[..end] );
	}

	/// <summary>Reads an atArray header (pointer, count, capacity) and returns its 32-bit items.</summary>
	public uint[] Array32( uint header, string what, int max = 65536 )
	{
		var pointer = U32( header, what );
		int count = U16( header + 4, what );
		if ( count == 0 || pointer == 0 ) return [];
		if ( count > max ) throw new RageFormatException( $"{what}: {count} items is unreasonable" );
		return Items32( pointer, count, what );
	}

	/// <summary>
	/// The same for GTA V, whose pointers are twice as long: a list of pointers to things. Only the first half of each is ever
	/// used, as the file is never that big.
	/// </summary>
	/// <param name="counted">Where after the pointer the count is.</param>
	public uint[] Array64( uint header, string what, int max = 65536, uint counted = 8 )
	{
		var pointer = U32( header, what );
		int count = U16( header + counted, what );
		if ( count == 0 || pointer == 0 ) return [];
		if ( count > max ) throw new RageFormatException( $"{what}: {count} items is unreasonable" );
		var bytes = Slice( pointer, checked( count * 8 ), what );
		var items = new uint[count];
		for ( var i = 0; i < count; i++ ) items[i] = BinaryPrimitives.ReadUInt32LittleEndian( bytes[(i * 8)..] );
		return items;
	}

	public uint[] Items32( uint pointer, int count, string what )
	{
		var bytes = Slice( pointer, checked( count * 4 ), what );
		var items = new uint[count];
		for ( var i = 0; i < count; i++ )
			items[i] = BinaryPrimitives.ReadUInt32LittleEndian( bytes[(i * 4)..] );
		return items;
	}
}
