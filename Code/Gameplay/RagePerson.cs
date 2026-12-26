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
public sealed class RagePerson : RageBody, Component.IDamageable, Component.ICollisionListener, Component.IPressable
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

	internal bool Dead => dead;
	internal bool Fleeing => fled > 0;
	internal bool Down => down > 0;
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

	/// <summary>Nobody has an animation of falling over, as the games leave that to physics, but both have one of getting up from it.</summary>
	static RageClip LyingDown( RageGameMount source, bool onBack ) => source.Game == RageGame.GtaIv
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
		if ( Scene.Camera is not { } ears || !ears.IsValid() || ears.WorldPosition.Distance( WorldPosition ) > (urgent ? 1800 : 1000) ) return false;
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
		if ( voice is null || dead || down > 0 || fled > 0 || (nextChat -= Time.Delta) > 0 ) return;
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

	bool IPressable.CanPress( IPressable.Event e ) => Ready && !dead && down <= 0 && fled <= 0 && Chair is null && voice is not null;

	bool IPressable.Press( IPressable.Event e )
	{
		Listen( e.Source.GameObject, 3.5f );
		greeted = !greeted;
		(hush, nextChat) = (0, 15);
		Say( greeted ? Topic.Greet : Topic.Goodbye, true );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => voice is null || dead || Chair is not null ? null : new( "Talk", "chat", "" );

	/// <summary>How long somebody has been pointing a gun at them.</summary>
	float menaced;

	/// <summary>Has them notice that somebody is aiming at them. Call it for as long as that goes on.</summary>
	internal void Menace( Vector3 from, float seconds )
	{
		if ( dead || down > 0 || fled > 0 ) return;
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
		if ( !thrown ) return;
		Say( Topic.Robbed, true );
		Scare( place );
	}

	// ---- Trouble

	/// <summary>Has them run away from somewhere for a while.</summary>
	internal void Scare( Vector3 from )
	{
		if ( dead || Chair is not null ) return;
		if ( fled <= 0 ) { Upset?.Invoke( this ); Say( Topic.Frightened ); }
		(scare, fled, Goal) = (from, 7 + Game.Random.Float( 0, 5 ), null);
	}

	/// <summary>Whether that's part of their head, going by how high up it is.</summary>
	internal bool IsHead( Vector3 place ) => down <= 0 && Chair is null && place.z - WorldPosition.z > 58;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( dead || IsProxy ) return;
		// Nobody in either game gets up from being shot in the head
		Health -= damage.Damage * (damage.Tags?.Contains( "bullet" ) == true && IsHead( damage.Position ) ? 5 : 1);
		var from = damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : damage.Origin;
		foreach ( var other in Scene.GetAllComponents<RagePerson>() ) if ( other.WorldPosition.Distance( WorldPosition ) < 900 ) other.Scare( from );
		Say( Health <= 0 ? Topic.Death : damage.Damage > 25 ? Topic.Agony : Topic.Pain, true );
		if ( Health <= 0 ) Fall( (WorldPosition - from).WithZ( 0 ).Normal * 60, true );
	}

	/// <summary>Knocks them off their feet.</summary>
	internal void Fall( Vector3 push, bool forGood )
	{
		if ( Chair is not null )
		{
			// Whoever dies at the wheel stays there
			dead |= forGood;
			Upset?.Invoke( this );
			return;
		}
		if ( !dead && down <= 0 ) Upset?.Invoke( this );
		dead |= forGood;
		(down, Goal, fled) = (forGood ? 14 : 2.6f, null, 0);
		if ( !actor.IsValid() || !body.IsValid() ) return;
		// Forwards or backwards, whichever is closer to where they're sent
		onBack = push.Length > 1 && Vector3.Dot( Rotation.FromYaw( Yaw ).Forward, push ) < 0 && Source.Game == RageGame.GtaIv;
		if ( push.Length > 1 ) actor.Motion.Reset( MathF.Atan2( push.y, push.x ).RadianToDegree() + (onBack ? 180 : 0) );
		var (source, back) = (Source, onBack);
		_ = Swap();
		body.Velocity = push + Vector3.Up * Math.Min( 160, push.Length * 0.3f );
		body.Gravity = true;

		async Task Swap() { if ( await GameTask.RunInThreadAsync( () => LyingDown( source, back ) ) is { } found && this.IsValid() ) lies = found; }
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
		Say( Health <= 0 ? Topic.Death : Topic.Agony, true );
		Fall( other.Velocity * 0.8f, Health <= 0 );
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
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 24, WorldPosition - Vector3.Up * (placed ? 26 : 90) ).Radius( 3 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "ragefolk" ).Run();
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
			actor.Do( sits.Place, sits.Hips, sits.Layers );
			return;
		}
		if ( down > 0 ) { Lie( delta ); return; }

		var wish = Decide( delta );
		actor.Motion.Advance( delta, wish, new Footing( true, 0, false ) );
		var place = new Transform( WorldPosition, Rotation.FromYaw( actor.Motion.Yaw ) );
		actor.Pose( place, away < 700 );
	}

	/// <summary>Falls over, lies there, and gets up again if they can.</summary>
	void Lie( float delta )
	{
		down -= delta;
		var up = !dead && down <= 0 ? 1 : 0;
		lying = Math.Clamp( lying + delta / 0.45f, 0, 1 );
		if ( dead && down <= 0 ) { if ( !IsProxy ) GameObject.Destroy(); return; }
		var getUp = lies is null ? 0 : lies.Duration;
		if ( !dead && down <= getUp && lies is not null )
		{
			layers.Clear();
			layers.Add( new( lies, getUp - Math.Max( 0, down ), 1, false, 0 ) );
			actor.Do( new Transform( WorldPosition + Vector3.Up * (Rig.Lift + 3 * Math.Clamp( down / getUp, 0, 1 )), Rotation.FromYaw( actor.Motion.Yaw ) ), null, layers );
			if ( up == 0 ) return;
			(down, lying, body.Gravity) = (0, 0, false);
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
			var tr = Scene.Trace.Ray( from, from + ahead * reach ).Radius( 9 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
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
