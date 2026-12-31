using RageMounts.Core.Graphics;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Somebody from one of the games, going about their day. They stand and stroll around by themselves, run from trouble,
/// and can sit in anything the games have. The traffic gives the ones it brings somewhere to go.
/// </summary>
[Title( "RAGE Person" ), Category( "RAGE" ), Icon( "person" )]
public sealed partial class RagePerson : RageBody, Component.IDamageable, Component.ICollisionListener, Component.IPressable
{
	[Property] public float Health { get; set; } = 100;

	RageActor actor;
	Rigidbody body;
	CapsuleCollider capsule;
	RiderMoves riding;
	MoveSet moves;

	/// <summary>Where they're walking to, and how: 1 walks and 3 runs. Null leaves it to them.</summary>
	internal Vector3? Goal { get; set; }
	internal int Pace { get; set; } = 1;
	/// <summary>Told when they get there, or can't.</summary>
	internal Action<RagePerson, bool> Arrived { get; set; }
	/// <summary>Told when something has scared or hurt them, and they've stopped doing as they're told.</summary>
	internal Action<RagePerson> Upset { get; set; }
	/// <summary>Whether they stand about and stroll when there's nowhere they have to be.</summary>
	internal bool Idles { get; set; } = true;

	/// <summary>What they're sitting in or on.</summary>
	internal BaseChair Chair { get; private set; }
	ISeating seating;

	float waits = 2, stuck, looked, fled, ground;
	Vector3 home, scare, last;
	Vector3 slope = Vector3.Up;
	bool placed;

	/// <summary>For somebody who's been knocked down: how far down they are, and for how long.</summary>
	float lying, down;
	bool dead, onBack;
	RageClip lies;
	readonly List<Layer> layers = [];

	/// <summary>Their body once they've gone limp, and whether they're about to.</summary>
	Ragdoll limp;
	bool falling;
	/// <summary>What's sending them flying, how much more of that their legs get, and where they were hit and how hard.</summary>
	Vector3 thrown, struck, blow;
	float low;
	/// <summary>What they were sitting on until now.</summary>
	Sitting? sat;
	/// <summary>Getting up again: how, where every bone was when they started, and how long ago that is.</summary>
	Task<RageClip> rising;
	Transform[] lay;
	float risen, waited;
	bool rests;
	/// <summary>All that's left of the time someone's down while they wait for what they're lying on to stop moving.</summary>
	const float Barely = 0.001f;
	/// <summary>Everyone who's limp, longest first, and how many there can be before the dead ones start to go.</summary>
	static readonly List<RagePerson> Sprawled = [];
	const int MostSprawled = 12;
	/// <summary>Seconds the dead stay, and that anybody else stays down.</summary>
	const float DeadFor = 30, DownFor = 2.6f;

	internal bool Dead => dead;
	/// <summary>Whether they've more urgent things to do than go about their day.</summary>
	internal bool Fleeing => fled > 0 || Fight is not null || Resolved;
	/// <summary>Whether nothing keeps them from where they're going.</summary>
	internal bool Resolved { get; set; }
	internal bool Down => down > 0;
	/// <summary>The gun in their hands went off.</summary>
	internal void Jolt( Core.Weapons.WeaponSpec spec ) { if ( actor.IsValid() ) actor.Slack?.Shot( RageArms.Jolt( spec ) ); }
	internal float Yaw => actor.IsValid() && actor.Ready ? actor.Motion.Yaw : WorldRotation.Yaw();

	private protected override bool Apart => true;

	private protected override async Task<bool> Learn( Model model, RageRig rig )
	{
		var (source, name) = (Source, Named);
		(moves, lies) = await GameTask.RunInThreadAsync( () => (source.MovesOf( name, rig ), LyingDown( source, onBack )) );
		if ( moves.Idle is not null ) return true;
		source.Warn( $"'{name}' has no way to stand or walk, so they're only shown as they were made" );
		return true;
	}

	/// <summary>Nobody has an animation of falling over, as the games leave that to physics, but all have one of getting up from it.</summary>
	static RageClip LyingDown( RageGameMount source, bool onBack ) => source.Game == RageGame.GtaV ? source.Action( onBack ? "back" : "front", "get_up@standard" )
		: source.Game == RageGame.Rdr2 ? source.Action( "get_up_0", $"ai_getup@directional_sweep@combat@cop@pistol@{(onBack ? "back" : "front")}" ) : source.Game == RageGame.GtaIv
		? onBack ? source.Action( "getup_back_fast", "misseddie2", "missfaustin5" ) : source.Action( "getup_front", "missjimmy1" )
		: source.Action( "hillb_crc_rfl_prone_getup", "fbi02_ambush" );

