using RageMounts.Core.Animation;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// An animal from Red Dead Redemption. Left alone it grazes, wanders about and runs from trouble. Horses and mules can be
/// ridden: Use gets on and off, forward trots, Run gallops, and jump jumps, or rears up if it's standing.
/// </summary>
[Title( "RAGE Animal" ), Category( "RAGE" ), Icon( "pets" )]
public sealed class RageAnimal : RageBody, Component.IPressable, Component.IDamageable, Component.ICollisionListener, ICameraModifier, ISeating
{
	const float Gravity = 620;

	[Property] public float Health { get; set; } = 160;

	AnimalMoves moves;
	internal AnimalMotion Motion { get; private set; }
	Rigidbody body;
	internal BaseChair Saddle { get; private set; }
	/// <summary>One of the game's own people, riding it.</summary>
	internal RagePerson Rider { get; private set; }
	bool ISeating.Waiting { get; set; }
	ChaseCamera ISeating.Open => camera;
	GameObject ISeating.Carrier => Renderer.IsValid() ? Renderer.GameObject : GameObject;
	/// <summary>What a rider does during each of the horse's animations.</summary>
	readonly Dictionary<RageClip, RageClip> riding = [];
	/// <summary>Getting on and off, which people do from its left.</summary>
	RageClip on, off;
	readonly List<Layer> layers = [], seated = [];

	float lift, half, pitch, ground, front, back, roll, owed, beat;
	int saddleBone = -1;
	bool standing, jumping, placed, dead;
	float up, landing, fled, waits = 3, dying;
	Vector3 home, scare;
	int leap;
	float wanted, heading, looked;
	/// <summary>Set by the traffic: which way to go and how fast, in inches a second. Null leaves it to itself.</summary>
	internal (float Yaw, float Speed)? Told { get; set; }
	internal Action<RageAnimal> Upset { get; set; }
	/// <summary>How high the road is where it is, for where the map's own ground hasn't come in yet.</summary>
	internal float? Level { get; set; }

	readonly ChaseCamera camera = new( settles: false );
	PlayerController aboard;
	float sinceRun = 10;
	bool sprint;
	Transform shown;

	internal bool Dead => dead;
	/// <summary>Has it stay where its rider leaves it, whatever goes on around it.</summary>
	internal bool Stays { get; set; }
	internal bool Ridden => aboard.IsValid() || Rider.IsValid();
	internal bool Rideable => Saddle.IsValid();
	internal float Speed => Motion?.Speed ?? 0;

	private protected override async Task<bool> Learn( Model model, RageRig rig )
	{
		var (source, name) = (Source, ModelShelf.NameOf( Named ));
		var horse = AnimalMoves.IsHorse( name );
		moves = await GameTask.RunInThreadAsync( () =>
		{
			var found = source.AnimalOf( name, rig );
			if ( found is null || !horse ) return found;
			foreach ( var stride in found.Gaits.Concat( found.Jump ).Append( found.Stand ).Append( found.Rear ).Append( found.Eat ).OfType<Stride>() )
				if ( WithRider( source, stride.Clip ) is { } rider ) riding[stride.Clip] = rider;
			(on, off) = (source.Action( "gent_hrs_hnd_stn_lft_mnt", "gent", "gent_hrs" ), source.Action( "gent_hrs_hnd_stn_lft_dmt", "gent", "gent_hrs" ));
			return found;
		} );
		if ( moves is not null ) return true;
		source.Warn( $"'{Named}' has no way to move, so it's only shown as it was made" );
		return true;
	}

	/// <summary>The game names what a rider does after what the horse does: "hrs_nor_for_wlk" and "gent_hrs_hnd_for_wlk".</summary>
	static RageClip WithRider( RageGameMount source, RageClip horse )
	{
		foreach ( var called in horse.Aliases.Select( x => x.Name ).Prepend( horse.Name ) )
		{
			var at = called.IndexOf( "hrs_nor_", StringComparison.OrdinalIgnoreCase );
			if ( at < 0 ) continue;
			var what = called[(at + 8)..];
			if ( source.Action( $"gent_hrs_hnd_{what}", "gent", "gent_hrs" ) is { } same ) return same;
		}
		return source.Action( "gent_hrs_hnd_stn", "gent", "gent_hrs" );
	}

	private protected override bool Apart => true;

	HorseVoice voice;
	PersonVoice cries;
	/// <summary>What the ground it's on is made of.</summary>
	string underfoot;
	Vector3 Head => WorldPosition + Vector3.Up * half * 1.7f + WorldRotation.Forward * half;

