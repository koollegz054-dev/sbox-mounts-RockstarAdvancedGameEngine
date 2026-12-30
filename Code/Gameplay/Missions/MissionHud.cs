using RageMounts.Core.Missions;

namespace RageMounts.Gameplay;

/// <summary>
/// What a mission writes on the screen, where GTA IV has it: objectives and what's said along the bottom, help in the corner,
/// and what it's called over on the right.
/// </summary>
internal sealed class MissionHud
{
	sealed class Text { public List<Words> Words; public float Until, From; }

	Text below, help, title;
	/// <summary>How dark the screen is, from 0 to 1, and how dark it's getting at how much a second.</summary>
	public float Dark { get; private set; }
	float wanted, pace = 1;
	/// <summary>Shown while it's dark, so nobody wonders.</summary>
	public string Waiting { get; set; }

	static readonly Color Usual = new( 0.93f, 0.93f, 0.93f );
	/// <summary>The colours of the game's own list, a little lighter, as text there is.</summary>
	internal static Color Tint( char colour ) => colour switch
	{
		'y' => new( 0.94f, 0.78f, 0.2f ),
		'b' => new( 0.42f, 0.74f, 0.84f ),
		'r' => new( 0.83f, 0.31f, 0.29f ),
		'g' => new( 0.45f, 0.72f, 0.4f ),
		'h' => Color.White,
		_ => Usual
	};

	static Text For( List<Words> words, float seconds ) => words is { Count: > 0 } ? new() { Words = words, From = Time.Now, Until = Time.Now + seconds } : null;

	/// <summary>An objective, or what somebody says. The latest is the one that's there.</summary>
	public void Print( List<Words> words, float seconds ) => below = For( words, seconds );
	public void Help( List<Words> words, float seconds ) => help = For( words, seconds );
	public void Title( List<Words> words, float seconds ) => title = For( words, seconds );
	public void Clear() => (below, help) = (null, null);

	public void Fade( float dark, float seconds ) => (wanted, pace) = (dark, 1 / Math.Max( 0.01f, seconds ));
	public bool Fading => Dark != wanted;

	/// <summary>Draws it. Call it once a frame.</summary>
	/// <param name="wide">Whether there's a black bar above and below, as while the game has a camera of its own.</param>
	public void Draw( CameraComponent camera, bool wide )
	{
		Dark = Dark < wanted ? Math.Min( wanted, Dark + Time.Delta * pace ) : Math.Max( wanted, Dark - Time.Delta * pace );
		if ( camera is null || !camera.IsValid() ) return;
		var size = Screen.Size;
		var scale = size.y / 1080;
		using var painter = camera.BeginHud();
		if ( wide )
		{
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black;
			var bar = size.y * 0.085f;
			painter.Rect( new Rect( 0, 0, size.x, bar ) );
			painter.Rect( new Rect( 0, size.y - bar, size.x, bar ) );
		}
		if ( Dark > 0 )
		{
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black.WithAlpha( Dark );
			painter.Rect( new Rect( 0, 0, size.x, size.y ) );
			if ( Dark > 0.95f && Waiting is not null )
			{
				painter.TextStyle = TextStyle.Default.WithSize( 26 * scale ).WithAlignment( TextFlag.Center ).WithColor( Usual );
				painter.Text( Waiting, new Rect( 0, size.y * 0.72f, size.x, 110 * scale ) );
				return;
			}
		}
		if ( Left( ref below ) is var clear and > 0 )
			Write( painter, below.Words, 30 * scale, new Rect( size.x * 0.17f, size.y * 0.72f, size.x * 0.66f, size.y * 0.2f ), 0.5f, true, clear, false );
		if ( Left( ref title ) is var shown and > 0 )
			Write( painter, title.Words, 46 * scale, new Rect( size.x * 0.4f, size.y * 0.6f, size.x * 0.6f - 70 * scale, size.y * 0.12f ), 1, true, shown, true );
		if ( Left( ref help ) is var there and > 0 )
		{
			var (letters, edge) = (23 * scale, 15 * scale);
			var room = new Rect( 60 * scale + edge, 60 * scale + edge, 390 * scale, size.y );
			var tall = Write( painter, help.Words, letters, room, 0, false, 0, false );
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black.WithAlpha( 0.72f * there );
			painter.Rect( new Rect( room.Left - edge, room.Top - edge, room.Width + edge * 2, tall + edge * 2 ), 5 * scale );
			Write( painter, help.Words, letters, room, 0, false, there, false );
		}
	}

	/// <summary>How much of a text there still is to see, as it goes a little at a time.</summary>
	static float Left( ref Text text )
	{
		if ( text is null ) return 0;
		if ( Time.Now >= text.Until ) { text = null; return 0; }
		return Math.Clamp( Math.Min( (text.Until - Time.Now) / 0.25f, (Time.Now - text.From) / 0.12f + 0.2f ), 0, 1 );
	}

	/// <summary>Writes words of several colours in rows that fit.</summary>
	/// <param name="across">Where in its place each row goes, from 0 for the left to 1 for the right.</param>
	/// <param name="low">Whether the last row is at the bottom, rather than the first one at the top.</param>
	/// <param name="clear">0 only finds out how tall it would be.</param>
	/// <returns>How tall it is.</returns>
	static float Write( Painter painter, List<Words> words, float size, Rect place, float across, bool low, float clear, bool slanted )
	{
		var style = TextStyle.Default.WithSize( size ).WithWeight( slanted ? 800 : 600 ).WithItalic( slanted ).WithAlignment( TextFlag.LeftTop );
		painter.TextStyle = style;
		// Spaces at the end don't count when it's measured, so they're measured between two letters
		var gap = painter.MeasureText( "n n" ).x - painter.MeasureText( "nn" ).x;
		var measured = new Dictionary<string, float>();
		foreach ( var (text, _) in words )
			foreach ( var word in text.Split( [' ', '\n'], StringSplitOptions.RemoveEmptyEntries ) ) if ( !measured.ContainsKey( word ) ) measured[word] = painter.MeasureText( word ).x;
		var rows = Wording.Rows( words, x => measured.GetValueOrDefault( x ), gap, place.Width );
		var tall = size * 1.3f;
		if ( clear <= 0 ) return rows.Count * tall;
		var (edge, y) = (MathF.Max( 1, size * 0.07f ), low ? place.Bottom - rows.Count * tall : place.Top);
		foreach ( var (parts, wide) in rows )
		{
			var x = place.Left + (place.Width - wide) * across;
			foreach ( var (word, colour, at) in parts )
			{
				var box = new Rect( x + at, y, place.Width, tall );
				painter.TextStyle = style.WithColor( Color.Black.WithAlpha( 0.85f * clear ) );
				painter.Text( word, new Rect( box.Left + edge, box.Top + edge, box.Width, box.Height ) );
				painter.TextStyle = style.WithColor( Tint( colour ).WithAlpha( clear ) );
				painter.Text( word, box );
			}
			y += tall;
		}
		return rows.Count * tall;
	}
}
