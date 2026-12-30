namespace RageMounts.Gameplay;

/// <summary>Shows how badly somebody's wanted, each game in its own way: stars for one, and a price on their head for the other.</summary>
internal static class LawHud
{
	/// <summary>GTA IV's six stars, at the top right.</summary>
	/// <param name="lit">How many of them, and whether those are flashing off right now.</param>
	public static void Stars( CameraComponent camera, int lit, bool off, float shown )
	{
		if ( shown <= 0 || !camera.IsValid() ) return;
		using var painter = camera.BeginHud();
		var (size, scale) = (Screen.Size, Screen.Size.y / 1080);
		painter.Stroke = Stroke.None;
		var down = Math.Max( 66, RageArms.CornerEnds + 26 );
		for ( var i = 0; i < 6; i++ )
		{
			// The first is on the right
			var at = new Vector2( size.x - (147 + i * 37) * scale, down * scale );
			var on = i < lit;
			painter.Fill = Color.Black.WithAlpha( (on ? 0.8f : 0.35f) * shown );
			painter.Star( at + Vector2.One * 1.5f * scale, 7.2f * scale, 11 * scale );
			painter.Fill = (on && !off ? new Color( 1, 0.86f, 0.42f ) : new Color( 0.75f, 0.78f, 0.82f, 0.28f )) is var tint ? tint.WithAlpha( tint.a * shown ) : default;
			painter.Star( at, 6.2f * scale, 9.6f * scale );
		}
	}

	/// <summary>Red Dead Redemption's: what they're wanted for, how much there is on their head, and how close they are to getting away.</summary>
	/// <param name="left">How much there's still to go until they're forgotten, or null while somebody can see them.</param>
	public static void Bounty( CameraComponent camera, string title, string crime, int dollars, float? left, float shown )
	{
		if ( shown <= 0 || !camera.IsValid() ) return;
		using var painter = camera.BeginHud();
		var (size, scale) = (Screen.Size, Screen.Size.y / 1080);
		var red = new Color( 0.74f, 0.16f, 0.12f );
		var box = new Rect( size.x - 420 * scale, Math.Max( 44, RageArms.CornerEnds + 10 ) * scale, 370 * scale, 50 * scale );
		Write( painter, title, 40, 900, red, box );
		var y = box.Bottom;
		if ( left is { } rest )
		{
			var bar = new Rect( box.Right - 220 * scale, y + 4 * scale, 220 * scale, 7 * scale );
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black.WithAlpha( 0.6f * shown );
			painter.Rect( bar.Grow( 2 * scale ) );
			painter.Fill = red.WithAlpha( shown );
			painter.Rect( new Rect( bar.Right - bar.Width * Math.Clamp( rest, 0, 1 ), bar.Top, bar.Width * Math.Clamp( rest, 0, 1 ), bar.Height ) );
			y += 18 * scale;
		}
		if ( crime is not null ) { Write( painter, crime, 25, 600, new Color( 0.93f, 0.9f, 0.82f ), new Rect( box.Left, y, box.Width, 32 * scale ) ); y += 32 * scale; }
		if ( dollars > 0 ) Write( painter, $"${dollars}", 28, 700, new Color( 0.93f, 0.9f, 0.82f ), new Rect( box.Left, y, box.Width, 36 * scale ) );

		void Write( Painter painter, string text, float letters, int weight, Color colour, Rect place )
		{
			var style = TextStyle.Default.WithSize( letters * scale ).WithWeight( weight ).WithAlignment( TextFlag.RightTop );
			painter.TextStyle = style.WithColor( Color.Black.WithAlpha( 0.85f * shown ) );
			painter.Text( text, new Rect( place.Left + 2 * scale, place.Top + 2 * scale, place.Width, place.Height ) );
			painter.TextStyle = style.WithColor( colour.WithAlpha( shown ) );
			painter.Text( text, place );
		}
	}

	/// <summary>A word or two across the middle, over a screen that can be dark, for when it's over.</summary>
	public static void Say( CameraComponent camera, string text, Color colour, float dark, float shown )
	{
		if ( !camera.IsValid() || dark <= 0 && shown <= 0 ) return;
		using var painter = camera.BeginHud();
		var (size, scale) = (Screen.Size, Screen.Size.y / 1080);
		painter.Stroke = Stroke.None;
		if ( dark > 0 ) { painter.Fill = Color.Black.WithAlpha( dark ); painter.Rect( new Rect( 0, 0, size.x, size.y ) ); }
		if ( shown <= 0 || text is null ) return;
		var style = TextStyle.Default.WithSize( 92 * scale ).WithWeight( 900 ).WithAlignment( TextFlag.Center );
		painter.TextStyle = style.WithColor( Color.Black.WithAlpha( 0.8f * shown ) );
		painter.Text( text, new Rect( 5 * scale, 5 * scale, size.x, size.y ) );
		painter.TextStyle = style.WithColor( colour.WithAlpha( shown ) );
		painter.Text( text, new Rect( 0, 0, size.x, size.y ) );
	}
}
