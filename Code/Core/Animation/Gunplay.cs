using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Weapons;

namespace RageMounts.Core.Animation;

/// <summary>What whoever is playing wants done with what's in their hands.</summary>
/// <param name="Trigger">Whether it's held down, and whether that only just started.</param>
/// <param name="Busy">Whether they're doing something that leaves no hands free, such as jumping.</param>
/// <param name="Side">In a saddle, which way they look in relation to it, in degrees to the left. Null on foot.</param>
internal readonly record struct Order( bool Aim, bool Trigger, bool Pressed, bool Reload, bool Crouched, bool Busy, float? Side = null );

internal enum Happens { Shot, Click, Shown, Hidden, Thrown, Lit, Hit, Heard, Loaded }

/// <summary>Something that has to be done about it.</summary>
/// <param name="Sound">What's heard, for <see cref="Happens.Heard"/>.</param>
/// <param name="Far">Whether something is thrown as far as it'll go.</param>
internal readonly record struct Happening( Happens What, Cue Sound = default, bool Far = false );

/// <summary>
/// What somebody's arms do with a weapon: bringing it up, firing, reloading and putting it away, as both games time it.
/// It says when each thing happens and leaves doing it to others. It knows nothing of s&amp;box.
/// </summary>
internal sealed class Gunplay
{
	public enum Doing { Away, Drawing, Ready, Raising, Aiming, Firing, Loading, Holstering, Lighting, Throwing, Striking }

	/// <summary>How long they keep it up after firing without taking aim, in seconds.</summary>
	const float Linger = 1.1f;

	sealed class Part
	{
		public Stroke What;
		public float Time, Rate = 1, Shown, Fade;
		/// <summary>Whether it goes back and forth for as long as it's wanted, instead of ending.</summary>
		public bool Held;
	}

	readonly List<Part> parts = [];
	/// <summary>Seconds left in which a press of the trigger or the reload key still counts, for when it came too soon.</summary>
	float eager, loads;
	float cooled, up, lingers;
	bool moment, shown, hip, far, crouched;
	int strike, side = -1;

	public Doing State { get; private set; } = Doing.Away;
	public ArmSet Set { get; private set; }
	/// <summary>What it's for. Null for bare hands.</summary>
	public WeaponSpec Spec { get; private set; }
	/// <summary>How many rounds are in it, and how many more they have.</summary>
	public int Loaded { get; set; }
	public int Spare { get; set; }
	/// <summary>How much of what their arms are doing shows, over what the rest of them does.</summary>
	public float Up => up * up * (3 - 2 * up);
	/// <summary>Whether it's pointed at something, so the rest of them should face that and it should be made to hit.</summary>
	public bool Pointed => State is Doing.Raising or Doing.Aiming or Doing.Firing or Doing.Throwing or Doing.Lighting && Spec is not null;
	/// <summary>Whether they stand square to what they're after, which they also do while they reload in the middle of it.</summary>
	public bool Squared => Pointed && Steady > 0.05f || State is Doing.Loading && squared;
	bool squared;
	/// <summary>How far they've got with pointing it.</summary>
	public float Steady { get; private set; }
	/// <summary>Whether it's in their hand.</summary>
	public bool InHand => shown;
	/// <summary>Whether they're busy with it, and can't do anything else just yet.</summary>
	public bool Occupied => State is Doing.Drawing or Doing.Holstering or Doing.Throwing or Doing.Striking;
	/// <summary>Whether their legs should join in, as when they swing at someone.</summary>
	public bool WholeBody => State is Doing.Striking || State is Doing.Throwing;

	ArmSet Now => side >= 0 && Set?.Saddle is { } saddle ? saddle[side] : crouched && Set?.Low is { } low ? low : Set;
	Part Current => parts.Count == 0 ? null : parts[^1];

	/// <summary>What the gun's own parts are doing, or null.</summary>
	public (RageClip Clip, float Time)? Moving => Current is { What.Parts: { } clip } part ? (clip, Math.Min( part.Time, clip.Duration )) : null;

