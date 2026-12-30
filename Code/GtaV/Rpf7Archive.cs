using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.GtaV;

/// <summary>One file in an archive.</summary>
/// <param name="Path">Folders and all, in lower case.</param>
/// <param name="Offset">Bytes from the start of the file on disk, however many archives are in between.</param>
/// <param name="Stored">Bytes it takes there. The most that can be written down means the file says itself.</param>
/// <param name="Length">Bytes it has once it's unpacked, or nothing for a resource.</param>
/// <param name="Virtual">For a resource, the two numbers that say how big its parts are.</param>
internal readonly record struct Rpf7Entry( string Path, long Offset, int Stored, uint Length, bool IsPacked, bool IsLocked, bool IsResource, uint Virtual, uint Physical )
{
	public string Name => Path[(Path.LastIndexOf( '/' ) + 1)..];
	/// <summary>Another archive, which are never packed.</summary>
	public bool IsArchive => !IsResource && !IsPacked && Path.EndsWith( ".rpf", StringComparison.Ordinal );
}

/// <summary>Reads GTA V's RPF7 archives, which are full of others of the same kind.</summary>
internal static class Rpf7Archive
{
	const uint Magic = 0x52504637, Open = 0x4E45504F, LockedByMain = 0x0FFFFFF9, LockedByName = 0x0FEFFFFF, Folder = 0x7FFFFF00;
	const int HeaderSize = 16, EntrySize = 16, Block = 512, MaxEntries = 1_000_000, MaxNames = 64 * 1024 * 1024, MaxFileBytes = 512 * 1024 * 1024;
	const int Endless = 0xFFFFFF;

