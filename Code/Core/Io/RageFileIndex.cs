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
		try { return RageResource.Load( block, size, pooled: true ); }
		catch ( RageFormatException e ) { throw new RageFormatException( $"{Source}: {e.Message}" ); }
		finally { RagePool.Return( block ); }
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
