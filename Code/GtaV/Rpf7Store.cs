using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.GtaV;

/// <summary>
/// Where every file of GTA V is. There are hundreds of thousands in thousands of archives inside each other, so what's kept
/// of each is as little as possible, and it's only made into a <see cref="RageFile"/> once somebody wants it.
/// </summary>
internal sealed class Rpf7Store( IRageStorage storage, Rpf7Keys keys )
{
	/// <summary>An archive on disk, or one inside another.</summary>
	/// <param name="Disk">The file it's in.</param>
	/// <param name="Path">Where in that it is, with the names of the archives in between.</param>
	sealed record Archive( string Disk, string Path, long Start, long Length, int Rank );

	/// <summary>One file. Names are kept apart, one after the other.</summary>
	readonly record struct Slot( int NameAt, ushort NameLength, ushort Marks, int Owner, int Stored, long Offset, uint A, uint B );
	const ushort Packed = 1, Locked = 2, Resource = 4;

	readonly List<Archive> archives = [];
	readonly List<Slot> slots = [];
	byte[] names = new byte[1 << 20];
	int named;
	/// <summary>For looking them up by name: the hash of each, and which it is. Sorted, and of those with the same name the one to go by comes last.</summary>
	ulong[] order;
	int[] which;
	/// <summary>Archives that haven't been opened yet, as nothing has needed what's in them.</summary>
	readonly List<Archive> closed = [];
	readonly Dictionary<string, List<int>> folders = new( StringComparer.OrdinalIgnoreCase );
	readonly object gate = new();

	public int Count => slots.Count;
	public int Archives => archives.Count;
	/// <summary>Another number once any of the archives has changed, or more of them have been opened.</summary>
	public ulong Mark
	{
		get
		{
			var mark = 14695981039346656037ul;
			void Mix( ulong v ) { for ( var i = 0; i < 8; i++, v >>= 8 ) mark = (mark ^ (v & 0xFF)) * 1099511628211; }
			lock ( gate ) foreach ( var x in archives ) { Mix( RageHash.Of( x.Disk ) ); Mix( RageHash.Of( x.Path ) ); Mix( (ulong)x.Start ); Mix( (ulong)x.Length ); }
			return mark;
		}
	}
	/// <summary>What couldn't be opened, and why.</summary>
	public List<string> Problems { get; } = [];

	/// <summary>Opens an archive on disk.</summary>
	/// <param name="rank">Which wins when two have a file by the same name. The higher one does.</param>
	/// <param name="open">Which of the archives in it to open too, by their path. The rest can be opened later.</param>
	public void Add( string path, int rank, Func<string, bool> open )
	{
		using var stream = storage.Open( path );
		lock ( gate ) Open( stream, new( path, "", 0, stream.Length, rank ), open );
		order = null;
	}

	/// <summary>Opens more of the archives inside others.</summary>
	/// <returns>How many.</returns>
	public int OpenMore( Func<string, bool> open )
	{
		lock ( gate )
		{
			var wanted = closed.Where( x => open( $"{x.Disk}/{x.Path}" ) ).ToArray();
			if ( wanted.Length == 0 ) return 0;
			closed.RemoveAll( wanted.ToHashSet().Contains );
			foreach ( var group in wanted.GroupBy( x => x.Disk ) )
			{
				using var stream = storage.Open( group.Key );
				foreach ( var archive in group.OrderBy( x => x.Start ) ) Open( stream, archive, open );
			}
			order = null;
			return wanted.Length;
		}
	}

	void Open( Stream stream, Archive archive, Func<string, bool> open )
	{
		var name = archive.Path.Length == 0 ? archive.Disk : archive.Path;
		List<Rpf7Entry> entries;
		try { entries = Rpf7Archive.Read( stream, archive.Start, archive.Length, name[(name.LastIndexOf( '/' ) + 1)..].ToLowerInvariant(), keys ); }
		catch ( Exception e ) when ( e is IOException ) { Problems.Add( $"{archive.Disk}/{archive.Path}: {e.Message}" ); return; }
		var owner = archives.Count;
		archives.Add( archive );
		var inside = new List<Archive>();
		foreach ( var entry in entries )
		{
			if ( entry.IsArchive )
			{
				var own = new Archive( archive.Disk, archive.Path.Length == 0 ? entry.Path : $"{archive.Path}/{entry.Path}", entry.Offset, entry.Stored, archive.Rank );
				(open( $"{own.Disk}/{own.Path}" ) ? inside : closed).Add( own );
				continue;
			}
			Keep( entry, owner );
		}
		foreach ( var next in inside.OrderBy( x => x.Start ) ) Open( stream, next, open );
	}

