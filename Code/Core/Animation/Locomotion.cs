using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Animation;

/// <summary>An animation that's playing, and how much of it shows.</summary>
/// <param name="Airborne">Whether to leave out the height it carries them to.</param>
/// <param name="Heading">How much of its turning to leave out, in degrees, as they've been turned that far already.</param>
internal readonly record struct Layer( RageClip Clip, float Time, float Weight, bool Airborne, float Heading );

/// <summary>What whoever is playing wants.</summary>
/// <param name="Yaw">Which way to go, in degrees.</param>
/// <param name="Pace">Nothing to stand still, then walking, running and sprinting.</param>
/// <param name="Face">Which way to face whichever way they go, in degrees, for someone who's aiming. Otherwise they face where they go.</param>
internal readonly record struct Wish( float Yaw, int Pace, bool Crouch, bool Jump, float? Face = null );

/// <summary>What the world does about it.</summary>
/// <param name="Falling">How fast they're coming down, in inches a second.</param>
/// <param name="Blocked">Whether something solid is right in front of them.</param>
internal readonly record struct Footing( bool Grounded, float Falling, bool Blocked );

/// <summary>
/// Moves somebody on foot the way both games do: the animations carry them, so they take a step to get going and another
/// to stop, turn over time instead of at once, and their feet stay where they're put down. It knows nothing of s&amp;box.
/// </summary>
internal sealed class Locomotion( MoveSet moves, float gravity = 800, int seed = 0 )
{
	public enum Doing { Standing, Starting, Going, Stopping, Turning, Leaping, Airborne, Landing, Aiming }

	/// <summary>How far they can twist to face something before their feet have to follow, in degrees.</summary>
	const float Twist = 50;
	/// <summary>How long they take to square up to it once they start aiming, in seconds. All of them turns then, not only their back.</summary>
	const float Squares = 0.45f;

	/// <summary>Someone's way of moving now, or one they're still easing out of.</summary>
	sealed class Part
	{
		public Stride Once, Loop;
		public Stride[] Gaits;
		/// <summary>For going one way while facing another, and how much of a walk they're doing ahead and to the left.</summary>
		public AimMoves Around;
		public (float Ahead, float Left) Step;
		/// <summary>Seconds in, or for <see cref="Gaits"/> how far through a pair of steps.</summary>
		public float Time;
		/// <summary>One is walking and three is sprinting, with everything between.</summary>
		public float Pace;
		public float Rate = 1;
		public float Shown, Fade;
		public (float X, float Y) Going;
	}

	readonly List<Part> parts = [];
	readonly List<(Stride Stride, float Share, float X, float Y)> around = [];
	MoveSet moves = moves;
	readonly Random random = new( seed );
	float since, aimed, nextFidget, waiting, lost, carried, letGo;
	int started, fidgets = seed & 0xff;
	Leap leap;
	bool rising;

	public Doing State { get; private set; } = Doing.Standing;
	public float Yaw { get; set; }
	/// <summary>Where they're going, in inches a second across the ground. While they're in the air it's what they left it with.</summary>
	public (float X, float Y) Velocity { get; private set; }
	/// <summary>How fast to leave the ground, on the one step where they do. Otherwise nothing.</summary>
	public float Up { get; private set; }
	/// <summary>How far to lean into a turn, in degrees to the left.</summary>
	public float Lean { get; private set; }
	public bool Crouched { get; private set; }
	/// <summary>How fast they'd like to be going, from nothing to three.</summary>
	public float Pace => Current?.Gaits is null ? Current?.Around is null ? 0 : MathF.Sqrt( Current.Step.Ahead * Current.Step.Ahead + Current.Step.Left * Current.Step.Left ) : Current.Pace;
	public string Playing => Current is null ? "" : (Current.Once ?? Current.Loop ?? Current.Around?.Idle ?? Near( Current )).Clip.Name;

	Part Current => parts.Count == 0 ? null : parts[^1];
	MoveSet Now => Crouched && moves.Crouched is { } low ? low : moves;

