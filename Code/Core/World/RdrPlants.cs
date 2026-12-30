using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>One tree, bush, rock or clump of grass: which model it is and where it stands.</summary>
/// <param name="Tint">Red, green and blue to multiply its colours with, as pictures have them.</param>
internal readonly record struct RdrPlant( string Model, RVec3 Position, RQuat Rotation, float Scale = 1, uint Tint = 0xFFFFFF );

/// <summary>
/// Everything that grows in RDR1. The world is cut into squares, and each has a list of its trees and one of its grass.
/// The plants themselves are models like any other.
/// </summary>
internal static class RdrPlants
{
	const int TreeSquare = 256, GrassSquare = 128;
	/// <summary>How far the numbers in the files' names are from the world's.</summary>
	const int NameShift = 6144;
	/// <summary>Letters each tree's name has room for. Longer ones are cut short, but only ever in the ".spt" at the end.</summary>
	const int NameLength = 32;

	/// <summary>The tree lists to read for a circle, whether or not there are any.</summary>
	public static IEnumerable<string> TreeFiles( RVec3 point, float radius ) => Squares( point, radius, TreeSquare, x => $"{x}_spd.wsp" );
	/// <summary>The grass lists to read for a circle, whether or not there are any.</summary>
	public static IEnumerable<string> GrassFiles( RVec3 point, float radius ) => Squares( point, radius, GrassSquare, x => $"grass_instancefile_{x}.wsg" );

	static IEnumerable<string> Squares( RVec3 point, float radius, int size, Func<string, string> name )
	{
		int First( float v ) => (int)MathF.Floor( (v - radius + NameShift) / size ) * size;
		int Last( float v ) => (int)MathF.Floor( (v + radius + NameShift) / size ) * size;
		for ( var x = First( point.X ); x <= Last( point.X ); x += size )
			for ( var z = First( point.Z ); z <= Last( point.Z ); z += size )
				if ( x >= 0 && z >= 0 ) yield return name( x.ToString( "x4", CultureInfo.InvariantCulture ) + z.ToString( "x4", CultureInfo.InvariantCulture ) );
	}

	/// <summary>
	/// Reads a square's trees (.wsp), which also include bushes, cactuses and loose rocks. Most only have a position. Those
	/// that lean or were turned by hand have a whole matrix.
	/// </summary>
	public static List<RdrPlant> ReadTrees( RageResource r, RVec3 point, float radius )
	{
		var p = r.Root;
		var result = new List<RdrPlant>();
		var names = r.U32( p + 0x18, "tree names" );
		int kinds = r.U16( p + 0x1C, "tree names" );
		var models = new string[kinds];
		for ( var i = 0; i < kinds; i++ ) models[i] = ModelName( Encoding.ASCII.GetString( r.Slice( names + (uint)i * NameLength, NameLength, "tree names" ) ) );
		string Model( int kind ) => kind < kinds ? models[kind] : null;
		RVec3 min = r.Vec3( p + 0x60, "tree bounds" ), size = r.Vec3( p + 0x70, "tree bounds" );

		var cells = r.U32( p + 0x90, "tree cells" );
		int count = r.U16( p + 0x94, "tree cells" );
		for ( uint c = 0; c < count; c++ )
		{
			var cell = cells + c * 48;
			var middle = r.Vec3( cell, "tree cell" );
			if ( Away( middle, point ) > radius + r.F32( cell + 12, "tree cell" ) + 1 ) continue;

			// Sorted by kind. Their ends and kinds take turns after a zero.
			uint places = r.U32( cell + 0x10, "trees" ), order = r.U32( cell + 0x20, "tree order" );
			int trees = r.U16( cell + 0x14, "trees" ), entries = r.U16( cell + 0x24, "tree order" ), at = 1;
			for ( uint i = 0; i < trees && order != 0; i++ )
			{
				while ( at + 1 < entries && i >= r.U16( order + (uint)(at + 1) * 2, "tree order" ) ) at += 2;
				if ( at + 1 >= entries ) break;
				var place = places + i * 8;
				float Part( uint axis ) => r.U16( place + axis * 2, "tree" ) / 65535f;
				var position = min + new RVec3( Part( 0 ) * size.X, Part( 1 ) * size.Y, Part( 2 ) * size.Z );
				if ( Away( position, point ) <= radius && Model( r.U16( order + (uint)at * 2, "tree order" ) ) is { } model )
					result.Add( new( model, position, Turned( r.U8( place + 7, "tree" ) % 3 * 120 ) ) );
			}

			places = r.U32( cell + 0x18, "placed trees" );
			trees = r.U16( cell + 0x1C, "placed trees" );
			for ( uint i = 0; i < trees; i++ )
			{
				var place = places + i * 80;
				var position = r.Vec3( place + 0x40, "placed tree" );
				if ( Away( position, point ) > radius || Model( r.U8( place + 6, "placed tree" ) ) is not { } model ) continue;
				RVec3 x = r.Vec3( place + 0x10, "placed tree" ), y = r.Vec3( place + 0x20, "placed tree" ), z = r.Vec3( place + 0x30, "placed tree" );
				var scale = MathF.Sqrt( y.LengthSquared );
				if ( scale is > 0.01f and < 100 ) result.Add( new( model, position, RdrSector.Matrix( x * (1 / scale), y * (1 / scale), z * (1 / scale) ), scale ) );
			}
		}
		return result;
	}

