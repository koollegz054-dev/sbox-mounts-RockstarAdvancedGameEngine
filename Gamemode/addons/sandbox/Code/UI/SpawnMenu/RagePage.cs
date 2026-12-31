using Sandbox.Mounting;
using Sandbox.UI;
using Sandbox.UI.Construct;

namespace Sandbox;

/// <summary>
/// Controls for the RAGE mounts: who to play as, the cutscene player, and on a tab of their own the missions. The mounts' own types aren't
/// visible here, so like <see cref="MountedHandsSystem"/> this sets their console variables by name.
/// </summary>
[Icon( "movie" ), Title( "RAGE" ), Group( "#spawnmenu.utility.group.utilities" ), Order( 50 )]
public sealed class RagePage : UtilityPage
{
	static readonly string[] Idents = ["gtaiv", "rdr1", "gtav", "rdr2"];

	/// <summary>The game somebody is being played from, or null.</summary>
	internal static string Playing => ConsoleSystem.GetValue( "rage.controller" ) is { } ident && Idents.Contains( ident ) ? ident : null;

	readonly RageCharacterPicker _character;
	readonly Tabs _tabs = new();
	readonly Panel _play, _missions, _missionList, _list, _characterRow, _weapons, _world, _sky, _traffic, _law, _wanted;
	readonly Label _missionNote, _weaponNote, _worldNote, _trafficNote, _lawNote;
	readonly TextEntry _filter;
	readonly UIButton _stop, _stopMission, _horse;
	readonly Label _honor;
	string _shown, _offered;

	/// <summary>Only offered to people who have one of the games installed.</summary>
	public override bool IsPageVisible() => Installed.Any();

	static IEnumerable<BaseGameMount> Installed => Idents.Select( Mounting.Directory.Get ).Where( x => x is { IsInstalled: true } );

	public RagePage()
	{
		AddClass( "page" );
		AddChild( new UISheet { Target = _tabs, PropertyFilter = UISheet.PropertiesAndButtons } );
		_missions = Column( this );
		_missions.AddChild( new Label { Text = "Missions", Classes = "section-header" } );
		_missionList = Column( _missions );
		_stopMission = _missions.AddChild( new UIButton { Text = "Stop mission", Icon = "stop" } );
		_stopMission.Style.MarginTop = 7;
		_stopMission.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.mission", "" ) );
		_missionNote = _missions.AddChild( new Label { Classes = "note", Tokenize = false } );

		_play = Column( this );
		_play.AddChild( new UISheet { Target = new PlayingAs(), PropertyFilter = UISheet.PropertiesAndButtons } );
		// Rows and boxes only look like the ones above inside a sheet, so these are in ones with nothing else in them
		var sheet = _play.AddChild( new UISheet() );
		sheet.Style.MarginTop = 7;
		_characterRow = sheet.Add.Panel( "sheet-row" );
		_characterRow.AddChild( new UIHintLabel { Text = "Character", Hint = "Who to play as. Everyone the game has is in the list, with the ones you'd know first." } ).AddClass( "label" );
		_character = _characterRow.Add.Panel( "control" ).AddChild( new RageCharacterPicker() );
		_horse = _play.AddChild( new UIButton { Text = "Spawn RDR1 horse", Icon = "add_circle" } );
		_horse.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.horse", "spawn" ) );
		_honor = _play.AddChild( new Label { Classes = "note", Tokenize = false } );
		_play.AddChild( new Label { Text = "WASD walks, hold Run to jog and tap it to sprint. Jump, and Duck to crouch. Press V in GTA V or RDR2 for first person. Use gets into cars and wagons and onto horses.", Classes = "note" } );

		_play.AddChild( new Label { Text = "Weapons", Classes = "section-header" } );
		_weapons = _play.Add.Panel();
		_weapons.Style.FlexDirection = FlexDirection.Column;
		sheet = _weapons.AddChild( new UISheet() );
		var weapon = sheet.Add.Panel( "sheet-row" );
		weapon.AddChild( new UIHintLabel { Text = "Give me", Hint = "Any weapon from any of the games, with all the ammunition it can take. Picking one you have fills it up again." } ).AddClass( "label" );
		weapon.Add.Panel( "control" ).AddChild( new RageWeaponPicker() );
		var drop = _weapons.AddChild( new UIButton { Text = "Take them all away", Icon = "delete" } );
		drop.Style.MarginTop = 7;
		drop.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.give", "none" ) );
		_weaponNote = _play.AddChild( new Label { Classes = "note", Tokenize = false } );

		_play.AddChild( new Label { Text = "Map", Classes = "section-header" } );
		_world = _play.Add.Panel();
		_world.Style.FlexDirection = FlexDirection.Column;
		sheet = _world.AddChild( new UISheet() );
		var place = sheet.Add.Panel( "sheet-row" );
		place.AddChild( new UIHintLabel { Text = "Go to", Hint = "Takes you to a place on the map that's open." } ).AddClass( "label" );
		place.Add.Panel( "control" ).AddChild( new RagePlacePicker() );
		sheet = _world.AddChild( new UISheet { Target = new Seeing(), PropertyFilter = UISheet.PropertiesAndButtons } );
		sheet.Style.MarginTop = 7;
		_worldNote = _play.AddChild( new Label { Classes = "note", Tokenize = false } );

		_sky = _play.Add.Panel();
		_sky.Style.FlexDirection = FlexDirection.Column;
		_sky.AddChild( new Label { Text = "Time and weather", Classes = "section-header" } );
		_sky.AddChild( new UISheet { Target = new RageSky(), PropertyFilter = UISheet.PropertiesAndButtons } );
		sheet = _sky.AddChild( new UISheet() );
		sheet.Style.MarginTop = 7;
		var weather = sheet.Add.Panel( "sheet-row" );
		weather.AddChild( new UIHintLabel { Text = "Weather", Hint = "Every weather the game's own files describe. The sky, sun, haze and colours all go along with it." } ).AddClass( "label" );
		weather.Add.Panel( "control" ).AddChild( new RageWeatherPicker() );

		_play.AddChild( new Label { Text = "Traffic and people", Classes = "section-header" } );
		_traffic = _play.Add.Panel();
		_traffic.Style.FlexDirection = FlexDirection.Column;
		_traffic.AddChild( new UISheet { Target = new RageTrafficSettings(), PropertyFilter = UISheet.PropertiesAndButtons } );
		_trafficNote = _play.AddChild( new Label { Classes = "note", Tokenize = false } );

		_law = Column( _play );
		_law.AddChild( new Label { Text = "The law", Classes = "section-header" } );
		_law.AddChild( new UISheet { Target = new RageLawSettings(), PropertyFilter = UISheet.PropertiesAndButtons } );
		_wanted = _law.Add.Panel();
		_wanted.Style.FlexDirection = FlexDirection.Row;
		_wanted.Style.MarginTop = 7;
		AddLaw( "Make me wanted", "local_police", "+" );
		AddLaw( "Clear my name", "how_to_reg", "0" ).Style.MarginLeft = 7;
		_lawNote = _law.AddChild( new Label { Classes = "note", Tokenize = false } );

		_play.AddChild( new Label { Text = "Cutscenes", Classes = "section-header" } );
		_play.AddChild( new UISheet { Target = new Watching(), PropertyFilter = UISheet.PropertiesAndButtons } );
		sheet = _play.AddChild( new UISheet() );
		sheet.Style.MarginTop = 7;
		_filter = sheet.AddChild( new TextEntry { Placeholder = "Search cutscenes", Icon = "search", HasClearButton = true } );
		_filter.AddClass( "text-field" );
		_stop = _play.AddChild( new UIButton { Text = "Stop cutscene", Icon = "stop" } );
		_stop.Style.MarginTop = 7;
		_stop.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.cutscene", "" ) );
		_list = _play.Add.Panel();
		_list.Style.FlexDirection = FlexDirection.Column;
		_list.Style.MarginTop = 7;
		AddChild( new Label { Text = "RAGE mounts, version 40, Missionsplinter", Classes = "note" } );
	}