	/// <summary>What to play over what their legs do. Adds up to one.</summary>
	public void Collect( List<Layer> layers )
	{
		layers.Clear();
		var left = 1f;
		for ( var i = parts.Count - 1; i >= 0 && left > 0.001f; i-- )
		{
			var part = parts[i];
			var share = i == 0 ? left : left * part.Shown;
			left -= share;
			if ( share > 0.001f ) layers.Add( new( part.What.Clip, part.What.From + part.Time, share, false, 0 ) );
		}
	}

	bool Play( Stroke what, float fade, float rate = 1, bool held = false, float from = 0 )
	{
		if ( what is null ) return false;
		var part = new Part { What = what, Fade = Math.Max( 0.001f, fade ), Rate = rate, Held = held, Time = from, Shown = parts.Count == 0 || fade <= 0 || up <= 0.01f ? 1 : 0 };
		if ( part.Shown >= 1 ) parts.Clear();
		parts.Add( part );
		if ( parts.Count > 4 ) parts.RemoveAt( 0 );
		moment = false;
		return true;
	}

	bool Begin( Doing state, Stroke what, float fade, float rate = 1, bool held = false )
	{
		if ( !Play( what, fade, rate, held ) ) return false;
		State = state;
		return true;
	}

	/// <summary>Puts something in their hands. Whatever was there should be away by then.</summary>
	/// <param name="spec">Null for bare hands.</param>
	/// <param name="fast">Whether it's simply there, instead of being drawn first.</param>
	public void Take( WeaponSpec spec, ArmSet set, int loaded, int spare, bool fast = false )
	{
		(Spec, Set, Loaded, Spare) = (spec, set, loaded, spare);
		(cooled, lingers, strike, eager, loads) = (0, 0, 0, 0, 0);
		// Whatever they were doing goes over into this
		if ( up <= 0.01f ) parts.Clear();
		shown = false;
		State = Doing.Ready;
		if ( spec is null ) return;
		shown = fast || set?.Draw is null;
		if ( !shown ) Begin( Doing.Drawing, Now.Draw, 0.16f, Math.Max( 1, set.Draw.Duration / 0.65f ) );
	}

	/// <summary>Has them put it away. True once it is.</summary>
	public bool PutAway( List<Happening> happenings )
	{
		if ( State is Doing.Away || Spec is null ) { State = Doing.Away; return true; }
		if ( State is Doing.Holstering ) return false;
		if ( Begin( Doing.Holstering, Now?.Holster, 0.12f, Now?.Holster is { } way ? Math.Max( 1, way.Duration / 0.6f ) : 1 ) ) return false;
		if ( shown ) happenings.Add( new( Happens.Hidden ) );
		(shown, State) = (false, Doing.Away);
		return true;
	}

	/// <summary>Lets go of everything at once, such as when they're thrown off their feet.</summary>
	public void Drop() { parts.Clear(); (State, up, Steady) = (Spec is null ? Doing.Away : Doing.Ready, 0, 0); shown = Spec is not null; }

	bool CanLoad => Spec is { Gun: true, Endless: false } && Loaded < Spec.Clip && Spare > 0 && Now?.Load is not null | Now?.Before is not null | Now?.After is not null;

