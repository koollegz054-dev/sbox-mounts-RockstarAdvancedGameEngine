using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.Rdr2;

/// <summary>
/// Where every file of Red Dead Redemption 2 is. Its archives don't say what anything's called, only a number made from that, so
/// everything's looked up by what it must be called. There are hundreds of thousands, so what's kept of each is as little as
/// possible.
/// </summary>
internal sealed class Rpf8Store( IRageStorage storage, Rpf8Keys keys )
{
	/// <summary>An archive on disk, or one inside another.</summary>
	/// <param name="Disk">The file it's in.</param>
	/// <param name="Name">The hash of what it's called there, or 0 for the file itself.</param>
	sealed record Archive( string Disk, uint Name, long Start, long Length, int Rank );
	readonly record struct Slot( Rpf8Entry Entry, int Owner );

	readonly List<Archive> archives = [];
	readonly List<Slot> slots = [];
	/// <summary>The hash of each and its kind, sorted, and which it is. Of those with the same name, the one to go by comes last.</summary>
	ulong[] order;
	int[] which;
	readonly object gate = new();
	static readonly byte textures = Rpf8Archive.KindOf( "ytd" );

	public int Count => slots.Count;
	public int Archives => archives.Count;
	/// <summary>What couldn't be opened, and why.</summary>
	public List<string> Problems { get; } = [];
	/// <summary>Another number once any of the archives has changed.</summary>
	public ulong Mark
	{
		get
		{
			var mark = 14695981039346656037ul;
			void Mix( ulong v ) { for ( var i = 0; i < 8; i++, v >>= 8 ) mark = (mark ^ (v & 0xFF)) * 1099511628211; }
			lock ( gate ) foreach ( var x in archives ) { Mix( RageHash.Of( x.Disk ) ); Mix( x.Name ); Mix( (ulong)x.Start ); Mix( (ulong)x.Length ); }
			return mark;
		}
	}

	/// <summary>Opens an archive on disk, and those inside it.</summary>
	/// <param name="rank">Which wins when two have a file by the same name. The higher one does.</param>
	/// <param name="keep">Which files matter, by the name of the archive they're right in, or 0 for the one on disk, and their kind.</param>
	public void Add( string path, int rank, Func<uint, byte, bool> keep )
	{
		using var stream = storage.Open( path );
		lock ( gate )
		{
			Open( stream, new( path, 0, 0, stream.Length, rank ), keep );
			order = null;
		}
	}

	void Open( Stream stream, Archive archive, Func<uint, byte, bool> keep )
	{
		List<Rpf8Entry> entries;
		try { entries = Rpf8Archive.Read( stream, archive.Start, archive.Length, keys ); }
		// A few in the updates are locked with keys that only come with playing online
		catch ( IOException e ) { Problems.Add( $"{archive.Disk}{(archive.Name == 0 ? "" : $"/{archive.Name:x8}")}: {e.Message}" ); return; }
		var owner = archives.Count;
		archives.Add( archive );
		List<Rpf8Entry> inside = null;
		foreach ( var entry in entries )
			if ( entry.IsArchive ) { if ( entry.Key == 0xFF && !entry.IsPacked ) (inside ??= []).Add( entry ); }
			else if ( keep( archive.Name, entry.Kind ) ) slots.Add( new( entry, owner ) );
		if ( inside is null ) return;
		foreach ( var next in inside.OrderBy( x => x.Offset ) ) Open( stream, new( archive.Disk, next.Name, next.Offset, next.Length, archive.Rank ), keep );
	}

	static ulong Key( uint name, byte kind ) => (ulong)name << 8 | kind;

	void Sort()
	{
		if ( order is not null ) return;
		var made = new ulong[slots.Count];
		var list = new int[slots.Count];
		for ( var i = 0; i < list.Length; i++ ) (made[i], list[i]) = (Key( slots[i].Entry.Name, slots[i].Entry.Kind ), i);
		Array.Sort( made, list );
		for ( int i = 0, end; i < list.Length; i = end )
		{
			for ( end = i + 1; end < list.Length && made[end] == made[i]; end++ ) { }
			if ( end - i < 2 ) continue;
			list.AsSpan( i, end - i ).Sort( ( a, b ) => archives[slots[a].Owner].Rank is var x && archives[slots[b].Owner].Rank is var y && x != y ? x.CompareTo( y ) : a.CompareTo( b ) );
			if ( (byte)made[i] != textures ) continue;
			// The same pictures are kept twice, once with twice as many dots each way. An update sometimes only has the smaller ones.
			for ( var other = end - 2; other >= i; other-- )
				if ( slots[list[other]].Entry.Length > slots[list[end - 1]].Entry.Length * 2 ) { (list[other], list[end - 1]) = (list[end - 1], list[other]); break; }
		}
		(which, order) = (list, made);
	}

	/// <returns>Where the first by this name is, or where it would be.</returns>
	int First( ulong key )
	{
		int low = 0, high = order.Length;
		while ( low < high ) { var middle = low + high >> 1; if ( order[middle] < key ) low = middle + 1; else high = middle; }
		return low;
	}

