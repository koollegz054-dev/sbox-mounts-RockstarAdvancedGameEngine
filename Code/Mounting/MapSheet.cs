using RageMounts.Core;
using RageMounts.Core.Graphics;

namespace RageMounts.Mounting;

/// <summary>
/// The drawing a game has of its whole map, as it's kept there: square pieces in rows from the north west. Positions on it
/// are metres to the east and to the north, with the same middle as the map itself.
/// </summary>
/// <param name="West">Where the first piece of a row starts.</param>
/// <param name="North">Where the first row starts.</param>
/// <param name="Size">Metres each piece is across.</param>
/// <param name="Read">Gives one of the pieces, or null if there isn't one there. Any thread.</param>
internal sealed record MapSheet( float West, float North, float Size, int Columns, int Rows, Func<int, int, RageTexture> Read )
{
	/// <summary>What goes under it, over it, and for the one it belongs to and the north. Any thread.</summary>
	public Func<string, RageTexture> Picture { get; init; }
	public string Back { get; init; }
	public string Front { get; init; }
	public string Arrow { get; init; }
	public string Compass { get; init; }
	/// <summary>How much of those first two pictures the map itself fills, as a radius.</summary>
	public float Inner { get; init; }
	/// <summary>How much of them the ring takes, which is where the north goes.</summary>
	public float Ring { get; init; }
	/// <summary>How big the arrow and the north are, for how big the map is.</summary>
	public float ArrowSize { get; init; } = 0.2f;
	public float CompassSize { get; init; } = 0.2f;
	/// <summary>Metres from the middle to the edge, for someone who's walking and for someone who's going fast.</summary>
	public float Near { get; init; } = 90;
	public float Far { get; init; } = 170;
	/// <summary>What's where there's no drawing.</summary>
	public Color Empty { get; init; } = Color.Black;

	/// <summary>Metres to the east and north of a place in s&amp;box. Its X goes north and its Y west in both games' maps.</summary>
	public static (float East, float North) Flat( Vector3 position ) => (-position.y / RageAxes.InchesPerMetre, position.x / RageAxes.InchesPerMetre);

	public (int Column, int Row) PieceAt( float east, float north ) => ((int)MathF.Floor( (east - West) / Size ), (int)MathF.Floor( (North - north) / Size ));
	public bool Has( int column, int row ) => column >= 0 && row >= 0 && column < Columns && row < Rows;
}
