using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Weapons;

namespace RageMounts.Gameplay;

/// <summary>Red Dead Redemption 2's wheel, and what it has in the corner of the screen.</summary>
internal sealed partial class RageArms
{
	static readonly Color RedInk = new( 0.72f, 0.07f, 0.06f ), Paper = new( 0.93f, 0.91f, 0.87f );

	/// <summary>The wheel, painted in black, with what they've got in its eight places.</summary>
	void Rose( Painter painter, Vector2 size )
	{
		if ( Skin is not { Known: true } skin ) return;
		var scale = size.y / 1080;
		var middle = size / 2;
		var there = Math.Clamp( (RealTime.Now - opened) / Appears, 0, 1 );
		Color Fade( Color colour, float much = 1 ) => colour.WithAlpha( colour.a * much * there );
		Block( painter, new Rect( 0, 0, size.x, size.y ), Fade( Color.Black, 0.3f ) );
		if ( skin.Part( RedDial.Whole ) is { } whole ) Paint( painter, whole, middle, Fade( Color.Black, 0.72f ) );
		else { painter.Fill = Fade( Color.Black, 0.6f ); painter.Ring( middle, 206 * scale, 326 * scale ); }

		for ( var i = 0; i < RedDial.Slots; i++ )
		{
			var (here, arm, on) = (In( i ), Shown( i ), i == slot);
			if ( on )
			{
				var (name, px, py) = RedDial.Part( i );
				Paint( painter, skin.Part( name ), middle + new Vector2( px, py ) * scale, Fade( Paper, 0.2f ) );
				if ( skin.Part( RedDial.Stroke ) is { } stroke )
				{
					using var _ = painter.Scope();
					painter.Translate( middle );
					// It's painted for the right side
					painter.Rotate( RedDial.Angle( i ) - 90 );
					painter.Texture( stroke, new Rect( RedDial.StrokeAt * scale - stroke.Width / 2f, -stroke.Height / 2f, stroke.Width, stroke.Height ), Fade( RedInk ) );
				}
			}
			if ( i is RedDial.Hip or RedDial.Pair or RedDial.OffHand )
			{
				var (a, b) = RedDial.Place( i );
				var caption = i == RedDial.Pair ? "DUAL" : i == RedDial.Hip ? "MAIN" : "OFF-HAND";
				Word( painter, skin, caption, middle.x + a * scale, middle.y + (b - 47) * scale, 14 * scale, 0, Fade( on ? Color.White : Paper, here.Length == 0 ? 0.4f : 1 ) );
			}
			if ( here.Length == 0 ) continue;
			// All of them, so the next one there doesn't have to be waited for
			foreach ( var other in here ) _ = Drawing( other );
			var (x, y) = RedDial.Place( i );
			var at = middle + new Vector2( x, y ) * scale;
			var tint = Fade( on || arm == Now ? Color.White : Paper, on || arm == Now ? 1 : 0.72f );
			if ( Drawing( arm ) is { } icon )
			{
				var wide = RedDial.Size( i ) * scale * (on ? 1.08f : 1);
				if ( i == RedDial.Pair && Drawing( Shown( RedDial.OffHand ) ) is { } second )
				{
					wide *= 0.52f;
					painter.Texture( second.Picture, new Rect( at.x - wide, at.y - wide * 0.25f, wide, wide * 0.5f ), tint );
					at.x += wide * 0.5f;
				}
				// Only its own have room around them for all to be as long as they are
				if ( arm is not null && arm.Source.Game != RageGame.Rdr2 ) wide *= 0.85f;
				var high = wide * icon.Picture.Height / icon.Picture.Width;
				painter.Texture( icon.Picture, new Rect( at.x - wide / 2, at.y - high / 2, wide, high ), tint );
			}
			else if ( Undrawn( arm ) ) Word( painter, skin, arm?.Spec?.Title ?? "Fists", at.x, at.y + 5 * scale, RedDial.CountTall * 0.8f * scale, 0, tint );
			if ( arm?.Spec is { Melee: false } spec ) Word( painter, skin, Told( spec, Left( arm ) ), at.x, at.y + RedDial.CountBelow * scale, RedDial.CountTall * scale, 0, tint );
		}

		var (all, now) = (In( slot ), Shown( slot ));
		if ( all.Length == 0 ) return;
		var line = middle.y;
		foreach ( var part in Broken( slot == RedDial.Pair ? "Dual wield" : now?.Spec?.Title ?? "Fists" ) ) { Word( painter, skin, part, middle.x, line, RedDial.NameTall * scale, 0, Fade( Color.White ) ); line += RedDial.NameTall * 1.5f * scale; }
		if ( now?.Spec is { Melee: false } held ) { Word( painter, skin, Told( held, Left( now ) ), middle.x, line + 6 * scale, RedDial.CountTall * 1.2f * scale, 0, Fade( Paper, 0.85f ) ); line += 34 * scale; }
		if ( all.Length < 2 ) return;
		line += 16 * scale;
		Word( painter, skin, $"{Array.IndexOf( all, now ) + 1} / {all.Length}", middle.x, line, RedDial.CountTall * scale, 0, Fade( Paper, 0.7f ) );
		foreach ( var side in new[] { -1, 1 } )
		{
			// A pointed brush stroke to either side, for the mouse wheel
			painter.Stroke = Stroke.None;
			painter.Fill = Fade( RedInk );
			var tip = new Vector2( middle.x + side * 66 * scale, line - RedDial.CountTall / 2 * scale );
			painter.Triangle( tip, tip + new Vector2( -side * 11, -7 ) * scale, tip + new Vector2( -side * 11, 7 ) * scale );
		}
	}

