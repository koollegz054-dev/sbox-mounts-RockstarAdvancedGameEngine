using RageMounts.Core.Hud;
using RageMounts.Core.Weapons;

namespace RageMounts.Gameplay;

/// <summary>GTA V's wheel, and the numbers it has in the corner. All of it is where the game's own display has it.</summary>
internal sealed partial class RageArms
{
	/// <summary>Seconds until the wheel is there, and how dark everything behind it gets.</summary>
	const float Appears = 0.12f, Darker = 0.25f;
	/// <summary>How wide the other games' pictures are, which don't say.</summary>
	const float Usual = 110;
	static readonly Color Greyed = new( 0.6f, 0.6f, 0.6f );

	void Ring( Painter painter, Vector2 size )
	{
		if ( Skin is not { Known: true } skin ) return;
		// Its screen is 720 high
		var scale = size.y / 720;
		var middle = size / 2;
		var there = Math.Clamp( (RealTime.Now - opened) / Appears, 0, 1 );
		var (white, tint) = (Color.White.WithAlpha( there ), skin.Tint( who ).WithAlpha( there ));
		Block( painter, new Rect( 0, 0, size.x, size.y ), Color.Black.WithAlpha( Darker * there ) );
		for ( var i = 0; i < FiveDial.Slots; i++ )
		{
			var (here, arm, on) = (In( i ), Shown( i ), i == slot);
			var has = here.Length > 0 && arm == Now;
			using ( painter.Scope() )
			{
				painter.Translate( middle );
				painter.Rotate( i * 360f / FiveDial.Slots );
				var part = new Rect( -FiveDial.Wide / 2 * scale, -FiveDial.Up * scale, FiveDial.Wide * scale, FiveDial.High * scale );
				if ( skin.Part( on ? FiveDial.Light : FiveDial.Back ) is { } back ) painter.Texture( back, part, on ? tint : white );
				if ( skin.Part( has ? FiveDial.Held : FiveDial.Line ) is { } line ) painter.Texture( line, part, has ? tint : white );
			}
			if ( here.Length == 0 ) continue;
			// All of them, so the next one there doesn't have to be waited for
			foreach ( var other in here ) _ = Drawing( other );
			var (x, y) = FiveDial.Place( i );
			var at = middle + new Vector2( x, y ) * scale;
			if ( Drawing( arm ) is { } icon )
			{
				var (wide, high) = Sized( icon, scale );
				painter.Texture( icon.Picture, new Rect( at.x - wide / 2, at.y - high / 2, wide, high ), white );
			}
			else if ( Undrawn( arm ) ) Word( painter, skin, arm?.Spec?.Title ?? "Fists", at.x, at.y + 4 * scale, FiveDial.CountTall * scale, 0, white );
			if ( arm?.Spec is not { Melee: false } spec ) continue;
			var (cx, cy) = FiveDial.Count( i );
			Rounds( painter, skin, spec, Left( arm ), middle + new Vector2( cx, cy + 1.7f ) * scale, FiveDial.CountTall * scale, 2 * scale, there );
		}
		var (all, now) = (In( slot ), Shown( slot ));
		if ( all.Length == 0 ) return;
		Word( painter, skin, now?.Spec?.Title ?? "Fists", middle.x, middle.y + FiveDial.NameAt * scale, FiveDial.NameTall * scale, 0, white );
		if ( all.Length > 1 )
		{
			var line = middle.y + FiveDial.PageAt * scale;
			Word( painter, skin, $"{Array.IndexOf( all, now ) + 1}/{all.Length}", middle.x, line, FiveDial.NameTall * scale, 0, white );
			Word( painter, skin, "<", middle.x - 26 * scale, line, FiveDial.NameTall * scale, 0, tint );
			Word( painter, skin, ">", middle.x + 26 * scale, line, FiveDial.NameTall * scale, 0, tint );
		}
		if ( now?.Spec?.Rated is { } rated ) Rating( painter, skin, rated, size, scale, there );
	}

	/// <summary>How good the game says a weapon is, on the right.</summary>
	static void Rating( Painter painter, HudSkin skin, (float Damage, float Rate, float Aim, float Range) rated, Vector2 size, float scale, float there )
	{
		var box = new Rect( size.x - (FiveDial.CornerRight + 148) * scale, Math.Max( CornerEnds * size.y / 1080 + 12 * scale, 80 * scale ), 148 * scale, 125 * scale );
		Block( painter, box, Color.Black.WithAlpha( 0.73f * there ) );
		var top = box.Top + 5 * scale;
		foreach ( var (name, value) in new[] { ("Damage", rated.Damage), ("Fire Rate", rated.Rate), ("Accuracy", rated.Aim), ("Range", rated.Range) } )
		{
			Word( painter, skin, name, box.Left + 8 * scale, top + 14 * scale, FiveDial.CountTall * scale, 1, Color.White.WithAlpha( there ) );
			var bar = new Rect( box.Left + 8 * scale, top + 19 * scale, 132 * scale, 6 * scale );
			Block( painter, bar, Color.White.WithAlpha( 0.3f * there ) );
			Block( painter, new Rect( bar.Left, bar.Top, bar.Width * Math.Clamp( value / 100, 0, 1 ), bar.Height ), Color.White.WithAlpha( 0.94f * there ) );
			top += 29 * scale;
		}
	}

