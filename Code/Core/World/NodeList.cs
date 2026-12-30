using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace RageMounts.Core.World;

/// <summary>Everything that stands on a map. How that's kept is up to the map, as some have a lot more than others.</summary>
internal abstract class NodeList
{
	public abstract int Length { get; }
	public abstract WorldNode this[int index] { get; }
	public static implicit operator NodeList( WorldNode[] nodes ) => new Whole( nodes );

	/// <summary>Kept as they are.</summary>
	sealed class Whole( WorldNode[] nodes ) : NodeList
	{
		public override int Length => nodes.Length;
		public override WorldNode this[int index] => nodes[index];
	}
}

/// <summary>
/// Something on GTA V's map, in as little room as possible: there are more than seven hundred thousand of them. How big it is
/// and where its middle is comes from its model.
/// </summary>
internal struct PackedNode
{
	const float Turns = 32767, Scales = 1024, MostScale = 63;
	const byte IsApart = 1, IsMinor = 2, IsRoom = 4;

	public float X, Y, Z;
	short a, b, c, d;
	ushort across, up;
	/// <summary>Which model, or for the rooms of a building, which of those.</summary>
	public int Kind;
	public ushort Reach, Split;
	public int First;
	public ushort Count;
	byte marks;

	public readonly bool Apart => (marks & IsApart) != 0;
	public readonly bool Minor => (marks & IsMinor) != 0;
	/// <summary>Whether it has no model of its own, and only holds what's in a building.</summary>
	public readonly bool Room => (marks & IsRoom) != 0;

	public static PackedNode Of( RVec3 at, RQuat turn, float across, float up, int kind, float reach, bool apart = true, bool minor = false, bool room = false )
	{
		static short Part( float v ) => (short)MathF.Round( Math.Clamp( v, -1, 1 ) * Turns );
		static ushort Size( float v ) => (ushort)MathF.Round( Math.Clamp( v, 0, MostScale ) * Scales );
		return new()
		{
			X = at.X, Y = at.Y, Z = at.Z, a = Part( turn.X ), b = Part( turn.Y ), c = Part( turn.Z ), d = Part( turn.W ), across = Size( across ), up = Size( up ), Kind = kind,
			Reach = Metres( reach ), marks = (byte)((apart ? IsApart : 0) | (minor ? IsMinor : 0) | (room ? IsRoom : 0))
		};
	}
	public static ushort Metres( float v ) => (ushort)Math.Clamp( MathF.Round( v ), 0, ushort.MaxValue );

	public readonly RVec3 Position => new( X, Y, Z );
	public readonly RQuat Rotation => new RQuat( a / Turns, b / Turns, c / Turns, d / Turns ).Normalized();
	public readonly float Across => across / Scales;
	public readonly float Up => up / Scales;

	/// <summary>Bytes it takes in a file.</summary>
	public const int Bytes = 40;

	public readonly void Write( Span<byte> to )
	{
		BinaryPrimitives.WriteSingleLittleEndian( to, X );
		BinaryPrimitives.WriteSingleLittleEndian( to[4..], Y );
		BinaryPrimitives.WriteSingleLittleEndian( to[8..], Z );
		BinaryPrimitives.WriteInt16LittleEndian( to[12..], a );
		BinaryPrimitives.WriteInt16LittleEndian( to[14..], b );
		BinaryPrimitives.WriteInt16LittleEndian( to[16..], c );
		BinaryPrimitives.WriteInt16LittleEndian( to[18..], d );
		BinaryPrimitives.WriteUInt16LittleEndian( to[20..], across );
		BinaryPrimitives.WriteUInt16LittleEndian( to[22..], up );
		BinaryPrimitives.WriteInt32LittleEndian( to[24..], Kind );
		BinaryPrimitives.WriteUInt16LittleEndian( to[28..], Reach );
		BinaryPrimitives.WriteUInt16LittleEndian( to[30..], Split );
		BinaryPrimitives.WriteInt32LittleEndian( to[32..], First );
		BinaryPrimitives.WriteUInt16LittleEndian( to[36..], Count );
		(to[38], to[39]) = (marks, 0);
	}

	public static PackedNode Read( ReadOnlySpan<byte> from ) => new()
	{
		X = BinaryPrimitives.ReadSingleLittleEndian( from ), Y = BinaryPrimitives.ReadSingleLittleEndian( from[4..] ), Z = BinaryPrimitives.ReadSingleLittleEndian( from[8..] ),
		a = BinaryPrimitives.ReadInt16LittleEndian( from[12..] ), b = BinaryPrimitives.ReadInt16LittleEndian( from[14..] ), c = BinaryPrimitives.ReadInt16LittleEndian( from[16..] ), d = BinaryPrimitives.ReadInt16LittleEndian( from[18..] ),
		across = BinaryPrimitives.ReadUInt16LittleEndian( from[20..] ), up = BinaryPrimitives.ReadUInt16LittleEndian( from[22..] ), Kind = BinaryPrimitives.ReadInt32LittleEndian( from[24..] ),
		Reach = BinaryPrimitives.ReadUInt16LittleEndian( from[28..] ), Split = BinaryPrimitives.ReadUInt16LittleEndian( from[30..] ), First = BinaryPrimitives.ReadInt32LittleEndian( from[32..] ),
		Count = BinaryPrimitives.ReadUInt16LittleEndian( from[36..] ), marks = from[38]
	};
}

/// <summary>A whole map of those.</summary>
/// <param name="rooms">How far the rooms of each building reach, for what has no model to go by.</param>
internal sealed class PackedNodes( PackedNode[] nodes, WorldKind[] kinds, WorldRoom[] rooms ) : NodeList
{
	/// <summary>Metres outside a building from which what's in it is there, and seen.</summary>
	const float RoomReach = 45;

	public PackedNode[] All => nodes;
	public override int Length => nodes.Length;

	public override WorldNode this[int index]
	{
		get
		{
			ref readonly var n = ref nodes[index];
			if ( n.Room )
			{
				ref readonly var room = ref rooms[n.Kind];
				return new()
				{
					Kind = -1, Position = room.Position, Rotation = room.Rotation, Scale = 1, Up = 1, Middle = room.Middle, Half = room.Half, Radius = MathF.Sqrt( room.Half.LengthSquared ),
					Reach = RoomReach, Split = RoomReach, First = n.First, Count = n.Count, Apart = true
				};
			}
			var kind = n.Kind < 0 ? null : kinds[n.Kind];
			var (position, rotation, larger) = (n.Position, n.Rotation, MathF.Max( n.Across, n.Up ));
			return new()
			{
				Kind = n.Kind, Position = position, Rotation = rotation, Scale = n.Across, Up = n.Up, Middle = kind is null ? position : position + rotation.Rotate( kind.Middle * larger ),
				Radius = (kind?.Radius ?? 1) * larger, Reach = n.Reach, Split = n.Split, First = n.First, Count = n.Count, Apart = n.Apart, Minor = n.Minor
			};
		}
	}
}
