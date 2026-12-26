using System.Globalization;
using RageMounts.Core;
using RageMounts.Core.Driving;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Rdr1;

/// <summary>Where RDR1's people ride, drive and walk, and who they are in each part of it.</summary>
public sealed partial class Rdr1Mount
{
	RdrPopulace populace;

	internal override RoadMap ReadRoads()
	{
		var curves = Find( "swaicurves.wsi" ) is { } file ? Try( file.Name, () => { using var resource = file.OpenResource(); return RdrCurves.Read( resource, 7 ); }, [] ) : [];
		var roads = RoadMap.Join( curves );
		Say( $"{curves.Count( x => x.Road )} roads and {curves.Count( x => !x.Road )} trails, as {roads.Nodes.Length} nodes" );
		return roads;
	}

	internal override WalkMap OpenWalks()
	{
		var index = Find( "territory.wnm" ) is { } file ? Try( file.Name, () => { using var resource = file.OpenResource(); return WalkTile.ReadRdrIndex( resource ); }, [] ) : [];
		if ( index.Count == 0 ) Warn( "where people can walk wasn't found, so nobody will" );
		static (int, int) Key( float x, float z ) => ((int)MathF.Floor( x / WalkTile.RdrSize ), (int)MathF.Floor( z / WalkTile.RdrSize ));
		var squares = new Dictionary<(int, int), int>();
		foreach ( var (number, (x, z, _)) in index ) squares[Key( x, z )] = number;
		return new( true, WalkTile.RdrSize, ( x, z ) => squares.TryGetValue( Key( x, z ), out var number ) ? number : -1, number =>
		{
			var (x, z, at) = index[number];
			return Find( $"territory_{at.ToString( "000", CultureInfo.InvariantCulture )}.wnm" ) is { } part ? Try( part.Name, () => { using var resource = part.OpenResource(); return WalkTile.ReadRdr( resource, number, x, z ); } ) : null;
		} );
	}

	internal override Func<RVec3, Crowd> ReadPopulace()
	{
		populace = new RdrPopulace( Models.Values.Where( x => x.Kind == AssetKind.Character ).Select( x => x.Name ), Models.Values.Where( x => x.Kind == AssetKind.Vehicle ).Select( x => (x.Name, SpecOf( x.Name ) is { Kind: VehicleKind.Wagon or VehicleKind.Car } spec ? Math.Max( spec.Often, spec.Kind == VehicleKind.Car ? 60 : 0 ) : 0) ), ReadWorld().Places );
		return populace.At;
	}

	internal override bool IsLived( RVec3 place ) => populace?.InTown( place ) ?? false;
}
