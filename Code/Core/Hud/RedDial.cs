using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Weapons;

namespace RageMounts.Core.Hud;

/// <summary>
/// The wheel weapons are picked with in Red Dead Redemption 2, and what it has of how somebody is: a core with a ring around it
/// for each of three things. It's all painted, one picture for each part, and where those go is how they fit into the one of
/// the whole wheel. Everything here is dots on a screen that's 1080 high, from the middle of the wheel.
/// </summary>
internal static class RedDial
{
	/// <summary>
	/// Clockwise from the top: what's at their hip, bare hands, blades, what's on their back, what can be thrown, and what's
	/// over their shoulder. The one at the top is three times as wide, as there'd be another two for a second holster.
	/// </summary>
	public const int Slots = 6;
	public const int Hip = 0, Bare = 1, Blades = 2, Back = 3, Thrown = 4, Shoulder = 5;
	/// <summary>How much the wide one reaches to either side in degrees, and how much each of the others has.</summary>
	const float Wide = 67.5f, Each = 45;

	/// <summary>The file its parts are in, and the one with the drawings of the weapons.</summary>
	public const string File = "hud_quick_select", Drawings = "multiwheel_weapons";
	/// <summary>The whole wheel, and what's painted along the outside of the part that's picked.</summary>
	public const string Whole = "wheel_bg_1b", Stroke = "wheel_select_big";
	static readonly (string Name, float X, float Y, int Wide)[] parts =
	[
		("radial_slot_bg_6_0_wide", 5, -211, 628), ("radial_slot_bg_8_2", 269, -4, 148), ("radial_slot_bg_8_3", 202, 193, 212), ("radial_slot_bg_8_4", 11, 267, 240), ("radial_slot_bg_8_5", -182, 199, 216), ("radial_slot_bg_8_6", -265, 8, 160)
	];
	/// <summary>What's painted for a part of it, and where the middle of that goes.</summary>
	public static (string Name, float X, float Y) Part( int slot ) => (parts[slot].Name, parts[slot].X, parts[slot].Y);
	/// <summary>How far out the middle of <see cref="Stroke"/> goes.</summary>
	public const float StrokeAt = 330;

	/// <summary>How far out the drawings are, and how wide each is. There's less room at the sides.</summary>
	const float Out = 264;
	static float Turned( int slot ) => slot == Hip ? 0 : Wide + Each * (slot - 0.5f);
	/// <summary>Which way a part is, in degrees clockwise from the top.</summary>
	public static float Angle( int slot ) => Turned( slot );
	public static (float X, float Y) Place( int slot ) => MathF.SinCos( Turned( slot ) * MathF.PI / 180 ) is var (sin, cos) ? (sin * Out, -cos * Out - (slot is Hip or Back ? 6 : 8)) : default;
	public static float Size( int slot ) => slot is Hip ? 200 : slot is Back ? 184 : 156;
	/// <summary>How far below that it says how much there is for it.</summary>
	public const float CountBelow = 46;
	/// <summary>How tall the letters in the middle are, and the numbers.</summary>
	public const float NameTall = 21, CountTall = 15;
	/// <summary>How fast time goes meanwhile.</summary>
	public const float Slowness = 0.2f;

	/// <summary>Where a weapon goes. Long guns that hit a lot at once, or from far away, are on their back, and the ones for everything else over their shoulder.</summary>
	public static int Of( WeaponSpec spec ) => spec?.Kind switch
	{
		null => Bare,
		WeaponKind.Knife or WeaponKind.Club => Blades,
		WeaponKind.Pistol or WeaponKind.Smg => Hip,
		WeaponKind.Rifle => Shoulder,
		WeaponKind.Shotgun or WeaponKind.Sniper or WeaponKind.Launcher => Back,
		_ => Thrown
	};

