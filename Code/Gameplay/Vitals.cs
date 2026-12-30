using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// How well whoever's playing is, shown the way each game does instead of with s&amp;box's numbers. GTA IV has it around its
/// map, in green on the left with the armour on the right. GTA V has three bars under it. Red Dead has nothing of the kind:
/// the edges of the screen turn red, and what's around its map is how much Dead Eye there is. The one after it has three
/// cores with a ring around each: what's lost comes off the ring first, and only then off the core.
/// </summary>
internal sealed class Vitals( RageGameMount body )
{
	/// <summary>Under a quarter it's shown to be low.</summary>
	const float Low = 0.25f;
	/// <summary>Where the band around each game's map is, as shares of how wide its picture is, and how far up and down Red Dead's goes.</summary>
	const float CityInner = 0.4395f, CityOuter = 0.4785f, FrontierInner = 0.4275f, FrontierOuter = 0.4525f, FrontierReach = 38;

	// As the games' own lists have them
	static readonly Color CityGreen = new( 87 / 255f, 124 / 255f, 88 / 255f ), CityBlue = new( 74 / 255f, 148 / 255f, 160 / 255f ), CityRed = new( 153 / 255f, 69 / 255f, 69 / 255f );
	static readonly Color Green = new( 114 / 255f, 204 / 255f, 114 / 255f ), Blue = new( 93 / 255f, 182 / 255f, 229 / 255f ), Yellow = new( 240 / 255f, 200 / 255f, 80 / 255f ), Red = new( 224 / 255f, 50 / 255f, 50 / 255f );
	static readonly Color DeadEyeRed = new( 0.74f, 0.12f, 0.09f );

	string known;
	float health = 1, armour, shown = 1, worn, hurt;
	Texture edges;

	/// <summary>How much there is of what only they can do, from 0 to 1, or less than 0 if there's no such thing.</summary>
	public float Ability { get; set; } = -1;
	/// <summary>Whether they're doing it.</summary>
	public bool Using { get; set; }
	/// <summary>How much breath they have left for sprinting, from 0 to 1. Only Red Dead Redemption 2 keeps count.</summary>
	public float Breath { get; set; } = 1;
	/// <summary>Whether that's on the screen already, next to their health.</summary>
	public bool HasAbility { get; private set; }

	/// <summary>s&amp;box's player is what gets hurt. The sandbox says how they are.</summary>
	public void Update()
	{
		if ( RageSystem.Vitals is { } now && now != known )
		{
			known = now;
			var parts = now.Split( '|' );
			float Read( int i ) => i < parts.Length && float.TryParse( parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value ) ? value : 0;
			var was = health;
			health = Read( 1 ) > 0 ? Math.Clamp( Read( 0 ) / Read( 1 ), 0, 1 ) : 1;
			armour = Read( 3 ) > 0 ? Math.Clamp( Read( 2 ) / Read( 3 ), 0, 1 ) : 0;
			if ( health < was - 0.004f ) hurt = Math.Min( 1, Math.Max( hurt, 0.35f ) + (was - health) * 2 );
		}
		var step = Math.Min( 1, RealTime.Delta * 9 );
		shown += (health - shown) * step;
		worn += (armour - worn) * step;
		hurt = Math.Max( 0, hurt - RealTime.Delta * 0.9f );
	}

	/// <summary>A second in three it's another colour, for whoever is about to die.</summary>
	bool Blinks => health is > 0 and < Low && RealTime.Now % 0.66f < 0.33f;

	/// <summary>What goes around the map, between what's under it and the lines of its frame.</summary>
	/// <param name="whole">How wide the picture of that is.</param>
	public void Around( Painter painter, Vector2 middle, float whole )
	{
		painter.Stroke = Stroke.None;
		if ( body.Game == RageGame.GtaIv )
		{
			// Each fills up from the bottom, on its own side
			painter.Fill = health < Low ? Blinks ? CityRed : CityRed.Darken( 0.35f ) : CityGreen;
			if ( shown > 0.003f ) painter.Ring( middle, whole * CityInner, whole * CityOuter, 91, 178 * shown );
			painter.Fill = CityBlue;
			if ( worn > 0.003f ) painter.Ring( middle, whole * CityInner, whole * CityOuter, 89, -178 * worn );
		}
		else if ( body.Game == RageGame.Rdr1 && Ability >= 0 )
		{
			painter.Fill = DeadEyeRed.WithAlpha( Using ? 0.75f + 0.25f * MathF.Sin( RealTime.Now * 9 ) : 0.95f );
			if ( Ability > 0.003f ) painter.Ring( middle, whole * FrontierInner, whole * FrontierOuter, 180 - FrontierReach, FrontierReach * 2 * Ability );
		}
	}

