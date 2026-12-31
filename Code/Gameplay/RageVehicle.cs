using RageMounts.Core.Animation;
using RageMounts.Core.Driving;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// A car, motorbike or wagon from one of the games, that drives by its game's own figures. Use gets in and out, the
/// movement keys drive, jump is the handbrake and reload the horn. A wagon goes as fast as its horses do: Run makes them gallop.
/// </summary>
[Title( "RAGE Vehicle" ), Category( "RAGE" ), Icon( "directions_car" )]
public sealed class RageVehicle : RageBody, Component.IPressable, Component.ICollisionListener, Component.IDamageable, ICameraModifier, ISeating
{
	/// <summary>How much more it can take before it blows up.</summary>
	[Property] public float Health { get; set; } = 1000;
	/// <summary>Whether it has, and won't be going anywhere.</summary>
	[Sync, Change( nameof( Blacken ) )] public bool Wrecked { get; set; }

	/// <summary>Which of the colours it comes in this one is painted, from 1. Picked for it when it's spawned.</summary>
	[Property, Sync, Change( nameof( Repaint ) )] public string Paint { get; set; }

	/// <summary>A door, and everything that turns with it.</summary>
	internal sealed class Hinge
	{
		public List<(string Bone, Transform Bind)> Parts = [];
		public Vector3 At;
		/// <summary>Which way it opens, and how far, in degrees.</summary>
		public float Opens, Open, Wanted, Was, Shown = -1;
	}

	internal sealed class Seat
	{
		public BaseChair Chair;
		/// <summary>Where someone's hips go, on the model.</summary>
		public Vector3 Hips;
		public bool Driver, Left, Rear;
		public Hinge Door;
		public RiderMoves Moves;
		/// <summary>One of the game's own people, sitting here.</summary>
		public RagePerson Rider;
		public readonly List<Layer> Layers = [];
	}

	internal VehicleSpec Spec { get; private set; }
	internal Chassis Chassis { get; private set; }
	internal Rigidbody Body { get; private set; }
	internal List<Seat> Seats { get; } = [];
	/// <summary>The horses in front of a wagon.</summary>
	RageTeam team;
	/// <summary>What turns with the front wheels: the pole and axle of a wagon, or the forks of a bike.</summary>
	readonly List<(string Bone, Transform Bind)> turning = [];
	readonly List<Hinge> doors = [];
	Vector3 pivot;

	/// <summary>How whoever drives has the controls. The player's own keys when they do.</summary>
	internal Controls Controls { get; set; }
	/// <summary>Set by the traffic while it's keeping this in its lane.</summary>
	internal bool Railed { get; private set; }
	/// <summary>Something ran into it, or somebody took it.</summary>
	internal Action<RageVehicle> Disturbed { get; set; }
	bool ISeating.Waiting { get; set; }
	GameObject ISeating.Carrier => GameObject;

	float resting, looked;
	bool asleep;
	[Sync] float Turned { get; set; }
	readonly ChaseCamera camera = new( settles: true );
	PlayerController aboard;
	/// <summary>The player who's in it, or null.</summary>
	internal PlayerController Aboard => aboard.IsValid() ? aboard : null;
	VehicleVoice voice;
	float banged;

	bool IsWagon => Spec.Kind == VehicleKind.Wagon;
	/// <summary>Inches a second forwards.</summary>
	/// <summary>Whether whoever is in a seat has the wheel or the reins.</summary>
	internal bool Drives( BaseChair chair ) => chair.IsValid() && Seats.Any( x => x.Driver && x.Chair == chair );
	/// <summary>How much quicker than usual it answers to the wheel.</summary>
	internal float Nimble { set { if ( Chassis is not null ) Chassis.Nimble = value; } }
	internal float Speed => Body.IsValid() ? Vector3.Dot( Body.Velocity, WorldRotation.Forward ) : 0;
	/// <summary>How far ahead of and behind its middle it reaches, horses included.</summary>
	internal float Nose => (team?.Reach ?? 0) > Rig.Shell.Maxs.x ? team.Reach : Rig.Shell.Maxs.x;
	internal float Tail => -Rig.Shell.Mins.x;
	internal float Width => Rig.Shell.Size.y;

