using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Audio;

/// <summary>One recording among those a sound is made of, and what's done to it.</summary>
/// <param name="Bank">Which file it's in, as a hash of that file's name.</param>
/// <param name="Loud">What to multiply it by.</param>
/// <param name="Fast">What to multiply its speed by, which changes its pitch too.</param>
/// <param name="Delay">Seconds before it starts.</param>
/// <param name="Skip">Seconds left off its beginning.</param>
/// <param name="Above">Hertz that everything below is taken out of, or zero.</param>
/// <param name="Below">The same for everything above, or zero.</param>
internal readonly record struct SoundPiece( uint Bank, uint Wave, float Loud, float Fast, float Delay, float Skip, float Above = 0, float Below = 0 );

/// <summary>
/// One of the lists that say what every sound in a game is made of, or what everything in it sounds like. Both games keep
/// them the same way: records one after the other, some texts, and the name of every record.
/// </summary>
internal sealed class SoundTable
{
	readonly byte[] data;
	readonly Dictionary<uint, (int At, int Size)> records = [];
	readonly uint[] known;
	/// <summary>The files recordings are in, by the hash the records use for them.</summary>
	public Dictionary<uint, string> Banks { get; } = [];
	public int Count => records.Count;

	/// <param name="hashed">Whether it only has the hashes of its names, as in GTA V (.rel).</param>
	/// <param name="red">Whether it's one of Red Dead Redemption 2's, which are the same but for something ahead of the list of names.</param>
	public SoundTable( byte[] file, bool hashed = false, bool red = false )
	{
		if ( hashed )
		{
			data = Hashed( file, red );
			known = [.. records.Keys.Order()];
			return;
		}
		var size = I32( file, 4 );
		if ( size <= 0 || size > file.Length - 16 ) throw new RageFormatException( "not a list of sounds" );
		data = file.AsSpan( 8, size ).ToArray();
		var at = 8 + size;
		int texts = I32( file, at ), count = I32( file, at + 4 );
		if ( texts < 4 || count < 0 || count > 65536 || at + 4L + texts > file.Length ) throw new RageFormatException( "list of sounds has an invalid table of texts" );
		for ( var i = 0; i < count; i++ )
		{
			var from = at + 8 + count * 4 + I32( file, at + 8 + i * 4 );
			var end = from;
			while ( end >= 0 && end < file.Length && file[end] != 0 ) end++;
			if ( from < 0 || from >= file.Length ) continue;
			var name = Encoding.Latin1.GetString( file, from, end - from );
			Banks[RageHash.Of( name )] = name;
		}
		at += 4 + texts;
		count = I32( file, at );
		if ( count is < 0 or > 1_000_000 ) throw new RageFormatException( "list of sounds has an invalid number of names" );
		at += 8;
		for ( var i = 0; i < count; i++ )
		{
			var length = at < file.Length ? file[at] : throw new RageFormatException( "list of sounds is truncated" );
			if ( at + 9 + length > file.Length ) throw new RageFormatException( "list of sounds is truncated" );
			var name = Encoding.Latin1.GetString( file, at + 1, length ).TrimEnd( '\0' );
			int place = I32( file, at + 1 + length ), bytes = I32( file, at + 5 + length );
			if ( place >= 0 && bytes >= 0 && place + (long)bytes <= data.Length ) records[RageHash.Of( name )] = (place, bytes);
			at += 9 + length;
		}
		known = [.. records.Keys.Order()];
	}

	byte[] Hashed( byte[] file, bool red )
	{
		var size = I32( file, 4 );
		if ( size <= 0 || size > file.Length - 20 ) throw new RageFormatException( "not a list of sounds" );
		var at = 8 + size;
		int texts = I32( file, at ), count = I32( file, at + 4 );
		if ( texts < 4 || count < 0 || count > 65536 || at + 8L + texts > file.Length ) throw new RageFormatException( "list of sounds has an invalid table of texts" );
		for ( int i = 0, from = at + 8 + count * 4; i < count && from < file.Length; i++ )
		{
			var length = file.AsSpan( from ).IndexOf( (byte)0 );
			if ( length < 0 ) break;
			var name = Encoding.Latin1.GetString( file, from, length );
			Banks[RageHash.Of( name )] = name;
			from += length + 1;
		}
		at += 4 + texts;
		if ( red ) at += 4 + Math.Max( 0, I32( file, at ) );
		count = I32( file, at );
		if ( count is < 0 or > 1_000_000 || at + 4 + count * 12L > file.Length ) throw new RageFormatException( "list of sounds has an invalid number of names" );
		records.EnsureCapacity( count );
		for ( var i = 0; i < count; i++ )
		{
			int entry = at + 4 + i * 12, place = I32( file, entry + 4 ), bytes = I32( file, entry + 8 );
			if ( place >= 0 && bytes >= 0 && place + (long)bytes <= size ) records[(uint)I32( file, entry )] = (place, bytes);
		}
		return file.AsSpan( 8, size ).ToArray();
	}

