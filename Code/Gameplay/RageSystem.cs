namespace RageMounts.Gameplay;

/// <summary>
/// Connects the Q menu to the mounts. The menu lives in the Sandbox gamemode and can't see these types, so it sets
/// console variables by name and this reacts to them. They work from the console too.
/// </summary>
public sealed class RageSystem : GameObjectSystem<RageSystem>
{
	[ConVar( "rage.controller", Help = "Plays as a character from gtaiv, rdr1, gtav or rdr2. off goes back to yourself." )]
	public static string Controller { get; set; } = "off";

	[ConVar( "rage.character", Help = "Which character to play as, by the name of their model. Empty picks the game's lead." )]
	public static string Character { get; set; } = "";

	[ConVar( "rage.civilian.odds", ConVarFlags.Saved, Help = "One in this many civilians carries a sidearm. Zero disables it." )]
	public static int CivilianOdds { get; set; } = 6;

	[ConVar( "rage.honor", ConVarFlags.Saved, Help = "Local RDR2 honor, from -8 to 8." )]
	public static int Honor { get; set; } = 4;
	internal static int HonorChange;
	internal static float HonorUntil;

	internal static void Reputation( int change )
	{
		if ( Controller != "rdr2" ) return;
		var before = Math.Clamp( Honor, -8, 8 );
		Honor = Math.Clamp( before + change, -8, 8 );
		if ( before == Honor ) return;
		(HonorChange, HonorUntil) = (change, RealTime.Now + 2.4f);
		if ( Sandbox.Mounting.Directory.Get( "rdr2" ) is Mounting.RageGameMount { IsMounted: true } game )
			_ = HudSkin.Of( game ).Honor( change > 0 );
	}

	[ConVar( "rage.cutscene.separatescore", ConVarFlags.Saved, Help = "Use the separate RDR2 score even for mastered recordings that contain only dialogue and effects." )]
	public static bool SeparateScore { get; set; }

	[ConVar( "rage.horse", Help = "Spawn a rideable RDR1 horse near the local player." )]
	public static string Horse { get; set; } = "";

	[ConVar( "rage.cutscene", Help = "Plays a cutscene, by name or as game/name. Empty stops it. Works as a launch option too." )]
	public static string Cutscene { get; set; } = "";

	[ConVar( "rage.cutscene.onmap", ConVarFlags.Saved, Help = "Plays cutscenes right where they happen while the map of the same game is open. 0 keeps them on a stage of their own high above it." )]
	public static bool CutsceneOnMap { get; set; } = true;

	[ConVar( "rage.mission", Help = "Plays a mission on the map of its game, by name, such as gtaiv/roman1. Empty stops it. rage.missions lists them." )]
	public static string Mission { get; set; } = "";

	/// <summary>For the RAGE page: the missions of the map that's open, as game/name=title, and how the one that's on is going.</summary>
	[ConVar( "rage.mission.list", Help = "The missions there are for the map that's open." )]
	public static string MissionList { get; set; } = "";
	[ConVar( "rage.mission.status", Help = "What the mission that's on is doing." )]
	public static string MissionStatus { get; set; } = "";

	[ConCmd( "rage.missions", Help = "Lists the missions to give rage.mission." )]
	public static void ListMissions()
	{
		foreach ( var x in RageMission.All ) Log.Info( $"  {x.Mount}/{x.Name}  {x.Title}" );
	}

	[ConVar( "rage.law", ConVarFlags.Saved, Help = "Has the police of GTA IV and the lawmen of RDR1 come after you for what you do on their maps. 0 doesn't." )]
	public static bool Law { get; set; } = true;

	[ConVar( "rage.law.set", Help = "How badly you're wanted: from 0 to 6 stars on GTA IV's map, or how many dollars are on your head on RDR1's. + is one more star, or 100 dollars more." )]
	public static string LawSet { get; set; } = "";

	/// <summary>For the RAGE page.</summary>
	[ConVar( "rage.law.status", Help = "What the law wants with you right now." )]
	public static string LawStatus { get; set; } = "";

	[ConVar( "rage.subtitles", Help = "Shows what's said in RDR1's cutscenes and in missions. 0 doesn't." )]
	public static bool Subtitles { get; set; } = true;