	/// <summary>Everything else.</summary>
	/// <param name="mapped">Whether the map is on the screen.</param>
	public void Draw( CameraComponent camera, bool mapped )
	{
		HasAbility = body.Game is RageGame.GtaV or RageGame.Rdr2 || mapped;
		if ( !camera.IsValid() ) return;
		using var painter = camera.BeginHud();
		var size = Screen.Size;
		var scale = size.y / 1080;
		painter.Stroke = Stroke.None;
		switch ( body.Game )
		{
			case RageGame.GtaV: Bars( painter, size, scale, mapped ); break;
			case RageGame.Rdr1: Edges( painter, size ); break;
			case RageGame.Rdr2: Edges( painter, size, 0.6f ); Cores( painter, size, scale, mapped ); break;
			case RageGame.GtaIv when !mapped:
				// There's nothing to put in it anywhere else
				var middle = new Vector2( 86 * scale, size.y - 86 * scale );
				var whole = 118 * scale;
				painter.Fill = Color.Black.WithAlpha( 0.55f );
				painter.Circle( middle, whole * 0.49f );
				Around( painter, middle, whole );
				break;
		}
	}

	/// <summary>A quarter of everything is in the core, and it's only touched once the ring is empty.</summary>
	const float InCore = 0.25f;
	static readonly Color Gold = new( 0.96f, 0.74f, 0.25f ), Worry = new( 0.8f, 0.09f, 0.07f );

	/// <summary>Their health, their breath and their Dead Eye, each with a core and a ring around it.</summary>
	void Cores( Painter painter, Vector2 size, float scale, bool mapped )
	{
		if ( HudSkin.Of( body ) is not { Known: true } skin ) return;
		var middle = new Vector2( RedDial.CoreLeft * scale, size.y - (RedDial.CoreUp + (mapped ? RageMinimap.Bottom + RageMinimap.Radius : 0)) * scale );
		var (much, blinks) = (new[] { shown, Breath, Ability }, RealTime.Now % 0.8f < 0.4f);
		for ( var i = 0; i < much.Length; i++ )
		{
			if ( much[i] < 0 ) continue;
			var (ring, core) = (Math.Clamp( (much[i] - InCore) / (1 - InCore), 0, 1 ), Math.Clamp( much[i] / InCore, 0, 1 ));
			var tint = core < 0.98f ? blinks ? Worry : Worry.Lighten( 0.35f ) : i == 2 && Using ? Gold : Color.White;
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black.WithAlpha( 0.45f );
			painter.Circle( middle, RedDial.CoreWide * 0.45f * scale );
			Put( painter, skin.Part( RedDial.Under ), middle, Color.White.WithAlpha( 0.22f ) );
			if ( ring > 0.004f ) Put( painter, skin.Part( RedDial.Around( ring ) ), middle, Color.White );
			// Whatever armour there is goes over that in gold, as anything that makes them stronger does
			if ( i == 0 && worn > 0.004f ) Put( painter, skin.Part( RedDial.Around( worn ) ), middle, Gold );
			Put( painter, skin.Part( RedDial.Core( RedDial.Cores[i], core ) ), middle, tint );
			middle.x += RedDial.CoreStep * scale;
		}

		static void Put( Painter painter, Texture picture, Vector2 at, Color colour )
		{
			if ( picture is not null ) painter.Texture( picture, new Rect( at.x - picture.Width / 2f, at.y - picture.Height / 2f, picture.Width, picture.Height ), colour );
		}
	}

