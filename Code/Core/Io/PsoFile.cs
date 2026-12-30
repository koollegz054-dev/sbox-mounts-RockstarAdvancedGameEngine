using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RageMounts.Core.Io;

/// <summary>
/// One of GTA V's files that say themselves what's in them: blocks of numbers, and a list of what each kind of block has and
/// where. Everything goes by the hash of its name. Nothing is read before it's asked for. Red Dead Redemption 2 has them too, with
/// room for more in a block.
/// </summary>
internal sealed class PsoFile
{
	const uint Data = 0x5053494E, Map = 0x504D4150, Schema = 0x50534348, Names = 0x53545246, Names2 = 0x53545253;
	const uint Described = 0x100;

	/// <summary>What something in a block is, and where from the block's start.</summary>
	readonly record struct Entry( uint Name, byte Type, byte Kind, int Offset, uint More );
	sealed record Shape( int Size, Entry[] Entries );
	readonly record struct Block( uint Name, int Offset, int Length );

	readonly byte[] data;
	readonly Dictionary<uint, Shape> shapes = [];
	readonly Dictionary<uint, string> names = [];
	readonly Block[] blocks = [];
	readonly int root;
	/// <summary>Whether it's Red Dead Redemption 2's.</summary>
	readonly bool red;

	public static bool Is( ReadOnlySpan<byte> file ) => file.Length > 16 && BinaryPrimitives.ReadUInt32BigEndian( file ) == Data;

	public PsoFile( byte[] file )
	{
		if ( !Is( file ) ) throw new RageFormatException( "file doesn't describe itself" );
		data = file;
		for ( var at = 0; at + 8 <= file.Length; )
		{
			var (what, length) = (U32( at ), (int)Math.Min( U32( at + 4 ), int.MaxValue ));
			if ( length < 8 || at + (long)length > file.Length ) break;
			switch ( what )
			{
				case Map:
					root = (int)U32( at + 8 );
					int count = (short)U16( at + 12 ), from = at + 16;
					// Red Dead has it further on
					if ( count <= 0 ) { count = U16( at + 16 ); from = at + 24; red = true; }
					if ( from + (long)count * 16 > at + length ) throw new RageFormatException( "file's list of blocks ends early" );
					blocks = new Block[count];
					for ( var i = 0; i < count; i++ ) blocks[i] = new( U32( from + i * 16 ), (int)U32( from + i * 16 + 4 ), (int)U32( from + i * 16 + 12 ) );
					break;
				case Schema: ReadShapes( at, length ); break;
				case Names or Names2:
					foreach ( var name in Encoding.Latin1.GetString( file, at + 8, length - 8 ).Split( '\0', StringSplitOptions.RemoveEmptyEntries ) ) names[RageHash.Of( name )] = name;
					break;
			}
			at += length;
		}
		if ( blocks.Length == 0 || shapes.Count == 0 ) throw new RageFormatException( "file doesn't say what's in it" );
	}

	void ReadShapes( int at, int length )
	{
		var count = U32( at + 8 );
		if ( count > length / 8 ) throw new RageFormatException( "file's description ends early" );
		for ( var i = 0; i < count; i++ )
		{
			var name = U32( at + 12 + i * 8 );
			var p = at + (long)U32( at + 16 + i * 8 );
			if ( p + 12 > at + length ) throw new RageFormatException( "file's description ends early" );
			var head = U32( (int)p );
			// The rest are lists of what numbers mean
			if ( head >> 24 != 0 ) continue;
			var entries = new Entry[head & 0xFFFF];
			if ( p + 12 + entries.Length * 12L > at + length ) throw new RageFormatException( "file's description ends early" );
			for ( var e = 0; e < entries.Length; e++ )
			{
				var from = (int)p + 12 + e * 12;
				entries[e] = new( U32( from ), data[from + 4], data[from + 5], U16( from + 6 ), U32( from + 8 ) );
			}
			shapes[name] = new( (int)U32( (int)p + 4 ), entries );
		}
	}

