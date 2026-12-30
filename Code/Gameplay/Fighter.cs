using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What somebody wants with whoever they're after.</summary>
internal enum Intent { Attack, Arrest, Watch }

/// <summary>
/// The mind of a <see cref="RagePerson"/> who doesn't run from trouble. They look for whoever they're after, find their way to
/// them, keep a distance that suits what they carry, and shoot in bursts from there, or go up to them if all they have is their
/// fists. They only know where somebody is if they can see them. After that they look where that was last.
/// </summary>
internal sealed class Fighter
{
	const float Inch = RageAxes.InchesPerMetre;

	readonly RagePerson person;
	public PersonArms Arms { get; }

	/// <summary>Who they're after. Without anybody they do as they're told.</summary>
	public GameObject Foe { get; set; }
	public Intent Wants { get; set; } = Intent.Attack;
	/// <summary>How far they see, in metres, and how far they'd shoot from.</summary>
	public float Sight { get; set; } = 85;
	public float Reach { get; set; } = 42;
	/// <summary>From 0 to 1: how well they shoot and how quickly.</summary>
	public float Skill { get; set; } = 0.4f;
	/// <summary>Where they stay, and how many metres they'd leave it by. Null goes wherever it takes them.</summary>
	public (Vector3 Place, float Metres)? Post { get; set; }
	/// <summary>Whether they give up once they haven't seen anybody for this many seconds.</summary>
	public float Tires { get; set; } = float.MaxValue;

	/// <summary>Whether they can see them right now, where that was last, and how long ago.</summary>
	public bool Sees { get; private set; }
	public Vector3 LastSeen { get; private set; }
	public float Unseen { get; private set; } = 99;
	/// <summary>Metres to them, wherever they are.</summary>
	public float Away => Foe.IsValid() ? person.WorldPosition.Distance( Foe.WorldPosition ) / Inch : float.MaxValue;

	readonly Feet feet;
	float look = Game.Random.Float( 0, 0.25f ), change, aimed, shouts = Game.Random.Float( 1, 6 );
	float? step;
	bool low;

	public Fighter( RagePerson person )
	{
		this.person = person;
		feet = new Feet( person );
		Arms = new PersonArms( person ) { Spares = x => x.GetComponent<RagePerson>()?.Fight is { } other && other.Foe == Foe };
	}

	/// <summary>Has them know where somebody is without having seen it, as when they've been told.</summary>
	public void Tell( Vector3 place ) { if ( !Sees ) LastSeen = place; }

	/// <summary>Whether somebody they're after can be seen from here.</summary>
	void Look( float delta )
	{
		look -= delta;
		Unseen = Sees ? 0 : Unseen + delta;
		if ( look > 0 ) return;
		look = 0.2f + Game.Random.Float( 0, 0.1f );
		Sees = CanSee( Foe );
		if ( Sees ) LastSeen = Foe.WorldPosition;
	}