	public bool Has( uint name ) => records.ContainsKey( name );
	public IReadOnlyList<uint> Names => known;
	public ReadOnlySpan<byte> Record( uint name ) => records.TryGetValue( name, out var found ) ? data.AsSpan( found.At, found.Size ) : default;
	/// <summary>A number in a record that names another, or nothing if the record isn't that long.</summary>
	public uint Link( uint name, int at ) => Record( name ) is { } record && at + 4 <= record.Length ? BinaryPrimitives.ReadUInt32LittleEndian( record[at..] ) : 0;

	/// <summary>The name closest to one that has been rounded, as animations keep them, or nothing.</summary>
	public uint Near( uint rounded )
	{
		if ( rounded == 0 || known.Length == 0 ) return 0;
		var i = Array.BinarySearch( known, rounded );
		if ( i >= 0 ) return rounded;
		i = ~i;
		uint best = 0;
		var least = 0x101u;
		foreach ( var k in new[] { i - 1, i } )
			if ( k >= 0 && k < known.Length && (known[k] > rounded ? known[k] - rounded : rounded - known[k]) is var off && off < least ) (best, least) = (known[k], off);
		return best;
	}

	static int I32( byte[] file, int at ) => at >= 0 && at + 4 <= file.Length ? BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( at ) ) : throw new RageFormatException( "list of sounds is truncated" );
}

/// <summary>
/// Works out which recordings to play for a sound, and how. A gunshot is a few at once, a footstep is any one of several,
/// and either can be a little higher or lower every time.
/// </summary>
/// <param name="lists">Every list the game has. GTA IV's episodes each have one that adds to the main one.</param>
internal sealed class SoundScript( IReadOnlyList<SoundTable> lists, RageGame game )
{
	const int Deepest = 12, Most = 24;
	public IReadOnlyList<SoundTable> Lists => lists;

	public bool Has( uint name ) => lists.Any( x => x.Has( name ) );
	ReadOnlySpan<byte> Record( uint name )
	{
		foreach ( var list in lists ) if ( list.Has( name ) ) return list.Record( name );
		return default;
	}
	/// <summary>The name closest to one an animation has, or nothing.</summary>
	public uint Near( uint rounded ) => lists.Select( x => x.Near( rounded ) ).FirstOrDefault( x => x != 0 );
	/// <summary>What the file a recording is in is called, or null.</summary>
	public string Bank( uint hash ) => lists.Select( x => x.Banks.GetValueOrDefault( hash ) ).FirstOrDefault( x => x is not null );

	/// <summary>What everything has: how loud, how high, when it starts. A record only holds the ones it changes, and says which those are.</summary>
	readonly record struct Changes( float Decibels, float Cents, float Delay, float Skip, int End, float Above = 0, float Below = 0 );

	/// <summary>How many bytes each of the things a record can change takes. The first eight are the same two bytes.</summary>
	static int SizeOf( int which, RageGame game ) => which switch
	{
		< 8 => 2,
		8 or 9 or 13 => 4,
		< 16 => 2,
		16 => 0,
		17 => game == RageGame.GtaIv ? 1 : 0,
		_ => 4
	};

	/// <summary>The same for GTA V, a byte's worth at a time. When none of a byte is meant, it's 0xAA.</summary>
	static ReadOnlySpan<byte> FiveSizes => [4, 2, 2, 2, 2, 2, 2, 2, 2, 2, 4, 4, 2, 2, 2, 4, 2, 2, 2, 2, 4, 2, 1, 1, 1, 4, 4, 2, 2, 2, 2, 2];

