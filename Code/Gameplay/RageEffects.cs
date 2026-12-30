using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// What weapons leave in the air: flashes, smoke, blood and blasts, with their game's own pictures and sounds. There's one
/// of these for each game, for as long as anything's being fired.
/// </summary>
[Hide]
public sealed class RageEffects : Component
{
	internal RageGameMount Source { get; private set; }
	Particles particles;

	/// <summary>What each kind of thing looks like. The same for every one of them, so the particles can be used again.</summary>
	static readonly Dictionary<string, EffectLook> looks = [];
	internal static EffectLook Look( string name ) => looks.TryGetValue( name, out var known ) ? known : looks[name] = EffectLooks.For( name );

	internal static RageEffects For( Scene scene, RageGameMount source )
	{
		if ( scene.GetAllComponents<RageEffects>().FirstOrDefault( x => x.Source == source ) is { } known ) return known;
		var made = scene.CreateObject( true );
		made.Name = $"RAGE Effects ({source.Title})";
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var effects = made.AddComponent<RageEffects>();
		(effects.Source, effects.particles) = (source, new Particles( source, made ));
		return effects;
	}

	/// <summary>Everything a weapon could need, so nothing has to be read while it's being fired. Off the main thread.</summary>
	/// <param name="spec">Null for something that isn't a weapon but can blow up all the same.</param>
	internal static void Read( RageGameMount source, WeaponSpec spec )
	{
		foreach ( var name in new[] { spec is null ? "smoke" : Muzzle( spec ), "blood_shot", "blood_headshot", "exp_grenade", "fire", "impact", "smoke" } ) Particles.Read( source, EffectLooks.For( name ) );
	}

	static string Muzzle( WeaponSpec spec ) => $"{(spec.Game is RageGame.Rdr1 or RageGame.Rdr2 ? "muzzle_" : EffectLooks.Modern)}{(spec.Kind is WeaponKind.Pistol or WeaponKind.Smg ? "pistol" : spec.Kind == WeaponKind.Shotgun ? "shotgun" : "rifle")}";

	protected override void OnUpdate() => particles?.Update();

	/// <summary>A gun going off.</summary>
	/// <param name="muzzle">The end of its barrel, facing the way it points.</param>
	internal void Shot( WeaponSpec spec, Transform muzzle ) => particles.Burst( Look( Muzzle( spec ) ), muzzle, spec.Interval < 0.15f ? 0.5f : 1 );

	internal void Burst( string look, Vector3 at, Vector3 way, float share = 1 ) => particles.Burst( Look( look ), new Transform( at, Rotation.LookAt( way.Length < 0.01f ? Vector3.Up : way ) ), share );

	/// <summary>Blows up: throws things about, hurts whoever's near, and frightens whoever isn't.</summary>
	/// <param name="metres">How far it reaches.</param>
	internal void Blast( Vector3 at, float metres, float damage, uint sound, GameObject attacker, GameObject weapon, GameObject ignore = null )
	{
		// Whatever it hit is right behind it, and would otherwise be in the way of everything
		var middle = at + Vector3.Up * 6;
		particles.Burst( Look( "exp_grenade" ), new Transform( middle, Rotation.LookAt( Vector3.Up ) ), Math.Clamp( metres / 6, 0.35f, 1.3f ) );
		Source.Sounds.Play( sound, at, metres < 3 ? 0.7f : 1.1f, 20000 );
		if ( Networking.IsHost )
			RadiusDamage.ApplyDamage( new Sphere( middle, metres * RageAxes.InchesPerMetre ), new DamageInfo( damage, attacker, weapon ) { Origin = middle, Position = middle, Tags = new TagSet { "explosion" } }, 1, ignore );
		Frighten( Scene, at, 60 );
		var away = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition.Distance( at ) / RageAxes.InchesPerMetre : 100;
		if ( away < 40 ) RageController.Shake( (1 - away / 40) * Math.Min( 1, metres / 6 ) );
	}

	/// <summary>Has everyone who can hear it run.</summary>
	internal static void Frighten( Scene scene, Vector3 from, float metres )
	{
		foreach ( var person in scene.GetAllComponents<RagePerson>() ) if ( person.WorldPosition.Distance( from ) < metres * RageAxes.InchesPerMetre ) person.Scare( from );
		foreach ( var animal in scene.GetAllComponents<RageAnimal>() ) if ( animal.WorldPosition.Distance( from ) < metres * 0.6f * RageAxes.InchesPerMetre ) animal.Startle( from );
	}
}

/// <summary>A patch of ground that's on fire for a while, as a bottle of petrol leaves behind.</summary>
[Hide]
public sealed class RageFire : Rung6
{
	const float Lasts = 11, Metres = 2.3f;

