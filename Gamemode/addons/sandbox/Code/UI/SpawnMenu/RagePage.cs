using Sandbox.Mounting;
using Sandbox.UI;
using Sandbox.UI.Construct;

namespace Sandbox;

/// <summary>
/// Controls for the RAGE mounts: who to play as, and the cutscene player. The mounts' own types aren't
/// visible here, so like <see cref="MountedHandsSystem"/> this sets their console variables by name.
/// </summary>
[Icon( "movie" ), Title( "RAGE" ), Group( "#spawnmenu.utility.group.utilities" ), Order( 50 )]
public sealed class RagePage : UtilityPage
{
	static readonly string[] Idents = ["gtaiv", "rdr1"];

	readonly RageCharacterPicker _character;
	readonly Panel _list, _characterRow, _weapons, _world, _sky, _traffic;
	readonly Label _weaponNote, _worldNote, _trafficNote;
	readonly TextEntry _filter;
	readonly UIButton _stop;
	string _shown;

	/// <summary>Only offered to people who have one of the games installed.</summary>
	public override bool IsPageVisible() => Installed.Any();

	static IEnumerable<BaseGameMount> Installed => Idents.Select( Mounting.Directory.Get ).Where( x => x is { IsInstalled: true } );

	public RagePage()
	{
		AddClass( "page" );
		AddChild( new UISheet { Target = new PlayingAs(), PropertyFilter = UISheet.PropertiesAndButtons } );
		// Rows and boxes only look like the ones above inside a sheet, so these are in ones with nothing else in them
		var sheet = AddChild( new UISheet() );
		sheet.Style.MarginTop = 7;
		_characterRow = sheet.Add.Panel( "sheet-row" );
		_characterRow.AddChild( new UIHintLabel { Text = "Character", Hint = "Who to play as. Everyone the game has is in the list, with the ones you'd know first." } ).AddClass( "label" );
		_character = _characterRow.Add.Panel( "control" ).AddChild( new RageCharacterPicker() );
		AddChild( new Label { Text = "WASD walks, hold Run to jog and tap it to sprint. Jump, and Duck to crouch. Use gets into cars and wagons and onto horses.", Classes = "note" } );

		AddChild( new Label { Text = "Weapons", Classes = "section-header" } );
		_weapons = Add.Panel();
		_weapons.Style.FlexDirection = FlexDirection.Column;
		sheet = _weapons.AddChild( new UISheet() );
		var weapon = sheet.Add.Panel( "sheet-row" );
		weapon.AddChild( new UIHintLabel { Text = "Give me", Hint = "Any weapon from either game, with all the ammunition it can take. Picking one you have fills it up again." } ).AddClass( "label" );
		weapon.Add.Panel( "control" ).AddChild( new RageWeaponPicker() );
		var drop = _weapons.AddChild( new UIButton { Text = "Take them all away", Icon = "delete" } );
		drop.Style.MarginTop = 7;
		drop.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.give", "none" ) );
		_weaponNote = AddChild( new Label { Classes = "note", Tokenize = false } );

		AddChild( new Label { Text = "Map", Classes = "section-header" } );
		_world = Add.Panel();
		_world.Style.FlexDirection = FlexDirection.Column;
		sheet = _world.AddChild( new UISheet() );
		var place = sheet.Add.Panel( "sheet-row" );
		place.AddChild( new UIHintLabel { Text = "Go to", Hint = "Takes you to a place on the map that's open." } ).AddClass( "label" );
		place.Add.Panel( "control" ).AddChild( new RagePlacePicker() );
		sheet = _world.AddChild( new UISheet { Target = new Seeing(), PropertyFilter = UISheet.PropertiesAndButtons } );
		sheet.Style.MarginTop = 7;
		_worldNote = AddChild( new Label { Classes = "note", Tokenize = false } );

		_sky = Add.Panel();
		_sky.Style.FlexDirection = FlexDirection.Column;
		_sky.AddChild( new Label { Text = "Time and weather", Classes = "section-header" } );
		_sky.AddChild( new UISheet { Target = new RageSky(), PropertyFilter = UISheet.PropertiesAndButtons } );
		sheet = _sky.AddChild( new UISheet() );
		sheet.Style.MarginTop = 7;
		var weather = sheet.Add.Panel( "sheet-row" );
		weather.AddChild( new UIHintLabel { Text = "Weather", Hint = "Every weather the game's own files describe. The sky, sun, haze and colours all go along with it." } ).AddClass( "label" );
		weather.Add.Panel( "control" ).AddChild( new RageWeatherPicker() );

		AddChild( new Label { Text = "Traffic and people", Classes = "section-header" } );
		_traffic = Add.Panel();
		_traffic.Style.FlexDirection = FlexDirection.Column;
		_traffic.AddChild( new UISheet { Target = new RageTrafficSettings(), PropertyFilter = UISheet.PropertiesAndButtons } );
		_trafficNote = AddChild( new Label { Classes = "note", Tokenize = false } );

		AddChild( new Label { Text = "Cutscenes", Classes = "section-header" } );
		AddChild( new UISheet { Target = new Watching(), PropertyFilter = UISheet.PropertiesAndButtons } );
		sheet = AddChild( new UISheet() );
		sheet.Style.MarginTop = 7;
		_filter = sheet.AddChild( new TextEntry { Placeholder = "Search cutscenes", Icon = "search", HasClearButton = true } );
		_filter.AddClass( "text-field" );
		_stop = AddChild( new UIButton { Text = "Stop cutscene", Icon = "stop" } );
		_stop.Style.MarginTop = 7;
		_stop.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.cutscene", "" ) );
		_list = Add.Panel();
		_list.Style.FlexDirection = FlexDirection.Column;
		_list.Style.MarginTop = 7;
		AddChild( new Label { Text = "RAGE mounts, version 25", Classes = "note" } );
	}