	uint U32( int at ) => at >= 0 && at + 4 <= data.Length ? BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( at ) ) : throw new RageFormatException( "file ends early" );
	int U16( int at ) => at >= 0 && at + 2 <= data.Length ? BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( at ) ) : throw new RageFormatException( "file ends early" );
	int U8( int at ) => at >= 0 && at < data.Length ? data[at] : throw new RageFormatException( "file ends early" );

	/// <summary>What a hash was made from, if the file says.</summary>
	public string NameOf( uint hash ) => names.GetValueOrDefault( hash );

	/// <summary>The names in these files are hashed as they're written, capitals and all.</summary>
	public static uint Hash( string name )
	{
		uint h = 0;
		foreach ( var c in name ) { h += (byte)c; h += h << 10; h ^= h >> 6; }
		h += h << 3;
		h ^= h >> 11;
		return h + (h << 15);
	}

	public Item Root => At( (uint)root, 0, 0 );

	/// <summary>A pointer, which is the number of a block and how far into it.</summary>
	(uint Block, int Offset) Pointer( int at )
	{
		var word = U32( at );
		var block = word & 0xFFF;
		if ( !red || block == 0 || block > blocks.Length ) return (block, (int)(word >> 12));
		// The rest of how far is behind it. A few lists still have it the old way.
		var offset = (int)(word >> 20) | (U8( at + 4 ) | U8( at + 5 ) << 8) << 12;
		return (block, offset < Math.Max( 1, blocks[block - 1].Length ) ? offset : (int)(word >> 12));
	}

	/// <summary>Follows a pointer.</summary>
	/// <param name="shape">What's there, if the block doesn't say.</param>
	Item Follow( int at, uint shape ) { var (block, offset) = Pointer( at ); return block == 0 ? default : At( block, offset, shape ); }

	Item At( uint block, int offset, uint shape )
	{
		if ( Where( block, ref offset ) is not { } b ) return default;
		return shapes.TryGetValue( b.Name, out var own ) ? new( this, own, b.Name, offset ) : shapes.TryGetValue( shape, out var given ) ? new( this, given, shape, offset ) : default;
	}

	Block? Where( uint block, ref int offset )
	{
		if ( block == 0 || block > blocks.Length ) return null;
		var b = blocks[block - 1];
		if ( offset >= b.Length && !red ) offset >>= 8;
		offset += b.Offset;
		return offset >= 0 && offset <= data.Length ? b : null;
	}

	/// <summary>A thing in the file, with everything it has by name. What isn't there reads as nothing.</summary>
	public readonly struct Item
	{
		readonly PsoFile file;
		readonly Shape shape;
		readonly int at;
		/// <summary>The hash of what kind of thing it is.</summary>
		public uint Kind { get; }
		public bool Exists => shape is not null;

		internal Item( PsoFile file, object shape, uint kind, int at ) { this.file = file; this.shape = (Shape)shape; Kind = kind; this.at = at; }

		public bool Is( string kind ) => Kind == Hash( kind );

		bool Find( string name, out Entry entry )
		{
			entry = default;
			if ( shape is null ) return false;
			// Those whose names nobody knows are asked for by their hash
			var hash = name.StartsWith( "0x", StringComparison.Ordinal ) ? Convert.ToUInt32( name, 16 ) : Hash( name );
			foreach ( var e in shape.Entries ) if ( e.Name == hash ) { entry = e; return true; }
			return false;
		}

		/// <summary>Four rows of four numbers, which way each axis goes and where it is, or null if there are none.</summary>
		public RVec4[] Matrix( string name )
		{
			if ( !Find( name, out var e ) || e.Type != 23 ) return null;
			var (file, from) = (this.file, at + e.Offset);
			float F( int i ) => BitConverter.UInt32BitsToSingle( file.U32( from + i * 4 ) );
			var result = new RVec4[4];
			for ( var i = 0; i < 4; i++ ) result[i] = new( F( i * 4 ), F( i * 4 + 1 ), F( i * 4 + 2 ), F( i * 4 + 3 ) );
			return result;
		}

		/// <summary>What it has, for finding out what's in a kind of file: the hash of each thing's name, its type, and what more there is to that.</summary>
		internal IEnumerable<(uint Name, int Type, int Kind, uint More, int Offset)> Parts() => shape?.Entries.Select( x => (x.Name, (int)x.Type, (int)x.Kind, x.More, x.Offset) ) ?? [];

		public bool Has( string name ) => Find( name, out _ );
		public float Float( string name, float otherwise = 0 ) => Find( name, out var e ) && e.Type == 7 ? BitConverter.UInt32BitsToSingle( file.U32( at + e.Offset ) ) : otherwise;
		public int Int( string name, int otherwise = 0 ) => Find( name, out var e ) ? file.IntAt( e, at + e.Offset ) ?? otherwise : otherwise;
		public bool Bool( string name ) => Int( name ) != 0;
		/// <summary>Up to four numbers.</summary>
		public RVec4 Vector( string name )
		{
			if ( !Find( name, out var e ) || e.Type is not (8 or 9 or 10 or 19 or 20 or 21) ) return default;
			var (f, p) = (file, at + e.Offset);
			float F( int i ) => BitConverter.UInt32BitsToSingle( f.U32( p + i * 4 ) );
			return new( F( 0 ), F( 1 ), e.Type == 8 ? 0 : F( 2 ), e.Type is 10 or 19 ? F( 3 ) : 0 );
		}

		/// <summary>Some text, or null.</summary>
		public string Text( string name )
		{
			if ( !Find( name, out var e ) || e.Type != 11 ) return null;
			return e.Kind >= 7 ? file.NameOf( file.U32( at + e.Offset ) ) : file.TextAt( e, at + e.Offset );
		}

		/// <summary>The hash of some text, whichever way it's kept.</summary>
		public uint Hashed( string name )
		{
			if ( !Find( name, out var e ) || e.Type != 11 ) return 0;
			return e.Kind >= 7 ? file.U32( at + e.Offset ) : file.TextAt( e, at + e.Offset ) is { Length: > 0 } text ? RageHash.Of( text ) : 0;
		}

		public Item Inside( string name )
		{
			if ( !Find( name, out var e ) || e.Type != 12 ) return default;
			if ( e.Kind != 0 ) return file.Follow( at + e.Offset, e.More );
			return file.shapes.TryGetValue( e.More, out var own ) ? new( file, own, e.More, at + e.Offset ) : default;
		}

		/// <summary>Where a list is, what's in it and how far apart.</summary>
		(int At, int Count, int Step, Entry Each) List( string name )
		{
			if ( !Find( name, out var e ) || e.Type != 13 ) return default;
			var which = (int)(e.More & 0xFFFF);
			if ( which >= shape.Entries.Length ) which = (int)(e.More & 0xFFF);
			if ( which >= shape.Entries.Length ) return default;
			var each = shape.Entries[which];
			// Either it's right here with a number of them that's always the same, or it's elsewhere and says how many. What's in it needn't be
			// described when there's nothing.
			if ( !(e.Kind == 0 || e.Kind == 4 && each.Type == 12 && each.Kind == 3) ) return (at + e.Offset, (int)(e.More >> 16), file.StepOf( each ), each);
			var (block, offset) = file.Pointer( at + e.Offset );
			var count = file.U16( at + e.Offset + 8 );
			if ( count == 0 || file.Where( block, ref offset ) is null ) return default;
			return (offset, count, file.StepOf( each ), each);
		}

		public Item[] Items( string name )
		{
			var (from, count, step, each) = List( name );
			if ( count == 0 || each.Type != 12 ) return [];
			var result = new Item[count];
			for ( var i = 0; i < count; i++ )
				result[i] = each.Kind is 3 or 4 ? file.Follow( from + i * 8, each.More ) : file.shapes.TryGetValue( each.More, out var own ) ? new( file, own, each.More, from + i * step ) : default;
			return result;
		}

		/// <summary>A list where each has a hash to look it up by.</summary>
		public IEnumerable<(uint Key, Item What)> Map( string name )
		{
			if ( !Find( name, out var e ) || e.Type != 16 || e.Kind != 1 ) yield break;
			// Two words that are always the same, where they are, and how many
			var (number, offset) = file.Pointer( at + e.Offset + 8 );
			int count = file.U16( at + e.Offset + 16 );
			if ( count == 0 || file.Where( number, ref offset ) is not { } block ) yield break;
			Entry key, what;
			int step;
			if ( file.shapes.TryGetValue( block.Name, out var pair ) && pair.Entries.Length >= 2 && !file.red ) (key, what, step) = (pair.Entries[0], pair.Entries[1], pair.Size);
			else
			{
				// Red Dead says what both halves are right here
				int first = (int)(e.More >> 16) & 0xFFF, second = (int)e.More & 0xFFF;
				if ( first >= shape.Entries.Length || second >= shape.Entries.Length ) yield break;
				(key, what) = (shape.Entries[first] with { Offset = 0 }, shape.Entries[second]);
				// Whatever needs to be on an even eight bytes has room in front of it
				var side = file.IsTight( what ) ? 4 : 8;
				what = what with { Offset = side };
				step = side + Math.Max( 4, file.StepOf( what ) ) + side - 1 & -side;
			}
			for ( var i = 0; i < count; i++ )
			{
				var from = offset + i * step;
				yield return (file.U32( from + key.Offset ), what.Kind is 3 or 4 ? file.Follow( from + what.Offset, what.More ) : file.shapes.TryGetValue( what.More, out var own ) ? new( file, own, what.More, from + what.Offset ) : default);
			}
		}

		public float[] Floats( string name )
		{
			var (from, count, _, each) = List( name );
			if ( each.Type != 7 ) return [];
			var result = new float[count];
			for ( var i = 0; i < count; i++ ) result[i] = BitConverter.UInt32BitsToSingle( file.U32( from + i * 4 ) );
			return result;
		}

		public int[] Ints( string name )
		{
			var (from, count, step, each) = List( name );
			var result = new int[count];
			for ( var i = 0; i < count; i++ ) result[i] = file.IntAt( each, from + i * step ) ?? 0;
			return result;
		}
	}

	/// <summary>Whether there's nothing in it that takes more than four bytes at once.</summary>
	bool IsTight( in Entry e ) => e.Type == 12 ? e.Kind == 0 && shapes.TryGetValue( e.More, out var own ) && own.Entries.All( x => IsTight( x ) ) : e.Type is < 8 or 14 or 15 or 30 || e.Type == 11 && e.Kind >= 7;

	int StepOf( in Entry each ) => each.Type switch
	{
		0 or 1 or 2 => 1,
		3 or 4 or 30 => 2,
		14 or 15 => (each.Kind - (red && each.Type == 14 && each.Kind > 0 ? 1 : 0)) switch { 2 => 1, 1 => 2, _ => 4 },
		8 or 31 or 32 => 8,
		9 or 10 or 13 or 19 or 20 or 21 or 36 => 16,
		23 => 64,
		11 => each.Kind >= 7 ? 4 : each.Kind == 3 ? 16 : each.Kind == 0 ? (int)(each.More >> 16) : 8,
		12 => each.Kind is 3 or 4 ? 8 : shapes.TryGetValue( each.More, out var own ) ? own.Size : throw new RageFormatException( "file has a list of things it doesn't describe" ),
		_ => 4
	};

	int? IntAt( in Entry e, int p ) => e.Type switch
	{
		0 or 2 => U8( p ),
		1 => (sbyte)U8( p ),
		3 => (short)U16( p ),
		4 => U16( p ),
		5 or 6 => (int)U32( p ),
		14 or 15 => (e.Kind - (red && e.Type == 14 && e.Kind > 0 ? 1 : 0)) switch { 2 => U8( p ), 1 => U16( p ), _ => (int)U32( p ) },
		11 when e.Kind >= 7 => (int)U32( p ),
		_ => null
	};

	string TextAt( in Entry e, int p )
	{
		int from, most;
		if ( e.Kind == 0 ) (from, most) = (p, (int)(e.More >> 16));
		else
		{
			(var number, from) = Pointer( p );
			if ( Where( number, ref from ) is not { } block ) return null;
			most = e.Kind == 3 ? U16( p + 8 ) : block.Length;
		}
		if ( from >= data.Length ) return null;
		var text = data.AsSpan( from, Math.Clamp( most, 0, data.Length - from ) );
		var end = text.IndexOf( (byte)0 );
		return Encoding.Latin1.GetString( end < 0 ? text : text[..end] );
	}
}