	/// <summary>Moves on by a little.</summary>
	/// <param name="delta">Seconds. While they're seeing everything slowed down, theirs go by faster than anyone else's.</param>
	/// <param name="happenings">What has to be done about it, added to.</param>
	public void Advance( float delta, Order order, List<Happening> happenings )
	{
		if ( delta <= 0 ) return;
		cooled -= delta;
		lingers -= delta;
		eager -= delta;
		// Working the action can take a while, and they get to it after that
		loads = order.Reload ? 0.7f : State is Doing.Firing ? loads : loads - delta;
		squared = order.Aim;
		if ( crouched != order.Crouched )
		{
			crouched = order.Crouched;
			if ( State is Doing.Aiming ) Aim( 0.25f );
		}
		// One of three ways to sit, and they don't change their mind until they're well past it or in the middle of something
		if ( State is Doing.Aiming or Doing.Ready or Doing.Away or Doing.Raising )
		{
			var now = order.Side is not { } way ? -1 : MathF.Abs( way ) < (side == 0 ? 65 : 45) ? 0 : way > 0 ? 1 : 2;
			if ( now > 0 && side > 0 && MathF.Abs( order.Side.Value ) > 150 ) now = side;
			if ( now != side ) { side = now; if ( State is Doing.Aiming or Doing.Raising ) Aim( 0.3f ); }
		}
		var done = Run( delta, happenings );
		var works = Set is { Works: true } || Spec is null && Set is not null;
		if ( works && !order.Busy ) Decide( order, done, happenings );
		else if ( order.Busy && State is Doing.Aiming or Doing.Raising or Doing.Firing or Doing.Loading or Doing.Lighting ) { State = Doing.Ready; lingers = 0; }

		var showing = State is not (Doing.Ready or Doing.Away);
		up = Math.Clamp( up + delta / (showing ? 0.16f : 0.3f) * (showing ? 1 : -1), 0, 1 );
		if ( up <= 0 && !showing ) parts.Clear();
		Steady = Math.Clamp( Steady + delta * (Pointed ? 6 : -5), 0, 1 );
	}

	/// <summary>Plays everything on. True if the last of it has ended.</summary>
	bool Run( float delta, List<Happening> happenings )
	{
		var ended = false;
		for ( var i = parts.Count - 1; i >= 0; i-- )
		{
			var part = parts[i];
			part.Shown = Math.Min( 1, part.Shown + delta / part.Fade );
			var before = part.Time;
			part.Time += delta * part.Rate;
			if ( part.Held )
			{
				// Back and forth, so there's never a jump
				if ( part.Time >= part.What.Duration ) (part.Time, part.Rate) = (part.What.Duration, -MathF.Abs( part.Rate ));
				else if ( part.Time <= 0 ) (part.Time, part.Rate) = (0, MathF.Abs( part.Rate ));
			}
			else if ( i == parts.Count - 1 )
			{
				foreach ( var cue in part.What.Cues ) if ( cue.Sound != 0 && cue.Time >= before && cue.Time < part.Time ) happenings.Add( new( Happens.Heard, cue ) );
				ended = part.Time >= part.What.Duration;
				Mark( part, happenings );
			}
			part.Time = Math.Clamp( part.Time, 0, part.What.Duration );
			if ( part.Shown >= 1 && i > 0 ) { parts.RemoveRange( 0, i ); break; }
		}
		return ended;
	}

	/// <summary>Notes the one thing that matters in what they're doing, when it comes to that.</summary>
	void Mark( Part part, List<Happening> happenings )
	{
		if ( moment ) return;
		switch ( State )
		{
			case Doing.Drawing when part.Time >= part.What.Shown: (moment, shown) = (true, true); happenings.Add( new( Happens.Shown ) ); break;
			case Doing.Holstering when part.Time >= part.What.Shown: (moment, shown) = (true, false); happenings.Add( new( Happens.Hidden ) ); break;
			case Doing.Throwing when part.Time >= part.What.Moment: moment = true; Loaded = Math.Max( 0, Loaded - 1 ); shown = false; happenings.Add( new( Happens.Thrown, Far: far ) ); happenings.Add( new( Happens.Hidden ) ); break;
			case Doing.Lighting when part.Time >= part.What.Duration * 0.6f: moment = true; happenings.Add( new( Happens.Lit ) ); break;
			case Doing.Striking when part.Time >= part.What.Moment: moment = true; happenings.Add( new( Happens.Hit ) ); break;
			case Doing.Loading when !Now.ByOne && Now.Load is not null && part.What == Now.Load && part.Time >= part.What.Moment: moment = true; Fill( Spec.Clip, happenings ); break;
		}
	}

	void Fill( int most, List<Happening> happenings )
	{
		var some = Math.Min( Math.Min( most, Spec.Clip - Loaded ), Spare );
		if ( some <= 0 ) return;
		(Loaded, Spare) = (Loaded + some, Spare - some);
		happenings.Add( new( Happens.Loaded ) );
	}

