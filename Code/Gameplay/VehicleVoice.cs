using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Driving;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What a vehicle's engine, wheels and tyres are up to.</summary>
/// <param name="Running">Whether somebody has it going.</param>
/// <param name="Speed">How fast it goes, in inches a second.</param>
/// <param name="Slide">How fast its tyres slide over the ground.</param>
/// <param name="Close">Whether it's the one the player is in, which is worth hearing all of.</param>
internal readonly record struct Goings( bool Running, float Revs, float Speed, float Slide, bool Horn, bool Close );

/// <summary>
/// Everything that's heard of a vehicle, from its game's own recordings. GTA IV's are the engine, exhaust, horn and doors its
/// list gives each car, going by its revs, and RDR1's the wheels, joints and boards of a wagon.
/// </summary>
internal sealed class VehicleVoice( RageGameMount source, VehicleSpec spec )
{
	EngineVoice engine;
	readonly List<Drone> drones = [];
	Drone idle, exhaustIdle, low, high, exhaustLow, exhaustHigh, horn, skid, roll, wheels;
	bool ready, was;
	float starting, creaks;

	static uint Name( string name ) => RageHash.Of( name );
	static readonly uint Skid = Name( "MAIN_TARMAC_SKID_A" ), Tyres = Name( "VEHICLES_WHEEL_LOOPS_DETAILED_TYRE_CLOSE" );
	static readonly uint Wheels = Name( "STAGECOACH_WHEEL_LOOP_MASTER" ), Creak = Name( "STAGECOACH_SUSPENSION_CREAK_MASTER" ), Yoke = Name( "STAGECOACH_YOKE_IMPACT_MD_MASTER" ), Rattle = Name( "STAGECOACH_MULTI_CLATTER_MASTER" );
	static readonly uint[] Knocks = [.. new[] { "RESIDENT_COLLISIONS_VEHICLE_IMPACT_SUB_1", "CAR_HOOD_IMPACT", "AMBIENT_CAR_CRASH_CRUNCH" }.Select( Name )];
	static readonly uint[] WagonKnocks = [.. new[] { "STAGECOACH_CRASH_SMALL_MASTER", "STAGECOACH_CRASH_MEDIUM_MASTER", "STAGECOACH_CRASH_LARGE_MASTER" }.Select( Name )];

	bool IsWagon => spec.Kind == VehicleKind.Wagon;

	/// <summary>Finds out what it sounds like, and gets that ready. Main thread only.</summary>
	public async Task Load()
	{
		if ( source.Game == Core.Graphics.RageGame.GtaIv )
		{
			engine = await GameTask.RunInThreadAsync( () => source.Try( $"what '{spec.Name}' sounds like", Find ) );
			await source.Sounds.FetchLoops( [.. engine?.Loops ?? [], Skid, Tyres] );
			await source.Sounds.Fetch( [.. engine?.Once ?? [], .. Knocks] );
		}
		else
		{
			await source.Sounds.FetchLoops( [Wheels], hidden: true );
			await source.Sounds.Fetch( [Creak, Yoke, Rattle, .. WagonKnocks] );
		}

		Drone Add( uint name, Func<SoundFile> made = null )
		{
			// What the game has no recording of is made up, but only then
			var drone = new Drone( () => source.Sounds.Loop( name ) ?? (made?.Invoke() is { } file ? new( file, 1, 1 ) : null) );
			drones.Add( drone );
			return drone;
		}
		if ( IsWagon ) wheels = Add( Wheels, () => Noises.Rumble );
		else
		{
			if ( engine is { } its )
			{
				(idle, exhaustIdle, low, high) = (Add( its.Idle ), Add( its.ExhaustIdle ), Add( its.Low.Sound ), Add( its.High.Sound ));
				(exhaustLow, exhaustHigh) = (Add( its.ExhaustLow.Sound ), Add( its.ExhaustHigh.Sound ));
			}
			else low = Add( 0, () => spec.Kind == VehicleKind.Bike ? Noises.Bike : spec.Handling.Mass > 3800 ? Noises.Truck : Noises.Car );
			horn = Add( engine?.Horn ?? 0, () => Noises.Horn );
			skid = Add( Skid, () => Noises.Skid );
			roll = Add( Tyres );
		}
		ready = true;
	}

