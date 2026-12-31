using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Weapons;

namespace RageMounts.Gameplay;

/// <summary>What's on the screen while they've something in their hands, as each game has it.</summary>
internal sealed partial class RageArms
{
	static readonly Vector2[] Across = [new( 1, 0 ), new( -1, 0 ), new( 0, 1 ), new( 0, -1 )], Corners = [new( 1, 1 ), new( -1, 1 ), new( 1, -1 ), new( -1, -1 )];

	/// <summary>The crosshair, how much is loaded and what's in their hand.</summary>
	public void Draw()
	{
		var honor = body.Game == RageGame.Rdr2 && RageSystem.HonorUntil > RealTime.Now;
		if ( stowed && !honor || pawn.Scene.Camera is not { } camera || !camera.IsValid() ) return;
		using var painter = camera.BeginHud();
		var size = Screen.Size;
		var (centre, scale) = (size / 2, size.y / 1080);
		if ( honor )
		{
			var sign = RageSystem.HonorChange;
			var icon = new Vector2( size.x - 58 * scale, size.y * 0.41f );
			var opacity = Math.Min( 1f, (RageSystem.HonorUntil - RealTime.Now) * 3 );
			var ink = (sign > 0 ? Color.White : new Color( 1, 0.32f, 0.25f )).WithAlpha( opacity );
			var skin = Skin;
			var badge = skin?.Part( sign > 0 ? RedDial.HonorUp : RedDial.HonorDown );
			var image = badge ?? skin?.Part( RedDial.HonorIcon );
			if ( image is { } mounted )
				painter.Texture( mounted, Around( icon, 46 * scale, 46 * scale * mounted.Height / mounted.Width ), ink );
			if ( badge is null )
			{
				if ( image is not null ) icon += new Vector2( 18, 16 ) * scale;
				Dot( painter, icon, 15 * scale, Color.Black.WithAlpha( opacity * 0.8f ) );
				Line( painter, icon - new Vector2( 7, 0 ) * scale, icon + new Vector2( 7, 0 ) * scale, 3 * scale, ink );
				if ( sign > 0 ) Line( painter, icon - new Vector2( 0, 7 ) * scale, icon + new Vector2( 0, 7 ) * scale, 3 * scale, ink );
			}
			Say( painter, "Honor", 19 * scale, new Vector2( size.x - 90 * scale, size.y * 0.41f + 5 * scale ), ink );
		}
		if ( stowed ) return;
		var spec = held?.Spec;
		// On the games' own maps the whole picture changes, and elsewhere this has to do
		if ( focused && WorldAir.Current is null ) Block( painter, new Rect( 0, 0, size.x, size.y ), new Color( 0.62f, 0.3f, 0.1f, 0.2f ) );
		if ( focused ) eye.Draw( painter, camera, scale );
		if ( Scoped ) Scope( painter, size, scale );
		else if ( Pointing && spec is { Melee: false } ) Reticle( painter, spec, centre, scale );
		if ( hitMark > 0 )
			foreach ( var way in Corners ) Line( painter, centre + way * 8 * scale, centre + way * 14 * scale, 2 * scale, Color.White.WithAlpha( Math.Min( 1, hitMark * 6 ) ) );

		switch ( body.Game )
		{
			case RageGame.GtaIv: Corner( painter, size, scale ); return;
			case RageGame.GtaV: Upper( painter, size ); if ( dialing ) Ring( painter, size ); return;
			case RageGame.Rdr2: Kept( painter, size ); if ( dialing ) { Rose( painter, size ); return; } break;
			default: Counter( painter, size, scale ); if ( dialing ) { Wheel( painter, size ); return; } break;
		}
		if ( !focused && eye.Left > 0.99f ) return;
		// Until they've found out
		if ( focused && !DeadEye.Known ) Say( painter, $"{Input.GetButtonOrigin( "use" ).ToUpperInvariant()} puts a mark on whoever you point at. Fire to shoot them all", 18 * scale, new Vector2( centre.x + 262 * scale, size.y - 66 * scale ), Color.White.WithAlpha( 0.9f ) );
		if ( !ShowsEye ) return;
		// How much more of Dead Eye there is
		var bar = new Rect( centre.x - 90 * scale, size.y - 46 * scale, 180 * scale, 7 * scale );
		Block( painter, bar, Color.Black.WithAlpha( 0.5f ) );
		Block( painter, new Rect( bar.Left, bar.Top, bar.Width * eye.Left, bar.Height ), new Color( 0.85f, 0.16f, 0.1f ) );
	}

	void Reticle( Painter painter, WeaponSpec spec, Vector2 centre, float scale )
	{
		var colour = (onSomebody ? new Color( 0.92f, 0.16f, 0.12f ) : Color.White).WithAlpha( 0.9f * play.Steady );
		var dark = Color.Black.WithAlpha( 0.55f * play.Steady );
		if ( Frontier )
		{
			// A single dot, with a ring around it for a shotgun
			if ( spec.Pellets > 1 ) { painter.Fill = colour; painter.Ring( centre, 28 * scale, 30 * scale ); }
			Dot( painter, centre, 3.5f * scale, dark );
			Dot( painter, centre, 2.3f * scale, colour );
			return;
		}
		var gap = (7 + spec.Spread * 5 + Math.Min( 16, flinch * 3 ) + Math.Min( 10, pawn.Velocity.Length / 20 )) * scale;
		foreach ( var way in Across )
		{
			Line( painter, centre + way * gap, centre + way * (gap + 9 * scale), 4 * scale, dark );
			Line( painter, centre + way * (gap + scale), centre + way * (gap + 8 * scale), 2 * scale, colour );
		}
		Dot( painter, centre, 1.6f * scale, colour );
	}

	static void Block( Painter painter, Rect rect, Color colour ) { painter.Stroke = Stroke.None; painter.Fill = colour; painter.Rect( rect ); }
	static void Dot( Painter painter, Vector2 at, float radius, Color colour ) { painter.Stroke = Stroke.None; painter.Fill = colour; painter.Circle( at, radius ); }
	static void Line( Painter painter, Vector2 from, Vector2 to, float width, Color colour ) { painter.Stroke = new Stroke( colour, width ); painter.Line( from, to ); painter.Stroke = Stroke.None; }

	static void Say( Painter painter, string text, float size, Vector2 right, Color colour )
	{
		var box = new Rect( right.x - 800, right.y - size, 800, size * 1.4f );
		var style = TextStyle.Default.WithSize( size ).WithBold().WithAlignment( TextFlag.RightCenter );
		painter.TextStyle = style.WithColor( Color.Black.WithAlpha( 0.7f ) );
		painter.Text( text, new Rect( box.Left + size * 0.07f, box.Top + size * 0.07f, box.Width, box.Height ) );
		painter.TextStyle = style.WithColor( colour );
		painter.Text( text, box );
	}

	static void Scope( Painter painter, Vector2 size, float scale )
	{
		var (centre, radius) = (size / 2, size.y * 0.46f);
		// Wide enough to cover everything that isn't in it
		painter.Stroke = Stroke.None;
		painter.Fill = Color.Black;
		painter.Ring( centre, radius, radius + size.x );
		foreach ( var way in Across )
		{
			Line( painter, centre + way * 6 * scale, centre + way * radius, 1.5f * scale, Color.Black.WithAlpha( 0.9f ) );
			Line( painter, centre + way * radius * 0.45f, centre + way * radius, 5 * scale, Color.Black );
		}
	}
}