	static Stride Near( Part part ) => part.Gaits[Math.Clamp( (int)MathF.Round( part.Pace ) - 1, 0, part.Gaits.Length - 1 )];

	/// <summary>What to play, and how much of each. Adds up to one.</summary>
	public void Collect( List<Layer> layers )
	{
		layers.Clear();
		var left = 1f;
		for ( var i = parts.Count - 1; i >= 0 && left > 0.001f; i-- )
		{
			var part = parts[i];
			// The oldest is all there is to show for the rest
			var share = i == 0 ? left : left * Smooth( part.Shown );
			left -= share;
			if ( part.Around is not null && part.Once is null )
			{
				part.Around.Blend( part.Step.Ahead, part.Step.Left, around );
				foreach ( var each in around ) Add( each.Stride, each.Stride == part.Around.Idle ? part.Time * each.Stride.Duration : Along( each.Stride, part.Time ), share * each.Share );
				continue;
			}
			if ( part.Gaits is null ) { Add( part.Once ?? part.Loop, part.Time, share ); continue; }
			var (slow, fast, mix) = Between( part );
			Add( slow, Along( slow, part.Time ), share * (1 - mix) );
			if ( mix > 0 ) Add( fast, Along( fast, part.Time ), share * mix );
		}
		void Add( Stride stride, float time, float weight )
		{
			if ( stride is null || weight <= 0.001f ) return;
			if ( time < stride.Seam )
			{
				var before = weight * (1 - Smooth( time / stride.Seam ));
				if ( before > 0.001f ) layers.Add( new( stride.Clip, stride.From + stride.Duration + time, before, stride.Airborne, stride.Heading( time ) ) );
				weight -= before;
			}
			if ( weight > 0.001f ) layers.Add( new( stride.Clip, stride.From + time, weight, stride.Airborne, stride.Heading( time ) ) );
		}
	}

	static float Smooth( float x ) => x * x * (3 - 2 * x);
	static float Along( Stride gait, float cycle ) => Cycles.Wrap( cycle - gait.Shift ) * gait.Duration;

	static (Stride Slow, Stride Fast, float Mix) Between( Part part )
	{
		var pace = Math.Clamp( part.Pace - 1, 0, part.Gaits.Length - 1 );
		var slow = Math.Min( (int)pace, part.Gaits.Length - 1 );
		return (part.Gaits[slow], part.Gaits[Math.Min( slow + 1, part.Gaits.Length - 1 )], pace - slow);
	}

	void Play( Part part, float fade )
	{
		part.Shown = parts.Count == 0 || fade <= 0 ? 1 : 0;
		part.Fade = Math.Max( fade, 0.001f );
		if ( part.Shown >= 1 ) parts.Clear();
		parts.Add( part );
		// Nobody can tell this many apart
		if ( parts.Count > 5 ) parts.RemoveAt( 0 );
		since = 0;
	}

	void Begin( Doing state, Part part, float fade )
	{
		State = state;
		Play( part, fade );
	}

	void Stand( float fade )
	{
		Begin( Doing.Standing, new Part { Loop = Now.Idle }, fade );
		nextFidget = moves.Restless * (9 + random.NextSingle() * 14);
		waiting = 0;
	}

	void Go( float cycle, float pace, float fade )
	{
		if ( Now.Gaits.Length == 0 ) { Stand( fade ); return; }
		Begin( Doing.Going, new Part { Gaits = Now.Gaits, Time = cycle, Pace = pace }, fade );
	}

	/// <summary>Has them move some other way from now on, such as with a gun in their hands.</summary>
	public void Change( MoveSet next )
	{
		if ( next?.Idle is null || next == moves ) return;
		moves = next;
		if ( Crouched && moves.Crouched is null ) Crouched = false;
		if ( State is Doing.Going ) { var (cycle, pace) = (Cycle, Current.Pace); Go( cycle, Math.Min( pace, Now.Gaits.Length ), 0.25f ); }
		else if ( State is Doing.Standing ) Stand( 0.25f );
		else if ( State is Doing.Aiming ) Aim( 0.2f );
	}

