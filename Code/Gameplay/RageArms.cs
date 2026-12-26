using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;
using Stroke = RageMounts.Core.Animation.Stroke;

namespace RageMounts.Gameplay;

/// <summary>A weapon somebody has, and what's in it.</summary>
internal sealed class Arm
{
	public string Mount, Name;
	public int Loaded, Spare;
	/// <summary>The one in s&amp;box's inventory it is, or null if it was only given to the character.</summary>
	public RageWeapon Item;
	/// <summary>Everything needed to use it, once that's been read.</summary>
	public Kit Kit;

	public RageGameMount Source => Sandbox.Mounting.Directory.Get( Mount ) as RageGameMount;
	public WeaponSpec Spec => Source?.Weapons.GetValueOrDefault( Name );
}

/// <summary>A weapon's model, and how one character uses it.</summary>
internal sealed class Kit
{
	public WeaponSpec Spec;
	public RageGameMount Source;
	public Model Model, Missile;
	public RageRig Rig;
	public ArmSet Arms;
	public MoveSet Moves;
	public WeaponVoice Voice;
	/// <summary>Where the hand that fires it goes on the model, the end of its barrel, and where it hangs by.</summary>
	public Transform Grip = Transform.Zero, Muzzle = Transform.Zero;
	public Transform? Holster;
	/// <summary>Which way the barrel points on the model.</summary>
	public Vector3 Along;
}

/// <summary>
/// The weapons of the character being played. It turns keys into what <see cref="Gunplay"/> should do, and does what that
/// says happens: shots, blows and explosions. The guns are the games' own models in the character's own hands.
/// </summary>
internal sealed partial class RageArms : IArms
{
	readonly RagePawn pawn;
	readonly PlayerController player;
	readonly RageGameMount body;
	readonly Gunplay play = new();
	readonly List<Layer> upper = [];
	readonly List<Happening> happenings = [];
	readonly List<(float At, uint Sound, RageGameMount Source, Vector3 Place, float Volume)> later = [];

	Arm held, wanted;
	Kit fists;
	/// <summary>What's in their hand, and what's hanging from them.</summary>
	readonly Figure hand, hip, back;
	Arm atHip, onBack;
	float flinch, frightened, named, zoom = 1, waited, hitMark;
	bool stowed, swapping;
	/// <summary>Where the middle of the screen is pointing at, and what that's on.</summary>
	Vector3 target;
	bool onSomebody;
	Transform muzzle = Transform.Zero;
	/// <summary>What they're riding, for its view and which way it faces, and where their chest is while they do.</summary>
	(ChaseCamera View, float Yaw)? riding;
	Vector3 chest;

	/// <summary>Which way they look.</summary>
	Rotation Ahead => riding is { } on ? Rotation.From( on.View.Pitch, on.View.Yaw, 0 ) : player.EyeAngles.ToRotation();
	Vector3 Chest => riding is null ? pawn.WorldPosition + Vector3.Up * (pawn.Height - 16) : chest;

	/// <summary>One gun, drawn wherever it's put.</summary>
	sealed class Figure( RagePawn pawn, string name )
	{
		SkinnedModelRenderer renderer;
		RageRig rig;

		public void Show( Kit kit, Transform at, (RageClip Clip, float Time)? moving = null )
		{
			if ( kit?.Model is null ) { Hide(); return; }
			if ( !renderer.IsValid() )
			{
				var made = new GameObject( pawn.GameObject, true, name );
				made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				renderer = made.AddComponent<SkinnedModelRenderer>( false );
				renderer.UseAnimGraph = false;
			}
			if ( renderer.Model != kit.Model ) (renderer.Model, rig) = (kit.Model, kit.Rig);
			renderer.WorldTransform = at;
			renderer.Enabled = true;
			if ( rig is null ) return;
			// Hammers, cylinders and levers. A gun at rest stands as it was made.
			rig.Evaluate( moving?.Clip, moving?.Time ?? 0 );
			rig.Apply( renderer, at );
		}

		public void Hide() { if ( renderer.IsValid() ) renderer.Enabled = false; }
		public bool Seen { set { if ( renderer.IsValid() ) renderer.RenderOptions.Game = value; } }
	}