	public override void Tick()
	{
		base.Tick();
		_stop.Style.Display = string.IsNullOrEmpty( ConsoleSystem.GetValue( "rage.cutscene" ) ) ? DisplayMode.None : DisplayMode.Flex;
		_characterRow.Style.Display = _character.Ident is null ? DisplayMode.None : DisplayMode.Flex;
		var armed = RageWeaponPicker.Weapons.Length > 0;
		_weapons.Style.Display = armed ? DisplayMode.Flex : DisplayMode.None;
		_weaponNote.Text = !armed ? "Mount a game under Cutscenes below, or play as someone, to get its weapons."
			: _character.Ident is null ? "Play as someone above to use these the way their game does. Without that they go in your own inventory."
			: "Left mouse fires and right mouse aims. Reload loads. The wheel or 1 to 8 picks one, 0 or H puts it away or takes it out again."
				+ (_character.Ident == "rdr1" ? " Caps Lock or the middle mouse button while aiming is Dead Eye. Guns work on horses and wagons too." : " With a sniper rifle, aiming looks through the scope and the wheel zooms.");

		var open = RagePlacePicker.Places.Length > 0;
		_world.Style.Display = open ? DisplayMode.Flex : DisplayMode.None;
		_worldNote.Text = open ? ConsoleSystem.GetValue( "rage.world.status" ) : "To walk around Liberty City or New Austin, start a new game and pick it from the maps, under GTA IV or RDR1.";

		_sky.Style.Display = RageSky.Now is null ? DisplayMode.None : DisplayMode.Flex;

		_traffic.Style.Display = open ? DisplayMode.Flex : DisplayMode.None;
		var on = RageTrafficSettings.IsOn;
		var doing = ConsoleSystem.GetValue( "rage.traffic.status" );
		_trafficNote.Text = !open ? "Needs a map from GTA IV or RDR1 to be open."
			: on ? $"Now: {(string.IsNullOrEmpty( doing ) ? "starting" : doing)}. If it stutters, give it a moment or turn the amount down."
			: "Warning: turning this on causes a lag spike. The game can freeze for several seconds while the first vehicles and people load, and stutter for a minute after. That isn't a crash, so don't close it.";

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
			foreach ( var scene in scenes.Take( 60 ) ) AddScene( game.Ident, scene.Name );
			var rest = scenes.Length - 60;
			if ( scenes.Length == 0 || rest > 0 )
				_list.AddChild( new Label { Text = rest > 0 ? $"{rest} more, search to find them" : "No cutscenes found", Classes = "note" } );
		}
	}

	void AddScene( string ident, string name )
	{
		var row = _list.Add.Panel( "list-entry clickable" );
		row.Style.MinHeight = 32;
		row.AddEventListener( "onclick", () => ConsoleSystem.SetValue( "rage.cutscene", $"{ident}/{name}" ) );
		row.Add.Panel( "list-entry-info" ).AddChild( new Label { Text = name, Classes = "list-entry-name", Tokenize = false } );
		row.Add.Panel( "list-entry-action" ).Add.Icon( "play_arrow" );
	}

	public enum ControllerStyle
	{
		Off,
		[Title( "GTA IV" )] GtaIv,
		[Title( "Red Dead" )] Rdr1
	}

	sealed class PlayingAs
	{
		[Property, Title( "Play as" ), Description( "Puts you in charge of a character from the game, with its own body, movement and camera. Off brings you back." )]
		public ControllerStyle Controller
		{
			get => ConsoleSystem.GetValue( "rage.controller" ) switch { "gtaiv" => ControllerStyle.GtaIv, "rdr1" => ControllerStyle.Rdr1, _ => ControllerStyle.Off };
			set => ConsoleSystem.SetValue( "rage.controller", value switch { ControllerStyle.GtaIv => "gtaiv", ControllerStyle.Rdr1 => "rdr1", _ => "off" } );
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

		[Property, Title( "Amount" ), Description( "How many of them there are, compared to the usual. Less is faster." ), Range( 0.25f, 2 ), Step( 0.25f )]
		public float Amount
		{
			get => float.TryParse( ConsoleSystem.GetValue( "rage.traffic.amount" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 1;
			set => ConsoleSystem.SetValue( "rage.traffic.amount", value.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture ) );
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

		[Property, Title( "Subtitles" ), Description( "Red Dead Redemption only." )]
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
		]
	};

	/// <summary>The game being played as, or null.</summary>
	public string Ident { get; private set; }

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
		if ( Ident is null || Mounting.Directory.Get( Ident ) is not { IsIndexed: true } mount ) return [];
		var known = Known[Ident];
		var have = mount.GetAll( ResourceType.PrefabFile ).Where( x => x.Tags.Contains( "npc" ) && !x.Tags.Contains( "animal" ) ).Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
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
		Ident = ConsoleSystem.GetValue( "rage.controller" ) is "gtaiv" or "rdr1" ? ConsoleSystem.GetValue( "rage.controller" ) : null;
		if ( Ident is null ) return;
		var mount = Mounting.Directory.Get( Ident );
		var label = $"{Ident}/{Chosen}/{mount?.IsIndexed}";
		if ( label == _labelled ) return;
		_labelled = label;
		// Somebody from the other game, or nobody, means the lead
		var there = mount is { IsIndexed: true } && mount.GetAll( ResourceType.PrefabFile ).Any( x => x.Tags.Contains( "npc" ) && x.Name.Equals( Chosen, StringComparison.OrdinalIgnoreCase ) );
		var model = there ? Chosen : Known[Ident][0].Model;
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
public sealed class RageHud( Scene scene ) : GameObjectSystem<RageHud>( scene ), IHudEvents, Local.IPlayerEvents
{
	static bool Watching => !string.IsNullOrEmpty( ConsoleSystem.GetValue( "rage.cutscene" ) );

	void IHudEvents.OnHudVisibility( ref HudElement hidden )
	{
		if ( Watching ) hidden = HudElement.All;
		else if ( ConsoleSystem.GetValue( "rage.controller" ) is "gtaiv" or "rdr1" )
			hidden |= HudElement.Inventory | HudElement.Ammo | HudElement.Crosshair | HudElement.ToolInfo | HudElement.ToolMenu | HudElement.Pickups;
	}

	void Local.IPlayerEvents.OnMove( ref bool allowMovement )
	{
		if ( Watching ) allowMovement = false;
	}
}
