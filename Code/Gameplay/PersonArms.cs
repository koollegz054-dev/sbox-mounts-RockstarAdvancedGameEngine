using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The weapon of somebody who isn't being played, or their fists. <see cref="Fighter"/> says what to point it at and when to
/// fire, and it's drawn, aimed, fired and reloaded with the same animations the player has.
/// </summary>
internal sealed class PersonArms( RagePerson person ) : IArms
{
	readonly Gunplay play = new();
	readonly List<Layer> upper = [];
	readonly List<Happening> happenings = [];
	readonly Sights sights = new();
	readonly Figure hand = new( person.GameObject, "Weapon" );
	Kit kit;
	Transform muzzle = Transform.Zero;
	Vector3 chest;
	int burst = 1;
	float rest, scared;
	bool stowed, riding;

	/// <summary>What they point it at. Null has them lower it.</summary>
	public Vector3? At { get; set; }
	/// <summary>Whether to fire once it's pointed there, or to hit out.</summary>
	public bool Fires { get; set; }
	/// <summary>How far off their shots can be, in degrees, besides what the weapon itself does.</summary>
	public float Error { get; set; } = 2.5f;
	/// <summary>How much of a weapon's damage theirs do to the player. Both games go easy on them.</summary>
	public const float Mercy = 0.2f;
	/// <summary>As much as one shot can do before that, or a single rifle would be the end of anybody.</summary>
	const float Most = 62;
	/// <summary>Who they'd rather not hit.</summary>
	public Func<GameObject, bool> Spares { get; set; }

	public bool Ready => kit is not null;
	public WeaponSpec Spec => kit?.Spec;
	public bool Bare => kit is { Spec: null or { Melee: true } };
	/// <summary>Whether they're taking aim, so they face that way whichever way they walk.</summary>
	public bool Squared => play.Squared && !stowed;
	public Gunplay.Doing State => play.State;

	/// <summary>Gives them a weapon, or their bare hands if it's null.</summary>
	public async Task Take( RageGameMount source, WeaponSpec spec )
	{
		var body = person.Source;
		var found = await Kit.Read( body, person.Rig, person.Named, source ?? body, spec );
		if ( !person.IsValid() || found is null ) return;
		kit = found;
		play.Take( kit.Spec, kit.Arms, kit.Spec?.Clip ?? 0, 999 );
		if ( kit.Moves is { } moves ) person.Walk( moves );
	}

	/// <param name="busy">Whether they're off their feet.</param>
	/// <param name="crouched">Whether they're crouching.</param>
	public void Update( float delta, bool busy, bool crouched, float? side = null )
	{
		if ( kit is null ) return;
		stowed = false;
		riding = side is not null;
		scared -= delta;
		rest -= delta;
		play.Spare = 999;
		var steady = play.Steady > 0.85f || Bare;
		var pull = Fires && At is not null && rest <= 0 && steady && !busy;
		happenings.Clear();
		play.Advance( delta, new Order( At is not null && !Bare, pull, pull && (Bare || play.State is Gunplay.Doing.Aiming), false, crouched, busy, side ), happenings );
		foreach ( var happening in happenings ) Do( happening );
	}

	void Do( Happening happening )
	{
		var place = person.WorldPosition + Vector3.Up * 48;
		switch ( happening.What )
		{
			case Happens.Shot: Shoot(); break;
			case Happens.Heard: person.Source.Sounds.Play( kit?.Heard( person.Source, happening.Sound ) ?? 0, place, 0.8f ); break;
			case Happens.Shown when person.Source.Game == RageGame.Rdr1: kit.Source.Sounds.Play( kit.Voice.Draw, place, 0.8f ); break;
			case Happens.Hit: Strike(); break;
		}
	}

