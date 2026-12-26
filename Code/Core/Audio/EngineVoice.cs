using System.Buffers.Binary;

namespace RageMounts.Core.Audio;

/// <summary>
/// What GTA IV says one of its vehicles sounds like: which recordings its engine and exhaust are made of, and how high and
/// how loud each gets as it revs. The recordings go round and round for as long as it runs.
/// </summary>
internal sealed record EngineVoice
{
	/// <summary>One of those recordings.</summary>
	/// <param name="Sound">Its name in the list of sounds.</param>
	/// <param name="Quiet">How loud it is ticking over, in hundredths of a decibel.</param>
	/// <param name="Loud">And flat out.</param>
	public readonly record struct Part( uint Sound, int Quiet, int Loud )
	{
		public float At( float revs ) => MathF.Pow( 10, Math.Clamp( Quiet + (Loud - Quiet) * revs, -6000, 1200 ) / 2000f );
	}

	public Part Low { get; private init; }
	public Part High { get; private init; }
	public Part ExhaustLow { get; private init; }
	public Part ExhaustHigh { get; private init; }
	public uint Idle { get; private init; }
	public uint ExhaustIdle { get; private init; }
	public uint Start { get; private init; }
	public uint Stop { get; private init; }
	public uint Horn { get; private init; }
	public uint DoorOpen { get; private init; }
	public uint DoorShut { get; private init; }
	/// <summary>How far down it's played ticking over and flat out, in hundredths of a semitone.</summary>
	int lowest, highest, idleLowest, idleHighest;

	/// <summary>How much faster to play the recordings at these revs, from 0 to 1.</summary>
	public float Pitch( float revs ) => MathF.Pow( 2, (lowest + (highest - lowest) * revs) / 1200f );
	public float IdlePitch( float revs ) => MathF.Pow( 2, (idleLowest + (idleHighest - idleLowest) * Math.Min( 1, revs * 1.6f )) / 1200f );

	/// <summary>How much of each there is at these revs: ticking over, pulling, and flat out. They always come to about one.</summary>
	public static (float Idle, float Low, float High) Blend( float revs )
	{
		static float Ease( float x ) => (x = Math.Clamp( x, 0, 1 )) * x * (3 - 2 * x);
		var running = Ease( (revs - 0.04f) / 0.2f );
		var high = Ease( (revs - 0.4f) / 0.4f );
		return (MathF.Sqrt( 1 - running ), MathF.Sqrt( running * (1 - high) ), MathF.Sqrt( running * high ));
	}

	public IEnumerable<uint> Loops => new[] { Low.Sound, High.Sound, ExhaustLow.Sound, ExhaustHigh.Sound, Idle, ExhaustIdle, Horn }.Where( x => x != 0 );
	public IEnumerable<uint> Once => new[] { Start, Stop, DoorOpen, DoorShut }.Where( x => x != 0 );

	const int Size = 353;

	/// <summary>Reads what the list of things says about a vehicle, or null if that isn't a vehicle.</summary>
	public static EngineVoice Read( ReadOnlySpan<byte> record )
	{
		if ( record.Length < Size || record[0] != 0 ) return null;
		var r = record.ToArray();
		int Int( int at ) => BinaryPrimitives.ReadInt32LittleEndian( r.AsSpan( at ) );
		uint Name( int at ) => (uint)Int( at );
		return new()
		{
			lowest = Math.Clamp( Int( 10 ), -4800, 1200 ), highest = Math.Clamp( Int( 14 ), -2400, 1200 ),
			Low = new( Name( 18 ), Int( 46 ), Int( 50 ) ), High = new( Name( 22 ), Int( 62 ), Int( 66 ) ),
			ExhaustLow = new( Name( 26 ), Int( 78 ), Int( 82 ) ), ExhaustHigh = new( Name( 30 ), Int( 94 ), Int( 98 ) ),
			idleLowest = Math.Clamp( Int( 138 ), -2400, 2400 ), idleHighest = Math.Clamp( Int( 142 ), -2400, 2400 ),
			Idle = Name( 146 ), ExhaustIdle = Name( 150 ), Start = Name( 206 ), Horn = Name( 210 ), DoorOpen = Name( 214 ), DoorShut = Name( 218 ), Stop = Name( 314 )
		};
	}
}
