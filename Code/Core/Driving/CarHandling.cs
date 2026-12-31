using System;
using System.Globalization;

namespace RageMounts.Core.Driving;

/// <summary>
/// How a vehicle drives, in metres, kilograms and seconds. GTA IV has a line for each in handling.dat, Red Dead Redemption
/// a file for each.
/// </summary>
internal sealed record CarHandling
{
	/// <summary>Vertical correction in inches after a GTA IV impact. Ignore isolated kerbs and cap each step.</summary>
	public static float ImpactLift( int wheels, int contacts, float depth )
	{
		if ( contacts < 2 || contacts * 2 < wheels || contacts > wheels || !float.IsFinite( depth ) ) return 0;
		return Math.Clamp( depth / contacts, 0, 8 );
	}

	public float Mass { get; init; } = 1600;
	/// <summary>How much the air slows it down.</summary>
	public float Drag { get; init; } = 6;
	/// <summary>Where its weight is, from the middle of the model in the game's own axes.</summary>
	public RVec3 Balance { get; init; } = new( 0, 0, -0.2f );

	/// <summary>How much of the engine goes to the front wheels, from 0 to 1.</summary>
	public float DrivesFront { get; init; }
	public int Gears { get; init; } = 5;
	/// <summary>How hard it pulls in a gear whose ratio is 1, in times its own weight.</summary>
	public float Pull { get; init; } = 0.16f;
	/// <summary>Metres a second.</summary>
	public float TopSpeed { get; init; } = 39;
	public float Brake { get; init; } = 0.22f;
	/// <summary>How much of the braking is done by the front wheels, from 0 to 1.</summary>
	public float BrakesFront { get; init; } = 0.65f;
	public float Handbrake { get; init; } = 0.7f;
	/// <summary>Degrees.</summary>
	public float Lock { get; init; } = 35;

	/// <summary>The most a tyre holds, and what's left of that once it slides.</summary>
	public float Grip { get; init; } = 1.2f;
	public float Slide { get; init; } = 0.95f;
	/// <summary>How far off its heading a tyre holds best, in degrees.</summary>
	public float SlipAngle { get; init; } = 14;
	/// <summary>How much of the grip the front tyres have. Less than half makes it run wide, more makes the back step out.</summary>
	public float GripsFront { get; init; } = 0.48f;

	public float Spring { get; init; } = 1.6f;
	public float DampIn { get; init; } = 1;
	public float DampOut { get; init; } = 1;
	/// <summary>How far its wheels go up and down from where they are on the model.</summary>
	public float Up { get; init; } = 0.15f;
	public float Down { get; init; } = 0.16f;

	/// <summary>Turns over like a motorbike, instead of rolling out of a corner.</summary>
	public bool Leans { get; init; }
	/// <summary>How much it's helped to stay upright, for what's too tall and stiff to manage by itself. Nothing for cars.</summary>
	public float Steady { get; init; }
	public bool Boat { get; init; }
	public bool Flies { get; init; }

	/// <summary>How many times harder it pulls in a gear, from the first.</summary>
	public float Ratio( int gear ) => Gears <= 1 ? 1 : 3.33f * MathF.Pow( 0.9f / 3.33f, Math.Clamp( gear, 0, Gears - 1 ) / (float)(Gears - 1) );
	/// <summary>How fast it goes in a gear before the next is needed.</summary>
	public float Limit( int gear ) => TopSpeed * 0.95f / Ratio( gear ) * (gear >= Gears - 1 ? 1.1f : 1);

	/// <summary>Reads one line of GTA IV's handling.dat, or gives null if it isn't about a vehicle.</summary>
	public static (string Name, CarHandling Handling)? Read( string line )
	{
		var v = line.Split( [' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries );
		if ( v.Length < 35 || !char.IsLetterOrDigit( v[0][0] ) ) return null;
		var n = new float[33];
		for ( var i = 0; i < n.Length; i++ ) if ( !float.TryParse( v[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i] ) ) return null;
		if ( n[0] <= 0 ) return null;
		uint.TryParse( v[34], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags );
		var kind = flags >> 24 & 15;
		return (v[0], new CarHandling
		{
			Mass = n[0], Drag = n[1], Balance = new( n[3], n[4], n[5] ),
			DrivesFront = Math.Clamp( n[6], 0, 1 ), Gears = Math.Clamp( (int)n[7], 1, 8 ), Pull = n[8], TopSpeed = Math.Max( 5, n[10] / 3.6f ),
			Brake = n[11], BrakesFront = Math.Clamp( n[12], 0, 1 ), Handbrake = n[13], Lock = Math.Clamp( n[14], 5, 60 ),
			Grip = Math.Max( 0.3f, n[15] ), Slide = Math.Max( 0.2f, n[16] ), SlipAngle = Math.Clamp( n[17], 4, 30 ), GripsFront = Math.Clamp( n[19], 0.3f, 0.7f ),
			Spring = Math.Max( 0.3f, n[20] ), DampIn = n[21], DampOut = n[22], Up = Math.Clamp( n[23], 0.03f, 0.6f ), Down = Math.Clamp( -n[24], 0.03f, 0.8f ),
			Flies = (kind & 6) != 0, Boat = (kind & 8) != 0
		});
	}
}