	static Changes ReadFive( ReadOnlySpan<byte> r, Random random )
	{
		if ( r.Length < 5 ) return new( 0, 0, 0, 0, r.Length );
		var flags = BinaryPrimitives.ReadUInt32LittleEndian( r[1..] );
		var at = 5;
		Span<float> values = stackalloc float[20];
		values.Clear();
		for ( var i = 0; i < 32 && at < r.Length; i++ )
		{
			if ( (flags >> (i & ~7) & 0xFF) == 0xAA || (flags >> i & 1) == 0 ) continue;
			var size = FiveSizes[i];
			if ( at + size > r.Length ) break;
			if ( i < 20 ) values[i] = size == 4 ? BinaryPrimitives.ReadInt32LittleEndian( r[at..] ) : BinaryPrimitives.ReadInt16LittleEndian( r[at..] );
			at += size;
		}
		float Vary( Span<float> v, int i ) => v[i] + (v[i + 1] == 0 ? 0 : (random.NextSingle() * 2 - 1) * MathF.Abs( v[i + 1] ));
		return new( Vary( values, 2 ) / 100, Vary( values, 4 ), Math.Max( 0, Vary( values, 8 ) ) / 1000, Math.Max( 0, Vary( values, 10 ) ) / 1000, Math.Min( at, r.Length ),
			Math.Max( 0, values[18] ), Math.Max( 0, values[16] ) );
	}

	/// <summary>The same for Red Dead Redemption 2, which has twice as many of them. How big each is was worked out from how long the records are.</summary>
	static int RedSize( int which ) => which switch { 0 or 10 or 11 or 16 or 30 or 34 => 4, 23 or 24 or 27 or 28 => 1, _ => 2 };

	static Changes ReadRed( ReadOnlySpan<byte> r, Random random )
	{
		if ( r.Length < 9 ) return new( 0, 0, 0, 0, r.Length );
		// The ones that aren't sounds but lists or questions have half as much here, and none of this
		if ( r[1] == 0xAA ) return new( 0, 0, 0, 0, 5 );
		var flags = BinaryPrimitives.ReadUInt64LittleEndian( r[1..] );
		var at = 9;
		Span<float> values = stackalloc float[21];
		values.Clear();
		for ( var i = 0; i < 64 && at < r.Length; i++ )
		{
			if ( (flags >> i & 1) == 0 ) continue;
			var size = RedSize( i );
			if ( at + size > r.Length ) break;
			if ( i < 21 ) values[i] = size == 4 ? BinaryPrimitives.ReadInt32LittleEndian( r[at..] ) : BinaryPrimitives.ReadInt16LittleEndian( r[at..] );
			at += size;
		}
		float Vary( Span<float> v, int i ) => v[i] + (v[i + 1] == 0 ? 0 : (random.NextSingle() * 2 - 1) * MathF.Abs( v[i + 1] ));
		return new( Vary( values, 2 ) / 100, Vary( values, 4 ), Math.Max( 0, Vary( values, 8 ) ) / 1000, Math.Max( 0, Vary( values, 10 ) ) / 1000, Math.Min( at, r.Length ), Math.Max( 0, values[19] ), Math.Max( 0, values[17] ) );
	}

	/// <summary>What one of its records is made of. Of what depends on something, it's what whoever is playing hears close by, with nothing out of the ordinary going on.</summary>
	uint[] RedChildren( ReadOnlySpan<byte> r, int at )
	{
		switch ( r[0] )
		{
			case 13: return List( r, at, 4 );
			case 14: return List( r, at + 6 + (at + 5 < r.Length ? r[at + 5] : 0), 8 );
			case 7: return List( r, at + 2, 4 );
			case 3: return List( r, at + 28, 4 );
			case 8: return List( r, at + 5, 4 );
			case 17: return List( r, at + 23, 4 );
			case 22: return [.. List( r, at + 5, 4 ).Take( 1 )];
			case 11: return [Other( r, at ), Other( r, at + 4 )];
			case 5 or 6 or 10 or 20 or 21 or 23 or 25 or 26 or 27 or 28 or 29 or 33 or 37: return [Other( r, at )];
			case 9: return [Other( r, at + 20 )];
			case 1: return [Other( r, at + 6 )];
			case 2: return [Other( r, at + 56 )];
			case 36: return [Other( r, at + 8 )];
			case 38: return [Other( r, at + 12 )];
			case 35:
				// One for each of a few questions, and the one before them for when the answer to all of them is no
				var count = at + 7 < r.Length ? r[at + 7] : 0;
				for ( var i = 0; i < count; i++ ) if ( Holds( U32( r, at + 8 + i * 8 ) ) ) return [Other( r, at + 12 + i * 8 )];
				return [Other( r, at )];
			default: return [];
		}
		static uint[] List( ReadOnlySpan<byte> r, int at, int step )
		{
			var count = at >= 0 && at < r.Length ? r[at] : 0;
			var result = new uint[Math.Min( count, Math.Max( 0, r.Length - at - 1 ) / step )];
			for ( var i = 0; i < result.Length; i++ ) result[i] = Other( r, at + 1 + i * step );
			return result;
		}
	}