	private protected override async Task<bool> Learn( Model model, RageRig rig )
	{
		var source = Source;
		Spec = source.SpecOf( Named );
		var bones = model.Bones.AllBones;
		void Place( Vector3 hips, bool driver, bool rear, string door ) => Seats.Add( new() { Hips = hips, Driver = driver, Rear = rear, Left = hips.y > -1, Door = Hang( model, door ) } );
		if ( Spec.Seat is { } seat )
		{
			var hips = new Vector3( seat.Ahead, seat.Left, seat.Up + 0.07f ) * Core.RageAxes.InchesPerMetre;
			Place( hips, true, false, "lf_door_joint" );
			Place( hips.WithY( -hips.y ), false, false, "rt_door_joint" );
			// The doors of a coach are for whoever's inside it
			if ( IsWagon ) foreach ( var x in Seats ) x.Door = null;
		}
		else
			foreach ( var (bone, driver, rear, door) in new[] { ("seat_dside_f", true, false, "door_dside_f"), ("seat_f", true, false, null), ("seat_pside_f", false, false, "door_pside_f"), ("seat_dside_r", false, true, "door_dside_r"), ("seat_pside_r", false, true, "door_pside_r"), ("seat_r", false, true, null) } )
				if ( bones.FirstOrDefault( x => x.Name.Equals( bone, StringComparison.OrdinalIgnoreCase ) ) is { } found ) Place( found.LocalTransform.Position + Vector3.Up * 2.4f, driver, rear, door );
		if ( Seats.Count == 0 ) Place( rig.Shell.Center + new Vector3( 0, rig.Shell.Size.y * 0.2f, 0 ), true, false, null );
		if ( !Seats[0].Driver ) Seats[0].Driver = true;
		await GameTask.RunInThreadAsync( () => { foreach ( var x in Seats ) x.Moves = RiderMoves.Read( source, Spec, x.Driver, x.Left, x.Rear ); } );
		if ( this.IsValid() && Spec.Horses > 0 ) team = await RageTeam.Create( this, model, Spec );
		return true;
	}

