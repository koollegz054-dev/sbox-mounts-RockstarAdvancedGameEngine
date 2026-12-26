using RageMounts.Core.Animation;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The horses that pull a wagon. The wagon does the moving, as something heavy on wheels, and they walk, trot or gallop to
/// match at the end of its pole.
/// </summary>
internal sealed class RageTeam
{
	sealed class Horse
	{
		/// <summary>Where it's harnessed: how far ahead of what the pole turns on, and how far to the left.</summary>
		public float Ahead, Left;
		public bool First;
		public GameObject Object;
		public SkinnedModelRenderer Renderer;
		public AnimalMotion Motion;
		public HorseVoice Voice;
		public float Pitch, Ground, Beat, Owed;
		public readonly List<Layer> Layers = [];
	}

	readonly RageVehicle wagon;
	readonly List<Horse> horses = [];
	readonly Model model;
	readonly RageRig rig;
	readonly float lift, pivot;
	readonly bool cart;
	float looked;

	/// <summary>How far ahead of the middle of the wagon they reach.</summary>
	public float Reach { get; }
	/// <summary>As fast as they go, and what they fall into by themselves.</summary>
	public float Top { get; }
	public float Trot { get; }
	/// <summary>There's something solid right in front of them.</summary>
	public bool Blocked { get; private set; }

	/// <summary>The commonest of the game's horses, which are all alike but for their coats.</summary>
	static readonly string[] Coats = ["horsestandard01", "horsestandard18", "horsestandard19", "horsestandard20", "horsemale01", "horsemangy01", "horsemangy02", "horsemangy03", "horsemangy04", "horsemangy05"];

	public static async Task<RageTeam> Create( RageVehicle wagon, Model of, VehicleSpec spec )
	{
		var source = wagon.Source;
		var known = Coats.Where( source.Models.ContainsKey ).ToArray();
		if ( known.Length == 0 ) known = [.. source.Models.Keys.Where( x => x.StartsWith( "horsestandard" ) )];
		if ( known.Length == 0 ) return null;
		// One that's here already saves reading another
		var coats = known.Select( x => ModelShelf.With( x, Tack.Harness ) ).ToArray();
		var coat = coats.FirstOrDefault( x => source.Shelf.Ready( x ) is not null && Game.Random.Float() < 0.8f ) ?? Game.Random.FromArray( coats );
		var model = await source.Shelf.Fetch( coat );
		var rig = RageRig.For( model );
		if ( rig is null || !wagon.IsValid() ) return null;
		var moves = await GameTask.RunInThreadAsync( () => source.AnimalOf( ModelShelf.NameOf( coat ), rig ) );
		return moves is null || !wagon.IsValid() ? null : new RageTeam( wagon, of, spec, model, rig, moves );
	}

	RageTeam( RageVehicle wagon, Model of, VehicleSpec spec, Model model, RageRig rig, AnimalMoves moves )
	{
		(this.wagon, this.model, this.rig, cart) = (wagon, model, rig, spec.Horses == 1);
		lift = rig.Standing( moves.Stand?.Clip );
		_ = HorseVoice.Load( wagon.Source );
		float Joint( string name, float usual ) => of.Bones.AllBones.FirstOrDefault( x => x.Name == name ) is { } bone ? bone.LocalTransform.Position.x : usual;
		const float inch = Core.RageAxes.InchesPerMetre;
		pivot = Joint( "yoke_joint", 45 );
		float near = spec.Harness.Near * inch, far = Joint( "hitch_joint", pivot + 145 ) - pivot + spec.Harness.Far * inch;
		void Add( float ahead, float left, bool first ) => horses.Add( new() { Ahead = ahead, Left = left, First = first, Voice = new HorseVoice( wagon.Source ), Motion = new AnimalMotion( moves, Game.Random.Int( 9999 ) ) } );
		if ( cart ) Add( near, 0, true );
		else for ( var pair = 0; pair < spec.Horses / 2; pair++ ) foreach ( var side in new[] { 1, -1 } ) Add( pair == 0 ? near : far, side * 0.56f * inch, pair == spec.Horses / 2 - 1 );
		Reach = pivot + horses.Max( x => x.Ahead ) + 55;
		var motion = horses[0].Motion;
		(Trot, Top) = (motion.SpeedOf( 2 ), Math.Min( motion.SpeedOf( 3.4f ), spec.Handling.TopSpeed * inch ));
	}