	/// <param name="start">Where in the file the archive begins, and how many bytes it is.</param>
	/// <param name="name">What it's called, which decides which key opens it.</param>
	public static List<Rpf7Entry> Read( Stream stream, long start, long length, string name, Rpf7Keys keys )
	{
		if ( start < 0 || length < HeaderSize || start + length > stream.Length ) throw new RageFormatException( "RPF7 is outside its file" );
		var header = new byte[HeaderSize];
		stream.Position = start;
		stream.ReadExactly( header );
		uint At( ReadOnlySpan<byte> from, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( from[at..] );
		if ( At( header, 0 ) != Magic ) throw new RageFormatException( "archive is not RPF7" );
		uint count = At( header, 4 ), names = At( header, 8 ), locked = At( header, 12 );
		// What's left over is how names are packed into fewer bits, which only other platforms do
		var shift = (int)(names >> 28) & 7;
		names &= 0x0FFFFFFF;
		if ( count is 0 or > MaxEntries || names > MaxNames || HeaderSize + (long)count * EntrySize + names > length ) throw new RageFormatException( $"RPF7 has an unreasonable list ({count} entries)" );
		byte[] list = new byte[count * EntrySize], text = new byte[names];
		stream.ReadExactly( list );
		stream.ReadExactly( text );
		switch ( locked )
		{
			case 0 or Open: break;
			case LockedByMain:
				list = keys.OpenMain( list );
				text = keys.OpenMain( text );
				break;
			default:
				keys.OpenNamed( list, name, (uint)length );
				keys.OpenNamed( text, name, (uint)length );
				break;
		}

		var result = new List<Rpf7Entry>();
		if ( At( list, 4 ) != Folder ) throw new RageFormatException( "RPF7 doesn't start with a folder (wrong key?)" );
		string NameAt( uint offset )
		{
			var from = (long)offset << shift;
			if ( from >= text.Length ) throw new RageFormatException( "RPF7 name is outside its list" );
			var rest = text.AsSpan( (int)from );
			var end = rest.IndexOf( (byte)0 );
			return Encoding.Latin1.GetString( end < 0 ? rest : rest[..end] ).ToLowerInvariant();
		}

		var folders = new Queue<(int Index, string Path)>();
		folders.Enqueue( (0, "") );
		var seen = new bool[count];
		while ( folders.TryDequeue( out var folder ) )
		{
			var own = list.AsSpan( folder.Index * EntrySize, EntrySize );
			uint first = At( own, 8 ), children = At( own, 12 );
			if ( (long)first + children > count ) throw new RageFormatException( "RPF7 folder points outside the list" );
			for ( var i = (int)first; i < first + children; i++ )
			{
				if ( seen[i] ) throw new RageFormatException( "RPF7 has something in two folders" );
				seen[i] = true;
				var e = list.AsSpan( i * EntrySize, EntrySize );
				if ( At( e, 4 ) == Folder ) { folders.Enqueue( (i, $"{folder.Path}{NameAt( At( e, 0 ) )}/") ); continue; }
				int stored = e[2] | e[3] << 8 | e[4] << 16, place = e[5] | e[6] << 8 | e[7] << 16;
				var resource = (place & 0x800000) != 0;
				var offset = start + (long)(place & 0x7FFFFF) * Block;
				uint a = At( e, 8 ), b = At( e, 12 );
				// Only what's packed says how long it is that way
				var packed = !resource && stored > 0;
				var size = packed || resource ? stored : (int)Math.Min( a, int.MaxValue );
				if ( offset + (stored == Endless ? 0 : (long)(packed || resource ? stored : a)) > start + length ) throw new RageFormatException( "RPF7 file is outside the archive" );
				var path = folder.Path + NameAt( (uint)(e[0] | e[1] << 8) );
				result.Add( resource ? new( path, offset, size, 0, true, path.EndsWith( ".ysc", StringComparison.Ordinal ), true, a, b ) : new( path, offset, size, a, packed, b == 1, false, 0, 0 ) );
			}
		}
		return result;
	}

	/// <summary>A whole file. A resource gets back the header that archives only have in their list.</summary>
	public static byte[] ReadFile( Stream stream, in Rpf7Entry entry, Rpf7Keys keys ) => Read( stream, entry, keys, borrow: false ).Block;

	/// <summary>The same in a block from <see cref="RagePool"/>, which can be longer than the file.</summary>
	public static (byte[] Block, int Size) Borrow( Stream stream, in Rpf7Entry entry, Rpf7Keys keys ) => Read( stream, entry, keys, borrow: true );

	static (byte[] Block, int Size) Read( Stream stream, in Rpf7Entry entry, Rpf7Keys keys, bool borrow )
	{
		var size = entry.Stored;
		if ( entry.IsResource && size == Endless )
		{
			var header = new byte[16];
			stream.Position = entry.Offset;
			stream.ReadExactly( header );
			size = header[7] | header[14] << 8 | header[5] << 16 | header[2] << 24;
		}
		if ( size is < 0 or > MaxFileBytes || entry.Offset + size > stream.Length ) throw new RageFormatException( $"'{entry.Path}' has an unreasonable size ({size})" );
		// What's packed is only needed here
		var data = borrow || !entry.IsResource && entry.IsPacked ? RagePool.Rent( size ) : new byte[size];
		stream.Position = entry.Offset;
		stream.ReadExactly( data, 0, size );
		if ( entry.IsResource )
		{
			if ( size < 16 ) throw new RageFormatException( $"'{entry.Path}' is too short" );
			if ( entry.IsLocked ) keys.OpenNamed( data.AsSpan( 16, size - 16 ), entry.Name, (uint)size );
			RageResource.WriteHeader( data, entry.Virtual, entry.Physical );
			return (data, size);
		}
		if ( entry.IsLocked ) keys.OpenNamed( data.AsSpan( 0, size ), entry.Name, entry.Length );
		if ( !entry.IsPacked ) return (data, size);
		if ( entry.Length > MaxFileBytes ) throw new RageFormatException( $"'{entry.Path}' has an unreasonable size ({entry.Length})" );
		var length = (int)entry.Length;
		var result = borrow ? RagePool.Rent( length ) : new byte[length];
		var read = 0;
		try
		{
			using var inflate = new DeflateStream( new MemoryStream( data, 0, size, writable: false ), CompressionMode.Decompress );
			for ( int got; read < length && (got = inflate.Read( result, read, length - read )) > 0; ) read += got;
		}
		catch ( InvalidDataException ) { throw new RageFormatException( $"'{entry.Path}' is corrupt" ); }
		finally { RagePool.Return( data ); }
		if ( read < length ) throw new RageFormatException( $"'{entry.Path}' ends early" );
		return (result, length);
	}
}