	/// <summary>Starts, or goes on with, facing something while they move.</summary>
	void Aim( float fade )
	{
		if ( Now.Aim is not { } way ) { Stand( fade ); return; }
		if ( State is not Doing.Aiming ) aimed = 0;
		var (cycle, step) = (Cycle, Current?.Around is not null ? Current.Step : State is Doing.Going or Doing.Starting ? (Math.Clamp( carried / 60, 0, 1.6f ), 0) : (0, 0));
		Begin( Doing.Aiming, new Part { Around = way, Time = cycle, Step = step }, fade );
	}

	/// <summary>How far through a pair of steps they are.</summary>
	float Cycle => Current is not { } part ? 0 : part.Gaits is not null || part.Around is not null && part.Once is null ? part.Time : part.Once?.CycleAt( part.Time ) ?? 0;

	static Stride[] For( Stride[][] by, int pace ) => by.Length == 0 ? [] : by[Math.Clamp( pace - 1, 0, by.Length - 1 )];

	/// <summary>Plays whichever starts nearest to where their feet are now, from there.</summary>
	bool PlayFrom( Stride[] choices, Doing state, float cycle, float fade )
	{
		if ( choices.Length == 0 ) return false;
		var stride = choices.MinBy( x => MathF.Abs( Cycles.Apart( x.Enter, cycle ) ) );
		var ahead = Math.Clamp( Cycles.Apart( stride.Enter, cycle ), 0, 0.2f );
		Begin( state, new Part { Once = stride, Time = Math.Min( ahead * Now.Gaits[Math.Min( Striding, Now.Gaits.Length ) - 1].Duration, stride.Duration * 0.3f ) }, fade );
		return true;
	}

	void SetOff( Wish wish, float fade )
	{
		var off = Degrees.Wrap( wish.Yaw - Yaw );
		var choices = For( Now.Starts, wish.Pace );
		if ( choices.Length == 0 ) { Go( 0, 1, fade ); return; }
		started = Now.Starts.Length > 1 ? Math.Min( wish.Pace, 2 ) : 1;
		Begin( Doing.Starting, new Part { Once = choices.MinBy( x => MathF.Abs( Degrees.Wrap( off - x.Turn ) ) ) }, fade );
	}

	int Striding => (int)MathF.Round( Math.Max( 1, Current?.Pace is > 0 and var at ? at : carried > 130 ? 2 : 1 ) );

	void Stop( float fade )
	{
		if ( !PlayFrom( For( Now.Stops, Striding ), Doing.Stopping, Cycle, fade ) ) Stand( 0.25f );
	}

	/// <summary>
	/// Whether to finish the step they're on first. Each of these starts with a certain foot forward, and going into one
	/// with the wrong foot drags both across the ground.
	/// </summary>
	bool NotYet( Stride[] choices ) => choices.Length > 0 && choices.Min( x => Cycles.Wrap( x.Enter - Cycle ) ) is var ahead && ahead is > 0.03f and < 0.25f
		&& choices.Min( x => Cycles.Wrap( Cycle - x.Enter ) ) > 0.12f;

	void Jump( Wish wish )
	{
		var pace = State is Doing.Standing || wish.Pace == 0 || moves.Leaps.Length < 2 ? 0 : moves.Leaps.Length == 2 ? 1 : carried > 130 ? 2 : 1;
		if ( moves.Leaps.Length == 0 || moves.Leaps[pace].Length == 0 ) return;
		var cycle = Cycle;
		Crouched = false;
		leap = pace == 0 ? moves.Leaps[0][0] : moves.Leaps[pace].MinBy( x => MathF.Abs( Cycles.Apart( x.Launch.Enter, cycle ) ) );
		// Pressing it should feel like it did something, so standing jumps skip some of the crouch before them
		if ( pace == 0 ) Begin( Doing.Leaping, new Part { Once = leap.Launch, Time = leap.Launch.Duration * 0.25f, Rate = 1.25f }, 0.12f );
		else PlayFrom( [leap.Launch], Doing.Leaping, cycle, 0.1f );
	}

