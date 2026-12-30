using System.Buffers.Binary;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.GtaV;

/// <summary>What GTA V's list of people says about one of them.</summary>
/// <param name="Props">The name of what their hats and glasses are in.</param>
/// <param name="Face">The hash of the file that works out their face, or zero.</param>
/// <param name="Moves">The hashes of the animations of how they get about, best first.</param>
internal sealed record PedNote( string Props, uint Face, uint[] Moves, bool Woman, bool Animal )
{
	static readonly uint nothing = RageHash.Of( "null" ), woman = RageHash.Of( "CIVFEMALE" ), animal = RageHash.Of( "ANIMAL" );

	public static Dictionary<uint, PedNote> Read( byte[] file )
	{
		static uint Real( uint name ) => name == nothing ? 0 : name;
		var result = new Dictionary<uint, PedNote>();
		foreach ( var x in new PsoFile( file ).Root.Items( "InitDatas" ) )
		{
			if ( x.Text( "Name" ) is not { Length: > 0 } name ) continue;
			var kind = x.Hashed( "Pedtype" );
			// Some women are here for what they do and not as one, but they move like one
			var moves = new[] { Real( x.Hashed( "MovementClipSet" ) ), Real( x.Hashed( "ClipDictionaryName" ) ) }.Where( m => m != 0 ).Distinct().ToArray();
			var isWoman = kind == woman || name.Contains( "_f_", StringComparison.OrdinalIgnoreCase ) || moves.Contains( RageHash.Of( "move_f@generic" ) );
			result[RageHash.Of( name )] = new( x.Text( "PropsName" ) is { Length: > 0 } props && !props.Equals( "null", StringComparison.OrdinalIgnoreCase ) ? props : null, Real( x.Hashed( "ExpressionDictionaryName" ) ), moves, isWoman, kind == animal );
		}
		return result;
	}
}

/// <summary>GTA V's texts (.gxt2), by the hashes of what they're called.</summary>
internal static class Texts7
{
	const uint Magic = 0x47585432;

	public static Dictionary<uint, string> Read( byte[] file )
	{
		uint U32( int at ) => at >= 0 && at + 4 <= file.Length ? BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( at ) ) : throw new RageFormatException( "texts are truncated" );
		if ( U32( 0 ) != Magic ) throw new RageFormatException( "not a file of texts" );
		var count = U32( 4 );
		if ( 8 + count * 8L > file.Length ) throw new RageFormatException( "texts are truncated" );
		var result = new Dictionary<uint, string>( (int)count );
		for ( var i = 0; i < count; i++ )
		{
			var at = (int)U32( 12 + i * 8 );
			if ( at < 0 || at >= file.Length ) continue;
			var end = file.AsSpan( at ).IndexOf( (byte)0 );
			result[U32( 8 + i * 8 )] = Encoding.UTF8.GetString( end < 0 ? file.AsSpan( at ) : file.AsSpan( at, end ) );
		}
		return result;
	}
}
