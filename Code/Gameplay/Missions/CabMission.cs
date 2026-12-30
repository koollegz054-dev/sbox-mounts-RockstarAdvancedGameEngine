using RageMounts.Core;

namespace RageMounts.Gameplay;

/// <summary>A mission that's about taking somebody somewhere in a car: getting back into it, not leaving them behind, and what becomes of the car.</summary>
public abstract class CabMission : RageMission
{
	private protected const string Cab = "rom";
	/// <summary>What the scripts paint Roman's cab: black, with nothing else on it.</summary>
	const string Black = "0,0,1";

	/// <summary>Outside the cab office, where Roman's cab waits for the missions that he gives.</summary>
	private protected static readonly RVec3 AtOffice = new( 808.86f, -265.0312f, 14.5378f );
	private protected const float AtOfficeHeading = 343.5912f;

	private protected RageVehicle Car { get; set; }
	/// <summary>Who's coming along, once there's somebody.</summary>
	private protected RagePerson Mate { get; set; }

	private protected bool Driving => You.IsValid() && Car.IsValid() && Car.Wheel?.Chair is { } chair && chair.IsValid() && chair.GetOccupant() == You;
	private protected bool Both => Driving && Mate.IsValid() && Mate.Chair.IsValid() && Mate.Seat == Car.GameObject;

	/// <summary>Where the game says each thing that can go wrong, and to get back in.</summary>
	private protected abstract (string GetIn, string Lost, string Wrecked, string Stuck, string Left) Says { get; }
	/// <summary>What whoever's with them is called, for when the game's texts can't be read.</summary>
	private protected abstract string Who { get; }
	/// <summary>Whether another car would do as well.</summary>
	private protected virtual bool AnyCar => false;

	private protected bool Spawned => Car.IsValid() && Car.Ready;

	/// <summary>Puts Roman's cab out.</summary>
	private protected async Task<bool> PutCab()
	{
		Car = Spawn<RageVehicle>( Cab, AtOffice, AtOfficeHeading );
		Car.Paint = Black;
		Car.Health = 1600;
		return await Until( () => !Car.IsValid() || Car.Ready, 60 ) && Car.IsValid();
	}

	/// <summary>Seconds that it's been on its roof, on its side, or not going anywhere however much they try.</summary>
	float rolled, sided, jammed;
	float Upright => Car.IsValid() ? Car.WorldRotation.Up.z : 1;
	/// <summary>Whether they've been told to get back in since they got out.</summary>
	bool reminded;

	private protected override void Watch()
	{
		if ( AnyCar && Foe.Seat( You.GameObject ) is RageVehicle { Ready: true } other && other != Car && other.Wheel?.Chair.GetOccupant() == You ) Car = other;
		if ( Mate is not null && (!Mate.IsValid() || Mate.Dead) ) { Fail( Says.Lost, $"{Who} died." ); return; }
		if ( !AnyCar && (!Car.IsValid() || Car.Wrecked) ) { Fail( Says.Wrecked, "The cab is wrecked." ); return; }
		if ( Mate is { Chair: not null } ? Left( Mate, Both ) : Left( Car, Driving || Mate is null && AnyCar ) ) { Fail( Says.Left, $"You left {(Mate is null ? "the cab" : Who)} behind." ); return; }
		rolled = Upright < -0.5f ? rolled + Time.Delta : 0;
		sided = Upright < 0.35f ? sided + Time.Delta : 0;
		jammed = Driving && MathF.Abs( Pushing ) > 0.3f && MathF.Abs( Car.Speed ) < 12 ? jammed + Time.Delta : 0;
		if ( !AnyCar && (rolled > 5 || sided > 40 || jammed > 60) ) Fail( Says.Stuck, "The cab can't get out of there." );
	}