	/// <summary>
	/// Its own by the name the game has for it, or that of something like it. The episodes' cars are in lists of their own, and
	/// a few vehicles are in none.
	/// </summary>
	EngineVoice Find()
	{
		var things = source.Sounds.Lists.Things;
		var script = source.Sounds.Lists.Script;
		var usual = spec.Kind == VehicleKind.Bike ? new[] { "PCJ", "NRG900", "SANCHEZ" } : spec.Handling.Mass > 3800 ? ["BENSON", "MULE", "PHANTOM"] : ["PREMIER", "ADMIRAL", "TAXI"];
		foreach ( var name in spec.Called.Concat( [spec.Name] ).SelectMany( x => new[] { x, x.Length > 8 ? x[..8] : null, x.Length > 7 ? x[..7] : null } ).Concat( usual ) )
		{
			if ( string.IsNullOrEmpty( name ) ) continue;
			foreach ( var table in things )
				if ( EngineVoice.Read( table.Record( RageHash.Of( name ) ) ) is { } found && script.Has( found.Low.Sound ) ) return found;
		}
		return null;
	}

	/// <summary>Moves everything along. Call it every frame.</summary>
	/// <param name="front">Where the engine is, and where the exhaust.</param>
	public void Update( Vector3 front, Vector3 back, in Goings now )
	{
		if ( !ready ) return;
		var middle = (front + back) / 2;
		if ( IsWagon )
		{
			var pace = MathF.Abs( now.Speed );
			wheels.Update( middle, Math.Clamp( pace / 260, 0, 0.8f ), 0.72f + pace / 620 );
			creaks -= Time.Delta * Math.Min( 1, pace / 120 );
			if ( creaks > 0 || pace < 12 ) return;
			creaks = Game.Random.Float( 0.7f, 2.6f );
			source.Sounds.Play( Game.Random.Float() < 0.5f ? Creak : Game.Random.Float() < 0.5f ? Yoke : Rattle, middle, Math.Clamp( 0.5f + pace / 500, 0, 1.1f ), 2200 );
			return;
		}
		if ( now.Close && now.Running != was && engine is not null )
		{
			source.Sounds.Play( now.Running ? engine.Start : engine.Stop, front, 0.8f );
			starting = now.Running ? 0.55f : 0;
		}
		was = now.Running;
		starting -= Time.Delta;
		var runs = now.Running && starting <= 0 ? 1f : 0;
		if ( engine is { } its )
		{
			var revs = Math.Clamp( now.Revs, 0, 1 );
			var (ticks, pulls, screams) = EngineVoice.Blend( revs );
			var pitch = its.Pitch( revs );
			var share = runs * (now.Close ? 0.62f : 0.5f);
			idle.Update( front, share * ticks * 0.9f, its.IdlePitch( revs ) );
			low.Update( front, share * (now.Close ? pulls : MathF.Sqrt( pulls * pulls + screams * screams )) * its.Low.At( revs ), pitch );
			// Nobody can make out the rest of it from across the street
			exhaustIdle.Update( back, now.Close ? share * ticks * 0.8f : 0, its.IdlePitch( revs ) );
			high.Update( front, now.Close ? share * screams * its.High.At( revs ) : 0, pitch );
			exhaustLow.Update( back, now.Close ? share * pulls * its.ExhaustLow.At( revs ) * 0.8f : 0, pitch );
			exhaustHigh.Update( back, now.Close ? share * screams * its.ExhaustHigh.At( revs ) * 0.7f : 0, pitch );
		}
		else low.Update( front, runs * (0.22f + now.Revs * 0.4f), 0.95f + now.Revs * 3.1f );
		skid.Update( middle, now.Slide > 90 ? Math.Clamp( (now.Slide - 90) / 420, 0, 0.75f ) : 0, 0.9f + Math.Clamp( now.Slide / 1800, 0, 0.25f ) );
		roll.Update( middle, now.Close ? Math.Clamp( (MathF.Abs( now.Speed ) - 100) / 1500, 0, 0.5f ) : 0, 0.7f + MathF.Abs( now.Speed ) / 1600 );
		horn.Update( front, now.Horn ? 0.75f : 0, 1 );
	}

	public void Door( Vector3 place, bool opens ) { if ( ready && engine is not null ) source.Sounds.Play( opens ? engine.DoorOpen : engine.DoorShut, place, 0.8f, 1500 ); }

