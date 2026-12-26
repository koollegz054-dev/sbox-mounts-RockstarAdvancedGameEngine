using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RageMounts.Core.Cutscenes;

/// <summary>A node of RBF, Rockstar's binary form of XML. Attributes and child elements are both children.</summary>
internal sealed class RbfNode
{
	public const uint Magic = 0x30464252;
	public string Name = "";
	/// <summary>float, uint, bool, string, RVec3 or byte[]. Null for elements that only hold children.</summary>
	public object Value;
	public List<RbfNode> Children = [];

	public RbfNode this[string name] => Children.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
	public IEnumerable<RbfNode> Descendants() => Children.SelectMany( x => x.Descendants().Prepend( x ) );

	object Payload => Value ?? Children.FirstOrDefault( x => x.Name is "" or "value" )?.Value;
	public float? Number => Payload switch
	{
		float f => f,
		uint u => (int)u,
		bool b => b ? 1 : 0,
		string s when float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) => f,
		_ => null
	};
	public string Text => Payload switch { string s => s.TrimEnd( '\0' ), byte[] b => Encoding.Latin1.GetString( b ).TrimEnd( '\0' ), _ => null };
	public RVec3? Vector => Payload is RVec3 v ? v : this["x"]?.Number is { } x && this["y"]?.Number is { } y && this["z"]?.Number is { } z ? new RVec3( x, y, z ) : null;

	public static bool HasMagic( ReadOnlySpan<byte> d ) => d.Length > 8 && BinaryPrimitives.ReadUInt32LittleEndian( d ) == Magic;

	public static RbfNode Read( byte[] file )
	{
		if ( !HasMagic( file ) ) throw new RageFormatException( "not an RBF document" );
		var names = new List<string>();
		var root = new RbfNode();
		var stack = new Stack<RbfNode>();
		stack.Push( root );
		var at = 4;

		ReadOnlySpan<byte> Take( int n )
		{
			if ( n < 0 || at + n > file.Length ) throw new RageFormatException( "RBF document is truncated" );
			at += n;
			return file.AsSpan( at - n, n );
		}

		while ( at < file.Length )
		{
			var index = Take( 1 )[0];
			if ( index == 0xFF )
			{
				if ( Take( 1 )[0] != 0xFF ) throw new RageFormatException( "RBF close tag is malformed" );
				stack.Pop();
				if ( stack.Count <= 1 ) break;
				continue;
			}
			if ( index == 0xFD )
			{
				if ( Take( 1 )[0] != 0xFF ) throw new RageFormatException( "RBF data tag is malformed" );
				stack.Peek().Value = Take( BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) ) ).ToArray();
				continue;
			}

			var type = Take( 1 )[0];
			if ( index == names.Count ) names.Add( Encoding.ASCII.GetString( Take( BinaryPrimitives.ReadInt16LittleEndian( Take( 2 ) ) ) ) );
			else if ( index > names.Count ) throw new RageFormatException( $"RBF uses name {index} before defining it" );
			var node = new RbfNode { Name = names[index] };
			stack.Peek().Children.Add( node );
			switch ( type )
			{
				case 0x00:
					Take( 6 );
					if ( stack.Count > 256 ) throw new RageFormatException( "RBF is nested too deeply" );
					stack.Push( node );
					break;
				case 0x10: node.Value = BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) ); break;
				case 0x20: node.Value = true; break;
				case 0x30: node.Value = false; break;
				case 0x40: node.Value = BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) ); break;
				case 0x50: { var d = Take( 12 ); node.Value = new RVec3( BinaryPrimitives.ReadSingleLittleEndian( d ), BinaryPrimitives.ReadSingleLittleEndian( d[4..] ), BinaryPrimitives.ReadSingleLittleEndian( d[8..] ) ); break; }
				case 0x60: node.Value = Encoding.Latin1.GetString( Take( BinaryPrimitives.ReadInt16LittleEndian( Take( 2 ) ) ) ); break;
				default: throw new RageFormatException( $"RBF value type 0x{type:x2} isn't known" );
			}
		}
		return root.Children.FirstOrDefault() ?? throw new RageFormatException( "RBF document is empty" );
	}
}