	/// <summary>A button that has the law think better or worse of the player.</summary>
	UIButton AddLaw( string text, string icon, string value )
	{
		var button = _wanted.AddChild( new UIButton { Text = text, Icon = icon } );
		button.Style.FlexGrow = 1;
		button.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.law.set", value ) );
		return button;
	}

	static Panel Column( Panel under )
	{
		var made = under.Add.Panel();
		made.Style.FlexDirection = FlexDirection.Column;
		return made;
	}

	/// <summary>Every mission of the map that's open, as "game/name=title". None if that isn't one with missions.</summary>
	static string[] Missions => (ConsoleSystem.GetValue( "rage.mission.list" ) ?? "").Split( '|', StringSplitOptions.RemoveEmptyEntries );

	void TickMissions()
	{
		var missions = _tabs.Show == Tab.Missions;
		_missions.Style.Display = missions ? DisplayMode.Flex : DisplayMode.None;
		_play.Style.Display = missions ? DisplayMode.None : DisplayMode.Flex;
		if ( !missions ) return;
		var (offered, on) = (Missions, ConsoleSystem.GetValue( "rage.mission" ));
		var playing = !string.IsNullOrEmpty( on );
		_stopMission.Style.Display = playing ? DisplayMode.Flex : DisplayMode.None;
		_missionNote.Text = offered.Length == 0 ? "Open a map first: start a new game and pick Liberty City or New Austin from the maps, under GTA IV or RDR1. Missions are played on them, and none starts by itself."
			: playing ? $"Now: {(ConsoleSystem.GetValue( "rage.mission.status" ) is { Length: > 0 } doing ? doing : "getting ready")}. Stopping puts everything back as it was."
			: "Click one to play it. It takes you to where it begins, as whoever it's about, and plays its cutscene first. Jump skips that. If it goes wrong, Reload tries again.";
		var key = string.Join( '|', offered );
		if ( key == _offered ) return;
		_offered = key;
		_missionList.DeleteChildren( true );
		foreach ( var mission in offered ) if ( mission.Split( '=', 2 ) is [var name, var title] ) AddRow( _missionList, title, "rage.mission", name );
	}

