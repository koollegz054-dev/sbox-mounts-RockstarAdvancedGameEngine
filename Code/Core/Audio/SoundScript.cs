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
internal readonly record struct SoundPiece( uint Bank, uint Wave, float Loud, float Fast, float Delay, float Skip );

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

	public SoundTable( byte[] file )
	{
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

	public bool Has( uint name ) => records.ContainsKey( name );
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
	readonly record struct Changes( float Decibels, float Cents, float Delay, float Skip, int End );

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

	Changes Read( ReadOnlySpan<byte> r, Random random )
	{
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
		Follow( name, 0, 0, 0, 0, random, result, 0 );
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
			if ( r[0] == 12 && r.Length >= 8 ) { result.Add( (U32( r, r.Length - 8 ), U32( r, r.Length - 4 )) ); return; }
			foreach ( var child in Children( r, Read( r, new Random( 0 ) ).End ) ) Visit( child );
		}
		Visit( name );
		return result;
	}

	static uint U32( ReadOnlySpan<byte> r, int at ) => at >= 0 && at + 4 <= r.Length ? BinaryPrimitives.ReadUInt32LittleEndian( r[at..] ) : 0;

	/// <summary>What a record is made of. Each kind keeps them in its own way.</summary>
	/// <param name="at">Where what's special about its kind begins.</param>
	uint[] Children( ReadOnlySpan<byte> r, int at )
	{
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

	void Follow( uint name, float decibels, float cents, float delay, float skip, Random random, List<SoundPiece> into, int depth )
	{
		var r = Record( name );
		if ( r.Length < 16 || depth > Deepest || into.Count >= Most ) return;
		var change = Read( r, random );
		(decibels, cents, delay, skip) = (decibels + change.Decibels, cents + change.Cents, delay + change.Delay, skip + change.Skip);
		if ( r[0] == 12 )
		{
			// Some are turned all the way down until the game wants them
			if ( decibels > -60 ) into.Add( new( U32( r, r.Length - 8 ), U32( r, r.Length - 4 ), MathF.Pow( 10, Math.Min( decibels, 24 ) / 20 ), MathF.Pow( 2, Math.Clamp( cents, -2400, 2400 ) / 1200 ), delay, skip ) );
			return;
		}
		var children = Children( r, change.End );
		if ( children.Length == 0 ) return;
		if ( r[0] is 14 or 7 ) { Follow( children[random.Next( children.Length )], decibels, cents, delay, skip, random, into, depth + 1 ); return; }
		foreach ( var child in children ) Follow( child, decibels, cents, delay, skip, random, into, depth + 1 );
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
			for ( var i = 0; i < count; i++ )
			{
				var at = piece.Skip + i * step;
				var k = (int)at;
				if ( k >= samples.Length ) break;
				var next = k + 1 < samples.Length ? samples[k + 1] : samples[k];
				sum[from + i] += (samples[k] + (next - samples[k]) * (at - k)) * loud;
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