	SceneTraceResult Trace( Vector3 from, Vector3 to, float radius )
	{
		var trace = person.Scene.Trace.Ray( from, to ).Radius( radius ).IgnoreGameObjectHierarchy( person.GameObject ).WithoutTags( "trigger", "playerclip" ).UseHitboxes();
		if ( person.Seat is { } seat && seat.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( seat );
		return trace.Run();
	}

	void Shoot()
	{
		if ( person.Fight?.Foe is { } enemy && Foe.IsPlayer( enemy ) ) person.FiredAtPlayer = true;
		var spec = kit.Spec;
		if ( --burst <= 0 )
		{
			// A few at a time, as nobody can hold down the trigger and hit anything
			burst = spec.Automatic ? Game.Random.Int( 3, 6 ) : spec.Kind == WeaponKind.Pistol ? Game.Random.Int( 1, 3 ) : 1;
			rest = Math.Max( spec.Interval, spec.Automatic ? 0.5f : 0.45f ) + Game.Random.Float( 0.1f, 0.9f );
		}
		var (scene, end) = (person.Scene, muzzle.Position);
		var effects = RageEffects.For( scene, kit.Source );
		var target = At ?? end + muzzle.Rotation.Forward * 400;
		var from = Trace( chest, end, 0.5f ).Hit ? chest : end;
		var way = (target - from).Normal;
		if ( Vector3.Dot( way, muzzle.Rotation.Forward ) < 0.3f ) way = muzzle.Rotation.Forward;
		effects.Shot( spec, new Transform( end, Rotation.LookAt( way ) ) );
		person.Jolt( spec );
		kit.Source.Sounds.Play( kit.Voice.Shot, end, 1, 16000 );
		kit.Source.Sounds.Play( kit.Voice.Echo, end, 0.5f, 16000 );
		if ( scared <= 0 ) { scared = 1.2f; RageEffects.Frighten( scene, person.WorldPosition, 35 ); }
		if ( spec.Kind == WeaponKind.Launcher ) return;
		var off = Error + spec.Spread;
		way = way.WithAimCone( off, off );
		for ( var i = 0; i < spec.Pellets; i++ )
		{
			var tr = Trace( from, from + (spec.Pellets > 1 ? way.WithAimCone( spec.Spread, spec.Spread ) : way) * spec.Range * RageAxes.InchesPerMetre, spec.Pellets > 1 ? 0.6f : 0.2f );
			if ( tr.Hit ) Land( tr, effects );
		}
	}

	void Land( SceneTraceResult tr, RageEffects effects )
	{
		var spec = kit.Spec;
		var hit = tr.Component?.GetComponentInParent<Component.IDamageable>();
		// Two of them in a line would soon have it out with each other
		if ( hit is RagePerson other && Spares?.Invoke( other.GameObject ) == true ) return;
		var player = tr.GameObject.IsValid() && tr.GameObject.Tags.Has( "player" );
		// Whoever sits in a car isn't safe from everything
		if ( hit is RageVehicle car && car.Aboard is { } driver && driver.IsValid() && Game.Random.Float() < 0.22f )
		{
			Foe.Hurt( driver.GameObject, Math.Min( spec.Damage, Most ) * Mercy, tr.HitPosition, person.GameObject );
			if ( Foe.IsPlayer( driver.GameObject ) ) LeadVoice.Current?.Bled( spec.Damage * Mercy );
			kit.Source.Sounds.Play( kit.Voice.Body, tr.HitPosition, 0.8f );
		}
		BaseCombatWeapon.ShootBullet( tr, (player ? Math.Min( spec.Damage, Most ) * Mercy : spec.Damage), spec.Force * 60, person.GameObject, person.GameObject, new TagSet { "bullet" } );
		if ( hit is RagePerson or RageAnimal || player )
		{
			effects.Burst( "blood_shot", tr.HitPosition, tr.Normal, spec.Pellets > 1 ? 0.4f : 0.8f );
			kit.Source.Sounds.Play( kit.Voice.Body, tr.HitPosition, spec.Pellets > 1 ? 0.5f : 1 );
			if ( player ) LeadVoice.Current?.Bled( spec.Damage * Mercy );
		}
		else
		{
			BaseCombatWeapon.ImpactEffect( tr );
			if ( Foe.Player( person.Scene ) is { } one && Passes( tr.StartPosition, tr.HitPosition, one.WorldPosition + Vector3.Up * 54 ) ) LeadVoice.Current?.Whistled();
		}
	}

	/// <summary>Whether a shot went close by somebody.</summary>
	static bool Passes( Vector3 from, Vector3 to, Vector3 who )
	{
		const float close = 44;
		var way = to - from;
		var along = Vector3.Dot( who - from, way.Normal );
		return along > 80 && along < way.Length + close && (from + way.Normal * along).Distance( who ) < close;
	}

	void Strike()
	{
		rest = Game.Random.Float( 0.25f, 0.9f );
		var spec = kit.Spec;
		var from = person.WorldPosition + Vector3.Up * 52;
		var way = At is { } at && (at - from).WithZ( 0 ) is { Length: > 1 } off ? off.Normal : Rotation.FromYaw( person.Yaw ).Forward;
		var tr = Trace( from, from + way * (spec is null ? 40 : 52), 9 );
		if ( !tr.Hit ) { kit.Source.Sounds.Play( kit.Voice.Swing, from + way * 20 ); return; }
		var damage = spec?.Damage ?? 14;
		var player = tr.GameObject.IsValid() && tr.GameObject.Tags.Has( "player" );
		BaseCombatWeapon.ShootBullet( tr, damage * (player ? 0.5f : 1), damage * 130, person.GameObject, person.GameObject, new TagSet { spec?.Kind == WeaponKind.Knife ? "slash" : "blunt" }, false );
		kit.Source.Sounds.Play( kit.Voice.Strike, tr.HitPosition );
		if ( player ) LeadVoice.Current?.Bled( damage );
	}

	// ---- How it looks

	void IArms.Pose( RageRig rig, List<Layer> legs )
	{
		play.Collect( upper );
		var up = play.Up;
		rig.Hold( up < 0.999f && play.InHand && kit is { Arms.Grip: { } grip, Spec: { } spec } && spec.Carry is Carry.Pistol or Carry.Nothing && (person.Source.Game != RageGame.Rdr1 || spec.Melee)
			? new Layer( grip.Clip, grip.From, 1, false, 0 ) : null );
		rig.Evaluate( legs, upper, up, play.WholeBody && !riding && person.Quick < 25 ? up : 0 );
	}

	void IArms.Point( RageRig rig, Transform root )
	{
		chest = rig.Spine.Length > 0 ? root.PointToWorld( rig.Bone( rig.Spine[^1] ).Position ) : root.Position + Vector3.Up * 50;
		var share = play.Steady * play.Steady * (3 - 2 * play.Steady);
		if ( !riding ) sights.Straighten( rig, play.Up * (1 - share), Time.Delta );
		if ( kit is not { Spec.Gun: true } || !play.InHand || rig.Hand < 0 || share < 0.01f ) { sights.Rest(); return; }
		if ( !play.Pointed || At is not { } at ) { sights.Relax( rig, share * play.Up ); return; }
		var there = root.PointToLocal( at );
		if ( there.WithZ( 0 ).Length < 70 ) there = there.WithZ( 0 ).Normal * 70 + Vector3.Up * there.z;
		sights.Point( rig, () =>
		{
			var gun = kit.In( rig.Bone( rig.Hand ) );
			return (gun.PointToWorld( kit.Muzzle.Position ), gun.Rotation * kit.Along);
		}, there, share, play.State is Gunplay.Doing.Firing, Time.Delta, riding );
	}

	void IArms.Carry( RageRig rig, Transform root )
	{
		if ( kit?.Model is null || !play.InHand || rig.Hand < 0 ) { hand.Hide(); return; }
		var gun = root.ToWorld( kit.In( rig.Bone( rig.Hand ) ) );
		hand.Show( kit, gun, play.Moving );
		muzzle = kit.End( gun );
	}

	void IArms.Stow() => Stow();
	bool IArms.Both => play.InHand && kit is { Spec.Carry: Carry.Long or Carry.Heavy };
	public void Stow()
	{
		if ( stowed ) return;
		stowed = true;
		play.Drop();
		hand.Hide();
	}
}
