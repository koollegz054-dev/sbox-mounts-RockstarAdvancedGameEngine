using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.World;

/// <summary>A square of RDR1's ground: the file its model is in, and the texture files that go with it.</summary>
/// <param name="Level">How crude it is. The most detailed is zero.</param>
internal sealed record RdrGround( string Folder, string File, uint Model, string[] Textures, int Level, RVec3 Min, RVec3 Max )
{
	/// <summary>Which square of its level it is, in metres.</summary>
	public int X { get; init; }
	public int Z { get; init; }
	public int Size { get; init; }
}

/// <summary>
/// Reads the index of RDR1's ground (lod.wtl). It covers the whole map five times over, in ever bigger and cruder squares.
/// </summary>
internal static class RdrTerrain
{
	/// <summary>How far the numbers in the files' names are shifted, and how many squares along each side of a level share one.</summary>
	const int NameShift = 100, Middle = 1024;
	static readonly int[] SquaresPerFile = [2, 4, 1, 1];
	/// <summary>The last level is a single far away picture of everything, which the one before it does as well.</summary>
	public const int Levels = 4;

	/// <summary>The most detailed squares near a point.</summary>
	public static List<RdrGround> Near( IEnumerable<RdrGround> squares, RVec3 point, float radius ) =>
		[.. squares.Where( x => x.Level == 0 && RdrSector.Distance( x.Min, x.Max, point ) <= radius )];

	public static List<RdrGround> Read( RageResource r )
	{
		var p = r.Root;
		int count = Math.Min( r.U16( p + 0x14, "ground levels" ), (ushort)Levels );
		uint levels = r.U32( p + 0x10, "ground levels" ), allLooks = r.U32( p + 0x08, "ground looks" );
		if ( count == 0 || levels == 0 || allLooks == 0 ) throw new RageFormatException( "the ground index is empty" );
		var result = new List<RdrGround>();
		for ( var level = 0; level < count; level++ ) ReadLevel( r, level, r.Array32( levels + (uint)level * 8, "ground squares" ), r.Array32( allLooks + (uint)level * 8, "ground looks" ), result );
		return result;
	}

	static void ReadLevel( RageResource r, int level, uint[] squares, uint[] looks, List<RdrGround> result )
	{
		var p = r.Root;
		var grid = r.U32( p + 0x54 + (uint)level * 4, "ground grid" );
		if ( grid == 0 ) return;
		var cells = r.U32( grid, "ground grid" );
		int count = r.U16( grid + 4, "ground grid" ), firstRow = (short)r.U16( grid + 8 ), firstColumn = (short)r.U16( grid + 10 ), columns = r.U16( grid + 18, "ground grid" );
		if ( columns == 0 ) throw new RageFormatException( "the ground grid has no columns" );
		// The first level's squares are half the size it says
		var size = r.U16( p + 0x78 + (uint)level * 2, "ground size" ) / (level == 0 ? 2 : 1);

		for ( var i = 0; i < count; i++ )
		{
			int index = (short)r.U16( cells + (uint)i * 2, "ground grid" );
			if ( index < 0 || index >= squares.Length || squares[index] is not (var square and not 0) ) continue;

			var textures = new List<string>();
			int look = r.U16( square + 0x2A, "ground look" );
			if ( look < looks.Length && looks[look] != 0 )
				for ( uint t = 0; t < 4; t++ )
					if ( Entry( r, p + 0x18, r.I32( looks[look] + 0x18 + t * 4, "ground textures" ), 24, 0 ) is { } name ) textures.Add( name );
			var sets = r.U32( square + 0x34, "ground texture sets" );
			for ( uint t = 0; sets != 0 && t < r.U16( square + 0x38, "ground texture sets" ); t++ )
				if ( Entry( r, p + 0x4C, (short)r.U16( sets + t * 2, "ground texture sets" ), 736, 732 ) is { } name ) textures.Add( $"{name}_{(level == 0 ? "hilod" : level == 1 ? "medlod" : "lowlod")}" );

			int row = firstRow + i / columns, column = firstColumn + i % columns;
			result.Add( new( $"resource_{level}", $"tile_{Floor( row, level ) + NameShift}_{Floor( column, level )}.wvd", r.U32( square + 0x20, "ground model" ), [.. textures.Distinct()],
				level, r.Vec3( square, "ground bounds" ), r.Vec3( square + 16, "ground bounds" ) ) { X = column * size, Z = row * size, Size = size } );
		}
	}

	static int Floor( int v, int level ) => (v + Middle) / SquaresPerFile[level] * SquaresPerFile[level] - Middle;

	static string Entry( RageResource r, uint list, int index, uint size, uint name )
	{
		if ( index < 0 || index >= r.U16( list + 4, "ground textures" ) ) return null;
		return r.String( r.U32( r.U32( list ) + (uint)index * size + name, "ground textures" ) )?.ToLowerInvariant();
	}
}
