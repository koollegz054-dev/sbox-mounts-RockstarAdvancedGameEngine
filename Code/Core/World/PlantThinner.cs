using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.World;

/// <summary>
/// Makes simpler versions of a plant for further away. The games come with only one of each, made of hundreds of small cards
/// with leaves on. Leaving most of them out and making the rest bigger keeps its outline and how thick it looks.
/// </summary>
internal static class PlantThinner
{
	/// <summary>Cards below which there's nothing to gain.</summary>
	const int FewestCards = 24;

	/// <summary>The part of a model with about this much of its foliage, or null if it has too little for that to matter.</summary>
	/// <param name="share">How much to keep, between 0 and 1.</param>
	public static List<RageMesh> Thin( RageModel model, float share )
	{
		if ( model.Lods.Count == 0 ) return null;
		var result = new List<RageMesh>();
		var thinned = false;
		foreach ( var mesh in model.Lods[0] )
		{
			var made = mesh.Material < model.Materials.Length && model.Materials[mesh.Material].AlphaTest ? Thin( mesh, share ) : null;
			thinned |= made is not null;
			result.Add( made ?? mesh );
		}
		return thinned ? result : null;
	}

	static RageMesh Thin( RageMesh mesh, float share )
	{
		// Corners that share a triangle are the same card
		var group = new int[mesh.Vertices.Length];
		for ( var i = 0; i < group.Length; i++ ) group[i] = i;
		int Find( int v ) { while ( group[v] != v ) v = group[v] = group[group[v]]; return v; }
		for ( var i = 0; i + 2 < mesh.Indices.Length; i += 3 )
		{
			int a = Find( mesh.Indices[i] ), b = Find( mesh.Indices[i + 1] ), c = Find( mesh.Indices[i + 2] );
			group[b] = a; group[Find( c )] = a;
		}
		var cards = new Dictionary<int, (RVec3 Sum, int Count, int Number)>();
		foreach ( var index in mesh.Indices.Distinct() )
		{
			var card = Find( index );
			var known = cards.TryGetValue( card, out var seen ) ? seen : (Sum: RVec3.Zero, Count: 0, Number: cards.Count);
			cards[card] = (known.Sum + mesh.Vertices[index].Position, known.Count + 1, known.Number);
		}
		if ( cards.Count < FewestCards ) return null;

		// A steady rhythm through them keeps some from every part of the plant, as neighbours are next to each other in the file
		bool Kept( int card ) => (int)((cards[card].Number + 1) * share) > (int)(cards[card].Number * share);
		var grow = MathF.Min( 3.2f, 0.92f / MathF.Sqrt( share ) );
		var numbers = new Dictionary<int, int>();
		var corners = new List<RageVertex>();
		var indices = new List<int>();
		for ( var i = 0; i + 2 < mesh.Indices.Length; i += 3 )
		{
			var card = Find( mesh.Indices[i] );
			if ( !Kept( card ) ) continue;
			var (sum, count, _) = cards[card];
			var middle = sum * (1f / count);
			for ( var k = 0; k < 3; k++ )
			{
				var index = mesh.Indices[i + k];
				if ( !numbers.TryGetValue( index, out var number ) )
				{
					numbers[index] = number = corners.Count;
					var v = mesh.Vertices[index];
					v.Position = middle + (v.Position - middle) * grow;
					corners.Add( v );
				}
				indices.Add( number );
			}
		}
		return new RageMesh { Vertices = corners.ToArray(), Indices = indices.ToArray(), Material = mesh.Material, Skinned = mesh.Skinned, Bone = mesh.Bone, Part = mesh.Part };
	}
}