	[ConVar( "rage.detail", ConVarFlags.Saved, Help = "How far GTA IV's and RDR1's maps show things, compared to the games. 0.5 to 2." )]
	public static float Detail { get; set; } = 1;

	[ConVar( "rage.sight", ConVarFlags.Saved, Help = "How far off the haze over GTA IV's and RDR1's maps hides everything, compared to the usual. 0.4 to 2. Less is faster." )]
	public static float Sight { get; set; } = 1;

	[ConVar( "rage.minimap", ConVarFlags.Saved, Help = "Shows the game's own small map while playing as one of its people on GTA IV's or RDR1's map. 0 doesn't." )]
	public static bool Minimap { get; set; } = true;

	[ConVar( "rage.vitals", Help = "The player's health, the most it can be, and the same for their armour. The sandbox says so, for the games' own displays of it." )]
	public static string Vitals { get; set; } = "";

	[ConVar( "rage.fades", ConVarFlags.Saved, Help = "Lets parts of GTA IV's and RDR1's maps appear a little at a time instead of all at once. 0 doesn't." )]
	public static bool Fades { get; set; } = true;

	[ConVar( "rage.time", Help = "What time of the day it is on GTA IV's and RDR1's maps, from 0 to 24. -1 is their usual." )]
	public static float Hour { get; set; } = -1;

	[ConVar( "rage.time.passes", Help = "Lets the time of the day go on there. An hour takes two minutes." )]
	public static bool TimePasses { get; set; }

	[ConVar( "rage.weather", Help = "What the weather's like there, such as rain or cloudy. The RAGE page lists what each game has." )]
	public static string Weather { get; set; } = "";

	[ConVar( "rage.memory", ConVarFlags.Saved, Help = "Megabytes of the graphics card's memory that a map may use for itself." )]
	public static int Memory { get; set; } = 1100;

	[ConVar( "rage.combat.lines", ConVarFlags.Saved, Help = "How often whoever you play as says something in a fight. 1 is the usual, up to 3, and 0 is never." )]
	public static float CombatLines { get; set; } = 1;

	[ConVar( "rage.lamps", ConVarFlags.Saved, Help = "How many of the lamps, bulbs and other lights on GTA IV's map are lit at once, nearest and brightest first. 0 has none." )]
	public static int Lamps { get; set; } = 56;

	[ConVar( "rage.lamps.strength", ConVarFlags.Saved, Help = "How bright they are. 1 is as the game has them." )]
	public static float LampStrength { get; set; } = 1;

	[ConVar( "rage.memory.share", ConVarFlags.Saved, Help = "How much of the usual a map uses, from 0.4 to 1. It's turned down by itself each time the PC runs out of memory, and up again later." )]
	public static float MemoryShare { get; set; } = 1;

	[ConVar( "rage.traffic", Help = "Fills the map that's open with its game's own traffic and people. Starting it freezes the game for a moment. It hasn't crashed." )]
	public static bool Traffic { get; set; }

	[ConVar( "rage.traffic.amount", ConVarFlags.Saved, Help = "How much traffic and how many people there are, compared to the usual. 0.25 to 2." )]
	public static float TrafficAmount { get; set; } = 1;

	/// <summary>For the RAGE page.</summary>
	[ConVar( "rage.traffic.status", Help = "What the traffic is doing." )]
	public static string TrafficStatus { get; set; } = "";

	/// <summary>For the RAGE page: a weapon to hand over, as game/name. "gtaiv/all" is everything that game has, and "none" takes them away.</summary>
	[ConVar( "rage.give", Help = "Gives you a weapon, such as gtaiv/w_ak47 or rdr1/revolver_cattleman01x. game/all gives everything, none takes them away. rage.weapons lists them." )]
	public static string Give { get; set; } = "";

	/// <summary>For the RAGE page: every weapon there is, as game/name=title.</summary>
	[ConVar( "rage.weapons.list", Help = "Every weapon the mounted games have." )]
	public static string WeaponList { get; set; } = "";

