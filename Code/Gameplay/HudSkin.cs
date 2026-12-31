using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What a game shows its weapons with: its letters, its pictures of them, and its wheel if it has one. All from the player's own files.</summary>
internal sealed class HudSkin
{
	/// <summary>A picture of a weapon, how far down the lowest part of it is, and how wide its game has it on a screen that's 720 high, or nothing if they're all the same.</summary>
	internal sealed record Icon( Texture Picture, float Bottom, float Wide = 0 );

	static readonly Dictionary<RageGameMount, HudSkin> all = [];

	readonly RageGameMount game;
	readonly Dictionary<string, Icon> icons = [];
	readonly Dictionary<(char Letter, int Size, Ink Ink), Texture> letters = [];
	/// <summary>What the wheel's made of. Some games have a lot that's rarely on the screen, so each goes on the graphics card once it is.</summary>
	readonly Dictionary<string, Texture> parts = [];
	Dictionary<string, PreparedTexture> cut = [];
	LetterSheet sheet;
	/// <summary>How tall the screen was when these were made, as they're made to fit it.</summary>
	float tall;
	bool read;

	HudSkin( RageGameMount game )
	{
		(this.game, tall, clicks) = (game, Screen.Height, Clicks( game.Game ));
		_ = Learn();
	}

	public static HudSkin Of( RageGameMount game )
	{
		if ( game is null ) return null;
		foreach ( var gone in all.Keys.Where( x => !x.IsMounted ).ToArray() ) all.Remove( gone );
		var known = all.GetValueOrDefault( game );
		// A window can be made bigger
		if ( known is null || known.read && Math.Abs( Screen.Height / known.tall - 1 ) > 0.2f ) all[game] = known = new HudSkin( game );
		return known;
	}

	/// <summary>Whether it has its letters, without which there's nothing to write with.</summary>
	public bool Writes => sheet is not null;
	/// <summary>Whether it's known by now what there is.</summary>
	public bool Known => read;
	/// <summary>A part of the wheel, or null.</summary>
	public Texture Part( string name )
	{
		if ( parts.TryGetValue( name, out var known ) || !cut.Remove( name, out var made ) ) return known;
		return parts[name] = game.Upload( made );
	}