	Stroke Holding => hip && Now.HipHold is { } low ? low : Now.Hold;

	void Aim( float fade )
	{
		State = Doing.Aiming;
		Play( Holding, fade, 1, held: true );
	}

	void Decide( Order order, bool done, List<Happening> happenings )
	{
		// Bare hands and blades
		if ( Spec is null || Spec.Melee )
		{
			if ( State is Doing.Drawing or Doing.Striking or Doing.Holstering )
			{
				if ( State is Doing.Holstering ) { if ( done ) State = Doing.Away; return; }
				// The next blow can start as soon as this one has landed
				if ( !done && !(State is Doing.Striking && moment && order.Pressed && Current.Time > Current.What.Moment + 0.12f) ) return;
				State = Doing.Ready;
			}
			if ( order.Pressed && Now.Strikes.Length > 0 ) Begin( Doing.Striking, Now.Strikes[strike++ % Now.Strikes.Length], 0.1f, 1.1f );
			return;
		}
		if ( Spec.Thrown ) { Throw( order, done, happenings ); return; }

		var wants = Spec.Automatic ? order.Trigger : order.Pressed;
		// They may have to raise it first, and then it still goes off once
		if ( order.Pressed ) eager = State is Doing.Aiming or Doing.Firing ? 0.18f : State is Doing.Loading ? 0 : 0.9f;
		if ( wants ) lingers = Linger;
		var up = order.Aim || lingers > 0;
		switch ( State )
		{
			case Doing.Drawing:
				if ( done ) State = Doing.Ready;
				break;

			case Doing.Holstering:
				if ( done ) State = Doing.Away;
				break;

			case Doing.Away:
			case Doing.Ready:
				if ( !shown ) break;
				if ( loads > 0 && CanLoad ) { Load( happenings ); break; }
				if ( up )
				{
					hip = !order.Aim && Now.HipHold is not null;
					if ( Now.Raise is { } raise && !hip ) Begin( Doing.Raising, raise, 0.1f, wants ? 1.6f : 1.2f );
					else { Aim( 0.12f ); State = Doing.Raising; }
				}
				break;

			case Doing.Raising:
				if ( !up ) { State = Doing.Ready; break; }
				if ( Current is { Held: false } ? done : Steady > 0.8f ) Aim( 0.06f );
				break;

			case Doing.Aiming:
			case Doing.Firing:
			{
				if ( hip != (!order.Aim && Now.HipHold is not null) && State is Doing.Aiming ) { hip = !hip; Aim( 0.15f ); }
				if ( (wants || eager > 0) && cooled <= 0 )
				{
					if ( Loaded == 0 && Spec.Endless ) Fill( Spec.Clip, happenings );
					if ( Loaded > 0 ) { Shoot( happenings ); break; }
					if ( CanLoad ) { Load( happenings ); break; }
					if ( order.Pressed ) { happenings.Add( new( Happens.Click ) ); cooled = 0.25f; }
				}
				if ( State is Doing.Firing )
				{
					if ( !done ) break;
					if ( Spec.LoadsItself ) Fill( 1, happenings );
					Aim( 0.14f );
				}
				if ( loads > 0 && CanLoad ) { Load( happenings ); break; }
				if ( Loaded == 0 && cooled < -0.25f && CanLoad ) { Load( happenings ); break; }
				if ( up ) break;
				// GTA IV has them lower it again, which then goes on while they walk
				if ( !hip && Now.Lower is { } lower ) Play( lower, 0.1f, 1.3f );
				State = Doing.Ready;
				break;
			}

			case Doing.Loading:
				Loading( wants, done, happenings );
				break;
		}
	}

	void Shoot( List<Happening> happenings )
	{
		Loaded--;
		(cooled, eager) = (Spec.Interval, 0);
		happenings.Add( new( Happens.Shot ) );
		var fire = hip && Now.HipFire is { } low ? low : Now.Fire;
		if ( fire is null ) { State = Doing.Aiming; return; }
		// Fast ones cut it short, so it's played quicker to have all of it in time
		Begin( Doing.Firing, fire, 0.03f, Math.Clamp( fire.Duration / Math.Max( 0.05f, Spec.Interval ), 1, 3 ) );
	}