	Hinge Hang( Model model, string name )
	{
		if ( name is null || model.Bones.AllBones.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) is not { } bone ) return null;
		var door = new Hinge { At = bone.LocalTransform.Position, Opens = bone.LocalTransform.Position.y > 0 ? -68 : 68 };
		Gather( model, bone, door.Parts );
		doors.Add( door );
		return door;
	}

	/// <summary>Finds a bone and all that hang from it.</summary>
	static void Gather( Model model, BoneCollection.Bone bone, List<(string, Transform)> into )
	{
		into.Add( (bone.Name, bone.LocalTransform) );
		foreach ( var child in model.Bones.AllBones ) if ( child.Parent == bone ) Gather( model, child, into );
	}

	private protected override void Assemble( Model model )
	{
		GameObject.Tags.Add( "vehicle" );
		if ( !IsProxy && string.IsNullOrEmpty( Paint ) && Source.Paint.Some( Named, 24 ).Count is > 0 and var colours ) Paint = $"Paint {Game.Random.Int( 1, colours )}";

		var collider = Add<ModelCollider>();
		collider.Model = model;
		collider.Enabled = true;
		var balance = ModelFactory.ToVector( Source.Axes.Position( Spec.Handling.Balance ) );
		Body = Add<Rigidbody>();
		if ( Source.Game == Core.Graphics.RageGame.GtaIv ) Body.EnhancedCcd = true;
		(Body.MassOverride, Body.OverrideMassCenter, Body.MassCenterOverride) = (Spec.Handling.Mass, true, balance);
		(Body.Gravity, Body.LinearDamping, Body.AngularDamping) = (false, 0, 0.05f);
		Body.Enabled = true;

		var wheels = new List<Chassis.Wheel>();
		foreach ( var (bone, (middle, radius)) in Rig.Wheels ?? new Dictionary<string, (Vector3, float)>() )
		{
			// GTA IV calls them wheel_lf, wheel_rr and so on, Red Dead wheel_fr_lf_joint
			var front = bone.Contains( "_fr_" ) || bone.EndsWith( "f" );
			var rest = model.Bones.AllBones.First( x => x.Name == bone ).LocalTransform;
			wheels.Add( new() { Bone = bone, Rest = rest, Radius = radius, Front = front && Spec.Horses != 1, Left = middle.y > 0 } );
		}
		if ( Spec.Horses == 1 )
		{
			// What holds the front of a cart up is its horse
			var ahead = team?.Reach is > 0 and var reach ? reach - 55 : Rig.Shell.Maxs.x;
			foreach ( var side in new[] { 1, -1 } ) wheels.Add( new() { Rest = new Transform( new Vector3( ahead, side * 14, 12 ) ), Radius = 12, Front = true, Left = side > 0 } );
		}
		else if ( wheels.Count == 0 )
			foreach ( var x in new[] { Rig.Shell.Maxs.x * 0.7f, Rig.Shell.Mins.x * 0.7f } )
				foreach ( var side in new[] { 1, -1 } ) wheels.Add( new() { Rest = new Transform( new Vector3( x, side * Rig.Shell.Maxs.y * 0.7f, Rig.Shell.Mins.z + 10 ) ), Radius = 14, Front = x > 0, Left = side > 0 } );
		Chassis = new Chassis( Spec.Handling, wheels, balance );

		foreach ( var name in IsWagon ? ["yoke_joint", "axle_fr_joint"] : Spec.Kind == VehicleKind.Bike ? new[] { "forks_u" } : [] )
			if ( Spec.Horses != 1 && model.Bones.AllBones.FirstOrDefault( x => x.Name == name ) is { } bone ) { if ( turning.Count == 0 ) pivot = bone.LocalTransform.Position; Gather( model, bone, turning ); }
		turning.RemoveAll( x => x.Bone.StartsWith( "wheel_" ) );

		foreach ( var seat in Seats )
		{
			// s&box's own people are placed by where they sit down, a little below their hips
			var place = Part( "Seat" );
			place.LocalPosition = seat.Hips - Vector3.Up * 18;
			var eyes = Part( "Eyes", place );
			eyes.LocalPosition = new Vector3( 4, 0, 45 );
			seat.Chair = place.AddComponent<BaseChair>();
			(seat.Chair.EyePosition, seat.Chair.TooltipTitle, seat.Chair.TooltipIcon) = (eyes, "", "");
			(seat.Chair.YawRange, seat.Chair.PitchRange) = (new Vector2( -150, 150 ), new Vector2( -60, 60 ));
			seat.Chair.ExitPoints = [Exit( seat, seat.Left ? 1 : -1 )];
		}
		voice = new VehicleVoice( Source, Spec );
		_ = voice.Load();
		team?.Appear();

		GameObject Exit( Seat seat, int side )
		{
			var exit = Part( "Exit" );
			exit.LocalPosition = new Vector3( seat.Hips.x + (IsWagon ? 0 : 14), side * (Rig.Shell.Size.y * 0.5f + 22), Rig.Sole + 4 );
			return exit;
		}
	}

	static readonly string[] PaintNames = ["RagePaint1", "RagePaint2", "RagePaint3", "RagePaint4"];

	/// <summary>Tells its paint what colours this one has.</summary>
	void Repaint()
	{
		// A mission says exactly which of the game's colours it has: the body, the rest of it and the shine
		int[] chosen = Paint?.Contains( ',' ) == true ? [.. Paint.Split( ',' ).Select( x => int.TryParse( x, out var colour ) ? colour : 0 )]
			: int.TryParse( Paint?.Split( ' ' )[^1], out var number ) && Source.Paint.Some( Named, 24 ) is { Count: > 0 } all ? all[Math.Clamp( number - 1, 0, all.Count - 1 )] : null;
		foreach ( var renderer in new ModelRenderer[] { Renderer, distant } )
		{
			if ( !renderer.IsValid() ) continue;
			if ( chosen is not null )
				for ( var i = 0; i < PaintNames.Length; i++ )
				{
					var colour = Source.Paint.Pick( chosen, i + 1 );
					renderer.Attributes.Set( PaintNames[i], new Vector4( colour.X, colour.Y, colour.Z, 1 ) );
				}
			if ( Wrecked ) renderer.Attributes.Set( "RageBurnt", 1f );
		}
	}

	/// <summary>Whether its lamps are on. They shine from where its model has them.</summary>
	internal bool Lit
	{
		get => lamps.Count > 0;
		set
		{
			if ( value == Lit || !Ready ) return;
			foreach ( var one in lamps ) if ( one.IsValid() ) one.Destroy();
			lamps.Clear();
			if ( !value || Wrecked ) return;
			foreach ( var bone in Renderer.Model.Bones.AllBones )
			{
				var ahead = bone.Name is "headlight_l" or "headlight_r";
				if ( !ahead && bone.Name is not ("taillight_l" or "taillight_r") ) continue;
				var lamp = Part( "Lamp" );
				lamp.LocalPosition = bone.LocalTransform.Position + Vector3.Forward * (ahead ? 4 : -5);
				if ( ahead )
				{
					// A little down, so it's on the road and not in everybody's windows
					lamp.LocalRotation = Rotation.From( 4, 0, 0 );
					var beam = lamp.AddComponent<SpotLight>();
					(beam.LightColor, beam.Radius, beam.ConeInner, beam.ConeOuter) = (new Color( 1f, 0.94f, 0.84f ) * 13, 1800, 22, 42);
					// One of the two is enough to see by what's in the way
					beam.Shadows = bone.Name.EndsWith( 'l' );
				}
				else
				{
					var glow = lamp.AddComponent<PointLight>();
					(glow.LightColor, glow.Radius, glow.Shadows) = (new Color( 0.9f, 0.05f, 0.03f ) * 1.2f, 90, false);
				}
				lamps.Add( lamp );
			}
		}
	}
	readonly List<GameObject> lamps = [];

	/// <summary>What's seen of it from further away, which is much less work to draw.</summary>
	ModelRenderer distant;
	bool isFar;

	private protected override void Shown()
	{
		if ( Source.Shelf.Distant( Named ) is { IsError: false } simple )
		{
			distant = Add<ModelRenderer>();
			distant.Model = simple;
			distant.RenderType = ModelRenderer.ShadowRenderType.On;
		}
		Repaint();
	}

	/// <summary>How it's doing, in one line, for when something about it isn't right.</summary>
	internal string Describe()
	{
		if ( !Ready ) return $"{Named}: still being read, at {WorldPosition}";
		var seen = isFar ? distant : Renderer;
		var drawn = seen.IsValid() && seen.Enabled && seen.SceneObject is { } shown && shown.IsValid();
		return $"{Named}: at {WorldPosition}, {(isFar ? "simple" : "whole")}, {seen?.Model?.MeshCount ?? 0} meshes, {(drawn ? $"drawn {(seen.SceneObject.RenderingEnabled ? "" : "but hidden ")}around {seen.Bounds.Center} and {seen.Bounds.Size} big" : "NOT drawn")}, {Paint ?? "no paint"}, {(Railed ? "in its lane" : asleep ? "parked" : "loose")}, driver {(Wheel?.Rider.IsValid() == true ? "yes" : "no")}";
	}

	static readonly HashSet<string> described = [];
	float since;

	/// <summary>The first few of each session say how they are in the log, as nobody can ask them afterwards.</summary>
	void Note()
	{
		if ( since < 0 || (since += Time.Delta) < 2 ) return;
		since = -1;
		if ( described.Count < 6 && described.Add( Named ) ) Source.Say( $"put out {Describe()}" );
	}

	/// <summary>Changes over to the simple version, and back. The two distances keep it from flickering between them.</summary>
	void Simplify()
	{
		if ( !distant.IsValid() || Scene.Camera is not { } view || !view.IsValid() ) return;
		var away = view.WorldPosition.Distance( WorldPosition ) * (view.FieldOfView / 80);
		var far = aboard is null && away > (isFar ? 1500 : 1750);
		if ( far == isFar ) return;
		isFar = far;
		(distant.Enabled, Renderer.Enabled) = (far, !far);
		Repaint();
		// Bones are put back where they belong the next time they're looked at
		if ( !far ) { posed = false; foreach ( var door in doors ) door.Shown = -1; }
	}
	bool posed;

	protected override void OnDestroy()
	{
		voice?.Stop();
		team?.Clear();
		// Nobody goes with it
		foreach ( var seat in Seats )
		{
			if ( Local( seat.Chair ) is { } player ) seat.Chair.Eject( player );
			if ( seat.Rider.IsValid() ) seat.Rider.GameObject.Destroy();
		}
	}

	// ---- Getting in and out

	Seat Of( BaseChair chair ) => Seats.FirstOrDefault( x => x.Chair == chair );
	internal Seat Wheel => Seats.Count > 0 ? Seats[0] : null;
	bool Has( PlayerController player ) => Seats.Any( x => x.Chair.IsValid() && x.Chair.GetOccupant() == player );

	/// <summary>The seat somebody would take: the driver's if there's no other player in it, or else the closest.</summary>
	Seat Free( PlayerController player ) => !Ready || player is null || Has( player ) ? null
		: Seats.Where( x => x.Chair.IsValid() && !x.Chair.IsOccupied ).OrderBy( x => x.Driver ? 0 : 1 + x.Chair.WorldPosition.Distance( player.WorldPosition ) ).FirstOrDefault();

	bool IPressable.CanPress( IPressable.Event e ) => Free( e.Source as PlayerController ) is not null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Free( e.Source as PlayerController ) is not { } seat ) return false;
		if ( seat.Rider.IsValid() ) { RageLaw.Tell( Deed.StealCar, WorldPosition, this ); Empty( seat, thrown: true ); }
		Loosen();
		return seat.Chair.Press( e );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Free( e.Source as PlayerController ) is not { } seat ? null
		: new( seat.Rider.IsValid() ? "Take it" : seat.Driver ? "Drive" : "Ride along", IsWagon ? "agriculture" : Spec.Kind == VehicleKind.Bike ? "two_wheeler" : "directions_car", "" );

	/// <summary>Puts one of the game's people in a seat.</summary>
	internal void Fill( Seat seat, RagePerson person )
	{
		seat.Rider = person;
		person.TakeSeat( this, seat.Chair );
	}

	/// <summary>Gets them out of it again.</summary>
	/// <param name="thrown">Whether they'd rather have stayed.</param>
	internal RagePerson Empty( Seat seat, bool thrown )
	{
		var person = seat.Rider;
		seat.Rider = null;
		if ( person.IsValid() ) person.LeaveSeat( seat.Chair.ExitPoints[0].WorldPosition, WorldRotation.Yaw(), thrown );
		return person;
	}

	bool ISeating.Drop( BaseChair chair )
	{
		if ( !IsWagon && Spec.Kind != VehicleKind.Bike || Of( chair ) is not { } seat ) return false;
		seat.Rider = null;
		return true;
	}

	Sitting? ISeating.Look( BaseChair chair )
	{
		if ( Of( chair ) is not { Moves: { } moves } seat ) return null;
		moves.Sit( seat.Layers, Time.Now, seat.Driver ? Math.Clamp( Chassis.Steering / Math.Max( 12, Math.Min( 25, Spec.Handling.Lock ) ), -1, 1 ) : 0, MathF.Abs( Speed ) > 130 );
		return seat.Layers.Count == 0 ? null : new( WorldTransform.WithScale( 1 ), seat.Hips, seat.Layers );
	}

	ChaseCamera ISeating.Open => IsWagon ? camera : null;

	/// <summary>When somebody was last put in or taken out of it, instead of getting in or out.</summary>
	float moved = -10;
	bool AtOnce => RealTime.Now - moved < 0.5f;

	/// <summary>Puts the player at the wheel without them having to get in first.</summary>
	internal void Board( PlayerController player )
	{
		if ( !player.IsValid() || Wheel?.Chair is not { } chair || chair.IsOccupied ) return;
		if ( Wheel.Rider.IsValid() ) Empty( Wheel, thrown: false );
		moved = RealTime.Now;
		Loosen();
		chair.Press( new IPressable.Event( player ) );
	}

	/// <summary>Takes every player out of it the same way. Nobody should go with it when it does.</summary>
	internal void Release()
	{
		foreach ( var seat in Seats )
		{
			if ( !seat.Chair.IsValid() || seat.Chair.GetOccupant() is not { } player ) continue;
			moved = RealTime.Now;
			seat.Chair.Eject( player );
		}
	}

	/// <summary>Has one of the game's people get out by themselves.</summary>
	internal void LetOut( Seat seat )
	{
		if ( !seat.Rider.IsValid() ) return;
		var how = ((ISeating)this).GetOut( seat.Chair );
		if ( Empty( seat, thrown: false ) is { } person ) person.StepOut( this, how );
	}

	IReadOnlyList<Act> ISeating.GetIn( BaseChair chair )
	{
		var result = new List<Act>();
		if ( AtOnce ) return result;
		if ( Of( chair ) is not { Moves: { In: { } into } moves } seat || MathF.Abs( Speed ) > 160 ) return result;
		if ( seat.Door is not null && moves.Open is not null ) result.Add( new( moves.Open, seat.Hips, into, x => seat.Door.Wanted = x > 0.45f ? 1 : 0 ) );
		result.Add( new( into, seat.Hips, null, _ => { if ( seat.Door is not null ) seat.Door.Wanted = 1; } ) );
		if ( seat.Door is not null && moves.ShutIn is not null ) result.Add( new( moves.ShutIn, seat.Hips, null, x => seat.Door.Wanted = x > 0.4f ? 0 : 1 ) { Seated = true } );
		return result;
	}

	IReadOnlyList<Act> ISeating.GetOut( BaseChair chair )
	{
		var result = new List<Act>();
		if ( AtOnce ) return result;
		if ( Of( chair ) is not { Moves: { Out: { } way } moves } seat || MathF.Abs( Speed ) > 260 ) return result;
		result.Add( new( way, seat.Hips, null, _ => { if ( seat.Door is not null ) seat.Door.Wanted = 1; } ) { Leaving = true } );
		if ( seat.Door is not null && moves.ShutOut is not null ) result.Add( new( moves.ShutOut, seat.Hips, way, x => seat.Door.Wanted = x > 0.3f ? 0 : 1 ) { Leaving = true, After = true } );
		return result;
	}

	// ---- Damage

	/// <summary>Seconds until a car that's on fire goes up, and who set it alight.</summary>
	float burning;
	GameObject culprit;
	bool ready;
	uint Bang => Core.RageHash.Of( Source.Game switch { Core.Graphics.RageGame.GtaIv => "VEHICLE_EXPLOSION", Core.Graphics.RageGame.GtaV => "EXPLOSIONS_CAR_MASTER", _ => "DYNAMITE_CLOSE_EXPLOSION_MASTER" } );

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Ready || IsProxy || Wrecked ) return;
		if ( !ready ) { ready = true; var source = Source; _ = source.Sounds.Fetch( [Bang] ); _ = GameTask.RunInThreadAsync( () => RageEffects.Read( source, null ) ); }
		var blast = damage.Tags?.Contains( "explosion" ) == true;
		// A bullet that goes in where somebody's sitting doesn't stop at the door
		foreach ( var seat in Seats )
		{
			if ( !seat.Rider.IsValid() || seat.Rider.Dead ) continue;
			var chest = seat.Chair.WorldPosition + WorldRotation.Up * 24;
			var way = (damage.Position - damage.Origin).Normal;
			var near = chest - damage.Position;
			if ( !blast && (near - way * Vector3.Dot( near, way )).Length > 13 ) continue;
			((IDamageable)seat.Rider).OnDamage( damage );
		}
		Loosen();
		// Explosions are what cars can't take, in both games
		Health -= damage.Damage * (blast ? 4 : IsWagon ? 0.5f : 1.6f);
		culprit = damage.Attacker;
		if ( Health <= 0 ) Wreck();
		else if ( Health < 220 && burning <= 0 && !IsWagon ) burning = 5;
	}

	void Burn()
	{
		if ( burning <= 0 || Wrecked ) return;
		burning -= Time.Delta;
		if ( Game.Random.Float( 0, 1 ) < Time.Delta * 14 ) RageEffects.For( Scene, Source ).Burst( "fire", WorldTransform.PointToWorld( Rig.Shell.Center + new Vector3( Rig.Shell.Maxs.x * 0.6f, Game.Random.Float( -14, 14 ), Rig.Shell.Size.z * 0.3f ) ), Vector3.Up, 0.12f );
		if ( burning <= 0 && !IsProxy ) Wreck();
	}

	/// <summary>Blows it up, or knocks everyone off it if there's nothing in it that would.</summary>
	void Wreck()
	{
		if ( Wrecked ) return;
		// Whoever is playing is thrown out of it, right beside what's about to happen
		foreach ( var seat in Seats )
			if ( !IsWagon && Local( seat.Chair ) is { } player ) seat.Chair.Eject( player );
			else if ( seat.Rider.IsValid() ) { if ( IsWagon ) Empty( seat, thrown: true ); else seat.Rider.Fall( 0, true ); }
		if ( Foe.IsPlayer( culprit ) ) RageLaw.Tell( Deed.WreckCar, WorldPosition, this );
		if ( IsWagon ) { Health = 1000; return; }
		Wrecked = true;
		Lit = false;
		Blacken();
		var middle = WorldTransform.PointToWorld( Rig.Shell.Center );
		RageEffects.For( Scene, Source ).Blast( middle, 6.5f, 190, Bang, culprit, GameObject, GameObject );
		RageFire.Start( Scene, Source, WorldPosition + Vector3.Up * 4, culprit );
		if ( !Body.IsValid() ) return;
		Body.Velocity += Vector3.Up * 230 + Vector3.Random * 60;
		Body.AngularVelocity += Vector3.Random * 1.6f;
	}

	void Blacken() => Repaint();

	// ---- Driving

	/// <summary>Moves it along the traffic's lanes. Call it every physics step for as long as it should stay there.</summary>
	/// <param name="jump">Puts it there at once, for when it's only just turned up.</param>
	internal void Rail( Transform place, float speed, float steering, bool jump )
	{
		if ( !Body.IsValid() ) return;
		(Railed, asleep) = (true, false);
		if ( jump || WorldPosition.Distance( place.Position ) > 300 ) { WorldTransform = place; Transform.ClearInterpolation(); Body.Velocity = 0; }
		else Body.SmoothMove( place, Time.Delta, Time.Delta );
		Chassis.Glide( speed, steering, Time.Delta );
	}

	/// <summary>Lets the physics have it.</summary>
	internal void Loosen()
	{
		if ( Railed ) { Railed = false; Body.Velocity = WorldRotation.Forward * Chassis.Speed; }
		asleep = false;
		var told = Disturbed;
		Disturbed = null;
		told?.Invoke( this );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		var hard = MathF.Abs( collision.Contact.NormalSpeed );
		if ( hard > 180 && Source.Game == Core.Graphics.RageGame.GtaIv ) recoverFor = 0.65f;
		if ( hard < 45 ) return;
		asleep = false;
		// Its lane won't take it through whatever that was. Someone walking into it is nothing to a car, and two that are both in
		// their lanes only have to wait for each other.
		if ( Railed && collision.Other.GameObject?.GetComponentInParent<RageVehicle>() is not { Railed: true } && collision.Other.Body is { } other && other.IsValid() && other.Mass > 200 && collision.Other.GameObject is { } what && !what.Tags.Has( "world" ) && !what.Tags.Has( "player" ) ) Loosen();
		if ( hard > 140 && Wheel?.Rider.IsValid() == true ) Wheel.Rider.Say( Core.Audio.Topic.Crashed );
		if ( banged > 0 || hard < 90 ) return;
		banged = 0.25f;
		voice?.Bang( collision.Contact.Point, Math.Clamp( hard / 700, 0.08f, 1 ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Ready || !Body.IsValid() || IsProxy ) return;
		banged -= Time.Delta;
		if ( Railed ) return;
		// Until the ground comes in there'd be nothing to stop it
		if ( !Solid ) { (Body.Velocity, Body.AngularVelocity) = (0, 0); return; }

		if ( recoverFor > 0 )
		{
			recoverFor -= Time.Delta;
			RecoverSuspension();
		}

		var driver = Local( Wheel.Chair );
		var controls = driver is not null ? Read( driver ) : Wheel.Rider.IsValid() ? Controls : new( 0, 0, true );
		if ( Wrecked ) controls = new( 0, 0, true );
		if ( driver is null && !Wheel.Rider.IsValid() && Rest() ) return;

		var place = WorldTransform.WithScale( 1 );
		Body.ApplyForce( Vector3.Down * (Body.Mass * Chassis.Gravity) );
		Chassis.Step( new Moving( place, place.PointToWorld( Body.MassCenter ), Body.Velocity, Body.AngularVelocity ), Body.Mass, controls, Time.Delta, Under, Push, Twist );
		Turned = Chassis.Steering;
	}

	/// <summary>What the player wants of it.</summary>
	Controls Read( PlayerController driver )
	{
		if ( !driver.UseInputControls || ((ISeating)this).Waiting || RageMission.Holds ) return new( 0, 0, true );
		var move = Input.AnalogMove;
		if ( !IsWagon ) return new( move.x, move.y, Input.Down( "jump" ) );
		return Rein( move.x < -0.1f ? (Speed > 40 ? -900 : -60) : move.x < 0.1f ? 0 : Input.Down( "run" ) ? team?.Top ?? 400 : team?.Trot ?? 190, move.y );
	}

	/// <summary>Has a wagon's horses go at a speed.</summary>
	internal Controls Rein( float speed, float steer )
	{
		// They won't walk into a wall
		if ( speed > 0 && team?.Blocked == true ) speed = 0;
		var behind = (speed - Speed) / 60;
		return speed == 0 && MathF.Abs( Speed ) < 25 ? new( 0, steer, true ) : new( Math.Clamp( behind, speed > 0 && Speed > 40 ? -0.6f : -1, 1 ), steer, false );
	}

	float recoverFor;

	// A wheel ray starting below a thin street cannot see it. Recover only when at least
	// half the wheels agree the road is above the fully compressed tyre contact patch.
	void RecoverSuspension()
	{
		var up = WorldRotation.Up;
		if ( up.z < 0.72f || Body.Velocity.z > 80 ) return;
		float lift = 0;
		int sunk = 0;
		foreach ( var wheel in Chassis.Wheels )
		{
			var bottom = WorldTransform.PointToWorld( wheel.Rest.Position ) + up * (Chassis.Handling.Up * Core.RageAxes.InchesPerMetre - wheel.Radius);
			var road = Scene.Trace.Ray( bottom + Vector3.Up * 36, bottom ).WithTag( "world" ).Run();
			if ( !road.Hit || road.StartedSolid || road.Normal.z < 0.7f || road.Distance >= 34 ) continue;
			sunk++;
			lift += 36 - road.Distance;
		}
		var correction = CarHandling.ImpactLift( Chassis.Wheels.Count, sunk, lift );
		if ( correction <= 0 ) return;
		WorldPosition += Vector3.Up * correction;
		if ( Body.Velocity.z < 0 ) Body.Velocity = Body.Velocity.WithZ( 0 );
		asleep = false;
	}

	Contact Under( Vector3 from, Vector3 way, float distance )
	{
		var tr = Scene.Trace.Ray( from, from + way * distance ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "ragefolk" ).Run();
		return tr.Hit && !tr.StartedSolid ? new( true, tr.HitPosition, tr.Normal, tr.Distance, 1 ) : default;
	}

	void Push( Vector3 place, Vector3 force ) => Body.ApplyForceAt( place, force );
	void Twist( Vector3 torque ) => Body.ApplyTorque( torque );

	/// <summary>Leaves it be once it's standing still with nobody in it. True while it is.</summary>
	bool Rest()
	{
		var still = Body.Velocity.Length < 3 && Body.AngularVelocity.Length < 0.05f;
		if ( asleep )
		{
			if ( !still && Body.Velocity.Length > 8 ) { (asleep, resting) = (false, 0); return false; }
			// Whatever it stands on can go away
			looked -= Time.Delta;
			if ( looked > 0 ) return true;
			looked = 1;
			if ( Under( WorldPosition + Vector3.Up * 20, Vector3.Down, 90 + Rig.Shell.Size.z ).Hit ) return true;
			(asleep, resting) = (false, 0);
			return false;
		}
		resting = still ? resting + Time.Delta : 0;
		if ( resting < 1 ) return false;
		(Body.Velocity, Body.AngularVelocity, asleep, looked) = (0, 0, true, 1);
		return true;
	}

	// ---- Looks and sounds

	protected override void OnUpdate()
	{
		if ( !Ready || Chassis is null ) return;
		Burn();
		var was = aboard;
		aboard = null;
		foreach ( var seat in Seats ) if ( Local( seat.Chair ) is { } found ) aboard = found;
		if ( aboard is not null )
		{
			// Whoever drives decides where it goes
			if ( IsProxy && Local( Wheel.Chair ) is not null ) Network.TakeOwnership();
			if ( was != aboard ) camera.Begin( WorldRotation.Yaw() );
			camera.Look( aboard, WorldRotation.Yaw(), Speed );
		}
		else if ( was is not null )
		{
			camera.End();
			// They look the way they were looking, and not the way the seat had them
			if ( was.IsValid() && was.ThirdPerson ) was.EyeAngles = new Angles( camera.Pitch, camera.Yaw, 0 );
		}

		if ( IsProxy ) Chassis.Glide( Speed, Turned, Time.Delta );
		Chassis.Roll( Time.Delta );
		Simplify();
		Note();
		if ( !isFar ) Pose();
		team?.Update( Time.Delta );
		Hear();
	}

	Vector3 lastSeen;
	float lastTurned;

	void Pose()
	{
		foreach ( var door in doors )
		{
			if ( door.Wanted != door.Was ) { door.Was = door.Wanted; if ( door.Wanted > 0 ) voice?.Door( WorldTransform.PointToWorld( door.At ), true ); }
			else if ( door.Wanted == 0 && door.Open > 0.12f && door.Open.LerpTo( 0, Math.Min( 1, Time.Delta * 7 ) ) <= 0.12f ) voice?.Door( WorldTransform.PointToWorld( door.At ), false );
			door.Open = door.Open.LerpTo( door.Wanted, Math.Min( 1, Time.Delta * 7 ) );
			if ( MathF.Abs( door.Open - door.Shown ) < 0.004f && door.Shown >= 0 ) continue;
			door.Shown = door.Open;
			Turn( door.Parts, door.At, door.Open * door.Opens );
		}
		// Nothing turns on something that's parked
		var moved = Chassis.Speed != 0 && WorldPosition != lastSeen || MathF.Abs( Chassis.Steering - lastTurned ) > 0.02f || !asleep;
		if ( !moved && posed ) return;
		posed = true;
		(lastSeen, lastTurned) = (WorldPosition, Chassis.Steering);
		foreach ( var wheel in Chassis.Wheels )
		{
			if ( wheel.Bone is null ) continue;
			var place = Chassis.Place( wheel );
			// A wagon's front axle turns in one piece, and a bike's forks take the wheel with them
			if ( wheel.Front && turning.Count > 0 ) place.Position = pivot + Rotation.FromYaw( Chassis.Steering ) * (place.Position - pivot);
			Renderer.TrySetBoneTransform( wheel.Bone, place );
		}
		if ( turning.Count > 0 ) Turn( turning, pivot, Chassis.Steering );
	}

	void Turn( List<(string Bone, Transform Bind)> parts, Vector3 about, float degrees )
	{
		var turn = Rotation.FromYaw( degrees );
		foreach ( var (bone, rest) in parts ) Renderer.TrySetBoneTransform( bone, new Transform( about + turn * (rest.Position - about), turn * rest.Rotation ) );
	}

	void Hear()
	{
		var near = !RageCutscenePlayer.Showing && Scene.Camera is { } view && view.IsValid() && view.WorldPosition.Distance( WorldPosition ) < (aboard is not null ? 4000 : 1900);
		if ( !near && !heard ) return;
		heard = near;
		var slides = 0f;
		foreach ( var wheel in Chassis.Wheels ) if ( wheel.Down ) slides = Math.Max( slides, wheel.Slip );
		var middle = WorldPosition + WorldRotation.Up * 14;
		voice.Update( middle + WorldRotation.Forward * Rig.Shell.Maxs.x * 0.6f, middle + WorldRotation.Forward * Rig.Shell.Mins.x * 0.9f, near ? new Goings( !Wrecked && (aboard is not null || Wheel.Rider.IsValid()), Chassis.Revs, Speed, Railed ? 0 : slides,
			Honking || aboard is { UseInputControls: true } && Local( Wheel.Chair ) is not null && Input.Down( "reload" ), aboard is not null ) : default );
	}
	bool heard;

	/// <summary>Set by the traffic when somebody's in its way.</summary>
	internal bool Honking { get; set; }

	// After the player's own view and the character's
	int ICameraModifier.CameraOrder => 10;

	void ICameraModifier.ModifyCamera( CameraComponent view, ref CameraView shown )
	{
		if ( !Ready || !aboard.IsValid() || !aboard.ThirdPerson || Scene.Camera != view || RageCutscenePlayer.Playing( Scene ) ) return;
		var size = Rig.Shell.Size;
		var middle = WorldTransform.PointToWorld( Rig.Shell.Center.WithZ( Rig.Shell.Maxs.z * (IsWagon ? 0.95f : 0.85f) ) );
		camera.Show( ref shown, Scene, middle, Math.Max( 105, size.x * 0.62f + 105 ) * (IsWagon ? 1.25f : 1), Speed, GameObject, aboard.GameObject.Root );
	}
}
