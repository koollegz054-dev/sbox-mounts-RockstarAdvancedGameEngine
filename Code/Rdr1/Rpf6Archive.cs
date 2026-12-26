using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Gta4SBoxCompatibility.Mounting;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.Rdr1;

/// <summary>An RPF6 entry. Names are stored only as hashes, so <see cref="Path"/> depends on the name table.</summary>
internal sealed class Rpf6Entry
{
	public uint NameHash;
	public bool IsDirectory;
	public int FirstChild, ChildCount;
	public int Parent = -1;
	public long Offset;
	public int Size;
	public byte ResourceType;
	public bool IsResource, IsCompressed;
	public long LogicalSize;
}

/// <summary>Reads RDR1's RPF6 archives: big-endian, 20-byte entries, names as hashes and an AES-encrypted table.</summary>
internal sealed class Rpf6Archive
{
	const uint Magic = 0x52504636; // "RPF6"
	const int HeaderSize = 16, EntrySize = 20, MaxEntries = 1_000_000, MaxFileBytes = 256 * 1024 * 1024;

	public IReadOnlyList<Rpf6Entry> Entries { get; }
	Rpf6Archive( Rpf6Entry[] entries ) => Entries = entries;

	/// <summary>For entries whose name isn't known. Types used by several kinds of file have none.</summary>
	public static string ExtensionOf( byte resourceType ) => resourceType switch { 6 => ".was", 10 => ".wtd", 133 => ".wvd", 138 => ".wft", _ => "" };

	public static Rpf6Archive Read( Stream stream, byte[] key )
	{
		if ( stream.Length < HeaderSize ) throw new RageFormatException( "file is shorter than an RPF6 header" );
		var header = new byte[HeaderSize];
		stream.Position = 0;
		stream.ReadExactly( header );
		if ( BinaryPrimitives.ReadUInt32BigEndian( header ) != Magic ) throw new RageFormatException( "archive is not RPF6" );
		var count = BinaryPrimitives.ReadUInt32BigEndian( header.AsSpan( 4 ) );
		var encrypted = BinaryPrimitives.ReadUInt32BigEndian( header.AsSpan( 12 ) ) != 0;
		if ( count is 0 or > MaxEntries ) throw new RageFormatException( $"RPF6 has an unreasonable entry count ({count})" );

		var tableSize = ((int)count * EntrySize + 15) & ~15;
		if ( HeaderSize + (long)tableSize > stream.Length ) throw new RageFormatException( "RPF6 table is outside the archive" );
		var table = new byte[tableSize];
		stream.ReadExactly( table );
		if ( encrypted )
		{
			if ( key is null ) throw new RageFormatException( "RPF6 table is encrypted and no key was found in rdr.exe" );
			table = Rpf2Aes256.DecryptRepeatedEcb( table, key, 16 );
		}

		var entries = new Rpf6Entry[count];
		for ( var i = 0; i < entries.Length; i++ )
			entries[i] = ReadEntry( table.AsSpan( i * EntrySize, EntrySize ), i, entries.Length, stream.Length );
		if ( !entries[0].IsDirectory ) throw new RageFormatException( "RPF6 root is not a directory (wrong key?)" );

		for ( var i = 0; i < entries.Length; i++ )
		{
			if ( !entries[i].IsDirectory ) continue;
			for ( var c = entries[i].FirstChild; c < entries[i].FirstChild + entries[i].ChildCount; c++ )
			{
				// Children always follow their directory, which also rules out cycles
				if ( c <= i || entries[c].Parent >= 0 ) throw new RageFormatException( $"RPF6 directory {i} has invalid children" );
				entries[c].Parent = i;
			}
		}
		return new Rpf6Archive( entries );
	}

	static Rpf6Entry ReadEntry( ReadOnlySpan<byte> s, int index, int count, long archiveLength )
	{
		var hash = BinaryPrimitives.ReadUInt32BigEndian( s );
		var size = BinaryPrimitives.ReadUInt32BigEndian( s[4..] );
		var offset = BinaryPrimitives.ReadUInt32BigEndian( s[8..] );
		var flag1 = BinaryPrimitives.ReadUInt32BigEndian( s[12..] );

		if ( offset >> 24 == 0x80 )
		{
			var first = (int)(offset & 0x7FFFFFFF);
			var children = (int)(flag1 & 0x0FFFFFFF);
			if ( (long)first + children > count ) throw new RageFormatException( $"RPF6 directory {index} points outside the table" );
			return new Rpf6Entry { NameHash = hash, IsDirectory = true, FirstChild = first, ChildCount = children };
		}

		var resource = flag1 >> 31 != 0;
		var flag2 = BinaryPrimitives.ReadUInt32BigEndian( s[16..] );
		var entry = new Rpf6Entry
		{
			NameHash = hash,
			Size = (int)size,
			Offset = (resource ? offset & 0x7FFFFF00 : offset & 0x7FFFFFFF) * 8L,
			ResourceType = resource ? (byte)offset : (byte)0,
			IsResource = resource,
			IsCompressed = (flag1 >> 30 & 1) != 0 || (resource && flag2 >> 31 != 0),
			LogicalSize = flag1 & 0x3FFFFFFF
		};
		if ( size > MaxFileBytes || (size > 0 && entry.Offset + size > archiveLength) )
			throw new RageFormatException( $"RPF6 entry {index} points outside the archive" );
		return entry;
	}

	public static byte[] ReadPayload( Stream stream, Rpf6Entry entry )
	{
		var stored = new byte[entry.Size];
		stream.Position = entry.Offset;
		stream.ReadExactly( stored );
		if ( entry.IsResource || !entry.IsCompressed || stored.Length < 4 ) return stored;
		if ( BinaryPrimitives.ReadUInt32LittleEndian( stored ) == ZstdDecoder.Magic )
			return ZstdDecoder.Decompress( stored, (int)Math.Min( entry.LogicalSize, MaxFileBytes ) );

		using var inflate = new DeflateStream( new MemoryStream( stored, writable: false ), CompressionMode.Decompress );
		using var output = new MemoryStream();
		var buffer = new byte[65536];
		try
		{
			for ( int read; (read = inflate.Read( buffer, 0, buffer.Length )) > 0; )
			{
				if ( output.Length + read > MaxFileBytes ) throw new RageFormatException( "RPF6 entry expands beyond the read limit" );
				output.Write( buffer, 0, read );
			}
		}
		catch ( InvalidDataException ) { throw new RageFormatException( "RPF6 entry is corrupt" ); }
		return output.ToArray();
	}
}