	/// <summary>Puts them in front of it.</summary>
	public void Appear()
	{
		foreach ( var horse in horses )
		{
			// Not part of the wagon, whose weight and size they'd add to
			horse.Object = new GameObject( wagon.GameObject, true, "Horse" );
			horse.Object.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
			horse.Renderer = horse.Object.AddComponent<SkinnedModelRenderer>();
			(horse.Renderer.UseAnimGraph, horse.Renderer.Model) = (false, model);
			horse.Motion.Reset( wagon.WorldRotation.Yaw() );
			horse.Ground = wagon.WorldPosition.z;
		}
		Update( 0 );
	}

	public void Clear() { foreach ( var horse in horses ) horse.Object?.Destroy(); }

	public void Update( float delta )
	{
		var place = wagon.WorldTransform.WithScale( 1 );
		var steering = cart ? 0 : wagon.Chassis.Steering;
		var speed = wagon.Speed;
		var away = wagon.Scene.Camera is { } camera && camera.IsValid() ? camera.WorldPosition.Distance( place.Position ) : 0;
		var far = away > 6000;
		looked -= delta;
		var look = looked <= 0;
		if ( look ) { looked = 0.2f; Blocked = false; }
		foreach ( var horse in horses )
		{
			// Those in front have turned further into a bend
			var turn = steering * (horse.Ahead > 130 ? 1.35f : 1);
			var along = Rotation.FromYaw( steering ) * new Vector3( horse.Ahead, horse.Left, 0 );
			var at = place.PointToWorld( new Vector3( pivot + along.x, along.y, 0 ) );
			var yaw = place.Rotation.Yaw() + turn;
			var forward = Rotation.FromYaw( yaw ).Forward;
			if ( !far || look )
			{
				var front = Ground( at + forward * 26 );
				var back = Ground( at - forward * 28 );
				horse.Ground = delta == 0 ? (front + back) / 2 : horse.Ground.LerpTo( (front + back) / 2, Math.Min( 1, delta * 14 ) );
				horse.Pitch = horse.Pitch.LerpTo( MathF.Atan2( back - front, 54 ) * (180 / MathF.PI), Math.Min( 1, delta * 9 ) );
			}
			if ( look && horse.First )
			{
				var chest = at.WithZ( horse.Ground + 45 );
				var tr = wagon.Scene.Trace.Ray( chest, chest + forward * (70 + Math.Max( 0, speed ) * 0.35f) ).Radius( 12 ).IgnoreGameObjectHierarchy( wagon.GameObject ).WithoutTags( "player", "trigger" ).Run();
				if ( tr.Hit && MathF.Abs( tr.Normal.z ) < 0.55f ) Blocked = true;
			}

			horse.Motion.Yaw = yaw;
			horse.Motion.Advance( delta, MathF.Abs( speed ), yaw, hard: 4, idle: false );
			var stands = new Transform( at.WithZ( horse.Ground + lift ), Rotation.From( horse.Pitch, yaw, 0 ) );
			horse.Object.WorldTransform = stands;
			// Their legs can move a little less often further away
			horse.Owed += delta;
			if ( delta == 0 || horse.Owed >= (away > 3600 ? 0.12f : away > 1600 ? 0.05f : away > 800 ? 0.028f : 0) )
			{
				horse.Owed = 0;
				horse.Motion.Collect( horse.Layers );
				rig.Evaluate( horse.Layers );
				rig.Apply( horse.Renderer, stands );
			}
			Clop( horse, delta, far );
		}
	}

	void Clop( Horse horse, float delta, bool far )
	{
		var gait = horse.Motion.Gait;
		if ( gait < 0 || far ) return;
		// Two of its feet come down together in a trot, and all four one after the other otherwise
		var beats = gait == 1 ? 2 : 4;
		var beat = MathF.Floor( horse.Motion.Phase * beats );
		if ( beat != horse.Beat && delta > 0 ) horse.Voice.Step( horse.Object.WorldPosition, gait, on );
		horse.Beat = beat;
		horse.Voice.Live( horse.Object.WorldPosition + Vector3.Up * 60 + horse.Object.WorldRotation.Forward * 40, gait );
	}
	/// <summary>What the ground they're on is made of.</summary>
	string on;

	float Ground( Vector3 at )
	{
		var tr = wagon.Scene.Trace.Ray( at + Vector3.Up * 60, at - Vector3.Up * 90 ).IgnoreGameObjectHierarchy( wagon.GameObject ).WithoutTags( "player", "trigger", "ragefolk", "vehicle" ).Run();
		if ( tr.Hit ) on = tr.Surface?.ResourceName;
		return tr.Hit && !tr.StartedSolid ? tr.HitPosition.z : at.z;
	}
}