	/// <summary>Reads a square's grass (.wsg): for each kind, its clumps' places within a box, a byte along each side with the last side first.</summary>
	public static List<RdrPlant> ReadGrass( RageResource r, RVec3 point, float radius )
	{
		var result = new List<RdrPlant>();
		foreach ( var field in r.Array32( r.Root + 8, "grass" ) )
		{
			if ( field == 0 || r.String( r.U32( field + 0x60, "grass name" ) ) is not { Length: > 0 } name ) continue;
			RVec3 max = r.Vec3( field + 0x10, "grass bounds" ), min = r.Vec3( field + 0x20, "grass bounds" ), size = r.Vec3( field + 0x30, "grass bounds" );
			if ( RdrSector.Distance( min with { Y = point.Y }, max with { Y = point.Y }, point ) > radius ) continue;
			var buffer = r.U32( field + 0x58, "grass buffer" );
			if ( buffer == 0 ) continue;
			int count = r.U16( buffer + 4, "grass count" );
			var start = r.U32( buffer + 16, "grass" );
			if ( start == 0 ) start = r.U32( buffer + 8, "grass" );
			if ( start == 0 ) continue;
			var data = r.Slice( start, count * 4, "grass" );
			var model = $"p_{name.ToLowerInvariant()}x";
			for ( var i = 0; i < count; i++ )
			{
				var position = min + new RVec3( data[i * 4 + 2] / 255f * size.X, data[i * 4 + 1] / 255f * size.Y, data[i * 4] / 255f * size.Z );
				// Nothing says how each is turned, so take something that stays the same and doesn't line up
				if ( Away( position, point ) <= radius ) result.Add( new( model, position, Turned( (data[i * 4] * 73 + data[i * 4 + 2] * 151 + i * 37) % 360 ) ) );
			}
		}
		return result;
	}

	/// <summary>"ST_JoshuaTree01.spt" as the model that stands in for it, "st_joshuatree01x".</summary>
	static string ModelName( string tree )
	{
		if ( tree.IndexOf( '\0' ) is var end and >= 0 ) tree = tree[..end];
		if ( tree.LastIndexOf( '.' ) is var dot and >= 0 ) tree = tree[..dot];
		return tree.Length == 0 ? null : $"{tree.ToLowerInvariant()}x";
	}

	static float Away( RVec3 a, RVec3 b ) => MathF.Sqrt( (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z) );
	static RQuat Turned( float degrees ) => new( 0, MathF.Sin( degrees * MathF.PI / 360 ), 0, MathF.Cos( degrees * MathF.PI / 360 ) );
}

/// <summary>Plants of one kind that stand close together, which are drawn as one thing.</summary>
/// <param name="Places">In no particular order, so that any first part of them is as spread out as all of them.</param>
internal sealed record PlantPatch( string Model, bool Grass, RVec3 Middle, float Radius, List<RdrPlant> Places )
{
	/// <summary>For GTA V, whose grass is far too much to work out before it's needed: gives the same as <see cref="Places"/>, and how many that'll be.</summary>
	public Func<List<RdrPlant>> Later { get; init; }
	public int Count { get => Later is null ? Places.Count : field; init; }
	/// <summary>Metres from which it can be seen, or zero if that's up to whoever draws it.</summary>
	public float Reach { get; init; }

	/// <summary>Metres along each side of a patch. Grass only shows close by, and what's drawn should follow that closely.</summary>
	const int TreePatch = 64, GrassPatch = 32;

	/// <summary>Sorts what grows in a square into patches.</summary>
	public static List<PlantPatch> Cut( IEnumerable<RdrPlant> plants, bool grass )
	{
		var size = grass ? GrassPatch : TreePatch;
		return [.. plants.GroupBy( x => (x.Model, X: (int)MathF.Floor( x.Position.X / size ), Z: (int)MathF.Floor( x.Position.Z / size )) ).Select( patch =>
		{
			var places = patch.OrderBy( x => Shuffled( x.Position ) ).ToList();
			RVec3 min = places[0].Position, max = min;
			foreach ( var (_, p, _, _, _) in places )
			{
				min = new( MathF.Min( min.X, p.X ), MathF.Min( min.Y, p.Y ), MathF.Min( min.Z, p.Z ) );
				max = new( MathF.Max( max.X, p.X ), MathF.Max( max.Y, p.Y ), MathF.Max( max.Z, p.Z ) );
			}
			return new PlantPatch( patch.Key.Model, grass, (min + max) * 0.5f, MathF.Sqrt( (max - min).LengthSquared ) / 2, places );
		} )];
	}

	static uint Shuffled( RVec3 p )
	{
		var hash = (uint)BitConverter.SingleToInt32Bits( p.X ) * 2654435761u ^ (uint)BitConverter.SingleToInt32Bits( p.Z ) * 2246822519u;
		hash ^= hash >> 15;
		return hash * 3266489917u;
	}
}
