using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;

namespace RageMounts.Core.Hud;

/// <summary>
/// The wheel weapons are picked with in GTA V, as the game's own display has it: eight parts of a ring, each for one kind of
/// weapon, clockwise from the top. Its screen is 1280 by 720, and everything here is that many dots from its middle.
/// </summary>
internal static class FiveDial
{
	public const int Slots = 8;
	/// <summary>From where to where each part goes, and how many degrees to either side.</summary>
	const float Inner = 127.2f, Outer = 197.4f, Half = 21.9f;
	/// <summary>The line around the outside, which is wider for the kind that's in their hands.</summary>
	const float Rim = 200.9f, WideRim = 203.5f;
	/// <summary>Where the light on the one that's picked is weakest, and how far from there it's at its strongest.</summary>
	const float Middle = 158, Reach = 40;

	/// <summary>Where the pictures go, and where it says how much there is for a weapon, from the middle of its picture.</summary>
	static readonly (float X, float Y)[] places = [(0, -162), (116, -112), (162, 0), (116, 112), (0, 162), (-116, 112), (-162, 0), (-116, -112)];
	static readonly (float X, float Y)[] counts = [(-2, 34), (20, 37), (-9, 46), (-15, 35), (-5, 52), (12, 35), (-3, 46), (-12, 37)];
	public static (float X, float Y) Place( int slot ) => places[slot];
	public static (float X, float Y) Count( int slot ) => (places[slot].X + counts[slot].X, places[slot].Y + counts[slot].Y);
	/// <summary>The lines its name and which of how many it is stand on, how tall those are, and how tall the numbers.</summary>
	public const float NameAt = -61, PageAt = -37, NameTall = 11.7f, CountTall = 10.4f;
	/// <summary>How tall the numbers in the corner are, and how far that is from the edges.</summary>
	public const float CornerTall = 14.3f, CornerRight = 64, CornerTop = 40;
	/// <summary>How fast time goes meanwhile.</summary>
	public const float Slowness = 0.2f;

	public const int Bare = 4;
	/// <summary>Where a weapon goes. Its game's own say so themselves, and the other games' go with what's like them.</summary>
	public static int Of( WeaponSpec spec ) => spec is null ? Bare : spec.Wheel ?? spec.Kind switch
	{
		WeaponKind.Pistol => 0, WeaponKind.Smg => 1, WeaponKind.Rifle => spec.Endless ? 6 : 2, WeaponKind.Sniper => 3, WeaponKind.Knife or WeaponKind.Club => Bare, WeaponKind.Shotgun => 5, WeaponKind.Launcher => 6, _ => 7
	};
	/// <summary>What the game's list of weapons calls each part.</summary>
	public static int? Named( string wheel ) => wheel switch
	{
		"WHEEL_PISTOL" => 0, "WHEEL_SMG" => 1, "WHEEL_RIFLE" => 2, "WHEEL_SNIPER" => 3, "WHEEL_UNARMED_MELEE" => Bare, "WHEEL_SHOTGUN" => 5, "WHEEL_HEAVY" => 6, "WHEEL_THROWABLE_SPECIAL" => 7, _ => null
	};

	/// <summary>Which part is that way from the middle.</summary>
	/// <param name="y">Down is more, as on the screen.</param>
	public static int Towards( float x, float y ) => ((int)MathF.Round( MathF.Atan2( x, -y ) / MathF.Tau * Slots ) + Slots) % Slots;

	/// <summary>The top part of the wheel four ways: what's behind a weapon, the light on the one that's picked, and the line around it, plain and for what's in their hands.</summary>
	public const string Back = "five_back", Light = "five_light", Line = "five_line", Held = "five_held";
	/// <summary>How big those pictures are, and how far up from the middle of the wheel they start.</summary>
	public const float Wide = 160, High = 96, Up = 208;