	private protected override void Shown()
	{
		if ( Saddle.IsValid() ) { voice = new HorseVoice( Source ); _ = HorseVoice.Load( Source ); }
		_ = Learn();
		async Task Learn()
		{
			var kind = new string( Named.TakeWhile( char.IsAsciiLetter ).ToArray() ).ToUpperInvariant();
			var found = await Source.Voices.OfAnimal( kind is "WOLF" or "COYOTE" or "FOX" ? "DOG" : kind is "DONKEY" or "MULE" ? "DONKEY" : Saddle.IsValid() ? "HORSE" : kind );
			if ( this.IsValid() ) cries = found;
		}
	}

	private protected override void Assemble( Model model )
	{
		var bounds = model.Bounds;
		// Half as long as it is, without its tail
		half = Math.Clamp( bounds.Maxs.x * 0.55f, 6, 34 );
		var tall = Math.Clamp( bounds.Maxs.z - Rig.Sole, 8, 100 );
		var horse = AnimalMoves.IsHorse( ModelShelf.NameOf( Named ) );
		var hull = Add<BoxCollider>();
		var high = horse ? 34 : tall * 0.5f;
		(hull.Center, hull.Scale) = (new Vector3( 0, 0, tall * 0.3f + high * 0.5f ), new Vector3( half * (horse ? 3f : 2.6f), Math.Clamp( bounds.Size.y * 0.8f, 5, 26 ), high ));
		hull.Enabled = true;
		body = Add<Rigidbody>();
		(body.MassOverride, body.Gravity, body.LinearDamping) = (Math.Clamp( tall * tall * 0.07f, 8, 500 ), false, 0);
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };
		body.Enabled = true;
		GameObject.Tags.Add( "ragefolk" );
		(home, ground) = (WorldPosition, WorldPosition.z);
		if ( moves is null ) { Renderer.GameObject.LocalPosition = Vector3.Up * -Rig.Sole; return; }

		lift = Rig.Standing( moves.Stand?.Clip );
		Motion = new AnimalMotion( moves, Game.Random.Int( 9999 ) );
		Motion.Reset( WorldRotation.Yaw() );
		heading = Motion.Yaw;
		if ( !horse ) return;
		var seat = Part( "Saddle" );
		var eyes = Part( "Eyes", seat );
		eyes.LocalPosition = new Vector3( 4, 0, 46 );
		seat.LocalPosition = new Vector3( 0, 0, 44 );
		Saddle = seat.AddComponent<BaseChair>();
		(Saddle.EyePosition, Saddle.TooltipTitle, Saddle.TooltipIcon) = (eyes, "", "");
		(Saddle.YawRange, Saddle.PitchRange) = (new Vector2( -150, 150 ), new Vector2( -60, 60 ));
		Saddle.ExitPoints = [Exit( 1 ), Exit( -1 )];
		saddleBone = Rig.Skeleton.IndexOfName( "spine01" );

