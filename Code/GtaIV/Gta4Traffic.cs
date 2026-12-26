using System.Globalization;
using RageMounts.Core;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.GtaIv;

/// <summary>Where Liberty City's traffic drives and its people walk, and who they are in each part of it.</summary>
public sealed partial class Gta4Mount
{
	RageFileIndex paths;

	/// <summary>The files that say so, which nothing else needs, so their archives are only opened for this.</summary>
	RageFileIndex Paths()
	{
		lock ( worldLock )
		{
			if ( paths is not null ) return paths;
			var found = new RageFileIndex();
			foreach ( var layer in Base.Layers )
				foreach ( var name in new[] { "paths", "navmeshes" } )
					if ( Storage.FileExists( $"{layer}pc/data/cdimages/{name}.img" ) ) IndexArchive( $"{layer}pc/data/cdimages/{name}.img", found.Add );
			return paths = found;
		}
	}

	internal override RoadMap ReadRoads()
	{
		var files = Paths();
		var roads = RoadMap.ReadGta( area => files.Get( $"nodes{area.ToString( CultureInfo.InvariantCulture )}.nod" ) is { } file ? Try( file.Name, file.Read ) : null );
		Say( $"{roads.Nodes.Length} road nodes and {roads.Links.Length} links between them" );
		return roads;
	}

	internal override WalkMap OpenWalks()
	{
		var files = Paths();
		return new( false, WalkTile.GtaSize, WalkTile.GtaNumber, number => files.Get( WalkTile.GtaFile( number ) ) is { } file ? Try( file.Name, () => { using var resource = file.OpenResource(); return WalkTile.ReadGta( resource ); } ) : null );
	}

	internal override Func<RVec3, Crowd> ReadPopulace()
	{
		var people = new GtaPopulace( BaseText( "common/data/info.zon" ), BaseText( "common/data/popcycle.dat" ), BaseText( "common/data/cargrp.dat" ), BaseText( "common/data/pedgrp.dat" ), Models.ContainsKey, x => SpecOf( x ).Often );
		Say( $"who's about in {people.Count} parts of {WorldName}" );
		return people.At;
	}
}