	[ConCmd( "rage.weapons", Help = "Lists the weapons to give rage.give." )]
	public static async Task ListWeapons()
	{
		foreach ( var ident in RageCutscenePlayer.Games )
		{
			if ( await Sandbox.Mounting.Directory.Mount( ident ) is not Mounting.RageGameMount game ) continue;
			Log.Info( $"{game.Title}: {game.Weapons.Count} weapons" );
			foreach ( var x in game.Weapons.Values.OrderBy( x => x.Slot ).ThenBy( x => x.Title ) ) Log.Info( $"  {ident}/{x.Model}  {x.Title}, {x.Damage:0.#} damage" );
		}
	}

	[ConVar( "rage.goto", Help = "Goes to a place on the map that's open, by its name. rage.places lists them." )]
	public static string GoTo { get; set; } = "";

	/// <summary>For the RAGE page: where there is to go on the map that's open, and how it's doing.</summary>
	[ConVar( "rage.world.places", Help = "The places on the map that's open." )]
	public static string WorldPlaces { get; set; } = "";
	[ConVar( "rage.world", Help = "The mount of the open world." )]
	public static string OpenWorld { get; set; } = "";

	[ConVar( "rage.world.status", Help = "What the map that's open is doing." )]
	public static string WorldStatus { get; set; } = "";
	/// <summary>The hour, the weather, and every weather there is.</summary>
	[ConVar( "rage.sky.status", Help = "What time it is and what the weather's like on the map that's open." )]
	public static string SkyStatus { get; set; } = "";

	[ConCmd( "rage.vehicles", Help = "Says how every one of the games' vehicles that's out is doing, closest first." )]
	public static void ListVehicles()
	{
		if ( Game.ActiveScene is not { } scene ) return;
		var from = scene.Camera.IsValid() ? scene.Camera.WorldPosition : 0;
		var all = scene.GetAllComponents<RageVehicle>().OrderBy( x => x.WorldPosition.Distance( from ) ).ToArray();
		Log.Info( $"{all.Length} vehicles are out" );
		foreach ( var x in all.Take( 25 ) ) Log.Info( x.Describe() );
	}

	[ConCmd( "rage.places", Help = "Lists the places on the map that's open to give rage.goto." )]
	public static void ListPlaces()
	{
		if ( RageWorld.Current is not { } world || !world.IsValid() || !world.Ready ) { Log.Info( "Open a map from GTA IV or RDR1 first" ); return; }
		foreach ( var line in world.Map.Places.Select( x => x.Name ).Chunk( 6 ) ) Log.Info( $"  {string.Join( ", ", line )}" );
	}

	[ConCmd( "rage.cutscenes", Help = "Lists cutscenes to give rage.cutscene, optionally only those containing some text." )]
	public static async Task ListCutscenes( string search = "" )
	{
		foreach ( var ident in RageCutscenePlayer.Games )
		{
			if ( await Sandbox.Mounting.Directory.Mount( ident ) is not Mounting.RageGameMount game ) continue;
			var names = game.Cutscenes.Where( x => x.Contains( search ?? "", StringComparison.OrdinalIgnoreCase ) ).ToArray();
			Log.Info( $"{game.Title}: {names.Length} cutscenes" );
			foreach ( var line in names.Chunk( 8 ) ) Log.Info( $"  {string.Join( "  ", line )}" );
		}
	}

	/// <summary>Smooth frames in a row, and seconds since there was someone to play as.</summary>
	int smooth;
	float waited;
	bool settled;

	RageCutscenePlayer playing;
	string playingName = "";

	public RageSystem( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Update, "RAGE" );

	void Update()
	{
		if ( Scene != Game.ActiveScene || Scene.IsEditor ) return;
		Hitches.Tick();
		Settle();
		Adopt();
		UpdateController();
		if ( Horse.Length > 0 ) { Horse = ""; _ = SpawnHorse(); }
		UpdateMission();
		UpdateCutscene();
		UpdateTravel();
		UpdateTraffic();
		UpdateLaw();
		UpdateWeapons();
		if ( RageController.Current.IsValid() ) RageController.Current.Early();
	}