		GameObject Exit( int side )
		{
			var exit = Part( "Exit" );
			exit.LocalPosition = new Vector3( 0, side * 34, 4 );
			return exit;
		}
	}

	protected override void OnDestroy()
	{
		if ( Local( Saddle ) is { } player ) Saddle.Eject( player );
		if ( Rider.IsValid() ) Rider.GameObject.Destroy();
	}

	// ---- Getting on and off

	bool IPressable.CanPress( IPressable.Event e ) => !dead && Ready && Saddle.IsValid() && !Saddle.IsOccupied && e.Source is PlayerController;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Rider.IsValid() ) { RageLaw.Tell( Deed.StealHorse, WorldPosition, this ); Unseat( thrown: true ); }
		Told = null;
		Upset?.Invoke( this );
		return Saddle.Press( e );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => !dead && Saddle.IsValid() && !Saddle.IsOccupied ? new( Rider.IsValid() ? "Take it" : "Ride", "pets", "" ) : null;

	internal void Mounted( RagePerson person )
	{
		Rider = person;
		person.TakeSeat( this, Saddle );
	}

	internal RagePerson Unseat( bool thrown )
	{
		var person = Rider;
		Rider = null;
		if ( person.IsValid() ) person.LeaveSeat( Saddle.ExitPoints[1].WorldPosition, Motion.Yaw, thrown );
		return person;
	}

	bool ISeating.Drop( BaseChair chair )
	{
		Rider = null;
		return true;
	}

	Sitting? ISeating.Look( BaseChair chair )
	{
		seated.Clear();
		foreach ( var layer in layers )
			if ( riding.GetValueOrDefault( layer.Clip ) is { } rider )
				seated.Add( layer with { Clip = rider, Time = Math.Min( layer.Time / Math.Max( 0.01f, layer.Clip.Duration ), 1 ) * rider.Duration, Heading = 0 } );
		if ( Source.Game != Core.Graphics.RageGame.Rdr1 ) return seated.Count == 0 ? null : new( shown, null, seated );
		if ( seated.Count == 0 && riding.Values.FirstOrDefault() is { } fallback )
			seated.Add( new Layer( fallback, 0, 1, false, 0 ) );
		// The rider clips can have a ground-relative root. Pin the animated pelvis to the back
		// in horse model space for both the player and ambient riders.
		return seated.Count == 0 ? null : new( shown, SaddlePoint(), seated );
	}

	Vector3 SaddlePoint()
	{
		var back = saddleBone >= 0 ? Rig.Bone( saddleBone ).Position : Vector3.Zero;
		if ( Source.Game != Core.Graphics.RageGame.Rdr1 ) return back + Vector3.Up * 3;
		if ( saddleBone < 0 || back.z + lift is < 28 or > 82 ) return Vector3.Up * (60 - lift);
		return back + Vector3.Up * 6;
	}

	IReadOnlyList<Act> ISeating.GetIn( BaseChair chair ) => Speed < 30 && on is { } clip ? [new( clip, null, null, null )] : [];
	IReadOnlyList<Act> ISeating.GetOut( BaseChair chair ) => Speed < 60 && off is { } clip ? [new( clip, null, null, null ) { Leaving = true }] : [];

	// ---- Trouble

	/// <summary>Has it bolt from a noise, unless somebody's got hold of it.</summary>
	internal void Startle( Vector3 from ) { if ( !Ridden ) Scare( from ); }

	internal void Scare( Vector3 from )
	{
		if ( dead || Stays || aboard.IsValid() ) return;
		if ( fled <= 0 ) { Upset?.Invoke( this ); voice?.Frightened( Head ); }
		(scare, fled) = (from, 6 + Game.Random.Float( 0, 5 ));
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( dead || IsProxy ) return;
		Health -= damage.Damage;
		if ( Health <= 0 && Foe.IsPlayer( damage.Attacker ) ) LeadVoice.Current?.Hunted( Saddle.IsValid() );
		if ( Foe.IsPlayer( damage.Attacker ) ) RageLaw.Tell( Health <= 0 ? Deed.KillAnimal : Deed.HurtAnimal, WorldPosition, this );
		cries?.Say( Health <= 0 ? Core.Audio.Topic.Death : damage.Damage > 25 ? Core.Audio.Topic.Agony : Core.Audio.Topic.Pain, Head, 1, 3500 );
		if ( Health > 0 ) { Scare( damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : damage.Origin ); return; }
		Die();
	}

	void Die()
	{
		if ( dead ) return;
		(dead, dying) = (true, 0);
		Upset?.Invoke( this );
		if ( Local( Saddle ) is { } player ) Saddle.Eject( player );
		Unseat( thrown: true );
		GetComponent<BoxCollider>()?.Destroy();
		if ( body.IsValid() ) body.Enabled = false;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( collision.Other.Body is not { } other || !other.IsValid() || other.Mass < 200 ) return;
		var hard = Vector3.Dot( other.Velocity, (WorldPosition - collision.Contact.Point).WithZ( 0 ).Normal );
		if ( hard > 420 ) { Health -= hard * 0.2f; if ( Health <= 0 ) { Die(); return; } }
		if ( hard > 60 ) Scare( collision.Contact.Point );
	}

	// ---- Going along

	protected override void OnFixedUpdate()
	{
		if ( !Ready || Motion is null || !body.IsValid() || IsProxy || dead ) return;
		var solid = Solid;
		if ( !solid && (Told is null || Level is null) ) { (body.Velocity, body.AngularVelocity) = (0, 0); return; }
		var ahead = WorldRotation.Forward.WithZ( 0 ).Normal;
		bool one = !solid, two = !solid;
		if ( solid )
		{
			one = Floor( WorldPosition + ahead * half * 0.9f, out front );
			two = Floor( WorldPosition - ahead * half * 0.9f, out back );
		}
		else front = back = Level.Value;
		standing = one || two;
		if ( !one ) front = back;
		if ( !two ) back = front;
		if ( standing ) ground = (front + back) / 2;
		if ( standing && !placed ) { placed = true; WorldPosition = WorldPosition.WithZ( ground ); Transform.ClearInterpolation(); }

		var going = Rotation.FromYaw( Motion.Yaw ).Forward * Motion.Speed;
		if ( jumping || !standing )
		{
			up -= Gravity * Time.Delta;
			if ( up < 0 && standing && WorldPosition.z <= ground + 2 ) { (jumping, up) = (false, 0); voice?.Jumps( WorldPosition, true ); if ( leap > 0 ) { Motion.Once( moves.Jump.ElementAtOrDefault( 2 ) ); leap = 0; landing = 0.35f; } }
			body.Velocity = going + Vector3.Up * up;
		}
		else
		{
			up = 0;
			body.Velocity = going + Vector3.Up * Math.Clamp( (ground - WorldPosition.z) * 12, -320, 320 );
		}
		body.AngularVelocity = Vector3.Up * (Degrees.Wrap( Motion.Yaw - WorldRotation.Yaw() ).DegreeToRadian() / Time.Delta);
	}

	bool Floor( Vector3 at, out float height )
	{
		var tr = Scene.Trace.Ray( at + Vector3.Up * 34, at - Vector3.Up * (placed ? 30 : 120) ).Radius( 2 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "ragefolk", "vehicle", WorldDoors.Tag ).Run();
		height = tr.Hit ? tr.HitPosition.z : at.z;
		if ( tr.Hit ) underfoot = tr.Surface?.ResourceName;
		return tr.Hit && !tr.StartedSolid && !(jumping && up > 0);
	}

	protected override void OnUpdate()
	{
		if ( !Ready || Motion is null ) return;
		if ( dead ) { Lie(); return; }
		var was = aboard;
		aboard = Local( Saddle );
		if ( aboard is not null )
		{
			if ( IsProxy ) Network.TakeOwnership();
			if ( was != aboard ) { camera.Begin( Motion.Yaw ); heading = Motion.Yaw; }
			camera.Look( aboard, Motion.Yaw, Speed );
			Read( aboard );
		}
		else
		{
			if ( was is not null )
			{
				camera.End();
				if ( was.IsValid() && was.ThirdPerson ) was.EyeAngles = new Angles( camera.Pitch, camera.Yaw, 0 );
				(home, wanted) = (WorldPosition, 0);
			}
			if ( !IsProxy ) Decide();
		}

		var away = Scene.Camera is { } view && view.IsValid() ? view.WorldPosition.Distance( WorldPosition ) : 0;
		if ( away < 1500 ) voice?.Live( Head, Motion.Gait );
		owed += Time.Delta;
		if ( owed < (away > 3600 ? 0.1f : away > 1600 ? 0.05f : away > 800 ? 0.028f : 0) ) return;
		var delta = Math.Min( owed, 0.2f );
		owed = 0;
		landing -= delta;
		Motion.Advance( delta, wanted, heading, aboard is not null ? 1.25f : 1, !Ridden );
		if ( leap == 1 && Motion.Playing == moves.Jump[0] && Motion.Done ) { leap = 2; Motion.Once( moves.Jump[1] ); }
		if ( landing is > -1 and < 0 ) { landing = -2; Motion.Land(); }
		Motion.Collect( layers );
		Rig.Evaluate( layers );
		var slope = standing && !jumping ? MathF.Atan2( back - front, half * 1.8f ).RadianToDegree() : 0;
		pitch = pitch.LerpTo( slope, Math.Min( 1, delta * 9 ) );
		roll = roll.LerpTo( Math.Clamp( Motion.Turning * Speed / 9000, -9, 9 ), Math.Min( 1, delta * 6 ) );
		shown = new Transform( WorldPosition + Vector3.Up * lift, Rotation.From( pitch, Motion.Yaw, -roll ) );
		Renderer.WorldTransform = shown;
		Rig.Apply( Renderer, shown );
		if ( Saddle.IsValid() && (saddleBone >= 0 || Source.Game == Core.Graphics.RageGame.Rdr1) )
			// Goes up and down with the horse's back
			Saddle.GameObject.WorldTransform = new Transform( shown.PointToWorld( SaddlePoint() ) - Vector3.Up * 14, shown.Rotation );
		Clop( away );
	}

	/// <summary>What the player has it do. Like both games' own riders, they point where to go and the horse finds its feet.</summary>
	void Read( PlayerController rider )
	{
		sinceRun += Time.Delta;
		if ( !rider.UseInputControls || ((ISeating)this).Waiting ) { wanted = 0; return; }
		var move = Input.AnalogMove.WithZ( 0 );
		if ( Input.Pressed( "run" ) ) (sprint, sinceRun) = (sinceRun < 0.45f, 0);
		var run = Input.Down( "run" );
		if ( !run && sinceRun > 0.6f || move.Length < 0.1f ) sprint = false;
		wanted = move.Length < 0.1f ? 0 : Motion.SpeedOf( sprint ? 4 : run ? 3 : Input.Down( "walk" ) || Input.Down( "duck" ) ? 1 : 2 );
		if ( move.Length >= 0.1f ) heading = camera.Yaw + MathF.Atan2( move.y, move.x ).RadianToDegree();
		if ( Input.Pressed( "jump" ) ) Jump();
	}

	void Jump()
	{
		if ( jumping || !standing ) return;
		if ( Speed < 90 ) { Motion.Once( moves.Rear ); return; }
		if ( moves.Jump.Length < 3 ) return;
		(jumping, up, leap) = (true, 235, 1);
		voice?.Jumps( WorldPosition, false );
		Motion.Once( moves.Jump[0], 0.06f );
	}

	/// <summary>What it does by itself.</summary>
	void Decide()
	{
		looked -= Time.Delta;
		if ( fled > 0 )
		{
			fled -= Time.Delta;
			wanted = Motion.SpeedOf( 3.3f );
			if ( looked <= 0 ) { looked = 0.3f; var off = (WorldPosition - scare).WithZ( 0 ); heading = Way( off.Length < 1 ? Motion.Yaw : MathF.Atan2( off.y, off.x ).RadianToDegree(), 260 ); }
			if ( fled <= 0 ) (wanted, home, waits) = (0, WorldPosition, 3);
			return;
		}
		if ( Told is { } told ) { (heading, wanted) = told; return; }
		if ( Rider.IsValid() || Stays ) { wanted = 0; return; }
		waits -= Time.Delta;
		if ( waits > 0 )
		{
			// Turns away from whatever it has walked up to
			if ( wanted > 0 && looked <= 0 ) { looked = 0.4f; heading = Way( heading, 90 ); }
			return;
		}
		if ( wanted > 0 ) { (wanted, waits) = (0, 6 + Game.Random.Float( 0, 18 )); return; }
		var back = (home - WorldPosition).WithZ( 0 );
		heading = Way( back.Length > 500 ? MathF.Atan2( back.y, back.x ).RadianToDegree() : Motion.Yaw + Game.Random.Float( -110, 110 ), 160 );
		(wanted, waits) = (Motion.SpeedOf( 1 ), 2 + Game.Random.Float( 0, 4 ));
	}

	float Way( float yaw, float reach )
	{
		var from = WorldPosition + Vector3.Up * 40;
		var (best, furthest) = (yaw, -1f);
		foreach ( var off in new[] { 0f, 25, -25, 55, -55, 90, -90, 180 } )
		{
			var ahead = Rotation.FromYaw( yaw + off ).Forward;
			var tr = Scene.Trace.Ray( from, from + ahead * reach ).Radius( 12 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", WorldDoors.Tag ).Run();
			if ( !tr.Hit ) return yaw + off;
			if ( tr.Distance > furthest ) (best, furthest) = (yaw + off, tr.Distance);
		}
		return best;
	}

	/// <summary>Goes down on its side and stays there a while.</summary>
	void Lie()
	{
		dying += Time.Delta;
		if ( dying > 25 && !IsProxy ) { GameObject.Destroy(); return; }
		if ( dying > 1.5f ) return;
		var share = Math.Clamp( dying / 0.8f, 0, 1 );
		var over = Rotation.FromYaw( Motion.Yaw ) * Rotation.FromRoll( 84 * share * share );
		Rig.Evaluate( layers );
		var place = new Transform( WorldPosition.WithZ( ground ) + Vector3.Up * (lift + half * 0.36f * share), over );
		Renderer.WorldTransform = place;
		Rig.Apply( Renderer, place );
	}

	void Clop( float away )
	{
		var gait = Motion.Gait;
		if ( gait < 0 || away > 1800 || jumping || !Saddle.IsValid() ) return;
		var beats = gait == 1 ? 2 : 4;
		var now = MathF.Floor( Motion.Phase * beats );
		if ( now != beat ) voice?.Step( WorldPosition, gait, underfoot );
		beat = now;
	}

	int ICameraModifier.CameraOrder => 10;

	void ICameraModifier.ModifyCamera( CameraComponent view, ref CameraView seen )
	{
		if ( !Ready || !aboard.IsValid() || !aboard.ThirdPerson || Scene.Camera != view || RageCutscenePlayer.Playing( Scene ) ) return;
		camera.Show( ref seen, Scene, WorldPosition + Vector3.Up * 88, 165, Speed, GameObject, aboard.GameObject.Root );
	}
}