	RageGameMount source;
	GameObject attacker;
	float age, owed, burnt;
	readonly List<(ParticleEffect Effect, EffectLayer Layer)> flames = [];
	PointLight light;

	internal static void Start( Scene scene, RageGameMount source, Vector3 at, GameObject attacker )
	{
		var made = scene.CreateObject( false );
		(made.Name, made.WorldPosition) = ("RAGE Fire", at);
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var fire = made.AddComponent<RageFire>();
		(fire.source, fire.attacker) = (source, attacker);
		made.Enabled = true;
	}

	protected override void OnStart()
	{
		var particles = new Particles( source, GameObject );
		foreach ( var layer in RageEffects.Look( "fire" ).Layers )
			foreach ( var cell in layer.Cells )
				if ( particles.Make( layer with { Size = (layer.Size.Start * 2.4f, layer.Size.End * 2.4f), Life = (layer.Life.Least * 1.5f, layer.Life.Most * 1.6f) }, cell ) is { } made ) flames.Add( (made, layer) );
		light = GameObject.AddComponent<PointLight>();
		(light.LightColor, light.Radius, light.Shadows) = (new Color( 1, 0.5f, 0.18f ) * 5, 300, false);
	}

	protected override void OnUpdate()
	{
		age += Time.Delta;
		if ( age > Lasts + 2 ) { GameObject.Destroy(); return; }
		var strong = Math.Clamp( Math.Min( age * 3, Lasts - age ), 0, 1 );
		if ( light.IsValid() ) light.LightColor = new Color( 1, 0.5f, 0.18f ) * (strong * Game.Random.Float( 3.5f, 5.5f ));
		owed += Time.Delta * strong * 46;
		for ( ; owed > 1 && flames.Count > 0; owed-- )
		{
			var (effect, layer) = flames[Game.Random.Int( 0, flames.Count - 1 )];
			var off = Vector2.Random * Metres * RageAxes.InchesPerMetre * Math.Min( 1, 0.3f + age * 2 );
			if ( effect.IsValid() ) Particles.Emit( effect, layer, new Transform( WorldPosition + new Vector3( off.x, off.y, 2 ), Rotation.LookAt( Vector3.Up ) ), 0 );
		}
		burnt += Time.Delta;
		if ( burnt < 0.5f || strong < 0.3f || !Networking.IsHost ) return;
		burnt = 0;
		RadiusDamage.ApplyDamage( new Sphere( WorldPosition + Vector3.Up * 20, Metres * RageAxes.InchesPerMetre ), new DamageInfo( 14, attacker, GameObject ) { Origin = WorldPosition, Position = WorldPosition, Tags = new TagSet { "burn", "fire" } }, 0, GameObject, false );
		RageEffects.Frighten( Scene, WorldPosition, 9 );
	}
}

/// <summary>Something that's been thrown or launched: a grenade, a bottle, a knife or a rocket.</summary>
[Hide]
public sealed class RageMissile : Rung4
{
	const float Gravity = 386;

	RageGameMount source;
	WeaponSpec spec;
	WeaponVoice voice;
	GameObject attacker;
	Vector3 velocity;
	Rigidbody body;
	float age, smoked;
	bool stuck;
	RageEffects effects;

	/// <param name="ignore">Whoever threw it, who it can't hit on its way out.</param>
	internal static void Launch( Scene scene, RageGameMount source, WeaponSpec spec, WeaponVoice voice, Model model, Vector3 at, Vector3 velocity, GameObject attacker, GameObject ignore )
	{
		var made = scene.CreateObject( false );
		(made.Name, made.WorldPosition, made.WorldRotation) = (spec.Title, at, Rotation.LookAt( velocity ));
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var missile = made.AddComponent<RageMissile>();
		(missile.source, missile.spec, missile.voice, missile.attacker, missile.velocity, missile.ignore) = (source, spec, voice, attacker, velocity, ignore);
		if ( model is { IsError: false } )
		{
			var figure = new GameObject( made, true, "Model" );
			// Both games build these standing up, and they fly nose first
			figure.LocalRotation = spec.Kind == WeaponKind.Launcher ? Rotation.FromYaw( 90 ) : Rotation.Identity;
			figure.AddComponent<ModelRenderer>().Model = model;
		}
		made.Enabled = true;
	}
	GameObject ignore;

	/// <summary>Whether it goes off when it touches something, instead of rolling about until it does.</summary>
	bool Touchy => spec.Kind is WeaponKind.Fire or WeaponKind.Launcher || spec.Fuse <= 0 && spec.Blast > 0;

