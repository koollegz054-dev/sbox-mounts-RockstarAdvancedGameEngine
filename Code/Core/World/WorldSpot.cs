using System;
using System.Collections.Generic;

namespace RageMounts.Core.World;

/// <summary>What stands around one place on a map, to find something in that's only known by its model and where it is.</summary>
internal sealed class WorldSpot
{
	/// <summary>Metres between two places given for the same thing at most. Files round them differently.</summary>
	const float Same = 0.3f;

	readonly WorldMap map;
	readonly Dictionary<uint, List<int>> byModel = [];

	/// <param name="reach">Metres from there to the nearest of whatever's still part of it.</param>
	public WorldSpot( WorldMap map, RVec3 middle, float reach )
	{
		this.map = map;
		for ( var i = 0; i < map.Nodes.Length; i++ )
		{
			ref readonly var node = ref map.Nodes[i];
			if ( node.Kind < 0 || node.DistanceTo( middle ) - (node.Half == RVec3.Zero ? node.Radius : 0) > reach ) continue;
			var model = ModelOf( map.Kinds[node.Kind] );
			if ( !byModel.TryGetValue( model, out var list ) ) byModel[model] = list = [];
			list.Add( i );
		}
	}

	/// <summary>RDR1's props each have a file to themselves, so its map doesn't need to say which model in it they are.</summary>
	static uint ModelOf( WorldKind kind ) => kind.Hash != 0 ? kind.Hash : RageHash.Of( kind.Name );

	/// <summary>The nodes a model stands at within some metres of a point.</summary>
	public IEnumerable<int> At( uint model, RVec3 place, float within )
	{
		if ( !byModel.TryGetValue( model, out var list ) ) yield break;
		foreach ( var node in list ) if ( (map.Nodes[node].Position - place).LengthSquared <= within * within ) yield return node;
	}

	/// <summary>Adds a node and everything that takes over from it close by.</summary>
	public void Add( int node, HashSet<int> into )
	{
		if ( !into.Add( node ) ) return;
		var (first, count) = (map.Nodes[node].First, map.Nodes[node].Count);
		for ( var i = first; i < first + count; i++ ) Add( i, into );
	}

	/// <summary>
	/// Compares the map with how a scene has the same place, which for an episode isn't the same: it has other things in it,
	/// and some of what's there has another model by the same name.
	/// </summary>
	/// <param name="scene">Everything around the scene. All of it, or the map would seem to have more than it does.</param>
	/// <param name="changed">Whether a model isn't the one the map has.</param>
	/// <param name="counts">Which of the map's nodes to look at.</param>
	/// <returns>What the map lacks, and the nodes it shouldn't have.</returns>
	public (List<Placement> Lacks, HashSet<int> Extra) Compare( IEnumerable<Placement> scene, Func<uint, bool> changed, Func<WorldNode, bool> counts )
	{
		var lacks = new List<Placement>();
		var both = new HashSet<int>();
		foreach ( var piece in scene )
		{
			var found = -1;
			var nearest = Same * Same;
			if ( byModel.TryGetValue( piece.Model, out var list ) )
				foreach ( var node in list )
					if ( (map.Nodes[node].Position - piece.Position).LengthSquared is var away && away <= nearest && !both.Contains( node ) ) (found, nearest) = (node, away);
			if ( found < 0 || changed( piece.Model ) ) lacks.Add( piece ); else both.Add( found );
		}
		var extra = new HashSet<int>();
		foreach ( var list in byModel.Values )
			foreach ( var node in list )
				if ( !both.Contains( node ) && !map.Kinds[map.Nodes[node].Kind].IsFar && counts( map.Nodes[node] ) ) extra.Add( node );
		return (lacks, extra);
	}
}
