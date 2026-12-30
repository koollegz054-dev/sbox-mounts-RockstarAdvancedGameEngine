using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RageMounts.Core.Io;

/// <summary>
/// One of the settings files GTA V keeps as text (.meta), which are XML. s&amp;box has no reader for that, and these only
/// ever use the plain parts of it. Some of them come packed (.ymt) with exactly the same in them.
/// </summary>
internal sealed class MetaText
{
	public string Name { get; private init; } = "";
	/// <summary>What's written in it, when that isn't more of the same.</summary>
	public string Text { get; private set; } = "";
	readonly List<MetaText> inside = [];
	readonly List<(string Name, string Value)> marks = [];

	public IReadOnlyList<MetaText> Inside => inside;
	/// <summary>Something in it by name, or something with nothing in it, so that asking for more is safe.</summary>
	public MetaText this[string name] => inside.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) ?? Nothing;
	/// <summary>The things in a list by name.</summary>
	public IEnumerable<MetaText> Items( string name ) => this[name].inside.Where( x => x.Name.Equals( "item", StringComparison.OrdinalIgnoreCase ) );
	/// <summary>What's written beside its name, as "value" or "ref".</summary>
	public string Mark( string name ) => marks.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Value ?? "";
	public float Number( float otherwise = 0 ) => float.TryParse( Mark( "value" ) is { Length: > 0 } value ? value : Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var found ) && float.IsFinite( found ) ? found : otherwise;
	public bool Is => Mark( "value" ).Equals( "true", StringComparison.OrdinalIgnoreCase );

	static readonly MetaText Nothing = new();

	public static MetaText Read( string text )
	{
		var root = new MetaText();
		var open = new Stack<MetaText>();
		open.Push( root );
		var at = 0;
		while ( at < text.Length )
		{
			var start = text.IndexOf( '<', at );
			if ( start < 0 ) break;
			if ( start > at && open.Peek() is { inside.Count: 0 } into && text.AsSpan( at, start - at ).Trim() is { Length: > 0 } words ) into.Text = Plain( words.ToString() );
			if ( string.CompareOrdinal( text, start, "<!--", 0, 4 ) == 0 )
			{
				at = text.IndexOf( "-->", start, StringComparison.Ordinal );
				if ( at < 0 ) break;
				at += 3;
				continue;
			}
			var end = text.IndexOf( '>', start );
			if ( end < 0 ) break;
			at = end + 1;
			var tag = text.AsSpan( start + 1, end - start - 1 ).Trim();
			if ( tag.Length == 0 || tag[0] is '?' or '!' ) continue;
			if ( tag[0] == '/' ) { if ( open.Count > 1 ) open.Pop(); continue; }
			var alone = tag[^1] == '/';
			if ( alone ) tag = tag[..^1].TrimEnd();
			if ( open.Count > 200 ) throw new RageFormatException( "settings file goes too deep" );
			var split = tag.IndexOfAny( ' ', '\t', '\n' );
			var made = new MetaText { Name = (split < 0 ? tag : tag[..split]).Trim().ToString() };
			if ( split >= 0 ) Marks( tag[split..], made.marks );
			open.Peek().inside.Add( made );
			if ( !alone ) open.Push( made );
		}
		// The one thing everything is in
		return root.inside.Count > 0 ? root.inside[0] : root;
	}

	const uint PackedMagic = 0x30464252;
	public static bool IsPacked( ReadOnlySpan<byte> file ) => file.Length > 4 && BinaryPrimitives.ReadUInt32LittleEndian( file ) == PackedMagic;

	/// <summary>Reads one either way.</summary>
	public static MetaText Read( byte[] file ) => IsPacked( file ) ? Unpack( file ) : Read( Encoding.UTF8.GetString( file ).TrimStart( (char)0xFEFF ) );

	/// <summary>
	/// The packed kind (RBF) is one thing after another, each with a number for its name and one for what it is. A name is
	/// only written out the first time.
	/// </summary>
	static MetaText Unpack( byte[] file )
	{
		var at = 4;
		ReadOnlySpan<byte> Take( int size )
		{
			if ( size < 0 || at + (long)size > file.Length ) throw new RageFormatException( "packed settings are truncated" );
			at += size;
			return file.AsSpan( at - size, size );
		}
		float Float() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
		string Words( int size ) => Encoding.UTF8.GetString( Take( size ) ).TrimEnd( '\0' );
		var names = new List<string>();
		var root = new MetaText();
		var open = new Stack<MetaText>();
		open.Push( root );
		while ( at < file.Length )
		{
			int which = Take( 1 )[0], kind = Take( 1 )[0];
			if ( which == 0xFF )
			{
				if ( open.Count > 1 ) open.Pop();
				if ( open.Count == 1 ) break;
				continue;
			}
			if ( which == 0xFD ) { open.Peek().Text = Words( BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) ) ); continue; }
			if ( which == names.Count ) names.Add( Words( BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) ) ) );
			else if ( which > names.Count ) throw new RageFormatException( "packed settings have something without a name" );
			var made = new MetaText { Name = names[which] };
			open.Peek().inside.Add( made );
			void Is( string mark, string value ) => made.marks.Add( (mark, value) );
			switch ( kind )
			{
				case 0:
					Take( 6 );
					if ( open.Count > 200 ) throw new RageFormatException( "packed settings go too deep" );
					open.Push( made );
					break;
				case 0x10: Is( "value", BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) ).ToString( CultureInfo.InvariantCulture ) ); break;
				case 0x20: Is( "value", "true" ); break;
				case 0x30: Is( "value", "false" ); break;
				case 0x40: Is( "value", Float().ToString( CultureInfo.InvariantCulture ) ); break;
				case 0x50: foreach ( var axis in (ReadOnlySpan<string>)["x", "y", "z"] ) Is( axis, Float().ToString( CultureInfo.InvariantCulture ) ); break;
				case 0x60: made.Text = Words( BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) ) ); break;
				default: throw new RageFormatException( $"packed settings have something of kind {kind:x}" );
			}
		}
		return root.inside.Count > 0 ? root.inside[0] : root;
	}

	static void Marks( ReadOnlySpan<char> text, List<(string, string)> into )
	{
		while ( text.IndexOf( '=' ) is var equals and > 0 )
		{
			var name = text[..equals].Trim().ToString();
			text = text[(equals + 1)..].TrimStart();
			if ( text.Length < 2 || text[0] is not ('"' or '\'') ) return;
			var end = text[1..].IndexOf( text[0] );
			if ( end < 0 ) return;
			into.Add( (name, Plain( text.Slice( 1, end ).ToString() )) );
			text = text[(end + 2)..];
		}
	}

	static string Plain( string text ) => text.Contains( '&' ) ? text.Replace( "&lt;", "<" ).Replace( "&gt;", ">" ).Replace( "&quot;", "\"" ).Replace( "&apos;", "'" ).Replace( "&amp;", "&" ) : text;
}