	protected override void OnStart()
	{
		effects = RageEffects.For( Scene, source );
		if ( Touchy || spec.Kind == WeaponKind.Blade ) return;
		var ball = GameObject.AddComponent<SphereCollider>();
		ball.Radius = 2.2f;
		body = GameObject.AddComponent<Rigidbody>();
		(body.MassOverride, body.GravityScale, body.AngularDamping) = (0.6f, Gravity / 800, 1.5f);
		body.Velocity = velocity;
		body.AngularVelocity = Vector3.Random * 9;
	}

	protected override void OnFixedUpdate()
	{
		age += Time.Delta;
		if ( body.IsValid() )
		{
			// A sticky bomb stays on the first thing it touches
			if ( spec.Model.Contains( "sticky" ) && !stuck && age > 0.05f && Scene.Trace.Ray( WorldPosition, WorldPosition + body.Velocity * Time.Delta * 2 ).Radius( 3 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( ignore ).WithoutTags( "trigger", "player" ).Run() is { Hit: true } on )
			{
				stuck = true;
				body.Destroy();
				WorldPosition = on.EndPosition;
				if ( on.GameObject.IsValid() ) GameObject.SetParent( on.GameObject );
			}
			if ( spec.Fuse < 60 && age > spec.Fuse ) GoOff( WorldPosition );
			return;
		}
		if ( stuck )
		{
			if ( spec.Kind != WeaponKind.Blade && age > spec.Fuse || spec.Kind == WeaponKind.Blade && age > 25 ) { if ( spec.Blast > 0 ) GoOff( WorldPosition ); else GameObject.Destroy(); }
			return;
		}
		if ( age > 9 ) { GameObject.Destroy(); return; }

		var rocket = spec.Kind == WeaponKind.Launcher && spec.Missile?.Contains( "rocket" ) == true;
		if ( rocket ) velocity = velocity.Normal * Math.Min( velocity.Length + 3600 * Time.Delta, 3400 );
		else velocity += Vector3.Down * (spec.Kind == WeaponKind.Blade ? Gravity * 0.35f : Gravity) * Time.Delta;
		var next = WorldPosition + velocity * Time.Delta;
		var tr = Scene.Trace.Ray( WorldPosition, next ).Radius( rocket ? 2 : 1.4f ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( ignore ).WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();
		if ( tr.Hit ) { Land( tr ); return; }
		WorldPosition = next;
		WorldRotation = spec.Kind is WeaponKind.Blade or WeaponKind.Fire ? Rotation.LookAt( velocity ) * Rotation.FromPitch( age * 900 ) : Rotation.LookAt( velocity );
		smoked += Time.Delta;
		if ( !rocket || smoked < 0.02f ) return;
		smoked = 0;
		effects.Burst( "smoke", WorldPosition - velocity.Normal * 10, -velocity, 0.25f );
	}

	void Land( SceneTraceResult tr )
	{
		if ( spec.Kind != WeaponKind.Blade ) { GoOff( tr.EndPosition + tr.Normal * 2 ); return; }
		if ( tr.Component?.GetComponentInParent<IDamageable>() is Component )
		{
			BaseCombatWeapon.ShootBullet( tr, spec.Damage, spec.Force * 40, attacker, GameObject, new TagSet { "bullet", "slash" } );
			effects.Burst( "blood_shot", tr.HitPosition, tr.Normal );
			source.Sounds.Play( voice.Strike, tr.HitPosition );
			GameObject.Destroy();
			return;
		}
		(stuck, age) = (true, 0);
		WorldPosition = tr.EndPosition;
		WorldRotation = Rotation.LookAt( velocity );
		BaseCombatWeapon.ImpactEffect( tr );
		if ( tr.GameObject.IsValid() ) GameObject.SetParent( tr.GameObject );
	}

	void GoOff( Vector3 at )
	{
		if ( !Enabled ) return;
		Enabled = false;
		if ( spec.Kind == WeaponKind.Fire )
		{
			source.Sounds.Play( voice.Burst, at, 1, 5000 );
			effects.Burst( "fire", at, Vector3.Up, 0.6f );
			var tr = Scene.Trace.Ray( at + Vector3.Up * 4, at + Vector3.Down * 120 ).WithoutTags( "trigger", "player", "ragefolk" ).Run();
			RageFire.Start( Scene, source, tr.Hit ? tr.HitPosition : at, attacker );
		}
		else effects.Blast( at, spec.Blast, spec.Blast > 5 ? 190 : 110, voice.Burst, attacker, GameObject, GameObject );
		GameObject.Destroy();
	}

	/// <summary>Sets off everything somebody has stuck to things. Does nothing if there isn't any.</summary>
	internal static bool SetOff( Scene scene, GameObject whose )
	{
		var all = scene.GetAllComponents<RageMissile>().Where( x => x.attacker == whose && x.spec.Fuse >= 60 ).ToArray();
		foreach ( var each in all ) each.GoOff( each.WorldPosition );
		return all.Length > 0;
	}
}