	string last;
	List<int> inLast;

	void Keep( in Rpf7Entry entry, int owner )
	{
		var length = Encoding.Latin1.GetByteCount( entry.Path );
		if ( length > ushort.MaxValue ) return;
		if ( named + length > names.Length ) Array.Resize( ref names, Math.Max( names.Length * 2, named + length ) );
		Encoding.Latin1.GetBytes( entry.Path, names.AsSpan( named ) );
		var marks = (ushort)((entry.IsPacked ? Packed : 0) | (entry.IsLocked ? Locked : 0) | (entry.IsResource ? Resource : 0));
		if ( entry.Path.LastIndexOf( '/' ) is var cut and > 0 )
		{
			// They come one folder after the other
			if ( last is null || !entry.Path.AsSpan( 0, cut ).SequenceEqual( last ) )
			{
				last = entry.Path[..cut];
				if ( !folders.TryGetValue( last, out inLast ) ) folders[last] = inLast = [];
			}
			inLast.Add( slots.Count );
		}
		slots.Add( new( named, (ushort)length, marks, owner, entry.Stored, entry.Offset, entry.IsResource ? entry.Virtual : entry.Length, entry.Physical ) );
		named += length;
	}

	string PathOf( in Slot slot ) => Encoding.Latin1.GetString( names, slot.NameAt, slot.NameLength );

	/// <summary>Files are looked up by the hash of what they're called up to the dot, and what comes after it.</summary>
	static ulong Key( uint name, ReadOnlySpan<char> extension )
	{
		uint kind = 0;
		foreach ( var c in extension ) if ( c != '.' ) kind = kind * 37 + char.ToLowerInvariant( c );
		return (ulong)name << 32 | kind;
	}

	/// <summary>Straight from the names as they're kept, as making a text of each of hundreds of thousands is a hundred megabytes to throw away.</summary>
	void Sort()
	{
		if ( order is not null ) return;
		var made = new ulong[slots.Count];
		var list = new int[slots.Count];
		Span<char> after = stackalloc char[16];
		for ( var i = 0; i < list.Length; i++ )
		{
			var path = names.AsSpan( slots[i].NameAt, slots[i].NameLength );
			var dot = path.LastIndexOf( (byte)'.' );
			if ( dot < 0 || dot < path.LastIndexOf( (byte)'/' ) ) dot = path.Length;
			var extension = path[dot..];
			if ( extension.Length > after.Length ) extension = extension[..after.Length];
			for ( var k = 0; k < extension.Length; k++ ) after[k] = (char)extension[k];
			(made[i], list[i]) = (Key( RageHash.Of( path[..dot] ), after[..extension.Length] ), i);
		}
		Array.Sort( made, list );
		// By which wins and then by which came later, for those with the same name
		for ( int i = 0, end; i < list.Length; i = end )
		{
			for ( end = i + 1; end < list.Length && made[end] == made[i]; end++ ) { }
			if ( end - i > 1 ) list.AsSpan( i, end - i ).Sort( ( a, b ) => archives[slots[a].Owner].Rank is var x && archives[slots[b].Owner].Rank is var y && x != y ? x.CompareTo( y ) : a.CompareTo( b ) );
		}
		(which, order) = (list, made);
	}

	int IndexOf( uint name, ReadOnlySpan<char> extension )
	{
		lock ( gate )
		{
			Sort();
			var key = Key( name, extension );
			// The last with this name
			int low = 0, high = order.Length;
			while ( low < high ) { var middle = low + high >> 1; if ( order[middle] <= key ) low = middle + 1; else high = middle; }
			return low > 0 && order[low - 1] == key ? which[low - 1] : -1;
		}
	}