	private protected override void Assemble( Model model )
	{
		GameObject.Tags.Add( "ragefolk" );
		if ( moves.Idle is not null )
		{
			actor = Add<RageActor>();
			(actor.Renderer, actor.Mount) = (Renderer, Mount);
			actor.Begin( Rig, moves );
			actor.Motion.Reset( WorldRotation.Yaw() );
			actor.Enabled = true;
		}
		capsule = Add<CapsuleCollider>();
		(capsule.Start, capsule.End, capsule.Radius) = (Vector3.Up * 20, Vector3.Up * 60, 10);
		capsule.Enabled = Chair is null;
		body = Add<Rigidbody>();
		(body.MassOverride, body.Gravity, body.LinearDamping) = (80, false, 0);
		body.Locking = new PhysicsLock { Pitch = true, Yaw = true, Roll = true };
		body.Enabled = Chair is null;
		(home, last) = (WorldPosition, WorldPosition);
		// Without its animations a figure is drawn from wherever its game has the middle of it
		if ( actor is null ) Renderer.GameObject.LocalPosition = Vector3.Up * -Rig.Sole;
	}

	// ---- Talking

	PersonVoice voice;
	SoundHandle saying;
	float hush, nextChat = Game.Random.Float( 4, 22 );
	bool greeted;
	GameObject following;
	float praiseAfter;
	/// <summary>Who they've stopped to look at, and for how much longer.</summary>
	GameObject listens;
	float listening;

	private protected override void Shown() => _ = FindVoice();

	async Task FindVoice()
	{
		var found = await Source.Voices.Of( Named, Source.IsWoman( Named ) );
		if ( this.IsValid() ) voice = found;
	}

	/// <summary>Has them say something, if they aren't already and have anything to say about that.</summary>
	/// <param name="urgent">Whether it can't wait for what they're saying, or for others to finish.</param>
	internal bool Say( Topic topic, bool urgent = false )
	{
		if ( voice is null || dead && topic != Topic.Death || !urgent && (hush > 0 || saying.IsValid() && saying.IsPlaying) || !Source.Voices.Room( urgent ) ) return false;
		// A cutscene brings all of its own sound
		if ( RageCutscenePlayer.Showing || Scene.Camera is not { } ears || !ears.IsValid() || ears.WorldPosition.Distance( WorldPosition ) > (urgent ? 1800 : 1000) ) return false;
		if ( voice.Say( topic, Mouth, urgent ? 1 : 0.85f, urgent ? 2400 : 1500 ) is not { } said ) return false;
		if ( saying.IsValid() ) saying.Stop( 0.05f );
		(saying, hush, voice.Used) = (said, 2.5f, RealTime.Now);
		Source.Voices.Heard( said );
		return true;
	}

	Vector3 Mouth => WorldPosition + Vector3.Up * (Chair is not null ? 46 : down > 0 ? 8 : 62);

	/// <summary>Passes the time of day, with the player or with whoever else is standing about.</summary>
	void Chat()
	{
		hush -= Time.Delta;
		listening -= Time.Delta;
		if ( saying.IsValid() ) { if ( saying.IsPlaying ) saying.Position = Mouth; else saying = null; }
		if ( voice is null || dead || down > 0 || Fleeing || (nextChat -= Time.Delta) > 0 ) return;
		nextChat = 1;
		if ( Chair is not null || IsProxy ) return;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		var near = player.IsValid() ? player.WorldPosition.Distance( WorldPosition ) : float.MaxValue;
		if ( near < 135 && !greeted && Vector3.Dot( Rotation.FromYaw( Yaw ).Forward, (player.WorldPosition - WorldPosition).Normal ) > 0.2f )
		{
			greeted = true;
			nextChat = 12;
			if ( Game.Random.Float() < 0.55f ) Say( Topic.Greet );
			return;
		}
		if ( near > 500 ) greeted = false;
		if ( Goal is not null || near > 1100 || Game.Random.Float() > 0.12f ) return;
		foreach ( var other in Scene.GetAllComponents<RagePerson>() )
		{
			if ( other == this || other.Chair is not null || other.Dead || other.Fleeing || other.WorldPosition.Distance( WorldPosition ) > 130 ) continue;
			if ( Say( Topic.Talking ) ) { Listen( other.GameObject, 5 ); other.Listen( GameObject, 5 ); nextChat = 14 + Game.Random.Float( 0, 14 ); }
			break;
		}
	}

	void Listen( GameObject to, float seconds ) { (listens, listening) = (to, seconds); if ( Arrived is null ) Goal = null; waits = Math.Max( waits, seconds ); }

