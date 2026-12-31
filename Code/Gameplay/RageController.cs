using RageMounts.Core.Driving;
using RageMounts.Core.Animation;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Plays as a character from one of the games while it exists. The character is a <see cref="RagePawn"/>, not s&amp;box's
/// player, who is put away where they stand: not drawn, holding nothing and not moving by itself. They're only kept
/// because Sandbox knows people by them, so the Q menu, damage, chairs and saves go through them. Removing this
/// brings them back as they were.
/// </summary>
[Title( "RAGE Controller" ), Category( "RAGE" ), Icon( "videogame_asset" )]
public sealed class RageController : Component, ICameraModifier, Component.IDamageable.IEvents
{
	/// <summary>Where each game's camera sits behind the character, in inches back, right and up from their shoulders.</summary>
	sealed record Framing( Vector3 Camera, Vector3 Close, float Fov, float Lag );

	static readonly Framing Gta = new( new( 145, 18, 10 ), new( 62, 24, 6 ), 50, 9 );
	static readonly Framing Rdr = new( new( 120, 24, 6 ), new( 52, 26, 4 ), 45, 8 );

	public string Mount { get; set; }
	public string Character { get; set; }

	PlayerController player;
	RagePawn pawn;
	RageArms arms;
	LeadVoice talk;
	Cover cover;
	Special special;
	RageAway away;
	/// <summary>Whether s&amp;box's player is out of sight, and the view they had.</summary>
	bool hidden, third;
	Vector3 boom, pivot;
	float fov;
	bool crouch;
	/// <summary>Seconds since Run was last pressed, and whether the last press came soon after the one before.</summary>
	float sinceRun = 10;
	/// <summary>How much longer they can sprint, from 0 to 1, and whether they've overdone it.</summary>
	float breath = 1;
	bool winded;
	bool sprint;
	BaseChair seat;
	float seated;
	/// <summary>What the seat is on, if it's one of the games' own, and how far they are with getting in or out of it.</summary>
	ISeating seating;
	Component seatOn;
	readonly Queue<Act> acts = [];
	float acting, reaching, ground;
	bool leaving;
	Transform from;
	readonly List<Layer> sitting = [];

	Framing Style => Mount is "rdr1" or "rdr2" ? Rdr : Gta;
	RageGameMount Source => Sandbox.Mounting.Directory.Get( Mount ) as RageGameMount;

	// After the player's own view, before weapons and screen effects
	int ICameraModifier.CameraOrder => firstPerson ? 15 : 5;
	bool firstPerson, eyeReady;
	float sightBlend;
	Vector3 eyePosition;

	protected override void OnEnabled()
	{
		player = GetComponent<PlayerController>();
		if ( player.IsValid() ) _ = Begin();
	}

	/// <summary>Whether there's something to watch, and nothing to do meanwhile.</summary>
	bool Watching => RageCutscenePlayer.Playing( Scene ) || RageMission.Holds;

	/// <summary>Whoever is being played here now, or null.</summary>
	internal static RageController Current { get; private set; }
	internal RageArms Arms => arms;
	internal Cover Cover => cover;
	internal bool Crouched => pawn.IsValid() && pawn.Motion.Crouched;
	/// <summary>How fast they're going on foot, and which way.</summary>
	internal Vector3 Moving => pawn.IsValid() ? pawn.Velocity : 0;

	/// <summary>How much the view shakes, from something going off nearby.</summary>
	static float shaking;
	internal static void Shake( float hard ) => shaking = Math.Max( shaking, hard );

	protected override void OnDisabled()
	{
		if ( Current == this ) Current = null;
		arms?.Remove();
		arms = null;
		talk?.Remove();
		talk = null;
		special?.Remove();
		special = null;
		minimap.Close();
		vitals?.Close();
		pawn?.GameObject?.Destroy();
		pawn = null;
		away?.Destroy();
		away = null;
		if ( !hidden || !player.IsValid() ) return;
		hidden = false;
		Draw( true );
		player.ThirdPerson = third;
		if ( player.Body.IsValid() ) player.Body.Velocity = 0;
	}