	/// <summary>What everyone has been given, kept while the game runs, whoever they play as.</summary>
	static readonly List<Arm> given = [];
	readonly List<Arm> owned = [];
	readonly HashSet<string> reading = [];

	public RageArms( RagePawn pawn, PlayerController player, RageGameMount body )
	{
		(this.pawn, this.player, this.body) = (pawn, player, body);
		(hand, hip, back) = (new( pawn, "Weapon" ), new( pawn, "Holster" ), new( pawn, "Sling" ));
		foreach ( var arm in given ) arm.Kit = null;
		_ = Bare();
	}

	async Task Bare()
	{
		var rig = pawn.Actor.Rig;
		var arms = await GameTask.RunInThreadAsync( () => body.ArmsOf( rig, null ) );
		var voice = await GameTask.RunInThreadAsync( () => Voice( body, null ) );
		await body.Sounds.Fetch( voice.All );
		if ( !pawn.IsValid() ) return;
		fists = new Kit { Source = body, Arms = arms, Voice = voice };
		if ( held is null ) play.Take( null, arms, 0, 0 );
	}

	static WeaponVoice Voice( RageGameMount source, WeaponSpec spec )
	{
		var (script, things) = source.Sounds.Lists;
		return spec is null && source.Game == RageGame.Rdr1 ? WeaponVoice.Fists( things ) : WeaponVoice.Of( spec, things, script.Has );
	}

	// ---- What they have

	/// <summary>Gives the character a weapon with all the ammunition it can take, or fills up the one they have.</summary>
	internal static Arm Give( RageGameMount source, WeaponSpec spec )
	{
		var arm = given.FirstOrDefault( x => x.Mount == source.Ident && x.Name == spec.Model );
		if ( arm is null ) given.Add( arm = new Arm { Mount = source.Ident, Name = spec.Model } );
		(arm.Loaded, arm.Spare) = (spec.Clip, spec.Most);
		return arm;
	}
	internal static void TakeAll() => given.Clear();

	/// <summary>Has them draw something, if they have it.</summary>
	internal void Choose( Arm arm ) { wanted = arm; swapping = true; }

	void Gather()
	{
		var before = owned.Count;
		owned.RemoveAll( x => x.Item is not null ? !x.Item.IsValid() || !Holds( x.Item ) : !given.Contains( x ) );
		foreach ( var arm in given ) if ( !owned.Contains( arm ) ) owned.Add( arm );
		foreach ( var item in player.GetComponent<BaseInventoryComponent>()?.Items.OfType<RageWeapon>() ?? [] )
		{
			if ( owned.Any( x => x.Item == item ) || item.Spec is not { } spec ) continue;
			var arm = new Arm { Mount = item.Mount, Name = item.Named, Item = item, Loaded = item.Clip1 > 0 ? item.Clip1 : spec.Clip, Spare = spec.Most };
			owned.Add( arm );
			// Whatever they've just picked up goes in their hands, as in both games
			if ( !swapping && waited > 1 ) Choose( arm );
		}
		if ( owned.Count != before ) owned.Sort( ( a, b ) => (a.Spec?.Slot ?? 9).CompareTo( b.Spec?.Slot ?? 9 ) );
		if ( held is not null && !owned.Contains( held ) ) { held = null; play.Take( null, fists?.Arms, 0, 0 ); Walk( null ); }
		if ( wanted is not null && !owned.Contains( wanted ) ) wanted = null;
		bool Holds( BaseInventoryItem item ) => player.GetComponent<BaseInventoryComponent>()?.Items.Contains( item ) == true;
	}

