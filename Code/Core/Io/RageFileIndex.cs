using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RageMounts.Core.Io;

/// <summary>Read-only access to an installed game. The mount wraps s&amp;box's filesystem, the probe tool wraps a folder.</summary>
internal interface IRageStorage
{
	bool FileExists( string path );
	bool DirectoryExists( string path );
	IEnumerable<string> Find( string folder, string pattern );
	Stream Open( string path );
}

/// <summary>One file inside an archive or loose on disk, read when it's needed.</summary>
internal sealed class RageFile
{
	readonly Func<byte[]> read;
	readonly Func<(byte[] Block, int Size)> borrow;

	/// <summary>Reads some of it into a place for that, from so far into it, or null if it's packed and has to be read whole.</summary>
	public Bite Part { get; init; }
	/// <summary>How big it is, for one that can be read that way.</summary>
	public long Length { get; init; }
	public delegate void Bite( long from, Span<byte> into );

	/// <summary>Archive path plus the path inside it.</summary>
	public string Source { get; }
	public string Name { get; }
	public string Stem { get; }
	public string Extension { get; }

	/// <param name="borrow">Reads it into a block from <see cref="RagePool"/>, if that can be done.</param>
	public RageFile( string source, string name, Func<byte[]> read, Func<(byte[] Block, int Size)> borrow = null )
	{
		Source = source;
		Name = name.ToLowerInvariant();
		Extension = Path.GetExtension( Name );
		Stem = Path.GetFileNameWithoutExtension( Name );
		this.read = read;
		this.borrow = borrow;
	}

	public byte[] Read() => read();
	public RageResource ReadResource()
	{
		try { return RageResource.Load( read() ); }
		catch ( RageFormatException e ) { throw new RageFormatException( $"{Source}: {e.Message}" ); }
	}
	/// <summary>Like <see cref="ReadResource"/>, for something that's done with it soon. Give the memory back by disposing of it.</summary>
	public RageResource OpenResource()
	{
		if ( borrow is null ) return ReadResource();
		var (block, size) = borrow();
		RageResource made = null;
		try { return made = RageResource.Load( block, size, pooled: true ); }
		catch ( RageFormatException e ) { throw new RageFormatException( $"{Source}: {e.Message}" ); }
		// One that was unpacked already is still in there, and gives it back itself
		finally { if ( made?.IsIn( block ) != true ) RagePool.Return( block ); }
	}
	/// <summary>Has a look at the file as it is. What it's shown is only there until it's done, and it can write over it.</summary>
	public T Look<T>( Glance<T> look )
	{
		if ( borrow is null ) return look( read() );
		var (block, size) = borrow();
		try { return look( block.AsSpan( 0, size ) ); }
		finally { RagePool.Return( block ); }
	}
	public delegate T Glance<T>( Span<byte> file );

	/// <summary>Reads something out of it, and gives back the memory it took right away. Whatever is read can't hold on to any of it.</summary>
	public T Take<T>( Func<RageResource, T> read )
	{
		using var resource = OpenResource();
		return read( resource );
	}
	public override string ToString() => Source;
}

/// <summary>Files by name. Anything added later replaces the same name, which is how update folders win.</summary>
internal sealed class RageFileIndex
{
	readonly Dictionary<string, RageFile> byName = new( StringComparer.OrdinalIgnoreCase );

	public int Count => byName.Count;
	public IEnumerable<RageFile> All => byName.Values;
	public void Add( RageFile file ) => byName[file.Name] = file;
	public void Clear() => byName.Clear();
	public RageFile Get( string name ) => name is not null && byName.TryGetValue( name, out var file ) ? file : null;
	public RageFile Get( string stem, string extension ) => Get( stem + extension );
	public IEnumerable<RageFile> WithExtension( string extension ) => byName.Values.Where( x => x.Extension == extension );
}