	void Fly( bool jumped )
	{
		var air = 2 * (leap?.Up ?? 0) / gravity;
		if ( jumped )
		{
			// The animation is as long as the game's own jump is
			var rate = leap.Air.Duration > 1.2f ? 1 : leap.Air.Duration / Math.Max( 0.1f, air );
			Begin( Doing.Airborne, new Part { Once = leap.Air, Rate = rate }, 0.08f );
			if ( leap.Air.Speed > 30 ) carried = Math.Max( carried, leap.Air.Speed * 0.9f );
			Up = leap.Up;
			rising = true;
		}
		else
		{
			leap = null;
			Begin( Doing.Airborne, new Part { Loop = moves.Fall ?? moves.Idle }, 0.3f );
		}
		var (x, y) = Degrees.Turn( (carried, 0), Yaw );
		Velocity = (x, y);
	}

	/// <summary>Says they've hit the ground, and how fast, in inches a second.</summary>
	public void Touch( Wish wish, float falling )
	{
		if ( State is Doing.Airborne && (!rising || since > 0.1f) ) Land( wish, falling );
	}

	void Land( Wish wish, float falling )
	{
		rising = false;
		var hard = falling > 620;
		var moving = carried > 40;
		var from = leap;
		leap = null;
		if ( hard && moving && moves.Roll is { } roll ) Begin( Doing.Landing, new Part { Once = roll }, 0.1f );
		else if ( hard && moves.HardLanding is { } heavy ) Begin( Doing.Landing, new Part { Once = heavy }, 0.08f );
		else if ( from is not null && (wish.Pace > 0 || carried > 100 || !moving) ) Begin( Doing.Landing, new Part { Once = from.Land }, 0.08f );
		else if ( wish.Pace > 0 && moving ) Go( Cycle, Math.Min( wish.Pace, carried > 130 ? 2 : 1 ), 0.2f );
		else if ( falling > 250 && moves.HardLanding is { } light ) Begin( Doing.Landing, new Part { Once = light, Rate = 1.4f }, 0.1f );
		else Stand( 0.25f );
	}