	/// <summary>How much there is, in the upper right corner, and under it what they've just taken out.</summary>
	void Upper( Painter painter, Vector2 size )
	{
		var (arm, skin) = (Now, Skin);
		var fresh = dialing ? 0 : swapping ? 1 : Math.Clamp( named * 2, 0, 1 );
		var scale = size.y / 720;
		var (right, bottom) = (size.x - FiveDial.CornerRight * scale, FiveDial.CornerTop * scale);
		if ( arm?.Spec is { Melee: false } spec )
		{
			bottom += FiveDial.CornerTall * scale;
			var loaded = Loads( spec ) ? $"{Left( arm ).Loaded}" : "";
			var middle = right - Wide( skin, loaded, FiveDial.CornerTall * scale ) - (loaded.Length > 0 ? 4 * scale : 0);
			Rounds( painter, skin, spec, Left( arm ), new Vector2( middle, bottom ), FiveDial.CornerTall * scale, 2 * scale, 1, ends: true );
			bottom += 10 * scale;
		}
		else if ( fresh <= 0 ) return;
		if ( fresh > 0 )
		{
			if ( Drawing( arm ) is { } icon )
			{
				var (wide, high) = Sized( icon, scale );
				painter.Texture( icon.Picture, new Rect( right - wide, bottom, wide, high ), Color.White.WithAlpha( fresh ) );
				bottom += high;
			}
			else if ( Undrawn( arm ) )
			{
				bottom += FiveDial.NameTall * scale;
				Word( painter, skin, arm?.Spec?.Title ?? "Fists", right, bottom, FiveDial.NameTall * scale, -1, Color.White.WithAlpha( fresh ) );
			}
		}
		(cornerEnds, cornerShown) = (bottom * 1080 / size.y, RealTime.Now);
	}

	/// <summary>Whether it's one of those where what's loaded is told apart from the rest.</summary>
	static bool Loads( WeaponSpec spec ) => spec is { Gun: true, Clip: > 1, Endless: false };

	/// <summary>What's left altogether in white, and after it what's loaded in grey.</summary>
	/// <param name="at">Between the two, on the line they stand on.</param>
	/// <param name="apart">How far each is from there.</param>
	/// <param name="ends">Whether it ends there if there's only one, instead of being in the middle.</param>
	static void Rounds( Painter painter, HudSkin skin, WeaponSpec spec, (int Loaded, int Spare) left, Vector2 at, float tall, float apart, float there, bool ends = false )
	{
		if ( !Loads( spec ) ) { Word( painter, skin, $"{left.Loaded + left.Spare}", at.x, at.y, tall, ends ? -1 : 0, Color.White.WithAlpha( there ) ); return; }
		Word( painter, skin, $"{left.Spare}", at.x - apart, at.y, tall, -1, Color.White.WithAlpha( there ) );
		Word( painter, skin, $"{left.Loaded}", at.x + apart, at.y, tall, 1, Greyed.WithAlpha( there ) );
	}

	/// <summary>The picture of a weapon from whichever game it's of, or of bare hands.</summary>
	HudSkin.Icon Drawing( Arm arm ) => arm is null ? Skin?.Of( null ) : HudSkin.Of( arm.Source )?.Of( arm.Spec?.Model ?? arm.Name );
	bool Undrawn( Arm arm ) => (arm is null ? Skin : HudSkin.Of( arm.Source ))?.Lacks( arm is null ? null : arm.Spec?.Model ?? arm.Name ) != false;
	static (float Wide, float High) Sized( HudSkin.Icon icon, float scale )
	{
		var wide = (icon.Wide > 0 ? icon.Wide : Usual) * scale;
		return (wide, wide * icon.Picture.Height / icon.Picture.Width);
	}

	static float Wide( HudSkin skin, string text, float tall ) => skin?.Writes == true ? skin.Measure( text, tall ) : text.Length * tall * 0.7f;

	/// <param name="side">Whether it starts there with 1, ends there with -1, or has its middle there.</param>
	static void Word( Painter painter, HudSkin skin, string text, float x, float line, float tall, int side, Color tint )
	{
		if ( text.Length == 0 ) return;
		if ( skin?.Writes == true && Plain( skin, ref text ) )
		{
			var wide = skin.Measure( text, tall );
			skin.Write( painter, text, new Vector2( side > 0 ? x : side < 0 ? x - wide : x - wide / 2, line ), tall, Ink.White, tint );
			return;
		}
		painter.TextStyle = TextStyle.Default.WithSize( tall * 1.35f ).WithBold().WithAlignment( side > 0 ? TextFlag.LeftCenter : side < 0 ? TextFlag.RightCenter : TextFlag.Center ).WithColor( tint );
		painter.Text( text, new Rect( side > 0 ? x : side < 0 ? x - 800 : x - 400, line - tall * 1.5f, 800, tall * 2 ) );
	}
}