	/// <param name="scale">How many dots of the real screen one of these is.</param>
	public static List<RageTexture> Parts( float scale ) =>
	[
		Part( Back, scale, Inner, Outer, _ => (0, 0.3f) ), Part( Light, scale, Inner, Outer, far => (1, (22 + 105 * Math.Min( 1, far / Reach )) / 255) ),
		Part( Line, scale, Outer, Rim, _ => (0, 0.6f) ), Part( Held, scale, Outer, WideRim, _ => (1, 1) )
	];

	/// <param name="look">How bright and how solid it is, by how far from the middle of the part.</param>
	static RageTexture Part( string name, float scale, float inner, float outer, Func<float, (float Bright, float Solid)> look )
	{
		int width = (int)MathF.Ceiling( Wide * scale ), height = (int)MathF.Ceiling( High * scale );
		var data = new byte[width * height * 4];
		var (sin, cos) = (MathF.Sin( Half * MathF.PI / 180 ), MathF.Cos( Half * MathF.PI / 180 ));
		for ( var y = 0; y < height; y++ )
			for ( var x = 0; x < width; x++ )
			{
				float px = (x + 0.5f) / width * Wide - Wide / 2, py = (y + 0.5f) / height * High - Up;
				var far = MathF.Sqrt( px * px + py * py );
				// How far inside of it a dot is, whichever of its sides is closest. The sides point at the middle of the wheel
				var inside = Math.Min( Math.Min( far - inner, outer - far ), -py * sin - Math.Abs( px ) * cos );
				var share = Math.Clamp( 0.5f + inside * scale, 0, 1 );
				if ( share <= 0 ) continue;
				var (bright, solid) = look( MathF.Sqrt( px * px + (py + Middle) * (py + Middle) ) );
				var at = (y * width + x) * 4;
				data[at] = data[at + 1] = data[at + 2] = (byte)(255 * bright);
				data[at + 3] = (byte)(255 * solid * share + 0.5f);
			}
		return new RageTexture { Name = name, Width = width, Height = height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>Which of the display's lists has what goes in each part, by the number a weapon's name makes.</summary>
	static string List( int slot ) => $"SLOT_WEAPONS_{slot}";
	/// <summary>How many dots of a picture there are for one of the display's, which is about how many the game has.</summary>
	public const float Dots = 2.4f;

	/// <summary>The game's own drawing of a weapon.</summary>
	/// <param name="type">As "WEAPON_PISTOL", or null for bare hands.</param>
	/// <param name="sheet">Gets some rows of a sheet.</param>
	public static RageTexture Picture( GfxMovie display, string type, Func<string, int, int, (byte[], int, int, int)> sheet )
	{
		var moment = $"INT{(int)RageHash.Of( type ?? "WEAPON_UNARMED" )}";
		for ( var i = 0; i < Slots; i++ )
			if ( display.Pieces( List( i ), moment ) is { Count: > 0 } pieces ) return GfxMovie.Draw( pieces, sheet, Dots, type );
		return null;
	}

	/// <summary>Whose colour is which in the game's list of them. Everybody else has the one for playing online.</summary>
	static string ColourOf( string who ) => who?.ToLowerInvariant() switch { "player_zero" => "HUD_COLOUR_MICHAEL", "player_one" => "HUD_COLOUR_FRANKLIN", "player_two" => "HUD_COLOUR_TREVOR", _ => "HUD_COLOUR_FREEMODE" };

	/// <param name="list">What hudcolor.dat says.</param>
	/// <returns>Red, green and blue, up to 1.</returns>
	public static (float Red, float Green, float Blue) Colour( string list, string who )
	{
		var name = ColourOf( who );
		foreach ( var line in (list ?? "").Split( '\n' ) )
		{
			var words = line.Split( [' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries );
			if ( words.Length < 5 || words[0] != name || words[1] != "RGBA" ) continue;
			var parts = words[2..5].Select( x => int.TryParse( x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number ) ? number / 255f : 1 ).ToArray();
			return (parts[0], parts[1], parts[2]);
		}
		return (0.94f, 0.94f, 0.94f);
	}
}