	int IndexOf( uint name, byte kind )
	{
		lock ( gate )
		{
			Sort();
			var key = Key( name, kind );
			var next = First( key + 1 );
			return next > 0 && order[next - 1] == key ? which[next - 1] : -1;
		}
	}

	/// <param name="name">With the folders in front of it, if it isn't in an archive inside another.</param>
	public RageFile Find( string name, string kind ) => name is null ? null : Make( IndexOf( RageHash.Of( name ), Rpf8Archive.KindOf( kind ) ), name );
	public RageFile Find( uint name, string kind ) => name == 0 ? null : Make( IndexOf( name, Rpf8Archive.KindOf( kind ) ), null );
	public bool Has( uint name, string kind ) => name != 0 && IndexOf( name, Rpf8Archive.KindOf( kind ) ) >= 0;
	public bool Has( string name, string kind ) => name is not null && Has( RageHash.Of( name ), kind );
	/// <summary>One whose name has something after the dot that the game has no number for, such as "arthur_combat.awc".</summary>
	public RageFile Find( string name ) => name is null ? null : Make( IndexOf( RageHash.Of( name ), 0xFF ), name );

	/// <summary>All of the files by a name, with the one to go by last.</summary>
	public List<RageFile> Every( uint name, string kind )
	{
		var found = new List<RageFile>();
		lock ( gate )
		{
			Sort();
			var key = Key( name, Rpf8Archive.KindOf( kind ) );
			for ( var i = First( key ); i < order.Length && order[i] == key; i++ ) found.Add( Make( which[i], null ) );
		}
		return found;
	}

	/// <summary>The names of all there are of a kind.</summary>
	public IEnumerable<uint> All( string kind )
	{
		var wanted = Rpf8Archive.KindOf( kind );
		foreach ( var slot in slots ) if ( slot.Entry.Kind == wanted ) yield return slot.Entry.Name;
	}

	/// <summary>Every file in one of the archives on disk.</summary>
	public List<RageFile> In( string disk )
	{
		lock ( gate ) return [.. Enumerable.Range( 0, slots.Count ).Where( x => archives[slots[x].Owner].Disk == disk ).Select( x => Make( x, null ) )];
	}

	RageFile Make( int index, string name )
	{
		if ( index < 0 ) return null;
		var (entry, owner) = slots[index];
		var archive = archives[owner];
		var called = $"{(name is null ? $"{entry.Name:x8}" : name[(name.LastIndexOf( '/' ) + 1)..])}.{(entry.Kind == 0xFF ? "" : Rpf8Archive.KindName( entry.Kind ))}".TrimEnd( '.' );
		return new( $"{archive.Disk}|{archive.Name:x8}/{called}", called, () => Read( archive.Disk, entry ), () => Borrow( archive.Disk, entry ) )
		{
			// What's neither packed nor locked can be read from anywhere
			Length = entry.Length,
			Part = !entry.IsPlain ? null : ( from, into ) =>
			{
				if ( from < 0 || from + into.Length > entry.Length ) throw new RageFormatException( $"'{called}' ends early" );
				using var stream = storage.Open( archive.Disk );
				stream.Position = entry.Offset + from;
				stream.ReadExactly( into );
			}
		};
	}

	byte[] Read( string disk, Rpf8Entry entry )
	{
		using var stream = storage.Open( disk );
		return Rpf8Archive.ReadFile( stream, entry, keys );
	}

	(byte[], int) Borrow( string disk, Rpf8Entry entry )
	{
		using var stream = storage.Open( disk );
		return Rpf8Archive.Borrow( stream, entry, keys );
	}

	/// <summary>Goes through the beginning of every file of a kind, in the order they are on disk.</summary>
	/// <param name="share">Does so many jobs, on as many threads as it likes.</param>
	/// <param name="each">Gets the file's name, how much its archive counts for and its beginning. On any of those threads.</param>
	public void Fronts( string kind, long most, Action<int, Action<int>> share, Action<uint, int, byte[]> each )
	{
		var wanted = Rpf8Archive.KindOf( kind );
		(Rpf8Entry Entry, Archive Owner)[] all;
		lock ( gate ) all = [.. slots.Where( x => x.Entry.Kind == wanted ).Select( x => (x.Entry, archives[x.Owner]) ).OrderBy( x => x.Item2.Disk, StringComparer.Ordinal ).ThenBy( x => x.Entry.Offset )];
		const int together = 96;
		share( (all.Length + together - 1) / together, part =>
		{
			Stream stream = null;
			string open = null;
			try
			{
				for ( var i = part * together; i < Math.Min( all.Length, (part + 1) * together ); i++ )
				{
					var (entry, owner) = all[i];
					if ( open != owner.Disk ) { stream?.Dispose(); stream = storage.Open( open = owner.Disk ); }
					byte[] front = null;
					try
					{
						(front, var size) = Rpf8Archive.Front( stream, entry, keys, most );
						if ( size >= most ) each( entry.Name, owner.Rank, front );
					}
					catch ( IOException ) { }
					finally { if ( front is not null ) RagePool.Return( front ); }
				}
			}
			finally { stream?.Dispose(); }
		} );
	}

	public void Clear()
	{
		lock ( gate ) { archives.Clear(); slots.Clear(); (order, which) = (null, null); }
	}
}