	public override void Tick()
	{
		base.Tick();
		TickMissions();
		_stop.Style.Display = string.IsNullOrEmpty( ConsoleSystem.GetValue( "rage.cutscene" ) ) ? DisplayMode.None : DisplayMode.Flex;
		_characterRow.Style.Display = _character.Ident is null ? DisplayMode.None : DisplayMode.Flex;
		_horse.Style.Display = Playing == "rdr1" || ConsoleSystem.GetValue( "rage.world" ) == "rdr1" ? DisplayMode.Flex : DisplayMode.None;
		_honor.Style.Display = Playing == "rdr2" ? DisplayMode.Flex : DisplayMode.None;
		if ( Playing == "rdr2" && int.TryParse( ConsoleSystem.GetValue( "rage.honor" ), out var honor ) )
			_honor.Text = $"Honor  {honor:+0;-0;0}   •   {(honor >= 0 ? "High" : "Low")}     Hold Run while talking to ask someone to follow you.";
		var armed = RageWeaponPicker.Weapons.Length > 0;
		_weapons.Style.Display = armed ? DisplayMode.Flex : DisplayMode.None;
		_weaponNote.Text = !armed ? "Mount a game under Cutscenes below, or play as someone, to get its weapons."
			: _character.Ident is null ? "Play as someone above to use these the way their game does. Without that they go in your own inventory."
			: "Left mouse fires and right mouse aims. Reload loads. The wheel or 1 to 8 picks one, 0 or H puts it away or takes it out again."
				+ _character.Ident switch
				{
					"rdr1" => " Hold Tab for the weapon wheel. Caps Lock or the middle mouse button while aiming is Dead Eye. Guns work on horses and wagons too.",
					"gtav" => " Hold Tab for the weapon wheel. Caps Lock or the middle mouse button is what only one of them can do: Michael slows time down on foot, Franklin while he drives, and Trevor can't be hurt for a while.",
					"rdr2" => " Hold Tab for the weapon wheel, and turn the mouse wheel there for others of the same kind. Caps Lock or the middle mouse button while aiming is Dead Eye. The three cores in the corner are health, breath for sprinting, and Dead Eye.",
					_ => " With a sniper rifle, aiming looks through the scope and the wheel zooms."
				};

		var open = RagePlacePicker.Places.Length > 0;
		_world.Style.Display = open ? DisplayMode.Flex : DisplayMode.None;
		_worldNote.Text = open ? ConsoleSystem.GetValue( "rage.world.status" ) : "To walk around Liberty City, New Austin, Los Santos, North Yankton, the five states of Red Dead Redemption 2 or Guarma, start a new game and pick it from the maps, under GTA IV, RDR1, GTA V or RDR2.";

		_sky.Style.Display = RageSky.Now is null ? DisplayMode.None : DisplayMode.Flex;

		_traffic.Style.Display = open ? DisplayMode.Flex : DisplayMode.None;
		var on = RageTrafficSettings.IsOn;
		var doing = ConsoleSystem.GetValue( "rage.traffic.status" );
		_trafficNote.Text = !open ? "Needs a map from one of the games to be open. Los Santos has people on foot, but no cars yet, and Red Dead Redemption 2 has neither."
			: on ? $"Now: {(string.IsNullOrEmpty( doing ) ? "starting" : doing)}. If it stutters, give it a moment or turn the amount down."
			: "Warning: turning this on causes a lag spike. The game can freeze for several seconds while the first vehicles and people load, and stutter for a minute after. That isn't a crash, so don't close it.";

		_law.Style.Display = open ? DisplayMode.Flex : DisplayMode.None;
		if ( open )
		{
			var hunts = RageLawSettings.IsOn;
			_wanted.Style.Display = hunts ? DisplayMode.Flex : DisplayMode.None;
			_lawNote.Text = !hunts ? "Nobody minds what you do."
				: ConsoleSystem.GetValue( "rage.law.status" ) is { Length: > 0 } wants ? $"Now: {wants}."
				: "You aren't wanted. In GTA IV, get out of the flashing circle on the minimap and stay out of sight. In RDR1, silence the witness, outrun the posse, or stand still with your gun away to give up.";
		}

		var key = $"{_filter.Text}|{string.Join( ',', Installed.Select( x => $"{x.Ident}{x.IsMounted}{x.IsIndexed}" ) )}";
		if ( key == _shown ) return;
		_shown = key;
		Rebuild();
	}