	async Task Begin()
	{
		// Mounts it if it isn't already, and waits for its files to be indexed
		if ( await Sandbox.Mounting.Directory.Mount( Mount ) is not RageGameMount { IsMounted: true } source || !await source.PrepareAsync() ) { Log.Warning( $"RAGE controller: '{Mount}' couldn't be mounted, so you're still yourself" ); return; }
		var names = string.IsNullOrWhiteSpace( Character ) ? source.DefaultCharacters : [Character, .. source.DefaultCharacters];
		var path = names.Select( x => RageGameMount.ModelPath( source, x ) ).FirstOrDefault( x => x is not null );
		var model = path is null ? null : await Model.LoadAsync( path );
		// It can be switched off again while the model loads
		if ( !this.IsValid() || !Active || !player.IsValid() ) return;
		if ( model is not { IsError: false } ) { Log.Warning( $"RAGE controller: no character could be loaded from {source.Title}, so you're still yourself" ); return; }

		var made = await RagePawn.Create( Scene, Mount, model, player.WorldPosition, player.EyeAngles.yaw );
		if ( !this.IsValid() || !Active || !player.IsValid() ) { made?.GameObject?.Destroy(); return; }
		if ( made is null ) { Log.Warning( $"RAGE controller: {source.Title} has no way for '{Character}' to move, so you're still yourself" ); return; }
		pawn = made;
		pawn.Place( player.WorldPosition, player.EyeAngles.yaw );
		pawn.Landed = ( height, velocity ) =>
		{
			// Sandbox takes health for long falls when its player says they landed
			if ( player.IsValid() ) PlayerController.IEvents.PostToGameObject( player.GameObject, x => x.OnLanded( height, velocity ) );
		};
		var who = names.First( x => RageGameMount.ModelPath( source, x ) is not null );
		arms = new RageArms( pawn, player, source, who );
		talk = new LeadVoice( pawn, player, source, who );
		special = Special.Of( source, who, Scene );
		if ( special is not null ) arms.Killed = special.Killed;
		pawn.Actor.Arms = arms;
		cover = new Cover( pawn, arms, source );
		vitals = new Vitals( source );
		Current = this;
		PutAway();
		(boom, fov) = (Style.Camera, Style.Fov);
		pivot = Shoulders;
		source.Say( $"playing as {pawn.Renderer.Model.Name}, with {pawn.Motion.Playing} to stand" );
	}

	void PutAway()
	{
		(hidden, third) = (true, player.ThirdPerson);
		player.UpdateDucking( false );
		away = player.GameObject.AddComponent<RageAway>();
		away.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		Hide();
	}

	/// <summary>
	/// Keeps s&amp;box's player out of sight and their hands empty, whatever they're given. Nothing here is a setting of
	/// theirs, so a game saved meanwhile doesn't have an invisible player in it.
	/// </summary>
	void Hide()
	{
		Draw( false );
		if ( player.GetComponent<BaseInventoryComponent>() is { ActiveItem: not null } held ) held.Switch( null, true );
		player.ThirdPerson = true;
	}

	void Draw( bool shown )
	{
		foreach ( var renderer in player.GetComponentsInChildren<ModelRenderer>( true ) )
			if ( renderer.SceneObject.IsValid() ) renderer.SceneObject.RenderingEnabled = shown;
	}

	/// <summary>What has to be looked at before anything else that frame gets to see the keys and the mouse.</summary>
	internal void Early()
	{
		if ( player.IsValid() && pawn.IsValid() && away.IsValid() ) arms?.Dial( player.UseInputControls && !Watching );
	}