	/// <summary>
	/// The sounds of Red Dead Redemption 2 that are whatever something at hand has for them, and what each asks for: what that is,
	/// and then what of it. Animations name these.
	/// </summary>
	public IEnumerable<(uint Name, uint[] Asks)> Borrowed()
	{
		foreach ( var list in lists )
			foreach ( var name in list.Names )
			{
				var r = list.Record( name );
				if ( r.Length < 14 || r[0] != 16 ) continue;
				var at = ReadRed( r, new Random( 0 ) ).End;
				var count = at < r.Length ? r[at] : 0;
				if ( count is 0 or > 6 || at + 1 + count * 4 > r.Length ) continue;
				var asks = new uint[count];
				for ( var i = 0; i < count; i++ ) asks[i] = U32( r, at + 1 + i * 4 );
				yield return (name, asks);
			}
	}

	/// <summary>Another sound's name, which these have the other way round from every other number.</summary>
	static uint Other( ReadOnlySpan<byte> r, int at ) => at >= 0 && at + 4 <= r.Length ? BinaryPrimitives.ReadUInt32BigEndian( r[at..] ) : 0;

	/// <summary>Whether a question about how things are is to be answered with yes, when whatever it's about is nothing.</summary>
	bool Holds( uint question )
	{
		var r = Record( question );
		if ( r.Length < 14 || r[0] != 46 ) return false;
		var than = BinaryPrimitives.ReadSingleLittleEndian( r[10..] );
		return r[9] switch { 0 => 0 < than, 1 => 0 <= than, 2 => 0 > than, 3 => 0 >= than, 4 => than == 0, 5 => than != 0, _ => false };
	}

	Changes Read( ReadOnlySpan<byte> r, Random random )
	{
		if ( game == RageGame.GtaV ) return ReadFive( r, random );
		if ( game == RageGame.Rdr2 ) return ReadRed( r, random );
		var start = game == RageGame.GtaIv ? 11 : 10;
		if ( r.Length < start + 5 ) return new( 0, 0, 0, 0, r.Length );
		var flags = BinaryPrimitives.ReadUInt32LittleEndian( r[start..] );
		var at = start + 4;
		Span<float> values = stackalloc float[10];
		values.Clear();
		for ( var i = 0; i < 32 && at < r.Length; i++ )
		{
			if ( (flags >> i & 1) == 0 ) continue;
			var size = SizeOf( i, game );
			if ( i < 8 && at + 2 <= r.Length ) values[i] = BinaryPrimitives.ReadInt16LittleEndian( r[at..] );
			else if ( i < 10 && at + 4 <= r.Length ) values[i] = BinaryPrimitives.ReadInt32LittleEndian( r[at..] );
			at += size;
		}
		// Each has how much it can be off by right after it
		float Vary( Span<float> v, int i ) => v[i] + (v[i + 1] == 0 ? 0 : (random.NextSingle() * 2 - 1) * MathF.Abs( v[i + 1] ));
		return new( Vary( values, 0 ) / 100, Vary( values, 2 ), Math.Max( 0, Vary( values, 6 ) ) / 1000, Math.Max( 0, Vary( values, 8 ) ) / 1000, Math.Min( at + 1, r.Length ) );
	}