	/// <summary>Reads everything about a weapon, on other threads.</summary>
	async Task Read( Arm arm )
	{
		var key = $"{arm.Mount}/{arm.Name}";
		if ( !reading.Add( key ) ) return;
		try
		{
			if ( await Sandbox.Mounting.Directory.Mount( arm.Mount ) is not RageGameMount { IsMounted: true } source || !await source.PrepareAsync() || source.Weapons.GetValueOrDefault( arm.Name ) is not { } spec ) return;
			var model = await Model.LoadAsync( RageGameMount.ModelPath( source, arm.Name ) );
			if ( !pawn.IsValid() || model is not { IsError: false } ) return;
			var (rig, name) = (pawn.Actor.Rig, System.IO.Path.GetFileNameWithoutExtension( pawn.Renderer.Model.Name ));
			var kit = new Kit { Spec = spec, Source = source, Model = model, Rig = RageRig.For( model ) };
			var cues = await GameTask.RunInThreadAsync( () =>
			{
				kit.Arms = body.ArmsOf( rig, spec );
				kit.Moves = body.MovesOf( name, rig, spec.Carry );
				kit.Voice = Voice( source, spec );
				RageEffects.Read( source, spec );
				return CuesOf( kit.Arms ).ToArray();
			} );
			await source.Sounds.Fetch( kit.Voice.All );
			await body.Sounds.Fetch( cues );
			if ( spec.Missile is { } missile && RageGameMount.ModelPath( source, missile ) is { } path ) kit.Missile = await Model.LoadAsync( path );
			Fit( kit );
			arm.Kit = kit;
			source.SayOnce( $"{spec.Title}: {spec.Damage:0.#} damage{(spec.Pellets > 1 ? $" from each of {spec.Pellets}" : "")}, {60 / spec.Interval:0} a minute, {spec.Clip} loaded, {spec.Range:0} m. {(kit.Arms is { Works: true } ? "" : "Its animations weren't found. ")}{(kit.Voice.Shot != 0 && !source.Sounds.Has( kit.Voice.Shot ) ? "Its sound wasn't found." : "")}" );
		}
		finally { reading.Remove( key ); }
	}

	/// <summary>Every sound in what they do with it. GTA IV's animations only have those roughly, so they're looked up.</summary>
	IEnumerable<uint> CuesOf( ArmSet set )
	{
		var script = body.Sounds.Lists.Script;
		foreach ( var stroke in new[] { set, set?.Low }.OfType<ArmSet>().SelectMany( x => new[] { x.Raise, x.Fire, x.Lower, x.HipFire, x.Dry, x.Before, x.Load, x.After, x.Draw, x.Holster, x.Throw, x.Toss, x.Light }.Concat( x.Strikes ) ).OfType<Stroke>() )
			foreach ( var cue in stroke.Cues ) if ( Sound( cue ) is var sound and not 0 ) yield return sound;
		uint Sound( Cue cue ) => cue.Sound == 0 ? 0 : body.Game == RageGame.GtaIv ? script.Near( cue.Sound ) : WeaponVoice.Heard( cue );
	}

	/// <summary>Works out how it's held. Someone from one game can hold a gun of the other's, whose grip is marked another way round.</summary>
	void Fit( Kit kit )
	{
		var gta = kit.Source.Game == RageGame.GtaIv;
		var marks = kit.Rig?.Marks ?? new Dictionary<string, Transform>();
		kit.Along = gta ? Vector3.Right : Vector3.Forward;
		var bounds = kit.Model.Bounds;
		kit.Muzzle = marks.TryGetValue( "muzzle", out var end ) ? end : new Transform( gta ? new Vector3( 0, bounds.Mins.y, bounds.Center.z ) : new Vector3( bounds.Maxs.x, 0, bounds.Center.z ) );
		kit.Grip = marks.TryGetValue( "grip", out var grip ) ? grip : Transform.Zero;
		if ( marks.TryGetValue( "holster", out var hangs ) ) kit.Holster = hangs;
		if ( kit.Source.Game == body.Game ) return;
		// How a hand is turned around a grip in the game they're from, with the barrel ahead of them. That's the same for
		// all of a game's pistols, and for all of its long guns.
		var usual = (body.Game, kit.Spec.Long || kit.Spec.Kind == WeaponKind.Launcher) switch
		{
			(RageGame.GtaIv, false) => new Rotation( -0.0925f, 0.0679f, 0.701f, 0.7038f ),
			(RageGame.GtaIv, true) => new Rotation( -0.0817f, 0.0246f, 0.7019f, 0.7071f ),
			(_, false) => new Rotation( 0, -0.6428f, 0, 0.766f ),
			_ => new Rotation( 0.0984f, -0.5314f, -0.0761f, 0.8379f )
		};
		kit.Grip = new Transform( kit.Grip.Position, Rotation.FromYaw( gta ? -90 : 0 ) * usual );
		kit.Holster = null;
	}

	// ---- Every frame