	// ---- Reloading

	void Load( List<Happening> happenings )
	{
		loads = 0;
		var set = Now;
		if ( Begin( Doing.Loading, set.Before, 0.14f, Spec.Quick ) ) return;
		if ( Begin( Doing.Loading, set.Load, 0.14f, Spec.Quick ) ) return;
		Fill( Spec.Clip, happenings );
	}

	void Loading( bool wants, bool done, List<Happening> happenings )
	{
		var set = Now;
		// A round that's in can be fired, without waiting for the others
		if ( wants && set.ByOne && Loaded > 0 && Current.What == set.Load ) (done, eager) = (true, 1.5f);
		else wants = false;
		if ( !done ) return;
		if ( Current.What == set.After || Current.What == set.Load && set.After is null ) { Finish(); return; }
		if ( Current.What == set.Load && set.ByOne && (!wants || Current.Time >= Current.What.Moment) ) Fill( 1, happenings );
		if ( Current.What == set.Before && set.Load is null ) Fill( Spec.Clip, happenings );
		var more = set.Load is not null && !wants && (set.ByOne ? Loaded < Spec.Clip && Spare > 0 : Current.What == set.Before);
		if ( more ) Begin( Doing.Loading, set.Load, 0.06f, Spec.Quick );
		else if ( !Begin( Doing.Loading, set.After, 0.08f, Spec.Quick * (wants ? 1.5f : 1) ) ) Finish();

		void Finish() => State = Doing.Ready;
	}

	// ---- Throwing

	void Throw( Order order, bool done, List<Happening> happenings )
	{
		switch ( State )
		{
			case Doing.Drawing:
				if ( done ) State = Doing.Ready;
				break;

			case Doing.Holstering:
				if ( done ) State = Doing.Away;
				break;

			case Doing.Away:
			case Doing.Ready:
				if ( !shown )
				{
					// Another out of their pocket, if they have one
					if ( Loaded <= 0 && Spare > 0 ) (Loaded, Spare) = (1, Spare - 1);
					if ( Loaded > 0 && cooled <= 0 && !Begin( Doing.Drawing, Now.Draw, 0.12f, Now.Draw is { } draw ? Math.Max( 1, draw.Duration / 0.7f ) : 1 ) ) { shown = true; happenings.Add( new( Happens.Shown ) ); }
					break;
				}
				if ( order.Pressed && !order.Aim ) { far = false; Light( happenings ); break; }
				if ( order.Aim && Now.Hold is not null )
				{
					if ( !Begin( Doing.Raising, Now.Raise, 0.12f ) ) { Aim( 0.2f ); State = Doing.Raising; }
				}
				break;

			case Doing.Raising:
				if ( !order.Aim ) { State = Doing.Ready; break; }
				if ( Current is { Held: false } ? done : Steady > 0.8f ) Aim( 0.08f );
				break;

			case Doing.Aiming:
				if ( order.Pressed ) { far = true; Light( happenings ); }
				else if ( !order.Aim ) State = Doing.Ready;
				break;

			case Doing.Lighting:
				if ( done ) Let( happenings );
				break;

			case Doing.Throwing:
				if ( done ) (State, cooled) = (Doing.Ready, Spec.Interval * 0.3f);
				break;
		}
	}

	void Light( List<Happening> happenings )
	{
		if ( !Begin( Doing.Lighting, Now.Light, 0.12f, 1.4f ) ) Let( happenings );
	}

	void Let( List<Happening> happenings )
	{
		if ( Begin( Doing.Throwing, far ? Now.Throw : Now.Toss ?? Now.Throw, 0.1f, 1.25f ) ) return;
		// Nothing to show for it, but it still goes
		(Loaded, shown, State) = (Math.Max( 0, Loaded - 1 ), false, Doing.Ready);
		happenings.Add( new( Happens.Thrown, Far: far ) );
		happenings.Add( new( Happens.Hidden ) );
	}
}