	bool IPressable.CanPress( IPressable.Event e ) => Tells || Ready && !dead && down <= 0 && !Fleeing && Chair is null && (voice is not null || RageSystem.Controller == "rdr2");

	/// <summary>Whether they're about to tell the law something, but could be paid not to.</summary>
	bool Tells => RageLaw.Current is BountyLaw law && law.IsValid() && law.IsTelling( this );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Tells ) { ((BountyLaw)RageLaw.Current).Bribe(); return true; }
		greeted = !greeted;
		if ( RageSystem.Controller == "rdr2" )
		{
			if ( Input.Down( "run" ) && Arrived is null && !RageMission.Holds && !GameObject.Tags.Has( "ragemission" ) )
			{
				following = following.IsValid() ? null : e.Source.GameObject;
				if ( !following.IsValid() ) Goal = null;
				greeted = following.IsValid();
			}
			if ( greeted && Time.Now >= praiseAfter ) { RageSystem.Reputation( 1 ); praiseAfter = Time.Now + 60; }
		}
		Listen( e.Source.GameObject, 3.5f );
		(hush, nextChat) = (0, 15);
		Say( greeted ? Topic.Greet : Topic.Goodbye, true );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Tells ? new( "Pay them to keep quiet", "payments", "" ) : dead || Chair is not null || voice is null && RageSystem.Controller != "rdr2" ? null : new( following.IsValid() ? "Talk / Run + Use to dismiss" : "Talk", "chat", "" );

	/// <summary>How long somebody has been pointing a gun at them.</summary>
	float menaced;

	/// <summary>Has them notice that somebody is aiming at them. Call it for as long as that goes on.</summary>
	internal void Menace( Vector3 from, float seconds )
	{
		if ( dead || down > 0 || Fleeing ) return;
		if ( Temper is Temper.Gang or Temper.Armed && menaced > 0.5f && Foe.Player( Scene ) is { } player && Resist( player.GameObject, false ) ) { Rally( player.GameObject ); return; }
		if ( menaced <= 0 ) Say( Topic.Threatened, true );
		menaced += seconds;
		Goal = null;
		waits = Math.Max( waits, 0.6f );
		if ( menaced < 1.6f ) return;
		menaced = 0;
		hush = 2;
		Scare( from );
	}

	protected override void OnDestroy()
	{
		Sprawled.Remove( this );
		limp?.Remove();
		if ( saying.IsValid() ) saying.Stop( 0.1f );
		if ( Renderer.IsValid() && Renderer.GameObject.Parent != GameObject ) Renderer.GameObject.Destroy();
	}

	// ---- Sitting

	/// <summary>Sits down in something.</summary>
	internal void TakeSeat( ISeating on, BaseChair chair )
	{
		(seating, Chair, Goal) = (on, chair, null);
		if ( capsule.IsValid() ) (capsule.Enabled, body.Enabled) = (false, false);
	}

	/// <summary>Gets up from it.</summary>
	internal void LeaveSeat( Vector3 place, float yaw, bool thrown )
	{
		(seating, Chair) = (null, null);
		if ( Renderer.IsValid() && Renderer.GameObject.Parent != GameObject ) Renderer.GameObject.SetParent( GameObject );
		WorldPosition = place;
		Transform.ClearInterpolation();
		(home, last, placed) = (place, place, false);
		if ( capsule.IsValid() ) (capsule.Enabled, body.Enabled) = (true, true);
		if ( actor.IsValid() && actor.Ready ) actor.Motion.Reset( yaw );
		if ( dead ) { Fall( 0, true ); return; }
		if ( !thrown ) return;
		Say( Topic.Robbed, true );
		Scare( place );
	}

	/// <summary>What's left of getting out of something, how far along the first of it is, and what that is.</summary>
	readonly Queue<Act> acts = [];
	float acting;
	Component from;

	/// <summary>Gets out of something the way the game has them do it. They're beside it already, as far as anybody else is concerned.</summary>
	internal void StepOut( Component of, IReadOnlyList<Act> how )
	{
		acts.Clear();
		foreach ( var act in how ) acts.Enqueue( act );
		(from, acting) = (of, 0);
		if ( acts.Count == 0 || !actor.IsValid() || !actor.Ready ) return;
		// Right away, or they'd be seen sitting beside it for a moment
		if ( Floor( out var under ) ) ground = under;
		Act( 0 );
	}

	/// <summary>Carries on with that. False once they're out.</summary>
	bool Act( float delta )
	{
		if ( acts.Count == 0 ) return false;
		if ( !from.IsValid() || dead || down > 0 ) { acts.Clear(); (boards, enters, Resolved) = (null, false, false); return false; }
		var act = acts.Peek();
		acting += delta * 1.15f;
		act.During?.Invoke( Math.Clamp( acting / act.Clip.Duration, 0, 1 ) );
		actor.Do( act, acting, from.WorldTransform.WithScale( 1 ), ground );
		if ( acting < act.Clip.Duration ) return true;
		acts.Dequeue();
		acting = 0;
		if ( acts.Count > 0 ) return true;
		if ( enters ) { Sit(); return true; }
		// They're where the last of it left them
		var hips = Renderer.WorldTransform.PointToWorld( Rig.Hips );
		(WorldPosition, home, last) = (hips.WithZ( ground ), hips, hips);
		Transform.ClearInterpolation();
		actor.Motion.Reset( Renderer.WorldRotation.Yaw() + Rig.Facing );
		return true;
	}

	// ---- Trouble

	/// <summary>Has them run away from somewhere for a while.</summary>
	internal void Scare( Vector3 from )
	{
		if ( dead || Chair is not null || Fight is not null || Resolved ) return;
		if ( fled <= 0 ) { Upset?.Invoke( this ); Say( Topic.Frightened ); }
		(scare, fled, Goal) = (from, 7 + Game.Random.Float( 0, 5 ), null);
	}

	/// <summary>Whether that's part of their head, going by how high up it is.</summary>
	internal bool IsHead( Vector3 place ) => limp is not null ? limp.IsHead( place ) : down <= 0 && Chair is null && place.z - WorldPosition.z > 58;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy ) return;
		var blast = damage.Tags?.Contains( "explosion" ) == true;
		if ( dead )
		{
			// Bullets push whatever they hit by themselves
			if ( blast ) limp?.Throw( Blast( damage ), Tumbles );
			return;
		}
		// Nobody in either game gets up from being shot in the head
		var harm = damage.Damage * (Foe.IsPlayer( damage.Attacker ) ? 1 : Spared);
		Health -= harm * (damage.Tags?.Contains( "bullet" ) == true && Spared >= 1 && IsHead( damage.Position ) ? 5 : 1);
		var from = damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : damage.Origin;
		if ( damage.Attacker.IsValid() )
		{
			var by = damage.Attacker;
			if ( Health <= 0 && !FiredAtPlayer && Foe.IsPlayer( by ) ) RageSystem.Reputation( -1 );
			if ( Foe.IsPlayer( by ) ) LeadVoice.Current?.Hurt( this, Health <= 0, damage.Tags?.Contains( "blunt" ) == true || damage.Tags?.Contains( "slash" ) == true );
			if ( Foe.IsPlayer( by ) ) RageLaw.Tell( Health <= 0 ? Deed.Kill : damage.Tags?.Contains( "bullet" ) == true || blast ? Deed.Wound : Deed.Hit, WorldPosition, this );
			if ( Health > 0 ) Resist( by, true );
			Rally( by );
		}
		foreach ( var other in Scene.GetAllComponents<RagePerson>() ) if ( other.WorldPosition.Distance( WorldPosition ) < 900 ) other.Scare( from );
		Say( Health <= 0 ? Topic.Death : damage.Damage > 25 ? Topic.Agony : Topic.Pain, true );
		if ( Health > 0 && !(blast && damage.Damage > 12) ) return;
		var way = damage.Position - damage.Origin;
		way = way.Length > 1 ? way.Normal : (WorldPosition - from).WithZ( 0 ).Normal;
		if ( blast ) Fall( Blast( damage ), Health <= 0, legs: Tumbles );
		else Fall( way * 40, true, damage.Position, way * Math.Clamp( damage.Damage, 12, 120 ) * 55 );
	}

	/// <summary>How much more of an explosion their legs get, which has them turn over in the air.</summary>
	const float Tumbles = 0.45f;

	/// <summary>How fast and which way an explosion throws them.</summary>
	Vector3 Blast( in DamageInfo damage ) => ((WorldPosition + Vector3.Up * 40 - damage.Origin).Normal + Vector3.Up * 0.45f) * Math.Clamp( damage.Damage * 3, 120, 330 );

	/// <summary>Knocks them off their feet.</summary>
	/// <param name="at">Where they were hit, if it was in one place, and how hard.</param>
	/// <param name="legs">How much more of the push their legs get.</param>
	internal void Fall( Vector3 push, bool forGood, Vector3 at = default, Vector3 hit = default, float legs = 0 )
	{
		if ( Chair is not null )
		{
			dead |= forGood;
			Upset?.Invoke( this );
			// Whoever dies at the wheel stays there, but nothing holds them on a horse or a motorbike
			var (chair, on, way) = (Chair, seating, seating?.Carrier.IsValid() == true ? seating.Carrier.GetComponentInParent<Rigidbody>()?.Velocity ?? default : default);
			if ( !forGood || !Limber || on?.Look( chair ) is not { } sits || !on.Drop( chair ) ) return;
			(sat, seating, Chair, WorldPosition) = (sits, null, null, chair.WorldPosition);
			if ( Renderer.GameObject.Parent != GameObject ) Renderer.GameObject.SetParent( GameObject );
			push += way;
		}
		else if ( !dead && down <= 0 ) Upset?.Invoke( this );
		dead |= forGood;
		(down, Goal, fled) = (dead ? DeadFor : DownFor, null, 0);
		if ( !actor.IsValid() || !body.IsValid() ) return;
		if ( Limber )
		{
			(thrown, struck, blow, low, rising) = (push, at, hit, legs, null);
			if ( limp is not null ) { limp.Throw( push, legs ); if ( hit != default ) limp.Hit( at, hit ); }
			else falling = true;
			return;
		}
		// Forwards or backwards, whichever is closer to where they're sent
		onBack = push.Length > 1 && Vector3.Dot( Rotation.FromYaw( Yaw ).Forward, push ) < 0 && Source.Game != RageGame.Rdr1;
		if ( push.Length > 1 ) actor.Motion.Reset( MathF.Atan2( push.y, push.x ).RadianToDegree() + (onBack ? 180 : 0) );
		var (source, back) = (Source, onBack);
		_ = Swap();
		body.Velocity = push + Vector3.Up * Math.Min( 160, push.Length * 0.3f );
		body.Gravity = true;

		async Task Swap() { if ( await GameTask.RunInThreadAsync( () => LyingDown( source, back ) ) is { } found && this.IsValid() ) lies = found; }
	}

	/// <summary>Whether physics can throw them about, or if they have to make do with an animation of lying there.</summary>
	bool Limber => actor.IsValid() && actor.Ready && Rig.Limbs.Count > 0;

	/// <summary>Lets go of every bone they have.</summary>
	void Collapse()
	{
		falling = false;
		// From just how they were standing, sitting or getting up
		if ( sat is { } sits ) actor.Do( sits.Place, sits.Hips, sits.Layers );
		else if ( lay is not null && lies is not null ) Rise( 0 );
		else actor.Pose( new Transform( WorldPosition, Rotation.FromYaw( actor.Motion.Yaw ) ), false );
		var (x, y) = sat is null && lay is null ? actor.Motion.Velocity : (0, 0);
		(sat, lay) = (null, null);
		Fight?.Arms.Stow();
		(capsule.Enabled, body.Enabled) = (false, false);
		limp = new Ragdoll( GameObject, Rig, Renderer.WorldTransform );
		(rests, waited) = (false, 0);
		limp.Throw( new Vector3( x, y, 0 ) );
		limp.Throw( thrown + Vector3.Up * Math.Min( 160, thrown.WithZ( 0 ).Length * 0.3f ), low );
		if ( blow != default ) limp.Hit( struck, blow );
		Sprawled.RemoveAll( x => !x.IsValid() || x == this );
		Sprawled.Add( this );
		if ( Sprawled.Count > MostSprawled && Sprawled.Find( x => x.dead && x != this ) is { } oldest ) oldest.GameObject.Destroy();
	}

	/// <summary>Lies wherever they've ended up, until they can get up again.</summary>
	void Sprawl( float delta )
	{
		limp.Held = !Solid;
		WorldPosition = limp.Hips - Vector3.Up * 4;
		// Once they've come to rest there's nothing new to show
		var asleep = limp.Asleep;
		if ( !asleep || !rests ) actor.Show( limp.Pose() );
		rests = asleep;
		down = Math.Max( Barely, down - delta );
		if ( down > Barely ) return;
		if ( dead ) { GameObject.Destroy(); return; }
		// They might still be somewhere up in the air, or rolling down a hill
		waited += delta;
		if ( !limp.Still && waited < 4 ) return;
		onBack = limp.OnBack && Source.Game != RageGame.Rdr1;
		var (source, back) = (Source, onBack);
		rising ??= GameTask.RunInThreadAsync( () => LyingDown( source, back ) );
		if ( !rising.IsCompleted ) return;
		if ( rising.IsCompletedSuccessfully && rising.Result is { } found ) lies = found;
		rising = null;
		var hips = limp.Hips;
		var yaw = limp.Yaw + (onBack ? 180 : 0);
		actor.Show( limp.Pose() );
		lay = Rig.Spread( Renderer.WorldTransform );
		limp.Remove();
		limp = null;
		Sprawled.Remove( this );
		(down, lying, risen) = (0, 0, 0);
		actor.Motion.Reset( yaw );
		if ( lies is not null )
		{
			// The animation starts with their hips where they are
			Rig.Evaluate( [new( lies, 0, 1, false, 0 )] );
			hips -= (Rotation.FromYaw( yaw ) * Rig.Hips).WithZ( 0 );
			down = lies.Duration;
		}
		else lay = null;
		(WorldPosition, placed) = (hips, false);
		if ( Floor( out var under ) ) (WorldPosition, placed) = (hips.WithZ( under ), true);
		Transform.ClearInterpolation();
		(capsule.Enabled, body.Enabled) = (true, true);
		(body.Velocity, body.Gravity) = (0, false);
		last = WorldPosition;
	}

	/// <summary>Gets up, starting from however they were lying.</summary>
	void Rise( float delta )
	{
		const float settles = 0.45f;
		risen += delta;
		var left = Math.Max( 0, down );
		layers.Clear();
		layers.Add( new( lies, lies.Duration - left, 1, false, 0 ) );
		var place = new Transform( WorldPosition + Vector3.Up * (Rig.Lift + 3 * Math.Clamp( left / Math.Max( 0.1f, lies.Duration ), 0, 1 )), Rotation.FromYaw( actor.Motion.Yaw ) );
		actor.Do( place, null, layers );
		if ( lay is not null && risen < settles ) Rig.Apply( Renderer, place, lay, risen / settles is var t ? t * t * (3 - 2 * t) : 1 );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( collision.Other.Body is not { } other || !other.IsValid() || other.Mass < 90 ) return;
		var towards = (WorldPosition - collision.Contact.Point).WithZ( 0 ).Normal;
		var hard = Vector3.Dot( other.Velocity, towards );
		var player = collision.Other.GameObject is { } what && what.Tags.Has( "player" );
		if ( player && hard < 260 )
		{
			// Nobody runs for their life from somebody who only walked into them
			if ( hard > 25 && Say( Topic.Bumped ) ) { Listen( collision.Other.GameObject, 1.5f ); if ( Arrived is null && fled <= 0 ) (Goal, Pace) = (WorldPosition + towards * 45, 1); }
			return;
		}
		if ( hard < 110 ) { if ( hard > 30 ) { Say( Topic.Dodging, true ); Scare( collision.Contact.Point ); } return; }
		Health -= (hard - 110) * 0.22f;
		if ( collision.Other.GameObject?.GetComponentInParent<RageVehicle>() is { Aboard: { } driver } && Foe.IsPlayer( driver.GameObject ) ) RageLaw.Tell( Health <= 0 ? Deed.Kill : Deed.RunOver, WorldPosition, this );
		Say( Health <= 0 ? Topic.Death : Topic.Agony, true );
		// A bumper gets them in the legs, and the rest of them goes over it
		Fall( other.Velocity * 0.8f, Health <= 0, legs: 0.35f );
	}

	// ---- Getting about

	protected override void OnFixedUpdate()
	{
		if ( !Ready || !body.IsValid() || !body.Enabled || IsProxy ) return;
		if ( !Solid ) { (body.Velocity, body.Gravity) = (0, false); return; }
		if ( down > 0 )
		{
			// They slide to a stop
			if ( Floor( out var under ) && body.Velocity.z <= 10 && WorldPosition.z < under + 6 ) body.Velocity = (body.Velocity * (1 - Time.Delta * 4)).WithZ( (under - WorldPosition.z) * 12 );
			return;
		}
		var standing = Floor( out ground );
		if ( !standing ) { body.Gravity = true; return; }
		if ( !placed ) { placed = true; WorldPosition = WorldPosition.WithZ( ground ); Transform.ClearInterpolation(); }
		body.Gravity = false;
		var (x, y) = actor.IsValid() ? actor.Motion.Velocity : (0, 0);
		body.Velocity = new Vector3( x, y, Math.Clamp( (ground - WorldPosition.z) * 14, -260, 260 ) );
	}

	bool Floor( out float height )
	{
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 24, WorldPosition - Vector3.Up * (placed ? 26 : 90) ).Radius( 3 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "ragefolk", WorldDoors.Tag ).Run();
		(height, slope) = (tr.Hit ? tr.HitPosition.z : WorldPosition.z, tr.Hit ? tr.Normal : Vector3.Up);
		return tr.Hit && !tr.StartedSolid;
	}

	float owed;
	int turnToShow = Game.Random.Int( 60 );

	protected override void OnUpdate()
	{
		if ( !Ready ) return;
		Chat();
		if ( !actor.IsValid() || !actor.Ready ) return;
		if ( falling ) Collapse();
		if ( limp is not null ) { Sprawl( Time.Delta ); return; }
		owed += Time.Delta;
		var away = Scene.Camera is { } camera && camera.IsValid() ? camera.WorldPosition.Distance( WorldPosition ) : 0;
		if ( Chair is not null && owed < (seating is RageVehicle ? away > 1500 ? 0.25f : 0.05f : away > 2500 ? 0.12f : away > 1200 ? 0.04f : 0) ) return;
		// Nobody can tell how smoothly someone moves that far off
		if ( ++turnToShow % (away > 3600 ? 5 : away > 1800 ? 3 : away > 700 ? 2 : 1) != 0 ) return;
		var delta = Math.Min( owed, 0.2f );
		owed = 0;

		if ( Chair is not null )
		{
			if ( !Chair.IsValid() ) { GameObject.Destroy(); return; }
			if ( seating.Look( Chair ) is not { } sits ) return;
			WorldPosition = Chair.WorldPosition;
			// Fixed to what they sit on, so they needn't be posed again every frame
			if ( seating.Carrier is { } carrier && carrier.IsValid() && Renderer.GameObject.Parent != carrier ) Renderer.GameObject.SetParent( carrier );
			if ( Fight is not null )
			{
				// Out in the open they can shoot from where they sit, and in a car they've both hands full
				Fight.Sit( delta, seating is RageAnimal );
				Fight.Arms.Update( delta, false, false, Fight.Arms.At is { } mark ? MathX.DeltaDegrees( Chair.WorldRotation.Yaw(), Rotation.LookAt( mark - WorldPosition ).Yaw() ) : 0 );
				if ( seating is RageAnimal ) { actor.Ride( sits.Place, sits.Hips, sits.Layers ); return; }
			}
			actor.Do( sits.Place, sits.Hips, sits.Layers );
			return;
		}
		if ( down > 0 ) { Lie( delta ); return; }
		if ( Act( delta ) ) return;

		var wish = Decide( delta );
		actor.Motion.Advance( delta, wish, new Footing( true, 0, false ) );
		Fight?.Arms.Update( delta, false, actor.Motion.Crouched );
		var place = new Transform( WorldPosition, Rotation.FromYaw( actor.Motion.Yaw ) );
		if ( actor.Slack is not null )
			actor.Regards = Fight?.Arms.At ?? (away < 170 && Foe.Player( Scene ) is { } near && near.IsValid() ? near.WorldPosition + Vector3.Up * 62 : null);
		actor.Pose( place, away < 700 );
	}

	/// <summary>Falls over, lies there, and gets up again if they can.</summary>
	void Lie( float delta )
	{
		down -= delta;
		var up = !dead && down <= 0 ? 1 : 0;
		lying = Math.Clamp( lying + delta / 0.45f, 0, 1 );
		if ( dead && down <= 0 ) { if ( !IsProxy ) GameObject.Destroy(); return; }
		if ( !dead && lies is not null && down <= lies.Duration )
		{
			Rise( delta );
			if ( up == 0 ) return;
			(down, lying, lay, body.Gravity) = (0, 0, null, false);
			Scare( WorldPosition - Rotation.FromYaw( actor.Motion.Yaw ).Forward * 50 );
			return;
		}
		if ( up == 1 ) { (down, lying) = (0, 0); return; }
		actor.Motion.Collect( layers );
		var share = lying * lying;
		if ( lies is not null )
		{
			for ( var i = 0; i < layers.Count; i++ ) layers[i] = layers[i] with { Weight = layers[i].Weight * (1 - share) };
			layers.Add( new( lies, 0, Math.Max( share, 0.001f ), false, 0 ) );
		}
		// The ground isn't always level where they come to rest
		var facing = Rotation.FromYaw( actor.Motion.Yaw );
		actor.Do( new Transform( WorldPosition + Vector3.Up * (Rig.Lift + 4 * share), Rotation.Slerp( facing, Rotation.LookAt( (facing.Forward - slope * Vector3.Dot( facing.Forward, slope )).Normal, slope ), share ) ), null, layers );
	}

	/// <summary>What they do next.</summary>
	Wish Decide( float delta )
	{
		var yaw = actor.Motion.Yaw;
		if ( IsProxy ) return new( yaw, 0, false, false );
		if ( Approach( delta, yaw ) is { } boarding ) return boarding;
		if ( Fight is not null || fled > 0 || Arrived is not null || RageSystem.Controller != "rdr2" ) following = null;
		if ( following.IsValid() )
		{
			var gap = following.WorldPosition - WorldPosition;
			if ( gap.Length < 105 ) { Goal = null; return new( yaw, 0, false, false ); }
			Goal = following.WorldPosition - gap.Normal * 65;
			return Go( gap.Length > 240 ? 2 : 1, delta, yaw );
		}
		if ( Fight is null && fled <= 0 && Walk( delta, yaw ) is { } step ) return step;
		if ( Fight is not null )
		{
			if ( Fight.Decide( delta, yaw ) is { } does ) return does;
			// Whoever has nothing to do with the law or a mission goes back to their day
			if ( Fight.Foe is null && Fight.Tires < 1000 ) Forgive();
		}
		looked -= delta;
		menaced = Math.Max( 0, menaced - delta * 0.4f );
		if ( fled > 0 )
		{
			fled -= delta;
			if ( looked <= 0 || Goal is null )
			{
				looked = 0.35f;
				Goal = WorldPosition + Rotation.FromYaw( Way( (WorldPosition - scare).WithZ( 0 ) is { Length: > 1 } off ? MathF.Atan2( off.y, off.x ).RadianToDegree() : yaw, 160 ) ).Forward * 200;
			}
			if ( fled <= 0 ) (Goal, waits, home) = (null, 1, WorldPosition);
			return Go( 3, delta, yaw );
		}
		if ( listening > 0 && fled <= 0 && listens.IsValid() && (Goal is null || Arrived is not null) )
		{
			var off = (listens.WorldPosition - WorldPosition).WithZ( 0 );
			var facing = off.Length > 5 ? MathF.Atan2( off.y, off.x ).RadianToDegree() : yaw;
			// Only setting off turns them round
			return new( facing, MathF.Abs( MathX.DeltaDegrees( yaw, facing ) ) > 40 ? 1 : 0, false, false );
		}
		if ( Goal is not null ) return Go( Pace, delta, yaw );
		if ( Arrived is not null || !Idles ) return new( yaw, 0, false, false );
		waits -= delta;
		if ( waits > 0 ) return new( yaw, 0, false, false );
		// A stroll, never far from where they were put
		waits = 5 + Game.Random.Float( 0, 14 );
		var back = (home - WorldPosition).WithZ( 0 );
		var towards = Way( back.Length > 320 ? MathF.Atan2( back.y, back.x ).RadianToDegree() : Game.Random.Float( -180, 180 ), 110 );
		(Goal, Pace) = (WorldPosition + Rotation.FromYaw( towards ).Forward * Game.Random.Float( 90, 300 ), 1);
		return new( yaw, 0, false, false );
	}

	Wish Go( int pace, float delta, float yaw )
	{
		if ( Goal is not { } goal ) return new( yaw, 0, false, false );
		var way = (goal - WorldPosition).WithZ( 0 );
		if ( way.Length < (pace > 1 ? 40 : 22) ) { Finish( true ); return new( yaw, Goal is null ? 0 : pace, false, false ); }
		stuck = WorldPosition.WithZ( 0 ).Distance( last.WithZ( 0 ) ) > 14 ? 0 : stuck + delta;
		if ( stuck == 0 ) last = WorldPosition;
		if ( stuck > 1.6f ) { stuck = 0; Finish( false ); return new( yaw, 0, false, false ); }
		return new( MathF.Atan2( way.y, way.x ).RadianToDegree(), pace, false, false );
	}

	void Finish( bool there )
	{
		Goal = null;
		if ( Fleeing ) return;
		waits = 3 + Game.Random.Float( 0, 9 );
		Arrived?.Invoke( this, there );
	}

	/// <summary>The clearest way that's anything like the one they'd have liked.</summary>
	float Way( float yaw, float reach )
	{
		var from = WorldPosition + Vector3.Up * 36;
		var (best, furthest) = (yaw, -1f);
		foreach ( var off in new[] { 0f, 28, -28, 60, -60, 100, -100, 180 } )
		{
			var ahead = Rotation.FromYaw( yaw + off ).Forward;
			var tr = Scene.Trace.Ray( from, from + ahead * reach ).Radius( 9 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", WorldDoors.Tag ).Run();
			// Nor off a ledge
			var end = from + ahead * Math.Max( 0, tr.Distance - 12 );
			var clear = tr.Hit ? tr.Distance : reach;
			if ( clear > 40 && !Scene.Trace.Ray( end, end - Vector3.Up * 90 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run().Hit ) clear = 0;
			if ( clear >= reach ) return yaw + off;
			if ( clear > furthest ) (best, furthest) = (yaw + off, clear);
		}
		return best;
	}
}