	/// <summary>Which part is that way from the middle.</summary>
	/// <param name="y">Down is more, as on the screen.</param>
	public static int Towards( float x, float y )
	{
		var angle = MathF.Atan2( x, -y ) * 180 / MathF.PI;
		if ( MathF.Abs( angle ) <= Wide ) return Hip;
		return Math.Clamp( 1 + (int)(((angle < 0 ? angle + 360 : angle) - Wide) / Each), Bare, Shoulder );
	}

	/// <summary>What the drawing of a weapon is called.</summary>
	/// <param name="type">As "WEAPON_REVOLVER_CATTLEMAN", or null for bare hands. One goes by the name it has in the shops.</param>
	public static string Drawing( string type ) => type switch { null => "weapon_unarmed", "WEAPON_REPEATER_WINCHESTER" => "weapon_repeater_lancaster", _ => type.ToLowerInvariant() };

	/// <summary>What there is a core for.</summary>
	public static readonly string[] Cores = ["rpg_core_health", "rpg_core_stamina", "rpg_core_deadeye"];
	/// <summary>The files of the ring around a core, and of the thin line that's under it.</summary>
	public const string Ring = "rpg_meter", Track = "rpg_meter_track";
	const int Fills = 15, Steps = 99, TrackSteps = 9;
	/// <summary>The picture of a core that's this full, from 0 to 1.</summary>
	public static string Core( string of, float much ) => $"{of}/core_state_{(int)MathF.Ceiling( Math.Clamp( much, 0, 1 ) * Fills - 0.01f )}";
	public static string Around( float much ) => $"{Ring}/{Ring}_{(int)MathF.Round( Math.Clamp( much, 0, 1 ) * Steps )}";
	public static string Under => $"{Track}/{Track}_{TrackSteps}";
	/// <summary>How wide the pictures of those are drawn, how far apart, and how far the first is from the corner.</summary>
	public const float CoreWide = 66, CoreStep = 62, CoreLeft = 78, CoreUp = 74;

	public const string HonorUp = "honor/gain", HonorDown = "honor/loss", HonorIcon = "honor/icon";
	internal static string HonorPart( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var key = name.ToLowerInvariant().Replace( "honour", "honor" );
		if ( !key.Contains( "honor" ) ) return null;
		var words = key.Split( '_' );
		if ( words.Any( x => x is "bg" or "bar" or "meter" or "background" or "track" ) ) return null;
		if ( words.Any( x => x is "positive" or "good" or "plus" or "gain" or "high" or "up" or "hero" or "increase" ) ) return HonorUp;
		if ( words.Any( x => x is "negative" or "bad" or "minus" or "loss" or "low" or "down" or "bandit" or "decrease" ) ) return HonorDown;
		return key is "honor" or "hud_honor" or "honor_icon" or "icon_honor" or "toast_honor" ? HonorIcon : null;
	}

	/// <summary>How wide a picture is drawn, or null for those that are of no use here. An update has some with more dots than others.</summary>
	/// <param name="name">What it's called, after the file it's in unless that's <see cref="File"/>.</param>
	public static float? Drawn( string name ) => name switch
	{
		HonorUp or HonorDown or HonorIcon => 46,
		Whole => 688,
		Stroke => 44,
		_ when name.StartsWith( Track + "/", StringComparison.Ordinal ) => name == Under ? CoreWide : null,
		_ when name.Contains( '/' ) => CoreWide,
		_ => parts.Where( x => x.Name == name ).Select( x => (float?)x.Wide ).FirstOrDefault()
	};
	/// <summary>How wide the drawing of a weapon is in the corner, on a screen that's 720 high.</summary>
	public const float DrawingWide = 128;
	/// <summary>Every file there's something in.</summary>
	public static IEnumerable<string> Files => [File, .. Cores, Ring, Track];

	/// <summary>What everything's written in on the screen.</summary>
	public const string Letters = "RDR Lino";
	/// <summary>The cross on whoever's marked in Dead Eye, which it only has as something on a map, and the file that's in.</summary>
	public const string Cross = "blip_deadeye_cross", CrossFile = "blips";
}
