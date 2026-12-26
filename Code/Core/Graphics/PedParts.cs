using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>What a GTA IV character wears in one slot: which model, and which of its textures.</summary>
internal readonly record struct PedPiece( int Drawable, int Texture );

/// <summary>Puts GTA IV characters together from the pieces they're stored as.</summary>
internal static class PedParts
{
	/// <summary>In the order the game numbers them.</summary>
	public static readonly string[] Slots = ["head", "uppr", "lowr", "suse", "hand", "feet", "jack", "hair", "sus2", "teef", "face"];

	/// <summary>Where a character's extras can go, in the game's order. All of these hang from the head.</summary>
	static readonly string[] Places = ["head", "eyes", "ears", "mouth"];
	/// <summary>What a character has on if nothing says: their first hat.</summary>
	public static readonly IReadOnlyList<(int Which, int Where)> FirstHat = [(0, 0)];

	/// <summary>Finds hats, glasses and earrings, ready to follow the head.</summary>
	/// <param name="find">Reads one by name, or gives null if there isn't one.</param>
	public static List<RageModel> Props( Func<string, RageModel> find, IEnumerable<(int Which, int Where)> worn, int head )
	{
		var result = new List<RageModel>();
		foreach ( var (which, where) in worn )
		{
			if ( head < 0 || where < 0 || where >= Places.Length || find( $"p_{Places[where]}_{which:000}" ) is not { } prop ) continue;
			foreach ( var mesh in prop.Lods.SelectMany( x => x ) ) (mesh.Skinned, mesh.Bone) = (false, head);
			result.Add( prop );
		}
		return result;
	}

	/// <summary>Finds the model for each slot and gives it the texture it should be wearing.</summary>
	/// <param name="find">Reads a piece by name, or gives null if there isn't one.</param>
	/// <param name="texture">The name of the first of this character's textures that starts with the text given, or null.</param>
	/// <param name="outfit">What's worn, by slot. Anything not listed wears its first.</param>
	public static List<RageModel> Dress( Func<string, RageModel> find, Func<string, string> texture, IReadOnlyDictionary<int, PedPiece> outfit )
	{
		var parts = new List<RageModel>();
		for ( var slot = 0; slot < Slots.Length; slot++ )
		{
			var wanted = outfit is not null && outfit.TryGetValue( slot, out var chosen ) ? chosen : default;
			var piece = Piece( find, slot, wanted.Drawable );
			if ( piece is null && wanted.Drawable != 0 ) piece = Piece( find, slot, (wanted = default).Drawable );
			if ( piece is null ) continue;

			var start = $"{Slots[slot]}_diff_";
			string Named( int letter ) => texture( $"{start}{wanted.Drawable:000}_{(char)('a' + Math.Clamp( letter, 0, 25 ))}_" );
			if ( (Named( wanted.Texture ) ?? Named( 0 )) is { } name )
				foreach ( var material in piece.Materials )
					// Some are left empty, because the game always fills them in
					if ( material.Diffuse is null || material.Diffuse.StartsWith( start, StringComparison.OrdinalIgnoreCase ) )
						material.Diffuse = name;
			parts.Add( piece );
		}
		return parts;
	}

	static RageModel Piece( Func<string, RageModel> find, int slot, int number ) =>
		new[] { "u", "r", "m" }.Select( x => find( $"{Slots[slot]}_{number:000}_{x}" ) ).FirstOrDefault( x => x is not null );
}