	async Task SpawnHorse()
	{
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !player.IsValid() || await Sandbox.Mounting.Directory.Mount( "rdr1" ) is not Mounting.RageGameMount { IsMounted: true } source ) return;
		if ( !await source.PrepareAsync() || !player.IsValid() || player.Scene != Scene ) return;
		var horses = source.Models.Where( x => x.Value.Kind == Mounting.AssetKind.Character && Core.Animation.AnimalMoves.IsHorse( Mounting.ModelShelf.NameOf( x.Key ) ) ).Select( x => x.Key ).ToArray();
		if ( horses.Length == 0 ) { Log.Info( "No rideable horses found in RDR1" ); return; }
		var forward = Rotation.FromYaw( player.EyeAngles.yaw );
		var at = player.WorldPosition + forward.Forward * 150;
		var floor = Scene.Trace.Ray( at + Vector3.Up * 70, at + Vector3.Down * 160 ).WithoutTags( "player", "trigger", "ragefolk" ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < 0.6f ) { Log.Info( "Find some level ground in front of you" ); return; }
		var made = Scene.CreateObject( false );
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		made.Name = Game.Random.FromArray( horses );
		made.WorldTransform = new Transform( floor.HitPosition + Vector3.Up * 3, forward );
		var horse = made.AddComponent<RageAnimal>();
		(horse.Mount, horse.Named, horse.Stays) = ("rdr1", made.Name, true);
		made.Enabled = true;
	}

	int weaponsSaid = -1;

	/// <summary>Hands over what the RAGE page or the console asked for.</summary>
	void UpdateWeapons()
	{
		var games = RageCutscenePlayer.Games.Select( Sandbox.Mounting.Directory.Get ).OfType<Mounting.RageGameMount>().Where( x => x.IsMounted ).ToArray();
		var count = games.Sum( x => x.Weapons.Count );
		if ( count != weaponsSaid )
		{
			weaponsSaid = count;
			WeaponList = string.Join( '|', games.SelectMany( x => x.Weapons.Values.OrderBy( w => w.Slot ).ThenBy( w => w.Title ).Select( w => $"{x.Ident}/{w.Model}={w.Title}" ) ) );
		}
		if ( string.IsNullOrEmpty( Give ) ) return;
		var wanted = Give.Trim().ToLowerInvariant();
		Give = "";
		if ( wanted is "none" or "off" ) { RageArms.TakeAll(); return; }
		_ = Hand( wanted );
	}

	async Task Hand( string wanted )
	{
		var (ident, name) = wanted.Split( '/', 2 ) is [var a, var b] ? (a, b) : (null, wanted);
		var games = ident is null ? RageCutscenePlayer.Games : [ident];
		foreach ( var game in games )
		{
			if ( await Sandbox.Mounting.Directory.Mount( game ) is not Mounting.RageGameMount { IsMounted: true } source ) continue;
			// The plain ones, as a gun in gold is no different to fire
			var found = name == "all" ? source.Weapons.Values.Where( x => !x.Title.Contains( '(' ) ).ToArray() : source.Weapons.Values.Where( x => x.Model == name || x.Title.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Take( 1 ).ToArray();
			if ( found.Length == 0 ) continue;
			var arms = RageController.Current.IsValid() ? RageController.Current.Arms : null;
			if ( arms is null ) { await HandToPlayer( source, found ); return; }
			Arm first = null;
			foreach ( var weapon in found ) { var given = RageArms.Give( source, weapon ); first ??= given; }
			if ( name != "all" ) arms.Choose( first );
			return;
		}
		Log.Info( $"There's no weapon called '{wanted}'. rage.weapons lists what there is" );
	}

	/// <summary>s&amp;box's own player gets them in their inventory, as if they'd been picked up.</summary>
	async Task HandToPlayer( Mounting.RageGameMount source, Core.Weapons.WeaponSpec[] weapons )
	{
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !player.IsValid() || player.GetComponent<BaseInventoryComponent>() is not { } inventory || !Networking.IsHost ) return;
		foreach ( var weapon in weapons )
		{
			// It's made from its model, which has to be there first
			await Model.LoadAsync( Mounting.RageGameMount.ModelPath( source, weapon.Model ) );
			// All of them in one frame would be a second of nothing moving
			if ( weapons.Length > 1 ) await GameTask.DelayRealtime( 1 );
			if ( !inventory.IsValid() ) return;
			if ( GameObject.GetPrefab( $"mount://{source.Ident}/entities/weapons/{weapon.Model}.prefab" ) is { } prefab ) inventory.Pickup( prefab );
		}
	}


	RageTraffic traffic;
	float trafficSaid;

	/// <summary>Starts and stops the traffic. It goes with the map that's open, and stays switched on for the next.</summary>
	void UpdateTraffic()
	{
		var open = RageWorld.Current is { } world && world.IsValid() && world.Ready;
		if ( traffic.IsValid() && (!Traffic || !open) ) { traffic.GameObject.Destroy(); traffic = null; }
		// Not until there's ground around whoever's there, as that's more urgent
		if ( Traffic && open && !traffic.IsValid() && settled && going is null && Networking.IsHost )
		{
			var made = Scene.CreateObject( false );
			made.Name = "RAGE Traffic";
			made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			traffic = made.AddComponent<RageTraffic>();
			made.Enabled = true;
		}
		trafficSaid -= Time.Delta;
		if ( trafficSaid > 0 ) return;
		trafficSaid = 0.5f;
		var says = !Traffic ? "" : !open ? "waiting for a map" : traffic.IsValid() ? traffic.Status : "";
		if ( TrafficStatus != says ) TrafficStatus = says;
	}

	RageLaw law;
	const string NoLaw = "there are no police on GTA V's maps yet";

	/// <summary>Has the law of whichever map is open keep an eye on the player.</summary>
	void UpdateLaw()
	{
		var world = RageWorld.Current;
		// GTA V's police go by rules of their own, and they'd need its cars
		var lawless = world.IsValid() && world.Host.Game is Core.Graphics.RageGame.GtaV or Core.Graphics.RageGame.Rdr2;
		var open = world.IsValid() && world.Ready && !lawless;
		if ( law.IsValid() && (!(Law || RageLaw.Needed) || !open || law.World != world) ) { law.GameObject.Destroy(); law = null; }
		if ( (Law || RageLaw.Needed) && open && !law.IsValid() && settled && going is null && Networking.IsHost )
		{
			var made = Scene.CreateObject( false );
			made.Name = "RAGE Law";
			made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			law = world.Host.Game == Core.Graphics.RageGame.Rdr1 ? made.AddComponent<BountyLaw>() : made.AddComponent<StarLaw>();
			made.Enabled = true;
		}
		var says = law.IsValid() ? law.Status : lawless ? NoLaw : "";
		if ( LawStatus != says ) LawStatus = says;
		if ( string.IsNullOrEmpty( LawSet ) ) return;
		var more = LawSet.Trim() == "+";
		var many = more ? law is StarLaw now ? Math.Min( 6, now.Stars + 1 ) : BountyLaw.Bounty + 100 : LawSet.ToInt();
		LawSet = "";
		if ( law is StarLaw stars ) stars.Stars = many; else if ( law is BountyLaw bounty ) bounty.Owe( many );
	}

	float adopting;

	/// <summary>
	/// The Q menu's Mounts tab spawns every model as a prop, stiff as a statue and in a box. Vehicles, people and animals
	/// come to life here instead, however they were spawned.
	/// </summary>
	void Adopt()
	{
		adopting -= Time.Delta;
		if ( adopting > 0 ) return;
		adopting = 0.2f;
		foreach ( var prop in Scene.GetAllComponents<Prop>().ToArray() )
		{
			if ( prop.IsProxy || prop.Model is not { IsError: false } model ) continue;
			var path = model.Name is { Length: > 0 } called && called.Contains( "models/" ) ? called : model.ResourcePath;
			if ( path is null || RageCutscenePlayer.Games.FirstOrDefault( x => path.Contains( $"{x}/models/", StringComparison.OrdinalIgnoreCase ) ) is not { } ident ) continue;
			var vehicle = path.Contains( "/models/vehicles/", StringComparison.OrdinalIgnoreCase );
			if ( !vehicle && !path.Contains( "/models/characters/", StringComparison.OrdinalIgnoreCase ) || Sandbox.Mounting.Directory.Get( ident ) is not Mounting.RageGameMount { IsMounted: true } game ) continue;
			var made = prop.GameObject;
			var name = System.IO.Path.GetFileNameWithoutExtension( path );
			prop.Destroy();
			foreach ( var part in made.Components.GetAll( FindMode.EverythingInSelf ).Where( x => x is ModelRenderer or Collider or Rigidbody ).ToArray() ) part.Destroy();
			RageBody body = vehicle ? made.AddComponent<RageVehicle>() : CharacterPrefabLoader.Add( made, game, name );
			(body.Mount, body.Named) = (ident, name);
			if ( made.Network.Active ) made.Network.Refresh();
		}
	}

	RageMission mission;
	string missionName = "";

	/// <summary>Starts and stops missions. Nothing starts one but whoever asks for it.</summary>
	void UpdateMission()
	{
		var open = RageWorld.Current is { } world && world.IsValid() && world.Ready ? world.Host.Ident : null;
		var list = open is null ? "" : string.Join( '|', RageMission.All.Where( x => x.Mount == open ).Select( x => $"{x.Mount}/{x.Name}={x.Title}" ) );
		if ( MissionList != list ) MissionList = list;
		var says = mission.IsValid() ? mission.Status : "";
		if ( MissionStatus != says ) MissionStatus = says;

		// It's over
		if ( missionName.Length > 0 && !mission.IsValid() )
		{
			if ( Mission == missionName ) Mission = "";
			missionName = "";
		}
		if ( (Mission ?? "") == missionName ) return;
		// Set by a launch option this is here before the map has loaded
		if ( !string.IsNullOrEmpty( Mission ) && (!settled || open is null) )
		{
			if ( !settled ) return;
			Log.Info( "Open Liberty City first, from the maps under GTA IV. Its missions are played on it" );
			Mission = missionName;
			return;
		}
		if ( mission.IsValid() ) mission.GameObject.Destroy();
		mission = null;
		missionName = Mission ?? "";
		if ( missionName.Length == 0 ) return;

		var wanted = missionName.Trim().Split( '/' )[^1];
		if ( !Networking.IsHost || RageMission.All.FirstOrDefault( x => x.Mount == open && (x.Name.Equals( wanted, StringComparison.OrdinalIgnoreCase ) || x.Title.Equals( wanted, StringComparison.OrdinalIgnoreCase )) ) is not { } info )
		{
			Log.Info( $"There's no mission called '{wanted}' for this map. rage.missions lists what there is" );
			Mission = missionName = "";
			return;
		}
		var stage = Scene.CreateObject( false );
		stage.Name = $"Mission {info.Title}";
		stage.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		mission = info.Make( stage );
		mission.Info = info;
		stage.Enabled = true;
	}

	/// <summary>Where the player is being taken, for as long as the ground there isn't.</summary>
	Vector3? going;
	/// <summary>Which way they'll face there, or null if that's no matter.</summary>
	float? facing;
	/// <summary>Whether they're on their way.</summary>
	internal bool Travelling => going is not null;

	/// <summary>Takes the player somewhere on the map that's open.</summary>
	internal void Take( Vector3 there, float heading )
	{
		(going, facing, leftAt) = (there, heading, 0);
		if ( Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy ) is { } player ) Put( player, there, heading );
	}
	RealTimeSince leftAt;
	/// <summary>The map whose places the RAGE page has.</summary>
	RageWorld listed;

	/// <summary>Takes the player to a place on the map, and puts them down once there's something to stand on.</summary>
	void UpdateTravel()
	{
		var world = RageWorld.Current;
		var open = world.IsValid() && world.Ready;
		if ( listed != (open ? world : null) )
		{
			listed = open ? world : null;
			OpenWorld = open ? world.Host.Ident : "";
			WorldPlaces = open ? string.Join( '|', world.Map.Places.Select( x => x.Name ) ) : "";
		}
		if ( !open ) { going = null; return; }
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !string.IsNullOrEmpty( GoTo ) )
		{
			var wanted = GoTo.Trim();
			GoTo = "";
			var place = world.Map.Places.Where( x => x.Name.Contains( wanted, StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x.Name.Length ).FirstOrDefault();
			if ( place.Name is null ) Log.Info( $"There's no '{wanted}' on this map. rage.places lists what there is" );
			else if ( player.IsValid() )
			{
				(going, facing, leftAt) = (Mounting.ModelFactory.ToVector( world.Host.Axes.Position( place.Position ) ) + Vector3.Up * 40, null, 0);
				// So it's let go of where they were, and starts on where they'll be
				Put( player, going.Value, null );
			}
		}
		if ( going is not { } there || !player.IsValid() ) return;
		world.Expect( there );
		Put( player, there, facing );
		if ( !world.IsSolidAt( there ) && leftAt < 15 || leftAt < 0.3f ) return;
		going = null;
		// Straight down if it's open above them, and otherwise from as high as anything there is
		var tr = Scene.Trace.Ray( there, there + Vector3.Down * 200 ).Radius( 14 ).WithTag( "world" ).Run();
		if ( !tr.Hit || tr.StartedSolid ) tr = Scene.Trace.Ray( there + Vector3.Up * 4000, there + Vector3.Down * 2000 ).Radius( 14 ).WithTag( "world" ).Run();
		Put( player, tr.Hit ? tr.EndPosition + Vector3.Up * 2 : there, facing );
	}

	static void Put( PlayerController player, Vector3 position, float? yaw )
	{
		player.WorldPosition = position;
		if ( yaw is { } way ) player.EyeAngles = new Angles( 0, way, 0 );
		player.Transform.ClearInterpolation();
		if ( player.Body.IsValid() ) player.Body.Velocity = 0;
		player.GetComponent<RageController>()?.Put( position, yaw );
	}

	/// <summary>
	/// Waits for someone to spawn, and for the game to finish what it does after loading a map. It needs the most memory
	/// then, and starting a cutscene on top of that can be more than a PC has.
	/// </summary>
	void Settle()
	{
		if ( settled || !Scene.GetAllComponents<PlayerController>().Any( x => !x.IsProxy ) ) return;
		waited += Math.Min( RealTime.Delta, 1 );
		smooth = RealTime.Delta < 0.1f ? smooth + 1 : 0;
		settled = smooth > 90 && waited > 5 || waited > 40;
	}

	void UpdateController()
	{
		// Menus take the keys away from the player, who's still the one it's on
		var players = Scene.GetAllComponents<PlayerController>().Where( x => !x.IsProxy );
		var player = players.FirstOrDefault( x => x.GetComponent<RageController>( true ).IsValid() ) ?? players.FirstOrDefault( x => x.UseInputControls );
		var wanted = Controller?.Trim().ToLowerInvariant() is { } game && RageCutscenePlayer.Games.Contains( game ) ? game : null;
		if ( !player.IsValid() ) return;

		var current = player.GetComponent<RageController>( true );
		if ( current.IsValid() && (wanted is null || current.Mount != wanted || current.Character != Character) )
		{
			current.Destroy();
			current = null;
		}
		// Set by a launch option this is here before the map has finished loading
		if ( wanted is null || current.IsValid() || !settled ) return;
		var added = player.GameObject.AddComponent<RageController>( false );
		added.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		added.Mount = wanted;
		added.Character = Character;
		added.Enabled = true;
	}

	void UpdateCutscene()
	{
		// It ended or was skipped
		if ( playingName.Length > 0 && !playing.IsValid() )
		{
			if ( Cutscene == playingName ) Cutscene = "";
			playingName = "";
		}
		if ( (Cutscene ?? "") == playingName ) return;
		// Set by a launch option this is here before the map has loaded, so hold on until there's someone to watch
		if ( !string.IsNullOrEmpty( Cutscene ) && !settled ) return;

		if ( playing.IsValid() ) playing.GameObject.Destroy();
		playing = null;
		playingName = Cutscene ?? "";
		if ( playingName.Length == 0 ) return;

		var stage = Scene.CreateObject( false );
		stage.Name = $"Cutscene {playingName}";
		stage.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		playing = stage.AddComponent<RageCutscenePlayer>();
		(playing.Mount, playing.SceneName) = playingName.Trim().Split( '/', 2 ) is [var game, var name] ? (game, name) : (null, playingName.Trim());
		stage.Enabled = true;
	}
}
