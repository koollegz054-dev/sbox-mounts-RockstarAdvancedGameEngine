using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.Rdr2;

/// <summary>One file in an archive. All that's known about what it's called is a number made from that.</summary>
/// <param name="Name">The hash of its whole path, without what comes after the dot if that's one the game has a number for.</param>
/// <param name="Kind">That number.</param>
/// <param name="Marks">See the constants.</param>
/// <param name="Key">Which key it's locked with, and <paramref name="How"/> says which parts of it are.</param>
/// <param name="Offset">Bytes from the start of the file on disk, however many archives are in between.</param>
/// <param name="Stored">Bytes it takes there.</param>
/// <param name="A">Bytes it has once it's unpacked. For a resource, those of its first part.</param>
/// <param name="B">For a resource, those of its second part.</param>
internal readonly record struct Rpf8Entry( uint Name, byte Kind, byte Marks, byte Key, byte How, long Offset, int Stored, uint A, uint B )
{
	public const byte Resource = 1, Signed = 2, Deflated = 4, Oodled = 8;
	public bool IsResource => (Marks & Resource) != 0;
	public bool IsPacked => (Marks & (Deflated | Oodled)) != 0;
	public bool IsArchive => Kind == Rpf8Archive.ArchiveKind;
	/// <summary>Whether it's in the archive just as it is, so any part of it can be read alone.</summary>
	public bool IsPlain => Key == 0xFF && !IsPacked && !IsResource;
	/// <summary>Bytes it has once it's open.</summary>
	public long Length => IsResource ? (long)(A & ~15u) + (B & ~15u) : A;
	/// <summary>Which version of its format a resource has.</summary>
	public int Version => (int)((A & 15) << 4 | B & 15);
}

/// <summary>Reads Red Dead Redemption 2's RPF8 archives.</summary>
internal static class Rpf8Archive
{
	const uint Magic = 0x52504638;
	const int HeaderSize = 16, SignatureSize = 256, EntrySize = 24, MaxEntries = 2_000_000, MaxFileBytes = 512 * 1024 * 1024;
	public const byte ArchiveKind = 0;
	/// <summary>The first word of a resource, as the rest of the mount gets one: with both sizes behind it and never packed.</summary>
	public const uint ResourceMagic = 0x38435352;

	/// <summary>What comes after the dot, by number.</summary>
	static readonly string[] kinds = ["rpf", "ymf", "ydr", "yft", "ydd", "ytd", "ybn", "ybd", "ypd", "ybs", "ysd", "ymt", "ysc", "ycs"];
	static readonly string[] moreKinds = ["mrf", "cut", "gfx", "ycd", "yld", "ypmd", "ypm", "yed", "ypt", "ymap", "ytyp", "ych", "yldb", "yjd", "yad", "ynv", "yhn", "ypl", "ynd", "yvr", "ywr", "ynh", "yfd", "yas"];

	public static string KindName( byte kind ) => kind < kinds.Length ? kinds[kind] : kind >= 64 && kind - 64 < moreKinds.Length ? moreKinds[kind - 64] : "";
	/// <summary>The number of an extension, or 255 if it has none. Those are part of what's hashed.</summary>
	public static byte KindOf( ReadOnlySpan<char> extension )
	{
		if ( extension.Length > 0 && extension[0] == '.' ) extension = extension[1..];
		for ( var i = 0; i < kinds.Length; i++ ) if ( extension.Equals( kinds[i], StringComparison.OrdinalIgnoreCase ) ) return (byte)i;
		for ( var i = 0; i < moreKinds.Length; i++ ) if ( extension.Equals( moreKinds[i], StringComparison.OrdinalIgnoreCase ) ) return (byte)(64 + i);
		return 255;
	}

