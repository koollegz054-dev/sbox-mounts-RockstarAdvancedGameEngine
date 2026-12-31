using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core;

namespace RageMounts.Rdr2;

/// <summary>
/// What grows on the two leads. Their hair and beards get longer by the day and are cut at the barber's, so the game keeps those
/// apart from what they wear, and most of their outfits have neither. Each length there is of a beard is three pieces.
/// </summary>
/// <param name="Head">What the piece with their face is called.</param>
/// <param name="Hair">The hair they have when an outfit doesn't come with any.</param>
/// <param name="Beard">The same for the chin, the cheeks and the lip.</param>
/// <param name="Tint">Where the colour of theirs is among all those hair comes in.</param>
/// <param name="Sick">Their face once they've nearly died of what they have, if there's one.</param>
internal sealed record Face8( uint Head, uint Hair, uint[] Beard, (byte, byte, byte) Tint, uint Sick )
{
	static readonly uint strands = RageHash.Of( "hair_gen_999_c0_999_ab" ), bristles = RageHash.Of( "player_three_ms1_beard_000_c0_000_ab" ), colours = RageHash.Of( "metaped_tint_hair" ), hat = RageHash.Of( "player_zero_hat_000" );

	static uint[] Long( string who, int length ) => [.. new[] { "chin", "chops", "stache" }.Select( x => RageHash.Of( $"{who}_beard_shv_{x}_000_{length:00}" ) )];

	static readonly Dictionary<string, Face8> known = new( StringComparer.OrdinalIgnoreCase )
	{
		["player_zero"] = new( RageHash.Of( "player_zero_head_000" ), RageHash.Of( "player_zero_hair_s01_l05_p0" ), Long( "player_zero", 3 ), (24, 66, 77), RageHash.Of( "player_zero_headbald_000_c2_000_ab" ) ),
		["player_three"] = new( RageHash.Of( "player_three_ms1_head_1000" ), RageHash.Of( "player_zero_hair_s01_l07_p0" ), Long( "player_three_ms1", 2 ), (11, 8, 13), 0 ),
	};

	/// <summary>The scenes Arthur dies in. He's as ill as he gets in those and nowhere else.</summary>
	static readonly HashSet<string> last = new( StringComparer.OrdinalIgnoreCase ) { "fin1_ext", "fin1_ext2" };

	/// <summary>Which face somebody has in a scene, or 0 for the one they always have.</summary>
	public static uint In( string scene, string who ) => last.Contains( scene ?? "" ) && known.GetValueOrDefault( who ?? "" ) is { } one ? one.Sick : 0;

	static readonly Dictionary<uint, int> beardSlot = BeardSlots();
	static Dictionary<uint, int> BeardSlots()
	{
		var result = new Dictionary<uint, int>();
		foreach ( var name in new[] { "player_zero", "player_three_ms1" } )
			for ( var length = 0; length <= 10; length++ )
			{
				var parts = Long( name, length );
				for ( var i = 0; i < parts.Length; i++ ) result[parts[i]] = i;
			}
		return result;
	}
	internal static bool IsHead( string who, Piece8 piece ) => known.TryGetValue( who, out var face ) && face.Head == piece.Drawable;
	internal static bool IsBeard( Piece8 piece ) => piece.Albedo == bristles || beardSlot.ContainsKey( piece.Drawable );

	/// <summary>Adds what an outfit leaves out. One without a head is only clothes, so that stays as it is.</summary>
	/// <param name="face">The hash of the picture of their face, when it isn't the one the outfit has.</param>
	public static Outfit8 Finish( string who, Outfit8 outfit, uint face = 0 )
	{
		if ( outfit is null || known.GetValueOrDefault( who ) is not { } one || !outfit.Pieces.Any( x => x.Drawable == one.Head ) ) return outfit;
		var (first, second, third) = one.Tint;
		var pieces = new List<Piece8>( outfit.Pieces );
		if ( !pieces.Exists( x => x.Albedo == strands || x.Drawable == one.Hair ) )
			pieces.Add( new( one.Hair, strands, RageHash.Of( "hair_gen_999_c0_999_nm" ), 0x51536762, colours, first, second, third ) );
		// Preserve custom styles we cannot identify. An outfit may specify only one of the three slots.
		if ( !pieces.Exists( x => x.Albedo == bristles && !beardSlot.ContainsKey( x.Drawable ) ) )
			for ( var slot = 0; slot < one.Beard.Length; slot++ )
				if ( !pieces.Exists( x => beardSlot.GetValueOrDefault( x.Drawable, -1 ) == slot ) )
					pieces.Add( new( one.Beard[slot], bristles, RageHash.Of( "beard_mr1_000_c0_000_nm" ), 0xf4fd0d09, colours, first, second, third ) );
		if ( face != 0 )
		{
			// He has given his hat away by then
			pieces.RemoveAll( x => x.Drawable == hat );
			for ( var i = 0; i < pieces.Count; i++ ) if ( pieces[i].Drawable == one.Head ) pieces[i] = pieces[i] with { Albedo = face };
		}
		return outfit with { Pieces = [.. pieces] };
	}
}