	/// <summary>Whether they're aiming, or keeping their gun up after firing it.</summary>
	public bool Pointing => play.Squared && !stowed;
	/// <summary>Whether they're looking down a scope.</summary>
	public bool Scoped => riding is null && held?.Spec is { Kind: WeaponKind.Sniper } && play.State is Gunplay.Doing.Aiming or Gunplay.Doing.Firing && aiming && play.Steady > 0.95f && !stowed;
	/// <summary>How much of what's there a scope shows.</summary>
	public float ScopeFov => 34 / zoom;
	/// <summary>Whether there's a gun in their hands that has to be pointed to be of use.</summary>
	public bool CanAim => held?.Spec is { Melee: false } && play.InHand;
	public bool Armed => held is not null && play.InHand;
	bool aiming, focused;
	float focus = 1;

	/// <summary>Whether everything else is slowed down, which only Red Dead's people can do.</summary>
	public bool Focused => focused;

	/// <param name="control">Whether the keys are theirs, and not some menu's.</param>
	/// <param name="busy">Whether they're off their feet.</param>
	/// <param name="on">What they're riding, if they are.</param>
	public void Update( bool control, bool busy, (ChaseCamera View, float Yaw)? on = null )
	{
		stowed = false;
		riding = on;
		// The rest of the world can be slowed down, and they aren't
		var delta = focused ? RealTime.SmoothDelta : Time.Delta;
		waited += delta;
		named -= delta;
		hitMark -= delta;
		frightened -= delta;
		flinch = flinch.LerpTo( 0, Math.Min( 1, delta * 9 ) );
		Gather();
		foreach ( var arm in owned.Where( x => x.Kit is null && (x == wanted || x == held || waited > 2 && Hangs( x )) ).ToArray() ) _ = Read( arm );
		Look();

		aiming = control && Input.Down( "attack2" );
		if ( control ) Select();
		Swap();
		Focus( control, delta );
		var order = new Order( aiming, control && Input.Down( "attack1" ), control && Input.Pressed( "attack1" ), control && Input.Pressed( "reload" ), on is null && pawn.Motion.Crouched, busy, on is { } mount ? Degrees.Wrap( mount.View.Yaw - mount.Yaw ) : null );
		// What's stuck to things goes off when they aim with nothing in hand to throw, as in the game
		if ( order.Reload && held?.Spec is { Fuse: >= 60 } && RageMissile.SetOff( pawn.Scene, player.GameObject ) ) order = order with { Reload = false };
		happenings.Clear();
		play.Advance( delta, order, happenings );
		foreach ( var happening in happenings ) Do( happening );
		if ( held is not null ) (held.Loaded, held.Spare) = (play.Loaded, play.Spare);
		for ( var i = later.Count - 1; i >= 0; i-- )
			if ( later[i].At <= Time.Now ) { var (_, sound, source, place, volume) = later[i]; source.Sounds.Play( sound, place, volume ); later.RemoveAt( i ); }
	}

	/// <summary>Picks a weapon with the wheel or a number, as both games do.</summary>
	void Select()
	{
		var turn = Input.MouseWheel.y;
		if ( Input.Pressed( "SlotNext" ) ) turn = -1;
		if ( Input.Pressed( "SlotPrev" ) ) turn = 1;
		if ( turn != 0 && Scoped ) zoom = Math.Clamp( zoom * (turn > 0 ? 1.35f : 1 / 1.35f), 1, 7 );
		else if ( turn != 0 && owned.Count > 0 )
		{
			// Bare hands are one of them
			var now = owned.IndexOf( swapping ? wanted : held ) + 1;
			var next = (now + (turn > 0 ? -1 : 1) + owned.Count + 1) % (owned.Count + 1);
			Choose( next == 0 ? null : owned[next - 1] );
			named = 2.2f;
		}
		for ( var key = 1; key <= 9; key++ )
		{
			if ( !Input.Pressed( $"Slot{key}" ) ) continue;
			var here = owned.Where( x => x.Spec?.Slot == key ).ToArray();
			if ( here.Length == 0 ) continue;
			var now = swapping ? wanted : held;
			Choose( here[(Array.IndexOf( here, now ) + 1) % here.Length] );
			named = 2.2f;
		}
		if ( Input.Pressed( "Slot0" ) || Input.Keyboard.Pressed( "H" ) ) { Choose( held is null && !swapping ? last : null ); named = 2.2f; }
	}
	Arm last;

