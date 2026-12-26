using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RageMounts.Core.Driving;

/// <summary>What sort of thing a vehicle is, which decides how it's driven.</summary>
internal enum VehicleKind { Car, Bike, Wagon, Boat, Aircraft, Train }

/// <summary>What a game's own files say about one of its vehicles.</summary>
/// <param name="Animations">The animations people use to get in, sit and drive, or null for the usual ones.</param>
/// <param name="Often">How often it's seen in traffic, where 100 is an ordinary car.</param>
internal sealed record VehicleSpec( string Name, VehicleKind Kind, CarHandling Handling, string Animations = null, float Often = 0 )
{
	/// <summary>How many horses pull it.</summary>
	public int Horses { get; init; }
	/// <summary>How far ahead of the pole's joints they're harnessed, in metres: the pair nearest it, and the pair in front of those.</summary>
	public (float Near, float Far) Harness { get; init; } = (1.9f, 2.7f);
	/// <summary>How many of its loose parts, such as roof racks and signs, one of them has.</summary>
	public int Extras { get; init; } = int.MaxValue;
	/// <summary>What else the game calls it, which its list of sounds goes by.</summary>
	public IReadOnlyList<string> Called { get; init; } = [];

	/// <summary>
	/// Where the driver's hips go, in metres ahead, to the left and up from the middle of the model. Null where the model has
	/// bones that say so itself, as GTA IV's do.
	/// </summary>
	public (float Ahead, float Left, float Up)? Seat { get; init; }

	/// <summary>Reads GTA IV's vehicles.ide.</summary>
	/// <param name="handling">The lines of handling.dat, by name.</param>
	public static IEnumerable<VehicleSpec> ReadGta( string text, IReadOnlyDictionary<string, CarHandling> handling )
	{
		var inside = false;
		foreach ( var line in (text ?? "").Split( '\n' ) )
		{
			var trimmed = line.Trim();
			if ( trimmed is "cars" or "end" ) { inside = trimmed == "cars"; continue; }
			if ( !inside || trimmed.Length == 0 || trimmed[0] == '#' ) continue;
			var v = trimmed.Split( ',', StringSplitOptions.TrimEntries );
			if ( v.Length < 8 ) continue;
			var kind = v[2].ToLowerInvariant() switch { "car" => VehicleKind.Car, "bike" => VehicleKind.Bike, "boat" => VehicleKind.Boat, "heli" or "plane" => VehicleKind.Aircraft, _ => VehicleKind.Train };
			var found = handling.GetValueOrDefault( v[3] ) ?? new CarHandling();
			float.TryParse( v[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var often );
			yield return new( v[0].ToLowerInvariant(), kind, found with { Leans = kind == VehicleKind.Bike }, v[5].ToLowerInvariant(), often )
			{
				Called = [v[4], v[3]],
				Extras = v[^1].Contains( "ext_all", StringComparison.OrdinalIgnoreCase ) ? int.MaxValue : v[^1].Contains( "ext_", StringComparison.OrdinalIgnoreCase ) ? 1 : 0
			};
		}
	}

	/// <summary>How a wagon or motor car of Red Dead Redemption drives, from its own files.</summary>
	/// <param name="simulation">Its .vehsim file, or null.</param>
	/// <param name="draft">Its .vehdraft file, or null.</param>
	public static VehicleSpec ReadRdr( string name, string simulation, string draft )
	{
		var motor = name.StartsWith( "car01", StringComparison.Ordinal ) || name.StartsWith( "truck", StringComparison.Ordinal );
		var horses = motor ? 0 : name.StartsWith( "stagecoach", StringComparison.Ordinal ) ? 4 : name.StartsWith( "cart", StringComparison.Ordinal ) || name.StartsWith( "wheeled", StringComparison.Ordinal ) ? 1
			: name.Contains( "wagon", StringComparison.Ordinal ) ? 2 : 0;
		var tune = Values( simulation );
		var pulled = Values( draft );
		float Get( Dictionary<string, float> from, string key, float usual ) => from.TryGetValue( key, out var value ) && value > 0 ? value : usual;
		var handling = new CarHandling
		{
			Mass = Get( tune, "Mass", 1500 ), Drag = 8, Balance = new( 0, motor ? 0.45f : 0.7f, 0 ),
			// The figures for wagons are left over from a motor car. It's the horses that decide how fast they go.
			TopSpeed = motor ? Get( tune, "HighGearMPH", 45 ) * 0.447f * 0.8f : 10.5f, Gears = motor ? 3 : 1, Pull = motor ? 0.13f : 0.32f,
			DrivesFront = motor ? 0 : 1, Brake = 0.16f, BrakesFront = 0.5f, Handbrake = 0.6f, Lock = Get( tune, "SteeringLimit", 0.7f ) * (180 / MathF.PI) * (motor ? 0.8f : 0.75f),
			Grip = 1.25f, Slide = 1.1f, SlipAngle = 12, GripsFront = 0.5f, Steady = motor ? 8 : 22, Spring = 2.2f, DampIn = 1.3f, DampOut = 1.6f, Up = 0.16f, Down = 0.16f
		};
		return new( name, horses > 0 ? VehicleKind.Wagon : motor ? VehicleKind.Car : name.Contains( "raft" ) || name.Contains( "canoe" ) ? VehicleKind.Boat : VehicleKind.Train, handling )
		{
			// Red Dead's models don't say where people sit, so these were measured
			Seat = name.StartsWith( "car01", StringComparison.Ordinal ) ? (-0.15f, 0.35f, 1.12f) : motor ? (-0.35f, 0.33f, 1.24f)
				: name.StartsWith( "stagecoach", StringComparison.Ordinal ) ? (1.35f, 0.28f, 2.23f) : horses == 1 ? (-1.45f, 0.24f, 1.25f)
				: name.StartsWith( "chuckwagon", StringComparison.Ordinal ) || name is "wagon02x" or "wagon04x" or "wagon05x" ? (1.28f, 0.3f, 2.24f) : (1.2f, 0.32f, 2.1f),
			Horses = horses, Harness = (Get( pulled, "RearHorseOffset", 1.9f ), Get( pulled, "FrontHorseOffset", 2.7f )),
			Often = horses > 0 && !name.Contains( "gatling" ) && !name.Contains( "prison" ) && !name.Contains( "fragment" ) ? 100 : 0
		};
	}

	/// <summary>Every number in one of the game's settings files, by its name. The first wins, as the front wheels come before the back.</summary>
	static Dictionary<string, float> Values( string text )
	{
		var result = new Dictionary<string, float>( StringComparer.Ordinal );
		if ( string.IsNullOrWhiteSpace( text ) ) return result;
		foreach ( var part in text.Split( '<' ) )
		{
			var at = part.IndexOf( "value=\"", StringComparison.Ordinal );
			var end = part.IndexOfAny( [' ', '/', '>'] );
			if ( at < 0 || end <= 0 ) continue;
			var number = part.AsSpan( at + 7 );
			if ( number.IndexOf( '"' ) is var close and > 0 && float.TryParse( number[..close], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) ) result.TryAdd( part[..end], value );
		}
		return result;
	}
}