	protected override void OnUpdate()
	{
		if ( !player.IsValid() || !pawn.IsValid() || !away.IsValid() ) return;
		Hide();
		if ( player.UseInputControls && !Watching && (Mount is "gtav" or "rdr2") && Input.Keyboard.Pressed( "V" ) )
		{
			firstPerson = !firstPerson;
			eyeReady = false;
			sightBlend = 0;
		}
		talk.Update();
		Excel();
		Show();
		if ( player.GetComponentInParent<BaseChair>() is { } chair ) { cover.Drop(); Sit( chair ); return; }
		if ( seat is not null ) GetUp();
		if ( leaving ) { Leave(); return; }

		// Noclip and the like still move s&box's player, and take the character with them
		if ( player.Mode is not RageAway && player.Mode is { } other && other.Score( player ) > away.Score( player ) )
		{
			cover.Drop();
			pawn.Float( player.WorldPosition, player.EyeAngles.yaw );
			away.Placed = null;
			return;
		}

		if ( away.Taken is { Length: > 60 } push ) { cover.Drop(); pawn.Throw( push ); }
		// Something else put them somewhere, such as a respawn or a portal
		if ( away.Placed is { } last && player.WorldPosition.Distance( last ) > 80 + pawn.Velocity.Length * 0.1f ) { cover.Drop(); pawn.Place( player.WorldPosition, player.EyeAngles.yaw ); }

		var control = player.UseInputControls && !Watching;
		arms.Update( control, pawn.Motion.State is Locomotion.Doing.Leaping or Locomotion.Doing.Airborne or Locomotion.Doing.Landing );
		// They look where the player does
		if ( pawn.Actor is { } actor ) actor.Regards = pawn.WorldPosition + Vector3.Up * 62 + player.EyeAngles.ToRotation().Forward * 4000;
		pawn.Advance( Behind( Read(), control ), Time.Delta );
		cover.Fade( Time.Delta );
		if ( control ) arms.Draw();
		player.WorldPosition = pawn.WorldPosition;
		(away.Placed, away.Velocity) = (pawn.WorldPosition, pawn.Velocity);
	}

	/// <summary>The map in the corner, and how they are.</summary>
	void Show()
	{
		var red = Source.Game is Core.Graphics.RageGame.Rdr1 or Core.Graphics.RageGame.Rdr2;
		vitals.Breath = breath;
		vitals.Ability = special?.Left ?? (red ? arms.EyeLeft : -1);
		vitals.Using = special?.On ?? red && arms.Focused;
		vitals.Update();
		if ( Watching ) return;
		var mapped = minimap.Draw( Scene, pawn.WorldPosition, (!seat.IsValid() ? pawn.Facing : seating?.Carrier is { } carrier && carrier.IsValid() ? carrier.WorldRotation : seat.WorldRotation).Yaw(), vitals.Around );
		vitals.Draw( Scene.Camera, mapped );
		arms.ShowsEye = !vitals.HasAbility;
		if ( special is not null ) special.ShowsLeft = !vitals.HasAbility;
	}
	Vitals vitals;

	/// <summary>What only this one of them can do, if there is anything.</summary>
	void Excel()
	{
		if ( special is null ) return;
		var chair = player.GetComponentInParent<BaseChair>();
		var car = chair.IsValid() ? chair.GetComponentInParent<RageVehicle>() : null;
		if ( !car.IsValid() || !car.Drives( chair ) ) car = null;
		if ( Watching ) special.Stop();
		special.Update( player.UseInputControls && !Watching, car, chair.IsValid() );
		arms.Harder = special.Harder;
		if ( !Watching && player.UseInputControls ) special.Draw( car, chair.IsValid() );
	}

