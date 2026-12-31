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
	/// <summary>Where it is while it's put away, on their hips or their back. Red Dead Redemption 2's guns don't say, so it's where their hand has left it or taken it from.</summary>
	public Transform? Worn;

	public RageGameMount Source => Sandbox.Mounting.Directory.Get( Mount ) as RageGameMount;
	public WeaponSpec Spec => Source?.Weapons.GetValueOrDefault( Name );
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
	readonly string who;
	readonly Gunplay play = new();
	readonly List<Layer> upper = [];
	readonly List<Happening> happenings = [];
	readonly List<(float At, uint Sound, RageGameMount Source, Vector3 Place, float Volume)> later = [];

	Arm held, wanted, partner, activePartner;
	readonly Gunplay otherPlay = new();
	readonly List<Happening> otherEvents = [];
	readonly Figure leftGun;
	Transform otherMuzzle;
	bool offOnly, nextLeft;
	Kit fists;
	/// <summary>What's in their hand, and what's hanging from them.</summary>
	readonly Figure hand, hip, back;
	Arm atHip, onBack;
	/// <summary>Whether what they have was in their hand a moment ago.</summary>
	bool showed;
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

	/// <summary>What everyone has been given, kept while the game runs, whoever they play as.</summary>
	static readonly List<Arm> given = [];
	readonly List<Arm> owned = [];
	readonly HashSet<string> reading = [];

	/// <param name="who">Who they are, as their game calls them.</param>
	public RageArms( RagePawn pawn, PlayerController player, RageGameMount body, string who )
	{
		(this.pawn, this.player, this.body, this.who) = (pawn, player, body, who);
		(hand, hip, back) = (new( pawn.GameObject, "Weapon" ), new( pawn.GameObject, "Holster" ), new( pawn.GameObject, "Sling" ));
		leftGun = new( pawn.GameObject, "Off-hand" );
		foreach ( var arm in given ) (arm.Kit, arm.Worn) = (null, null);
		eye = new DeadEye( body );
		_ = Bare();
	}

	async Task Bare()
	{
		var bare = await Kit.Read( body, pawn.Actor.Rig, null, body, null );
		if ( !pawn.IsValid() ) return;
		fists = bare;
		if ( held is null ) play.Take( null, fists.Arms, 0, 0 );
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
	internal void Choose( Arm arm, Arm second = null, bool left = false )
	{
		wanted = arm;
		partner = Second && second != arm ? second : null;
		if ( partner != activePartner ) { activePartner = null; leftGun.Hide(); }
		offOnly = Second && left;
		swapping = true;
		nextLeft = false;
	}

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
		if ( partner is not null && (!owned.Contains( partner ) || (swapping ? wanted : held) is null) ) partner = null;
		if ( activePartner != partner ) { activePartner = null; leftGun.Hide(); }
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
			if ( !pawn.IsValid() ) return;
			var kit = await Kit.Read( body, pawn.Actor.Rig, System.IO.Path.GetFileNameWithoutExtension( pawn.Renderer.Model.Name ), source, spec );
			if ( kit is null || !pawn.IsValid() ) return;
			arm.Kit = kit;
			source.SayOnce( $"{spec.Title}: {spec.Damage:0.#} damage{(spec.Pellets > 1 ? $" from each of {spec.Pellets}" : "")}, {60 / spec.Interval:0} a minute, {spec.Clip} loaded, {spec.Range:0} m. {(kit.Arms is { Works: true } ? "" : "Its animations weren't found. ")}{(kit.Voice.Shot != 0 && !source.Sounds.Has( kit.Voice.Shot ) ? "Its sound wasn't found." : "")}" );
		}
		finally { reading.Remove( key ); }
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
	/// <summary>Whether they take aim, and not just fire.</summary>
	public bool Aiming => aiming;
	/// <summary>What's in their hands, or null.</summary>
	public WeaponSpec Holding => play.InHand ? held?.Spec : null;
	/// <summary>How much of them is busy hiding behind something, which leaves less of their arms for this.</summary>
	public float Leaning { get; set; }
	/// <summary>Whether they hold their gun round a corner without looking.</summary>
	public bool Blind { get; set; }
	bool aiming;
	/// <summary>Only Red Dead's people can do this.</summary>
	readonly DeadEye eye;
	bool focused => eye.On;
	/// <summary>Seconds since they last fired at a mark, and since they took aim at the one after it.</summary>
	float sinceMark;

	/// <summary>Whether everything else is slowed down.</summary>
	public bool Focused => focused;
	/// <summary>How much Dead Eye there is, from 0 to 1.</summary>
	public float EyeLeft => eye.Left;
	/// <summary>Whether to show that here, for when it isn't around the map.</summary>
	public bool ShowsEye { get; set; } = true;
	internal DeadEye Eye => eye;
	/// <summary>How much more than usual their hits do, and who to tell when somebody dies of one, with whether that was in the head.</summary>
	internal float Harder { get; set; } = 1;
	internal Action<bool> Killed { get; set; }

	/// <param name="control">Whether the keys are theirs, and not some menu's.</param>
	/// <param name="busy">Whether they're off their feet.</param>
	/// <param name="on">What they're riding, if they are.</param>
	public void Update( bool control, bool busy, (ChaseCamera View, float Yaw)? on = null )
	{
		stowed = false;
		riding = on;
		// Meanwhile the mouse is the wheel's
		control &= !dialing;
		// The rest of the world can be slowed down, and they aren't
		var delta = focused ? RealTime.SmoothDelta : Time.Delta;
		waited += delta;
		named -= delta;
		hitMark -= delta;
		frightened -= delta;
		flinch = flinch.LerpTo( 0, Math.Min( 1, delta * 9 ) );
		Gather();
		foreach ( var arm in owned.Where( x => x.Kit is null && (x == wanted || x == held || x == partner || waited > 2 && Hangs( x )) ).ToArray() ) _ = Read( arm );
		Look();

		aiming = control && Input.Down( "attack2" ) || eye.Firing;
		if ( control && !eye.Firing ) Select();
		Swap();
		var fires = Focus( control, delta );
		// Firing at the marks goes by itself, as fast as they can cock it
		if ( eye.Firing ) delta *= 1.7f;
		var order = new Order( aiming, fires ?? control && Input.Down( "attack1" ), fires ?? control && Input.Pressed( "attack1" ), control && !eye.Firing && Input.Pressed( "reload" ), on is null && pawn.Motion.Crouched, busy, on is { } mount ? Degrees.Wrap( mount.View.Yaw - mount.Yaw ) : null );
		// What's stuck to things goes off when they aim with nothing in hand to throw, as in the game
		if ( order.Reload && held?.Spec is { Fuse: >= 60 } && RageMissile.SetOff( pawn.Scene, player.GameObject ) ) order = order with { Reload = false };
		happenings.Clear();
		var loading = play.State is Gunplay.Doing.Loading;
		if ( !swapping && partner?.Kit is { } extra && held is not null )
		{
			if ( activePartner != partner )
			{
				activePartner = partner;
				nextLeft = false;
				otherMuzzle = new Transform( Chest );
				otherPlay.Take( extra.Spec, extra.Arms, partner.Loaded, partner.Spare, fast: true );
			}
			// One trigger, two independent magazines, cooldowns and reloads.
			var left = !eye.Firing && play.InHand && otherPlay.Loaded > 0 && otherPlay.State != Gunplay.Doing.Loading && (nextLeft || play.Loaded == 0 || loading);
			if ( order.Pressed ) nextLeft = !left;
			var offOrder = order with { Trigger = left && order.Trigger, Pressed = left && order.Pressed };
			if ( left ) order = order with { Trigger = false, Pressed = false };
			otherEvents.Clear();
			otherPlay.Advance( delta, offOrder, otherEvents );
			foreach ( var e in otherEvents )
			{
				if ( e.What == Happens.Shot ) Shoot( extra, otherMuzzle.Position );
				else if ( e.What == Happens.Heard ) body.Sounds.Play( extra.Heard( body, e.Sound ), pawn.WorldPosition, 0.9f );
			}
			(partner.Loaded, partner.Spare) = (otherPlay.Loaded, otherPlay.Spare);
		}
		play.Advance( delta, order, happenings );
		if ( !loading && play.State is Gunplay.Doing.Loading ) LeadVoice.Current?.Loads();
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

	/// <summary>
	/// Dead Eye, for either Red Dead's people with a gun up. A key starts it, another marks whoever they point at, and firing goes
	/// to all of the marks. Without any it's a shot like every other, with all the time in the world.
	/// </summary>
	/// <returns>Whether the trigger is pulled, or null if that's up to whoever is playing.</returns>
	bool? Focus( bool control, float delta )
	{
		bool? fires = null;
		var can = Frontier && held?.Spec is { Gun: true } && !swapping && !stowed;
		if ( eye.On && (!can || !eye.Firing && !aiming) ) eye.End();
		var key = control && (Input.Keyboard.Pressed( "CAPSLOCK" ) || Input.Keyboard.Pressed( "MOUSE3" ));
		if ( key && can && aiming && Pointing && !eye.On ) eye.Begin();
		else if ( eye.On && !eye.Firing )
		{
			var (pressed, down) = (control && Input.Pressed( "use" ), control && Input.Down( "use" ));
			if ( (pressed || down) && onSomebody && pointed.IsValid() ) eye.Put( pointed, target, play.Loaded, sweeping: !pressed );
			// Out of it, or done with it, whatever is marked still gets its shot
			if ( control && Input.Pressed( "attack1" ) && eye.Marks.Count > 0 || key || eye.Left <= 0 ) { if ( !eye.Fire() && (key || eye.Left <= 0) ) eye.End(); sinceMark = 0; }
		}
		if ( eye.Firing )
		{
			sinceMark += delta;
			fires = false;
			// They see the last one land before everything goes on
			if ( eye.Next is not { } next ) { if ( sinceMark > 0.4f ) eye.End(); }
			else if ( play.Loaded <= 0 && play.State is not Gunplay.Doing.Firing || sinceMark > 2.5f ) eye.End();
			else
			{
				target = next.Place;
				fires = sinceMark > 0.1f && play.State is Gunplay.Doing.Aiming && play.Steady > 0.9f;
			}
		}
		eye.Advance( delta );
		Slow( eye.On );
		return fires;
	}
	bool slowed;
	/// <summary>Whether they're from one of the two games where there's Dead Eye.</summary>
	bool Frontier => body.Game is RageGame.Rdr1 or RageGame.Rdr2;
	/// <summary>Only the player at this PC may slow a game down, and only while nobody else is in it.</summary>
	void Slow( bool on )
	{
		if ( slowed == on || on && !Pace.May ) return;
		slowed = on;
		Pace.Ask( pawn.Scene, "dead eye", on ? DeadEye.Slowness : 1 );
	}
	/// <summary>Whoever is in the middle of the screen, if that's somebody.</summary>
	GameObject pointed;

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
		pointed = onSomebody ? (tr.Component.GetComponentInParent<RageBody>() as Component ?? tr.Component.GetComponentInParent<Component.IDamageable>() as Component)?.GameObject : null;
		if ( onSomebody && aiming && held?.Spec is { Gun: true } && tr.Component.GetComponentInParent<RagePerson>() is { } person && tr.EndPosition.Distance( pawn.WorldPosition ) < 1100 ) { LeadVoice.Current?.Menaces( person ); person.Menace( pawn.WorldPosition, Time.Delta ); RageLaw.Tell( Deed.Menace, person.WorldPosition, person ); }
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
			case Happens.Click: kit.Source.Sounds.Play( kit.Voice.Click, place ); LeadVoice.Current?.Clicked( play.Spare <= 0 ); break;
			case Happens.Heard: body.Sounds.Play( kit.Heard( body, happening.Sound ), place, 0.9f ); break;
			// GTA IV's animations have this in them already
			case Happens.Shown when Frontier && !Heard( kit.Arms.Draw, "DRAW" ): kit.Source.Sounds.Play( kit.Voice.Draw, place ); break;
			case Happens.Hidden when Frontier && !kit.Spec.Thrown && !Heard( kit.Arms.Holster, "HOLSTER" ): kit.Source.Sounds.Play( kit.Voice.Away, place ); break;
			case Happens.Lit: kit.Source.Sounds.Play( kit.Voice.Light, place ); break;
			case Happens.Thrown: Throw( kit, happening.Far ); break;
			case Happens.Hit: Strike( kit ); break;
		}
	}

	/// <summary>Whether an animation has a sound like that in it already. Some only say that there should be one.</summary>
	bool Heard( Stroke stroke, string word ) => stroke?.Cues.Any( x => x.Name?.Contains( word ) == true && body.Sounds.Has( WeaponVoice.Heard( x ) ) ) == true;

	/// <summary>How hard a gun kicks.</summary>
	internal static float Jolt( WeaponSpec spec ) => spec.Kind switch { WeaponKind.Shotgun => 2.2f, WeaponKind.Sniper => 2.4f, WeaponKind.Launcher => 1.6f, WeaponKind.Rifle => spec.Interval < 0.2f ? 0.55f : 1.6f, WeaponKind.Smg => 0.4f, _ => 0.9f };

	void Shoot( Kit kit, Vector3? otherEnd = null )
	{
		var (spec, scene) = (kit.Spec, pawn.Scene);
		var effects = RageEffects.For( scene, kit.Source );
		var chest = Chest;
		var end = otherEnd ?? muzzle.Position;
		// A barrel that's poking through a wall shoots the wall
		var blocked = Blind ? default : Trace( chest, end, 0.5f );
		var from = blocked.Hit ? chest : end;
		var way = (target - from).Normal;
		if ( Vector3.Dot( way, Ahead.Forward ) < 0.3f && !eye.Firing ) way = Ahead.Forward;
		effects.Shot( spec, new Transform( end, Rotation.LookAt( way ) ) );
		kit.Source.Sounds.Play( kit.Voice.Shot, end, 1, 16000 );
		kit.Source.Sounds.Play( kit.Voice.Echo, end, 0.55f, 16000 );
		if ( kit.Voice.Shell != 0 ) later.Add( (Time.Now + 0.42f, kit.Voice.Shell, kit.Source, pawn.WorldPosition, 0.5f) );
		var kick = Jolt( spec );
		pawn.Actor?.Slack?.Shot( kick );
		// What fires fifty times a second would have them looking at the sky before long
		kick *= Math.Clamp( spec.Interval / 0.07f, 0.12f, 1 );
		flinch += kick * 1.6f;
		// The view goes up with it, a little to either side, and it's up to them to bring it down
		if ( riding is { } on ) on.View.Nudge( Game.Random.Float( -0.16f, 0.16f ) * kick, -kick * 0.34f );
		else player.EyeAngles = player.EyeAngles with { pitch = Math.Clamp( player.EyeAngles.pitch - kick * 0.34f, -88, 88 ), yaw = player.EyeAngles.yaw + Game.Random.Float( -0.16f, 0.16f ) * kick };
		RageLaw.Tell( Deed.Fire, pawn.WorldPosition );
		if ( frightened <= 0 ) { frightened = 0.6f; RageEffects.Frighten( scene, pawn.WorldPosition, 45 ); }

		if ( spec.Kind == WeaponKind.Launcher )
		{
			var rocket = spec.Missile?.Contains( "rocket" ) == true;
			RageMissile.Launch( scene, kit.Source, spec, kit.Voice, kit.Missile, from + way * 6, (way + (rocket ? 0 : Vector3.Up * 0.05f)) * spec.Speed * RageAxes.InchesPerMetre, player.GameObject, pawn.GameObject );
			return;
		}
		// Standing still and taking aim is worth it
		var spread = spec.Spread * (aiming ? 1 : 2.2f) * (pawn.Motion.Crouched ? 0.75f : 1) * (1 + Math.Min( 1.5f, pawn.Velocity.Length / 130 )) * (eye.Firing ? 0 : focused ? 0.2f : 1) * (Blind ? 3.5f : 1);
		if ( spec.Pellets > 1 ) spread = Math.Max( spread, spec.Spread );
		var (aimed, hits) = (onSomebody, false);
		for ( var i = 0; i < spec.Pellets; i++ )
		{
			var tr = Trace( from, from + way.WithAimCone( spread, spread ) * spec.Range * RageAxes.InchesPerMetre, spec.Pellets > 1 ? 0.6f : 0.2f );
			if ( !tr.Hit ) continue;
			hits |= tr.Component?.GetComponentInParent<Component.IDamageable>() is RagePerson or RageAnimal;
			Land( kit, tr, effects );
		}
		if ( eye.Firing ) { eye.Done(); sinceMark = 0; }
		else LeadVoice.Current?.Fired( hits, aimed, RageController.Current?.Cover?.On == true );
	}

	void Land( Kit kit, SceneTraceResult tr, RageEffects effects )
	{
		var spec = kit.Spec;
		var weapon = held?.Item.IsValid() == true ? held.Item.GameObject : pawn.GameObject;
		var alive = tr.Component?.GetComponentInParent<Component.IDamageable>();
		if ( spec.Blast > 0 ) { effects.Blast( tr.HitPosition, spec.Blast, (90 + spec.Damage) * Harder, kit.Voice.Burst, player.GameObject, weapon ); return; }
		var before = alive is RagePerson { Dead: true } or RageAnimal { Dead: true };
		BaseCombatWeapon.ShootBullet( tr, spec.Damage * Harder, spec.Force * 60, player.GameObject, weapon, new TagSet { "bullet" } );
		if ( alive is RagePerson or RageAnimal )
		{
			var head = alive is RagePerson person && person.IsHead( tr.HitPosition );
			if ( !before && alive is RagePerson { Dead: true } or RageAnimal { Dead: true } ) { eye.Killed( head ); Killed?.Invoke( head ); }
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
		LeadVoice.Current?.Threw();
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
		// It can be gone once it's been hit, so who it is has to be known before
		var struck = tr.Hit && tr.Component.IsValid() ? tr.Component.GetComponentInParent<Component.IDamageable>() : null;
		LeadVoice.Current?.Swung( struck is RagePerson, spec?.Kind == WeaponKind.Knife );
		if ( !tr.Hit ) { kit.Source.Sounds.Play( kit.Voice.Swing, from + way * 20 ); return; }
		var damage = (spec?.Damage ?? 14) * Harder;
		var standing = struck is RagePerson { Dead: false };
		BaseCombatWeapon.ShootBullet( tr, damage, damage * 130, player.GameObject, held?.Item.IsValid() == true ? held.Item.GameObject : pawn.GameObject, new TagSet { spec?.Kind == WeaponKind.Knife ? "slash" : "blunt" }, false );
		kit.Source.Sounds.Play( kit.Voice.Strike, tr.HitPosition );
		if ( struck is RagePerson or RageAnimal )
		{
			hitMark = 0.16f;
			if ( standing && struck is RagePerson { Dead: true } ) Killed?.Invoke( false );
			if ( spec?.Kind == WeaponKind.Knife ) RageEffects.For( pawn.Scene, kit.Source ).Burst( "blood_shot", tr.HitPosition, tr.Normal, 0.6f );
		}
	}

	// ---- How it looks

	void IArms.Pose( RageRig rig, List<Layer> legs )
	{
		play.Collect( upper );
		// Behind cover their arms go along with the rest of them, unless there's something to do with their hands
		var up = play.Up * (play.State is Gunplay.Doing.Loading or Gunplay.Doing.Drawing or Gunplay.Doing.Holstering or Gunplay.Doing.Throwing ? 1 : 1 - Leaning);
		// Only their fingers know there's something in their hand, when the rest of them walks as usual
		if ( up < 0.999f && play.InHand && held?.Kit is { Arms.Grip: { } grip } kit && kit.Spec.Carry is Carry.Pistol or Carry.Nothing or Carry.Thrown && (body.Game != RageGame.Rdr1 || kit.Spec.Melee) )
			rig.Hold( new Layer( grip.Clip, grip.From, 1, false, 0 ) );
		else rig.Hold( null );
		// Blows are struck with all of them, unless their legs are busy
		rig.Evaluate( legs, upper, up, play.WholeBody && riding is null && pawn.Velocity.Length < 25 && pawn.Motion.State is Locomotion.Doing.Standing or Locomotion.Doing.Aiming ? up : 0,
			steadyHead: body.Game == RageGame.Rdr1 && play.State == Gunplay.Doing.Firing );
	}

	void IArms.Point( RageRig rig, Transform root )
	{
		if ( riding is not null && rig.Spine.Length > 0 ) chest = root.PointToWorld( rig.Bone( rig.Spine[^1] ).Position );
		var share = play.Steady * play.Steady * (3 - 2 * play.Steady) * (1 - Leaning);
		if ( riding is null ) sights.Straighten( rig, play.Up * (1 - Leaning) * (1 - share), Time.Delta );
		if ( held?.Kit is not { } kit || !play.InHand || kit.Spec.Thrown || rig.Hand < 0 || share < 0.01f ) { sights.Rest(); return; }
		if ( !play.Pointed ) { sights.Relax( rig, share * play.Up ); return; }
		var there = root.PointToLocal( target );
		// Something right in front of them can't be pointed at with a rifle
		if ( there.WithZ( 0 ).Length < 70 ) there = root.PointToLocal( Chest + Ahead.Forward * 400 );
		sights.Point( rig, () =>
		{
			var gun = kit.In( rig.Bone( rig.Hand ) );
			return (gun.PointToWorld( kit.Muzzle.Position ), gun.Rotation * kit.Along);
		}, there, share, play.State is Gunplay.Doing.Firing, Time.Delta, riding is not null );
	}
	readonly Sights sights = new();

	void IArms.Carry( RageRig rig, Transform root )
	{
		var kit = held?.Kit;
		var shows = kit is not null && play.InHand && rig.Hand >= 0;
		if ( Second && kit is { Spec.Gun: true } && shows != showed && rig.Hand >= 0 && Socket( held ) is >= 0 and var part && (!shows || held.Worn is null) )
		{
			var hung = kit.In( rig.Bone( rig.Hand ) );
			// Their coat is thicker than whoever this was made with
			if ( kit.Spec.Long ) hung.Position += Rotation.FromYaw( rig.Facing ).Backward * 1.8f;
			var socket = rig.Bone( part );
			var local = socket.ToLocal( hung );
			if ( kit.Spec.Kind == WeaponKind.Pistol )
			{
				// Avoid capturing the hand in mid-draw. Use the holster socket when present,
				// otherwise keep the grip at a consistent point beside the moving pelvis.
				var dedicated = part != rig.Skeleton.IndexOfName( "SKEL_Pelvis" );
				var belt = Rotation.FromYaw( rig.Facing );
				var at = dedicated ? socket.Position : socket.Position + belt.Right * 8 + belt.Forward * 1.5f - Vector3.Up * 2;
				var down = Rotation.LookAt( Vector3.Down + belt.Backward * 0.12f, belt.Forward ) * Rotation.LookAt( kit.Along ).Inverse;
				local = socket.ToLocal( new Transform( at - down * kit.Grip.Position, down ) );
			}
			held.Worn = local;
			if ( kit.Spec.Kind == WeaponKind.Pistol ) atHip = held; else onBack = held;
		}
		showed = shows;
		if ( shows )
		{
			var gun = root.ToWorld( kit.In( rig.Bone( rig.Hand ) ) );
			if ( offOnly && !swapping ) gun = LeftPlacement( kit, gun );
			hand.Show( kit, gun, play.Moving );
			muzzle = kit.End( gun );
		}
		else
		{
			hand.Hide();
			muzzle = rig.Hand < 0 ? root : root.ToWorld( rig.Bone( rig.Hand ) );
		}
		if ( shows && !swapping && activePartner?.Kit is { } extra )
		{
			var left = LeftPlacement( extra, root.ToWorld( kit.In( rig.Bone( rig.Hand ) ) ) );
			leftGun.Show( extra, left, otherPlay.Moving );
			otherMuzzle = extra.End( left );
		}
		else leftGun.Hide();

		Transform LeftPlacement( Kit gun, Transform right )
		{
			var index = rig.LeftHand;
			var grip = index < 0 ? right.Position + root.Rotation.Left * 12 : root.PointToWorld( rig.Bone( index ).Position );
			var turn = right.Rotation;
			if ( play.Pointed && (grip - target).Length > 1 )
				turn = Rotation.LookAt( target - grip ) * Rotation.LookAt( gun.Along ).Inverse;
			return new Transform( grip - turn * gun.Grip.Position, turn );
		}

		// Both Red Deads' people wear their guns
		Hang( hip, atHip, "pistol" );
		Hang( back, onBack, "rifle" );
		void Hang( Figure on, Arm arm, string bone )
		{
			var at = Second && arm is not null ? Socket( arm ) : rig.Skeleton.IndexOfName( bone );
			if ( arm?.Kit is not { } kit || (Second ? arm.Worn : kit.Holster is { } own ? Kit.Inverse( own ) : null) is not { } hangs || at < 0 || arm == held && play.InHand || arm == activePartner || !owned.Contains( arm ) ) { on.Hide(); return; }
			on.Show( kit, root.ToWorld( rig.Bone( at ).ToWorld( hangs ) ) );
		}
		int Socket( Arm arm ) => arm.Spec?.Kind == WeaponKind.Pistol ? rig.Holster : rig.Skeleton.IndexOfName( "SKEL_Spine3" );
	}

	/// <summary>Whether this is one of the two that show while they aren't in anyone's hands: the last pistol and the last long gun they had.</summary>
	bool Hangs( Arm arm )
	{
		if ( !Frontier || arm.Spec is not { Gun: true } spec || spec.Game != body.Game || Second && arm.Worn is null ) return false;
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

	void IArms.Stow() => Stow();
	bool IArms.Both => play.InHand && (activePartner is not null || held?.Kit is { Spec.Carry: Carry.Long or Carry.Heavy });
	public void Stow()
	{
		if ( stowed ) return;
		stowed = true;
		play.Drop();
		activePartner = null;
		eye.End();
		Slow( false );
		Shut();
		hand.Hide(); leftGun.Hide(); hip.Hide(); back.Hide();
	}

	// Keep the same weapon and animated action. Move the grip towards the sight line,
	// leaving room for the loader and the barrel to turn during the reload.
	internal void EyeView( Vector3 origin, Rotation aim, float ads )
	{
		if ( stowed || held?.Kit is not { Spec.Gun: true } kit || !play.InHand ) return;
		void Position( Figure figure, Kit model, Gunplay action, float side )
		{
			var reload = action.State == Gunplay.Doing.Loading;
			var offset = Vector3.Lerp( new Vector3( 17, side * 6, -6 ), new Vector3( 15, activePartner is null ? 0 : side * 4, -2.2f ), ads );
			var turn = aim * Rotation.From( reload ? -24 : -Math.Min( 6, flinch ), reload ? 12 * side : 0, reload ? side * 25 : 0 ) * Rotation.LookAt( model.Along ).Inverse;
			var grip = origin + aim * offset;
			figure.Show( model, new Transform( grip - turn * model.Grip.Position, turn ), action.Moving );
		}
		Position( hand, kit, play, offOnly ? 1 : -1 );
		if ( activePartner?.Kit is { } extra ) Position( leftGun, extra, otherPlay, 1 );
	}

	/// <summary>Whether the character can be seen, or is in the way of the view.</summary>
	public bool Seen { set { hand.Seen = value; leftGun.Seen = value; hip.Seen = value; back.Seen = value; } }

	public void Remove()
	{
		eye.Remove();
		Slow( false );
		Shut();
		hand.Hide(); leftGun.Hide(); hip.Hide(); back.Hide();
	}
}