	void Rebuild()
	{
		_list.DeleteChildren( true );
		// Several words can be in any order
		var words = (_filter.Text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		foreach ( var game in Installed )
		{
			_list.AddChild( new Label { Text = game.Title, Classes = "section-header", Tokenize = false } );
			if ( !game.IsMounted )
			{
				var mount = _list.AddChild( new UIButton { Text = $"Mount {game.Title}", Icon = "add_circle" } );
				mount.AddEventListener( "onclick", () => _ = Mounting.Directory.Mount( game.Ident ) );
				continue;
			}
			if ( !game.IsIndexed )
			{
				_ = game.PrepareAsync();
				_list.AddChild( new Label { Text = "Reading archives…", Classes = "note" } );
				continue;
			}

			var scenes = game.GetAll( ResourceType.PrefabFile ).Where( x => x.Tags.Contains( "cutscene" ) && words.All( w => x.Name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ).OrderBy( x => x.Name ).ToArray();
			// Long lists are slow to lay out, the search narrows them down
			foreach ( var scene in scenes.Take( 60 ) ) AddRow( _list, scene.Name, "rage.cutscene", $"{game.Ident}/{scene.Name}" );
			var rest = scenes.Length - 60;
			if ( scenes.Length == 0 || rest > 0 )
				_list.AddChild( new Label { Text = rest > 0 ? $"{rest} more, search to find them" : "No cutscenes found", Classes = "note" } );
		}
	}

	/// <summary>Something to play, which clicking on tells one of the console variables.</summary>
	static void AddRow( Panel list, string title, string variable, string value )
	{
		var row = list.Add.Panel( "list-entry clickable" );
		row.Style.MinHeight = 32;
		row.AddEventListener( "onclick", () => ConsoleSystem.SetValue( variable, value ) );
		row.Add.Panel( "list-entry-info" ).AddChild( new Label { Text = title, Classes = "list-entry-name", Tokenize = false } );
		row.Add.Panel( "list-entry-action" ).Add.Icon( "play_arrow" );
	}

	public enum Tab { Play, Missions }

	/// <summary>Which half of the page is there. Two of them are shown as buttons side by side.</summary>
	sealed class Tabs
	{
		[Property, Title( "Show" ), Description( "Everything there is to play with, or the missions." )]
		public Tab Show { get; set; }
	}

	public enum ControllerStyle
	{
		Off,
		[Title( "GTA IV" )] GtaIv,
		[Title( "Red Dead" )] Rdr1,
		[Title( "GTA V" )] GtaV,
		[Title( "Red Dead 2" )] Rdr2
	}

	sealed class PlayingAs
	{
		[Property, Title( "Play as" ), Description( "Puts you in charge of a character from the game, with its own body, movement and camera. Off brings you back." )]
		public ControllerStyle Controller
		{
			get => ConsoleSystem.GetValue( "rage.controller" ) switch { "gtaiv" => ControllerStyle.GtaIv, "rdr1" => ControllerStyle.Rdr1, "gtav" => ControllerStyle.GtaV, "rdr2" => ControllerStyle.Rdr2, _ => ControllerStyle.Off };
			set
			{
				var next = value switch { ControllerStyle.GtaIv => "gtaiv", ControllerStyle.Rdr1 => "rdr1", ControllerStyle.GtaV => "gtav", ControllerStyle.Rdr2 => "rdr2", _ => "off" };
				if ( next == ConsoleSystem.GetValue( "rage.controller" ) ) return;
				ConsoleSystem.SetValue( "rage.character", "" );
				ConsoleSystem.SetValue( "rage.controller", next );
			}
		}
	}

	sealed class Seeing
	{
		[Property, Title( "Detail" ), Description( "How far away things turn into simpler versions of themselves, compared to the game. Less is faster." ), Range( 0.5f, 2 ), Step( 0.1f )]
		public float Detail
		{
			get => float.TryParse( ConsoleSystem.GetValue( "rage.detail" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 1;
			set => ConsoleSystem.SetValue( "rage.detail", value.ToString( "0.0", System.Globalization.CultureInfo.InvariantCulture ) );
		}

		[Property, Title( "View distance" ), Description( "Where the haze has hidden everything, compared to the usual. Nothing past it is loaded or drawn, so less is faster." ), Range( 0.4f, 2 ), Step( 0.1f )]
		public float Sight
		{
			get => float.TryParse( ConsoleSystem.GetValue( "rage.sight" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 1;
			set => ConsoleSystem.SetValue( "rage.sight", value.ToString( "0.0", System.Globalization.CultureInfo.InvariantCulture ) );
		}

		[Property, Title( "Minimap" ), Description( "The game's own small map in the corner, while you play as someone from the games." )]
		public bool Minimap
		{
			get => ConsoleSystem.GetValue( "rage.minimap" )?.ToLowerInvariant() is not ("0" or "false");
			set => ConsoleSystem.SetValue( "rage.minimap", value ? "1" : "0" );
		}
	}

	/// <summary>The time of the day and the weather on the map that's open.</summary>
	public sealed class RageSky
	{
		/// <summary>The hour, the weather and every weather there is, or null while no map has a sky of its own.</summary>
		public static string[] Now => (ConsoleSystem.GetValue( "rage.sky.status" ) ?? "").Split( '|' ) is { Length: 3 } parts ? parts : null;

		[Property, Title( "Time of day" ), Description( "From 0 to 24. The games' own colours for every hour of the day." ), Range( 0, 24 ), Step( 0.25f )]
		public float Hour
		{
			get => Now is { } now && float.TryParse( now[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 12;
			set => ConsoleSystem.SetValue( "rage.time", value.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture ) );
		}

		[Property, Title( "Time passes" ), Description( "An hour there takes two minutes." )]
		public bool Passes
		{
			get => ConsoleSystem.GetValue( "rage.time.passes" )?.ToLowerInvariant() is "1" or "true";
			set => ConsoleSystem.SetValue( "rage.time.passes", value ? "1" : "0" );
		}
	}

	/// <summary>Off until it's asked for, every time the game starts.</summary>
	public sealed class RageTrafficSettings
	{
		public static bool IsOn => ConsoleSystem.GetValue( "rage.traffic" )?.ToLowerInvariant() is "1" or "true";

		[Property, Title( "Traffic" ), Description( "Fills the map with its game's own drivers, riders and passers-by, on the game's own roads and paths. Turning it on causes a lag spike, which isn't a crash." )]
		public bool Traffic
		{
			get => IsOn;
			set => ConsoleSystem.SetValue( "rage.traffic", value ? "1" : "0" );
		}

		[Property, Title( "Armed civilians (1 in N)" ), Description( "Zero switches off concealed sidearms." ), Range( 0, 50 ), Step( 1 )]
		public int Odds
		{
			get => int.TryParse( ConsoleSystem.GetValue( "rage.civilian.odds" ), out var v ) ? v : 6;
			set => ConsoleSystem.SetValue( "rage.civilian.odds", value.ToString() );
		}

		[Property, Title( "Amount" ), Description( "How many of them there are, compared to the usual. Less is faster." ), Range( 0.25f, 2 ), Step( 0.25f )]
		public float Amount
		{
			get => float.TryParse( ConsoleSystem.GetValue( "rage.traffic.amount" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 1;
			set => ConsoleSystem.SetValue( "rage.traffic.amount", value.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture ) );
		}
	}

	/// <summary>GTA IV's police and its stars, or Red Dead Redemption's lawmen and the bounty.</summary>
	public sealed class RageLawSettings
	{
		public static bool IsOn => ConsoleSystem.GetValue( "rage.law" )?.ToLowerInvariant() is not ("0" or "false");

		[Property, Title( "Wanted system" ), Description( "The police come after you for what you do in Liberty City, by stars. In New Austin witnesses have to tell on you first, and it's a price on your head." )]
		public bool Law
		{
			get => IsOn;
			set => ConsoleSystem.SetValue( "rage.law", value ? "1" : "0" );
		}
	}

	sealed class Watching
	{
		[Property, Title( "Play on the map" ), Description( "With the map of the same game open, cutscenes play right where they happen on it. Off gives them a stage of their own." )]
		public bool OnMap
		{
			get => ConsoleSystem.GetValue( "rage.cutscene.onmap" )?.ToLowerInvariant() is not ("0" or "false");
			set => ConsoleSystem.SetValue( "rage.cutscene.onmap", value ? "1" : "0" );
		}

		[Property, Title( "Subtitles" ), Description( "What's said in Red Dead Redemption's cutscenes and in both games' missions." )]
		public bool Subtitles
		{
			get => ConsoleSystem.GetValue( "rage.subtitles" )?.ToLowerInvariant() is not ("0" or "false");
			set => ConsoleSystem.SetValue( "rage.subtitles", value ? "1" : "0" );
		}
	}
}

/// <summary>A dropdown of everyone in the game that's being played, with a box at the top to find somebody by typing.</summary>
public sealed class RageCharacterPicker : DropDown
{
	/// <summary>How many to list at once. There are hundreds, and long lists are slow to lay out.</summary>
	const int Most = 80;

	/// <summary>The ones people know, by the name of their model. The first is who you get without choosing.</summary>
	static readonly Dictionary<string, (string Model, string Name)[]> Known = new()
	{
		["gtaiv"] =
		[
			("player", "Niko Bellic"), ("player_tlad", "Johnny Klebitz"), ("player_tbogt", "Luis Lopez"), ("ig_roman", "Roman Bellic"), ("ig_liljacob", "Little Jacob"), ("ig_brucie", "Brucie Kibbutz"),
			("ig_packie_mc", "Packie McReary"), ("ig_katemc", "Kate McReary"), ("ig_dwayne", "Dwayne Forge"), ("ig_playboy_x", "Playboy X"), ("ig_mallorie", "Mallorie Bardas"), ("ig_michelle", "Michelle"),
			("ig_vlad", "Vlad Glebov"), ("ig_faustin", "Mikhail Faustin"), ("ig_dmitri", "Dimitri Rascalov"), ("ig_bulgarin", "Ray Bulgarin"), ("ig_darko", "Darko Brevic"), ("ig_francis_mc", "Francis McReary"),
			("ig_derrick_mc", "Derrick McReary"), ("ig_ray_boccino", "Ray Boccino"), ("ig_phil_bell", "Phil Bell"), ("ig_bernie_crane", "Bernie Crane"), ("ig_badman", "Badman"), ("ig_tony", "Tony Prince"),
			("ig_yusef", "Yusuf Amir"), ("ig_billy", "Billy Grey"), ("ig_ashleya", "Ashley Butler")
		],
		["rdr1"] =
		[
			("player_default", "John Marston"), ("player_jack_default", "Jack Marston"), ("com_wife", "Abigail Marston"), ("anc_son", "Jack Marston, young"), ("anc_uncle", "Uncle"),
			("com_ranchersdaughter", "Bonnie MacFarlane"), ("anc_drewmcfarlane", "Drew MacFarlane"), ("com_marshal", "Marshal Johnson"), ("com_snakeoilmerchant", "Nigel West Dickens"),
			("com_graverobber", "Seth Briars"), ("com_outlaw", "Irish"), ("com_famousgunslinger", "Landon Ricketts"), ("com_mexicangirl", "Luisa Fortuna"), ("com_mexicanrebelleader", "Abraham Reyes"),
			("com_mexicanhenchman", "Captain de Santa"), ("anc_mexicantyrant", "Colonel Allende"), ("anc_firstoldfriend", "Bill Williamson"), ("anc_secondoldfriend", "Javier Escuella"),
			("anc_nemesis", "Dutch van der Linde"), ("com_firstfbiagent", "Edgar Ross"), ("anc_secondfbiagent", "Archer Fordham"), ("com_anthropologist", "Harold MacDougal"), ("rcm_mysteryman", "The Strange Man"),
			("player_legend", "John, Legend of the West"), ("player_elegantsuit", "John, elegant suit"), ("player_bandito", "John, bandito"), ("player_oldduster", "John, duster coat"), ("player_oldponcho", "John, poncho"),
			("player_usarmy", "John, US Army"), ("player_rancher", "John, rancher"), ("player_mexicanrebel", "John, rebel"), ("player_social", "John, gentleman")
		],
		["gtav"] =
		[
			("player_one", "Franklin Clinton"), ("player_zero", "Michael De Santa"), ("player_two", "Trevor Philips"), ("ig_lamardavis", "Lamar Davis"), ("ig_lestercrest", "Lester Crest"),
			("ig_amandatownley", "Amanda De Santa"), ("ig_jimmydisanto", "Jimmy De Santa"), ("ig_tracydisanto", "Tracey De Santa"), ("ig_nervousron", "Ron Jakowski"), ("ig_wade", "Wade Hebert"),
			("ig_floyd", "Floyd Hebert"), ("ig_davenorton", "Dave Norton"), ("ig_stevehains", "Steve Haines"), ("ig_devin", "Devin Weston"), ("ig_molly", "Molly Schultz"), ("ig_brad", "Brad Snider"),
			("ig_johnnyklebitz", "Johnny Klebitz"), ("ig_ashley", "Ashley Butler"), ("ig_denise", "Denise Clinton"), ("ig_tanisha", "Tanisha Jackson"), ("ig_tonya", "Tonya Wiggins"), ("ig_stretch", "Stretch"),
			("ig_drfriedlander", "Dr. Friedlander"), ("ig_fabien", "Fabien LaRouche"), ("ig_lazlow", "Lazlow Jones"), ("ig_siemonyetarian", "Simeon Yetarian"), ("ig_solomon", "Solomon Richards"),
			("ig_taocheng", "Tao Cheng"), ("ig_patricia", "Patricia Madrazo"), ("ig_mrsphillips", "Mrs. Philips"), ("ig_oneil", "O'Neil brother"), ("ig_beverly", "Beverly Felton"), ("ig_dom", "Dom Beasley"),
			("ig_barry", "Barry"), ("ig_josh", "Josh Bernstein"), ("ig_abigail", "Abigail Mathers"), ("ig_orleans", "Bigfoot"), ("u_m_y_imporage", "Impotent Rage"), ("u_m_y_pogo_01", "Pogo the Monkey"),
			("s_m_m_movalien_01", "Alien")
		],
		["rdr2"] =
		[
			("player_zero", "Arthur Morgan"), ("player_three", "John Marston"), ("cs_dutch", "Dutch van der Linde"), ("cs_hoseamatthews", "Hosea Matthews"), ("cs_micahbell", "Micah Bell"),
			("cs_mrsadler", "Sadie Adler"), ("cs_charlessmith", "Charles Smith"), ("cs_javierescuella", "Javier Escuella"), ("cs_billwilliamson", "Bill Williamson"), ("cs_lenny", "Lenny Summers"),
			("cs_sean", "Sean MacGuire"), ("cs_kieran", "Kieran Duffy"), ("cs_abigailroberts", "Abigail Roberts"), ("cs_jackmarston", "Jack Marston"), ("cs_jackmarston_teen", "Jack Marston, older"),
			("cs_johnmarston", "John Marston, in cutscenes"), ("cs_uncle", "Uncle"), ("cs_susangrimshaw", "Susan Grimshaw"), ("cs_karen", "Karen Jones"), ("cs_marybeth", "Mary-Beth Gaskill"),
			("cs_tilly", "Tilly Jackson"), ("cs_mollyoshea", "Molly O'Shea"), ("cs_mrpearson", "Simon Pearson"), ("cs_leostrauss", "Leopold Strauss"), ("cs_revswanson", "Reverend Swanson"),
			("cs_josiahtrelawny", "Josiah Trelawny"), ("cs_marylinton", "Mary Linton"), ("cs_miltonandrews", "Agent Milton"), ("cs_edgarross", "Edgar Ross"), ("cs_colmodriscoll", "Colm O'Driscoll"),
			("cs_leviticuscornwall", "Leviticus Cornwall"), ("cs_bronte", "Angelo Bronte"), ("cs_eagleflies", "Eagle Flies"), ("cs_rainsfall", "Rains Fall"), ("cs_catherinebraithwaite", "Catherine Braithwaite"),
			("cs_penelopebraithwaite", "Penelope Braithwaite"), ("cs_beaugray", "Beau Gray"), ("cs_tavishgray", "Tavish Gray"), ("cs_evelynmiller", "Evelyn Miller"), ("cs_albertmason", "Albert Mason"),
			("cs_sistercalderon", "Sister Calderon"), ("cs_brotherdorkins", "Brother Dorkins"), ("cs_colfavours", "Colonel Favours"), ("cs_captainmonroe", "Captain Monroe"), ("cs_hamish", "Hamish Sinclair"),
			("cs_francis_sinclair", "Francis Sinclair"), ("cs_professorbell", "Professor Bell"), ("cs_mysteriousstranger", "The Strange Man"), ("cs_vampire", "The Vampire"), ("cs_crackpotrobot", "The Robot")
		]
	};

	/// <summary>The game being played as, or null.</summary>
	public string Ident => RagePage.Playing;

	string _labelled;

	public RageCharacterPicker()
	{
		// Styles go by the kind of panel, and this should look like any other dropdown
		ElementName = "dropdown";
		AddClass( "menu-control inspector-field" );
		Tokenize = false;
		Style.FlexGrow = 1;
	}

	static string Chosen => ConsoleSystem.GetValue( "rage.character" ) ?? "";

	/// <summary>Everyone who can be played, in the order to list them. Animals are characters too, but nobody can walk about as one. Hats, wounds and cutscene doubles of the same person are at the end of their names.</summary>
	List<(string Model, string Name)> Everyone()
	{
		if ( Ident is null ) return [];
		if ( Mounting.Directory.Get( Ident ) is not { IsIndexed: true } mount ) return [.. Known[Ident]];
		var known = Known[Ident];
		var have = mount.GetAll( ResourceType.PrefabFile ).Where( x => x.Tags.Contains( "npc" ) && !x.Tags.Contains( "animal" ) ).Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		if ( have.Count == 0 ) return [.. known];
		var rest = have.Where( x => known.All( k => !k.Model.Equals( x, StringComparison.OrdinalIgnoreCase ) ) && !(x.EndsWith( "_cs" ) && have.Contains( x[..^3] )) )
			.Select( x => (Model: x, Name: Nice( x )) ).OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase );
		return [.. known.Where( x => have.Contains( x.Model ) ), .. rest];
	}

	/// <summary>A readable version of what a model is called. The letters in front say what kind of person it is.</summary>
	static string Nice( string model )
	{
		var words = model.Split( '_', StringSplitOptions.RemoveEmptyEntries ).ToList();
		var kind = words[0] is "f" or "m" && words.Count > 2 ? words[0] == "f" ? "woman" : "man" : null;
		if ( kind is not null ) words.RemoveRange( 0, words[1].Length == 1 ? 2 : 1 );
		else if ( words.Count > 1 && words[0] is "ig" or "cs" or "anc" or "com" or "rcm" or "misc" or "amb" or "gan" or "crm" or "law" or "arm" ) words.RemoveAt( 0 );
		var name = string.Join( ' ', words.Select( x => x == "cs" ? "(cutscene)" : char.ToUpperInvariant( x[0] ) + x[1..] ) );
		return kind is null ? name : $"{name}, {kind}";
	}

	public override void Tick()
	{
		base.Tick();
		if ( Ident is null ) return;
		var mount = Mounting.Directory.Get( Ident );
		var label = $"{Ident}/{Chosen}/{mount?.IsIndexed}";
		if ( label == _labelled ) return;
		_labelled = label;
		// Somebody from another game, or nobody, means the lead
		var there = mount is { IsIndexed: true } && mount.GetAll( ResourceType.PrefabFile ).Any( x => x.Tags.Contains( "npc" ) && x.Name.Equals( Chosen, StringComparison.OrdinalIgnoreCase ) );
		var model = there || Known[Ident].Any( x => x.Model == Chosen ) ? Chosen : Known[Ident][0].Model;
		Text = Known[Ident].FirstOrDefault( x => x.Model.Equals( model, StringComparison.OrdinalIgnoreCase ) ).Name ?? Nice( model );
	}

	public override void Open()
	{
		if ( Disabled || IsOpen ) return;
		Popup = new Popup( this, Popup.PositionMode.BelowStretch, 0 ) { CloseWhenParentIsHidden = true };
		Popup.AddClass( "flat-top" );
		Popup.AddClass( "dropdown-popup" );
		Popup.Style.OverflowY = OverflowMode.Scroll;

		var everyone = Everyone();
		var search = Popup.AddChild( new TextEntry { Placeholder = $"Search {everyone.Count} characters", Icon = "search" } );
		search.Style.Height = 32;
		search.OnTextEdited = text => Fill( everyone, search, text );
		Fill( everyone, search, "" );
		search.Focus();
	}

	void Fill( List<(string Model, string Name)> everyone, Panel search, string text )
	{
		foreach ( var child in Popup.Children.Where( x => x != search ).ToArray() ) child.Delete( true );
		var words = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		var found = everyone.Where( x => words.All( w => x.Name.Contains( w, StringComparison.OrdinalIgnoreCase ) || x.Model.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ).ToList();
		foreach ( var (model, name) in found.Take( Most ) )
		{
			var row = (Button)Popup.AddOption( null, () => ConsoleSystem.SetValue( "rage.character", model ) );
			row.Text = name;
			row.Tooltip = model;
			row.Active = name == Text;
		}
		var rest = found.Count - Most;
		if ( found.Count == 0 || rest > 0 )
			Popup.AddChild( new Label { Text = everyone.Count == 0 ? "Reading the game's files, try again in a moment" : rest > 0 ? $"{rest} more, search to find them" : "Nobody by that name" } );
		// Without a height of its own it would be as tall as the screen
		Popup.Style.Height = found.Count > 14 ? 420 : null;
	}
}

/// <summary>A dropdown of every weapon the mounted games have, with a box at the top to find one by typing.</summary>
public sealed class RageWeaponPicker : DropDown
{
	/// <summary>Each as "game/model=name". None until a game is mounted.</summary>
	public static string[] Weapons => (ConsoleSystem.GetValue( "rage.weapons.list" ) ?? "").Split( '|', StringSplitOptions.RemoveEmptyEntries );

	public RageWeaponPicker()
	{
		ElementName = "dropdown";
		AddClass( "menu-control inspector-field" );
		Tokenize = false;
		Style.FlexGrow = 1;
		Text = "Choose a weapon";
	}

	public override void Open()
	{
		if ( Disabled || IsOpen ) return;
		Popup = new Popup( this, Popup.PositionMode.BelowStretch, 0 ) { CloseWhenParentIsHidden = true };
		Popup.AddClass( "flat-top" );
		Popup.AddClass( "dropdown-popup" );
		Popup.Style.OverflowY = OverflowMode.Scroll;

		var all = Weapons.Select( x => x.Split( '=', 2 ) ).Where( x => x.Length == 2 ).Select( x => (Give: x[0], Name: x[1], Game: x[0].Split( '/' )[0]) ).ToList();
		var search = Popup.AddChild( new TextEntry { Placeholder = $"Search {all.Count} weapons", Icon = "search" } );
		search.Style.Height = 32;
		search.OnTextEdited = text => Fill( all, search, text );
		Fill( all, search, "" );
		search.Focus();
	}

	void Fill( List<(string Give, string Name, string Game)> all, Panel search, string text )
	{
		foreach ( var child in Popup.Children.Where( x => x != search ).ToArray() ) child.Delete( true );
		var words = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		// Whoever is being played gets their own game's first
		foreach ( var game in all.GroupBy( x => x.Game ).OrderByDescending( x => x.Key == ConsoleSystem.GetValue( "rage.controller" ) ) )
		{
			var title = Mounting.Directory.Get( game.Key )?.Title ?? game.Key;
			if ( words.Length == 0 ) Offer( $"Everything from {title}", $"{game.Key}/all" );
			foreach ( var (give, name, _) in game.Where( x => words.All( w => x.Name.Contains( w, StringComparison.OrdinalIgnoreCase ) || title.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) ) Offer( name, give );
		}
		Popup.Style.Height = Popup.Children.Count() > 15 ? 420 : null;

		void Offer( string name, string give )
		{
			var row = (Button)Popup.AddOption( null, () => { ConsoleSystem.SetValue( "rage.give", give ); Text = name; } );
			row.Text = name;
		}
	}
}

/// <summary>A dropdown of everywhere there is to go on the map that's open.</summary>
public sealed class RagePlacePicker : DropDown
{
	/// <summary>None while no such map is open.</summary>
	public static string[] Places => (ConsoleSystem.GetValue( "rage.world.places" ) ?? "").Split( '|', StringSplitOptions.RemoveEmptyEntries );

	public RagePlacePicker()
	{
		ElementName = "dropdown";
		AddClass( "menu-control inspector-field" );
		Tokenize = false;
		Style.FlexGrow = 1;
		Text = "Choose a place";
	}

	public override void Open()
	{
		if ( Disabled || IsOpen ) return;
		var places = Places;
		Popup = new Popup( this, Popup.PositionMode.BelowStretch, 0 ) { CloseWhenParentIsHidden = true };
		Popup.AddClass( "flat-top" );
		Popup.AddClass( "dropdown-popup" );
		Popup.Style.OverflowY = OverflowMode.Scroll;
		foreach ( var place in places ) ((Button)Popup.AddOption( null, () => ConsoleSystem.SetValue( "rage.goto", place ) )).Text = place;
		if ( places.Length > 14 ) Popup.Style.Height = 420;
	}
}

/// <summary>A dropdown of every weather there is on the map that's open.</summary>
public sealed class RageWeatherPicker : DropDown
{
	public RageWeatherPicker()
	{
		ElementName = "dropdown";
		AddClass( "menu-control inspector-field" );
		Tokenize = false;
		Style.FlexGrow = 1;
	}

	/// <summary>EXTRASUNNY and the like, as words.</summary>
	static string Nice( string weather )
	{
		var text = weather.Replace( '_', ' ' ).ToLowerInvariant().Replace( "extrasunny", "extra sunny" );
		return text.Length == 0 ? text : char.ToUpperInvariant( text[0] ) + text[1..];
	}

	public override void Tick()
	{
		base.Tick();
		if ( RagePage.RageSky.Now is { } now && Nice( now[1] ) is var text && Text != text ) Text = text;
	}

	public override void Open()
	{
		if ( Disabled || IsOpen || RagePage.RageSky.Now is not { } now ) return;
		Popup = new Popup( this, Popup.PositionMode.BelowStretch, 0 ) { CloseWhenParentIsHidden = true };
		Popup.AddClass( "flat-top" );
		Popup.AddClass( "dropdown-popup" );
		Popup.Style.OverflowY = OverflowMode.Scroll;
		foreach ( var weather in now[2].Split( ',', StringSplitOptions.RemoveEmptyEntries ) ) ((Button)Popup.AddOption( null, () => ConsoleSystem.SetValue( "rage.weather", weather ) )).Text = Nice( weather );
	}
}

/// <summary>
/// Hides what doesn't belong to the character being played, who has none of the player's weapons or tools, and
/// everything while a cutscene is on. Nobody can walk about during those either.
/// </summary>
public sealed class RageHud : GameObjectSystem<RageHud>, IHudEvents, Local.IPlayerEvents
{
	public RageHud( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Tell, "RAGE vitals" );

	string _told;

	/// <summary>Whoever's being played has their game's own display of how they are, which has to know.</summary>
	void Tell()
	{
		if ( RagePage.Playing is null || Player.FindLocalPlayer() is not { } player || !player.IsValid() ) return;
		var now = System.FormattableString.Invariant( $"{player.Health:0.#}|{player.MaxHealth:0.#}|{player.Armour:0.#}|{player.MaxArmour:0.#}" );
		if ( now != _told ) ConsoleSystem.SetValue( "rage.vitals", _told = now );
	}

	static bool Watching => !string.IsNullOrEmpty( ConsoleSystem.GetValue( "rage.cutscene" ) );

	void IHudEvents.OnHudVisibility( ref HudElement hidden )
	{
		if ( Watching ) hidden = HudElement.All;
		else if ( RagePage.Playing is not null )
			hidden |= HudElement.Vitals | HudElement.Inventory | HudElement.Ammo | HudElement.Crosshair | HudElement.ToolInfo | HudElement.ToolMenu | HudElement.Pickups;
	}

	void Local.IPlayerEvents.OnMove( ref bool allowMovement )
	{
		if ( Watching ) allowMovement = false;
	}
}