	/// <summary>Moves on by a little.</summary>
	public void Advance( float delta, Wish wish, Footing footing )
	{
		if ( delta <= 0 || moves.Idle is null ) return;
		Up = 0;
		if ( parts.Count == 0 ) Stand( 0 );
		since += delta;

		if ( State is not (Doing.Leaping or Doing.Airborne) )
		{
			// Going down a step isn't falling
			lost = footing.Grounded ? 0 : lost + delta;
			if ( lost > 0.12f && footing.Falling > 60 ) Fly( jumped: false );
			else if ( wish.Jump && footing.Grounded && (State is not (Doing.Landing or Doing.Turning) || since > 0.3f) ) Jump( wish );
			else if ( wish.Crouch != Crouched && moves.Crouched is not null && State is Doing.Standing or Doing.Going )
			{
				Crouched = wish.Crouch;
				if ( State is Doing.Going ) Go( Cycle, Math.Min( Current.Pace, Now.Gaits.Length ), 0.3f );
				else Stand( 0.35f );
			}
			else if ( wish.Crouch != Crouched && moves.Crouched is not null && State is Doing.Aiming ) { Crouched = wish.Crouch; Aim( 0.3f ); }
			if ( wish.Face is not null && Now.Aim is not null && State is Doing.Standing or Doing.Starting or Doing.Going or Doing.Stopping or Doing.Turning ) Aim( 0.2f );
		}

		var off = Degrees.Wrap( wish.Yaw - Yaw );
		var pushing = wish.Pace > 0 && !(footing.Blocked && MathF.Abs( off ) < 60);
		var turn = 0f;
		var now = Current;
		switch ( State )
		{
			case Doing.Aiming when wish.Face is not { }:
				// Done aiming, so off they go the usual way
				if ( pushing ) Go( Cycle, Math.Min( wish.Pace, Math.Max( 1, Now.Gaits.Length ) ), 0.25f );
				else Stand( 0.3f );
				break;

			case Doing.Aiming:
			{
				var apart = Degrees.Wrap( wish.Face.Value - Yaw );
				aimed += delta;
				var pace = pushing ? Math.Min( wish.Pace, Crouched ? 1.6f : 2 ) : 0;
				var (ahead, left) = Degrees.Turn( (pace, 0), Degrees.Wrap( wish.Yaw - wish.Face.Value ) );
				// From one side to the other goes through standing still, as it does for anybody
				var (x, y) = (ahead - now.Step.Ahead, left - now.Step.Left);
				var most = MathF.Sqrt( x * x + y * y );
				var some = most < 0.001f ? 0 : Math.Min( 1, delta * 7 / most );
				now.Step = (now.Step.Ahead + x * some, now.Step.Left + y * some);
				if ( now.Once is { } step )
				{
					// What the animation doesn't turn them by itself is spread over the rest of it
					var rest = Math.Max( delta, (step.Duration - now.Time) / now.Rate );
					turn = Math.Clamp( Degrees.Wrap( apart - (step.Turn - step.TurnedBy( now.Time )) ) * Math.Min( 1, delta / rest ), -360 * delta, 360 * delta );
					// Those turn slowly, and somebody looking around quickly mustn't wring them out
					if ( MathF.Abs( apart ) > Twist ) turn = MathF.MaxMagnitude( turn, Ease( apart - MathF.CopySign( Twist * 0.6f, apart ), 720, delta, 14 ) );
					if ( now.Time > step.Duration - 0.2f || pushing ) Aim( 0.2f );
				}
				else if ( aimed < Squares && MathF.Abs( apart ) > 3 ) turn = Ease( apart, 720, delta, 14 );
				else if ( pace > 0 || MathF.Sqrt( now.Step.Ahead * now.Step.Ahead + now.Step.Left * now.Step.Left ) > 0.3f ) turn = Ease( apart, 560, delta );
				else if ( MathF.Abs( apart ) > Twist && since > 0.1f )
				{
					if ( (apart > 0 ? now.Around.Left : now.Around.Right) is { } round ) Play( new Part { Around = now.Around, Once = round, Rate = MathF.Abs( apart ) > 100 ? 1.9f : 1.5f }, 0.12f );
					else turn = Ease( apart, 360, delta );
				}
				break;
			}

			case Doing.Standing:
				if ( pushing ) SetOff( wish, 0.15f );
				// Up against a wall they still turn to face it
				else if ( wish.Pace > 0 ) turn = Ease( off, 200, delta );
				else if ( now.Once is { } fidget && now.Time > fidget.Duration - 0.3f ) Stand( 0.35f );
				else if ( now.Once is null && !Crouched && moves.Fidgets.Length > 0 && (waiting += delta) > nextFidget )
				{
					// Not the same one twice running
					fidgets += 1 + random.Next( Math.Max( 1, moves.Fidgets.Length - 1 ) );
					Begin( Doing.Standing, new Part { Once = moves.Fidgets[fidgets % moves.Fidgets.Length] }, 0.35f );
				}
				break;

			case Doing.Starting:
			case Doing.Turning:
			{
				var stride = now.Once;
				var left = Math.Max( delta, stride.Duration - now.Time );
				// Whatever the animation won't turn them by itself is spread over the rest of it
				var lacking = Degrees.Wrap( off - (stride.Turn - stride.TurnedBy( now.Time )) );
				if ( wish.Pace == 0 )
				{
					if ( State is Doing.Starting && now.Time < Math.Min( 0.3f, stride.Duration * 0.4f ) ) Stand( 0.25f );
					else if ( now.Time > stride.Duration * 0.6f || State is Doing.Starting ) Stop( 0.18f );
				}
				else if ( footing.Blocked && MathF.Abs( off ) < 60 && now.Time > 0.1f ) Stand( 0.25f );
				else if ( MathF.Abs( lacking ) > 100 && now.Time > 0.2f && State is Doing.Starting ) SetOff( wish, 0.2f );
				else
				{
					turn = Math.Clamp( lacking * Math.Min( 1, delta / left * 1.6f ), -420 * delta, 420 * delta );
					// Some take a while to get up to speed. Once they're under way the rest looks no different from running.
					if ( State is Doing.Starting && now.Time > 0.85f && left > 0.3f && MathF.Abs( stride.Turn - stride.TurnedBy( now.Time ) ) < 6 ) Go( Cycle, Math.Min( 1.7f, Now.Gaits.Length ), 0.2f );
					else if ( left < 0.12f )
					{
						var pace = Math.Min( State is Doing.Turning || stride.Speed > 75 ? 2 : started, Now.Gaits.Length );
						Go( Cycles.Wrap( stride.Leave - left / Now.Gaits[pace - 1].Duration ), pace, 0.12f );
					}
				}
				break;
			}

			case Doing.Going:
			{
				// Letting go for an instant while changing keys isn't stopping
				letGo = pushing ? 0 : letGo + delta;
				if ( wish.Pace == 0 && letGo > 0.05f && !NotYet( For( Now.Stops, Striding ) ) ) { Stop( 0.15f ); break; }
				if ( wish.Pace > 0 && !pushing ) { Stand( 0.25f ); break; }
				if ( wish.Pace == 0 ) break;
				var wanted = Math.Min( wish.Pace, now.Gaits.Length );
				now.Pace = now.Pace < wanted ? Math.Min( wanted, now.Pace + delta * 2.6f ) : Math.Max( wanted, now.Pace - delta * 3 );
				var pace = (int)MathF.Round( now.Pace );
				if ( MathF.Abs( off ) > 135 && pace >= 2 && since > 0.25f && For( Now.Turns, pace ) is { Length: > 0 } turns )
				{
					if ( !NotYet( turns ) ) PlayFrom( turns, Doing.Turning, Cycle, 0.12f );
					break;
				}
				// The faster they go the wider they turn
				turn = Ease( off, pace switch { 1 => 300, 2 => 270, _ => 190 }, delta );
				break;
			}

			case Doing.Stopping:
				if ( pushing && since < 0.2f && carried > 20 ) Go( Cycle, wish.Pace == 1 ? 1 : Math.Min( 2, wish.Pace ), 0.15f );
				else if ( pushing && (carried < 60 || since > 0.35f) ) SetOff( wish, 0.2f );
				else if ( now.Time > now.Once.Duration - 0.25f ) Stand( 0.3f );
				break;

			case Doing.Leaping:
				if ( now.Time >= now.Once.Duration - 0.001f ) Fly( jumped: true );
				break;

			case Doing.Airborne:
				if ( footing.Grounded && (!rising || since > 0.1f) ) Land( wish, 0 );
				else if ( now.Once is not null && now.Time >= now.Once.Duration - 0.02f && footing.Falling > Math.Max( 80, (leap?.Up ?? 0) * 1.25f ) ) { var (keep, was) = (leap, rising); Begin( Doing.Airborne, new Part { Loop = moves.Fall ?? moves.Idle }, 0.3f ); (leap, rising) = (keep, was); since = 1; }
				break;

			case Doing.Landing:
			{
				var stride = now.Once;
				var left = stride.Duration - now.Time;
				var still = stride.Speed < 30;
				if ( pushing && still && now.Time > 0.25f ) SetOff( wish, 0.2f );
				else if ( !still && left < 0.12f )
				{
					if ( wish.Pace > 0 ) Go( Cycles.Wrap( stride.Leave - left / Now.Gaits[0].Duration ), stride.Speed > 100 ? 2 : 1, 0.12f );
					else Stop( 0.15f );
				}
				else if ( !still && !pushing && now.Time > stride.Duration * 0.4f ) Stop( 0.2f );
				else if ( still && left < 0.25f ) Stand( 0.3f );
				else if ( wish.Pace > 0 && !still ) turn = Ease( off, 160, delta );
				break;
			}
		}

		Move( delta, turn );
	}