	/// <summary>Puts one away and takes out the next, which has to have been read by then.</summary>
	void Swap()
	{
		if ( !swapping || play.State is Gunplay.Doing.Throwing or Gunplay.Doing.Striking ) return;
		if ( wanted == held ) { swapping = false; return; }
		if ( held is not null && !play.PutAway( happeningsOnSwap ) ) return;
		foreach ( var happening in happeningsOnSwap ) Do( happening );
		happeningsOnSwap.Clear();
		if ( held is not null ) { last = held; held = null; play.Take( null, fists?.Arms, 0, 0 ); Walk( null ); }
		if ( wanted is null ) { swapping = false; return; }
		if ( wanted.Kit is not { } kit ) return;
		(held, swapping, zoom, named) = (wanted, false, 1, 2.2f);
		play.Take( kit.Spec, kit.Arms, held.Loaded, held.Spare );
		Walk( kit.Moves );
	}
	readonly List<Happening> happeningsOnSwap = [];

	void Walk( MoveSet moves ) => pawn.Motion.Change( moves ?? pawn.Actor.Rig.Moves );

	/// <summary>Dead Eye. Only the player at this PC may slow a game down, and only while nobody else is in it.</summary>
	void Focus( bool control, float delta )
	{
		var can = body.Game == RageGame.Rdr1 && Pointing && aiming && held?.Spec is { Gun: true } && focus > 0;
		if ( control && can && (Input.Keyboard.Pressed( "CAPSLOCK" ) || Input.Keyboard.Pressed( "MOUSE3" )) ) focused = !focused;
		if ( !can ) focused = false;
		focus = Math.Clamp( focus + delta * (focused ? -1 / 8f : 1 / 20f), 0, 1 );
		Slow( focused );
	}
	bool slowed;
	void Slow( bool on )
	{
		if ( slowed == on || Networking.IsActive && Connection.All.Count > 1 ) return;
		slowed = on;
		pawn.Scene.TimeScale = on ? 0.28f : 1;
	}

	/// <summary>What the middle of the screen is on.</summary>
	void Look()
	{
		if ( pawn.Scene.Camera is not { } camera || !camera.IsValid() ) return;
		var (from, way) = (camera.WorldPosition, Ahead.Forward);
		// Nothing between them and the camera is in the way
		var skip = Math.Max( 0, Vector3.Dot( pawn.WorldPosition + Vector3.Up * 50 - from, way ) ) + 14;
		var tr = Trace( from + way * skip, from + way * 14000, 0 );
		target = tr.EndPosition;
		onSomebody = tr.Hit && tr.Component?.GetComponentInParent<Component.IDamageable>() is { } alive && (alive is RagePerson { Dead: false } or RageAnimal || tr.GameObject.IsValid() && (tr.GameObject.Tags.Has( "player" ) || tr.GameObject.Tags.Has( "npc" )));
		if ( onSomebody && aiming && held?.Spec is { Gun: true } && tr.Component.GetComponentInParent<RagePerson>() is { } person && tr.EndPosition.Distance( pawn.WorldPosition ) < 1100 ) person.Menace( pawn.WorldPosition, Time.Delta );
	}

	SceneTraceResult Trace( Vector3 from, Vector3 to, float radius ) =>
		pawn.Scene.Trace.Ray( from, to ).Radius( radius ).IgnoreGameObjectHierarchy( pawn.GameObject ).IgnoreGameObjectHierarchy( player.GameObject.Root ).WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();

	// ---- What happens