	/// <summary>The recordings that make up one playing of a sound.</summary>
	public List<SoundPiece> Pieces( uint name, Random random )
	{
		var result = new List<SoundPiece>();
		Follow( name, new( 0, 0, 0, 0, 0 ), random, result, 0 );
		return result;
	}

	/// <summary>For GTA V and Red Dead Redemption 2, a list of sounds by what they're for, such as everything in a gun's reload.</summary>
	public Dictionary<uint, uint> Set( uint name )
	{
		var result = new Dictionary<uint, uint>();
		var r = Record( name );
		if ( game == RageGame.Rdr2 )
		{
			if ( r.Length < 9 || r[0] != 41 ) return result;
			for ( int i = 0, many = (int)Math.Min( U32( r, 5 ), 256 ); i < many && 21 + i * 12 <= r.Length; i++ ) result[U32( r, 9 + i * 12 )] = Other( r, 13 + i * 12 );
			return result;
		}
		if ( game != RageGame.GtaV || r.Length < 9 || r[0] != 32 ) return result;
		var at = ReadFive( r, new Random( 0 ) ).End;
		var count = Math.Min( U32( r, at ), 256 );
		for ( var i = 0; i < count && at + 12 + i * 8 <= r.Length; i++ )
			if ( U32( r, at + 8 + i * 8 ) is var sound && Everything( sound ).Count > 0 ) result[U32( r, at + 4 + i * 8 )] = sound;
		return result;
	}

	/// <summary>Every recording a sound could use, whichever way it turns out.</summary>
	public HashSet<(uint Bank, uint Wave)> Everything( uint name )
	{
		var result = new HashSet<(uint, uint)>();
		var seen = new HashSet<uint>();
		void Visit( uint sound )
		{
			if ( !seen.Add( sound ) ) return;
			var r = Record( sound );
			if ( r.Length == 0 ) return;
			var at = Read( r, new Random( 0 ) ).End;
			if ( r[0] == 12 && r.Length >= 8 ) { result.Add( Recording( r, at ) ); return; }
			foreach ( var child in Children( r, at ) ) Visit( child );
		}
		Visit( name );
		return result;
	}

	(uint Bank, uint Wave) Recording( ReadOnlySpan<byte> r, int at ) => game is RageGame.GtaV or RageGame.Rdr2 ? (U32( r, at ), U32( r, at + 4 )) : (U32( r, r.Length - 8 ), U32( r, r.Length - 4 ));

	/// <summary>The same for GTA V. Of what depends on something, it's what's heard outdoors, close by and as things begin.</summary>
	internal static uint[] FiveChildren( ReadOnlySpan<byte> r, int at )
	{
		switch ( r[0] )
		{
			case 13 or 7: return List( r, at, 4 );
			case 14: return List( r, at + 2 + (at + 1 < r.Length ? r[at + 1] : 0), 8 );
			case 3: return List( r, at + 28, 4 );
			case 8: return List( r, at + 4, 4 );
			case 17: return List( r, at + 10, 4 );
			case 22: return [.. List( r, at + 4, 4 ).Take( 1 )];
			case 31: return List( r, at, 4 );
			case 11: return [U32( r, at ), U32( r, at + 4 )];
			case 5 or 6 or 10 or 20 or 21 or 23 or 25 or 26 or 27 or 28 or 29: return [U32( r, at )];
			case 9: return [U32( r, at + 16 ) is var first and not 0 ? first : U32( r, at + 20 )];
			case 1: return [U32( r, at + 6 )];
			case 2: return [U32( r, at + 56 )];
			default: return [];
		}
		static uint[] List( ReadOnlySpan<byte> r, int at, int step )
		{
			var count = at < r.Length ? r[at] : 0;
			var result = new uint[Math.Min( count, Math.Max( 0, r.Length - at - 1 ) / step )];
			for ( var i = 0; i < result.Length; i++ ) result[i] = U32( r, at + 1 + i * step );
			return result;
		}
	}

	static uint U32( ReadOnlySpan<byte> r, int at ) => at >= 0 && at + 4 <= r.Length ? BinaryPrimitives.ReadUInt32LittleEndian( r[at..] ) : 0;

