using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What people do in one seat of a vehicle, as their game animates it. Anything can be missing.</summary>
internal sealed class RiderMoves
{
	/// <summary>Sitting with the vehicle standing, or going slowly.</summary>
	public RageClip Still { get; private init; }
	/// <summary>Sitting while it goes at speed.</summary>
	public RageClip Fast { get; private init; }
	/// <summary>Steering as far as it goes to either side.</summary>
	public RageClip Left { get; private init; }
	public RageClip Right { get; private init; }
	public RageClip In { get; private init; }
	public RageClip Out { get; private init; }
	/// <summary>Opening the door from outside, and shutting it from inside and out.</summary>
	public RageClip Open { get; private init; }
	public RageClip ShutIn { get; private init; }
	public RageClip ShutOut { get; private init; }

	/// <summary>Finds them. Reads files, so do it off the main thread.</summary>
	/// <param name="left">Which side of the vehicle the seat is on.</param>
	/// <param name="rear">Whether it's behind another.</param>
	public static RiderMoves Read( RageGameMount mount, VehicleSpec spec, bool driver, bool left, bool rear )
	{
		if ( mount.Game == RageGame.GtaIv )
		{
			string[] files = [spec.Animations, "veh@std"];
			RageClip Get( params string[] names ) => names.Select( x => mount.Action( x, files ) ).FirstOrDefault( x => x is not null );
			var side = left ? "ds" : "ps";
			var bike = spec.Kind == VehicleKind.Bike;
			return new()
			{
				Still = driver ? Get( "sit_drive" ) : bike ? Get( "sit_pass" ) : rear ? Get( left ? "sit_pass_back_left" : "sit_pass_back_right", "sit_pass" ) : Get( "sit_pass" ),
				Left = driver ? Get( "steer_l" ) : null, Right = driver ? Get( "steer_r" ) : null,
				In = rear ? Get( $"get_in_rear_{side}", $"get_in_{side}" ) : Get( $"get_in_{side}" ), Out = rear ? Get( $"get_out_rear_{side}", $"get_out_{side}" ) : Get( $"get_out_{side}" ),
				Open = bike ? null : rear ? Get( $"d_open_out_rear_{side}", $"d_open_out_{side}" ) : Get( $"d_open_out_{side}" ),
				ShutIn = bike ? null : Get( $"d_close_in_{side}" ), ShutOut = bike ? null : rear ? Get( $"d_close_out_rear_{side}", $"d_close_out_{side}" ) : Get( $"d_close_out_{side}" )
			};
		}

		RageClip Find( string name ) => mount.Action( name, "gent_wag", "gent_car", "gent" );
		if ( spec.Kind == VehicleKind.Car )
			return driver ? new()
			{
				Still = Find( "gent_car_drv_hnd_sit" ) ?? Find( "gent_car_drv_hnd_sit_for_slw" ), Fast = Find( "gent_car_drv_hnd_sit_for_fst" ),
				Left = Find( "gent_car_drv_hnd_for_fst_lft_tur" ), Right = Find( "gent_car_drv_hnd_for_fst_rgt_tur" ), In = Find( "gent_car_drv_hnd_sit_ent" ), Out = Find( "gent_car_drv_hnd_sit_ext" )
			} : new() { Still = Find( "gent_car_psg_hnd_sit" ) ?? Find( "gent_wag_psg_hnd_sit" ), Fast = Find( "gent_car_psg_hnd_sit_for_fst" ) ?? Find( "gent_wag_psg_hnd_sit_fst" ) };
		var who = driver ? "gent_wag_drv_hnd" : "gent_wag_psg_hnd";
		return new()
		{
			Still = Find( $"{who}_sit" ) ?? Find( $"{who}_sit_slw" ), Fast = Find( $"{who}_sit_fst" ),
			Left = driver ? Find( $"{who}_for_fst_lft_tur" ) : null, Right = driver ? Find( $"{who}_for_fst_rgt_tur" ) : null,
			In = Find( $"{who}_sit_ent" ), Out = Find( $"{who}_sit_ext" )
		};
	}

	/// <summary>How someone looks sitting there.</summary>
	/// <param name="steering">From -1, as far right as it goes, to 1, left.</param>
	/// <param name="fast">Whether the vehicle is going at speed.</param>
	public void Sit( List<Layer> layers, float time, float steering, bool fast )
	{
		layers.Clear();
		var sit = fast && Fast is not null ? Fast : Still ?? Fast;
		if ( sit is null ) return;
		var turn = steering > 0 ? Left : Right;
		var share = turn is null ? 0 : Math.Clamp( MathF.Abs( steering ) * 1.15f - 0.05f, 0, 1 );
		if ( share < 1 ) layers.Add( new( sit, time % sit.Duration, 1 - share, false, 0 ) );
		// GTA IV's turns the wheel as it goes on, and Red Dead's goes round and round
		if ( share > 0 ) layers.Add( new( turn, Fast is null ? turn.Duration * Math.Min( share, 0.98f ) : time % turn.Duration, share, false, 0 ) );
	}
}
