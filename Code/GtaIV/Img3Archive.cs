using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Gta4SBoxCompatibility.Mounting;

/// <summary>Read-only IMG3 index. Some builds encrypt the header and table with the archive key; bodies never are.</summary>
internal static class Img3Archive
{
	private const uint Magic = 0xA94E2A52;
	private const uint Version = 3;
	private const int HeaderSize = 20;
	private const int EntrySize = 16;
	private const int SectorSize = 2048;
	private const uint MaxEntryCount = 1_000_000;
	private const uint MaxTableSize = 512 * 1024 * 1024;

	private const uint ResourceFlagMask = 0xC0000000;

	public static Img3Index ReadIndex( Stream stream, Func<byte[]> key = null )
	{
		using var table = OpenTable( stream, key );
		using var reader = new BinaryReader( table, Encoding.UTF8, leaveOpen: true );
		var magic = reader.ReadUInt32();
		var version = reader.ReadUInt32();
		var entryCount = reader.ReadUInt32();
		var tableSize = reader.ReadUInt32();
		var entrySize = reader.ReadUInt16();
		_ = reader.ReadUInt16(); // Unknown/reserved field.

		if ( magic != Magic )
			throw new Gta4ArchiveFormatException( "not an IMG3 archive, or it's encrypted with an unknown key" );
		if ( version != Version )
			throw new Gta4ArchiveFormatException( $"unexpected IMG version {version}" );
		if ( entrySize != EntrySize )
			throw new Gta4ArchiveFormatException( $"unexpected IMG3 entry size {entrySize}" );
		if ( entryCount > MaxEntryCount || tableSize > MaxTableSize )
			throw new Gta4ArchiveFormatException( "directory table exceeds safe limits" );

		var entriesBytes = checked( (long)entryCount * entrySize );
		if ( entriesBytes > tableSize || HeaderSize + (long)tableSize > stream.Length )
			throw new Gta4ArchiveFormatException( "directory table is outside the archive" );

		var rawEntries = new List<Img3Entry>( checked( (int)entryCount ) );
		for ( uint i = 0; i < entryCount; i++ )
		{
			var declaredSizeOrFlags = reader.ReadUInt32();
			var resourceType = reader.ReadUInt32();
			var offsetBlocks = reader.ReadUInt32();
			var usedBlocks = reader.ReadUInt16();
			_ = reader.ReadUInt16(); // Padding.

			var offset = checked( (long)offsetBlocks * SectorSize );
			var allocatedBytes = checked( (long)usedBlocks * SectorSize );
			var isEmptyEntry = allocatedBytes == 0 && offsetBlocks == 0;
			if ( !isEmptyEntry && ( offset < HeaderSize + (long)tableSize || offset > stream.Length || allocatedBytes > stream.Length - offset ) )
				throw new Gta4ArchiveFormatException( $"entry {i} points outside the archive" );

			rawEntries.Add( new Img3Entry( string.Empty, declaredSizeOrFlags, resourceType, offset, usedBlocks ) );
		}

		var nameBytesLength = checked( (int)( tableSize - entriesBytes ) );
		var nameBytes = reader.ReadBytes( nameBytesLength );
		if ( nameBytes.Length != nameBytesLength )
			throw new Gta4ArchiveFormatException( "truncated IMG3 name table" );

		var names = Encoding.UTF8.GetString( nameBytes ).Split( '\0' );
		if ( names.Length < rawEntries.Count )
			throw new Gta4ArchiveFormatException( "IMG3 name table has fewer names than entries" );

		var entries = new List<Img3Entry>( rawEntries.Count );
		for ( var i = 0; i < rawEntries.Count; i++ )
		{
			if ( string.IsNullOrWhiteSpace( names[i] ) )
				throw new Gta4ArchiveFormatException( $"entry {i} has an empty name" );

			var name = NormalizeEntryName( names[i] );
			var raw = rawEntries[i];
			if ( name is null )
				continue;

			// Resources keep their page flags in the size word and are measured in blocks, other files give an exact size.
			// The type can't tell them apart: animations are resources of type 1.
			var allocated = (long)raw.UsedBlocks * SectorSize;
			var length = ( raw.SizeOrFlags & ResourceFlagMask ) != 0 ? allocated : Math.Min( raw.SizeOrFlags, allocated );
			var rawLength = (int)length;
			entries.Add( raw with { Name = name, RawLength = rawLength } );
		}

		return new Img3Index( entries );
	}

	/// <summary>Returns the header and table in plain form, decrypting them when the magic isn't readable.</summary>
	private static Stream OpenTable( Stream stream, Func<byte[]> key )
	{
		if ( !stream.CanRead || !stream.CanSeek )
			throw new Gta4ArchiveFormatException( "the virtual archive stream must be readable and seekable" );
		if ( stream.Length < HeaderSize )
			throw new Gta4ArchiveFormatException( "file is shorter than an IMG3 header" );

		stream.Position = 0;
		var header = new byte[HeaderSize];
		stream.ReadExactly( header );
		var encrypted = BitConverter.ToUInt32( header, 0 ) != Magic;
		var archiveKey = encrypted ? key?.Invoke() : null;
		if ( archiveKey is not null )
			DecryptBlocks( header, archiveKey );

		// Leave unreadable headers alone, the caller reports them
		var tableSize = BitConverter.ToUInt32( header, 0 ) == Magic ? BitConverter.ToUInt32( header, 12 ) : 0;
		if ( tableSize > MaxTableSize || HeaderSize + (long)tableSize > stream.Length )
			throw new Gta4ArchiveFormatException( "directory table is outside the archive" );

		var plain = new byte[HeaderSize + (int)tableSize];
		header.CopyTo( plain, 0 );
		var table = new byte[(int)tableSize];
		stream.ReadExactly( table );
		if ( archiveKey is not null )
			DecryptBlocks( table, archiveKey );
		table.CopyTo( plain, HeaderSize );
		return new MemoryStream( plain, writable: false );
	}

	/// <summary>Only whole AES blocks are encrypted, a short tail is stored as is.</summary>
	private static void DecryptBlocks( byte[] data, byte[] key )
	{
		var length = data.Length & ~15;
		if ( length > 0 )
			Rpf2Aes256.DecryptRepeatedEcb( data.AsSpan( 0, length ).ToArray(), key, 16 ).CopyTo( data, 0 );
	}

	private static string NormalizeEntryName( string name )
	{
		var normalized = name.Replace( '\\', '/' );
		if ( string.IsNullOrWhiteSpace( normalized ) || normalized.StartsWith( '/' ) || normalized.Contains( ':' ) )
			return null;

		var segments = normalized.Split( '/' );
		if ( segments.Any( segment => segment is "" or "." or ".." ) )
			return null;

		return normalized;
	}
}

internal sealed record Img3Index( IReadOnlyList<Img3Entry> Entries );

internal sealed record Img3Entry( string Name, uint SizeOrFlags, uint ResourceType, long Offset, ushort UsedBlocks )
{
	public int RawLength { get; init; }
}

internal sealed class Gta4ArchiveFormatException : IOException
{
	public Gta4ArchiveFormatException( string message ) : base( message ) { }
}