	/// <summary>Leads them somewhere in the car, whichever way they go and however often they get out.</summary>
	/// <param name="label">What to do, which is said now and whenever they've got back in.</param>
	/// <param name="along">What else goes on on the way, in every frame that they're all in it.</param>
	/// <returns>Whether they got there and stopped.</returns>
	private protected async Task<bool> Take( RVec3 to, char tint, string label, string otherwise, Action along = null, float close = Close )
	{
		var told = false;
		reminded = false;
		var there = await Till( () =>
		{
			var aboard = Mate is { Chair: not null } ? Both : Driving;
			if ( !aboard && !(AnyCar && !Car.IsValid()) )
			{
				if ( Driving && Mate.IsValid() ) Guide.At( Mate.GameObject, Tint( 'b' ) ); else Guide.At( Car.GameObject, Tint( 'b' ) );
				if ( !reminded && told ) { reminded = true; Print( Says.GetIn, 7.5f, "Get back in the car." ); }
				if ( !told ) { told = reminded = true; Print( label, 7.5f, otherwise ); }
			}
			else
			{
				Guide.To( to, Tint( tint ) );
				if ( !told || reminded ) { (told, reminded) = (true, false); Print( label, 7.5f, otherwise ); }
				along?.Invoke();
			}
			Lead();
			return aboard && IsAt( Car.WorldPosition, to, close, close, 5 ) && MathF.Abs( Car.Speed ) < 60;
		} );
		Guide.Clear();
		return there;
	}

	/// <summary>Has them talk on the way, once they've had time to read where to go. Getting out interrupts it.</summary>
	private protected Action Chat( string conversation, float after = 5 )
	{
		var (began, last, start) = (false, Time.Now, Time.Now + after);
		return () =>
		{
			if ( began && Time.Now - last > 0.5f )
			{
				if ( Talk.Is( conversation ) ) Talk.Hold();
				start = Time.Now + 2;
			}
			last = Time.Now;
			if ( Time.Now < start || Talk.Busy ) return;
			if ( began ) Talk.Resume( conversation ); else Talk.Say( conversation );
			(began, start) = (true, float.MaxValue);
		};
	}

	/// <summary>Keeps the map up with them.</summary>
	private protected void Lead()
	{
		if ( Driving ) Guide.Update( Car.WorldPosition, Car.WorldRotation.Forward );
		else Guide.Update( You.IsValid() ? You.WorldPosition : 0, 0 );
	}

	/// <summary>The seat beside the driver, or any other that's free.</summary>
	private protected RageVehicle.Seat Beside => Car.Seats.FirstOrDefault( x => !x.Driver && !x.Rear && !x.Rider.IsValid() ) ?? Car.Seats.FirstOrDefault( x => !x.Driver && !x.Rider.IsValid() );

	/// <summary>Has whoever's coming get in beside them, as soon as the car waits for them close enough.</summary>
	private protected async Task<bool> PickUp()
	{
		var since = Time.Now;
		if ( !await Till( () =>
		{
			if ( Mate.Chair is not null ) return true;
			if ( !Car.IsValid() || !Car.Ready ) return false;
			var near = Mate.WorldPosition.Distance( Car.WorldPosition ) < 15 * RageAxes.InchesPerMetre && MathF.Abs( Car.Speed ) < 60;
			if ( !near || !Driving && Mate.Boards ) since = Time.Now;
			if ( near && !Mate.Boards && !Mate.Down && Beside is { } seat ) Mate.GetIn( Car, seat );
			// Whatever keeps them, they'd be in it by now
			if ( Time.Now - since > 14 && !Mate.Down && Beside is { } free ) Car.Fill( free, Mate );
			if ( Driving ) Guide.At( Mate.GameObject, Tint( 'b' ) ); else Guide.At( Car.GameObject, Tint( 'b' ) );
			Lead();
			return false;
		} ) ) return false;
		Guide.Clear();
		return true;
	}

	/// <summary>Has them get out, and walk off to somewhere.</summary>
	private protected void SetDown( RVec3 to )
	{
		if ( !Mate.IsValid() ) return;
		if ( Mate.Chair is not null && Car.Seats.FirstOrDefault( x => x.Rider == Mate ) is { } seat ) Car.LetOut( seat );
		Mate.Idles = false;
		Mate.Send( There( to ) );
	}

	private protected override Vector3? Mouth( int speaker ) => Driving && Mate is { Chair: not null } && Shot is null ? null
		: speaker == 1 && Mate.IsValid() ? Mate.WorldPosition + Vector3.Up * 50 : null;
}