	// Trevor can't be hurt, or die, while he's lost it
	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent e ) { if ( special is { Unhurt: true } && Mine( e.Victim ) ) e.Cancelled = true; }
	void IDamageable.IEvents.OnDying( IDamageable.DyingEvent e ) { if ( special is { Unhurt: true } && Mine( e.Victim ) ) e.Cancelled = true; }
	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent e ) { if ( special is not null && Mine( e.Victim ) ) special.Hurt( e.AcceptedDamage ); }
	bool Mine( GameObject victim ) => !IsProxy && player.IsValid() && victim == player.GameObject;

	/// <summary>Has them take cover or leave it with a key, and move behind it as long as they're there.</summary>
	Wish Behind( Wish wish, bool control )
	{
		if ( Watching ) { cover.Drop(); return wish; }
		var view = player.EyeAngles.ToRotation();
		var keys = control ? Input.AnalogMove.WithZ( 0 ) : 0;
		var move = Rotation.FromYaw( view.Yaw() ) * keys;
		if ( control && Input.Keyboard.Pressed( "X" ) )
		{
			if ( cover.On ) cover.Leave();
			else if ( cover.Take( move, view ) ) crouch = false;
		}
		return cover.Steer( wish, move, view, Input.Down( "run" ), Time.Delta );
	}

	/// <summary>Puts the character somewhere else on the map.</summary>
	/// <param name="yaw">Which way they face, or null if that stays.</param>
	internal void Put( Vector3 position, float? yaw = null )
	{
		if ( !pawn.IsValid() || !away.IsValid() ) return;
		// They needn't finish getting out of whatever it was first
		leaving = false;
		acts.Clear();
		cover.Drop();
		pawn.Place( position, yaw ?? pawn.Yaw );
		away.Placed = position;
	}

	/// <summary>Turns keys or a stick into what they'd do in either game.</summary>
	Wish Read()
	{
		sinceRun += Time.Delta;
		// Not while a menu has the keyboard or a cutscene is on
		if ( !player.UseInputControls || Watching ) return new( pawn.Yaw, 0, crouch, false );

		var move = Input.AnalogMove.WithZ( 0 );
		var amount = move.Length;
		if ( Input.Pressed( "duck" ) ) crouch = !crouch;
		if ( Input.Pressed( "run" ) ) (sprint, sinceRun) = (sinceRun < 0.45f, 0);
		var run = Input.Down( "run" );
		// Tapping it sprints for as long as the tapping goes on
		if ( !run && sinceRun > 0.55f || amount < 0.1f ) sprint = false;

		// Nobody sprints with their sights on something
		var pointing = arms.Pointing;
		if ( pointing ) sprint = false;
		// In Red Dead Redemption 2 they can't do it forever, and once they're out of breath they need some of it back first
		if ( Mount == "rdr2" )
		{
			breath = Math.Clamp( breath + Time.Delta * (sprint ? -1 / 28f : amount < 0.1f ? 1 / 10f : 1 / 18f), 0, 1 );
			winded = breath <= 0 || winded && breath < 0.2f;
			sprint &= !winded;
		}
		var pace = amount < 0.1f ? 0 : sprint ? 3 : run || Input.UsingController && amount > 0.85f ? 2 : 1;
		if ( pace == 3 ) crouch = false;
		var jump = Input.Pressed( "jump" );
		if ( jump && crouch ) (crouch, jump) = (false, false);
		var yaw = amount < 0.1f ? pawn.Yaw : player.EyeAngles.yaw + MathF.Atan2( move.y, move.x ).RadianToDegree();
		return new( yaw, pace, crouch, jump && !pointing, pointing || firstPerson && !sprint ? player.EyeAngles.yaw : null );
	}

	/// <summary>Seats keep s&amp;box's player, so the character goes wherever it's put and sits there.</summary>
	void Sit( BaseChair chair )
	{
		if ( seat != chair )
		{
			(seat, seated, crouch, leaving) = (chair, 0, false, false);
			seatOn = chair.GetComponentsInParent<Component>().FirstOrDefault( x => x is ISeating );
			seating = seatOn as ISeating;
			// Nobody has another game's way of getting in, so they're just there
			foreign = seatOn is RageBody { Mount: { } from } && from != Mount;
			Begin( foreign ? null : seating?.GetIn( chair ) );
			if ( seating is not null ) seating.Waiting = acts.Count > 0;
		}
		seated += Time.Delta;
		var place = player.WorldTransform.WithScale( 1 );
		pawn.WorldPosition = place.Position;
		away.Placed = null;
		if ( Act() ) return;
		if ( seating is not null )
		{
			seating.Waiting = false;
			if ( seating.Look( chair ) is { } look )
			{
				if ( foreign )
				{
					var on = seatOn is RageVehicle { Spec.Kind: not VehicleKind.Bike } ? SittingPose : AstridePose ?? SittingPose;
					sitting.Clear();
					if ( on is not null ) sitting.Add( new( on, seated % on.Duration, 1, false, 0 ) );
					pawn.Actor.Do( look.Place, look.Hips ?? look.Place.PointToLocal( chair.WorldPosition ) + Vector3.Up * 6, sitting );
					return;
				}
				if ( Source.Game != Core.Graphics.RageGame.Rdr1 || seating.Open is not { } around ) { pawn.Actor.Do( look.Place, look.Hips, look.Layers ); return; }
				var control = player.UseInputControls && !Watching;
				arms.Update( control, false, (around, look.Place.Rotation.Yaw()) );
				around.Close = Aiming && control;
				pawn.Actor.Ride( look.Place, look.Hips, look.Layers );
				if ( control ) arms.Draw();
				return;
			}
		}
		if ( SittingPose is not { } pose ) return;
		sitting.Clear();
		sitting.Add( new( pose, seated % pose.Duration, 1, false, 0 ) );
		pawn.Actor.Do( place, Vector3.Up * 18, sitting );
	}

	/// <summary>Sandbox puts its player down beside the seat at once. The character takes as long as the game has them take.</summary>
	void GetUp()
	{
		var chair = seat;
		seat = null;
		if ( seating is not null ) seating.Waiting = false;
		Begin( seatOn.IsValid() && chair.IsValid() && !foreign ? seating?.GetOut( chair ) : null );
		leaving = acts.Count > 0;
		if ( !leaving ) pawn.Place( player.WorldPosition, player.EyeAngles.yaw );
	}

	void Leave()
	{
		away.Velocity = 0;
		if ( seatOn.IsValid() && Act() )
		{
			var hips = pawn.Renderer.WorldTransform.PointToWorld( pawn.Actor.Rig.Hips );
			pawn.WorldPosition = hips.WithZ( ground );
			player.WorldPosition = pawn.WorldPosition;
			away.Placed = pawn.WorldPosition;
			return;
		}
		leaving = false;
		acts.Clear();
		// Facing the way the last of it left them
		pawn.Place( player.WorldPosition, pawn.Renderer.WorldRotation.Yaw() + pawn.Actor.Rig.Facing );
		away.Placed = pawn.WorldPosition;
	}

	void Begin( IReadOnlyList<Act> what )
	{
		acts.Clear();
		foreach ( var act in what ?? [] ) acts.Enqueue( act );
		acting = 0;
		from = pawn.Renderer.WorldTransform;
		ground = player.WorldPosition.z;
		reaching = 0;
		if ( acts.Count == 0 || acts.Peek().Leaving ) return;
		var tr = Scene.Trace.Ray( pawn.WorldPosition + Vector3.Up * 30, pawn.WorldPosition - Vector3.Up * 60 ).IgnoreGameObjectHierarchy( seatOn.GameObject ).WithoutTags( "player", "trigger", WorldDoors.Tag ).Run();
		ground = tr.Hit ? tr.HitPosition.z : pawn.WorldPosition.z;
		reaching = 0.35f;
	}

	/// <summary>Carries on with getting in or out. False once there's nothing left of it.</summary>
	bool Act()
	{
		if ( acts.Count == 0 || !seatOn.IsValid() ) { acts.Clear(); return false; }
		var act = acts.Peek();
		acting += Time.Delta * 1.15f;
		act.During?.Invoke( Math.Clamp( acting / act.Clip.Duration, 0, 1 ) );
		pawn.Actor.Do( act, acting, seatOn.WorldTransform.WithScale( 1 ), ground );
		if ( reaching > 0 )
		{
			// They step up to it from wherever they were
			reaching -= Time.Delta;
			var share = Math.Clamp( reaching / 0.35f, 0, 1 );
			var to = pawn.Renderer.WorldTransform;
			pawn.Actor.Show( new Transform( Vector3.Lerp( to.Position, from.Position, share * share ), Rotation.Slerp( to.Rotation, from.Rotation, share * share ) ) );
		}
		if ( acting < act.Clip.Duration ) return true;
		acts.Dequeue();
		acting = 0;
		return acts.Count > 0;
	}

	RageClip SittingPose => sit ??= Source is { } source ? source.ReadClip( source.Sitting.File, source.Sitting.Name ) : null;
	RageClip sit;
	/// <summary>How they sit on a motorbike, or on a horse if their game has none.</summary>
	RageClip AstridePose => astride ??= Source is { Astride: { File: { } file, Name: { } name } } source ? source.ReadClip( file, name ) : null;
	RageClip astride;
	/// <summary>Whether what they're sitting in is from another game than they are, whose animations they can't use.</summary>
	bool foreign;
	readonly RageMinimap minimap = new();

	bool Aiming => arms is { CanAim: true } && Input.Down( "attack2" );
	Vector3 Shoulders => pawn.WorldPosition + Vector3.Up * (pawn.Height - 12);
	void See( bool shown ) { pawn.Renderer.RenderOptions.Game = shown; if ( arms is not null ) arms.Seen = shown; }

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( IsProxy || !player.IsValid() || !pawn.IsValid() || Scene.Camera != camera ) return;
		if ( firstPerson && !Watching && arms is { Scoped: false } && pawn.Actor?.Rig is { } rig )
		{
			var ride = seat.IsValid();
			var look = ride && seating?.Open is { } chase ? Rotation.From( chase.Pitch, chase.Yaw, 0 ) : player.EyeAngles.ToRotation();
			var anchor = rig.Head >= 0 ? pawn.Renderer.WorldTransform.PointToWorld( rig.Bone( rig.Head ).Position ) : Shoulders + Vector3.Up * 7;
			if ( ride && seatOn is RageVehicle ) anchor = seat.WorldPosition + Vector3.Up * 41;
			else if ( ride && seatOn is RageAnimal ) anchor = seat.WorldPosition + Vector3.Up * 45;
			anchor += look.Forward * (ride ? 2 : 3) + Vector3.Up * 2;
			var blend = 1 - MathF.Exp( -Time.Delta * (ride ? 32 : 19) );
			eyePosition = !eyeReady || eyePosition.Distance( anchor ) > 20 ? anchor : Vector3.Lerp( eyePosition, anchor, blend );
			eyeReady = true;
			sightBlend = sightBlend.LerpTo( Aiming && !ride ? 1 : 0, 1 - MathF.Exp( -Time.Delta * 14 ) );
			(view.Position, view.Rotation, view.FieldOfView) = (eyePosition, look, (ride ? 76 : 72) - 19 * sightBlend);
			away.Look = new Transform( eyePosition, look );
			pawn.Renderer.RenderOptions.Game = false;
			arms.Seen = !ride;
			if ( !ride ) arms.EyeView( eyePosition, look, sightBlend );
			return;
		}
		eyeReady = false;
		// Seats and vehicles bring their own view
		if ( seat is not null || RageCutscenePlayer.Playing( Scene ) ) { pivot = Shoulders; See( true ); return; }

		var ease = 1 - MathF.Exp( -Time.Delta * 7 );
		var fast = pawn.Motion.Pace > 2.5f;
		var close = Aiming && player.UseInputControls;
		var usual = close ? Style.Close : Style.Camera * (fast ? 1.12f : 1f);
		// Over the shoulder that's nearer the end of what they hide behind
		boom = Vector3.Lerp( boom, cover.On ? usual.WithY( usual.y * cover.Side ) : usual, ease );
		fov = fov.LerpTo( close ? Style.Fov - 12 : fast ? Style.Fov + 5 : Style.Fov, ease );

		// It trails them slightly, but never far enough to lose them
		var target = Shoulders;
		pivot = Vector3.Lerp( pivot, target, 1 - MathF.Exp( -Time.Delta * Style.Lag * (close ? 3 : 1) ) );
		if ( (pivot - target).Length > 40 ) pivot = target + (pivot - target).Normal * 40;

		var rotation = player.EyeAngles.ToRotation();
		shaking = shaking.LerpTo( 0, Math.Min( 1, Time.Delta * 5 ) );
		if ( arms.Scoped )
		{
			// Right behind the scope, with nothing of them in the way
			var eyes = pawn.WorldPosition + Vector3.Up * (pawn.Height - 7);
			(view.Position, view.Rotation, view.FieldOfView) = (eyes, rotation, arms.ScopeFov);
			away.Look = new Transform( eyes, rotation );
			(pivot, fov) = (Shoulders, Style.Fov - 12);
			See( false );
			return;
		}
		var wanted = pivot + rotation.Backward * boom.x + rotation.Right * boom.y + rotation.Up * boom.z;
		var tr = Scene.Trace.FromTo( target, wanted ).Radius( 6 ).IgnoreGameObjectHierarchy( pawn.GameObject ).IgnoreGameObjectHierarchy( player.GameObject.Root ).WithoutTags( "player", "trigger", WorldDoors.Tag ).Run();
		view.Position = tr.EndPosition;
		view.Rotation = shaking < 0.005f ? rotation : rotation * Rotation.From( Game.Random.Float( -2.2f, 2.2f ) * shaking, Game.Random.Float( -1.6f, 1.6f ) * shaking, Game.Random.Float( -2.5f, 2.5f ) * shaking );
		view.FieldOfView = fov;
		// Backed into a corner, the inside of their head is no use to anyone
		See( view.Position.Distance( target ) > 22 );

		// What the Q menu spawns at and Use reaches for is what the middle of the screen shows, from beside the character
		var along = Math.Max( 0, (target - view.Position).Dot( rotation.Forward ) );
		away.Look = new Transform( view.Position + rotation.Forward * along, rotation );
	}
}