	/// <summary>What a record is made of. Each kind keeps them in its own way.</summary>
	/// <param name="at">Where what's special about its kind begins.</param>
	uint[] Children( ReadOnlySpan<byte> r, int at )
	{
		if ( game == RageGame.GtaV ) return FiveChildren( r, at );
		if ( game == RageGame.Rdr2 ) return RedChildren( r, at );
		switch ( r[0] )
		{
			case 13 or 7: return Pairs( r, at );
			case 3 or 14:
				// The number of them is after some that have been played, so it's found from the end
				for ( var count = 1; r.Length - 1 - count * 8 >= at; count++ )
					if ( r[^(count * 8 + 1)] == count && Pairs( r, r.Length - 1 - count * 8 ) is var found && Array.TrueForAll( found, Has ) ) return found;
				return [];
			case 11: return [U32( r, at ), U32( r, at + 4 )];
			// What it sounds like close by, as opposed to far off
			case 10 or 5 or 16 or 20 or 24 or 25 or 27: return [U32( r, at )];
			case 1 or 2 or 6 or 9 or 18 or 26: return [U32( r, r.Length - 4 )];
			default: return [];
		}
		static uint[] Pairs( ReadOnlySpan<byte> r, int at )
		{
			var count = at < r.Length ? r[at] : 0;
			var result = new uint[Math.Min( count, Math.Max( 0, r.Length - at - 1 ) / 8 )];
			for ( var i = 0; i < result.Length; i++ ) result[i] = U32( r, at + 1 + i * 8 );
			return result;
		}
	}

	void Follow( uint name, Changes so, Random random, List<SoundPiece> into, int depth )
	{
		var r = Record( name );
		if ( r.Length < (game is RageGame.GtaV or RageGame.Rdr2 ? 9 : 16) || depth > Deepest || into.Count >= Most ) return;
		var change = Read( r, random );
		so = new( so.Decibels + change.Decibels, so.Cents + change.Cents, so.Delay + change.Delay, so.Skip + change.Skip, 0, Math.Max( so.Above, change.Above ),
			so.Below <= 0 || change.Below <= 0 ? Math.Max( so.Below, change.Below ) : Math.Min( so.Below, change.Below ) );
		if ( r[0] == 12 )
		{
			// Some are turned all the way down until the game wants them
			var (bank, wave) = Recording( r, change.End );
			if ( so.Decibels > -60 ) into.Add( new( bank, wave, MathF.Pow( 10, Math.Min( so.Decibels, 24 ) / 20 ), MathF.Pow( 2, Math.Clamp( so.Cents, -2400, 2400 ) / 1200 ), so.Delay, so.Skip, so.Above, so.Below ) );
			return;
		}
		var children = Children( r, change.End );
		if ( children.Length == 0 ) return;
		if ( r[0] is 14 or 7 ) { Follow( children[random.Next( children.Length )], so, random, into, depth + 1 ); return; }
		foreach ( var child in children ) Follow( child, so, random, into, depth + 1 );
	}
}

/// <summary>A sound put together from its recordings, as loud as a file can hold, and how loud it should be played.</summary>
internal sealed record MixedSound( short[] Samples, int Rate, float Loud );

internal static class SoundMixer
{
	/// <summary>Cuts a recording to what goes round.</summary>
	/// <param name="from">The sample it goes back to, or -1 if it wasn't made to.</param>
	/// <param name="hidden">Whether to fade its end into its start then, so that nobody hears where it does.</param>
	public static short[] Round( short[] samples, int from, bool hidden )
	{
		if ( from > 0 && samples.Length - from > 1000 ) return samples[from..];
		var over = hidden && from < 0 ? Math.Min( samples.Length / 3, 6000 ) : 0;
		if ( over < 200 ) return samples;
		var result = samples[..^over];
		for ( var i = 0; i < over; i++ )
		{
			var share = i / (float)over;
			result[i] = (short)Math.Clamp( result[i] * MathF.Sqrt( share ) + samples[samples.Length - over + i] * MathF.Sqrt( 1 - share ), -32768, 32767 );
		}
		return result;
	}