	/// <summary>Half of it is their health, and the armour and what only they can do share the rest.</summary>
	void Bars( Painter painter, Vector2 size, float scale, bool mapped )
	{
		var width = RageMinimap.Radius * 2 * scale;
		var left = RageMinimap.Left * scale - width / 2;
		var top = size.y - (mapped ? RageMinimap.Bottom - RageMinimap.Radius - 15 : 46) * scale;
		var (high, gap) = (9 * scale, 3 * scale);
		var half = (width - gap) / 2;
		var tint = health < Low ? Blinks ? Red : Red.Darken( 0.4f ) : Green;
		Bar( painter, scale, new Rect( left, top, half, high ), shown, tint );
		var rest = Ability >= 0 ? (half - gap) / 2 : half;
		Bar( painter, scale, new Rect( left + half + gap, top, rest, high ), worn, Blue );
		if ( Ability >= 0 ) Bar( painter, scale, new Rect( left + half + rest + gap * 2, top, rest, high ), Ability, Using && RealTime.Now % 0.5f < 0.25f ? Yellow.Lighten( 0.35f ) : Yellow );
	}

	static void Bar( Painter painter, float scale, Rect box, float much, Color colour )
	{
		painter.Fill = Color.Black.WithAlpha( 0.45f );
		painter.Rect( box.Grow( 2 * scale ) );
		painter.Fill = colour.Darken( 0.5f ).WithAlpha( 0.8f );
		painter.Rect( box );
		painter.Fill = colour;
		if ( much > 0.003f ) painter.Rect( new Rect( box.Left, box.Top, box.Width * much, box.Height ) );
	}

	/// <summary>Blood at the edges of the screen, more the worse it gets.</summary>
	void Edges( Painter painter, Vector2 size, float share = 1 )
	{
		var bad = Math.Clamp( (0.8f - shown) / 0.7f, 0, 1 );
		if ( health is > 0 and < Low ) bad *= 0.88f + 0.12f * MathF.Sin( RealTime.Now * 5.5f );
		var much = Math.Clamp( bad * 0.85f + hurt * 0.6f, 0, 1 );
		if ( much < 0.01f ) return;
		edges ??= MakeEdges();
		painter.Texture( edges, new Rect( 0, 0, size.x, size.y ), Color.White.WithAlpha( much * share ) );
	}

	/// <summary>A dark red that comes in from all sides, uneven the way something spilled is.</summary>
	static Texture MakeEdges()
	{
		const int Width = 256, Height = 144;
		var data = new byte[Width * Height * 4];
		static float Grain( int x, int y ) { var n = (uint)(x * 374761393 + y * 668265263); n = (n ^ n >> 13) * 1274126177; return (n ^ n >> 16) % 1000 / 999f; }
		static float Smooth( float x, float y )
		{
			var (left, top) = ((int)MathF.Floor( x ), (int)MathF.Floor( y ));
			var (u, v) = (x - left, y - top);
			(u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
			return MathX.Lerp( MathX.Lerp( Grain( left, top ), Grain( left + 1, top ), u ), MathX.Lerp( Grain( left, top + 1 ), Grain( left + 1, top + 1 ), u ), v );
		}
		for ( var y = 0; y < Height; y++ )
			for ( var x = 0; x < Width; x++ )
			{
				var (across, down) = (Math.Abs( x + 0.5f - Width / 2f ) / (Width / 2f), Math.Abs( y + 0.5f - Height / 2f ) / (Height / 2f));
				var out_ = MathF.Pow( MathF.Pow( across, 3.2f ) + MathF.Pow( down, 3.2f ), 1 / 3.2f );
				var uneven = Smooth( x / 21f, y / 21f ) * 0.6f + Smooth( x / 8f + 40, y / 8f ) * 0.28f + Smooth( x / 3f, y / 3f + 90 ) * 0.12f - 0.5f;
				var thick = Math.Clamp( (out_ + uneven * 0.34f - 0.62f) / 0.46f, 0, 1 );
				thick = thick * thick * (3 - 2 * thick);
				var at = (y * Width + x) * 4;
				var shade = 1 - 0.55f * thick;
				(data[at], data[at + 1], data[at + 2], data[at + 3]) = ((byte)(112 * shade), (byte)(6 * shade), (byte)(5 * shade), (byte)(235 * thick));
			}
		return Texture.Create( Width, Height ).WithData( data ).Finish();
	}

	public void Close() { edges?.Dispose(); edges = null; }
}
