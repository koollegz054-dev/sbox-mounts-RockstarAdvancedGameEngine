using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;

namespace RageMounts.Core.Hud;

/// <summary>Red Dead's eight places for weapons, in the order the game counts them: against the clock, from the upper right.</summary>
internal enum DialSlot { Melee, Pistol, Thrown, Lasso, Fists, Rifle, Sniper, Shotgun }

/// <summary>
/// The wheel weapons are picked with in Red Dead, as the game's own display has it. Its screen is 1280 by 720, and
/// everything here is that many dots away from the middle of the wheel.
/// </summary>
internal static class WeaponDial
{
	public const int Slots = 8;
	/// <summary>How much further up than the middle of the screen the middle of it is, and how wide its line is drawn.</summary>
	public const float Up = 80, Across = 420;
	/// <summary>How big the pictures of the weapons are, and what's behind them.</summary>
	public const float PictureWidth = 256, PictureHeight = 64, Backing = 92;

	static readonly (float X, float Y)[] places = [(125, -124), (0, -175), (-125, -123), (-175, 2), (-125, 125), (0, 178), (123, 125), (175, 2)];
	static readonly (float X, float Y)[] counts = [(140, -185), (0, -235), (-140, -185), (-220, 30), (-140, 160), (0, 210), (140, 160), (220, 30)];

	public static (float X, float Y) Place( DialSlot slot ) => places[(int)slot];
	/// <summary>Where it says how much ammunition there is.</summary>
	public static (float X, float Y) Count( DialSlot slot ) => counts[(int)slot];
	/// <summary>The long ones are drawn smaller, or they'd be in each other's way. All but the one that's picked are smaller still.</summary>
	public static float Size( DialSlot slot, bool picked ) => (slot >= DialSlot.Rifle ? 0.75f : 1) * (picked ? 1 : 0.8f);

	/// <summary>Where a weapon goes. GTA IV has two kinds the wheel has no place for, and they get what's closest and what's free.</summary>
	public static DialSlot Of( WeaponSpec spec ) => spec?.Kind switch
	{
		null => DialSlot.Fists,
		WeaponKind.Knife or WeaponKind.Club => DialSlot.Melee,
		WeaponKind.Pistol or WeaponKind.Smg => DialSlot.Pistol,
		WeaponKind.Shotgun => DialSlot.Shotgun,
		WeaponKind.Sniper => DialSlot.Sniper,
		WeaponKind.Launcher => DialSlot.Lasso,
		// It goes with the ones that have a scope, as the game has it
		WeaponKind.Rifle => spec.Model.StartsWith( "rifle_explosive", StringComparison.OrdinalIgnoreCase ) ? DialSlot.Sniper : DialSlot.Rifle,
		_ => DialSlot.Thrown
	};

	/// <summary>Which place is that way from the middle.</summary>
	/// <param name="y">Down is more, as on the screen.</param>
	public static DialSlot Towards( float x, float y )
	{
		var length = MathF.Max( 0.0001f, MathF.Sqrt( x * x + y * y ) );
		return (DialSlot)Enumerable.Range( 0, Slots ).MaxBy( i => (places[i].X * x + places[i].Y * y) / (length * MathF.Sqrt( places[i].X * places[i].X + places[i].Y * places[i].Y )) );
	}

	static readonly (string Model, string Picture)[] pictures =
	[
		("revolver_cattleman", "radial_rev_cattleman"), ("revolver_doubleaction", "radial_rev_doubleaction"), ("revolver_schofield", "radial_rev_schofield"),
		// That's how its file is spelled
		("revolver_lemat", "radial_rev_lamat"),
		// These two were never finished, and look the most like these
		("revolver_topbreak", "radial_rev_schofield"), ("revolver_walker", "radial_rev_cattleman"),
		("pistol_volcanic", "radial_pstl_volcanic"), ("pistol_semiauto", "radial_pstl_semiauto"), ("pistol_highpower", "radial_pstl_highpower"), ("pistol_mauser", "radial_pstl_mauser"),
		("repeater_carbine", "radial_rep_carbine"), ("repeater_winchester", "radial_rep_winchester"), ("repeater_henry", "radial_rep_henry"), ("repeater_evans", "radial_rep_evans"),
		("rifle_springfield", "radial_rif_springfield"), ("rifle_boltaction", "radial_rif_boltaction"), ("rifle_buffalo", "radial_rif_buffalo"), ("rifle_explosive", "radial_rif_explosive"),
		("rifle_rollingblock", "radial_rif_rollingblock"), ("rifle_carcano", "radial_rif_carcano"), ("rifle_blunderbuss", "radial_shtg_blunderbuss"),
		("shotgun_sawed", "radial_pstl_sawedoff"), ("shotgun_doublebarrel", "radial_shtg_doublebarrel"), ("shotgun_pumpaction", "radial_shtg_pumpaction"), ("shotgun_semiauto", "radial_shtg_semiauto"),
		("throw_dynamite", "radial_thrx_dynamite"), ("throw_molotov", "radial_thrx_fire"), ("melee_tomahawk", "radial_tomahawk"), ("p_gen_knife", "radial_thrn_knife"),
		("melee_knife", "radial_mel_knife"), ("melee_torch", "radial_mel_torch")
	];
	/// <summary>What bare hands look like.</summary>
	public const string Fist = "radial_fist";
	/// <summary>The game's own drawing of a weapon, or null if there isn't one.</summary>
	/// <param name="model">As "revolver_cattleman01x", or null for bare hands.</param>
	public static string Picture( string model ) => model is null ? Fist : pictures.FirstOrDefault( x => model.StartsWith( x.Model, StringComparison.OrdinalIgnoreCase ) ).Picture;

	/// <summary>The parts of the wheel out of the file the whole display is in, where they only have numbers.</summary>
	public static List<RageTexture> Parts( RageResource display ) => TextureReader.Search( display, RageGame.Rdr1, ( name, width, height ) => (width, height) switch
	{
		(2048, 2048) => name == Ring, (1280, 480) => name == Arc, (128, 128) => name == Arrow, (256, 256) => name == Back || Array.IndexOf( Crosses, name ) >= 0, _ => false
	} );
	/// <summary>Its line, what points at the place that's picked, what says there's more than one there, and what's behind a weapon.</summary>
	public const string Ring = "mp_hud_0331", Arc = "mp_hud_0328", Arrow = "mp_hud_0324", Back = "mp_hud_0113";
	/// <summary>What's in a place they've nothing for. They're all a little different.</summary>
	public static readonly string[] Crosses = ["mp_hud_0308", "mp_hud_0310", "mp_hud_0312", "mp_hud_0314", "mp_hud_0316", "mp_hud_0318"];
	/// <summary>The arc is part of a circle, whose middle is here in its picture, and this is how big that picture is on the wheel.</summary>
	public const float ArcX = 640, ArcY = 664, ArcSize = Across / 2048 * 0.85f;
}