	void Do( Happening happening )
	{
		var kit = held?.Kit ?? fists;
		if ( kit is null ) return;
		var place = pawn.WorldPosition + Vector3.Up * 48;
		switch ( happening.What )
		{
			case Happens.Shot: Shoot( kit ); break;
			case Happens.Click: kit.Source.Sounds.Play( kit.Voice.Click, place ); break;
			case Happens.Heard: body.Sounds.Play( body.Game == RageGame.GtaIv ? body.Sounds.Lists.Script.Near( happening.Sound.Sound ) : WeaponVoice.Heard( happening.Sound ), place, 0.9f ); break;
			// GTA IV's animations have this in them already
			case Happens.Shown when body.Game == RageGame.Rdr1 && !Heard( kit.Arms.Draw, "DRAW" ): kit.Source.Sounds.Play( kit.Voice.Draw, place ); break;
			case Happens.Hidden when body.Game == RageGame.Rdr1 && !kit.Spec.Thrown && !Heard( kit.Arms.Holster, "HOLSTER" ): kit.Source.Sounds.Play( kit.Voice.Away, place ); break;
			case Happens.Lit: kit.Source.Sounds.Play( kit.Voice.Light, place ); break;
			case Happens.Thrown: Throw( kit, happening.Far ); break;
			case Happens.Hit: Strike( kit ); break;
		}
	}

	/// <summary>Whether an animation has a sound like that in it already. Some only say that there should be one.</summary>
	bool Heard( Stroke stroke, string word ) => stroke?.Cues.Any( x => x.Name?.Contains( word ) == true && body.Sounds.Has( WeaponVoice.Heard( x ) ) ) == true;

	void Shoot( Kit kit )
	{
		var (spec, scene) = (kit.Spec, pawn.Scene);
		var effects = RageEffects.For( scene, kit.Source );
		var chest = Chest;
		var end = muzzle.Position;
		// A barrel that's poking through a wall shoots the wall
		var blocked = Trace( chest, end, 0.5f );
		var from = blocked.Hit ? chest : end;
		var way = (target - from).Normal;
		if ( Vector3.Dot( way, Ahead.Forward ) < 0.3f ) way = Ahead.Forward;
		effects.Shot( spec, new Transform( end, Rotation.LookAt( way ) ) );
		kit.Source.Sounds.Play( kit.Voice.Shot, end, 1, 16000 );
		kit.Source.Sounds.Play( kit.Voice.Echo, end, 0.55f, 16000 );
		if ( kit.Voice.Shell != 0 ) later.Add( (Time.Now + 0.42f, kit.Voice.Shell, kit.Source, pawn.WorldPosition, 0.5f) );
		var kick = spec.Kind switch { WeaponKind.Shotgun => 2.2f, WeaponKind.Sniper => 2.4f, WeaponKind.Launcher => 1.6f, WeaponKind.Rifle => spec.Interval < 0.2f ? 0.55f : 1.6f, WeaponKind.Smg => 0.4f, _ => 0.9f };
		flinch += kick * 1.6f;
		// The view goes up with it, a little to either side, and it's up to them to bring it down
		if ( riding is { } on ) on.View.Nudge( Game.Random.Float( -0.16f, 0.16f ) * kick, -kick * 0.34f );
		else player.EyeAngles = player.EyeAngles with { pitch = Math.Clamp( player.EyeAngles.pitch - kick * 0.34f, -88, 88 ), yaw = player.EyeAngles.yaw + Game.Random.Float( -0.16f, 0.16f ) * kick };
		if ( frightened <= 0 ) { frightened = 0.6f; RageEffects.Frighten( scene, pawn.WorldPosition, 45 ); }

		if ( spec.Kind == WeaponKind.Launcher )
		{
			var rocket = spec.Missile?.Contains( "rocket" ) == true;
			RageMissile.Launch( scene, kit.Source, spec, kit.Voice, kit.Missile, from + way * 6, (way + (rocket ? 0 : Vector3.Up * 0.05f)) * spec.Speed * RageAxes.InchesPerMetre, player.GameObject, pawn.GameObject );
			return;
		}
		// Standing still and taking aim is worth it
		var spread = spec.Spread * (aiming ? 1 : 2.2f) * (pawn.Motion.Crouched ? 0.75f : 1) * (1 + Math.Min( 1.5f, pawn.Velocity.Length / 130 )) * (focused ? 0.2f : 1);
		if ( spec.Pellets > 1 ) spread = Math.Max( spread, spec.Spread );
		for ( var i = 0; i < spec.Pellets; i++ )
		{
			var tr = Trace( from, from + way.WithAimCone( spread, spread ) * spec.Range * RageAxes.InchesPerMetre, spec.Pellets > 1 ? 0.6f : 0.2f );
			if ( tr.Hit ) Land( kit, tr, effects );
		}
	}

