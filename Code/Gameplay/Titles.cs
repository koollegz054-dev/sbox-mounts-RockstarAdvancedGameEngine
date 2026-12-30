using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The titles at the start of Red Dead and the credits at its end, from the game's own pictures and in its own order and
/// time.
/// </summary>
internal sealed class Titles
{
	/// <summary>
	/// From the credits' own script, which counts in thirtieths of a second: when the game's name comes and goes again, when
	/// everything behind it goes black, and when the names start. They go up two lines of a screen that's 720 high each time.
	/// </summary>
	const float NameComes = 5 / 30f, NameGoes = 125 / 30f, Rolls = 168 / 30f, Speed = 60, High = 720;
	const float Wipes = 0.6f;
	/// <summary>Seconds until there's nothing more to see behind them.</summary>
	public const float Dark = NameGoes + Wipes;

	readonly Dictionary<string, Texture> pictures = [];
	IReadOnlyList<TitleCard> cards = [];
	List<CreditLine> credits = [];
	/// <summary>How far down each line is.</summary>
	float[] places = [];
	Texture name;
	/// <summary>Slower or faster than usual, if the cutscene isn't long enough for all of them.</summary>
	float pace = 1;

	public bool HasCredits => credits.Count > 0;

	/// <summary>Reads what a cutscene needs of them.</summary>
	/// <param name="length">How long that is, in seconds.</param>
	public static async Task<Titles> Read( RageGameMount game, CutsceneScore score, float length )
	{
		if ( score is null || score.Titles.Count == 0 && !score.Credits ) return null;
		var made = new Titles { cards = score.Titles };
		if ( score.Titles.Count > 0 ) made.pace = Math.Max( 1, (score.Titles[^1].At + score.Titles[^1].For + 1) / Math.Max( 1, length ) );
		var (textures, credits, name) = await GameTask.RunInThreadAsync( () => (
			score.Titles.Select( x => (x.Picture, Read: game.ReadTitle( x.Picture ), x.Window) ).Where( x => x.Read is not null ).Select( x => (x.Picture, Read: new PreparedTexture( x.Window ? x.Read : White( x.Read, fromLight: false ) )) ).ToArray(),
			score.Credits ? game.ReadCredits() : [],
			score.Credits && game.ReadTitle( CutsceneScore.Name ) is { } found ? new PreparedTexture( White( found, fromLight: true ) ) : null) );
		foreach ( var (picture, read) in textures ) made.pictures[picture] = game.Upload( read );
		(made.credits, made.name) = (credits, game.Upload( name ));
		made.places = new float[credits.Count];
		for ( var i = 1; i < credits.Count; i++ ) made.places[i] = made.places[i - 1] + credits[i - 1].Height;
		if ( score.Credits ) game.Say( $"its credits are {credits.Count} lines{(made.name is null ? ", without the game's name" : "")}" );
		return made;
	}

	/// <summary>Just the letters out of a picture, in white.</summary>
	/// <param name="fromLight">Whether they're white on black in it, instead of black on nothing.</param>
	internal static RageTexture White( RageTexture from, bool fromLight )
	{
		var data = from.Format == RageTextureFormat.Bgra8 ? from.Pixels.ToArray() : TextureMask.Unpack( from.Format, from.Width, from.Height, from.Pixels );
		for ( var i = 0; i + 3 < from.Width * from.Height * 4; i += 4 )
			(data[i + 3], data[i], data[i + 1], data[i + 2]) = (fromLight ? Math.Max( data[i], Math.Max( data[i + 1], data[i + 2] ) ) : data[i + 3], 255, 255, 255);
		return new RageTexture { Name = from.Name + "_white", Width = from.Width, Height = from.Height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	/// <summary>Shows whichever title is due.</summary>
	/// <param name="time">Seconds into the cutscene.</param>
	public void Draw( CameraComponent camera, float time )
	{
		time *= pace;
		foreach ( var card in cards )
		{
			if ( time < card.At || time > card.At + card.For || pictures.GetValueOrDefault( card.Picture ) is not { } picture ) continue;
			using var painter = camera.BeginHud();
			var there = Math.Clamp( Math.Min( time - card.At, card.At + card.For - time ) / 0.5f, 0, 1 );
			var (width, height) = (Screen.Width, Screen.Height);
			var wide = width * (card.Window ? 1f : 0.6f);
			var tall = wide * picture.Height / Math.Max( 1, picture.Width );
			var frame = new Rect( MathF.Floor( (width - wide) / 2 ), MathF.Floor( (height - tall) / 2 ), wide, tall );
			if ( card.Window )
			{
				Fill( painter, new Rect( 0, 0, width, frame.Top + 1 ), Color.Black.WithAlpha( there ) );
				Fill( painter, new Rect( 0, frame.Bottom - 1, width, height - frame.Bottom + 1 ), Color.Black.WithAlpha( there ) );
			}
			else painter.Texture( picture, new Rect( frame.Left + 3, frame.Top + 3, frame.Width, frame.Height ), Color.Black.WithAlpha( there * 0.6f ) );
			painter.Texture( picture, frame, Color.White.WithAlpha( there ) );
		}
	}

	/// <summary>Shows the end of the game, over the last there was to see of it. False once there's nothing more to come.</summary>
	/// <param name="time">Seconds since the cutscene ended.</param>
	public bool Roll( CameraComponent camera, float time )
	{
		using var painter = camera.BeginHud();
		var (width, height) = (Screen.Width, Screen.Height);
		var scale = height / High;
		var red = new Color( 0.62f, 0.03f, 0.02f );
		// On the game's own map the picture itself turns red
		if ( WorldAir.Current is null && time < Dark ) Fill( painter, new Rect( 0, 0, width, height ), red.WithAlpha( 0.6f ) );
		if ( time > NameComes && time < NameGoes && name is not null )
		{
			var wide = width * 0.62f;
			var tall = wide * name.Height / Math.Max( 1, name.Width );
			painter.Texture( name, new Rect( (width - wide) / 2, (height - tall) / 2, wide, tall ) );
		}
		if ( time < NameGoes ) return true;

		// Black closes in from both sides, and then the names come up
		var closed = Math.Clamp( (time - NameGoes) / Wipes, 0, 1 );
		var half = width / 2 * closed;
		Fill( painter, new Rect( 0, 0, half + 1, height ), Color.Black );
		Fill( painter, new Rect( width - half - 1, 0, half + 1, height ), Color.Black );
		if ( time < Rolls ) return true;
		var up = (time - Rolls) * Speed;
		var showing = false;
		var first = Math.Max( 0, Array.BinarySearch( places, up - High - 200 ) is var found && found >= 0 ? found : ~found - 1 );
		for ( var i = first; i < credits.Count; i++ )
		{
			var line = credits[i];
			var top = High - up + places[i];
			if ( top > High ) { showing = true; break; }
			if ( top < -line.Height ) continue;
			showing = true;
			var size = line.Kind switch { CreditKind.Studio => 40f, CreditKind.Role => 24, CreditKind.Note => 17, _ => 22 };
			// What they did stands right over who did it
			var text = new Rect( 0, (top + line.Height - size * 1.5f) * scale, width, size * 1.4f * scale );
			var style = TextStyle.Default.WithSize( size * scale );
			var middle = width / 2;
			switch ( line.Kind )
			{
				case CreditKind.Pair:
					painter.TextStyle = style.WithAlignment( TextFlag.RightCenter ).WithColor( new Color( 0.75f, 0.72f, 0.68f ) );
					painter.Text( line.Left, text with { Left = 0, Width = middle - 14 * scale } );
					painter.TextStyle = style.WithAlignment( TextFlag.LeftCenter ).WithColor( Color.White );
					painter.Text( line.Right, text with { Left = middle + 14 * scale, Width = middle - 14 * scale } );
					break;
				case CreditKind.Note:
					painter.TextStyle = style.WithAlignment( TextFlag.Center | TextFlag.WordWrap ).WithColor( new Color( 0.7f, 0.68f, 0.65f ) );
					painter.Text( line.Left, new Rect( width * 0.2f, top * scale, width * 0.6f, line.Height * scale ) );
					break;
				case CreditKind.Gap: break;
				default:
					painter.TextStyle = style.WithBold( line.Kind != CreditKind.Name ).WithAlignment( TextFlag.Center ).WithColor( line.Kind == CreditKind.Name ? Color.White : new Color( 0.8f, 0.09f, 0.06f ) );
					painter.Text( line.Left, text );
					break;
			}
		}
		return showing;
	}

	static void Fill( Painter painter, Rect where, Color colour ) { painter.Stroke = Stroke.None; painter.Fill = colour; painter.Rect( where ); }
}