	/// <summary>Whether they'd notice somebody from where they are.</summary>
	public bool CanSee( GameObject who )
	{
		if ( !who.IsValid() ) return false;
		var (eye, chest) = (person.Middle + Vector3.Up * 14, Gameplay.Foe.Chest( who ));
		var off = chest - eye;
		if ( off.Length > Sight * Inch ) return false;
		// Nobody has eyes in the back of their head, unless they know already
		if ( Unseen > 2.5f && off.Length > 9 * Inch && Vector3.Dot( Rotation.FromYaw( person.Yaw ).Forward, off.Normal ) < -0.1f ) return false;
		var trace = person.Scene.Trace.Ray( eye, chest ).IgnoreGameObjectHierarchy( person.GameObject ).IgnoreGameObjectHierarchy( who ).WithoutTags( "trigger", "player", "playerclip", "ragefolk" );
		if ( Gameplay.Foe.Seat( who ) is { } seat ) trace = trace.IgnoreGameObjectHierarchy( seat.GameObject );
		if ( person.Seat is { } own && own.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( own );
		return !trace.Run().Hit;
	}

	/// <summary>What they do next on foot. Null leaves it to them, as there's nobody to be after.</summary>
	public Wish? Decide( float delta, float yaw )
	{
		(Arms.At, Arms.Fires) = (null, false);
		if ( Foe is not null && !Gameplay.Foe.Alive( Foe ) ) Foe = null;
		if ( Foe is null ) return null;
		Look( delta );
		if ( Unseen > Tires ) { Foe = null; return null; }
		Shout( delta );

		var off = (Foe.WorldPosition - person.WorldPosition).WithZ( 0 );
		var away = off.Length / Inch;
		var facing = off.Length > 2 ? MathF.Atan2( off.y, off.x ).RadianToDegree() : yaw;
		change -= delta;
		aimed = Sees ? aimed + delta : 0;
		var spec = Arms.Spec;

		if ( Wants == Intent.Watch ) return Sees ? Turn( yaw, facing ) : null;
		if ( Wants == Intent.Arrest )
		{
			// Up to them, with a gun on them if they have one
			if ( Sees && away < 9 && spec is { Gun: true } ) Arms.At = Gameplay.Foe.Chest( Foe );
			if ( Sees && away < 1.7f ) return Turn( yaw, facing );
			return Go( Sees ? Foe.WorldPosition : LastSeen, away > 5 ? 3 : 1, delta, yaw, Arms.At is null ? null : facing );
		}
		if ( Arms.Bare || !Arms.Ready )
		{
			if ( !Sees || away > 1.15f ) return Go( Sees ? Foe.WorldPosition : LastSeen, away > 3.5f ? 3 : 2, delta, yaw );
			(Arms.At, Arms.Fires) = (Gameplay.Foe.Chest( Foe ), aimed > 0.25f);
			return new( facing, 0, false, false, facing );
		}

		var best = spec.Kind switch { WeaponKind.Shotgun => 11f, WeaponKind.Sniper => 45, WeaponKind.Rifle => 24, WeaponKind.Smg => 15, _ => 14 };
		var range = Math.Min( spec.Kind == WeaponKind.Shotgun ? 24 : Reach, Math.Max( 12, spec.Range * 0.8f ) );
		if ( !Sees || away > range )
		{
			(step, change) = (null, 0);
			// They keep it pointed where somebody went for a moment
			if ( !Sees && Unseen < 1.2f ) { Arms.At = LastSeen + Vector3.Up * 44; return new( facing, 0, false, false, facing ); }
			return Go( Sees ? Foe.WorldPosition : LastSeen, 3, delta, yaw );
		}
		Arms.At = Lead( away );
		// The longer they've had somebody in their sights, the better they shoot
		Arms.Error = MathX.Lerp( 7.5f, 1.8f, Skill ) * (1 + Math.Max( 0, 1.6f - aimed ) * 0.8f) * (1 + Math.Min( 1.6f, Gameplay.Foe.Velocity( Foe ).Length / 260 )) * (step is not null ? 1.4f : low ? 0.8f : 1);
		Arms.Fires = aimed > MathX.Lerp( 0.9f, 0.3f, Skill );
		if ( change <= 0 )
		{
			change = Game.Random.Float( 1.2f, 3.4f );
			var luck = Game.Random.Float();
			(step, low) = away > best * 1.5f && luck < 0.65f ? (0, false) : away < best * 0.35f && luck < 0.7f ? (180, false)
				: luck < 0.4f ? (null, false) : luck < 0.62f ? (null, true) : luck < 0.93f || away < best * 0.7f ? (luck * 100 % 2 < 1 ? 80 : -80, false) : ((float?)0, false);
			if ( step is { } to && !feet.Clear( facing + to, 70 ) ) (step, change) = (null, 0.8f);
			if ( step is { } there && Post is { } post && (person.WorldPosition + Rotation.FromYaw( facing + there ).Forward * 80).Distance( post.Place ) > post.Metres * Inch ) step = null;
		}
		return step is { } turn ? new( facing + turn, 1, false, false, facing ) : new( facing, 0, low, false, facing );
	}

	/// <summary>Where to point it, a little ahead of somebody who's moving.</summary>
	Vector3 Lead( float away ) => Gameplay.Foe.Chest( Foe ) + Gameplay.Foe.Velocity( Foe ) * Math.Min( 0.12f, away / 420 );

	/// <summary>What they do about somebody while they're sitting on something: only shoot, if they can.</summary>
	public void Sit( float delta, bool shoots )
	{
		(Arms.At, Arms.Fires) = (null, false);
		if ( Foe is not null && !Gameplay.Foe.Alive( Foe ) ) Foe = null;
		if ( Foe is null ) return;
		Look( delta );
		Shout( delta );
		aimed = Sees ? aimed + delta : 0;
		if ( !shoots || Wants != Intent.Attack || !Sees || Arms.Spec is not { Gun: true } || Away > Reach ) return;
		Arms.At = Lead( Away );
		Arms.Error = MathX.Lerp( 7, 2.6f, Skill );
		Arms.Fires = aimed > 0.8f;
	}

	static Wish Turn( float yaw, float facing ) => new( facing, 0, false, false, facing );

	/// <summary>One step of the way to somewhere, but never too far from their post.</summary>
	Wish Go( Vector3 to, int pace, float delta, float yaw, float? face = null )
	{
		if ( Post is { } post && to.Distance( post.Place ) > post.Metres * Inch ) to = post.Place + (to - post.Place).Normal * post.Metres * Inch;
		return feet.Go( to, pace, delta, yaw, face );
	}

	/// <summary>Says something about it now and then.</summary>
	void Shout( float delta )
	{
		if ( (shouts -= delta) > 0 ) return;
		shouts = Game.Random.Float( 4, 11 );
		person.Say( !Sees && Unseen > 4 ? Topic.Lost : Wants == Intent.Arrest ? Topic.Arrest : Wants == Intent.Attack ? Topic.Fight : Topic.Angry );
	}
}