	void Land( Kit kit, SceneTraceResult tr, RageEffects effects )
	{
		var spec = kit.Spec;
		var weapon = held?.Item.IsValid() == true ? held.Item.GameObject : pawn.GameObject;
		var alive = tr.Component?.GetComponentInParent<Component.IDamageable>();
		if ( spec.Blast > 0 ) { effects.Blast( tr.HitPosition, spec.Blast, 90 + spec.Damage, kit.Voice.Burst, player.GameObject, weapon ); return; }
		BaseCombatWeapon.ShootBullet( tr, spec.Damage, spec.Force * 60, player.GameObject, weapon, new TagSet { "bullet" } );
		if ( alive is RagePerson or RageAnimal )
		{
			var head = alive is RagePerson person && person.IsHead( tr.HitPosition );
			effects.Burst( head ? "blood_headshot" : "blood_shot", tr.HitPosition, tr.Normal, spec.Pellets > 1 ? 0.4f : 1 );
			kit.Source.Sounds.Play( head ? kit.Voice.Head : kit.Voice.Body, tr.HitPosition, spec.Pellets > 1 ? 0.5f : 1 );
			hitMark = 0.16f;
		}
		else BaseCombatWeapon.ImpactEffect( tr );
	}

	void Throw( Kit kit, bool far )
	{
		var spec = kit.Spec;
		var from = muzzle.Position;
		if ( Trace( Chest, from, 1 ).Hit || from.Distance( Chest ) > 90 ) from = Chest + Vector3.Up * 6;
		kit.Source.Sounds.Play( kit.Voice.Throw, from );
		var speed = spec.Speed * RageAxes.InchesPerMetre * (far ? 1 : 0.5f);
		var way = (target - from).Normal;
		var away = target.Distance( from );
		if ( !far ) way = riding is null ? pawn.Facing.Forward : Ahead.Forward.WithZ( 0 ).Normal;
		// Aimed over what it'll drop by on the way there, if it can get that far
		var drop = spec.Kind == WeaponKind.Blade ? 0.35f : 1;
		var up = Math.Clamp( 386 * drop * Math.Min( away, speed * 1.6f ) / (2 * speed * speed), 0.02f, 0.7f );
		RageMissile.Launch( pawn.Scene, kit.Source, spec, kit.Voice, kit.Model, from, (way + Vector3.Up * up).Normal * speed + pawn.Velocity * 0.5f, player.GameObject, pawn.GameObject );
	}

	void Strike( Kit kit )
	{
		var spec = kit.Spec;
		var way = riding is null ? pawn.Facing.Forward : Ahead.Forward;
		var from = riding is null ? pawn.WorldPosition + Vector3.Up * (pawn.Height * 0.72f) : Chest;
		var reach = riding is not null ? 62 : spec is null ? 34 : spec.Kind == WeaponKind.Knife ? 40 : 52;
		var tr = Trace( from, from + way * reach, 9 );
		if ( !tr.Hit ) { kit.Source.Sounds.Play( kit.Voice.Swing, from + way * 20 ); return; }
		var damage = spec?.Damage ?? 14;
		BaseCombatWeapon.ShootBullet( tr, damage, damage * 130, player.GameObject, held?.Item.IsValid() == true ? held.Item.GameObject : pawn.GameObject, new TagSet { spec?.Kind == WeaponKind.Knife ? "slash" : "blunt" }, false );
		kit.Source.Sounds.Play( kit.Voice.Strike, tr.HitPosition );
		if ( tr.Component?.GetComponentInParent<Component.IDamageable>() is RagePerson or RageAnimal )
		{
			hitMark = 0.16f;
			if ( spec?.Kind == WeaponKind.Knife ) RageEffects.For( pawn.Scene, kit.Source ).Burst( "blood_shot", tr.HitPosition, tr.Normal, 0.6f );
		}
	}

	// ---- How it looks

	void IArms.Pose( RageRig rig, List<Layer> legs )
	{
		play.Collect( upper );
		var up = play.Up;
		// Only their fingers know there's something in their hand, when the rest of them walks as usual
		if ( up < 0.999f && play.InHand && held?.Kit is { Arms.Grip: { } grip } kit && kit.Spec.Carry is Carry.Pistol or Carry.Nothing or Carry.Thrown && (body.Game == RageGame.GtaIv || kit.Spec.Melee) )
			rig.Hold( new Layer( grip.Clip, grip.From, 1, false, 0 ) );
		else rig.Hold( null );
		// Blows are struck with all of them, unless their legs are busy
		rig.Evaluate( legs, upper, up, play.WholeBody && riding is null && pawn.Velocity.Length < 25 && pawn.Motion.State is Locomotion.Doing.Standing or Locomotion.Doing.Aiming ? up : 0 );
	}