	/// <param name="name">With the folders in front of it, if it's in any inside its archive.</param>
	public RageFile Find( string name, string extension ) => name is null ? null : Find( RageHash.Of( name ), extension );
	public RageFile Find( uint name, string extension ) => IndexOf( name, extension ) is >= 0 and var i ? Make( i ) : null;
	/// <summary>All of the files by a name, with the one to go by last. The game's additions call their lists the same, and each has only its own things on it.</summary>
	public List<RageFile> Every( string name, string extension )
	{
		var found = new List<RageFile>();
		if ( !Has( name, extension ) ) return found;
		lock ( gate )
		{
			var key = Key( RageHash.Of( name ), extension );
			var first = Array.BinarySearch( order, key );
			while ( first > 0 && order[first - 1] == key ) first--;
			for ( ; first < order.Length && order[first] == key; first++ ) found.Add( Make( which[first] ) );
		}
		return found;
	}
	public bool Has( string name, string extension ) => name is not null && IndexOf( RageHash.Of( name ), extension ) >= 0;

	/// <summary>What a model is called, from the hash of that, or null if there's nothing by any such name.</summary>
	public string NameOf( uint name )
	{
		lock ( gate )
		{
			Sort();
			var key = (ulong)name << 32;
			int low = 0, high = order.Length;
			while ( low < high ) { var middle = low + high >> 1; if ( order[middle] < key ) low = middle + 1; else high = middle; }
			if ( low >= order.Length || order[low] >> 32 != name ) return null;
			var path = PathOf( slots[which[low]] );
			return path.LastIndexOf( '.' ) is var dot and > 0 ? path[..dot] : path;
		}
	}

	/// <summary>Everything in a folder, by what it's called there. Of those by the same name, the one to go by.</summary>
	public RageFileIndex Folder( string folder )
	{
		var result = new RageFileIndex();
		lock ( gate )
			if ( folders.TryGetValue( folder, out var list ) )
				foreach ( var i in list.OrderBy( x => archives[slots[x].Owner].Rank ).ThenBy( x => x ) ) result.Add( Make( i ) );
		return result;
	}
	public bool HasFolder( string folder ) => folders.ContainsKey( folder );

	/// <summary>The names of all there are of a kind, with the path of the archive each is in. Slow.</summary>
	public IEnumerable<(string Archive, string Path)> All( string extension )
	{
		var end = Encoding.Latin1.GetBytes( extension );
		foreach ( var slot in slots )
			if ( names.AsSpan( slot.NameAt, slot.NameLength ).EndsWith( end ) ) yield return ($"{archives[slot.Owner].Disk}/{archives[slot.Owner].Path}", PathOf( slot ));
	}

	RageFile Make( int index )
	{
		var slot = slots[index];
		var archive = archives[slot.Owner];
		var path = PathOf( slot );
		return new( $"{archive.Disk}|{archive.Path}/{path}", path[(path.LastIndexOf( '/' ) + 1)..], () => Read( archive.Disk, slot, path ), () => Borrow( archive.Disk, slot, path ) )
		{
			// What's neither packed nor locked can be read from anywhere
			Part = (slot.Marks & (Resource | Packed | Locked)) != 0 ? null : ( from, into ) =>
			{
				if ( from < 0 || from + into.Length > slot.A ) throw new RageFormatException( $"'{path}' ends early" );
				using var stream = storage.Open( archive.Disk );
				stream.Position = slot.Offset + from;
				stream.ReadExactly( into );
			}
		};
	}

	byte[] Read( string disk, Slot slot, string path )
	{
		using var stream = storage.Open( disk );
		return Rpf7Archive.ReadFile( stream, EntryOf( slot, path ), keys );
	}

	(byte[], int) Borrow( string disk, Slot slot, string path )
	{
		using var stream = storage.Open( disk );
		return Rpf7Archive.Borrow( stream, EntryOf( slot, path ), keys );
	}

	static Rpf7Entry EntryOf( Slot slot, string path )
	{
		var resource = (slot.Marks & Resource) != 0;
		return new( path, slot.Offset, slot.Stored, resource ? 0 : slot.A, (slot.Marks & Packed) != 0, (slot.Marks & Locked) != 0, resource, resource ? slot.A : 0, slot.B );
	}

	public void Clear()
	{
		lock ( gate ) { archives.Clear(); slots.Clear(); closed.Clear(); folders.Clear(); (names, named, order, which, last) = ([], 0, null, null, null); }
	}
}