	/// <param name="start">Where in the file the archive begins, and how many bytes it is.</param>
	public static List<Rpf8Entry> Read( Stream stream, long start, long length, Rpf8Keys keys )
	{
		if ( start < 0 || length < HeaderSize + SignatureSize || start + length > stream.Length ) throw new RageFormatException( "RPF8 is outside its file" );
		var header = new byte[HeaderSize];
		stream.Position = start;
		stream.ReadExactly( header );
		if ( BinaryPrimitives.ReadUInt32LittleEndian( header ) != Magic ) throw new RageFormatException( "archive is not RPF8" );
		var count = BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan( 4 ) );
		int key = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 12 ) ), platform = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 14 ) );
		if ( platform != 'y' ) throw new RageFormatException( "RPF8 is for something other than a PC" );
		if ( count > MaxEntries || HeaderSize + SignatureSize + (long)count * EntrySize > length ) throw new RageFormatException( $"RPF8 has an unreasonable list ({count} entries)" );
		var list = new byte[count * EntrySize];
		stream.Position = start + HeaderSize + SignatureSize;
		stream.ReadExactly( list );
		if ( key != 0xFF ) { var run = keys.Start( key ); keys.Open( list, ref run ); }
		var result = new List<Rpf8Entry>( (int)count );
		for ( var i = 0; i < count; i++ )
		{
			var e = list.AsSpan( i * EntrySize, EntrySize );
			ulong a = BinaryPrimitives.ReadUInt64LittleEndian( e ), b = BinaryPrimitives.ReadUInt64LittleEndian( e[8..] ), c = BinaryPrimitives.ReadUInt64LittleEndian( e[16..] );
			var kind = (byte)(a >> 48);
			if ( kind == 0xFE ) continue;
			int packed = (int)(b >> 59), stored = (int)(b & 0x0FFFFFFF) << 4;
			var offset = (long)(b >> 28 & 0x7FFFFFFF) << 4;
			var resource = (a >> 56 & 1) != 0;
			if ( packed > 2 || (a >> 58) != 0 || offset + (packed == 0 && !resource ? 0 : stored) > length || !resource && c > uint.MaxValue ) throw new RageFormatException( "RPF8 has a list that makes no sense (wrong key?)" );
			result.Add( new( (uint)a, kind, (byte)((resource ? Rpf8Entry.Resource : 0) | ((a >> 57 & 1) != 0 ? Rpf8Entry.Signed : 0) | (packed == 1 ? Rpf8Entry.Deflated : packed == 2 ? Rpf8Entry.Oodled : 0)),
				(byte)(a >> 40), (byte)(a >> 32), start + offset, stored, (uint)c, resource ? (uint)(c >> 32) : 0 ) );
		}
		return result;
	}

	/// <summary>A whole file. A resource comes unpacked, behind a header of sixteen bytes that says how big its parts are.</summary>
	public static byte[] ReadFile( Stream stream, in Rpf8Entry entry, Rpf8Keys keys ) => Read( stream, entry, keys, borrow: false ).Block;

	/// <summary>The same in a block from <see cref="RagePool"/>, which can be longer than the file.</summary>
	public static (byte[] Block, int Size) Borrow( Stream stream, in Rpf8Entry entry, Rpf8Keys keys ) => Read( stream, entry, keys, borrow: true );

	/// <summary>
	/// The front of a file, in a block from <see cref="RagePool"/>. A resource begins with everything but its pictures or
	/// meshes, so this is a quick way to find out what's in one.
	/// </summary>
	/// <param name="most">How much of it is wanted. There can be more.</param>
	public static (byte[] Block, int Size) Front( Stream stream, in Rpf8Entry entry, Rpf8Keys keys, long most )
	{
		var length = entry.Length;
		// Only whole blocks can be unpacked
		most = Math.Min( length, (most + OodleDecoder.Step - 1) / OodleDecoder.Step * OodleDecoder.Step );
		if ( most >= length || (entry.Marks & Rpf8Entry.Oodled) == 0 ) return Borrow( stream, entry, keys );
		var from = entry.Offset;
		long stored = entry.Stored;
		if ( (entry.Marks & Rpf8Entry.Signed) != 0 ) stored -= 256;
		if ( entry.IsResource ) { from += 16; stored -= 16; }
		if ( stored < 0 || most > MaxFileBytes || from + stored > stream.Length ) throw new RageFormatException( $"{entry.Name:X8} has an unreasonable size ({entry.Stored}, {length})" );
		// Packing never makes a block more than a few bytes longer
		var some = (int)Math.Min( stored, most + (most >> 17) * 16 + 31 & ~15L );
		var head = entry.IsResource ? 16 : 0;
		var data = RagePool.Rent( some );
		var result = RagePool.Rent( head + (int)most );
		try
		{
			stream.Position = from;
			stream.ReadExactly( data, 0, some );
			if ( entry.Key != 0xFF ) keys.OpenFile( data.AsSpan( 0, some ), stored, entry.Key, entry.How, entry.IsResource ? 0x80000 : 0x2000 );
			OodleDecoder.Decode( data.AsSpan( 0, some ), result, head, (int)most, length );
		}
		finally { RagePool.Return( data ); }
		if ( head > 0 ) WriteHeader( result, entry );
		return (result, head + (int)most);
	}

	static void WriteHeader( byte[] file, in Rpf8Entry entry )
	{
		BinaryPrimitives.WriteUInt32LittleEndian( file, ResourceMagic );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 4 ), (uint)entry.Version );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 8 ), entry.A & ~15u );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 12 ), entry.B & ~15u );
	}

	static (byte[] Block, int Size) Read( Stream stream, in Rpf8Entry entry, Rpf8Keys keys, bool borrow )
	{
		var length = entry.Length;
		var from = entry.Offset;
		long stored = entry.Stored;
		if ( (entry.Marks & Rpf8Entry.Signed) != 0 ) stored -= 256;
		if ( entry.IsResource ) { from += 16; stored -= 16; }
		var head = entry.IsResource ? 16 : 0;
		// What isn't packed can take up more than it is
		if ( !entry.IsPacked ) stored = Math.Min( stored, length );
		if ( stored < 0 || length > MaxFileBytes || stored > MaxFileBytes || from + stored > stream.Length ) throw new RageFormatException( $"{entry.Name:X8} has an unreasonable size ({entry.Stored}, {length})" );
		var size = head + (int)length;
		var result = borrow ? RagePool.Rent( size ) : new byte[size];
		var data = entry.IsPacked ? RagePool.Rent( (int)stored ) : result;
		var at = entry.IsPacked ? 0 : head;
		try
		{
			stream.Position = from;
			stream.ReadExactly( data, at, (int)stored );
			if ( entry.Key != 0xFF )
			{
				long step = entry.IsResource ? entry.IsPacked ? 0x80000 : length : entry.IsPacked ? 0x2000 : 0x1000;
				keys.OpenFile( data.AsSpan( at, (int)stored ), stored, entry.Key, entry.How, step );
			}
			if ( (entry.Marks & Rpf8Entry.Oodled) != 0 ) OodleDecoder.Decode( data.AsSpan( 0, (int)stored ), result, head, (int)length, length );
			else if ( (entry.Marks & Rpf8Entry.Deflated) != 0 )
			{
				using var inflate = new DeflateStream( new MemoryStream( data, 0, (int)stored, writable: false ), CompressionMode.Decompress );
				var read = 0;
				for ( int got; read < length && (got = inflate.Read( result, head + read, (int)length - read )) > 0; ) read += got;
				if ( read < length ) throw new RageFormatException( $"{entry.Name:X8} ends early" );
			}
		}
		catch ( InvalidDataException ) { throw new RageFormatException( $"{entry.Name:X8} is corrupt" ); }
		finally { if ( data != result ) RagePool.Return( data ); }
		if ( head > 0 ) WriteHeader( result, entry );
		return (result, size);
	}
}
