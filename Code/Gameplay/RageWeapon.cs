using RageMounts.Core;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// One of the games' weapons as s&amp;box's own player has it. The base class does firing, reloading, ammunition and
/// picking up, and this adds what the game's own does: its sounds, and what's thrown, launched or swung instead of fired.
/// Whoever is played as from the RAGE page uses it with <see cref="RageArms"/> instead.
/// </summary>
[Title( "RAGE Weapon" ), Category( "RAGE" ), Icon( "sports_martial_arts" )]
public sealed class RageWeapon : BaseCombatWeapon
{
	/// <summary>How it looks lying on the ground. Hidden in someone's hands, where the held model takes over.</summary>
	[Property] public ModelRenderer Dropped { get; set; }
	/// <summary>The mount it's from, "gtaiv" or "rdr1", and what its game calls its model.</summary>
	[Property] public string Mount { get; set; }
	[Property] public string Named { get; set; }

	internal RageGameMount Source => Sandbox.Mounting.Directory.Get( Mount ) as RageGameMount;
	internal WeaponSpec Spec => Named is null ? null : Source?.Weapons.GetValueOrDefault( Named );
	WeaponVoice voice;
	bool asked;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( asked || !IsHeld || Spec is not { } spec || Source is not { IsMounted: true } source ) return;
		asked = true;
		_ = Listen();

		async Task Listen()
		{
			voice = await GameTask.RunInThreadAsync( () =>
			{
				RageEffects.Read( source, spec );
				var (script, things) = source.Sounds.Lists;
				return WeaponVoice.Of( spec, things, script.Has );
			} );
			await source.Sounds.Fetch( voice.All );
		}
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		// A short upward kick straight after each shot
		var kick = Math.Clamp( 1f - TimeSinceShoot * 8f, 0f, 1f );
		if ( kick > 0 ) view.Rotation *= Rotation.FromPitch( -0.6f * kick );
	}

	public override void PrimaryAttack()
	{
		if ( Spec is not { } spec || spec.Gun && spec.Kind != WeaponKind.Launcher ) { base.PrimaryAttack(); return; }
		if ( spec.Melee ) { Swing( spec ); return; }
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		TimeSinceShoot = 0;
		var ray = AimRay;
		var way = (ray.Forward + Vector3.Up * (spec.Missile?.Contains( "rocket" ) == true ? 0 : 0.12f)).Normal;
		_ = Send();

		async Task Send()
		{
			var name = spec.Missile is { } missile && RageGameMount.ModelPath( Source, missile ) is { } path ? path : RageGameMount.ModelPath( Source, spec.Model );
			var model = await Model.LoadAsync( name );
			if ( this.IsValid() ) RageMissile.Launch( Scene, Source, spec, voice ?? new(), model, ray.Position + ray.Forward * 24, way * spec.Speed * RageAxes.InchesPerMetre, Attacker, Attacker );
		}
		ShootEffects();
	}

	void Swing( WeaponSpec spec )
	{
		TimeSinceShoot = 0;
		var ray = AimRay;
		var tr = Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward * 70 ).Radius( 7 ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).UseHitboxes().Run();
		Source?.Sounds.Play( tr.Hit ? voice?.Strike ?? 0 : voice?.Swing ?? 0, ray.Position + ray.Forward * 30 );
		if ( tr.Hit ) ShootBullet( tr, spec.Damage, spec.Damage * 130, new TagSet { spec.Kind == WeaponKind.Knife ? "slash" : "blunt" }, false );
		ShootEffects( new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || voice is null || Spec is not { } spec || spec.Melee || Source is not { IsMounted: true } source ) return;
		var at = GetMuzzleTransform();
		source.Sounds.Play( spec.Thrown ? voice.Throw : voice.Shot, at.Position, 1, 16000 );
		source.Sounds.Play( voice.Echo, at.Position, 0.55f, 16000 );
		if ( spec.Thrown ) return;
		RageEffects.For( Scene, source ).Shot( spec, at );
		RageEffects.Frighten( Scene, at.Position, 45 );
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit && Spec is { Melee: false } spec && Source is { IsMounted: true } source )
		{
			var effects = RageEffects.For( Scene, source );
			if ( spec.Blast > 0 && spec.Gun ) { effects.Blast( shot.HitPosition, spec.Blast, 90 + spec.Damage, voice?.Burst ?? 0, Attacker, GameObject ); return; }
			if ( shot.HitObject.IsValid() && shot.HitObject.GetComponentInParent<IDamageable>() is RagePerson or RageAnimal )
			{
				effects.Burst( "blood_shot", shot.HitPosition, shot.Normal, spec.Pellets > 1 ? 0.4f : 1 );
				source.Sounds.Play( voice?.Body ?? 0, shot.HitPosition, spec.Pellets > 1 ? 0.5f : 1 );
				return;
			}
		}
		base.OnShootImpact( shot );
	}

	public override void DryFire()
	{
		base.DryFire();
		if ( voice is not null ) Source?.Sounds.Play( voice.Click, WorldPosition );
	}
}
