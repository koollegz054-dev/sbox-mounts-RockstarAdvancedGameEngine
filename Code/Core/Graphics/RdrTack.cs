using System;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>What a horse of RDR1 has on.</summary>
internal enum Tack { Saddle, Harness, Bare }

/// <summary>
/// Which parts of a horse's model are its saddle, harness, bridle and so on. The model holds all of them at once, along
/// with a horn that only a unicorn should have, and the game takes off what isn't wanted.
/// </summary>
internal sealed class RdrTack
{
	const int Blanket = 8, Saddle = 9, Harness = 10, Bridle = 11, Horn = 22, Usual = 21;
	const byte None = 0xFF;
	readonly byte[] parts;
	RdrTack( byte[] table ) => parts = table;

	/// <param name="table">The same bytes as <see cref="RdrWardrobe"/> reads.</param>
	/// <param name="count">How many parts the model has.</param>
	public static RdrTack Read( ReadOnlySpan<byte> table, int count ) => table.Length > Horn && table[Bridle] < count && table[Bridle] > 0 ? new( table.ToArray() ) : null;

	/// <summary>Takes off everything but what's asked for.</summary>
	/// <param name="unicorn">Whether it's supposed to have a horn.</param>
	public void Wear( RageModel model, Tack wanted, bool unicorn )
	{
		// Only the simplest saddle can be the first part. In any other place a zero means there's no such thing.
		bool Has( int slot ) => parts[slot] != None && (parts[slot] > 0 || slot == Blanket);
		foreach ( var meshes in model.Lods )
		{
			void Remove( int slot ) { if ( Has( slot ) ) meshes.RemoveAll( x => x.Part == parts[slot] ); }
			// The second saddle is the first with bags on
			if ( wanted != Tack.Saddle || Has( Saddle ) ) Remove( Blanket );
			if ( wanted != Tack.Saddle ) Remove( Saddle );
			if ( wanted != Tack.Harness ) Remove( Harness );
			if ( wanted == Tack.Bare ) Remove( Bridle );
			if ( Has( Horn ) && Has( Usual ) ) Remove( unicorn ? Usual : Horn );
			// A second tail, for the game's cloth to move. The body has one that moves with its bones.
			if ( meshes.Any( x => x.Skinned ) ) meshes.RemoveAll( x => !x.Skinned );
		}
	}
}
