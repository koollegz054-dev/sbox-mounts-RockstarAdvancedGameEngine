using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Io;

namespace RageMounts.Rdr2;

/// <summary>Which programs work out what about somebody's body in Red Dead Redemption 2, and what their clothes tell those.</summary>
internal sealed class Rules8
{
	/// <summary>What one thing somebody wears brings: more programs, by the name of a set of them, and numbers for any of them.</summary>
	sealed record Brought( uint Set, (uint Name, float Value)[] Says );

	/// <summary>By the name of a set, the files its programs are in and which of those.</summary>
	readonly Dictionary<uint, List<(uint File, List<uint> Programs)>> sets = [];
	readonly Dictionary<uint, Brought> pieces = [];

	/// <summary>
	/// The numbers that pieces give go by hashes of their names, and the programs know them by another kind of hash, so it takes the
	/// name to get from one to the other. Some of the names are known. The first few aren't, and are here by what they do.
	/// </summary>
	static readonly Dictionary<uint, ushort> known = new()
	{
		// How high a hat is, how far forward and to the side, and its three turns. Then whether it's one that hair has to go under, how much more, and how much of a brim it has.
		[0x5325c230] = 19421, [0xb663d523] = 6853, [0x9a133d54] = 24990, [0x7abbf9a2] = 56273, [0xf2e446c4] = 55535, [0xce9b3566] = 57778, [0x667e57ef] = 53655, [0x4b384e58] = 52512, [0xa8039368] = 25031
	};
	static readonly string[] names = ["hat_gender", "neckvolume", "torsovolume", "collarvolume", "leftshouldervolume", "rightshouldervolume", "hair_offset_back", "hair_offset_rightleft", "hair_offset_ramp_back", "hair_offset_ramp_forward", "hair_offset_ramp_rightleft",
		"hair_offset_horizontal_back", "hair_offset_horizontal_front", "iscoat", "l_holsterposition", "r_holsterposition", "weightchinoffset"];

	static Rules8() { foreach ( var name in names ) known[RageHash.Of( name )] = BoneOf( name ); }

	/// <summary>The number a bone or a control goes by, from its name.</summary>
	static ushort BoneOf( string name )
	{
		uint hash = 0;
		foreach ( var c in name )
		{
			hash = (hash << 4) + char.ToUpperInvariant( c );
			var top = hash & 0xF0000000;
			if ( top != 0 ) hash = (hash ^ top >> 24) & ~top;
		}
		return (ushort)(hash % 0xFE8F + 0x170);
	}

	/// <summary>Reads which programs there are in every set. It's a list of names inside each other.</summary>
	public void ReadSets( byte[] file )
	{
		var text = Encoding.UTF8.GetString( file );
		List<(uint, List<uint>)> set = null;
		List<uint> group = null;
		for ( var at = text.IndexOf( '<' ); at >= 0; at = text.IndexOf( '<', at + 1 ) )
		{
			var end = text.IndexOf( '>', at );
			if ( end < 0 ) break;
			var tag = text.AsSpan( at + 1, end - at - 1 );
			if ( tag.StartsWith( "Item " ) && tag.IndexOf( "key=\"" ) is >= 0 and var from )
			{
				var key = tag[(from + 5)..];
				var hash = RageHash.Of( key[..Math.Max( 0, key.IndexOf( '"' ) )].ToString() );
				if ( tag.IndexOf( "\"fwExpressionSet\"" ) >= 0 ) { sets[hash] = set = []; group = null; }
				else if ( tag.IndexOf( "\"fwExpressionItem\"" ) >= 0 && !key[..Math.Max( 0, key.IndexOf( '"' ) )].Contains( "_lod", StringComparison.OrdinalIgnoreCase ) ) group?.Add( hash );
			}
			else if ( tag is "DictId" && text.IndexOf( '<', end ) is > 0 and var stop ) set?.Add( (RageHash.Of( text[(end + 1)..stop].Trim() ), group = []) );
		}
	}

	/// <summary>Reads what everything there is to wear brings with it.</summary>
	public void ReadPieces( byte[] list )
	{
		foreach ( var one in new PsoFile( list ).Root.Items( "0x3173c139" ) )
		{
			var set = one.Hashed( "0xb0ef9c2a" );
			(uint, float)[] says = [.. one.Items( "expressions" ).Select( x => (x.Hashed( "0xc44f7938" ), x.Float( "0x39fa7544" )) )];
			if ( set != 0 || says.Length > 0 ) pieces[one.Hashed( "guid" )] = new( set, says );
		}
	}

	/// <summary>Everything that works on somebody. Null if there's nothing.</summary>
	/// <param name="body">The name of the set of programs for their body and face.</param>
	/// <param name="told">What their outfit says.</param>
	/// <param name="find">Finds a file of programs.</param>
	public Expressions8 Of( uint body, IEnumerable<uint> worn, IEnumerable<(ushort Which, float Value)> told, Func<uint, RageFile> find )
	{
		var made = new Expressions8();
		void Add( uint set )
		{
			if ( !sets.TryGetValue( set, out var groups ) ) return;
			foreach ( var (file, programs) in groups ) if ( programs.Count > 0 && find( file ) is { } found ) found.Take( r => { made.Add( r, programs ); return true; } );
		}
		Add( body );
		foreach ( var one in worn )
		{
			if ( !pieces.TryGetValue( one, out var brought ) ) continue;
			Add( brought.Set );
			foreach ( var (name, value) in brought.Says )
			{
				made.Tell( name, value );
				if ( known.TryGetValue( name, out var which ) ) made.Tell( Expressions8.OfPieces, which, value );
			}
		}
		foreach ( var (which, value) in told ) made.Tell( Expressions8.OfOutfit, which, value );
		return made.Count > 0 ? made : null;
	}
}