	static float Ease( float off, float most, float delta, float eager = 7 ) => Math.Clamp( off * Math.Min( 1, delta * eager ), -most * delta, most * delta );

	/// <summary>Plays everything on, and works out where that takes them.</summary>
	void Move( float delta, float turn )
	{
		var before = Yaw;
		var left = 1f;
		var going = (X: 0f, Y: 0f);
		for ( var i = parts.Count - 1; i >= 0; i-- )
		{
			var part = parts[i];
			part.Shown = Math.Min( 1, part.Shown + delta / part.Fade );
			if ( part.Around is not null && part.Once is null )
			{
				part.Around.Blend( part.Step.Ahead, part.Step.Left, around );
				float rate = 0, stepping = 0, x = 0, y = 0;
				foreach ( var each in around )
				{
					if ( each.Stride != part.Around.Idle ) (rate, stepping) = (rate + each.Share / each.Stride.Duration, stepping + each.Share);
					(x, y) = (x + each.X * each.Share, y + each.Y * each.Share);
				}
				// Slower than a walk is the same steps, only shorter
				part.Time = Cycles.Wrap( part.Time + delta * (stepping > 0.05f ? rate / stepping : 1 / part.Around.Idle.Duration) );
				part.Going = (x, y);
			}
			else if ( part.Gaits is not null )
			{
				var (slow, fast, mix) = Between( part );
				var rate = (1 - mix) / slow.Duration + mix / fast.Duration;
				part.Time = Cycles.Wrap( part.Time + rate * delta );
				// Longer steps as well as quicker ones
				part.Going = ((slow.Speed * slow.Duration * (1 - mix) + fast.Speed * fast.Duration * mix) * rate, 0);
			}
			else if ( part.Once is { } once )
			{
				var next = Math.Min( once.Duration, part.Time + delta * part.Rate );
				var (x, y) = once.Moved( part.Time, next );
				part.Going = (x / delta, y / delta);
				if ( i == parts.Count - 1 ) turn += once.TurnedBy( next ) - once.TurnedBy( part.Time );
				part.Time = next;
			}
			else part.Time = (part.Time + delta) % part.Loop.Duration;

			var share = i == 0 ? left : left * Smooth( part.Shown );
			going = (going.X + part.Going.X * share, going.Y + part.Going.Y * share);
			left -= share;
			// Nothing older shows any more
			if ( part.Shown >= 1 && i > 0 ) { parts.RemoveRange( 0, i ); break; }
		}

		Yaw = Degrees.Wrap( Yaw + turn );
		if ( State is not Doing.Airborne )
		{
			carried = State is Doing.Aiming ? MathF.Sqrt( going.X * going.X + going.Y * going.Y ) : going.X;
			Velocity = Degrees.Turn( going, before );
		}
		var lean = State is Doing.Going ? Math.Clamp( turn / delta * MathF.PI / 180 * carried / 386 * 8, -9, 9 ) : 0;
		Lean += (lean - Lean) * Math.Min( 1, delta * 6 );
	}

	/// <summary>Knocks them off their feet, or carries on from being moved by something else.</summary>
	public void Throw( (float X, float Y) velocity )
	{
		leap = null;
		rising = true;
		Begin( Doing.Airborne, new Part { Loop = moves.Fall ?? moves.Idle }, 0.2f );
		Velocity = velocity;
		carried = MathF.Sqrt( velocity.X * velocity.X + velocity.Y * velocity.Y );
	}

	/// <summary>Puts them somewhere else, standing still.</summary>
	public void Reset( float yaw )
	{
		(Yaw, Velocity, carried, lost, leap, rising, Lean) = (yaw, (0, 0), 0, 0, null, false, 0);
		parts.Clear();
		Stand( 0 );
	}
}