	/// <summary>Draws something that's the size it has on the screen already.</summary>
	static void Paint( Painter painter, Texture picture, Vector2 at, Color tint )
	{
		if ( picture is not null ) painter.Texture( picture, new Rect( at.x - picture.Width / 2f, at.y - picture.Height / 2f, picture.Width, picture.Height ), tint );
	}

	/// <summary>What's loaded and what else there is, or only how many.</summary>
	static string Told( WeaponSpec spec, (int Loaded, int Spare) left ) => spec.Gun ? $"{left.Loaded} / {left.Spare}" : $"{left.Loaded + left.Spare}";

	/// <summary>A name that's too long for one line in the middle, in two.</summary>
	static IEnumerable<string> Broken( string name )
	{
		var at = name.Length > 14 ? name.LastIndexOf( ' ' ) : -1;
		return at < 0 ? [name] : [name[..at], name[(at + 1)..]];
	}

	/// <summary>What's in their hands, in the upper right corner, with how much there is for it.</summary>
	void Kept( Painter painter, Vector2 size )
	{
		var (arm, skin) = (Now, Skin);
		if ( dialing || arm is null && named <= 0 ) return;
		var scale = size.y / 1080;
		var (right, top) = (size.x - 64 * scale, 40 * scale);
		var tint = Color.White.WithAlpha( arm is null ? Math.Clamp( named * 2, 0, 1 ) : 1 );
		var bottom = top;
		if ( Drawing( arm ) is { } icon )
		{
			var (wide, high) = Sized( icon, size.y / 720 );
			painter.Texture( icon.Picture, new Rect( right - wide, top, wide, high ), tint );
			bottom = top + high * icon.Bottom;
		}
		else if ( Undrawn( arm ) ) { bottom = top + 26 * scale; Word( painter, skin, arm?.Spec?.Title ?? "Fists", right, bottom, 20 * scale, -1, tint ); }
		if ( arm?.Spec is { Melee: false } spec )
		{
			bottom += 30 * scale;
			var (loaded, spare) = Left( arm );
			var rest = spec.Gun ? $" / {spare}" : "";
			if ( activePartner is { } other ) rest += $"    +    {other.Loaded} / {other.Spare}";
			Word( painter, skin, rest, right, bottom, 17 * scale, -1, Paper.WithAlpha( 0.75f ) );
			// Red once there's none
			Word( painter, skin, spec.Gun ? $"{loaded}" : $"{loaded + spare}", right - Wide( skin, rest, 17 * scale ), bottom, 22 * scale, -1, loaded == 0 ? RedInk.Lighten( 0.25f ) : Color.White );
		}
		(cornerEnds, cornerShown) = (bottom / scale, RealTime.Now);
	}
}