	/// <summary>Something hit it.</summary>
	/// <param name="hard">From 0, hardly at all, to 1.</param>
	public void Bang( Vector3 place, float hard )
	{
		var sounds = IsWagon ? WagonKnocks : Knocks;
		var which = sounds[hard > 0.55f ? 2 : hard > 0.25f ? 1 : 0];
		if ( source.Sounds.Play( which, place, 0.35f + hard * 0.8f, 5000 ) is null ) Noises.Bang( place, hard );
	}

	public void Stop() { foreach ( var drone in drones ) drone.Stop(); }
}

/// <summary>What a horse sounds like, from RDR1's own recordings: its feet by how fast they go and on what, and its voice.</summary>
internal sealed class HorseVoice( RageGameMount source )
{
	static uint Name( string name ) => RageHash.Of( name );
	static readonly string[] Grounds = ["DIRT", "STONE", "WOOD", "WATER"];
	static readonly Dictionary<string, uint> Gallops = Grounds.ToDictionary( x => x, x => Name( $"HORSE_GALLOP_{x}_INDIVIDUAL_MASTER" ) );
	static readonly Dictionary<string, uint> Walks = Grounds.ToDictionary( x => x, x => Name( x == "STONE" ? "HORSE_STONE_WALK_MASTER" : $"HORSE_STALLION_WALK_{x}_MASTER" ) );
	static readonly uint Snort = Name( "HORSE_STALLION_SNORT_NOW_MASTER" ), Whinny = Name( "HORSE_STALLION_WHINNEY_NOW_MASTER" ), Nicker = Name( "HORSE_STALLION_KNICKER_NOW_MASTER" ), Fear = Name( "HORSE_STALLION_FEAR_PAIN_MASTER" ),
		Breath = Name( "HORSE_STALLION_BREATH_NORMAL_MASTER" ), Panting = Name( "HORSE_STALLION_GALLOP_BREATHS_MASTER" ), Bridle = Name( "HORSE_STALLION_BRIDLE_MASTER" ), Leap = Name( "HORSE_STALLION_JUMP_DIRT_MASTER" ), Landing = Name( "HORSE_STALLION_LAND_DIRT_MASTER" );

	float next = Game.Random.Float( 3, 12 );

	public static Task Load( RageGameMount source ) => source.Sounds.Fetch( [.. Gallops.Values, .. Walks.Values, Snort, Whinny, Nicker, Fear, Breath, Panting, Bridle, Leap, Landing] );

	/// <summary>One hoof comes down.</summary>
	/// <param name="gait">0 at a walk, and up from there.</param>
	/// <param name="on">What s&amp;box says it comes down on.</param>
	public void Step( Vector3 place, int gait, string on )
	{
		if ( RageCutscenePlayer.Showing ) return;
		var ground = on is null ? "DIRT" : on.Contains( "wood" ) ? "WOOD" : on.Contains( "water" ) ? "WATER" : on.Contains( "concrete" ) || on.Contains( "stone" ) || on.Contains( "rock" ) || on.Contains( "brick" ) || on.Contains( "metal" ) ? "STONE" : "DIRT";
		if ( source.Sounds.Play( (gait > 0 ? Gallops : Walks)[ground], place, gait > 0 ? 0.6f + gait * 0.1f : 1.15f, gait > 0 ? 3200 : 1600 ) is null ) Noises.Step( place, 0.1f + gait * 0.06f );
	}

	/// <summary>What it has to say for itself now and then.</summary>
	/// <param name="gait">Under 0 standing, 0 at a walk, and up from there.</param>
	public void Live( Vector3 head, int gait )
	{
		if ( RageCutscenePlayer.Showing || (next -= Time.Delta) > 0 ) return;
		next = gait > 1 ? Game.Random.Float( 1.2f, 3f ) : Game.Random.Float( 5, 17 );
		var luck = Game.Random.Float();
		source.Sounds.Play( gait > 1 ? luck < 0.75f ? Panting : Bridle : luck < 0.4f ? Snort : luck < 0.7f ? Breath : luck < 0.9f ? Nicker : Whinny, head, gait > 1 ? 0.8f : 0.9f, 2200 );
	}

	public void Frightened( Vector3 head ) { if ( next < 60 ) source.Sounds.Play( Game.Random.Float() < 0.5f ? Fear : Whinny, head, 1, 4000 ); next = Math.Max( next, 2.5f ); }
	public void Greets( Vector3 head ) => source.Sounds.Play( Nicker, head, 1, 2200 );
	public void Jumps( Vector3 place, bool lands ) => source.Sounds.Play( lands ? Landing : Leap, place, 1, 3000 );
}
