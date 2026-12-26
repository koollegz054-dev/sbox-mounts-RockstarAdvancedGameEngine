using System;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>
/// The player of RDR1 carries every version of himself in one model: gloves and bare hands, a bandana over his face, and
/// each bullet on his belts. The game shows the ones that apply. This is its table of which part is which.
/// </summary>
internal sealed class RdrWardrobe
{
	/// <summary>Bytes in the table, one for each thing that can be put on or taken off.</summary>
	public const int Size = 64;
	const int Bandana = 26, LeftGlove = 27, RightGlove = 28, LeftHand = 29, RightHand = 30;
	const byte None = 0xFF;

	readonly byte[] parts;
	RdrWardrobe( byte[] table ) => parts = table;

	/// <summary>Reads the table. Null for the many characters who don't use it, and have zeroes there or nothing at all.</summary>
	/// <param name="count">How many parts the model has.</param>
	public static RdrWardrobe Read( ReadOnlySpan<byte> table, int count )
	{
		var used = table.ToArray().Where( x => x != None ).ToArray();
		return table.Length == Size && used.Length > 1 && used.Distinct().Count() == used.Length && used.All( x => x < count ) ? new( table.ToArray() ) : null;
	}

	/// <summary>
	/// Takes off what isn't being worn. Hands are bare unless gloves are all there is, as cutscenes don't say.
	/// </summary>
	/// <param name="bandana">Whether the bandana is up over his face. Cutscenes do say this.</param>
	public void Dress( RageModel model, bool bandana )
	{
		bool Has( int slot ) => parts[slot] != None;
		foreach ( var meshes in model.Lods )
		{
			void Remove( int slot ) { if ( Has( slot ) ) meshes.RemoveAll( x => x.Part == parts[slot] ); }
			if ( !bandana ) Remove( Bandana );
			if ( Has( LeftHand ) ) Remove( LeftGlove );
			if ( Has( RightHand ) ) Remove( RightGlove );
		}
	}
}
