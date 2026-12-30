using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core;
using RageMounts.Core.Io;

namespace RageMounts.Rdr2;

/// <summary>One thing somebody wears or is made of, by the hashes of what it's called: a model, its textures and what they're dyed with.</summary>
internal readonly record struct Piece8( uint Drawable, uint Albedo, uint Normal, uint Material, uint Palette, byte First, byte Second, byte Third );

/// <summary>Everything somebody has on at once, their head and hands among it.</summary>
/// <param name="Says">Numbers for what's worked out about them: how their hat sits, and for most people what their face is like.</param>
internal sealed record Outfit8( uint Name, Piece8[] Pieces, (ushort Which, float Value)[] Says );

/// <summary>
/// Reads what Red Dead Redemption 2's people can wear. The bodies they have are only bones. Everything there is to see of them,
/// down to their teeth, is a piece, and a file for each lists the outfits those make up.
/// </summary>
internal static class Outfits8
{
	// The game's own names for these aren't known, only what they come to
	const string Name = "0xe6e17f14", Pieces = "0x685a958d", Says = "0x86cf602a";

	public static List<Outfit8> Read( byte[] file )
	{
		var result = new List<Outfit8>();
		foreach ( var one in new PsoFile( file ).Root.Items( "outfits" ) )
			result.Add( new( one.Hashed( Name ), [.. one.Items( Pieces ).Where( x => x.Float( "probability", 1 ) >= 0.5f ).Select( x => new Piece8(
				x.Hashed( "drawable" ), x.Hashed( "albedo" ), x.Hashed( "normal" ), x.Hashed( "material" ), x.Hashed( "palette" ), (byte)x.Int( "tint0" ), (byte)x.Int( "tint1" ), (byte)x.Int( "tint2" ) ) ).Where( x => x.Drawable != 0 )],
				[.. one.Items( Says ).Select( x => ((ushort)x.Int( "0x1b60404d" ), x.Float( "0x1e720953" )) )] ) );
		return result;
	}

	/// <summary>The textures that are dyed, by the hashes of their names, and all of those the list knows of.</summary>
	public static (HashSet<uint> Dyed, HashSet<uint> Known) ReadDyed( byte[] list )
	{
		HashSet<uint> dyed = [], known = [];
		foreach ( var one in new PsoFile( list ).Root.Items( "0xb4688e18" ) )
		{
			var name = one.Hashed( "guid" );
			known.Add( name );
			if ( one.Bool( "0xb03b6e39" ) ) dyed.Add( name );
		}
		return (dyed, known);
	}

	/// <summary>Adds which file each model and texture is in, from the list one of the game's archives comes with.</summary>
	public static void ReadPlaces( byte[] manifest, Dictionary<uint, uint> into )
	{
		if ( !PsoFile.Is( manifest ) ) return;
		foreach ( var (name, one) in new PsoFile( manifest ).Root.Map( "0x7f091f5a" ) )
			if ( one.Hashed( "owner" ) is var owner and not 0 ) into[name] = owner;
		// Most animations are in bundles, with what would have been a dozen files in each
		foreach ( var bundle in new PsoFile( manifest ).Root.Items( "0x637c584a" ) )
			if ( bundle.Hashed( "0x215b8db4" ) is var file and not 0 ) foreach ( var name in bundle.Ints( "0x03a8f0d3" ) ) into[(uint)name] = file;
	}
}