	/// <summary>Takes out what's too low or too high, twice as much for every octave as one resistor would.</summary>
	/// <param name="above">Hertz to keep everything above of, or zero for all of it. The same for <paramref name="below"/>.</param>
	public static void Filter( Span<float> samples, int rate, float above, float below )
	{
		if ( above > 25 ) Pass( samples, above / rate, high: true );
		if ( below > 0 && below < rate * 0.45f ) Pass( samples, below / rate, high: false );

		static void Pass( Span<float> x, float at, bool high )
		{
			var turn = MathF.Tau * Math.Min( at, 0.49f );
			var (cos, alpha) = (MathF.Cos( turn ), MathF.Sin( turn ) * 0.7071f);
			var all = 1 + alpha;
			var (b0, b1) = high ? ((1 + cos) / 2 / all, -(1 + cos) / all) : ((1 - cos) / 2 / all, (1 - cos) / all);
			var (a1, a2) = (-2 * cos / all, (1 - alpha) / all);
			float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
			for ( var i = 0; i < x.Length; i++ )
			{
				var y = b0 * x[i] + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
				(x2, x1, y2, y1) = (x1, x[i], y1, y);
				x[i] = y;
			}
		}
	}

	/// <summary>The same for something that goes round, so that its end still fits its start.</summary>
	public static short[] FilterRound( short[] samples, int rate, float above, float below )
	{
		if ( above <= 25 && below <= 0 ) return samples;
		var twice = new float[samples.Length * 2];
		for ( var i = 0; i < twice.Length; i++ ) twice[i] = samples[i % samples.Length];
		Filter( twice, rate, above, below );
		var result = new short[samples.Length];
		for ( var i = 0; i < result.Length; i++ ) result[i] = (short)Math.Clamp( twice[samples.Length + i], -32768, 32767 );
		return result;
	}

	public const int Rate = 44100;
	const float LongestSeconds = 9;

	/// <param name="find">Gives a recording, or null if there isn't one: what's in it, its rate, and what to multiply it by.</param>
	public static MixedSound Mix( IReadOnlyList<SoundPiece> pieces, Func<uint, uint, (short[] Samples, int Rate, float Loud)?> find )
	{
		var parts = new List<(SoundPiece Piece, short[] Samples, float Step, float Loud, int From, int Length)>();
		var length = 0;
		var soonest = pieces.Count == 0 ? 0 : pieces.Min( x => x.Delay );
		foreach ( var piece in pieces )
		{
			if ( find( piece.Bank, piece.Wave ) is not { Samples.Length: > 0, Rate: > 0 } wave ) continue;
			var step = wave.Rate * piece.Fast / Rate;
			var skipped = (int)Math.Min( piece.Skip * wave.Rate, wave.Samples.Length - 1 );
			// Everything can start that much sooner, as nothing is gained by waiting before a shot is heard
			var from = (int)((piece.Delay - soonest) * Rate);
			var count = (int)Math.Min( (wave.Samples.Length - skipped) / step, LongestSeconds * Rate - from );
			if ( count <= 0 ) continue;
			parts.Add( (piece with { Skip = skipped }, wave.Samples, step, piece.Loud * wave.Loud, from, count) );
			length = Math.Max( length, from + count );
		}
		if ( length == 0 ) return null;
		var sum = new float[length];
		foreach ( var (piece, samples, step, loud, from, count) in parts )
		{
			// One that's filtered needs a place of its own for that
			var own = piece.Above > 25 || piece.Below > 0 ? new float[count] : null;
			var into = own is null ? sum.AsSpan( from, count ) : own;
			for ( var i = 0; i < count; i++ )
			{
				var at = piece.Skip + i * step;
				var k = (int)at;
				if ( k >= samples.Length ) break;
				var next = k + 1 < samples.Length ? samples[k + 1] : samples[k];
				into[i] += (samples[k] + (next - samples[k]) * (at - k)) * loud;
			}
			if ( own is null ) continue;
			Filter( own, Rate, piece.Above, piece.Below );
			for ( var i = 0; i < count; i++ ) sum[from + i] += own[i];
		}
		var peak = 0f;
		foreach ( var x in sum ) peak = Math.Max( peak, MathF.Abs( x ) );
		if ( peak < 1 ) return null;
		// Louder than a file can hold is only a matter of playing it louder
		var scale = 30000 / peak;
		var result = new short[length];
		var fade = Math.Min( length, Rate / 100 );
		for ( var i = 0; i < length; i++ ) result[i] = (short)MathF.Round( sum[i] * scale * Math.Min( 1, (length - i) / (float)fade ) );
		return new( result, Rate, peak / 30000 );
	}
}