	async Task Learn()
	{
		try
		{
			var scale = tall / 720;
			var five = game.Game == RageGame.GtaV;
			var (found, list, dial) = await GameTask.RunInThreadAsync( () => (game.ReadLetters(), game.ReadColours(), five ? [.. FiveDial.Parts( scale ).Select( x => (x.Name, Made: new PreparedTexture( x )) )] : game.ReadDial().Select( x => (x.Name, Made: new PreparedTexture( HudPicture.Fit( x, Shown( x ), Shown( x ) * x.Height / x.Width ) )) ).ToArray()) );
			if ( !game.IsMounted ) return;
			(sheet, colours, cut) = (found, list, dial.DistinctBy( x => x.Name ).ToDictionary( x => x.Name, x => x.Made ));
			if ( game.Game != RageGame.GtaIv ) await game.Sounds.Fetch( [clicks.Open, clicks.Moved, clicks.Changed] );
			game.SayOnce( $"the screen's letters are {(sheet is null ? "missing, so weapons are shown without them" : $"there, {sheet.Font.Count} of them")}{(game.Game == RageGame.Rdr1 ? $", and {dial.Length} of the wheel's {4 + WeaponDial.Crosses.Length} parts" : game.Game == RageGame.Rdr2 ? $", and {dial.Length} pictures for its wheel and cores" : five && list is null ? ", but the list of its colours is missing" : "")}" );

			int Shown( RageTexture part ) => game.Game == RageGame.Rdr2 ? (int)MathF.Round( tall / 1080 * RedDial.Drawn( part.Name ) ?? 0 ) : (int)(scale * (part.Name switch { WeaponDial.Ring => WeaponDial.Across, WeaponDial.Arc => part.Width * WeaponDial.ArcSize, WeaponDial.Back => WeaponDial.Backing, WeaponDial.Arrow => 26, _ => 60 }));
		}
		finally { read = true; }
	}

	/// <summary>
	/// What each game plays when the wheel opens, when it goes to another place, and when it gets to another weapon there.
	/// The last two are a synthesizer's in GTA V, so what's heard is the click it opens with.
	/// </summary>
	readonly (uint Open, uint Moved, uint Changed) clicks;
	static (uint, uint, uint) Clicks( RageGame game ) => game switch
	{
		RageGame.Rdr1 => (RageHash.Of( "HUD_WEAPON_DIAL_MASTER" ), RageHash.Of( "HUD_WEAPON_DIAL_MASTER" ), RageHash.Of( "HUD_WEAPON_DIAL_LEFT_RIGHT_MASTER" )),
		RageGame.GtaV => (RageHash.Of( "WEAPON_WHEEL_MASTER" ), 0xde2db67f, 0xde2db67f),
		// What its list of them calls "item_menu", "weapon_select" and "dpad_left"
		RageGame.Rdr2 => (0xa5d8370e, RageHash.Of( "WEAPON_WHEEL_SELECT_MASTER" ), 0x4a89ba49),
		_ => default
	};

	static uint[] HonorCues( string[] events ) => [.. events.SelectMany( name => new[] { name, $"{name}_MASTER", $"HUD_{name}", $"HUD_{name}_MASTER", $"UI_{name}_MASTER" } ).Select( RageHash.Of ).Distinct()];
	static readonly uint[] gained = HonorCues( ["HONOR_GAIN", "HONOR_UP", "HONOR_POSITIVE", "HONOR_INCREASE", "HONOR_GOOD"] );
	static readonly uint[] lost = HonorCues( ["HONOR_LOSS", "HONOR_DOWN", "HONOR_NEGATIVE", "HONOR_DECREASE", "HONOR_BAD"] );

	// Called once per score change, independently of the draw loop and weapon state.
	internal async Task Honor( bool positive )
	{
		var cues = positive ? gained : lost;
		await game.Sounds.Fetch( [.. cues, clicks.Moved, clicks.Changed, clicks.Open] );
		if ( !game.IsMounted ) return;
		var cue = cues.FirstOrDefault( game.Sounds.Has );
		if ( cue == 0 )
		{
			uint[] fallback = positive ? [clicks.Moved, clicks.Changed, clicks.Open] : [clicks.Changed, clicks.Moved, clicks.Open];
			cue = fallback.FirstOrDefault( game.Sounds.Has );
			game.SayOnce( cue == 0 ? "No playable honor or menu sounds found." : "No matching honor cue found. Using a mounted menu sound." );
		}
		if ( cue != 0 ) Play( cue, 1 );
	}

	/// <summary>The wheel has just been opened.</summary>
	public void Opened() => Play( clicks.Open, 1 );
	public void Click( bool moved ) => Play( moved ? clicks.Moved : clicks.Changed, game.Game == RageGame.GtaV ? 0.35f : 1 );

	void Play( uint name, float loud )
	{
		if ( game.Sounds.Play( name, 0, loud ) is not { } handle ) return;
		// It's no part of what's around them
		(handle.ListenLocal, handle.Position, handle.SpacialBlend) = (true, Vector3.Forward * 10, 0);
		handle.DistanceAttenuation = handle.OcclusionEnabled = handle.ReverbEnabled = false;
	}

	/// <summary>The game's own picture of a weapon, which takes a moment the first time.</summary>
	/// <param name="weapon">The name of its model, or null for bare hands.</param>
	/// <returns>Null until it's been read, and if there's none.</returns>
	public Icon Of( string weapon )
	{
		if ( icons.TryGetValue( weapon ?? "", out var known ) ) return known;
		icons[weapon ?? ""] = null;
		_ = Read( weapon );
		return null;
	}
	readonly HashSet<string> without = [];
	/// <summary>Whether it's certain that there's no picture of a weapon.</summary>
	public bool Lacks( string weapon ) => without.Contains( weapon ?? "" );

	async Task Read( string weapon )
	{
		var made = await GameTask.RunInThreadAsync( () => game.Try( $"the picture of {weapon ?? "bare hands"}", () =>
		{
			if ( game.ReadIcon( weapon ) is not { } picture ) return default;
			var own = game.Game switch { RageGame.GtaV => picture.Width / FiveDial.Dots, RageGame.Rdr2 => RedDial.DrawingWide, _ => 0 };
			var wide = (int)(tall / 1080 * (own > 0 ? own * 1.5f : game.Game == RageGame.Rdr1 ? WeaponDial.PictureWidth * 1.5f : IconWidth));
			var fitted = HudPicture.Fit( picture, wide, (int)MathF.Round( wide * picture.Height / (float)picture.Width ) );
			return (Picture: new PreparedTexture( fitted ), Bottom: HudPicture.Bottom( fitted ), Wide: own);
		} ) );
		if ( game.IsMounted && made.Picture is not null && game.Upload( made.Picture ) is { } texture ) icons[weapon ?? ""] = new( texture, made.Bottom, made.Wide );
		else without.Add( weapon ?? "" );
	}

	/// <summary>How big GTA IV's hud.dat has a weapon, on a screen that's 1080 high.</summary>
	public const float IconWidth = 288, IconHeight = 122;

	string colours;
	readonly Dictionary<string, Color> tints = [];
	/// <summary>The colour somebody has on the screen.</summary>
	public Color Tint( string who )
	{
		if ( !read ) return Color.White;
		if ( tints.TryGetValue( who ?? "", out var known ) ) return known;
		var (red, green, blue) = FiveDial.Colour( colours, who );
		return tints[who ?? ""] = new Color( red, green, blue );
	}

	/// <summary>How wide something would be.</summary>
	/// <param name="size">How tall its figures are on the screen.</param>
	public float Measure( string text, float size ) => sheet is null ? 0 : sheet.Font.Measure( text ) * Size( size ) / sheet.Font.Tall;

	/// <summary>Whether it has a letter.</summary>
	public bool Has( char letter ) => letter == ' ' || sheet?.Font[letter] is not null;

	static int Size( float size ) => Math.Max( 6, (int)MathF.Round( size ) );

	/// <summary>Writes something with the game's own letters.</summary>
	/// <param name="at">Where it starts, on the line it stands on.</param>
	/// <param name="size">How tall its figures are.</param>
	public void Write( Painter painter, string text, Vector2 at, float size, Ink ink, Color tint )
	{
		if ( sheet is null ) return;
		var whole = Size( size );
		var scale = whole / (float)sheet.Font.Tall;
		var x = at.x;
		foreach ( var letter in text )
		{
			if ( sheet.Font[letter] is not { } glyph ) { x += sheet.Font.Space * scale; continue; }
			if ( !letters.TryGetValue( (letter, whole, ink), out var picture ) ) letters[(letter, whole, ink)] = picture = game.Upload( new PreparedTexture( sheet.Cut( letter, scale, ink ) ) );
			// On whole dots, or they'd be blurred
			if ( picture is not null ) painter.Texture( picture, new Rect( MathF.Round( x - sheet.Margin * scale ), MathF.Round( at.y - (glyph.Up + sheet.Margin) * scale ), picture.Width, picture.Height ), tint );
			x += glyph.Step * scale;
		}
	}
}