	void IArms.Point( RageRig rig, Transform root )
	{
		if ( riding is not null && rig.Spine.Length > 0 ) chest = root.PointToWorld( rig.Bone( rig.Spine[^1] ).Position );
		var share = play.Steady * play.Steady * (3 - 2 * play.Steady);
		if ( held?.Kit is not { } kit || !play.InHand || kit.Spec.Thrown || rig.Hand < 0 || share < 0.01f ) return;
		if ( !play.Pointed ) { sights.Relax( rig, share * play.Up ); return; }
		var there = root.PointToLocal( target );
		// Something right in front of them can't be pointed at with a rifle
		if ( there.WithZ( 0 ).Length < 70 ) there = root.PointToLocal( Chest + Ahead.Forward * 400 );
		sights.Point( rig, () =>
		{
			var gun = rig.Bone( rig.Hand ).ToWorld( Inverse( kit.Grip ) );
			return (gun.PointToWorld( kit.Muzzle.Position ), gun.Rotation * kit.Along);
		}, there, share, play.State is Gunplay.Doing.Firing, Time.Delta );
	}
	readonly Sights sights = new();

	void IArms.Carry( RageRig rig, Transform root )
	{
		var kit = held?.Kit;
		if ( kit is not null && play.InHand && rig.Hand >= 0 )
		{
			var gun = root.ToWorld( rig.Bone( rig.Hand ).ToWorld( Inverse( kit.Grip ) ) );
			hand.Show( kit, gun, play.Moving );
			muzzle = new Transform( gun.PointToWorld( kit.Muzzle.Position ), Rotation.LookAt( gun.Rotation * kit.Along ) );
		}
		else
		{
			hand.Hide();
			muzzle = rig.Hand < 0 ? root : root.ToWorld( rig.Bone( rig.Hand ) );
		}
		// Red Dead's people wear their guns
		Hang( hip, atHip, "pistol" );
		Hang( back, onBack, "rifle" );
		void Hang( Figure on, Arm arm, string bone )
		{
			var at = rig.Skeleton.IndexOfName( bone );
			if ( arm?.Kit is not { Holster: { } hangs } kit || at < 0 || arm == held && play.InHand || !owned.Contains( arm ) ) { on.Hide(); return; }
			on.Show( kit, root.ToWorld( rig.Bone( at ).ToWorld( Inverse( hangs ) ) ) );
		}
	}

	/// <summary>Whether this is one of the two that show while they aren't in anyone's hands: the last pistol and the last long gun they had.</summary>
	bool Hangs( Arm arm )
	{
		if ( body.Game != RageGame.Rdr1 || arm.Spec is not { Game: RageGame.Rdr1, Gun: true } spec ) return false;
		if ( spec.Kind == WeaponKind.Pistol )
		{
			if ( held?.Spec?.Kind == WeaponKind.Pistol ) atHip = held;
			if ( atHip is null || !owned.Contains( atHip ) ) atHip = arm;
			return atHip == arm;
		}
		if ( held?.Spec is { Long: true } ) onBack = held;
		if ( onBack is null || !owned.Contains( onBack ) ) onBack = arm;
		return onBack == arm;
	}

	static Transform Inverse( Transform t ) => new( t.Rotation.Inverse * -t.Position, t.Rotation.Inverse );

	void IArms.Stow() => Stow();
	public void Stow()
	{
		if ( stowed ) return;
		stowed = true;
		play.Drop();
		focused = false;
		Slow( false );
		hand.Hide(); hip.Hide(); back.Hide();
	}

	/// <summary>Whether the character can be seen, or is in the way of the view.</summary>
	public bool Seen { set { hand.Seen = value; hip.Seen = value; back.Seen = value; } }

	public void Remove()
	{
		focused = false;
		Slow( false );
		hand.Hide(); hip.Hide(); back.Hide();
	}
}