/// <summary>What s&amp;box's player does while someone else is being played: nothing. They go where they're put.</summary>
[Hide]
public sealed class RageAway : Sandbox.Movement.MoveMode
{
	/// <summary>Where the character is looking from, which is what this player uses and spawns things by.</summary>
	public Transform? Look { get; set; }
	public Vector3 Velocity { get; set; }
	public Vector3? Placed { get; set; }
	Vector3 after, taken;

	/// <summary>How hard the game has pushed them since this was last asked, such as with an explosion.</summary>
	public Vector3 Taken { get { var push = taken; taken = 0; return push; } }

	/// <summary>Above walking, ladders and water, below noclip and chairs.</summary>
	public override int Score( PlayerController controller ) => 500;
	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => 0;
	public override Transform CalculateEyeTransform() => Look ?? base.CalculateEyeTransform();

	public override void UpdateRigidBody( Rigidbody body )
	{
		body.Gravity = false;
		(body.LinearDamping, body.AngularDamping) = (0, 1);
	}

	public override void OnModeBegin() => (after, taken) = (Controller.Body.Velocity, 0);

	/// <summary>Physics only changes their speed between this and <see cref="PostPhysicsStep"/>, so anything else did it on purpose.</summary>
	public override void AddVelocity()
	{
		var body = Controller.Body;
		var push = body.Velocity - after;
		if ( push.Length > 60 ) taken += push;
		body.Velocity = Velocity;
	}

	public override void PostPhysicsStep() => after = Controller.Body.Velocity;

	/// <summary>Nobody sees them, and there may be no body to turn.</summary>
	protected override void OnRotateRenderBody( SkinnedModelRenderer renderer ) { }
}
